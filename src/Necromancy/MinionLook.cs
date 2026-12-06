using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;
using CharacterBloodAmount = Il2Cpp.CharacterBloodAmount;
using EntityView = Il2CppMoon.Forsaken.EntityView;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private const ShaderApi.Flags LookFlags = ShaderApi.Flags.UsePropertyBlockInEditMode;
        private static readonly Dictionary<IntPtr, LookState> LookStates = new();
        private static readonly RendererLookOwnership<LookState, RendererOriginals> RendererOwners = new();
        private static long _lookOrder;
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
        private static bool _lookPropIdsInitialized;
        private static int _idTint, _idOverlay1Color, _idEffectColor, _idEmissiveColor;
        private static int _idEffectAmount, _idEffectLocalYAddOpacity, _idDitheredAlpha;
        private static readonly Dictionary<int, ShaderNameInfo> ShaderNameCache = new();
        private static readonly List<KeyValuePair<IntPtr, LookState>> PumpLookScratch = new();
        private static readonly List<LookState> PumpRepairScratch = new();
        private static MaterialPropertyBlock _extraBlock;

        private sealed record LookState(RaisedMinionVisualEffect Component, ulong Entity, int ViewId, string Profile)
        {
            internal readonly long Order = ++_lookOrder;
            internal readonly List<GameObject> VfxClones = new();
            internal readonly List<Material> VfxMaterials = new();
            internal readonly MinionLookModelTracker ModelTracker = new();
            internal long NextModelCheck;
            internal bool VfxAttached;
            internal int VfxAttempts;
            internal bool Disabling, ReportedKeep;
            internal string RemoveReason;
        }

        private static MinionLookProfile ProfileFor(string name) =>
            name == "boss" ? _lookConfig.Boss : name == "revive" ? _lookConfig.Revive : _lookConfig.Raise;

        private sealed record RendererOriginals(Renderer Renderer)
        {
            internal LookMaterialSlot[] Materials = Array.Empty<LookMaterialSlot>();
            internal readonly LookMaterialBaselines<LookOriginal> Originals = new();
            internal readonly List<LookExtraOriginal> ExtraOriginals = new();
            internal readonly Dictionary<(int Slot, int Property), bool> SyntheticExtra = new();
            internal bool DisabledBloodDecal;
            internal bool ClearedBlock;
        }

        private readonly record struct LookMaterialSlot(Material Material, int ShaderId);

        private sealed class LookOriginal
        {
            internal readonly Material Material;
            internal readonly ShaderPropertyIdColor? ColorProperty;
            internal readonly ShaderPropertyIdFloat FloatProperty;
            internal readonly Color Color;
            internal readonly float Float;
            internal bool Written;
            internal Color LastColor;
            internal float LastFloat;

            internal LookOriginal(Material material, ShaderPropertyIdColor? colorProperty,
                ShaderPropertyIdFloat floatProperty, Color color, float number)
            {
                Material = material;
                ColorProperty = colorProperty;
                FloatProperty = floatProperty;
                Color = color;
                Float = number;
            }
        }

        private readonly record struct LookExtraOriginal(
            int MaterialIndex, int PropertyId, bool IsVector, bool HadOverride, float Float, Vector4 Vector);

        private static void InstallMinionLook(HarmonyLib.Harmony harmony)
        {
            _lookPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWNecromancyLook.cfg");
            LoadMinionLook(startup: true);
            long now = Environment.TickCount64;
            _nextLookCheck = now + MinionLookPolicy.ConfigPollIntervalMs;
            _nextLookRefresh = now + _lookConfig.RefreshSeconds * 1000d;
            Patch(harmony, typeof(RaisedMinionVisualEffect), "RemoveTintEffect", Type.EmptyTypes, nameof(AfterRemoveTint));
            PatchPrefix(harmony, typeof(RaisedMinionVisualEffect), "RemoveTintEffect", Type.EmptyTypes, nameof(BeforeRemoveTint), typeof(void));
            PatchPrefix(harmony, typeof(RaisedMinionVisualEffect), "OnDisable", Type.EmptyTypes, nameof(BeforeLookDisable), typeof(void));
            Patch(harmony, typeof(RaisedMinionVisualEffect), "OnDisable", Type.EmptyTypes, nameof(AfterLookDisable));
            Patch(harmony, typeof(EntityView), "BindToEntity", new[] { typeof(Frame), typeof(EntityRef), typeof(Il2CppMoon.ViewSynchronization.EntityViewState) }, nameof(AfterLookViewBound));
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

        private static bool ApplyLook(RaisedMinionVisualEffect component, bool refresh = false,
            List<Renderer> currentRenderers = null, HashSet<IntPtr> currentStockSet = null,
            IReadOnlyList<MinionLookRendererModel> currentModel = null)
        {
            try
            {
                if (component == null || !component.m_effectApplied) return false;
                IntPtr key = component.Pointer;
                var view = component.m_entityView;
                ulong entity = view?.EntityRef.Raw ?? 0;
                if (entity == 0) return false;
                bool first = !LookStates.TryGetValue(key, out var state);
                if (!first && (state.Entity != entity || state.ViewId != view.GetInstanceID()))
                {
                    if (refresh) return false;
                    RestoreMinionLook(key, "rebind", state.Entity);
                    first = true;
                }
                if (first)
                {
                    long action = component.m_raiseActionGuid.Value;
                    string name = MinionLookPolicy.ProfileName(IsPrivateBossAction(action), action == NecromancyPolicy.ReviveAction);
                    // Track stock components too, so hot reload can switch live minions back to ghost.
                    LookStates.Add(key, state = new LookState(component, entity, view.GetInstanceID(), name));
                }
                if (!_lookConfig.Ghost) return false;
                // A dying minion fades out through the same dithered alpha; a timed rewrite would pop it back in.
                bool dead = component.m_entityView?.TryCast<CharacterView>() is { IsDead: true };
                if (refresh && dead) return false;
                var profile = ProfileFor(state.Profile);
                if (!refresh && !dead && _lookConfig.Vfx)
                {
                    if (_vfxPrefab == null) RequestMinionVfxPrefab();
                    else if (!state.VfxAttached) AttachMinionVfx(state, profile);
                }
                var renderers = currentRenderers;
                var stockSet = currentStockSet;
                if (renderers == null || stockSet == null)
                    renderers = CollectLookRenderers(component, state.VfxClones, out stockSet);
                var model = currentModel ?? CaptureLookModel(renderers);
                ReleaseMissingLookRenderers(state, renderers);
                var written = first && ++_lookApplyLogs <= 150 ? new Dictionary<string, string>() : null;
                int skipped = 0, clearedMpb = 0, bloodDecals = 0;
                var skippedShaders = written != null ? new SortedDictionary<string, int>(StringComparer.Ordinal) : null;
                foreach (var renderer in renderers)
                {
                    if (renderer == null) continue;
                    bool fromStock = stockSet.Contains(renderer.Pointer);
                    bool bloodDecal = !_lookConfig.Blood && HasBloodDecalShader(renderer);
                    bool character = HasBaseCharacterShader(renderer, out string skippedReason);
                    if (!fromStock && !bloodDecal && !character)
                    {
                        int id = renderer.GetInstanceID();
                        if (ReferenceEquals(RendererOwners.OwnerOf(id), state))
                            RendererOwners.Release(state, candidate => candidate == id, previous => RestoreLookRenderer(previous));
                        ++skipped;
                        if (skippedShaders != null)
                            skippedShaders[skippedReason] = skippedShaders.TryGetValue(skippedReason, out int n) ? n + 1 : 1;
                        continue;
                    }
                    var saved = ClaimLookRenderer(state, renderer);
                    if (saved == null) continue;
                    if (saved.DisabledBloodDecal && !bloodDecal)
                    {
                        renderer.enabled = true;
                        saved.DisabledBloodDecal = false;
                    }
                    if (fromStock)
                    {
                        // Clear stock ApplyTintEffect's whole-renderer purple MPB on stock m_renderers targets.
                        renderer.SetPropertyBlock(null);
                        saved.ClearedBlock = true;
                        ++clearedMpb;
                    }
                    if (bloodDecal)
                    {
                        if (renderer.enabled)
                        {
                            renderer.enabled = false;
                            saved.DisabledBloodDecal = true;
                            ++bloodDecals;
                        }
                        ++skipped;
                        if (skippedShaders != null)
                            skippedShaders["forsaken/baseDecalDeferredBloodExperimental(off)"] =
                                skippedShaders.TryGetValue("forsaken/baseDecalDeferredBloodExperimental(off)", out int dn) ? dn + 1 : 1;
                        continue;
                    }
                    if (!character)
                    {
                        ++skipped;
                        if (skippedShaders != null)
                            skippedShaders[skippedReason] = skippedShaders.TryGetValue(skippedReason, out int n) ? n + 1 : 1;
                        continue;
                    }
                    RefreshLookMaterials(saved, instantiate: true);
                    if (!fromStock)
                    {
                        // Clear any whole-renderer MPB on scanned baseCharacter equipment/weapon renderers without
                        // touching unrelated TrailRenderers or non-blood decals.
                        renderer.SetPropertyBlock(null);
                        saved.ClearedBlock = true;
                        ++clearedMpb;
                    }

                    SetColor(saved, renderer, ShaderPropertyIdColor.Tint, profile.Tint);
                    SetColor(saved, renderer, ShaderPropertyIdColor.Overlay1Color, profile.Overlay);
                    SetColor(saved, renderer, ShaderPropertyIdColor.EffectColor, profile.EffectColor);
                    SetColor(saved, renderer, ShaderPropertyIdColor.EmissiveColor, profile.Emissive);
                    SetFloat(saved, renderer, ShaderPropertyIdFloat.EffectAmount, profile.EffectAmount);
                    SetFloat(saved, renderer, ShaderPropertyIdFloat.EffectLocalYAddOpacity, profile.EffectLocalY);
                    SetFloat(saved, renderer, ShaderPropertyIdFloat.DitheredAlpha, profile.DitheredAlpha);
                    if (HasExtraProperties(profile)) ApplyExtraProperties(renderer, saved, profile, written);
                }
                if (written != null)
                    Write($"look APPLY go={component.gameObject.name} profile={state.Profile} entity={entity} renderers={renderers.Count} clearedMpb={clearedMpb} bloodDecalsOff={bloodDecals} skipped={skipped} written=[{string.Join(" ", written.Values)}] skippedShaders=[{string.Join(", ", skippedShaders.Select(p => p.Key + " x" + p.Value))}]");
                // Scheduled writes pass their exact scan; their shared dispatcher accepts it on success.
                // A stock ApplyTintEffect hook owns its initial/direct acceptance here instead.
                if (currentModel == null) state.ModelTracker.Accept(model);
                return true;

                void SetColor(RendererOriginals saved, Renderer renderer, ShaderPropertyIdColor property, LookColor? setting)
                {
                    if (setting is not LookColor value || !ShaderApi.HasColorProperty(renderer, property)) return;
                    int id = LookPropertyId(property);
                    var originals = new List<LookOriginal>();
                    for (int i = 0; i < saved.Materials.Length; ++i)
                    {
                        var material = saved.Materials[i].Material;
                        if (material != null && material.HasColor(id))
                            originals.Add(saved.Originals.Capture(i, id, MaterialIdentity(saved.Materials[i]),
                                () => new LookOriginal(material, property, default, material.GetColor(id), 0)));
                    }
                    var ghost = new Color(value.R, value.G, value.B, value.A);
                    ShaderApi.SetColor(renderer, property, ghost, LookFlags);
                    foreach (var original in originals)
                    {
                        original.Written = true;
                        original.LastColor = original.Material.GetColor(id);
                    }
                    if (written != null) written[property.ToString()] = FormattableString.Invariant($"{property}={value.R},{value.G},{value.B},{value.A}");
                }

                void SetFloat(RendererOriginals saved, Renderer renderer, ShaderPropertyIdFloat property, float? setting)
                {
                    if (setting is not float value || !ShaderApi.HasProperty(renderer, property)) return;
                    int id = LookPropertyId(property);
                    var originals = new List<LookOriginal>();
                    for (int i = 0; i < saved.Materials.Length; ++i)
                    {
                        var material = saved.Materials[i].Material;
                        if (material != null && material.HasFloat(id))
                            originals.Add(saved.Originals.Capture(i, id, MaterialIdentity(saved.Materials[i]),
                                () => new LookOriginal(material, null, property, default, material.GetFloat(id))));
                    }
                    ShaderApi.SetFloat(renderer, property, value, LookFlags);
                    foreach (var original in originals)
                    {
                        original.Written = true;
                        original.LastFloat = original.Material.GetFloat(id);
                    }
                    if (written != null) written[property.ToString()] = FormattableString.Invariant($"{property}={value}");
                }
            }
            catch (Exception e) { VisualError("look apply", e); return false; }
        }

        // Only active hierarchy children define the current model. Native m_renderers can retain
        // a pooled/replaced renderer; use that array only to identify stock targets in this scan.
        private static List<Renderer> CollectLookRenderers(RaisedMinionVisualEffect component, List<GameObject> vfxClones, out HashSet<IntPtr> stockSet)
        {
            var list = new List<Renderer>(16);
            var seen = new HashSet<IntPtr>();
            var stockPointers = new HashSet<IntPtr>();
            LookStates.TryGetValue(component.Pointer, out var scanningState);
            void TryAdd(Renderer r)
            {
                if (r == null) return;
                if (!seen.Add(r.Pointer)) return;
                if (r.TryCast<ParticleSystemRenderer>() != null) return;
                // A parent view can still enumerate a successor's equipment. Exclude it from
                // the accepted model too, so release by that successor makes the model change again.
                if (BelongsToOtherView(r, component, scanningState, RendererOwners.OwnerOf(r.GetInstanceID()))) return;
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
                foreach (var r in stock)
                    if (r != null) stockPointers.Add(r.Pointer);
            var scanned = component.gameObject.GetComponentsInChildren<Renderer>(false);
            if (scanned != null)
                foreach (var r in scanned) TryAdd(r);
            stockPointers.IntersectWith(list.Select(r => r.Pointer));
            stockSet = stockPointers;
            return list;
        }

        private static IReadOnlyList<MinionLookRendererModel> CaptureLookModel(List<Renderer> renderers)
        {
            var model = new List<MinionLookRendererModel>(renderers.Count);
            foreach (var renderer in renderers)
            {
                var materials = renderer.sharedMaterials;
                var pointers = new MinionLookMaterialModel[materials?.Length ?? 0];
                for (int i = 0; i < pointers.Length; ++i)
                {
                    var material = materials[i];
                    var shader = material != null ? material.shader : null;
                    pointers[i] = new MinionLookMaterialModel(material != null ? material.Pointer.ToInt64() : 0,
                        shader != null ? shader.Pointer.ToInt64() : 0);
                }
                model.Add(new MinionLookRendererModel(renderer.Pointer.ToInt64(), pointers));
            }
            return model;
        }

        private static bool StillBound(LookState state)
        {
            var view = state.Component != null ? state.Component.m_entityView : null;
            return view != null && view.EntityRef.Raw == state.Entity && view.GetInstanceID() == state.ViewId;
        }

        private static unsafe void RepairLookModel(LookState state, long now, bool refreshDue = false)
        {
            if (!_lookConfig.Ghost || !refreshDue && now < state.NextModelCheck) return;
            state.NextModelCheck = now + MinionLookPolicy.ModelCheckIntervalMs;
            var component = state.Component;
            if (component == null || !component.isActiveAndEnabled || !component.m_effectApplied ||
                !StillBound(state) ||
                component.m_entityView.TryCast<CharacterView>() is { IsDead: true }) return;
            // Preserve the existing timed refresh path even while a verified frame is unavailable.
            // Model-only repairs require confirmed permission to avoid coloring an ordinary pooled view.
            if (!refreshDue && VerifiedTint(component.m_entityView.EntityRef) == null) return;
            try
            {
                var renderers = CollectLookRenderers(component, state.VfxClones, out var stockSet);
                var model = CaptureLookModel(renderers);
                state.ModelTracker.ApplyIfNeeded(model, refreshDue,
                    () => ApplyLook(component, refresh: true, renderers, stockSet, model));
            }
            catch (Exception e) { VisualError("look model repair", e); }
        }

        private static ShaderNameInfo ClassifyShader(Shader shader)
        {
            if (shader == null) return default;
            int id = shader.GetInstanceID();
            if (ShaderNameCache.TryGetValue(id, out var cached)) return cached;
            var info = MinionLookPolicy.ClassifyShaderName(shader.name);
            if (ShaderNameCache.Count >= 512) ShaderNameCache.Clear();
            ShaderNameCache[id] = info;
            return info;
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
                    if (shader != null && ClassifyShader(shader).IsBloodDecal)
                        return true;
                }
                return false;
            }
            var m = renderer.sharedMaterial;
            var s = m != null ? m.shader : null;
            return s != null && ClassifyShader(s).IsBloodDecal;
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
                    var info = ClassifyShader(shader);
                    if (info.IsBaseCharacter)
                    {
                        skippedReason = null;
                        return true;
                    }
                    firstShader ??= info.Name;
                }
            }
            else
            {
                var material = renderer.sharedMaterial;
                var shader = material != null ? material.shader : null;
                if (shader != null)
                {
                    var info = ClassifyShader(shader);
                    if (info.IsBaseCharacter)
                    {
                        skippedReason = null;
                        return true;
                    }
                    firstShader = info.Name;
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

        private static void ApplyExtraProperties(Renderer renderer, RendererOriginals saved, MinionLookProfile profile, Dictionary<string, string> written)
        {
            var materials = saved.Materials;
            if (materials == null || materials.Length == 0) return;
            EnsureExtraPropertyIds();
            _extraBlock ??= new MaterialPropertyBlock();

            for (int i = 0; i < materials.Length; i++)
            {
                var mat = materials[i].Material;
                var shader = mat != null ? mat.shader : null;
                if (shader == null || !ClassifyShader(shader).IsBaseCharacter) continue;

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
                if (!saved.ExtraOriginals.Exists(o => !o.IsVector && o.PropertyId == propId && o.MaterialIndex == matIndex))
                {
                    bool overridePresent = _extraBlock.HasFloat(propId) && !saved.SyntheticExtra.ContainsKey((matIndex, propId));
                    float original = overridePresent ? _extraBlock.GetFloat(propId) : mat.GetFloat(propId);
                    saved.ExtraOriginals.Add(new LookExtraOriginal(matIndex, propId, false, overridePresent, original, default));
                }
                _extraBlock.SetFloat(propId, value);
                changed = true;
                if (written != null) written[label] = FormattableString.Invariant($"{label}={value}");
            }

            void WriteExtraVector(Material mat, int matIndex, int propId, string label, LookVector4? setting, ref bool changed)
            {
                if (setting is not LookVector4 value || !mat.HasVector(propId)) return;
                if (!saved.ExtraOriginals.Exists(o => o.IsVector && o.PropertyId == propId && o.MaterialIndex == matIndex))
                {
                    bool overridePresent = _extraBlock.HasVector(propId) && !saved.SyntheticExtra.ContainsKey((matIndex, propId));
                    Vector4 original = overridePresent ? _extraBlock.GetVector(propId) : mat.GetVector(propId);
                    saved.ExtraOriginals.Add(new LookExtraOriginal(matIndex, propId, true, overridePresent, 0f, original));
                }
                _extraBlock.SetVector(propId, new Vector4(value.X, value.Y, value.Z, value.W));
                changed = true;
                if (written != null) written[label] = FormattableString.Invariant($"{label}={value.X},{value.Y},{value.Z},{value.W}");
            }
        }

        private static void EnsureLookPropertyIds()
        {
            if (_lookPropIdsInitialized) return;
            _idTint = Shader.PropertyToID("_Tint");
            _idOverlay1Color = Shader.PropertyToID("_Overlay1Color");
            _idEffectColor = Shader.PropertyToID("_EffectColor");
            _idEmissiveColor = Shader.PropertyToID("_EmissiveColor");
            _idEffectAmount = Shader.PropertyToID("_EffectAmount");
            _idEffectLocalYAddOpacity = Shader.PropertyToID("_EffectLocalYAddOpacity");
            _idDitheredAlpha = Shader.PropertyToID("_DitheredAlpha");
            _lookPropIdsInitialized = true;
        }

        private static int LookPropertyId(ShaderPropertyIdColor property)
        {
            EnsureLookPropertyIds();
            return property switch
            {
                ShaderPropertyIdColor.Tint => _idTint,
                ShaderPropertyIdColor.Overlay1Color => _idOverlay1Color,
                ShaderPropertyIdColor.EffectColor => _idEffectColor,
                ShaderPropertyIdColor.EmissiveColor => _idEmissiveColor,
                _ => throw new ArgumentOutOfRangeException(nameof(property))
            };
        }

        private static int LookPropertyId(ShaderPropertyIdFloat property)
        {
            EnsureLookPropertyIds();
            return property switch
            {
                ShaderPropertyIdFloat.EffectAmount => _idEffectAmount,
                ShaderPropertyIdFloat.EffectLocalYAddOpacity => _idEffectLocalYAddOpacity,
                ShaderPropertyIdFloat.DitheredAlpha => _idDitheredAlpha,
                _ => throw new ArgumentOutOfRangeException(nameof(property))
            };
        }

        private static void RestoreMaterialOriginal(LookOriginal original)
        {
            var material = original.Material;
            if (material == null) return;
            if (original.ColorProperty is ShaderPropertyIdColor color)
            {
                int id = LookPropertyId(color);
                if (material.HasColor(id) && LookMaterialRestorePolicy.ShouldRestore(original.Written, material.GetColor(id), original.LastColor))
                    material.SetColor(id, original.Color);
            }
            else
            {
                int id = LookPropertyId(original.FloatProperty);
                if (material.HasFloat(id) && LookMaterialRestorePolicy.ShouldRestore(original.Written, material.GetFloat(id), original.LastFloat))
                    material.SetFloat(id, original.Float);
            }
        }

        private static LookMaterialIdentity MaterialIdentity(LookMaterialSlot slot) =>
            new(slot.Material != null ? slot.Material.GetInstanceID() : 0, slot.ShaderId);

        private static void RestoreExtraOriginal(Renderer renderer, LookExtraOriginal original, Material currentMaterial)
        {
            _extraBlock ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_extraBlock, original.MaterialIndex);
            if (original.IsVector)
            {
                Vector4 value = !original.HadOverride && currentMaterial != null && currentMaterial.HasVector(original.PropertyId)
                    ? currentMaterial.GetVector(original.PropertyId) : original.Vector;
                _extraBlock.SetVector(original.PropertyId, value);
            }
            else
            {
                float value = !original.HadOverride && currentMaterial != null && currentMaterial.HasFloat(original.PropertyId)
                    ? currentMaterial.GetFloat(original.PropertyId) : original.Float;
                _extraBlock.SetFloat(original.PropertyId, value);
            }
            renderer.SetPropertyBlock(_extraBlock, original.MaterialIndex);
        }

        private static void ResetSyntheticExtra(Renderer renderer, int slot, int property, bool vector, Material material)
        {
            if (material == null || (vector ? !material.HasVector(property) : !material.HasFloat(property))) return;
            _extraBlock ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_extraBlock, slot);
            if (vector) _extraBlock.SetVector(property, material.GetVector(property));
            else _extraBlock.SetFloat(property, material.GetFloat(property));
            renderer.SetPropertyBlock(_extraBlock, slot);
        }

        private static void RefreshLookMaterials(RendererOriginals saved, bool instantiate)
        {
            var renderer = saved.Renderer;
            if (renderer == null) return;
            // Use private instances only for writes. Cleanup must not instantiate an ordinary successor's materials.
            var live = instantiate ? renderer.materials : renderer.sharedMaterials;
            var current = new LookMaterialSlot[live?.Length ?? 0];
            for (int i = 0; i < current.Length; ++i)
            {
                var material = live[i];
                var shader = material != null ? material.shader : null;
                current[i] = new LookMaterialSlot(material, shader != null ? shader.GetInstanceID() : 0);
            }
            saved.Originals.Rebase(current.Select(MaterialIdentity).ToArray(), original =>
            {
                try { RestoreMaterialOriginal(original); }
                catch (Exception e) { VisualError("look restore old material", e); }
            });
            for (int i = 0; i < System.Math.Max(saved.Materials.Length, current.Length); ++i)
            {
                var previous = i < saved.Materials.Length ? saved.Materials[i] : default;
                bool changed = i >= saved.Materials.Length || i >= current.Length || previous.Material == null || current[i].Material == null ||
                    previous.Material.GetInstanceID() != current[i].Material.GetInstanceID() ||
                    previous.ShaderId != current[i].ShaderId;
                if (!changed) continue;
                var retired = saved.ExtraOriginals.Where(o => o.MaterialIndex == i).ToArray();
                if (i < current.Length)
                {
                    foreach (var original in retired)
                    {
                        try { RestoreExtraOriginal(renderer, original, current[i].Material); }
                        catch (Exception e) { VisualError("look restore old extra", e); }
                    }
                    foreach (var synthetic in saved.SyntheticExtra.Where(p => p.Key.Slot == i &&
                        !retired.Any(o => o.PropertyId == p.Key.Property)).ToArray())
                    {
                        try { ResetSyntheticExtra(renderer, i, synthetic.Key.Property, synthetic.Value, current[i].Material); }
                        catch (Exception e) { VisualError("look reset synthetic extra", e); }
                    }
                }
                foreach (var original in retired)
                {
                    if (original.HadOverride) saved.SyntheticExtra.Remove((i, original.PropertyId));
                    else saved.SyntheticExtra[(i, original.PropertyId)] = original.IsVector;
                }
                saved.ExtraOriginals.RemoveAll(o => o.MaterialIndex == i);
            }
            saved.Materials = current;
        }

        private static RendererOriginals ClaimLookRenderer(LookState state, Renderer renderer)
        {
            int id = renderer.GetInstanceID();
            var previous = RendererOwners.OwnerOf(id);
            if (previous != null && !ReferenceEquals(previous, state) && previous.Component != null)
            {
                if (BelongsToOtherView(renderer, state.Component, state, previous)) return null;
                ForgetNativeRenderer(previous.Component, id);
            }
            return RendererOwners.Claim(id, state, () => new RendererOriginals(renderer));
        }

        private static bool BelongsToOtherView(Renderer renderer, RaisedMinionVisualEffect component, LookState state, LookState previous)
        {
            if (previous?.Component == null || previous.Component.Pointer == component.Pointer) return false;
            var oldRoot = previous.Component.transform;
            var newRoot = component.transform;
            // An enclosing or older overlapping view must not take its successor's equipment back.
            if (oldRoot.Pointer == newRoot.Pointer) return state != null && previous.Order > state.Order;
            return oldRoot.IsChildOf(newRoot) && renderer.transform.IsChildOf(oldRoot);
        }

        private static void ForgetNativeRenderer(RaisedMinionVisualEffect component, int id) =>
            FilterNativeRenderers(component, r => r.GetInstanceID() != id);

        private static void FilterNativeRenderers(RaisedMinionVisualEffect component, Predicate<Renderer> keep)
        {
            var stock = component.m_renderers;
            if (stock == null) return;
            List<Renderer> filtered = null;
            for (int i = 0; i < stock.Length; ++i)
            {
                var renderer = stock[i];
                if (renderer != null && keep(renderer)) { filtered?.Add(renderer); continue; }
                if (filtered != null) continue;
                filtered = new List<Renderer>(stock.Length);
                for (int j = 0; j < i; ++j) filtered.Add(stock[j]);
            }
            // Native removal treats a null cache as an early return before clearing its applied flag.
            if (filtered != null) component.m_renderers = new Il2CppReferenceArray<Renderer>(filtered.ToArray());
        }

        private static void FenceNativeApply(RaisedMinionVisualEffect component)
        {
            if (!_lookConfig.Ghost || !RendererOwners.HasOwners) return;
            // Collect before the original writes so a fresh native cache is filtered too.
            if (component.m_renderers == null) component.CollectRenderers();
            LookStates.TryGetValue(component.Pointer, out var state);
            var root = component.transform;
            FilterNativeRenderers(component, r => r.transform.IsChildOf(root) &&
                !BelongsToOtherView(r, component, state, RendererOwners.OwnerOf(r.GetInstanceID())));
        }

        private static void ReleaseMissingLookRenderers(LookState state, List<Renderer> renderers)
        {
            var current = new HashSet<int>(renderers.Where(r => r != null).Select(r => r.GetInstanceID()));
            RendererOwners.Release(state, id => !current.Contains(id), saved =>
            {
                if (saved.Renderer != null) ForgetNativeRenderer(state.Component, saved.Renderer.GetInstanceID());
                RestoreLookRenderer(saved);
            });
        }

        private static int RestoreLookRenderer(RendererOriginals saved)
        {
            var renderer = saved.Renderer;
            if (renderer != null) RefreshLookMaterials(saved, instantiate: false);
            int restored = 0;
            saved.Originals.Release(original =>
            {
                try
                {
                    RestoreMaterialOriginal(original);
                    ++restored;
                }
                catch (Exception e) { VisualError("look restore", e); }
            });
            if (renderer == null) return restored;
            if (saved.ExtraOriginals.Count > 0)
            {
                _extraBlock ??= new MaterialPropertyBlock();
                int slots = saved.Materials.Length;
                foreach (var original in saved.ExtraOriginals)
                {
                    if (original.MaterialIndex >= slots) continue;
                    try
                    {
                        RestoreExtraOriginal(renderer, original, saved.Materials[original.MaterialIndex].Material);
                        ++restored;
                    }
                    catch (Exception e) { VisualError("look restore extra", e); }
                }
            }
            if (saved.DisabledBloodDecal)
            {
                try { renderer.enabled = true; ++restored; }
                catch (Exception e) { VisualError("look restore decal", e); }
            }
            if (saved.ClearedBlock)
            {
                try { renderer.SetPropertyBlock(null); }
                catch (Exception e) { VisualError("look clear mpb", e); }
            }
            return restored;
        }

        private static void RestoreMinionLook(IntPtr key, string reason, ulong? expectedEntity = null, int? expectedViewId = null, bool retiring = true)
        {
            if (!LookStates.TryGetValue(key, out var state) || (expectedEntity.HasValue && state.Entity != expectedEntity.Value)) return;
            if (expectedViewId.HasValue && expectedViewId.Value != state.ViewId) return;
            // Plugin-driven retirement may precede Unity OnDisable. After restoring the last owner,
            // the stock removal must not write transparent black over its restored property blocks.
            if (retiring && state.Component != null && state.Component.m_effectApplied)
                FilterNativeRenderers(state.Component, r => !ReferenceEquals(RendererOwners.OwnerOf(r.GetInstanceID()), state));
            int restored = 0;
            RendererOwners.Release(state, _ => true, saved => restored += RestoreLookRenderer(saved));
            CleanupMinionVfx(state);
            LookStates.Remove(key);
            if (++_lookRestoreLogs <= 150 && state.Component != null)
                Write($"look RESTORE go={state.Component.gameObject.name} properties={restored} entity={state.Entity} source={reason}");
        }

        private static Frame VerifiedLookFrame()
        {
            var view = ViewFrame.Active;
            return view != null && !view.IsDisposed ? view.GetQtnVerified() : null;
        }

        private static bool? VerifiedRaisedLookEntity(ulong raw)
        {
            var frame = VerifiedLookFrame();
            if (frame == null) return null;
            return EntityRefExtensions.Has<RaisedMinionComponent>(new EntityRef { Raw = raw }, frame);
        }

        // Read the confirmed frame only while handling the current binding. Never cache a simulation pointer.
        private static unsafe RaisedMinionComponent* VerifiedTint(EntityRef entity)
        {
            var frame = VerifiedLookFrame();
            if (frame == null || !EntityRefExtensions.Has<RaisedMinionComponent>(entity, frame)) return null;
            var raised = EntityRefExtensions.Get<RaisedMinionComponent>(entity, frame);
            return raised != null && raised->ApplyTintOverlay.Value > 0 ? raised : null;
        }

        private static unsafe void RepairVerifiedLook(RaisedMinionVisualEffect component)
        {
            if (!_lookConfig.Ghost || component == null || !component.isActiveAndEnabled) return;
            var view = component.m_entityView;
            // IsBoundToEntity aliases the predicted-frame flag. Unbind clears EntityRef itself.
            if (view == null || !view.EntityRef.IsValid || view.TryCast<CharacterView>() is { IsDead: true }) return;
            var entity = view.EntityRef;
            if (component.m_effectApplied && LookStates.TryGetValue(component.Pointer, out var state) &&
                state.Entity == entity.Raw && state.ViewId == view.GetInstanceID())
            {
                RepairLookModel(state, Environment.TickCount64);
                return;
            }
            // Let the stock path handle its own initialization when prediction already has the component.
            if (!component.m_effectApplied && view.IsBoundToEntityInPredictedFrame && view.PredictedFrame is { } predicted &&
                EntityRefExtensions.Has<RaisedMinionComponent>(entity, predicted)) return;
            var raised = VerifiedTint(entity);
            if (raised == null) return;
            // Mirror the inputs that the native LateUpdate would take from a predicted component.
            // This also handles a view which returns from the pool while prediction still lacks it.
            component.m_tintColor = new Color(raised->TintColorR.RawValue / 65536f, raised->TintColorG.RawValue / 65536f,
                raised->TintColorB.RawValue / 65536f, raised->TintColorA.RawValue / 65536f);
            component.m_raiseActionGuid = raised->RaiseActionGuid;
            component.ApplyTintEffect();
            if (component.m_effectApplied && !LookStates.ContainsKey(component.Pointer)) ApplyLook(component);
        }

        private static void AfterLookViewBound(EntityView __instance, EntityRef __1)
        {
            if (!_enabled || _visualsDisabled || __instance == null || !__1.IsValid) return;
            try
            {
                NotifyBoundRiseView(__instance, __1.Raw);
                if (_visualsOn) ObserveBoundLookView(__instance, __1.Raw);
            }
            catch (Exception e) { VisualError("look view bound", e); }
        }

        private static void BeforeLookDisable(RaisedMinionVisualEffect __instance)
        {
            if (__instance != null && LookStates.TryGetValue(__instance.Pointer, out var state)) state.Disabling = true;
        }

        private static void AfterLookDisable(RaisedMinionVisualEffect __instance)
        {
            // OnDisable skips native removal if its applied flag was already cleared.
            try { if (__instance != null) RestoreMinionLook(__instance.Pointer, "OnDisable"); }
            catch (Exception e) { VisualError("look disable", e); }
        }

        private static unsafe bool BeforeRemoveTint(RaisedMinionVisualEffect __instance)
        {
            try
            {
                if (__instance == null) return true;
                LookStates.TryGetValue(__instance.Pointer, out var state);
                // RemoveAddedEffect can already have retired the managed state before Unity invokes OnDisable.
                if (RendererOwners.HasOwners)
                    FilterNativeRenderers(__instance, r => RendererOwners.MayRemoveNative(r.GetInstanceID(), state));
                if (state == null) return true;
                // Leave a reason for the postfix only if native removal actually runs.
                state.RemoveReason = state.Disabling ? "OnDisable" : "LateUpdate";
                var view = __instance.m_entityView;
                if (view == null || !view.IsBoundToEntity) return true;
                var entity = view.EntityRef;
                bool live = __instance.isActiveAndEnabled && view.TryCast<CharacterView>() is not { IsDead: true };
                if (!MinionLookPolicy.KeepTintOnRemove(_enabled && !_visualsDisabled && _lookConfig.Ghost, state.Disabling, live,
                    state.Entity, entity.Raw, !state.Disabling && live && VerifiedTint(entity) != null)) return true;
                state.RemoveReason = null;
                if (!state.ReportedKeep)
                {
                    state.ReportedKeep = true;
                    Write($"look KEEP entity={entity.Raw} source=LateUpdate predicted=missing verified=raised");
                }
                return false;
            }
            catch (Exception e) { VisualError("look verify removal", e); return true; }
        }

        private static void AfterRemoveTint(RaisedMinionVisualEffect __instance)
        {
            try
            {
                if (__instance != null && LookStates.TryGetValue(__instance.Pointer, out var state) && state.RemoveReason != null)
                    RestoreMinionLook(__instance.Pointer, state.RemoveReason, state.Entity);
            }
            catch (Exception e) { VisualError("look remove tint", e); }
        }

        private static void PumpMinionLook(long now)
        {
            if (LookStates.Count > 0)
            {
                PumpLookScratch.Clear();
                PumpLookScratch.AddRange(LookStates);
                foreach (var pair in PumpLookScratch)
                    if (pair.Value.Component == null)
                    {
                        RestoreMinionLook(pair.Key, "destroyed");
                    }
                    else if (!StillBound(pair.Value))
                        RestoreMinionLook(pair.Key, "rebind", pair.Value.Entity);
                PumpLookScratch.Clear();
            }

            if (now >= _nextLookCheck)
            {
                _nextLookCheck = now + MinionLookPolicy.ConfigPollIntervalMs;
                if (LoadMinionLook(startup: false))
                {
                    PumpLookScratch.Clear();
                    PumpLookScratch.AddRange(LookStates);
                    foreach (var pair in PumpLookScratch) RestoreMinionLook(pair.Key, "config-reload", retiring: false);
                    foreach (var pair in PumpLookScratch)
                        if (StillBound(pair.Value))
                            ApplyLook(pair.Value.Component);
                    int reloadedCount = PumpLookScratch.Count;
                    PumpLookScratch.Clear();
                    _nextLookRefresh = now + _lookConfig.RefreshSeconds * 1000d;
                    Write("look RELOAD live minions=" + reloadedCount);
                    PumpMinionVfx();
                    return;
                }
            }

            PumpMinionVfx();
            if (LookStates.Count == 0) return;
            // Model replacement repair remains active when periodic tint refresh is disabled.
            bool refreshDue = MinionLookModelTracker.RefreshDue(_lookConfig.RefreshSeconds, now, _nextLookRefresh);
            if (refreshDue) _nextLookRefresh = now + _lookConfig.RefreshSeconds * 1000d;
            PumpRepairScratch.Clear();
            PumpRepairScratch.AddRange(LookStates.Values);
            foreach (var state in PumpRepairScratch) RepairLookModel(state, now, refreshDue);
            PumpRepairScratch.Clear();
        }

        private static bool BeforeAddBlood(CharacterBloodAmount __instance)
        {
            try
            {
                if (!_enabled || _visualsDisabled || _lookConfig.Blood || __instance == null) return true;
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
            catch (Exception e) { VisualError("look blood", e); return true; }
        }
    }
}
