using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Il2CppMoon.Forsaken;
using UnityEngine;
using CharacterBloodAmount = Il2Cpp.CharacterBloodAmount;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private const ShaderApi.Flags LookFlags = ShaderApi.Flags.UsePropertyBlockInEditMode;
        private static readonly Dictionary<IntPtr, LookState> LookStates = new();
        private static MinionLookConfig _lookConfig = MinionLookPolicy.Default;
        private static string _lookPath;
        private static DateTime _lookWriteTime;
        private static bool _lookReadFailed;
        private static long _nextLookCheck;
        private static double _nextLookRefresh;
        private static int _lookApplyLogs, _lookRestoreLogs;
        private static long _bloodSkips, _nextBloodLog = 1;
        private static bool _propIdsInitialized;
        private static int _idEffectRimPower, _idEffectOpacity, _idEffectMaskLocalY, _idEffectMaskUv, _idEffectMaskUv2;
        private static MaterialPropertyBlock _extraBlock;

        private sealed record LookState(RaisedMinionVisualEffect Component, string Profile)
        {
            internal readonly List<LookOriginal> Originals = new();
            internal readonly List<LookExtraOriginal> ExtraOriginals = new();
            internal readonly List<Renderer> DisabledBloodDecals = new();
            internal readonly List<GameObject> VfxClones = new();
            internal readonly List<Material> VfxMaterials = new();
            internal bool VfxAttached;
            internal int VfxAttempts;
        }

        private static MinionLookProfile ProfileFor(string name) =>
            name == "boss" ? _lookConfig.Boss : name == "revive" ? _lookConfig.Revive : _lookConfig.Raise;

        private readonly record struct LookOriginal(Renderer Renderer, ShaderPropertyIdColor? ColorProperty,
            ShaderPropertyIdFloat FloatProperty, Color Color, float Float);

        private readonly record struct LookExtraOriginal(
            Renderer Renderer, int MaterialIndex, int PropertyId, bool IsVector, float Float, Vector4 Vector);

        private static void InstallMinionLook(HarmonyLib.Harmony harmony)
        {
            _lookPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWNecromancyLook.cfg");
            LoadMinionLook(startup: true);
            long now = Environment.TickCount64;
            _nextLookCheck = now + 1000;
            _nextLookRefresh = now + _lookConfig.RefreshSeconds * 1000d;
            Patch(harmony, typeof(RaisedMinionVisualEffect), "RemoveTintEffect", Type.EmptyTypes, nameof(AfterRemoveTint));
            PatchPrefix(harmony, typeof(CharacterBloodAmount), "AddBlood", new[] { typeof(float), typeof(bool) }, nameof(BeforeAddBlood), typeof(void));
        }

        private static bool LoadMinionLook(bool startup)
        {
            IReadOnlyList<string> warnings = Array.Empty<string>();
            try
            {
                DateTime stamp = File.GetLastWriteTimeUtc(_lookPath);
                if (!startup && !_lookReadFailed && stamp == _lookWriteTime) return false;
                if (!File.Exists(_lookPath))
                {
                    File.WriteAllText(_lookPath, MinionLookPolicy.DefaultFileText, Encoding.UTF8);
                    stamp = File.GetLastWriteTimeUtc(_lookPath);
                }
                (_lookConfig, warnings) = MinionLookPolicy.Parse(File.ReadAllText(_lookPath, Encoding.UTF8));
                _lookWriteTime = stamp;
                _lookReadFailed = false;
            }
            catch (Exception e)
            {
                if (_lookReadFailed) return false;
                _lookReadFailed = true;
                _lookConfig = MinionLookPolicy.Default;
                Write("look config read failed; using defaults: " + e.GetType().Name + ": " + e.Message);
            }
            Write(FormattableString.Invariant($"look config look={(_lookConfig.Ghost ? "ghost" : "stock")} blood={(_lookConfig.Blood ? "on" : "off")} vfx={(_lookConfig.Vfx ? "on" : "off")} refresh={_lookConfig.RefreshSeconds} warnings={warnings.Count}"));
            foreach (string warning in warnings) Write("look config warning " + warning);
            return true;
        }

        private static void ApplyLook(RaisedMinionVisualEffect component, bool refresh = false)
        {
            try
            {
                if (component == null || !component.m_effectApplied) return;
                IntPtr key = component.Pointer;
                bool first = !LookStates.TryGetValue(key, out var state);
                if (first)
                {
                    long action = component.m_raiseActionGuid.Value;
                    string name = MinionLookPolicy.ProfileName(IsPrivateBossAction(action), action == NecromancyPolicy.ReviveAction);
                    // Track stock components too, so hot reload can switch live minions back to ghost.
                    LookStates.Add(key, state = new LookState(component, name));
                }
                if (!_lookConfig.Ghost) return;
                // A dying minion fades out through the same dithered alpha; a timed rewrite would pop it back in.
                bool dead = component.m_entityView?.TryCast<CharacterView>() is { IsDead: true };
                if (refresh && dead) return;
                var profile = ProfileFor(state.Profile);
                if (!refresh && !dead && _lookConfig.Vfx)
                {
                    if (_vfxPrefab == null) RequestMinionVfxPrefab();
                    else if (!state.VfxAttached) AttachMinionVfx(state, profile);
                }
                var renderers = CollectLookRenderers(component, state.VfxClones, out var stockSet);
                var written = first && ++_lookApplyLogs <= 150 ? new Dictionary<string, string>() : null;
                int skipped = 0, clearedMpb = 0, bloodDecals = 0;
                var skippedShaders = written != null ? new SortedDictionary<string, int>(StringComparer.Ordinal) : null;
                foreach (var renderer in renderers)
                {
                    bool fromStock = renderer != null && stockSet.Contains(renderer.Pointer);
                    if (fromStock)
                    {
                        // Clear stock ApplyTintEffect's whole-renderer purple MPB on stock m_renderers targets.
                        renderer.SetPropertyBlock(null);
                        ++clearedMpb;
                    }
                    if (!_lookConfig.Blood && renderer != null && HasBloodDecalShader(renderer))
                    {
                        if (renderer.enabled)
                        {
                            renderer.enabled = false;
                            if (!state.DisabledBloodDecals.Exists(r => r != null && r.Pointer == renderer.Pointer))
                                state.DisabledBloodDecals.Add(renderer);
                            ++bloodDecals;
                        }
                        ++skipped;
                        if (skippedShaders != null)
                            skippedShaders["forsaken/baseDecalDeferredBloodExperimental(off)"] =
                                skippedShaders.TryGetValue("forsaken/baseDecalDeferredBloodExperimental(off)", out int dn) ? dn + 1 : 1;
                        continue;
                    }
                    if (!HasBaseCharacterShader(renderer, out string skippedReason))
                    {
                        ++skipped;
                        if (skippedShaders != null)
                            skippedShaders[skippedReason] = skippedShaders.TryGetValue(skippedReason, out int n) ? n + 1 : 1;
                        continue;
                    }
                    if (!fromStock && renderer != null)
                    {
                        // Clear any whole-renderer MPB on scanned baseCharacter equipment/weapon renderers without
                        // touching unrelated TrailRenderers or non-blood decals.
                        renderer.SetPropertyBlock(null);
                        ++clearedMpb;
                    }

                    SetColor(renderer, ShaderPropertyIdColor.Tint, profile.Tint);
                    SetColor(renderer, ShaderPropertyIdColor.Overlay1Color, profile.Overlay);
                    SetColor(renderer, ShaderPropertyIdColor.EffectColor, profile.EffectColor);
                    SetColor(renderer, ShaderPropertyIdColor.EmissiveColor, profile.Emissive);
                    SetFloat(renderer, ShaderPropertyIdFloat.EffectAmount, profile.EffectAmount);
                    SetFloat(renderer, ShaderPropertyIdFloat.EffectLocalYAddOpacity, profile.EffectLocalY);
                    SetFloat(renderer, ShaderPropertyIdFloat.DitheredAlpha, profile.DitheredAlpha);
                    if (HasExtraProperties(profile)) ApplyExtraProperties(renderer, state, profile, written);
                }
                if (written != null)
                    Write($"look APPLY go={component.gameObject.name} profile={state.Profile} renderers={renderers.Count} clearedMpb={clearedMpb} bloodDecalsOff={bloodDecals} skipped={skipped} written=[{string.Join(" ", written.Values)}] skippedShaders=[{string.Join(", ", skippedShaders.Select(p => p.Key + " x" + p.Value))}]");

                void SetColor(Renderer renderer, ShaderPropertyIdColor property, LookColor? setting)
                {
                    if (setting is not LookColor value || !ShaderApi.HasColorProperty(renderer, property)) return;
                    if (!state.Originals.Exists(o => o.ColorProperty == property && o.Renderer.Pointer == renderer.Pointer))
                        state.Originals.Add(new LookOriginal(renderer, property, default, ShaderApi.GetColor(renderer, property, LookFlags), 0));
                    ShaderApi.SetColor(renderer, property, new Color(value.R, value.G, value.B, value.A), LookFlags);
                    if (written != null) written[property.ToString()] = FormattableString.Invariant($"{property}={value.R},{value.G},{value.B},{value.A}");
                }

                void SetFloat(Renderer renderer, ShaderPropertyIdFloat property, float? setting)
                {
                    if (setting is not float value || !ShaderApi.HasProperty(renderer, property)) return;
                    if (!state.Originals.Exists(o => o.ColorProperty == null && o.FloatProperty == property && o.Renderer.Pointer == renderer.Pointer))
                        state.Originals.Add(new LookOriginal(renderer, null, property, default, ShaderApi.GetFloat(renderer, property, LookFlags)));
                    ShaderApi.SetFloat(renderer, property, value, LookFlags);
                    if (written != null) written[property.ToString()] = FormattableString.Invariant($"{property}={value}");
                }
            }
            catch (Exception e) { Error("look apply", e); }
        }

        // Scans both stock m_renderers (to clear any whole-renderer purple MPB) and all active child
        // renderers on the character view (covering humanoid equipment outside ModelGroup and Boss
        // weapons under Skeleton_GRP), excluding particle systems and our attached VFX clones.
        private static List<Renderer> CollectLookRenderers(RaisedMinionVisualEffect component, List<GameObject> vfxClones, out HashSet<IntPtr> stockSet)
        {
            var list = new List<Renderer>(16);
            var seen = new HashSet<IntPtr>();
            var stockPointers = new HashSet<IntPtr>();
            void TryAdd(Renderer r, bool isStock)
            {
                if (r == null) return;
                if (isStock) stockPointers.Add(r.Pointer);
                if (!seen.Add(r.Pointer)) return;
                if (r.TryCast<ParticleSystemRenderer>() != null) return;
                if (vfxClones != null && vfxClones.Count > 0)
                {
                    var rt = r.transform;
                    foreach (var clone in vfxClones)
                        if (clone != null && rt.IsChildOf(clone.transform)) return;
                }
                list.Add(r);
            }

            var stock = component.m_renderers;
            if (stock != null)
                foreach (var r in stock) TryAdd(r, true);
            var scanned = component.gameObject.GetComponentsInChildren<Renderer>(false);
            if (scanned != null)
                foreach (var r in scanned) TryAdd(r, false);
            stockSet = stockPointers;
            return list;
        }

        private static bool HasBloodDecalShader(Renderer renderer)
        {
            var materials = renderer.sharedMaterials;
            if (materials != null && materials.Length > 0)
            {
                for (int i = 0; i < materials.Length; i++)
                {
                    var mat = materials[i];
                    var shader = mat != null ? mat.shader : null;
                    if (shader != null && shader.name.StartsWith("forsaken/baseDecalDeferredBloodExperimental", StringComparison.Ordinal))
                        return true;
                }
                return false;
            }
            var m = renderer.sharedMaterial;
            var s = m != null ? m.shader : null;
            return s != null && s.name.StartsWith("forsaken/baseDecalDeferredBloodExperimental", StringComparison.Ordinal);
        }

        private static bool HasBaseCharacterShader(Renderer renderer, out string skippedReason)
        {
            if (renderer == null)
            {
                skippedReason = "(no renderer)";
                return false;
            }
            string firstShader = null;
            var materials = renderer.sharedMaterials;
            if (materials != null && materials.Length > 0)
            {
                for (int i = 0; i < materials.Length; i++)
                {
                    var mat = materials[i];
                    var shader = mat != null ? mat.shader : null;
                    if (shader == null) continue;
                    string shaderName = shader.name;
                    if (shaderName.StartsWith("forsaken/baseCharacter", StringComparison.Ordinal))
                    {
                        skippedReason = null;
                        return true;
                    }
                    firstShader ??= shaderName;
                }
            }
            else
            {
                var material = renderer.sharedMaterial;
                var shader = material != null ? material.shader : null;
                if (shader != null)
                {
                    if (shader.name.StartsWith("forsaken/baseCharacter", StringComparison.Ordinal))
                    {
                        skippedReason = null;
                        return true;
                    }
                    firstShader = shader.name;
                }
            }
            skippedReason = firstShader ?? "(no material)";
            return false;
        }

        private static bool HasExtraProperties(MinionLookProfile profile) =>
            profile.EffectRimPower is not null || profile.EffectOpacity is not null ||
            profile.EffectMaskLocalY is not null || profile.EffectMaskUv is not null || profile.EffectMaskUv2 is not null;

        private static void EnsureExtraPropertyIds()
        {
            if (_propIdsInitialized) return;
            _idEffectRimPower = Shader.PropertyToID("_EffectRimPower");
            _idEffectOpacity = Shader.PropertyToID("_EffectOpacity");
            _idEffectMaskLocalY = Shader.PropertyToID("_EffectMaskLocalY");
            _idEffectMaskUv = Shader.PropertyToID("_EffectMaskUV");
            _idEffectMaskUv2 = Shader.PropertyToID("_EffectMaskUV2");
            _propIdsInitialized = true;
        }

        private static void ApplyExtraProperties(Renderer renderer, LookState state, MinionLookProfile profile, Dictionary<string, string> written)
        {
            var materials = renderer.sharedMaterials;
            if (materials == null || materials.Length == 0) return;
            EnsureExtraPropertyIds();
            _extraBlock ??= new MaterialPropertyBlock();

            for (int i = 0; i < materials.Length; i++)
            {
                var mat = materials[i];
                var shader = mat != null ? mat.shader : null;
                if (shader == null || !shader.name.StartsWith("forsaken/baseCharacter", StringComparison.Ordinal)) continue;

                renderer.GetPropertyBlock(_extraBlock, i);
                bool changed = false;
                WriteExtraFloat(mat, i, _idEffectRimPower, "EffectRimPower", profile.EffectRimPower, ref changed);
                WriteExtraFloat(mat, i, _idEffectOpacity, "EffectOpacity", profile.EffectOpacity, ref changed);
                WriteExtraVector(mat, i, _idEffectMaskLocalY, "EffectMaskLocalY", profile.EffectMaskLocalY, ref changed);
                WriteExtraVector(mat, i, _idEffectMaskUv, "EffectMaskUV", profile.EffectMaskUv, ref changed);
                WriteExtraVector(mat, i, _idEffectMaskUv2, "EffectMaskUV2", profile.EffectMaskUv2, ref changed);
                if (changed) renderer.SetPropertyBlock(_extraBlock, i);
            }

            void WriteExtraFloat(Material mat, int matIndex, int propId, string label, float? setting, ref bool changed)
            {
                if (setting is not float value || !mat.HasFloat(propId)) return;
                if (!state.ExtraOriginals.Exists(o => !o.IsVector && o.PropertyId == propId && o.MaterialIndex == matIndex && o.Renderer.Pointer == renderer.Pointer))
                {
                    float original = _extraBlock.HasFloat(propId) ? _extraBlock.GetFloat(propId) : mat.GetFloat(propId);
                    state.ExtraOriginals.Add(new LookExtraOriginal(renderer, matIndex, propId, false, original, default));
                }
                _extraBlock.SetFloat(propId, value);
                changed = true;
                if (written != null) written[label] = FormattableString.Invariant($"{label}={value}");
            }

            void WriteExtraVector(Material mat, int matIndex, int propId, string label, LookVector4? setting, ref bool changed)
            {
                if (setting is not LookVector4 value || !mat.HasVector(propId)) return;
                if (!state.ExtraOriginals.Exists(o => o.IsVector && o.PropertyId == propId && o.MaterialIndex == matIndex && o.Renderer.Pointer == renderer.Pointer))
                {
                    Vector4 original = _extraBlock.HasVector(propId) ? _extraBlock.GetVector(propId) : mat.GetVector(propId);
                    state.ExtraOriginals.Add(new LookExtraOriginal(renderer, matIndex, propId, true, 0f, original));
                }
                _extraBlock.SetVector(propId, new Vector4(value.X, value.Y, value.Z, value.W));
                changed = true;
                if (written != null) written[label] = FormattableString.Invariant($"{label}={value.X},{value.Y},{value.Z},{value.W}");
            }
        }

        private static void RestoreMinionLook(IntPtr key)
        {
            if (!LookStates.TryGetValue(key, out var state)) return;
            int restored = 0;
            foreach (var original in state.Originals)
            {
                try
                {
                    if (original.Renderer == null) continue;
                    if (original.ColorProperty is ShaderPropertyIdColor property)
                        ShaderApi.SetColor(original.Renderer, property, original.Color, LookFlags);
                    else
                        ShaderApi.SetFloat(original.Renderer, original.FloatProperty, original.Float, LookFlags);
                    ++restored;
                }
                catch (Exception e) { Error("look restore", e); }
            }
            if (state.ExtraOriginals.Count > 0)
            {
                _extraBlock ??= new MaterialPropertyBlock();
                foreach (var original in state.ExtraOriginals)
                {
                    try
                    {
                        if (original.Renderer == null) continue;
                        original.Renderer.GetPropertyBlock(_extraBlock, original.MaterialIndex);
                        if (original.IsVector)
                            _extraBlock.SetVector(original.PropertyId, original.Vector);
                        else
                            _extraBlock.SetFloat(original.PropertyId, original.Float);
                        original.Renderer.SetPropertyBlock(_extraBlock, original.MaterialIndex);
                        ++restored;
                    }
                    catch (Exception e) { Error("look restore extra", e); }
                }
            }
            foreach (var decal in state.DisabledBloodDecals)
            {
                if (decal == null) continue;
                try { decal.enabled = true; ++restored; }
                catch (Exception e) { Error("look restore decal", e); }
            }
            state.DisabledBloodDecals.Clear();
            var cleared = new HashSet<IntPtr>();
            void ClearMpb(Renderer r)
            {
                if (r == null || !cleared.Add(r.Pointer)) return;
                try { r.SetPropertyBlock(null); }
                catch (Exception e) { Error("look clear mpb", e); }
            }
            if (state.Component != null)
            {
                var renderers = state.Component.m_renderers;
                if (renderers != null)
                    foreach (var renderer in renderers) ClearMpb(renderer);
            }
            foreach (var original in state.Originals) ClearMpb(original.Renderer);
            foreach (var original in state.ExtraOriginals) ClearMpb(original.Renderer);
            CleanupMinionVfx(state);
            LookStates.Remove(key);
            if (++_lookRestoreLogs <= 150 && state.Component != null)
                Write($"look RESTORE go={state.Component.gameObject.name} properties={restored}");
        }

        private static void AfterRemoveTint(RaisedMinionVisualEffect __instance)
        {
            try { if (__instance != null) RestoreMinionLook(__instance.Pointer); }
            catch (Exception e) { Error("look remove tint", e); }
        }

        private static void PumpMinionLook(long now)
        {
            foreach (var pair in LookStates.ToArray())
                if (pair.Value.Component == null)
                {
                    CleanupMinionVfx(pair.Value);
                    LookStates.Remove(pair.Key);
                }

            if (now >= _nextLookCheck)
            {
                _nextLookCheck = now + 1000;
                if (LoadMinionLook(startup: false))
                {
                    var active = LookStates.ToArray();
                    foreach (var pair in active) RestoreMinionLook(pair.Key);
                    foreach (var pair in active) ApplyLook(pair.Value.Component);
                    _nextLookRefresh = now + _lookConfig.RefreshSeconds * 1000d;
                    Write("look RELOAD live minions=" + active.Length);
                    PumpMinionVfx();
                    return;
                }
            }

            PumpMinionVfx();
            if (!_lookConfig.Ghost || _lookConfig.RefreshSeconds == 0 || now < _nextLookRefresh) return;
            _nextLookRefresh = now + _lookConfig.RefreshSeconds * 1000d;
            foreach (var state in LookStates.Values) ApplyLook(state.Component, refresh: true);
        }

        private static bool BeforeAddBlood(CharacterBloodAmount __instance)
        {
            try
            {
                if (!_enabled || _lookConfig.Blood || __instance == null) return true;
                var view = __instance.CharacterView;
                if (view == null) return true;
                ulong entity = view.EntityRef.Raw;
                if (!Minions.ContainsKey(entity)) return true;
                if (++_bloodSkips == _nextBloodLog)
                {
                    Write($"blood SKIP minion entity={entity} total={_bloodSkips}");
                    _nextBloodLog *= 10;
                }
                return false;
            }
            catch (Exception e) { Error("look blood", e); return true; }
        }
    }
}
