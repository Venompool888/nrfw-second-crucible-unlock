#nullable enable
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using UnityObject = UnityEngine.Object;

namespace NRFWJadeStaff
{
    // Equips Jade's Bo Staff runtime mesh on HeroWeaponView:
    // - Hides template weapon renderers (restored cleanly on unequip/cleanup)
    // - Clones template URP weapon sharedMaterial and swaps BaseColor / Normal / Emissive textures (never pink)
    // - Attaches emerald (#7cebb3 -> #24eb77) dual-tip TrailRenderers with external trail texture if available
    // - Syncs WeaponEnchantmentEffect MaterialPropertyBlock so elemental weapon buffs render natively
    // - Supports 6DoF weapon track takeover by JadeStaffAnimator during custom combat/rune actions
    internal static class JadeStaffWeaponVisual
    {
        private const string CustomStaffRootName = "NRFW_JadeStaffRoot";
        private static readonly Color EmeraldStartColor = new Color(0.486f, 0.922f, 0.702f, 0.92f); // #7cebb3
        private static readonly Color EmeraldMidColor = new Color(0.141f, 0.922f, 0.467f, 0.65f);   // #24eb77
        private static readonly Color EmeraldEndColor = new Color(0.000f, 0.439f, 0.220f, 0.00f);   // #007038 transparent

        private static bool _hooksInstalled;
        private static readonly Dictionary<IntPtr, StaffVisualState> StatesByView = new();
        private static readonly Dictionary<IntPtr, StaffVisualState> StatesByOriginalRenderer = new();
        private static readonly Dictionary<IntPtr, EquippedHeroBinding> BindingsByAnimator = new();

        // Cached shipped URP weapon material (shared across JadeStaffWeaponVisual & JadeRazorRangVisual).
        private static Material? _cachedTemplateWeaponMaterial;

        internal static Material? CachedTemplateWeaponMaterial => _cachedTemplateWeaponMaterial;

        internal readonly record struct EquippedHeroBinding(HeroView Hero, HeroWeaponView Weapon);

        private sealed class StaffVisualState
        {
            internal HeroWeaponView? View;
            internal HeroView? Hero;
            internal IntPtr ViewPtr;
            internal IntPtr AnimatorPtr;
            internal Transform? HandRoot;
            internal Transform? TrailStartLocator;
            internal Transform? TrailEndLocator;
            internal Transform? HeatTrailEndLocator;

            internal GameObject? CustomRootGo;
            internal Transform? CustomRoot;
            internal MeshFilter? StaffFilter;
            internal MeshRenderer? StaffRenderer;
            internal Material? TemplateMaterial;
            internal readonly List<Material> OwnedMaterials = new();

            internal JadeEmeraldRibbonTrail? TipTrailA;
            internal JadeEmeraldRibbonTrail? TipTrailB;
            internal JadeEmeraldRibbonTrail? KickDashTrail;
            internal Material? TrailMaterial;
            internal Vector3 TipLocalA;
            internal Vector3 TipLocalB;

            internal readonly List<Renderer> HiddenRenderers = new();
            internal readonly HashSet<IntPtr> HiddenRendererPtrs = new();
            internal Renderer? PrimaryOriginalRenderer;
            internal IntPtr PrimaryOriginalRendererPtr;
            internal MaterialPropertyBlock? SharedMpb;
            internal bool HadPropertyBlock;

            internal Vector3 RestLocalPosition;
            internal Quaternion RestLocalRotation = Quaternion.identity;
            internal Vector3 RestLocalScale = Vector3.one;
            internal float ModelScale = 1.0f;

            internal bool AnimatorControlled;
            internal int LastAnimatorControlFrame = -1;
            internal int AppliedSkinGeneration = -1;

            internal bool IsAlive =>
                CustomRootGo != null &&
                CustomRoot != null &&
                StaffFilter != null &&
                StaffRenderer != null;

            internal void DestroyOwnedMaterials()
            {
                for (int i = 0; i < OwnedMaterials.Count; ++i)
                {
                    if (OwnedMaterials[i] != null)
                    {
                        try { UnityObject.Destroy(OwnedMaterials[i]); } catch { }
                    }
                }
                OwnedMaterials.Clear();
            }

            internal void Dispose()
            {
                if (PrimaryOriginalRendererPtr != IntPtr.Zero)
                {
                    StatesByOriginalRenderer.Remove(PrimaryOriginalRendererPtr);
                    PrimaryOriginalRendererPtr = IntPtr.Zero;
                }

                if (AnimatorPtr != IntPtr.Zero)
                {
                    if (BindingsByAnimator.TryGetValue(AnimatorPtr, out var b) && b.Weapon != null && b.Weapon.Pointer == ViewPtr)
                        BindingsByAnimator.Remove(AnimatorPtr);
                    AnimatorPtr = IntPtr.Zero;
                }

                for (int i = 0; i < HiddenRenderers.Count; ++i)
                {
                    try
                    {
                        var r = HiddenRenderers[i];
                        if (r != null) r.enabled = true;
                    }
                    catch { }
                }
                HiddenRenderers.Clear();
                HiddenRendererPtrs.Clear();

                try
                {
                    if (CustomRootGo != null)
                    {
                        CustomRootGo.SetActive(false);
                        CustomRootGo.transform.SetParent(null);
                        UnityObject.Destroy(CustomRootGo);
                    }
                }
                catch { }

                DestroyOwnedMaterials();

                try { TipTrailA?.Dispose(); } catch { }
                try { TipTrailB?.Dispose(); } catch { }
                try { KickDashTrail?.Dispose(); } catch { }
                if (TrailMaterial != null)
                {
                    try { UnityObject.Destroy(TrailMaterial); } catch { }
                    TrailMaterial = null;
                }

                View = null;
                Hero = null;
                HandRoot = null;
                TrailStartLocator = null;
                TrailEndLocator = null;
                HeatTrailEndLocator = null;
                CustomRootGo = null;
                CustomRoot = null;
                StaffFilter = null;
                StaffRenderer = null;
                TemplateMaterial = null;
                TipTrailA = null;
                TipTrailB = null;
                KickDashTrail = null;
                PrimaryOriginalRenderer = null;
                SharedMpb = null;
                HadPropertyBlock = false;
                AnimatorControlled = false;
                LastAnimatorControlFrame = -1;
            }
        }

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            if (_hooksInstalled || harmony == null) return;

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(HeroWeaponView),
                "OnEquip",
                Type.EmptyTypes,
                typeof(void),
                typeof(JadeStaffWeaponVisual),
                nameof(AfterHeroWeaponViewEquip));

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(HeroWeaponView),
                "OnUpdate",
                new[] { typeof(float) },
                typeof(void),
                typeof(JadeStaffWeaponVisual),
                nameof(AfterHeroWeaponViewUpdate));

            JadeStaffMod.PatchPrefix(
                harmony,
                typeof(HeroWeaponView),
                "CleanUp",
                Type.EmptyTypes,
                typeof(void),
                typeof(JadeStaffWeaponVisual),
                nameof(BeforeHeroWeaponViewCleanUp));

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(WeaponEnchantmentEffect),
                "LateUpdateTick",
                Type.EmptyTypes,
                typeof(void),
                typeof(JadeStaffWeaponVisual),
                nameof(AfterWeaponEnchantmentLateUpdate));

            _hooksInstalled = true;
            JadeStaffMod.Write("weapon visual hooks installed (4/4)");
        }

        internal static void OnSkinChanged()
        {
            try
            {
                JadeStaffAssets.EnsureUnitySkinLoaded();
                var bundle = JadeStaffAssets.StaffModel;
                int gen = JadeStaffAssets.SkinGeneration;

                foreach (var state in StatesByView.Values)
                {
                    if (state == null || !state.IsAlive) continue;
                    if (bundle != null && bundle.IsValid)
                        ApplyBundleToState(state, bundle, gen);
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("weapon-skin-changed", e);
            }
        }

        internal static bool TryGetCustomStaffRoot(IntPtr heroWeaponViewPtr, out Transform staffRoot)
        {
            staffRoot = null!;
            if (heroWeaponViewPtr == IntPtr.Zero) return false;
            if (StatesByView.TryGetValue(heroWeaponViewPtr, out var state) && state != null && state.IsAlive && state.CustomRoot != null)
            {
                staffRoot = state.CustomRoot;
                return true;
            }
            return false;
        }

        internal static bool TryGetEquippedBindingForAnimator(IntPtr animatorPtr, out HeroView hero, out HeroWeaponView weapon)
        {
            hero = null!;
            weapon = null!;
            if (animatorPtr == IntPtr.Zero) return false;
            if (BindingsByAnimator.TryGetValue(animatorPtr, out var binding) &&
                binding.Hero != null && binding.Weapon != null)
            {
                hero = binding.Hero;
                weapon = binding.Weapon;
                return true;
            }
            return false;
        }

        internal static void CopyActiveBindings(List<EquippedHeroBinding> destination)
        {
            destination.Clear();
            foreach (var b in BindingsByAnimator.Values)
            {
                if (b.Hero != null && b.Weapon != null)
                    destination.Add(b);
            }
        }

        // Called inside MoonAnimator evaluation window to drive the Bo Staff with the .jmotion 6DoF WeaponTrack
        // and apply move-specific emerald VFX profiles (Spinning Bo, Charge D2, Staff Slam, Shadow Kick dash trail).
        internal static void ApplyAnimatorWeaponPose(
            IntPtr heroWeaponViewPtr,
            Transform rootJnt,
            WeaponPose6DoF pose,
            float blendWeight,
            long activeActionGuid = 0,
            Vector3? kickDashWorldPos = null)
        {
            if (heroWeaponViewPtr == IntPtr.Zero || rootJnt == null) return;
            if (!StatesByView.TryGetValue(heroWeaponViewPtr, out var state) || state == null || !state.IsAlive)
                return;

            var staffTf = state.CustomRoot;
            if (staffTf == null) return;

            state.AnimatorControlled = true;
            state.LastAnimatorControlFrame = Time.frameCount;

            ResolveMoveTrailProfile(activeActionGuid, out float widthScale, out float brightness, out bool emitKickTrail);
            state.TipTrailA?.ApplyProfile(widthScale, brightness);
            state.TipTrailB?.ApplyProfile(widthScale, brightness);

            if (pose.Visible)
            {
                Vector3 targetWorldPos = rootJnt.TransformPoint(new Vector3(pose.LocalPosition.X, pose.LocalPosition.Y, pose.LocalPosition.Z));
                Quaternion targetWorldRot = rootJnt.rotation * new Quaternion(pose.LocalRotation.X, pose.LocalRotation.Y, pose.LocalRotation.Z, pose.LocalRotation.W);

                if (blendWeight < 0.999f && state.HandRoot != null)
                {
                    Vector3 restWorldPos = state.HandRoot.TransformPoint(state.RestLocalPosition);
                    Quaternion restWorldRot = state.HandRoot.rotation * state.RestLocalRotation;
                    float w = Mathf.Clamp01(blendWeight);
                    targetWorldPos = Vector3.Lerp(restWorldPos, targetWorldPos, w);
                    targetWorldRot = Quaternion.Slerp(restWorldRot, targetWorldRot, w);
                }

                staffTf.SetPositionAndRotation(targetWorldPos, targetWorldRot);

                float sx = MathF.Max(0.01f, pose.LocalScale.X) * state.ModelScale;
                float sy = MathF.Max(0.01f, pose.LocalScale.Y) * state.ModelScale;
                float sz = MathF.Max(0.01f, pose.LocalScale.Z) * state.ModelScale;
                staffTf.localScale = ComputeCompensatedLocalScale(state.HandRoot, new Vector3(sx, sy, sz));
            }

            if (state.StaffRenderer != null)
                state.StaffRenderer.enabled = pose.Visible;

            bool emitStaffTrail = pose.Visible && blendWeight > 0.25f &&
                !JadeStaffPolicy.IsJadeRazorRangActionGuid(activeActionGuid);
            UpdateTipTrails(state, emitStaffTrail);

            if (state.KickDashTrail != null)
            {
                float now = Time.unscaledTime;
                if (emitKickTrail && blendWeight > 0.20f)
                {
                    Vector3 dashPos = kickDashWorldPos ?? rootJnt.TransformPoint(new Vector3(0f, 0.85f, 0.25f));
                    state.KickDashTrail.ApplyProfile(1.25f, 1.55f);
                    state.KickDashTrail.Sample(dashPos, now, emitting: true);
                }
                else
                {
                    state.KickDashTrail.Sample(Vector3.zero, now, emitting: false);
                }
            }

            if (pose.Visible)
                SyncMeleeTrailLocators(state);
        }

        private static void ResolveMoveTrailProfile(long actionGuid, out float widthScale, out float brightness, out bool emitKickTrail)
        {
            emitKickTrail = false;
            switch (actionGuid)
            {
                case JadeStaffPolicy.ActionRuneSpinningBoGuid:
                    widthScale = 1.85f;
                    brightness = 1.45f;
                    return;
                case JadeStaffPolicy.ActionChargeD2Guid:
                    widthScale = 1.75f;
                    brightness = 1.50f;
                    return;
                case JadeStaffPolicy.ActionRuneStaffSlamGuid:
                case JadeStaffPolicy.ActionPlungeSlamGuid:
                    widthScale = 2.00f;
                    brightness = 1.60f;
                    return;
                case JadeStaffPolicy.ActionParryGuid:
                    widthScale = 1.35f;
                    brightness = 1.30f;
                    return;
                case JadeStaffPolicy.ActionRunShadowKickGuid:
                    widthScale = 0.85f;
                    brightness = 1.20f;
                    emitKickTrail = true;
                    return;
                default:
                    widthScale = 1.00f;
                    brightness = 1.00f;
                    return;
            }
        }

        internal static void ReleaseAnimatorWeaponPose(IntPtr heroWeaponViewPtr)
        {
            if (heroWeaponViewPtr == IntPtr.Zero) return;
            if (!StatesByView.TryGetValue(heroWeaponViewPtr, out var state) || state == null || !state.IsAlive)
                return;
            if (!state.AnimatorControlled) return;

            RestoreRestTransform(state);
        }

        internal static void Shutdown()
        {
            foreach (var state in new List<StaffVisualState>(StatesByView.Values))
            {
                try { state?.Dispose(); } catch { }
            }
            StatesByView.Clear();
            StatesByOriginalRenderer.Clear();
            BindingsByAnimator.Clear();
            _cachedTemplateWeaponMaterial = null;
        }

        // ---- Harmony Handlers -----------------------------------------------------------------

        private static void AfterHeroWeaponViewEquip(HeroWeaponView __instance)
        {
            try
            {
                if (!JadeStaffMod.IsEnabled || __instance == null) return;
                IntPtr ptr = __instance.Pointer;
                if (StatesByView.Remove(ptr, out var oldState))
                    oldState?.Dispose();

                if (!IsJadeStaffView(__instance))
                {
                    RemoveAnimatorBindingsForView(ptr);
                    return;
                }

                EnsureAttached(__instance);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("weapon-equip", e);
            }
        }

        private static void AfterHeroWeaponViewUpdate(HeroWeaponView __instance, float __0)
        {
            try
            {
                if (!JadeStaffMod.IsEnabled || __instance == null) return;
                IntPtr ptr = __instance.Pointer;

                if (!IsJadeStaffView(__instance))
                {
                    if (StatesByView.Remove(ptr, out var oldState))
                        oldState?.Dispose();
                    RemoveAnimatorBindingsForView(ptr);
                    return;
                }

                Transform? handRoot = ResolveHandRoot(__instance);
                IntPtr handRootPtr = handRoot != null ? handRoot.Pointer : IntPtr.Zero;

                if (!StatesByView.TryGetValue(ptr, out var state) || state == null || !state.IsAlive ||
                    (state.HandRoot != null ? state.HandRoot.Pointer : IntPtr.Zero) != handRootPtr)
                {
                    state?.Dispose();
                    StatesByView.Remove(ptr);
                    state = EnsureAttached(__instance);
                    if (state == null) return;
                }

                // Refresh hero/animator binding in case avatar was swapped or loaded after OnEquip.
                RefreshHeroBinding(__instance, state);

                // Keep original template renderers hidden (game may re-enable on unsheathe).
                for (int i = 0; i < state.HiddenRenderers.Count; ++i)
                {
                    var r = state.HiddenRenderers[i];
                    if (r != null && r.enabled) r.enabled = false;
                }

                // Hot-swap mesh/textures if skin changed.
                var bundle = JadeStaffAssets.StaffModel;
                if (bundle != null && bundle.IsValid && state.AppliedSkinGeneration != JadeStaffAssets.SkinGeneration)
                    ApplyBundleToState(state, bundle, JadeStaffAssets.SkinGeneration);

                // If animator stopped controlling this staff (or missed a frame), restore hand grip rest pose.
                if (state.AnimatorControlled && Time.frameCount - state.LastAnimatorControlFrame > 1)
                    RestoreRestTransform(state);

                if (!state.AnimatorControlled)
                {
                    bool sheathed = TryReadIsSheathed(__instance);
                    bool attacking = false;
                    try
                    {
                        var melee = __instance.MeleeEffects;
                        if (melee != null)
                        {
                            if (!melee.IsBlunt) melee.IsBlunt = true;
                            attacking = melee.AttackActive || melee.CollisionActive;
                        }
                    }
                    catch { }

                    UpdateTipTrails(state, attacking && !sheathed);
                    SyncMeleeTrailLocators(state);
                }

                SyncPropertyBlock(state);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("weapon-update", e);
            }
        }

        private static void BeforeHeroWeaponViewCleanUp(HeroWeaponView __instance)
        {
            try
            {
                if (__instance == null) return;
                IntPtr ptr = __instance.Pointer;
                if (StatesByView.Remove(ptr, out var state))
                    state?.Dispose();
                RemoveAnimatorBindingsForView(ptr);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("weapon-cleanup", e);
            }
        }

        private static void AfterWeaponEnchantmentLateUpdate(WeaponEnchantmentEffect __instance)
        {
            try
            {
                if (!JadeStaffMod.IsEnabled || __instance == null || !__instance.m_isAttached) return;
                var melee = __instance.m_meleeEffects;
                if (melee == null) return;

                StaffVisualState? state = null;
                var wr = melee.WeaponRenderer;
                if (wr != null)
                    StatesByOriginalRenderer.TryGetValue(wr.Pointer, out state);
                if (state == null && melee.m_heroWeaponView != null)
                    StatesByView.TryGetValue(melee.m_heroWeaponView.Pointer, out state);
                if (state == null || !state.IsAlive) return;

                if (!melee.IsBlunt) melee.IsBlunt = true;
                SyncPropertyBlock(state);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("weapon-enchant-late", e);
            }
        }

        // ---- Core Visual Attachment -----------------------------------------------------------

        private static StaffVisualState? EnsureAttached(HeroWeaponView view)
        {
            Transform? handRoot = ResolveHandRoot(view);
            if (handRoot == null) return null;

            // Always register Hero/Animator binding even if external assets are missing so animations still work if clips exist.
            var bundle = JadeStaffAssets.StaffModel;
            if (bundle == null || !bundle.IsValid)
            {
                RegisterAnimatorOnlyBinding(view);
                return null;
            }

            // Clean up any stale container from an earlier instance.
            var stale = handRoot.Find(CustomStaffRootName);
            if (stale != null)
            {
                try
                {
                    stale.gameObject.SetActive(false);
                    stale.SetParent(null);
                    UnityObject.Destroy(stale.gameObject);
                }
                catch { }
            }

            var state = new StaffVisualState
            {
                View = view,
                ViewPtr = view.Pointer,
                HandRoot = handRoot,
                TrailStartLocator = handRoot.Find("trailStart"),
                TrailEndLocator = handRoot.Find("trailEnd"),
                HeatTrailEndLocator = handRoot.Find("heatTrailEnd"),
            };

            try
            {
                // Capture original template renderers and a valid shipped URP material before hiding.
                CollectTemplateRenderers(view, handRoot, state);

                var rootGo = new GameObject(CustomStaffRootName) { hideFlags = HideFlags.DontSave };
                state.CustomRootGo = rootGo;
                rootGo.layer = handRoot.gameObject.layer;

                Transform rootTf = rootGo.transform;
                state.CustomRoot = rootTf;
                rootTf.SetParent(handRoot);

                var meshFilterType = Il2CppType.Of<MeshFilter>();
                var meshRendererType = Il2CppType.Of<MeshRenderer>();
                var mf = rootGo.AddComponent(meshFilterType)?.TryCast<MeshFilter>()
                    ?? throw new InvalidOperationException("MeshFilter add failed");
                var mr = rootGo.AddComponent(meshRendererType)?.TryCast<MeshRenderer>()
                    ?? throw new InvalidOperationException("MeshRenderer add failed");

                state.StaffFilter = mf;
                state.StaffRenderer = mr;

                if (state.PrimaryOriginalRenderer != null)
                {
                    mr.shadowCastingMode = state.PrimaryOriginalRenderer.shadowCastingMode;
                    mr.renderingLayerMaskExt = state.PrimaryOriginalRenderer.renderingLayerMaskExt;
                }
                else
                {
                    mr.shadowCastingMode = ShadowCastingMode.On;
                }
                mr.receiveShadows = true;

                ApplyBundleToState(state, bundle, JadeStaffAssets.SkinGeneration);
                AttachEmeraldTrails(state, rootGo.layer);

                // Hide template weapon renderers only after custom mesh + materials succeed.
                for (int i = 0; i < state.HiddenRenderers.Count; ++i)
                    state.HiddenRenderers[i].enabled = false;

                if (state.PrimaryOriginalRenderer != null)
                {
                    state.PrimaryOriginalRendererPtr = state.PrimaryOriginalRenderer.Pointer;
                    StatesByOriginalRenderer[state.PrimaryOriginalRendererPtr] = state;
                }

                try
                {
                    var melee = view.MeleeEffects;
                    if (melee != null && !melee.IsBlunt) melee.IsBlunt = true;
                }
                catch { }

                RefreshHeroBinding(view, state);
                SyncPropertyBlock(state);
                SyncMeleeTrailLocators(state);

                StatesByView[view.Pointer] = state;
                JadeStaffMod.Write("JadeStaff visual attached skin=" + bundle.SkinId +
                    " hiddenTemplateRenderers=" + state.HiddenRenderers.Count +
                    " hasTemplateMat=" + (state.TemplateMaterial != null));
                return state;
            }
            catch (Exception e)
            {
                state.Dispose();
                JadeStaffMod.ReportError("weapon-attach", e);
                return null;
            }
        }

        private static void ApplyBundleToState(StaffVisualState state, JadeLoadedModelBundle bundle, int skinGen)
        {
            if (state.StaffFilter == null || state.StaffRenderer == null || state.CustomRoot == null)
                return;

            state.DestroyOwnedMaterials();

            bool isEmissiveSkin = string.Equals(bundle.SkinId, JadeStaffPolicy.EmissiveSkinKey, StringComparison.OrdinalIgnoreCase);
            Material[] mats = JadeStaffAssets.CreateMaterialsForModel(
                bundle,
                state.TemplateMaterial ?? _cachedTemplateWeaponMaterial,
                forceEmissiveGlow: isEmissiveSkin,
                state.OwnedMaterials);

            state.StaffFilter.sharedMesh = bundle.Mesh;
            var ilMats = new Il2CppReferenceArray<Material>(mats.Length);
            for (int i = 0; i < mats.Length; ++i)
                ilMats[i] = mats[i];
            state.StaffRenderer.sharedMaterials = ilMats;

            // Compute rest grip orientation: MK11 staff mesh is aligned along Z (-0.975..+0.975m);
            // rotate -90 deg around X so +Z aligns with Unity weapon socket +Y when held normally.
            Vec3 size = bundle.SourceBounds.Size;
            bool isZAligned = size.Z >= size.Y && size.Z >= size.X;
            float halfLen = MathF.Max(0.45f, (isZAligned ? size.Z : MathF.Max(size.Y, size.X)) * 0.48f);

            state.ModelScale = bundle.Scale;
            state.RestLocalPosition = new Vector3(0f, 0.12f, 0f);
            state.RestLocalRotation = isZAligned ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.identity;
            state.RestLocalScale = Vector3.one * bundle.Scale;

            state.TipLocalA = isZAligned ? new Vector3(0f, 0f, halfLen) : new Vector3(0f, halfLen, 0f);
            state.TipLocalB = isZAligned ? new Vector3(0f, 0f, -halfLen) : new Vector3(0f, -halfLen, 0f);

            if (!state.AnimatorControlled)
            {
                state.CustomRoot.localPosition = state.RestLocalPosition;
                state.CustomRoot.localRotation = state.RestLocalRotation;
                state.CustomRoot.localScale = state.RestLocalScale;
            }

            state.AppliedSkinGeneration = skinGen;
        }

        private static void AttachEmeraldTrails(StaffVisualState state, int layer)
        {
            if (state.CustomRoot == null) return;

            state.TrailMaterial = CreateEmeraldTrailMaterial(JadeStaffAssets.StaffTrailTexture);
            state.TipTrailA = JadeEmeraldRibbonTrail.Create(
                state.CustomRoot, "NRFW_JadeTrailTipA", state.TrailMaterial, layer,
                lifetime: 0.22f, startWidth: 0.11f, endWidth: 0.01f);
            state.TipTrailB = JadeEmeraldRibbonTrail.Create(
                state.CustomRoot, "NRFW_JadeTrailTipB", state.TrailMaterial, layer,
                lifetime: 0.22f, startWidth: 0.11f, endWidth: 0.01f);
            state.KickDashTrail = JadeEmeraldRibbonTrail.Create(
                state.CustomRoot, "NRFW_JadeShadowKickTrail", state.TrailMaterial, layer,
                lifetime: 0.18f, startWidth: 0.24f, endWidth: 0.02f, minDist: 0.035f);
        }

        internal static Material? CreateEmeraldTrailMaterial(Texture2D? trailTexture)
        {
            Shader? shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) return null;

            var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
            if (trailTexture != null)
            {
                try { mat.mainTexture = trailTexture; } catch { }
                try { if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", trailTexture); } catch { }
                try { if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", trailTexture); } catch { }
            }
            try { if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", EmeraldStartColor); } catch { }
            try { if (mat.HasProperty("_Color")) mat.SetColor("_Color", EmeraldStartColor); } catch { }
            return mat;
        }

        internal sealed class JadeEmeraldRibbonTrail
        {
            private const int MaxSamples = 24;
            private readonly GameObject _go;
            private readonly LineRenderer _lr;
            private readonly float _lifetime;
            private readonly float _minDistSq;
            private readonly float _baseStartWidth;
            private readonly float _baseEndWidth;
            private readonly List<(Vector3 Pos, float Time)> _samples = new(MaxSamples);
            private bool _wasEmitting;
            private float _lastWidthScale = 1.0f;
            private float _lastBrightness = 1.0f;

            private JadeEmeraldRibbonTrail(
                GameObject go,
                LineRenderer lr,
                float lifetime,
                float minDist,
                float baseStartWidth,
                float baseEndWidth)
            {
                _go = go;
                _lr = lr;
                _lifetime = lifetime;
                _minDistSq = minDist * minDist;
                _baseStartWidth = baseStartWidth;
                _baseEndWidth = baseEndWidth;
            }

            internal static JadeEmeraldRibbonTrail? Create(
                Transform parent,
                string name,
                Material? trailMaterial,
                int layer,
                float lifetime = 0.22f,
                float startWidth = 0.11f,
                float endWidth = 0.01f,
                float minDist = 0.04f)
            {
                var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
                go.layer = layer;
                Transform tf = go.transform;
                tf.SetParent(parent);
                tf.localPosition = Vector3.zero;
                tf.localRotation = Quaternion.identity;
                tf.localScale = Vector3.one;

                var lr = go.AddComponent(Il2CppType.Of<LineRenderer>())?.TryCast<LineRenderer>();
                if (lr == null)
                {
                    UnityObject.Destroy(go);
                    return null;
                }

                lr.useWorldSpace = true;
                lr.loop = false;
                lr.startWidth = startWidth;
                lr.endWidth = endWidth;
                lr.numCornerVertices = 2;
                lr.numCapVertices = 2;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.startColor = EmeraldStartColor;
                lr.endColor = EmeraldEndColor;
                lr.positionCount = 0;
                lr.enabled = false;

                try
                {
                    var grad = new Gradient();
                    var colorKeys = new Il2CppStructArray<GradientColorKey>(3);
                    colorKeys[0] = new GradientColorKey(EmeraldStartColor, 0.0f);
                    colorKeys[1] = new GradientColorKey(EmeraldMidColor, 0.45f);
                    colorKeys[2] = new GradientColorKey(EmeraldEndColor, 1.0f);

                    var alphaKeys = new Il2CppStructArray<GradientAlphaKey>(3);
                    alphaKeys[0] = new GradientAlphaKey(0.92f, 0.0f);
                    alphaKeys[1] = new GradientAlphaKey(0.60f, 0.45f);
                    alphaKeys[2] = new GradientAlphaKey(0.0f, 1.0f);

                    grad.SetKeys(colorKeys, alphaKeys);
                    lr.colorGradient = grad;
                }
                catch { }

                if (trailMaterial != null)
                    lr.sharedMaterial = trailMaterial;

                return new JadeEmeraldRibbonTrail(go, lr, lifetime, minDist, startWidth, endWidth);
            }

            internal void ApplyProfile(float widthScale, float brightness)
            {
                if (_lr == null) return;
                float ws = System.Math.Clamp(widthScale, 0.25f, 3.0f);
                float br = System.Math.Clamp(brightness, 0.5f, 2.5f);
                if (MathF.Abs(ws - _lastWidthScale) < 0.01f && MathF.Abs(br - _lastBrightness) < 0.01f)
                    return;

                _lastWidthScale = ws;
                _lastBrightness = br;

                _lr.startWidth = _baseStartWidth * ws;
                _lr.endWidth = _baseEndWidth * ws;

                Color startCol = new Color(
                    MathF.Min(1.5f, EmeraldStartColor.r * br),
                    MathF.Min(1.5f, EmeraldStartColor.g * br),
                    MathF.Min(1.5f, EmeraldStartColor.b * br),
                    MathF.Min(1.0f, EmeraldStartColor.a * MathF.Min(1.1f, br)));
                Color midCol = new Color(
                    MathF.Min(1.5f, EmeraldMidColor.r * br),
                    MathF.Min(1.5f, EmeraldMidColor.g * br),
                    MathF.Min(1.5f, EmeraldMidColor.b * br),
                    MathF.Min(1.0f, EmeraldMidColor.a * MathF.Min(1.15f, br)));

                _lr.startColor = startCol;
                _lr.endColor = EmeraldEndColor;

                try
                {
                    var grad = new Gradient();
                    var colorKeys = new Il2CppStructArray<GradientColorKey>(3);
                    colorKeys[0] = new GradientColorKey(startCol, 0.0f);
                    colorKeys[1] = new GradientColorKey(midCol, 0.45f);
                    colorKeys[2] = new GradientColorKey(EmeraldEndColor, 1.0f);

                    var alphaKeys = new Il2CppStructArray<GradientAlphaKey>(3);
                    alphaKeys[0] = new GradientAlphaKey(startCol.a, 0.0f);
                    alphaKeys[1] = new GradientAlphaKey(midCol.a, 0.45f);
                    alphaKeys[2] = new GradientAlphaKey(0.0f, 1.0f);

                    grad.SetKeys(colorKeys, alphaKeys);
                    _lr.colorGradient = grad;
                }
                catch { }
            }

            internal void Sample(Vector3 worldPos, float nowTime, bool emitting)
            {
                if (_lr == null) return;

                if (emitting && !_wasEmitting)
                    _samples.Clear();
                _wasEmitting = emitting;

                // Prune expired points from tail.
                for (int i = _samples.Count - 1; i >= 0; --i)
                {
                    if (nowTime - _samples[i].Time > _lifetime)
                        _samples.RemoveAt(i);
                }

                if (emitting)
                {
                    if (_samples.Count == 0 || (worldPos - _samples[0].Pos).sqrMagnitude >= _minDistSq)
                    {
                        _samples.Insert(0, (worldPos, nowTime));
                        if (_samples.Count > MaxSamples)
                            _samples.RemoveAt(_samples.Count - 1);
                    }
                    else
                    {
                        _samples[0] = (worldPos, nowTime);
                    }
                }

                int count = _samples.Count;
                if (count < 2)
                {
                    if (_lr.enabled)
                    {
                        _lr.positionCount = 0;
                        _lr.enabled = false;
                    }
                    return;
                }

                if (!_lr.enabled) _lr.enabled = true;
                _lr.positionCount = count;
                for (int i = 0; i < count; ++i)
                    _lr.SetPosition(i, _samples[i].Pos);
            }

            internal void Clear()
            {
                _samples.Clear();
                _wasEmitting = false;
                if (_lr != null)
                {
                    try
                    {
                        _lr.positionCount = 0;
                        _lr.enabled = false;
                    }
                    catch { }
                }
            }

            internal void Dispose()
            {
                _samples.Clear();
                if (_go != null)
                {
                    try
                    {
                        _go.SetActive(false);
                        _go.transform.SetParent(null);
                        UnityObject.Destroy(_go);
                    }
                    catch { }
                }
            }
        }

        private static void CollectTemplateRenderers(HeroWeaponView view, Transform handRoot, StaffVisualState state)
        {
            void ScanTree(Transform? t)
            {
                if (t == null) return;
                var comps = t.gameObject.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
                if (comps == null) return;
                for (int i = 0; i < comps.Length; ++i)
                {
                    var r = comps[i]?.TryCast<Renderer>();
                    ConsiderRenderer(r, state);
                }
            }

            ScanTree(handRoot);
            try { ScanTree(view.LeftHandWeapon?.Transform); } catch { }
            try { ConsiderRenderer(view.RightWeaponRenderer, state); } catch { }
            try { ConsiderRenderer(view.LeftWeaponRenderer, state); } catch { }
        }

        private static void ConsiderRenderer(Renderer? r, StaffVisualState state)
        {
            if (r == null) return;
            if (r.TryCast<TrailRenderer>() != null || r.TryCast<ParticleSystemRenderer>() != null)
                return;

            // Skip any object already under our custom staff root.
            if (state.CustomRoot != null && r.transform != null && r.transform.IsChildOf(state.CustomRoot))
                return;

            if (state.TemplateMaterial == null)
            {
                try
                {
                    var sm = r.sharedMaterial;
                    if (sm != null && sm.shader != null)
                    {
                        state.TemplateMaterial = sm;
                        _cachedTemplateWeaponMaterial = sm;
                    }
                }
                catch { }
            }

            if (state.PrimaryOriginalRenderer == null && r.TryCast<MeshRenderer>() != null)
                state.PrimaryOriginalRenderer = r;

            if (r.enabled && state.HiddenRendererPtrs.Add(r.Pointer))
                state.HiddenRenderers.Add(r);
        }

        private static void RestoreRestTransform(StaffVisualState state)
        {
            state.AnimatorControlled = false;
            if (state.CustomRoot != null)
            {
                state.CustomRoot.localPosition = state.RestLocalPosition;
                state.CustomRoot.localRotation = state.RestLocalRotation;
                state.CustomRoot.localScale = state.RestLocalScale;
            }
            if (state.StaffRenderer != null && !state.StaffRenderer.enabled)
                state.StaffRenderer.enabled = true;
            state.TipTrailA?.ApplyProfile(1.0f, 1.0f);
            state.TipTrailB?.ApplyProfile(1.0f, 1.0f);
            state.TipTrailA?.Clear();
            state.TipTrailB?.Clear();
            state.KickDashTrail?.Clear();
        }

        private static void UpdateTipTrails(StaffVisualState state, bool emitting)
        {
            if (state.CustomRoot == null) return;
            float now = Time.unscaledTime;
            if (state.TipTrailA != null)
                state.TipTrailA.Sample(state.CustomRoot.TransformPoint(state.TipLocalA), now, emitting);
            if (state.TipTrailB != null)
                state.TipTrailB.Sample(state.CustomRoot.TransformPoint(state.TipLocalB), now, emitting);
        }

        private static void SyncMeleeTrailLocators(StaffVisualState state)
        {
            if (state.HandRoot == null || state.CustomRoot == null) return;
            try
            {
                Vector3 tipAWorld = state.CustomRoot.TransformPoint(state.TipLocalA);
                Vector3 tipBWorld = state.CustomRoot.TransformPoint(state.TipLocalB);
                if (state.TrailStartLocator != null)
                    state.TrailStartLocator.localPosition = state.HandRoot.InverseTransformPoint(tipBWorld);
                if (state.TrailEndLocator != null)
                    state.TrailEndLocator.localPosition = state.HandRoot.InverseTransformPoint(tipAWorld);
                if (state.HeatTrailEndLocator != null)
                    state.HeatTrailEndLocator.localPosition = state.HandRoot.InverseTransformPoint(tipAWorld);
            }
            catch { }
        }

        private static void SyncPropertyBlock(StaffVisualState state)
        {
            if (state.PrimaryOriginalRenderer == null || state.StaffRenderer == null) return;
            try
            {
                var src = state.PrimaryOriginalRenderer;
                if (src.HasPropertyBlock())
                {
                    state.SharedMpb ??= new MaterialPropertyBlock();
                    src.GetPropertyBlock(state.SharedMpb);
                    state.StaffRenderer.SetPropertyBlock(state.SharedMpb);
                    state.HadPropertyBlock = true;
                }
                else if (state.HadPropertyBlock)
                {
                    state.StaffRenderer.SetPropertyBlock(null);
                    state.HadPropertyBlock = false;
                }
            }
            catch { }
        }

        private static void RefreshHeroBinding(HeroWeaponView view, StaffVisualState state)
        {
            try
            {
                HeroView? hero = view.HeroView;
                if (hero == null) return;
                MoonAnimator? anim = hero.Animator != null ? hero.Animator : hero.AvatarView?.Animator;
                if (anim == null || anim.Pointer == IntPtr.Zero) return;

                if (state.AnimatorPtr != IntPtr.Zero && state.AnimatorPtr != anim.Pointer)
                {
                    if (BindingsByAnimator.TryGetValue(state.AnimatorPtr, out var old) && old.Weapon.Pointer == view.Pointer)
                        BindingsByAnimator.Remove(state.AnimatorPtr);
                }

                state.Hero = hero;
                state.AnimatorPtr = anim.Pointer;
                BindingsByAnimator[anim.Pointer] = new EquippedHeroBinding(hero, view);
            }
            catch { }
        }

        private static void RegisterAnimatorOnlyBinding(HeroWeaponView view)
        {
            try
            {
                HeroView? hero = view.HeroView;
                if (hero == null) return;
                MoonAnimator? anim = hero.Animator != null ? hero.Animator : hero.AvatarView?.Animator;
                if (anim == null || anim.Pointer == IntPtr.Zero) return;
                BindingsByAnimator[anim.Pointer] = new EquippedHeroBinding(hero, view);
            }
            catch { }
        }

        private static void RemoveAnimatorBindingsForView(IntPtr viewPtr)
        {
            if (viewPtr == IntPtr.Zero || BindingsByAnimator.Count == 0) return;
            List<IntPtr>? staleKeys = null;
            foreach (var kv in BindingsByAnimator)
            {
                if (kv.Value.Weapon == null || kv.Value.Weapon.Pointer == viewPtr)
                {
                    staleKeys ??= new List<IntPtr>(2);
                    staleKeys.Add(kv.Key);
                }
            }
            if (staleKeys != null)
            {
                for (int i = 0; i < staleKeys.Count; ++i)
                    BindingsByAnimator.Remove(staleKeys[i]);
            }
        }

        private static bool IsJadeStaffView(HeroWeaponView view)
        {
            if (view == null) return false;
            try
            {
                return JadeStaffPolicy.IsJadeStaffWeaponGuid(view.WeaponData.Id.Value);
            }
            catch
            {
                return false;
            }
        }

        private static Transform? ResolveHandRoot(HeroWeaponView view)
        {
            if (view == null) return null;
            try
            {
                return view.RightHandWeapon?.Transform
                    ?? view.RightHandWeaponTransform
                    ?? view.transform.Find("weaponRoot")
                    ?? view.LeftHandWeapon?.Transform;
            }
            catch
            {
                return null;
            }
        }

        private static bool TryReadIsSheathed(HeroWeaponView view)
        {
            try { return view.IsSheated; }
            catch { return false; }
        }

        private static Vector3 ComputeCompensatedLocalScale(Transform? parent, Vector3 desiredWorldScale)
        {
            if (parent == null) return desiredWorldScale;
            Vector3 ps = parent.lossyScale;
            float ix = MathF.Abs(ps.x) > 1e-4f ? 1f / ps.x : 1f;
            float iy = MathF.Abs(ps.y) > 1e-4f ? 1f / ps.y : 1f;
            float iz = MathF.Abs(ps.z) > 1e-4f ? 1f / ps.z : 1f;
            return new Vector3(desiredWorldScale.x * ix, desiredWorldScale.y * iy, desiredWorldScale.z * iz);
        }
    }
}
