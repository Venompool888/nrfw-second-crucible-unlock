using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Arsenal
{
    /// <summary>
    /// Repairs Buckler and shield-throw runes (T-087):
    /// 1) Rebuilds unbaked stub timelines & invalid BoneId=1000 blade colliders on
    ///    shield_throw (86f), shield_shieldSmash (148f, BoneId=1006 + weaponColliderImpact),
    ///    and shield_shieldThrow (344f, BoneId=1006 + weaponColliderImpact2m).
    /// 2) Attaches a custom boomerang ProjectileData (cloned into DynamicAssetDB) to
    ///    shield_throw so the buckler visibly detaches from the hand, spins horizontally
    ///    outward hitting enemies, bounces/returns smoothly back to the player (hitting on
    ///    return too), and re-equips in hand on catch.
    /// </summary>
    internal static unsafe partial class ArsenalBucklerRepair
    {
        internal static void InstallHooks(HarmonyLib.Harmony harmony, Action<string> log, bool installShieldHooks = true, bool installBoomerangHooks = true)
        {
            if (_hooksInstalled || harmony == null || !installShieldHooks) return;
            _log = log ?? (_ => { });

            VerifyComponentLayouts();

            if (installBoomerangHooks)
            {
                PatchMethod(harmony, typeof(ProjectileData), "UpdateReleasedProjectile",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(FP) }, typeof(void),
                    nameof(BeforeUpdateReleasedProjectile), null);

                PatchMethod(harmony, typeof(ProjectileData), "ShouldMissileStop",
                    new[] { typeof(Frame), typeof(EntityRef) }, typeof(bool),
                    null, nameof(AfterShouldMissileStop));

                PatchMethod(harmony, typeof(ProjectileView), "OnBoundToEntity",
                    new[] { typeof(Frame), typeof(EntityRef) }, typeof(void),
                    null, nameof(AfterProjectileViewOnBound));

                PatchMethod(harmony, typeof(ProjectileView), "OnProjectileReleased",
                    Type.EmptyTypes, typeof(void),
                    null, nameof(AfterProjectileViewReleased));

                PatchMethod(harmony, typeof(ProjectileView), "OnUpdate",
                    new[] { typeof(ViewFrame), typeof(Frame), typeof(EntityRef), typeof(float) }, typeof(void),
                    null, nameof(AfterProjectileViewUpdate));

                PatchMethod(harmony, typeof(ProjectileView), "OnProjectileStopped",
                    new[] { typeof(ProjectileStopData) }, typeof(void),
                    nameof(BeforeProjectileViewCleanup), null);

                PatchMethod(harmony, typeof(ProjectileView), "OnUnboundFromEntity",
                    Type.EmptyTypes, typeof(void),
                    nameof(BeforeProjectileViewCleanup), null);

                PatchMethod(harmony, typeof(ProjectileView), "OnReturnedToPool",
                    Type.EmptyTypes, typeof(void),
                    nameof(BeforeProjectileViewCleanup), null);

                PatchMethod(harmony, typeof(ActionData), "GetProjectileData",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(ActionProjectileEvent) }, typeof(ProjectileData),
                    null, nameof(AfterGetProjectileData));
            }

            PatchMethod(harmony, typeof(HeroShieldView), "OnEquip",
                Type.EmptyTypes, typeof(void),
                null, nameof(AfterHeroShieldOnEquip));

            PatchMethod(harmony, typeof(HeroShieldView), "OnUnequip",
                Type.EmptyTypes, typeof(void),
                nameof(BeforeHeroShieldRemoved), null);

            PatchMethod(harmony, typeof(HeroShieldView), "OnReturnedToPool",
                Type.EmptyTypes, typeof(void),
                nameof(BeforeHeroShieldRemoved), null);

            PatchMethod(harmony, typeof(HeroShieldView), "OnUpdate",
                new[] { typeof(float) }, typeof(void),
                null, nameof(AfterHeroShieldOnUpdate));

            PatchMethod(harmony, typeof(TimelineActionView), "OnStartView",
                Type.EmptyTypes, typeof(void),
                nameof(BeforeTimelineActionViewOnStartView), null);

            _hooksInstalled = true;
            _log("buckler-boomerang hooks installed boomerang=" + installBoomerangHooks);
        }

        internal static void PrepareBoomerangClone(Frame f)
        {
            if (f == null) return;
            bool projReady = BoomerangEnabled && EnsureBucklerProjectileRegistered(f);
            // projReady here only means "clone is in DynamicAssetDB"; native storage registration and the
            // final SIM READY / DEGRADED verdict come from EnsureSimulationReady in the OnInit postfix.
            _log("buckler-throw cloneInDynamicDb=" + projReady);
        }

        static partial void OnResetFeedback() => ArsenalShieldFeedback.Reset();

        static partial void SanitizeClonePayloads(ProjectileData clone)
        {
            clone.ExplodeOnHit = default;
            clone.Payloads = new PayloadData();
        }

        static partial void ResolveHealthFieldOffsets(ref int amountOffset, ref int maxAmountOffset, ref bool offsetsValid)
        {
            amountOffset = -1;
            maxAmountOffset = -1;
            offsetsValid = false;
            try
            {
                IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
                if (healthClass == IntPtr.Zero) return;
                IntPtr fAmount = IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount");
                IntPtr fMaxAmount = IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_maxAmount");
                if (fAmount == IntPtr.Zero || fMaxAmount == IntPtr.Zero) return;
                int amtOff = checked((int)IL2CPP.il2cpp_field_get_offset(fAmount)) - 2 * IntPtr.Size;
                int maxOff = checked((int)IL2CPP.il2cpp_field_get_offset(fMaxAmount)) - 2 * IntPtr.Size;
                if (amtOff == ArsenalBucklerCatalog.HealthAmountOffset &&
                    maxOff == ArsenalBucklerCatalog.HealthMaxAmountOffset)
                {
                    amountOffset = amtOff;
                    maxAmountOffset = maxOff;
                    offsetsValid = true;
                }
                else
                {
                    _log("WARN buckler health offset mismatch amt=0x" + amtOff.ToString("X") + " max=0x" + maxOff.ToString("X"));
                }
            }
            catch (Exception e)
            {
                _log("WARN buckler health offset probe failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // ---- Equipped Shield & Projectile View Hooks ------------------------------------------

        private static void BeforeTimelineActionViewOnStartView(TimelineActionView __instance)
        {
            if (!ArsenalMod.IsViewActive()) return;
            try { ArsenalShieldFeedback.PrepareTimeline(__instance); }
            catch (Exception e) { ReportError("shield-timeline", e); }
        }

        private static void AfterHeroShieldOnEquip(HeroShieldView __instance)
        {
            if (!ArsenalMod.IsViewActive()) return;
            try { RegisterHeroShieldView(__instance); }
            catch (Exception e) { ReportError("shield-equip", e); }
        }

        private static void BeforeHeroShieldRemoved(HeroShieldView __instance)
        {
            try
            {
                if (__instance == null) return;
                IntPtr ptr = __instance.Pointer;
                if (ShieldOwnerByView.TryGetValue(ptr, out ulong ownerRaw))
                {
                    ShieldOwnerByView.Remove(ptr);
                    if (EquippedShieldByOwner.TryGetValue(ownerRaw, out var current) && current != null && current.Pointer == ptr)
                        EquippedShieldByOwner.Remove(ownerRaw);
                }
                if (__instance.Shield != null && !__instance.Shield.activeSelf)
                    __instance.Shield.SetActive(true);
                ArsenalShieldFeedback.ClearShield(ptr);
            }
            catch (Exception e) { ReportError("shield-unequip", e); }
        }

        private static void AfterHeroShieldOnUpdate(HeroShieldView __instance, float __0)
        {
            if (!ArsenalMod.IsViewActive()) return;
            try
            {
                if (__instance == null) return;
                ulong ownerRaw = RegisterHeroShieldView(__instance);
                ArsenalShieldFeedback.Tick(__instance);
                if (ownerRaw == 0 || __instance.Shield == null) return;

                if (HiddenDeadlineByOwner.TryGetValue(ownerRaw, out float deadline))
                {
                    if (UnityEngine.Time.unscaledTime > deadline)
                    {
                        HiddenDeadlineByOwner.Remove(ownerRaw);
                        ActiveFlyingCountByOwner.Remove(ownerRaw);
                        if (!__instance.Shield.activeSelf) __instance.Shield.SetActive(true);
                    }
                    else if (__instance.Shield.activeSelf)
                    {
                        __instance.Shield.SetActive(false);
                    }
                }
            }
            catch (Exception e) { ReportError("shield-update", e); }
        }

        private static ulong RegisterHeroShieldView(HeroShieldView view)
        {
            if (view == null || view.Pointer == IntPtr.Zero) return 0;
            var heroView = view.HeroView;
            if (heroView == null) return 0;
            var heroEntity = heroView.EntityRef;
            if (!heroEntity.IsValid) return 0;

            ulong ownerRaw = heroEntity.Raw;
            ShieldOwnerByView[view.Pointer] = ownerRaw;
            EquippedShieldByOwner[ownerRaw] = view;
            return ownerRaw;
        }

        private static void AfterProjectileViewOnBound(ProjectileView __instance, Frame __0, EntityRef __1)
        {
            try
            {
                if (__instance == null) return;
                // A pooled view can be re-bound (e.g. to a regular throwing axe) without our cleanup having run:
                // restore it first so no shield mesh or hidden axe renderer carries over.
                CleanupBoomerangVisual(__instance.Pointer);
                if (!ArsenalMod.IsViewActive() || __0 == null || !__1.IsValid) return;

                EnsureComponentIndices();
                if (_projectileIdx <= 0 || !__0.Has(__1, _projectileIdx)) return;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                if (proj == null || proj->Data.Id.Value != ArsenalBucklerCatalog.BucklerThrowProjectileGuid)
                    return;

                ActiveBoomerangViews[__instance.Pointer] = new BoomerangVisualState
                {
                    OwnerRaw = proj->InstigatorRef.Raw,
                };
            }
            catch (Exception e) { ReportError("proj-view-bound", e); }
        }

        private static void AfterProjectileViewReleased(ProjectileView __instance)
        {
            if (!ArsenalMod.IsViewActive()) return;
            try
            {
                if (__instance == null) return;
                if (ActiveBoomerangViews.TryGetValue(__instance.Pointer, out var state) && !state.VisualBuilt)
                    AttachShieldSpinVisual(__instance, state);
            }
            catch (Exception e) { ReportError("proj-view-release", e); }
        }

        private static void AfterProjectileViewUpdate(
            ProjectileView __instance,
            ViewFrame __0,
            Frame __1,
            EntityRef __2,
            float __3)
        {
            if (!ArsenalMod.IsViewActive()) return;
            try
            {
                if (__instance == null) return;
                if (!ActiveBoomerangViews.TryGetValue(__instance.Pointer, out var state)) return;
                if (!state.VisualBuilt && __instance.IsReleased)
                    AttachShieldSpinVisual(__instance, state);

                var host = state.VisualHost;
                if (host != null && host.transform != null)
                {
                    state.SpinAngleDeg = (state.SpinAngleDeg + __3 * ArsenalBucklerCatalog.BoomerangSpinDegPerSec) % 360.0f;
                    host.transform.localRotation = Quaternion.Euler(0.0f, state.SpinAngleDeg, 0.0f) * state.BaseAlignRotation;
                }
            }
            catch (Exception e) { ReportError("proj-view-update", e); }
        }

        private static void BeforeProjectileViewCleanup(ProjectileView __instance)
        {
            try { if (__instance != null) CleanupBoomerangVisual(__instance.Pointer); }
            catch (Exception e) { ReportError("proj-view-cleanup", e); }
        }

        private static void AttachShieldSpinVisual(ProjectileView view, BoomerangVisualState state)
        {
            state.VisualBuilt = true;
            if (state.OwnerRaw == 0 || !EquippedShieldByOwner.TryGetValue(state.OwnerRaw, out var shieldView) ||
                shieldView == null)
                return;

            var shieldGo = shieldView.Shield;
            if (shieldGo == null) return;

            var meshFilterType = Il2CppType.Of<MeshFilter>();
            var meshRendererType = Il2CppType.Of<MeshRenderer>();

            var srcFilters = shieldGo.GetComponentsInChildren(meshFilterType, true);
            if (srcFilters == null || srcFilters.Length == 0) return;

            // Locate primary visible shield mesh (exclude VFX trails/squeezed planes).
            UnityEngine.Mesh primaryMesh = null;
            Il2CppReferenceArray<Material> primaryMats = null;
            for (int i = 0; i < srcFilters.Length; ++i)
            {
                var mf = srcFilters[i]?.TryCast<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var mr = mf.gameObject.GetComponent(meshRendererType)?.TryCast<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                string goName = mf.gameObject.name ?? "";
                if (goName.IndexOf("Trail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    goName.IndexOf("squeezed", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                primaryMesh = mf.sharedMesh;
                primaryMats = mr.sharedMaterials;
                break;
            }
            if (primaryMesh == null) return;

            // Hide PhysicalModel's default throwAxe mesh renderers while keeping particle trails.
            var pm = view.PhysicalModel;
            if (pm != null)
            {
                var pmRenderers = pm.GetComponentsInChildren(meshRendererType, true);
                if (pmRenderers != null)
                {
                    for (int i = 0; i < pmRenderers.Length; ++i)
                    {
                        var r = pmRenderers[i]?.TryCast<MeshRenderer>();
                        if (r != null && r.enabled)
                        {
                            r.enabled = false;
                            state.HiddenPhysicalRenderers.Add(r);
                        }
                    }
                }
            }

            var bounds = primaryMesh.bounds;
            Vector3 sz = bounds.size;
            Quaternion flatAlign = sz.x <= sz.y && sz.x <= sz.z
                ? Quaternion.Euler(0.0f, 0.0f, -90.0f)
                : (sz.z <= sz.y && sz.z <= sz.x ? Quaternion.Euler(-90.0f, 0.0f, 0.0f) : Quaternion.Euler(180.0f, 0.0f, 0.0f));

            var spinHost = new GameObject("NRFW_BoomerangShieldSpin");
            state.VisualHost = spinHost; // owned from creation so cleanup always destroys it
            spinHost.transform.parent = view.transform;
            spinHost.transform.localPosition = Vector3.zero;
            spinHost.transform.localRotation = flatAlign;
            spinHost.transform.localScale = Vector3.one;

            var meshNode = new GameObject("NRFW_BoomerangShieldMesh");
            meshNode.transform.parent = spinHost.transform;
            meshNode.transform.localPosition = -bounds.center;
            meshNode.transform.localRotation = Quaternion.identity;
            meshNode.transform.localScale = Vector3.one;

            var dstMf = meshNode.AddComponent(meshFilterType)?.TryCast<MeshFilter>();
            var dstMr = meshNode.AddComponent(meshRendererType)?.TryCast<MeshRenderer>();
            if (dstMf != null && dstMr != null)
            {
                dstMf.sharedMesh = primaryMesh;
                if (primaryMats != null && primaryMats.Length > 0)
                    dstMr.sharedMaterials = primaryMats;
            }

            state.BaseAlignRotation = flatAlign;

            ActiveFlyingCountByOwner.TryGetValue(state.OwnerRaw, out int count);
            ActiveFlyingCountByOwner[state.OwnerRaw] = count + 1;
            state.CountedHandShield = true;
            HiddenDeadlineByOwner[state.OwnerRaw] = UnityEngine.Time.unscaledTime + (float)ArsenalBucklerCatalog.BoomerangLifetimeSeconds + 0.35f;
            if (shieldGo.activeSelf) shieldGo.SetActive(false);
        }

        // ---- Infrastructure Helpers -----------------------------------------------------------

        private static void VerifyComponentLayouts()
        {
            if (sizeof(EntityRef) != 8 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.DamageFlags)).ToInt32() != 0x00 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.DamageId)).ToInt32() != 0x0C ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.State)).ToInt32() != 0x14 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.Data)).ToInt32() != 0x20 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.FiringWeaponData)).ToInt32() != 0x28 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.InstigatorRef)).ToInt32() != 0x30 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.StateTime)).ToInt32() != 0x60 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.Velocity)).ToInt32() != 0xB0 ||
                Marshal.OffsetOf<TransformComponent>(nameof(TransformComponent.RawPosition)).ToInt32() != 0x08)
            {
                throw new InvalidOperationException("Quantum ProjectileComponent/TransformComponent layout mismatch.");
            }
        }

        private static void PatchMethod(
            HarmonyLib.Harmony harmony,
            Type targetType,
            string name,
            Type[] args,
            Type returns,
            string prefix,
            string postfix)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var method = targetType.GetMethod(name, flags, null, args, null);
            if (method == null || method.ReturnType != returns)
                throw new MissingMethodException(targetType.FullName, name);

            HarmonyMethod pre = prefix == null ? null
                : new HarmonyMethod(typeof(ArsenalBucklerRepair).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static));
            HarmonyMethod post = postfix == null ? null
                : new HarmonyMethod(typeof(ArsenalBucklerRepair).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(method, prefix: pre, postfix: post);
        }


    }
}
