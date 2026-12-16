#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.TheLoop;
using Il2CppMoon.Wwise;
using Il2CppQuantum;
using UnityEngine;
using UnityEngine.Rendering;
using UnityObject = UnityEngine.Object;

namespace NRFWJadeStaff
{
    // Equips Jade's Bo Staff runtime mesh on HeroWeaponView:
    // - Identifies custom Jade Staff via BOTH WeaponData.Id AND ItemEntity (ItemComponent / ItemsAPI.GetAttachments),
    //   patching template prefab WeaponData.Id to WeaponItemGuid (same proven pattern as Nunchaku / PlagueWhip)
    // - Hides all template weapon renderers across Right/Left weapon transforms (restored cleanly on unequip/cleanup)
    // - Clones template URP weapon sharedMaterial and swaps BaseColor / Normal / Emissive / _Specular textures
    // - Syncs WeaponEnchantmentEffect MaterialPropertyBlock so elemental weapon buffs render natively
    // - Supports drift-free 6DoF weapon track takeover by reparenting directly to root_JNT during custom actions
    internal static unsafe class JadeStaffWeaponVisual
    {
        private const string CustomStaffRootName = "NRFW_JadeStaffRoot";

        private static bool _hooksInstalled;
        private static int _itemCompIdx = -1;
        private static readonly Dictionary<IntPtr, StaffVisualState> StatesByView = new();
        private static readonly Dictionary<IntPtr, StaffVisualState> StatesByOriginalRenderer = new();
        private static readonly Dictionary<IntPtr, EquippedHeroBinding> BindingsByAnimator = new();
        private static readonly Dictionary<IntPtr, HeroWeaponView> WeaponViewByHero = new();
        private static readonly HashSet<IntPtr> CopyBindingsSeenHeroes = new();
        private static readonly Dictionary<IntPtr, AssetRefWeaponStaticData> OriginalWeaponDataByView = new();

        // Cached shipped URP weapon material (shared across JadeStaffWeaponVisual & JadeRazorRangVisual).
        private static Material? _cachedTemplateWeaponMaterial;

        internal static Material? CachedTemplateWeaponMaterial => _cachedTemplateWeaponMaterial;

        internal readonly record struct EquippedHeroBinding(HeroView Hero, HeroWeaponView Weapon);

        private sealed class StaffVisualState
        {
            internal HeroWeaponView? View;
            internal HeroView? Hero;
            internal IntPtr ViewPtr;
            internal IntPtr HeroPtr;
            internal IntPtr AnimatorPtrPrimary;
            internal IntPtr AnimatorPtrSecondary;
            internal Transform? HandRoot;
            internal Transform? RestParent;
            internal Transform? TrailStartLocator;
            internal Transform? TrailEndLocator;
            internal Transform? HeatTrailEndLocator;

            internal GameObject? CustomRootGo;
            internal Transform? CustomRoot;
            internal MeshFilter? StaffFilter;
            internal MeshRenderer? StaffRenderer;
            internal Material? TemplateMaterial;
            internal readonly List<Material> OwnedMaterials = new();

            internal Vector3 TipLocalA;
            internal Vector3 TipLocalB;
            internal JadeStaffTrailView? Trail;
            internal JadeEmeraldView? Emerald;
            internal readonly JadeSoundEmitter?[] Emitters = new JadeSoundEmitter?[4];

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
            internal Quat LastAnimatorLocalRot = Quat.Identity;
            internal bool HasAnimatorLocalRot;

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
                foreach (var emitter in Emitters) emitter?.Dispose();
                Emerald?.Dispose();
                Emerald = null;
                Trail?.Dispose();
                Trail = null;
                if (PrimaryOriginalRendererPtr != IntPtr.Zero)
                {
                    StatesByOriginalRenderer.Remove(PrimaryOriginalRendererPtr);
                    PrimaryOriginalRendererPtr = IntPtr.Zero;
                }

                RemoveAnimatorBindingIfMatches(AnimatorPtrPrimary, ViewPtr);
                RemoveAnimatorBindingIfMatches(AnimatorPtrSecondary, ViewPtr);
                AnimatorPtrPrimary = IntPtr.Zero;
                AnimatorPtrSecondary = IntPtr.Zero;

                if (HeroPtr != IntPtr.Zero)
                {
                    if (WeaponViewByHero.TryGetValue(HeroPtr, out var cur) && cur != null && cur.Pointer == ViewPtr)
                        WeaponViewByHero.Remove(HeroPtr);
                    HeroPtr = IntPtr.Zero;
                }

                // Restore template prefab's original serialized WeaponData before returning to pool so
                // real shipped template weapons reusing this pooled HeroWeaponView are never hijacked.
                RestoreOriginalWeaponData(View, ViewPtr);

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

                View = null;
                Hero = null;
                HandRoot = null;
                RestParent = null;
                TrailStartLocator = null;
                TrailEndLocator = null;
                HeatTrailEndLocator = null;
                CustomRootGo = null;
                CustomRoot = null;
                StaffFilter = null;
                StaffRenderer = null;
                TemplateMaterial = null;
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

        internal static bool HasStaffBinding => WeaponViewByHero.Count > 0;

        internal static bool TryGetWeaponViewForHero(IntPtr heroPtr, out HeroWeaponView weaponView)
        {
            weaponView = null!;
            if (heroPtr == IntPtr.Zero) return false;
            if (WeaponViewByHero.TryGetValue(heroPtr, out var found) && found != null)
            {
                weaponView = found;
                return true;
            }
            return false;
        }

        internal static void CopyActiveBindings(List<EquippedHeroBinding> destination)
        {
            destination.Clear();
            if (BindingsByAnimator.Count == 0) return;
            CopyBindingsSeenHeroes.Clear();
            foreach (var b in BindingsByAnimator.Values)
            {
                if (b.Hero != null && b.Weapon != null && CopyBindingsSeenHeroes.Add(b.Hero.Pointer))
                    destination.Add(b);
            }
        }

        // Sample the polearm target before WriteBody rotates the wrist. Reading it
        // only afterwards would apply the wrist turn twice during a two-hand catch.
        internal static Quat? NativeGripRotation(IntPtr view, Transform root, JadePoseBlend blend,
            Transform? rightWrist, Transform? leftGrip)
        {
            if (!StatesByView.TryGetValue(view, out var state) || !state.IsAlive) return null;
            var parent = state.RestParent ?? state.HandRoot;
            if (parent == null) return null;
            var q = Quaternion.Inverse(root.rotation) * (parent.rotation * state.RestLocalRotation);
            var mounted = new Quat(q.x, q.y, q.z, q.w).Normalized();
            if (rightWrist == null || leftGrip == null || blend.DisplayedWrist == null) return mounted;
            var origin = root.InverseTransformPoint(parent.position);
            return blend.MountRotation(mounted, new Vec3(origin.x, origin.y, origin.z),
                ReadWrist(root, rightWrist, leftGrip));
        }

        private static Vec3 Palm(Transform root, Transform wrist, Vector3 leftOffset)
        {
            var point = root.InverseTransformPoint(wrist.TransformPoint(
                new Vector3(-leftOffset.x, -leftOffset.y, -leftOffset.z)));
            return new Vec3(point.x, point.y, point.z);
        }

        internal static Vec3? ChargePalm(IntPtr view, Transform root, Transform? wrist,
            Transform? leftGrip, out float scale)
        {
            scale = 1f;
            if (wrist == null || leftGrip == null || !StatesByView.TryGetValue(view, out var state) ||
                !state.IsAlive) return null;
            scale = state.ModelScale;
            var offset = leftGrip.localPosition;
            float squared = offset.x * offset.x + offset.y * offset.y + offset.z * offset.z;
            // Same 2–25 cm calibration range as the imported two-hand recovery.
            if (!float.IsFinite(squared) || squared is < .0004f or > .0625f ||
                !float.IsFinite(scale) || scale <= 0) return null;
            var palm = Palm(root, wrist, offset);
            return palm.IsFinite ? palm : null;
        }

        private static JadeWristPose ReadWrist(Transform root, Transform wrist, Transform leftGrip)
        {
            var palm = Palm(root, wrist, leftGrip.localPosition);
            Quaternion q = Quaternion.Inverse(root.rotation) * wrist.rotation;
            return new JadeWristPose(palm, new Quat(q.x, q.y, q.z, q.w).Normalized());
        }

        // Called inside MoonAnimator evaluation window to drive the Bo Staff directly under root_JNT
        // to avoid PostprocessChain hand-socket drag.
        internal static WeaponPose6DoF ApplyAnimatorWeaponPose(
            IntPtr heroWeaponViewPtr,
            Transform rootJnt,
            WeaponPose6DoF pose,
            float blendWeight,
            long activeActionGuid = 0,
            JadePoseBlend? returningGrip = null,
            Quat? nativeGrip = null,
            Transform? leftGrip = null,
            Transform? rightWrist = null,
            JadeTrailPose trail = default)
        {
            if (heroWeaponViewPtr == IntPtr.Zero || rootJnt == null ||
                !StatesByView.TryGetValue(heroWeaponViewPtr, out var state) || state == null || !state.IsAlive)
                return WeaponPose6DoF.Hidden;

            var staffTf = state.CustomRoot;
            if (staffTf == null) return WeaponPose6DoF.Hidden;

            state.AnimatorControlled = true;
            state.LastAnimatorControlFrame = Time.frameCount;

            if (pose.Visible)
            {
                // Reparent directly to root_JNT (1-arg SetParent, Gate 2a safe) so PostprocessChain/hand socket
                // updates never drag the 6DoF staff off its calibrated MK11 trajectory.
                if (staffTf.parent == null || staffTf.parent.Pointer != rootJnt.Pointer)
                    staffTf.SetParent(rootJnt);

                Vector3 targetLocalPos = new Vector3(pose.LocalPosition.X, pose.LocalPosition.Y, pose.LocalPosition.Z);
                Quaternion targetLocalRot = new Quaternion(pose.LocalRotation.X, pose.LocalRotation.Y, pose.LocalRotation.Z, pose.LocalRotation.W);

                Transform? restRef = state.RestParent ?? state.HandRoot;
                if ((returningGrip != null || blendWeight < 0.999f) && restRef != null)
                {
                    Vector3 restLocalPos = rootJnt.InverseTransformPoint(restRef.TransformPoint(state.RestLocalPosition));
                    Quaternion restLocalRot = Quaternion.Inverse(rootJnt.rotation) * (restRef.rotation * state.RestLocalRotation);
                    float w = Mathf.Clamp01(blendWeight);
                    if (returningGrip != null)
                    {
                        var socket = new WeaponPose6DoF(new Vec3(restLocalPos.x, restLocalPos.y, restLocalPos.z),
                            new Quat(restLocalRot.x, restLocalRot.y, restLocalRot.z, restLocalRot.w), Vec3.One, true);
                        if (nativeGrip is { } direction)
                        {
                            var origin = rootJnt.InverseTransformPoint(restRef.position);
                            var palm = new Vec3(origin.x, origin.y, origin.z);
                            // Use the same mirrored palm centre as the imported
                            // recovery. weaponRoot can still be at the prior pose.
                            if (rightWrist != null && leftGrip != null)
                            {
                                var displayed = ReadWrist(rootJnt, rightWrist, leftGrip);
                                returningGrip.DisplayedWrist = displayed;
                                palm = displayed.Palm;
                            }
                            var support = leftGrip != null ? rootJnt.InverseTransformPoint(leftGrip.position) : origin;
                            var p = state.RestLocalPosition;
                            var q = state.RestLocalRotation;
                            var lever = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(p.x, p.y, p.z),
                                System.Numerics.Quaternion.Inverse(new System.Numerics.Quaternion(q.x, q.y, q.z, q.w)));
                            pose = returningGrip.ReturnToGrip(socket, pose, w, new JadeGuardTarget(direction,
                                palm, new Vec3(support.x, support.y, support.z), new Vec3(lever.X, lever.Y, lever.Z)));
                        }
                        else
                            pose = returningGrip.ReturnToGrip(socket, pose, w);
                        targetLocalPos = new Vector3(pose.LocalPosition.X, pose.LocalPosition.Y, pose.LocalPosition.Z);
                        targetLocalRot = new Quaternion(pose.LocalRotation.X, pose.LocalRotation.Y, pose.LocalRotation.Z, pose.LocalRotation.W);
                    }
                    else
                    {
                        targetLocalPos = Vector3.Lerp(restLocalPos, targetLocalPos, w);
                        if (state.HasAnimatorLocalRot)
                        {
                            var restQ = new Quat(restLocalRot.x, restLocalRot.y, restLocalRot.z, restLocalRot.w).Normalized();
                            var tgtQ = new Quat(targetLocalRot.x, targetLocalRot.y, targetLocalRot.z, targetLocalRot.w).Normalized();
                            var blendedQ = JadePoseBlend.BlendRotation(restQ, tgtQ, state.LastAnimatorLocalRot, w);
                            targetLocalRot = new Quaternion(blendedQ.X, blendedQ.Y, blendedQ.Z, blendedQ.W);
                        }
                        else
                        {
                            targetLocalRot = Quaternion.Slerp(restLocalRot, targetLocalRot, w);
                        }
                        pose = pose with { LocalScale = Vec3.Lerp(Vec3.One, pose.LocalScale, w) };
                    }
                }

                staffTf.localRotation = targetLocalRot;
                var writtenRot = new Quat(targetLocalRot.x, targetLocalRot.y, targetLocalRot.z, targetLocalRot.w).Normalized();
                state.LastAnimatorLocalRot = writtenRot;
                state.HasAnimatorLocalRot = true;
                // The next handoff must start from the actual hand/track blend, even on interruption.
                pose = pose with
                {
                    LocalPosition = new Vec3(targetLocalPos.x, targetLocalPos.y, targetLocalPos.z),
                    LocalRotation = writtenRot
                };

                if (activeActionGuid is JadeStaffPolicy.ActionChargeD2Guid or JadeStaffPolicy.ActionChargeEarlyGuid
                    or JadeStaffPolicy.ActionChargeHoldGuid or JadeStaffPolicy.ActionRiposteGuid)
                    pose = JadeCombatClips.ClearFloor(pose, state.ModelScale);
                staffTf.localPosition = new Vector3(pose.LocalPosition.X, pose.LocalPosition.Y, pose.LocalPosition.Z);

                float sx = MathF.Max(0.01f, pose.LocalScale.X) * state.ModelScale;
                float sy = MathF.Max(0.01f, pose.LocalScale.Y) * state.ModelScale;
                float sz = MathF.Max(0.01f, pose.LocalScale.Z) * state.ModelScale;
                staffTf.localScale = new Vector3(sx, sy, sz);
            }

            if (state.StaffRenderer != null)
                state.StaffRenderer.enabled = pose.Visible;
            state.Emerald?.Update(state.View, pose.Visible, trail);

            if (pose.Visible)
                SyncMeleeTrailLocators(state);
            if (pose.Visible && trail.Beats.Count > 0 && JadeStaffMod.EnableStaffTrail)
            {
                state.Trail ??= new JadeStaffTrailView();
                state.Trail.Update(staffTf, state.TipLocalA, state.TipLocalB, trail);
            }
            else state.Trail?.Clear();
            return pose;
        }

        internal static void ReleaseAnimatorWeaponPose(IntPtr heroWeaponViewPtr)
        {
            if (heroWeaponViewPtr == IntPtr.Zero) return;
            if (!StatesByView.TryGetValue(heroWeaponViewPtr, out var state) || state == null || !state.IsAlive)
                return;
            if (!state.AnimatorControlled) return;

            RestoreRestTransform(state);
        }

        internal static SoundHost? MotionHost(IntPtr view, JadeBeat beat, int index, Transform[]? feet, out JadeOrigin origin)
        {
            origin = default;
            try
            {
                if (!StatesByView.TryGetValue(view, out var state) || !state.IsAlive) return null;
                Transform? anchor;
                Vector3 offset;
                if (beat.Tone == JadeTone.Kick)
                {
                    if (feet == null || feet.Length < 4) return null;
                    origin = beat.Origin(index, 0, 0);
                    anchor = feet[origin == JadeOrigin.RightFoot ? 3 : 1]; // L heel, L toe, R heel, R toe
                    offset = Vector3.zero;
                }
                else
                {
                    anchor = state.CustomRoot;
                    if (anchor == null || !state.AnimatorControlled || state.LastAnimatorControlFrame != Time.frameCount ||
                        state.HandRoot == null || !state.StaffRenderer!.enabled) return null;
                    var grip = state.HandRoot.position;
                    origin = beat.Origin(index, (anchor.TransformPoint(state.TipLocalA) - grip).sqrMagnitude,
                        (anchor.TransformPoint(state.TipLocalB) - grip).sqrMagnitude);
                    offset = origin == JadeOrigin.TipA ? state.TipLocalA : state.TipLocalB;
                }
                if (anchor == null) return null;
                var emitter = state.Emitters[(int)origin] ??= new JadeSoundEmitter();
                return emitter.At(anchor, offset);
            }
            catch (Exception e) { JadeStaffMod.ReportError("staff-motion-source", e); return null; }
        }

        internal static void Shutdown() => ResetForWorldChange();

        internal static void ResetForWorldChange()
        {
            foreach (var state in new List<StaffVisualState>(StatesByView.Values))
            {
                try { state?.Dispose(); } catch { }
            }
            StatesByView.Clear();
            StatesByOriginalRenderer.Clear();
            BindingsByAnimator.Clear();
            WeaponViewByHero.Clear();
            CopyBindingsSeenHeroes.Clear();
            OriginalWeaponDataByView.Clear();
            _cachedTemplateWeaponMaterial = null;
            _itemCompIdx = -1;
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

                // If template renderers were instantiated lazily after OnEquip, sweep and hide them now.
                if (state.HiddenRenderers.Count == 0 && state.HandRoot != null)
                {
                    CollectTemplateRenderers(__instance, state.HandRoot, state);
                    for (int i = 0; i < state.HiddenRenderers.Count; ++i)
                        state.HiddenRenderers[i].enabled = false;
                }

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
                    state.Emerald?.Update(state.View, state.StaffRenderer != null && state.StaffRenderer.enabled);
                    try
                    {
                        var melee = __instance.MeleeEffects;
                        if (melee != null && !melee.IsBlunt) melee.IsBlunt = true;
                    }
                    catch { }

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
                else
                    RestoreOriginalWeaponData(__instance, ptr);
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

            Transform restParent = ResolveRestParent(handRoot);

            // Clean up any stale container from an earlier instance.
            DestroyStaleContainer(handRoot);
            if (restParent.Pointer != handRoot.Pointer)
                DestroyStaleContainer(restParent);

            var state = new StaffVisualState
            {
                View = view,
                ViewPtr = view.Pointer,
                HandRoot = handRoot,
                RestParent = restParent,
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
                rootGo.layer = restParent.gameObject.layer;

                Transform rootTf = rootGo.transform;
                state.CustomRoot = rootTf;
                rootTf.SetParent(restParent);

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
                string shaderName = state.TemplateMaterial?.shader != null ? state.TemplateMaterial.shader.name : "(fallback)";
                JadeStaffMod.Write("JadeStaff visual attached: skin=" + bundle.SkinId +
                    " hiddenRenderers=" + state.HiddenRenderers.Count +
                    " shader=" + shaderName +
                    " restParent=" + restParent.name);
                return state;
            }
            catch (Exception e)
            {
                state.Dispose();
                JadeStaffMod.ReportError("weapon-attach", e);
                return null;
            }
        }

        private static void DestroyStaleContainer(Transform parent)
        {
            var stale = parent.Find(CustomStaffRootName);
            if (stale == null) return;
            try
            {
                stale.gameObject.SetActive(false);
                stale.SetParent(null);
                UnityObject.Destroy(stale.gameObject);
            }
            catch { }
        }

        // Always parent directly under weaponRoot (handRoot), whose origin (0,0,0) is Cerim's palm grip center
        // across all 16 shipped 2H halberds (avoids any (0,-0.50,0) offset from optional weaponRig children).
        private static Transform ResolveRestParent(Transform handRoot) => handRoot;

        private static void ApplyBundleToState(StaffVisualState state, JadeLoadedModelBundle bundle, int skinGen)
        {
            if (state.StaffFilter == null || state.StaffRenderer == null || state.CustomRoot == null)
                return;

            state.Emerald?.Dispose();
            state.Emerald = null;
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
            state.Emerald = JadeEmeraldView.Attach(bundle, state.CustomRoot, state.StaffFilter, state.StaffRenderer);

            // Compute rest grip orientation & ±1.40m native melee locators aligned to shipped 2H halberds:
            // - All 16 shipped 2H halberds run strictly coaxial along +Y through weaponRoot (0,0,0) with zero X/Z tilt.
            // - Staff mesh is symmetric along Z (-1.440..+1.440m, 2.880m total); -90 deg X maps +Z to weaponRoot +Y.
            // - RestLocalPosition (0, +0.42, 0) puts grip ratio at 35.4% (matching crimsonPoleaxe 35.3%),
            //   butt end at -1.02m (matching shipped halberds -1.03..-1.08m), and forward reach at +1.86m,
            //   centered cleanly inside Cerim's palm with zero floating gap or shoulder clip.
            Vec3 size = bundle.SourceBounds.Size;
            bool isZAligned = size.Z >= size.Y && size.Z >= size.X;
            float rawHalfLen = (isZAligned ? size.Z : MathF.Max(size.Y, size.X)) * 0.5f;
            float tipOffset = rawHalfLen >= 1.38f
                ? MathF.Min(1.40f, rawHalfLen - 0.04f)
                : (rawHalfLen >= 1.20f
                    ? MathF.Min(1.24f, rawHalfLen - 0.035f)
                    : MathF.Max(0.45f, rawHalfLen * 0.97f));
            float restGripY = rawHalfLen >= 1.38f
                ? JadeSpinRecovery.RestGrip
                : (rawHalfLen >= 1.20f ? 0.26f : 0.12f);

            state.ModelScale = bundle.Scale;
            state.RestLocalPosition = new Vector3(0f, restGripY, 0f);
            state.RestLocalRotation = isZAligned ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.identity;
            state.RestLocalScale = Vector3.one * bundle.Scale;

            state.Trail?.Clear();
            state.TipLocalA = isZAligned ? new Vector3(0f, 0f, tipOffset) : new Vector3(0f, tipOffset, 0f);
            state.TipLocalB = isZAligned ? new Vector3(0f, 0f, -tipOffset) : new Vector3(0f, -tipOffset, 0f);

            if (!state.AnimatorControlled)
            {
                Transform? restParent = state.RestParent ?? state.HandRoot;
                if (restParent != null && (state.CustomRoot.parent == null || state.CustomRoot.parent.Pointer != restParent.Pointer))
                    state.CustomRoot.SetParent(restParent);
                state.CustomRoot.localPosition = state.RestLocalPosition;
                state.CustomRoot.localRotation = state.RestLocalRotation;
                state.CustomRoot.localScale = state.RestLocalScale;
            }

            state.AppliedSkinGeneration = skinGen;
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
            try { ScanTree(view.RightHandWeaponTransform); } catch { }
            try { ScanTree(view.LeftHandWeapon?.Transform); } catch { }
            try { ScanTree(view.LeftHandWeaponTransform); } catch { }
            try { ScanTree(view.transform); } catch { }
            try { ConsiderRenderer(view.RightWeaponRenderer, state); } catch { }
            try { ConsiderRenderer(view.LeftWeaponRenderer, state); } catch { }
        }

        private static void ConsiderRenderer(Renderer? r, StaffVisualState state)
        {
            if (r == null) return;
            if (r.TryCast<TrailRenderer>() != null ||
                r.TryCast<LineRenderer>() != null ||
                r.TryCast<ParticleSystemRenderer>() != null)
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

            if (state.PrimaryOriginalRenderer == null &&
                (r.TryCast<MeshRenderer>() != null || r.TryCast<SkinnedMeshRenderer>() != null))
                state.PrimaryOriginalRenderer = r;

            if (r.enabled && state.HiddenRendererPtrs.Add(r.Pointer))
                state.HiddenRenderers.Add(r);
        }

        private static void RestoreRestTransform(StaffVisualState state)
        {
            state.Trail?.Clear();
            state.AnimatorControlled = false;
            state.HasAnimatorLocalRot = false;
            if (state.CustomRoot != null)
            {
                Transform? restParent = state.RestParent ?? state.HandRoot;
                if (restParent != null && (state.CustomRoot.parent == null || state.CustomRoot.parent.Pointer != restParent.Pointer))
                    state.CustomRoot.SetParent(restParent);
                state.CustomRoot.localPosition = state.RestLocalPosition;
                state.CustomRoot.localRotation = state.RestLocalRotation;
                state.CustomRoot.localScale = state.RestLocalScale;
            }
            if (state.StaffRenderer != null && !state.StaffRenderer.enabled)
                state.StaffRenderer.enabled = true;
            state.Emerald?.Update(state.View, true);
        }

        // Keep native melee anchors and enchantments independent of the cosmetic particles.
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
                if (hero == null || hero.Pointer == IntPtr.Zero) return;

                if (state.HeroPtr != IntPtr.Zero && state.HeroPtr != hero.Pointer)
                {
                    if (WeaponViewByHero.TryGetValue(state.HeroPtr, out var oldWv) && oldWv != null && oldWv.Pointer == view.Pointer)
                        WeaponViewByHero.Remove(state.HeroPtr);
                }
                state.Hero = hero;
                state.HeroPtr = hero.Pointer;
                WeaponViewByHero[hero.Pointer] = view;

                IntPtr p1 = hero.Animator != null ? hero.Animator.Pointer : IntPtr.Zero;
                IntPtr p2 = hero.AvatarView?.Animator != null ? hero.AvatarView.Animator.Pointer : IntPtr.Zero;
                if (p2 == p1) p2 = IntPtr.Zero;

                if (state.AnimatorPtrPrimary != IntPtr.Zero && state.AnimatorPtrPrimary != p1)
                    RemoveAnimatorBindingIfMatches(state.AnimatorPtrPrimary, view.Pointer);
                if (state.AnimatorPtrSecondary != IntPtr.Zero && state.AnimatorPtrSecondary != p2)
                    RemoveAnimatorBindingIfMatches(state.AnimatorPtrSecondary, view.Pointer);

                state.AnimatorPtrPrimary = p1;
                state.AnimatorPtrSecondary = p2;

                var binding = new EquippedHeroBinding(hero, view);
                if (p1 != IntPtr.Zero) BindingsByAnimator[p1] = binding;
                if (p2 != IntPtr.Zero) BindingsByAnimator[p2] = binding;
            }
            catch { }
        }

        private static void RegisterAnimatorOnlyBinding(HeroWeaponView view)
        {
            try
            {
                HeroView? hero = view.HeroView;
                if (hero == null || hero.Pointer == IntPtr.Zero) return;
                WeaponViewByHero[hero.Pointer] = view;
                var binding = new EquippedHeroBinding(hero, view);
                if (hero.Animator != null && hero.Animator.Pointer != IntPtr.Zero)
                    BindingsByAnimator[hero.Animator.Pointer] = binding;
                if (hero.AvatarView?.Animator != null && hero.AvatarView.Animator.Pointer != IntPtr.Zero)
                    BindingsByAnimator[hero.AvatarView.Animator.Pointer] = binding;
            }
            catch { }
        }

        private static void RemoveAnimatorBindingIfMatches(IntPtr animatorPtr, IntPtr viewPtr)
        {
            if (animatorPtr == IntPtr.Zero) return;
            if (BindingsByAnimator.TryGetValue(animatorPtr, out var old) &&
                (old.Weapon == null || old.Weapon.Pointer == viewPtr))
                BindingsByAnimator.Remove(animatorPtr);
        }

        private static void RemoveAnimatorBindingsForView(IntPtr viewPtr)
        {
            if (viewPtr == IntPtr.Zero) return;

            if (BindingsByAnimator.Count > 0)
            {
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

            if (WeaponViewByHero.Count > 0)
            {
                List<IntPtr>? staleHeroes = null;
                foreach (var kv in WeaponViewByHero)
                {
                    if (kv.Value == null || kv.Value.Pointer == viewPtr)
                    {
                        staleHeroes ??= new List<IntPtr>(2);
                        staleHeroes.Add(kv.Key);
                    }
                }
                if (staleHeroes != null)
                {
                    for (int i = 0; i < staleHeroes.Count; ++i)
                        WeaponViewByHero.Remove(staleHeroes[i]);
                }
            }
        }

        // Authoritative check (pool-safe, matching WeaponsViews & PlagueWhipSoftRig):
        // Whenever ItemEntity is valid and a Quantum Frame is available, ItemComponent / ItemsAPI.GetAttachments
        // is the single source of truth — preventing a pooled HeroWeaponView previously patched to WeaponItemGuid
        // from ever hijacking a real shipped template weapon on reuse.
        private static bool IsJadeStaffView(HeroWeaponView view)
        {
            if (view == null) return false;
            try
            {
                IntPtr ptr = view.Pointer;
                AssetRefWeaponStaticData currentWeaponData = view.WeaponData;
                long currentGuid = currentWeaponData.Id.Value;

                EntityRef itemEntity = view.ItemEntity;
                if (itemEntity.IsValid)
                {
                    Frame? frame = ViewFrame.Active?.GetQtnVerified()
                        ?? ViewFrame.Active?.GetQtn()
                        ?? view.HeroView?.VerifiedFrame
                        ?? view.HeroView?.PredictedFrame;
                    if (frame != null)
                    {
                        long actualGuid = ResolveActualItemGuid(frame, itemEntity);
                        if (actualGuid != 0)
                        {
                            if (JadeStaffPolicy.IsJadeStaffWeaponGuid(actualGuid))
                            {
                                PatchWeaponDataToJade(view, ptr, currentWeaponData, currentGuid);
                                return true;
                            }

                            // Definitely a different (shipped/other) weapon on a recycled pooled HeroWeaponView:
                            // scrub any leftover WeaponItemGuid back to the real item GUID and return false.
                            if (JadeStaffPolicy.IsJadeStaffWeaponGuid(currentGuid))
                            {
                                OriginalWeaponDataByView.Remove(ptr);
                                view.WeaponData = new AssetRefWeaponStaticData
                                {
                                    Id = new AssetGuid { Value = actualGuid },
                                };
                            }
                            return false;
                        }
                    }
                }

                // Fallback only when ItemEntity is invalid or Frame is unavailable (e.g. preview rig).
                if (JadeStaffPolicy.IsJadeStaffWeaponGuid(currentGuid))
                    return true;

                var rav = view.RuntimeArmamentView;
                if (rav != null &&
                    (rav.Data.Id.Value == JadeStaffPolicy.ArmamentGuid ||
                     JadeStaffPolicy.IsJadeStaffWeaponGuid(rav.Weapon.Id.Value)))
                {
                    PatchWeaponDataToJade(view, ptr, currentWeaponData, currentGuid);
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private static long ResolveActualItemGuid(Frame frame, EntityRef itemEntity)
        {
            if (_itemCompIdx <= 0)
                _itemCompIdx = ComponentTypeId.GetComponentIndex("ItemComponent");
            if (_itemCompIdx > 0 && frame.Has(itemEntity, _itemCompIdx))
            {
                var itemComp = (ItemComponent*)frame.GetPointer(itemEntity, _itemCompIdx);
                if (itemComp != null && itemComp->Data.Id.Value != 0)
                    return itemComp->Data.Id.Value;
            }

            var attachments = ItemsAPI.GetAttachments(frame, itemEntity);
            if (attachments != null && attachments.OldItemId.Id.Value != 0)
                return attachments.OldItemId.Id.Value;

            return 0;
        }

        private static void PatchWeaponDataToJade(
            HeroWeaponView view,
            IntPtr viewPtr,
            AssetRefWeaponStaticData currentWeaponData,
            long currentGuid)
        {
            if (JadeStaffPolicy.IsJadeStaffWeaponGuid(currentGuid))
                return;

            if (viewPtr != IntPtr.Zero && currentGuid != 0 && !OriginalWeaponDataByView.ContainsKey(viewPtr))
                OriginalWeaponDataByView[viewPtr] = currentWeaponData;

            view.WeaponData = new AssetRefWeaponStaticData
            {
                Id = new AssetGuid { Value = JadeStaffPolicy.WeaponItemGuid },
            };
        }

        private static void RestoreOriginalWeaponData(HeroWeaponView? view, IntPtr viewPtr)
        {
            if (viewPtr == IntPtr.Zero) return;
            if (!OriginalWeaponDataByView.Remove(viewPtr, out var original)) return;
            try
            {
                if (view != null && JadeStaffPolicy.IsJadeStaffWeaponGuid(view.WeaponData.Id.Value))
                    view.WeaponData = original;
            }
            catch { }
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
    }
}
