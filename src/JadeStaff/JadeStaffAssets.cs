#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityMesh = UnityEngine.Mesh;
using UnityObject = UnityEngine.Object;

namespace NRFWJadeStaff
{
    internal sealed class JadeLoadedMaterialSet
    {
        internal string Slot { get; init; } = "";
        internal Texture2D? BaseColor { get; init; }
        internal Texture2D? Normal { get; init; }
        internal Texture2D? Emissive { get; init; }
        internal Texture2D? MetallicRoughness { get; init; }
        internal Color EmissiveTint { get; init; } = new Color(0.14f, 0.92f, 0.47f, 1f);
        internal float EmissiveIntensity { get; init; } = 1.0f;

        internal void DestroyUnityObjects()
        {
            DestroySafe(BaseColor);
            DestroySafe(Normal);
            DestroySafe(Emissive);
            DestroySafe(MetallicRoughness);
        }

        private static void DestroySafe(UnityObject? obj)
        {
            if (obj == null) return;
            try { UnityObject.Destroy(obj); } catch { }
        }
    }

    internal sealed class JadeLoadedModelBundle
    {
        internal string SkinId { get; init; } = "";
        internal string ModelName { get; init; } = "";
        internal UnityMesh? Mesh { get; init; }
        internal JadeEmeraldAssets? Emerald { get; init; }
        internal float Scale { get; init; } = 1.0f;
        internal string[] SubmeshSlots { get; init; } = Array.Empty<string>();
        internal Dictionary<string, JadeLoadedMaterialSet> MaterialsBySlot { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        internal JadeLoadedMaterialSet? PrimaryMaterial { get; init; }
        internal Bounds3 SourceBounds { get; init; }

        internal bool IsValid => Mesh != null && SubmeshSlots.Length > 0;

        internal JadeLoadedMaterialSet? ResolveMaterialForSubmesh(int submeshIndex)
        {
            if (submeshIndex >= 0 && submeshIndex < SubmeshSlots.Length)
            {
                string slot = SubmeshSlots[submeshIndex];
                if (!string.IsNullOrEmpty(slot) && MaterialsBySlot.TryGetValue(slot, out var exact))
                    return exact;
            }
            return PrimaryMaterial;
        }

        internal void DestroyUnityObjects()
        {
            Emerald?.Dispose();
            if (Mesh != null)
            {
                try { UnityObject.Destroy(Mesh); } catch { }
            }
            foreach (var mat in MaterialsBySlot.Values)
            {
                try { mat.DestroyUnityObjects(); } catch { }
            }
            MaterialsBySlot.Clear();
        }
    }

    // Runtime external asset loader for NRFWJadeStaff.
    // Reads manifest.json, 60Hz .jmotion clips, dual-skin .jmesh geometry, PBR PNG maps,
    // 256x256 UI icon PNGs from an external directory outside the repo.
    internal static class JadeStaffAssets
    {
        private static readonly object Sync = new();
        private static readonly Dictionary<string, JadeMotionClip> MotionClips = new(StringComparer.OrdinalIgnoreCase);
        private static JadeMotionClip? _baseB1Clip;
        private static JadeMotionClip? _baseB2Clip;
        private static JadeMotionClip? _baseB2124Clip;
        private static volatile bool _studio254fLoaded;
        private static volatile string? _studio254fUpdatedUtc;

        private static string _configuredAssetDir = "";
        private static string? _assetDirectory;
        private static JadeAssetManifest? _manifest;
        private static string _activeSkinId = JadeStaffPolicy.DefaultSkinKey;
        private static bool _isReady;

        // Pure managed parsed mesh data for active skin (validated early, materialized on Unity main thread).
        private static JadeSkinManifest? _activeSkinManifest;
        private static JadeMeshData? _pendingStaffMesh;
        private static JadeMeshData? _pendingGlaiveMesh;
        private static bool _unitySkinDirty;
        private static bool _unityVfxAttempted;
        private static int _skinGeneration;
        private static bool _materialShaderLogged;

        // Unity main-thread GPU resources (DontSave, destroyed cleanly on skin reload or plugin shutdown).
        private static JadeLoadedModelBundle? _staffModel;
        private static JadeLoadedModelBundle? _glaiveModel;
        private static Texture2D? _weaponIconTex;
        private static Sprite? _weaponIconSprite;
        private static Texture2D? _runeIconTex;
        private static Sprite? _runeIconSprite;
        private static Texture2D? _spinningBoIconTex;
        private static Sprite? _spinningBoIconSprite;
        private static Texture2D? _staffSlamIconTex;
        private static Sprite? _staffSlamIconSprite;
        private static readonly Dictionary<string, (Texture2D? Texture, Sprite? Sprite)> RuneStones = new();

        private static readonly string[] ExpectedMotionClipIds =
        {
            JadeStaffPolicy.ClipJadeB2,
            JadeStaffPolicy.ClipJadeB2124,
            JadeStaffPolicy.ClipRazorRang1,
            JadeStaffPolicy.ClipRazorRang2,
            JadeStaffPolicy.ClipRunShadowKick,
            JadeStaffPolicy.ClipRollTrip,
            JadeStaffPolicy.ClipQuickstepStrike,
            JadeStaffPolicy.ClipChargeD2,
            JadeStaffPolicy.ClipParry,
            JadeStaffPolicy.ClipSpinningBo,
            JadeStaffPolicy.ClipStaffSlam,
        };

        internal static bool IsReady => _isReady;
        internal static string ActiveSkinId => _activeSkinId;
        internal static string? AssetDirectory => _assetDirectory;
        internal static int SkinGeneration => _skinGeneration;
        internal static bool Studio254fLoaded => _studio254fLoaded;
        internal static string? Studio254fUpdatedUtc => _studio254fUpdatedUtc;

        internal static JadeLoadedModelBundle? StaffModel
        {
            get
            {
                EnsureUnitySkinLoaded();
                return _staffModel;
            }
        }

        internal static JadeLoadedModelBundle? GlaiveModel
        {
            get
            {
                EnsureUnitySkinLoaded();
                return _glaiveModel;
            }
        }

        internal static Sprite? WeaponIconSprite
        {
            get
            {
                EnsureUnitySkinLoaded();
                return _weaponIconSprite;
            }
        }

        internal static Sprite? GetRuneIconSprite(string key)
        {
            // Each action, inventory slot and shop entry resolves the same sprite.
            // A missing secondary icon must never silently become Razor-Rang.
            Sprite? external = key switch
            {
                JadeStaffPolicy.IconKeyRazorRang => _runeIconSprite,
                JadeStaffPolicy.IconKeySpinningBo => _spinningBoIconSprite,
                JadeStaffPolicy.IconKeyStaffSlam => _staffSlamIconSprite,
                _ => null
            };
            if (JadeStaffMod.UseExternalRuneIcons && external != null)
                return external;

            if (!RuneStones.TryGetValue(key, out var stone))
            {
                stone = CreateRuneStone(key);
                RuneStones.Add(key, stone);
                JadeStaffMod.Write("rune stone key=" + key + " ready=" + (stone.Sprite != null));
            }
            return stone.Sprite != null ? stone.Sprite : external;
        }

        private static (Texture2D?, Sprite?) CreateRuneStone(string key)
        {
            Texture2D? texture = null;
            Sprite? sprite = null;
            try
            {
                byte[]? rgba = JadeRuneArt.Render(key);
                if (rgba == null) return (null, null);
                const int size = JadeRuneArt.Size;
                texture = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
                {
                    name = "NRFW_Jade_Stone_" + key,
                    hideFlags = HideFlags.DontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                var pixels = GCHandle.Alloc(rgba, GCHandleType.Pinned);
                try { texture.LoadRawTextureData(pixels.AddrOfPinnedObject(), rgba.Length); }
                finally { pixels.Free(); }
                texture.Apply(false, true);
                sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
                if (sprite == null) throw new InvalidOperationException("Sprite.Create returned null");
                sprite.hideFlags = HideFlags.DontSave;
                return (texture, sprite);
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN rune stone unavailable: " + key + " " + e.Message);
                if (sprite != null) UnityObject.Destroy(sprite);
                if (texture != null) UnityObject.Destroy(texture);
                return (null, null);
            }
        }

        internal static void Initialize(string configuredAssetDir, string skinId)
        {
            lock (Sync)
            {
                _configuredAssetDir = (configuredAssetDir ?? "").Trim();
                _activeSkinId = JadeStaffPolicy.NormalizeSkinKey(skinId);
                _isReady = false;
                _manifest = null;
                _activeSkinManifest = null;
                _pendingStaffMesh = null;
                _pendingGlaiveMesh = null;
                _unitySkinDirty = false;
                _unityVfxAttempted = false;
                _baseB1Clip = null;
                _baseB2Clip = null;
                _baseB2124Clip = null;
                _studio254fLoaded = false;
                _studio254fUpdatedUtc = null;
                MotionClips.Clear();

                try
                {
                    string? gameRoot = ResolveGameRoot();
                    string? localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    _assetDirectory = JadeAssetPathResolver.ResolveAssetDirectory(_configuredAssetDir, gameRoot, localAppData);
                    if (string.IsNullOrEmpty(_assetDirectory))
                    {
                        JadeStaffMod.Write("WARN assets directory not found (checked asset_dir, UserData/JadeStaff, LocalAppData/NRFW/JadeStaffAssets); falling back to template visuals");
                        return;
                    }

                    string manifestPath = Path.Combine(_assetDirectory, JadeAssetPathResolver.ManifestFileName);
                    if (!File.Exists(manifestPath))
                    {
                        JadeStaffMod.Write("WARN assets manifest.json missing in resolved external directory; falling back to template visuals");
                        return;
                    }

                    _manifest = JadeAssetManifestIO.LoadFile(manifestPath);
                    LoadAllMotionsLocked(_assetDirectory, _manifest);
                    JadeCombatClips.Prepare(MotionClips, _assetDirectory, localAppData, JadeStaffMod.Write);
                    LoadOptionalB1(_assetDirectory, localAppData, _manifest);
                    CaptureBaseComboClipsLocked();
                    LoadStudioCombo(localAppData);

                    if (!StageSkinDataLocked(_activeSkinId))
                    {
                        JadeStaffMod.Write("WARN assets failed to stage active skin '" + _activeSkinId + "'; falling back to template visuals");
                        return;
                    }

                    _isReady = true;
                    int matchedExpected = 0;
                    for (int i = 0; i < ExpectedMotionClipIds.Length; ++i)
                    {
                        if (MotionClips.ContainsKey(ExpectedMotionClipIds[i]))
                            ++matchedExpected;
                    }
                    JadeStaffMod.Write("assets initialized: skin=" + _activeSkinId +
                        " motions=" + MotionClips.Count + " (expected=" + matchedExpected + "/" + ExpectedMotionClipIds.Length + ")" +
                        " staffVerts=" + (_pendingStaffMesh?.Positions.Length ?? 0) +
                        " glaiveVerts=" + (_pendingGlaiveMesh?.Positions.Length ?? 0));
                    if (matchedExpected < ExpectedMotionClipIds.Length)
                        JadeStaffMod.Write("WARN external asset package missing some Phase B .jmotion clips (" + matchedExpected + "/" + ExpectedMotionClipIds.Length + "); missing clips will fall back gracefully");
                }
                catch (Exception e)
                {
                    _isReady = false;
                    _manifest = null;
                    _activeSkinManifest = null;
                    _pendingStaffMesh = null;
                    _pendingGlaiveMesh = null;
                    _baseB1Clip = null;
                    _baseB2Clip = null;
                    _baseB2124Clip = null;
                    _studio254fLoaded = false;
                    _studio254fUpdatedUtc = null;
                    MotionClips.Clear();
                    JadeStaffMod.Write("WARN assets init degraded (" + e.GetType().Name + ": " + e.Message + "); falling back to template visuals");
                }
            }
        }

        internal static bool ReloadSkin(string skinId)
        {
            string normalized = JadeStaffPolicy.NormalizeSkinKey(skinId);
            lock (Sync)
            {
                if (string.IsNullOrEmpty(_assetDirectory) || _manifest == null)
                {
                    _activeSkinId = normalized;
                    JadeStaffMod.Write("WARN ReloadSkin(" + normalized + ") skipped: external asset package not loaded");
                    return false;
                }

                if (!StageSkinDataLocked(normalized))
                {
                    JadeStaffMod.Write("WARN ReloadSkin(" + normalized + ") failed: could not load skin meshes");
                    return false;
                }
            }

            // Rebuild GPU assets on caller thread (expected Unity main thread); if called off-main-thread,
            // EnsureUnitySkinLoaded catches cleanly and retries on next main-thread access.
            EnsureUnitySkinLoaded();
            JadeStaffMod.Write("skin reloaded: active=" + _activeSkinId + " gen=" + _skinGeneration +
                " staffReady=" + (_staffModel?.IsValid == true) + " glaiveReady=" + (_glaiveModel?.IsValid == true));
            return _isReady;
        }

        internal static bool TryGetMotionClip(string clipId, out JadeMotionClip clip)
        {
            clip = null!;
            if (string.IsNullOrWhiteSpace(clipId)) return false;
            lock (Sync)
            {
                if (MotionClips.TryGetValue(clipId.Trim(), out var found) && found != null)
                {
                    clip = found;
                    return true;
                }
            }
            return false;
        }

        internal static void Shutdown()
        {
            JadeStaffAudio.Shutdown();
            DestroyUnitySkinAssets();
            DestroyUnityVfxAssets();
            foreach (var stone in RuneStones.Values)
            {
                if (stone.Sprite != null) UnityObject.Destroy(stone.Sprite);
                if (stone.Texture != null) UnityObject.Destroy(stone.Texture);
            }
            RuneStones.Clear();
            lock (Sync)
            {
                _isReady = false;
                _manifest = null;
                _activeSkinManifest = null;
                _pendingStaffMesh = null;
                _pendingGlaiveMesh = null;
                _unitySkinDirty = false;
                _unityVfxAttempted = false;
                _baseB1Clip = null;
                _baseB2Clip = null;
                _baseB2124Clip = null;
                _studio254fLoaded = false;
                _studio254fUpdatedUtc = null;
                MotionClips.Clear();
            }
        }

        internal static void EnsureUnitySkinLoaded()
        {
            JadeSkinManifest? skin;
            JadeMeshData? staffData;
            JadeMeshData? glaiveData;
            string? rootDir;

            lock (Sync)
            {
                if (!_isReady || !_unitySkinDirty || _activeSkinManifest == null || string.IsNullOrEmpty(_assetDirectory))
                    return;
                skin = _activeSkinManifest;
                staffData = _pendingStaffMesh;
                glaiveData = _pendingGlaiveMesh;
                rootDir = _assetDirectory;
                _unitySkinDirty = false;
            }

            try
            {
                DestroyUnitySkinAssets();

                if (staffData != null && skin.Staff != null)
                    _staffModel = BuildUnityModelBundle(rootDir!, skin.Id, staffData, skin.Staff,
                        JadeStaffMod.EnableEmeraldEnds && skin.Id == JadeStaffPolicy.DefaultSkinKey);
                if (glaiveData != null && skin.Glaive != null)
                    _glaiveModel = BuildUnityModelBundle(rootDir!, skin.Id, glaiveData, skin.Glaive);

                (_weaponIconTex, _weaponIconSprite) = LoadIconSprite(rootDir!, skin.WeaponIcon, "weapon_icon");
                (_runeIconTex, _runeIconSprite) = LoadIconSprite(rootDir!, skin.RuneIcon, "rune_icon");

                EnsureUnityVfxLoaded();

                ++_skinGeneration;
                JadeStaffMod.Write("unity skin materialized: skin=" + skin.Id +
                    " gen=" + _skinGeneration +
                    " staff=" + (_staffModel?.IsValid == true) +
                    " glaive=" + (_glaiveModel?.IsValid == true) +
                    " weaponIcon=" + (_weaponIconSprite != null) +
                    " runeIcon=" + (_runeIconSprite != null));
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN unity skin build failed (" + e.GetType().Name + ": " + e.Message + ")");
                DestroyUnitySkinAssets();
            }
        }

        private static void EnsureUnityVfxLoaded()
        {
            JadeAssetManifest? manifest;
            string? rootDir;
            lock (Sync)
            {
                if (_unityVfxAttempted || !_isReady || _manifest == null || string.IsNullOrEmpty(_assetDirectory))
                    return;
                _unityVfxAttempted = true;
                manifest = _manifest;
                rootDir = _assetDirectory;
            }

            try
            {
                if (manifest.VfxTextures != null)
                {
                    if (manifest.VfxTextures.TryGetValue(JadeStaffPolicy.IconKeySpinningBo, out var spinIconRel) && !string.IsNullOrWhiteSpace(spinIconRel))
                        (_spinningBoIconTex, _spinningBoIconSprite) = LoadIconSprite(rootDir!, spinIconRel, JadeStaffPolicy.IconKeySpinningBo);
                    if (manifest.VfxTextures.TryGetValue(JadeStaffPolicy.IconKeyStaffSlam, out var slamIconRel) && !string.IsNullOrWhiteSpace(slamIconRel))
                        (_staffSlamIconTex, _staffSlamIconSprite) = LoadIconSprite(rootDir!, slamIconRel, JadeStaffPolicy.IconKeyStaffSlam);
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN rune icon load failed (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        // Clones a valid shipped URP weapon material (avoiding pink missing-shader surfaces) and binds
        // our custom BaseColor / Normal / Emissive / MetallicRoughness textures for each submesh.
        internal static Material[] CreateMaterialsForModel(
            JadeLoadedModelBundle bundle,
            Material? templateMaterial,
            bool forceEmissiveGlow,
            List<Material> ownedTracker)
        {
            int count = Math.Max(1, bundle.SubmeshSlots.Length);
            var result = new Material[count];

            Material? baseTemplate = templateMaterial;
            if (baseTemplate == null)
            {
                Shader? fallbackShader = Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                    ?? Shader.Find("Standard")
                    ?? Shader.Find("Sprites/Default");
                if (fallbackShader != null)
                {
                    baseTemplate = new Material(fallbackShader) { hideFlags = HideFlags.DontSave };
                    ownedTracker.Add(baseTemplate);
                }
            }

            for (int i = 0; i < count; ++i)
            {
                Material? mat = null;
                if (baseTemplate != null)
                {
                    mat = new Material(baseTemplate) { hideFlags = HideFlags.DontSave };
                    ownedTracker.Add(mat);
                    var texSet = bundle.ResolveMaterialForSubmesh(i);
                    if (texSet != null)
                        ApplyMaterialTextures(mat, texSet, forceEmissiveGlow);
                }
                result[i] = mat!;
            }
            return result;
        }

        internal static void ApplyMaterialTextures(Material mat, JadeLoadedMaterialSet texSet, bool forceEmissiveGlow)
        {
            if (mat == null || texSet == null) return;

            if (!_materialShaderLogged)
            {
                _materialShaderLogged = true;
                try
                {
                    string shaderName = mat.shader != null ? mat.shader.name : "(null)";
                    var propNames = mat.GetTexturePropertyNames();
                    string props = propNames != null && propNames.Length > 0
                        ? string.Join(",", propNames)
                        : "(none)";
                    JadeStaffMod.Write("cloned weapon material shader=" + shaderName + " texProps=[" + props + "]");
                }
                catch { }
            }

            // Clear template-specific UV maps (e.g. Halberd AO/detail/rust) so they never bleed onto Jade's UVs.
            ClearInheritedTemplateMaps(mat);

            if (texSet.BaseColor != null)
            {
                TrySetTexture(mat, "_BaseMap", texSet.BaseColor);
                TrySetTexture(mat, "_MainTex", texSet.BaseColor);
                TrySetTexture(mat, "_AlbedoMap", texSet.BaseColor);
                TrySetTexture(mat, "_Albedo", texSet.BaseColor);
                TrySetTexture(mat, "_ColorMap", texSet.BaseColor);
                TrySetTexture(mat, "_DiffuseMap", texSet.BaseColor);
                try { mat.mainTexture = texSet.BaseColor; } catch { }

                TrySetColor(mat, "_BaseColor", Color.white);
                TrySetColor(mat, "_Color", Color.white);
                TrySetColor(mat, "_TintColor", Color.white);
            }

            if (texSet.Normal != null)
            {
                bool setNorm = false;
                setNorm |= TrySetTexture(mat, "_BumpMap", texSet.Normal);
                setNorm |= TrySetTexture(mat, "_NormalMap", texSet.Normal);
                setNorm |= TrySetTexture(mat, "_Normal", texSet.Normal);
                if (setNorm)
                {
                    TryEnableKeyword(mat, "_NORMALMAP");
                    TrySetFloat(mat, "_BumpScale", 1.0f);
                }
            }

            // Bind mr.png to Moon Studios' forsaken/baseSimple _Specular channel
            // (replaces the old _MetallicGlossMap binding which baseSimple does not expose).
            if (texSet.MetallicRoughness != null)
            {
                TrySetTexture(mat, "_Specular", texSet.MetallicRoughness);
            }

            bool hasEmissiveTex = texSet.Emissive != null;
            if (hasEmissiveTex || forceEmissiveGlow)
            {
                float intensity = MathF.Max(forceEmissiveGlow ? 1.8f : 1.25f, texSet.EmissiveIntensity);
                if (hasEmissiveTex)
                {
                    TrySetTexture(mat, "_EmissionMap", texSet.Emissive!);
                    TrySetTexture(mat, "_EmissiveMap", texSet.Emissive!);
                    TrySetTexture(mat, "_EmissiveTex", texSet.Emissive!);
                    // Emissive PNG carries baked emerald glow; apply clean HDR boost for isometric readability.
                    Color hdr = new Color(intensity, intensity * 1.20f, intensity, 1.0f);
                    TrySetColor(mat, "_EmissionColor", hdr);
                    TrySetColor(mat, "_EmissiveColor", hdr);
                }
                else
                {
                    Color c = texSet.EmissiveTint;
                    Color hdr = new Color(c.r * intensity * 0.55f, c.g * intensity * 0.55f, c.b * intensity * 0.55f, 1.0f);
                    TrySetColor(mat, "_EmissionColor", hdr);
                    TrySetColor(mat, "_EmissiveColor", hdr);
                }
                TrySetFloat(mat, "_EmissionIntensity", intensity);
                TrySetFloat(mat, "_EmissiveIntensity", intensity);
                TryEnableKeyword(mat, "_EMISSION");
                TryEnableKeyword(mat, "_EMISSIVE");
            }
        }

        private static readonly string[] InheritedPatchTextureProps =
        {
            "_ColorPatchTex",
            "_EmissivePatchTex",
            "_NormalPatchTex",
            "_OffsetPatchTex",
            "_SpecularPatchTex",
        };

        private static void ClearInheritedTemplateMaps(Material mat)
        {
            try
            {
                for (int i = 0; i < InheritedPatchTextureProps.Length; ++i)
                {
                    string prop = InheritedPatchTextureProps[i];
                    if (mat.HasProperty(prop))
                        mat.SetTexture(prop, null);
                }
                if (mat.HasProperty("_OcclusionMap"))
                    mat.SetTexture("_OcclusionMap", Texture2D.whiteTexture);
                if (mat.HasProperty("_OcclusionStrength"))
                    mat.SetFloat("_OcclusionStrength", 0.0f);
                if (mat.HasProperty("_DetailAlbedoMap"))
                    mat.SetTexture("_DetailAlbedoMap", null);
                if (mat.HasProperty("_DetailNormalMap"))
                    mat.SetTexture("_DetailNormalMap", null);
                if (mat.HasProperty("_DetailMask"))
                    mat.SetTexture("_DetailMask", null);
            }
            catch { }
        }

        private static bool StageSkinDataLocked(string requestedSkinId)
        {
            if (_manifest == null || string.IsNullOrEmpty(_assetDirectory)) return false;

            JadeSkinManifest? skin = _manifest.ResolveSkin(requestedSkinId);
            if (skin == null) return false;

            string staffPath = SafeResolvePath(_assetDirectory, skin.Staff.MeshPath);
            string glaivePath = SafeResolvePath(_assetDirectory, skin.Glaive.MeshPath);
            if (!File.Exists(staffPath) || !File.Exists(glaivePath))
            {
                JadeStaffMod.Write("WARN skin '" + skin.Id + "' missing .jmesh file(s): staff=" + File.Exists(staffPath) + " glaive=" + File.Exists(glaivePath));
                return false;
            }

            JadeMeshData staffData = JadeMeshFormat.ReadFile(staffPath);
            JadeMeshData glaiveData = JadeMeshFormat.ReadFile(glaivePath);

            _activeSkinManifest = skin;
            _activeSkinId = string.IsNullOrWhiteSpace(skin.Id) ? requestedSkinId : skin.Id;
            _pendingStaffMesh = staffData;
            _pendingGlaiveMesh = glaiveData;
            _unitySkinDirty = true;
            return true;
        }

        private static void CaptureBaseComboClipsLocked()
        {
            MotionClips.TryGetValue(JadeStaffPolicy.ClipJadeB1, out _baseB1Clip);
            MotionClips.TryGetValue(JadeStaffPolicy.ClipJadeB2, out _baseB2Clip);
            MotionClips.TryGetValue(JadeStaffPolicy.ClipJadeB2124, out _baseB2124Clip);
        }

        internal static DateTime TryGetStudio254fMaxWriteUtc()
        {
            try
            {
                string? localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(localAppData)) return DateTime.MinValue;
                string folder = JadeStudioCombo.DirectoryFor(localAppData);
                if (!Directory.Exists(folder)) return DateTime.MinValue;
                DateTime maxUtc = DateTime.MinValue;
                string[] files = { "combo.motion.json", "combo.retime.json", "bindings.json" };
                for (int i = 0; i < files.Length; ++i)
                {
                    string p = Path.Combine(folder, files[i]);
                    if (File.Exists(p))
                    {
                        DateTime wt = File.GetLastWriteTimeUtc(p);
                        if (wt > maxUtc) maxUtc = wt;
                    }
                }
                return maxUtc;
            }
            catch
            {
                return DateTime.MinValue;
            }
        }

        internal static bool TryLoadStudioComboCandidate(
            out JadeMotionClip[]? clips,
            out string? updatedUtc,
            out string? error)
        {
            clips = null;
            updatedUtc = _studio254fUpdatedUtc;
            error = null;

            JadeMotionClip? b1;
            JadeMotionClip? b2;
            JadeMotionClip? b2124;
            lock (Sync)
            {
                b1 = _baseB1Clip;
                b2 = _baseB2Clip;
                b2124 = _baseB2124Clip;
            }

            if (b1 == null || b2 == null || b2124 == null)
            {
                error = "base B1/B2/B2124 motion clips not loaded";
                return false;
            }

            string? localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                error = "LocalApplicationData unavailable";
                return false;
            }

            string folder = JadeStudioCombo.DirectoryFor(localAppData);
            if (!Directory.Exists(folder))
            {
                error = "Studio 254F export directory not found";
                return false;
            }

            try
            {
                // Parse & validate full 4-clip Studio 254F bundle off-lock without touching live MotionClips yet.
                var combo = JadeStudioCombo.Load(folder, b1, b2, b2124);
                DateTime maxWrite = TryGetStudio254fMaxWriteUtc();
                string stamp = maxWrite > DateTime.MinValue ? maxWrite.ToString("O") : DateTime.UtcNow.ToString("O");
                clips = combo;
                updatedUtc = stamp;
                return true;
            }
            catch (Exception ex)
            {
                error = "Studio 254F reload failed: " + (ex is InvalidDataException ? ex.Message : ex.GetType().Name + ": " + ex.Message);
                JadeStaffMod.Write("WARN " + error + " (preserving previous clips)");
                return false;
            }
        }

        internal static void CommitStudioComboClips(JadeMotionClip[] combo, string? updatedUtc)
        {
            if (combo == null || combo.Length == 0) return;
            lock (Sync)
            {
                for (int i = 0; i < combo.Length; ++i)
                    MotionClips[combo[i].ClipId] = combo[i];
                _studio254fLoaded = true;
                _studio254fUpdatedUtc = updatedUtc;
            }
            JadeStaffMod.Write("Studio combo 254F committed atomically: B1>B2>B2124_Spin>B2124_Kicks updatedUtc=" + (updatedUtc ?? "unknown"));
        }

        internal static bool ReloadStudioCombo(out string? updatedUtc, out string? error)
        {
            if (!TryLoadStudioComboCandidate(out var combo, out updatedUtc, out error) || combo == null)
                return false;
            CommitStudioComboClips(combo, updatedUtc);
            return true;
        }

        // Run during startup once the base clips are ready. Publish the pair only
        // after the native clamp is installed, so legacy assets remain usable on failure.
        internal static bool LoadStudioRun(HarmonyLib.Harmony harmony)
        {
            lock (Sync)
            {
                MotionClips.Remove(JadeStaffPolicy.ClipRunFlower);
                if (!_isReady || !MotionClips.TryGetValue(JadeStaffPolicy.ClipRunShadowKick, out var kick)) return false;
                try
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (string.IsNullOrWhiteSpace(local)) return false;
                    var (tap, flower) = JadeRun187.Load(local, kick.BoneNames);
                    JadeRunSimulation.InstallHooks(harmony);
                    MotionClips[tap.ClipId] = tap;
                    MotionClips[flower.ClipId] = flower;
                    JadeStaffMod.Write("Studio run 187F active: brake, cap=5m, tap=59F, press after stop -> F33+154");
                    return true;
                }
                catch (Exception ex)
                {
                    JadeStaffMod.Write("WARN Studio run 187F unavailable, keeping single kick: " +
                        (ex is InvalidDataException or InvalidOperationException ? ex.Message : ex.GetType().Name));
                    return false;
                }
            }
        }

        private static void LoadStudioCombo(string? localAppData)
        {
            MotionClips.Remove(JadeStaffPolicy.ClipJadeB2124Kicks);
            if (string.IsNullOrWhiteSpace(localAppData)) return;
            string folder = JadeStudioCombo.DirectoryFor(localAppData);
            if (!Directory.Exists(folder)) return;
            if (_baseB1Clip == null || _baseB2Clip == null || _baseB2124Clip == null) return;
            try
            {
                var combo = JadeStudioCombo.Load(folder, _baseB1Clip, _baseB2Clip, _baseB2124Clip);
                foreach (var clip in combo) MotionClips[clip.ClipId] = clip;
                _studio254fLoaded = true;
                DateTime maxWrite = TryGetStudio254fMaxWriteUtc();
                _studio254fUpdatedUtc = maxWrite > DateTime.MinValue ? maxWrite.ToString("O") : null;
                JadeStaffMod.Write("Studio combo 254F active: B1>B2>B2124_Spin>B2124_Kicks, staff x7 > rightFoot > leftFoot");
            }
            catch (Exception ex)
            {
                MotionClips.Remove(JadeStaffPolicy.ClipJadeB2124Kicks);
                JadeStaffMod.Write("WARN Studio combo rejected, retaining base motions: " +
                    (ex is InvalidDataException ? ex.Message : ex.GetType().Name));
            }
        }

        private static void LoadOptionalB1(string root, string? localAppData, JadeAssetManifest manifest)
        {
            const string key = JadeStaffPolicy.ClipJadeB1;
            if (MotionClips.ContainsKey(key) || manifest.Motions?.ContainsKey(key) == true) return;
            try
            {
                var path = JadeAssetPathResolver.ResolveB1Motion(root, localAppData);
                if (path != null)
                    MotionClips[key] = JadeMotionFormat.ReadFile(path);
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN optional B1 unavailable: " + e.GetType().Name);
            }
        }

        private static void LoadAllMotionsLocked(string rootDir, JadeAssetManifest manifest)
        {
            MotionClips.Clear();
            if (manifest.Motions == null || manifest.Motions.Count == 0) return;

            foreach (var kv in manifest.Motions)
            {
                string clipKey = kv.Key;
                var entry = kv.Value;
                if (entry == null || string.IsNullOrWhiteSpace(entry.Path)) continue;

                try
                {
                    string fullPath = SafeResolvePath(rootDir, entry.Path);
                    if (!File.Exists(fullPath))
                    {
                        JadeStaffMod.Write("WARN motion file missing for clip=" + clipKey);
                        continue;
                    }
                    JadeMotionClip clip = JadeMotionFormat.ReadFile(fullPath);
                    MotionClips[clipKey] = clip;
                    if (!string.IsNullOrWhiteSpace(clip.ClipId) && !MotionClips.ContainsKey(clip.ClipId))
                        MotionClips[clip.ClipId] = clip;
                }
                catch (Exception e)
                {
                    JadeStaffMod.Write("WARN motion load failed clip=" + clipKey + ": " + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        private static JadeLoadedModelBundle BuildUnityModelBundle(
            string rootDir,
            string skinId,
            JadeMeshData data,
            JadeModelAssetRef modelRef,
            bool emerald = false)
        {
            UnityMesh mesh = BuildUnityMesh(data);
            var subSlots = new string[data.Submeshes.Length];
            for (int i = 0; i < data.Submeshes.Length; ++i)
                subSlots[i] = data.Submeshes[i].MaterialSlot ?? "";

            var matsBySlot = new Dictionary<string, JadeLoadedMaterialSet>(StringComparer.OrdinalIgnoreCase);
            JadeLoadedMaterialSet? primary = null;

            if (modelRef.Materials != null)
            {
                foreach (var kv in modelRef.Materials)
                {
                    if (kv.Value == null) continue;
                    var loaded = LoadMaterialSet(rootDir, kv.Key, kv.Value);
                    matsBySlot[kv.Key] = loaded;
                    primary ??= loaded;
                }
            }

            float scale = float.IsFinite(modelRef.Scale) && modelRef.Scale > 0.01f && modelRef.Scale < 100f
                ? modelRef.Scale
                : 1.0f;

            return new JadeLoadedModelBundle
            {
                SkinId = skinId,
                ModelName = data.Name,
                Mesh = mesh,
                Emerald = emerald ? JadeEmeraldAssets.Create(data) : null,
                Scale = scale,
                SubmeshSlots = subSlots,
                MaterialsBySlot = matsBySlot,
                PrimaryMaterial = primary,
                SourceBounds = data.Bounds,
            };
        }

        internal static UnityMesh BuildUnityMesh(JadeMeshData data)
        {
            var mesh = new UnityMesh
            {
                hideFlags = HideFlags.DontSave,
                name = string.IsNullOrWhiteSpace(data.Name) ? "NRFW_JadeMesh" : data.Name,
            };

            try
            {
                int vCount = data.Positions.Length;
                if (vCount > 65535)
                    mesh.indexFormat = IndexFormat.UInt32;

                var verts = new Il2CppStructArray<Vector3>(vCount);
                for (int i = 0; i < vCount; ++i)
                {
                    Vec3 p = data.Positions[i];
                    verts[i] = new Vector3(p.X, p.Y, p.Z);
                }
                mesh.vertices = verts;

                if (data.Normals != null && data.Normals.Length == vCount)
                {
                    var norms = new Il2CppStructArray<Vector3>(vCount);
                    for (int i = 0; i < vCount; ++i)
                    {
                        Vec3 n = data.Normals[i];
                        norms[i] = new Vector3(n.X, n.Y, n.Z);
                    }
                    mesh.normals = norms;
                }

                if (data.Tangents != null && data.Tangents.Length == vCount)
                {
                    var tangs = new Il2CppStructArray<Vector4>(vCount);
                    for (int i = 0; i < vCount; ++i)
                    {
                        Vec4 t = data.Tangents[i];
                        tangs[i] = new Vector4(t.X, t.Y, t.Z, t.W);
                    }
                    mesh.tangents = tangs;
                }

                if (data.Uv0 != null && data.Uv0.Length == vCount)
                {
                    var uvs = new Il2CppStructArray<Vector2>(vCount);
                    for (int i = 0; i < vCount; ++i)
                    {
                        Vec2 uv = data.Uv0[i];
                        uvs[i] = new Vector2(uv.X, uv.Y);
                    }
                    mesh.SetUVs(0, uvs);
                }

                // Populate vertex colors (default opaque white) so URP enchantment/glow shaders sample full mask.
                var colors = new Il2CppStructArray<Color32>(vCount);
                bool hasColors = data.ColorsRgba != null && data.ColorsRgba.Length == vCount;
                var white = new Color32(255, 255, 255, 255);
                for (int i = 0; i < vCount; ++i)
                {
                    if (hasColors)
                    {
                        uint rgba = data.ColorsRgba![i];
                        colors[i] = new Color32(
                            (byte)(rgba & 0xFFu),
                            (byte)((rgba >> 8) & 0xFFu),
                            (byte)((rgba >> 16) & 0xFFu),
                            (byte)((rgba >> 24) & 0xFFu));
                    }
                    else
                    {
                        colors[i] = white;
                    }
                }
                mesh.colors32 = colors;

                int subCount = data.Submeshes.Length;
                mesh.subMeshCount = subCount;
                for (int s = 0; s < subCount; ++s)
                {
                    int[] src = data.Submeshes[s].Indices;
                    var tris = new Il2CppStructArray<int>(src.Length);
                    for (int k = 0; k < src.Length; ++k)
                        tris[k] = src[k];
                    mesh.SetTriangles(tris, s, false);
                }

                if (data.Normals == null)
                    mesh.RecalculateNormals();
                if (data.Tangents == null && data.Uv0 != null)
                    mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                return mesh;
            }
            catch
            {
                try { UnityObject.Destroy(mesh); } catch { }
                throw;
            }
        }

        private static JadeLoadedMaterialSet LoadMaterialSet(string rootDir, string slot, JadeMaterialTextures desc)
        {
            Texture2D? baseTex = LoadTexturePng(rootDir, desc.BaseColor, linear: false, clamp: false);
            Texture2D? normalTex = LoadTexturePng(rootDir, desc.Normal, linear: true, clamp: false);
            Texture2D? emissiveTex = LoadTexturePng(rootDir, desc.Emissive, linear: false, clamp: false);
            Texture2D? mrTex = LoadTexturePng(rootDir, desc.MetallicRoughness, linear: true, clamp: false);

            return new JadeLoadedMaterialSet
            {
                Slot = slot,
                BaseColor = baseTex,
                Normal = normalTex,
                Emissive = emissiveTex,
                MetallicRoughness = mrTex,
                EmissiveTint = ParseHexColor(desc.EmissiveTintHex, new Color(0.14f, 0.92f, 0.47f, 1f)),
                EmissiveIntensity = float.IsFinite(desc.EmissiveIntensity) && desc.EmissiveIntensity >= 0f
                    ? desc.EmissiveIntensity
                    : 1.0f,
            };
        }

        private static Texture2D? LoadTexturePng(string rootDir, string? relativePath, bool linear, bool clamp)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            Texture2D? tex = null;
            try
            {
                string fullPath = SafeResolvePath(rootDir, relativePath);
                if (!File.Exists(fullPath)) return null;
                byte[] bytes = File.ReadAllBytes(fullPath);
                if (bytes.Length == 0) return null;

                tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
                {
                    hideFlags = HideFlags.DontSave,
                    name = Path.GetFileNameWithoutExtension(fullPath),
                };
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(bytes), false))
                    throw new InvalidOperationException("ImageConversion.LoadImage returned false");
                tex.wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                tex.filterMode = FilterMode.Bilinear;
                return tex;
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN texture load failed (" + relativePath + "): " + e.GetType().Name + ": " + e.Message);
                if (tex != null)
                {
                    try { UnityObject.Destroy(tex); } catch { }
                }
                return null;
            }
        }

        private static (Texture2D? Tex, Sprite? Sprite) LoadIconSprite(string rootDir, string? relativePath, string label)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return (null, null);
            Texture2D? tex = null;
            Sprite? sprite = null;
            try
            {
                string fullPath = SafeResolvePath(rootDir, relativePath);
                if (!File.Exists(fullPath)) return (null, null);
                byte[] bytes = File.ReadAllBytes(fullPath);
                if (bytes.Length == 0) return (null, null);

                tex = new Texture2D(2, 2) { hideFlags = HideFlags.DontSave, name = "NRFW_Jade_" + label };
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(bytes), false))
                    throw new InvalidOperationException("PNG decode failed");
                sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                if (sprite == null)
                    throw new InvalidOperationException("Sprite.Create returned null");
                sprite.hideFlags = HideFlags.DontSave;
                return (tex, sprite);
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN icon load failed (" + label + "): " + e.GetType().Name + ": " + e.Message);
                if (sprite != null) { try { UnityObject.Destroy(sprite); } catch { } }
                if (tex != null) { try { UnityObject.Destroy(tex); } catch { } }
                return (null, null);
            }
        }

        private static void DestroyUnitySkinAssets()
        {
            try { _staffModel?.DestroyUnityObjects(); } catch { }
            try { _glaiveModel?.DestroyUnityObjects(); } catch { }
            _staffModel = null;
            _glaiveModel = null;

            if (_weaponIconSprite != null) { try { UnityObject.Destroy(_weaponIconSprite); } catch { } _weaponIconSprite = null; }
            if (_weaponIconTex != null) { try { UnityObject.Destroy(_weaponIconTex); } catch { } _weaponIconTex = null; }
            if (_runeIconSprite != null) { try { UnityObject.Destroy(_runeIconSprite); } catch { } _runeIconSprite = null; }
            if (_runeIconTex != null) { try { UnityObject.Destroy(_runeIconTex); } catch { } _runeIconTex = null; }
        }

        private static void DestroyUnityVfxAssets()
        {
            if (_spinningBoIconSprite != null) { try { UnityObject.Destroy(_spinningBoIconSprite); } catch { } _spinningBoIconSprite = null; }
            if (_spinningBoIconTex != null) { try { UnityObject.Destroy(_spinningBoIconTex); } catch { } _spinningBoIconTex = null; }
            if (_staffSlamIconSprite != null) { try { UnityObject.Destroy(_staffSlamIconSprite); } catch { } _staffSlamIconSprite = null; }
            if (_staffSlamIconTex != null) { try { UnityObject.Destroy(_staffSlamIconTex); } catch { } _staffSlamIconTex = null; }
        }

        private static string? ResolveGameRoot()
        {
            try
            {
                string modsDir = MelonEnvironment.ModsDirectory;
                if (!string.IsNullOrWhiteSpace(modsDir))
                    return Directory.GetParent(Path.GetFullPath(modsDir))?.FullName;
            }
            catch
            {
            }
            return null;
        }

        private static string SafeResolvePath(string rootDir, string relativePath)
        {
            JadeAssetManifestIO.ValidateRelativePath(relativePath);
            string normalizedRel = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string rootFull = Path.GetFullPath(rootDir);
            string combined = Path.GetFullPath(Path.Combine(rootFull, normalizedRel));
            if (!combined.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Asset path escapes package root: " + relativePath);
            return combined;
        }

        private static Color ParseHexColor(string? hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            string s = hex.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s[1..];
            if (s.Length != 6 && s.Length != 8) return fallback;
            if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint val))
                return fallback;
            if (s.Length == 6)
            {
                return new Color(
                    ((val >> 16) & 0xFFu) / 255f,
                    ((val >> 8) & 0xFFu) / 255f,
                    (val & 0xFFu) / 255f,
                    1f);
            }
            return new Color(
                ((val >> 24) & 0xFFu) / 255f,
                ((val >> 16) & 0xFFu) / 255f,
                ((val >> 8) & 0xFFu) / 255f,
                (val & 0xFFu) / 255f);
        }

        private static bool TrySetTexture(Material mat, string prop, Texture2D tex)
        {
            try
            {
                if (!mat.HasProperty(prop)) return false;
                mat.SetTexture(prop, tex);
                return true;
            }
            catch { return false; }
        }

        private static void TrySetColor(Material mat, string prop, Color color)
        {
            try
            {
                if (mat.HasProperty(prop)) mat.SetColor(prop, color);
            }
            catch { }
        }

        private static void TrySetFloat(Material mat, string prop, float value)
        {
            try
            {
                if (mat.HasProperty(prop)) mat.SetFloat(prop, value);
            }
            catch { }
        }

        private static void TryEnableKeyword(Material mat, string keyword)
        {
            try { mat.EnableKeyword(keyword); } catch { }
        }
    }
}
