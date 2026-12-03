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
        internal static void InstallHooks(HarmonyLib.Harmony harmony, Action<string> log)
        {
            if (_hooksInstalled || harmony == null) return;
            _log = log ?? (_ => { });

            VerifyComponentLayouts();

            PatchMethod(harmony, typeof(ProjectileData), "UpdateReleasedProjectile",
                new[] { typeof(Frame), typeof(EntityRef), typeof(FP) }, typeof(void),
                nameof(BeforeUpdateReleasedProjectile), null);

            PatchMethod(harmony, typeof(ProjectileData), "ShouldMissileStop",
                new[] { typeof(Frame), typeof(EntityRef) }, typeof(bool),
                null, nameof(AfterShouldMissileStop));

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

            _hooksInstalled = true;
            _log("buckler-boomerang hooks installed=" + ArsenalBucklerCatalog.BucklerHooks.Length);
        }

        internal static void RepairBucklerAndThrowRunes(Frame f)
        {
            if (f == null) return;

            bool projReady = BoomerangEnabled && EnsureBucklerProjectileRegistered(f);
            int fixedCount = 0;
            foreach (var spec in ArsenalBucklerCatalog.ShieldActionFixes)
            {
                if (RepairShieldAction(f, spec, projReady))
                    ++fixedCount;
            }
            // projReady here only means "clone is in DynamicAssetDB"; native storage registration and the
            // final SIM READY / DEGRADED verdict come from EnsureSimulationReady in the OnInit postfix.
            _log("buckler-throw repair cloneInDynamicDb=" + projReady +
                 " actions=" + fixedCount + "/" + ArsenalBucklerCatalog.ShieldActionFixes.Length);
        }

        private static bool RepairShieldAction(Frame f, ShieldActionFixSpec spec, bool projReady)
        {
            var action = ResolveAsset<ActionData>(f, spec.ActionGuid);
            if (action == null)
            {
                _log("WARN missing ActionData for " + spec.Key + " guid=" + spec.ActionGuid);
                return false;
            }

            var anim = ResolveAsset<QuantumAnimationData>(f, spec.AnimationGuid);
            if (anim == null)
            {
                _log("WARN missing QuantumAnimationData for " + spec.Key + " guid=" + spec.AnimationGuid);
                return false;
            }

            var td = action.TimelineData;
            if (td == null)
            {
                _log("WARN null TimelineData on " + spec.Key);
                return false;
            }

            int[] segFrames = { spec.StartupFrames, spec.ActiveFrames, spec.RecoveryFrames };
            var segments = action.Segments;
            if (segments == null || segments.Count < segFrames.Length)
            {
                _log("WARN unexpected Segments on " + spec.Key);
                return false;
            }
            for (int i = 0; i < segFrames.Length; ++i)
            {
                var seg = segments[i];
                seg.FrameCount = segFrames[i];
                seg.RetimingFrames = 0;
                seg.DurationTime = FrameFP(segFrames[i]);
            }

            if (action.Animations != null && action.Animations.Count > 0)
                action.Animations[0].FrameCount = spec.TotalFrames;

            FP totalDuration = FrameFP(spec.TotalFrames);
            td.Duration = totalDuration;
            if (td.StateInfos != null && td.StateInfos.Length > 0)
                td.StateInfos[0].End = totalDuration;

            td.AttackSections = new AttackSections
            {
                ActiveStartTime = FrameFP(spec.ActiveStartFrame),
                RecoveryStartTime = FrameFP(spec.RecoveryStartFrame),
            };

            RebuildSections(td, spec, totalDuration);
            int rmKeys = CopyCurveKeys(anim.RootMotion, td.RmCurve, totalDuration);

            int colliderCount = RebuildWeaponColliders(td, anim, spec, totalDuration);
            int projCount = 0;
            // Round 3: never attach the boomerang event here. EnsureSimulationReady (OnInit postfix) attaches it
            // only after the clone is verified in the native EntityData storage, so "event present" always
            // implies "spawnable"; until then the throw is animation-only (the live-safe pre-T-087 state).
            if (spec.AddBoomerangProjectile)
                td.ProjectileEvents?.Clear();

            _log("repaired " + spec.Key +
                 " frames=" + spec.TotalFrames +
                 " segs=" + spec.StartupFrames + "+" + spec.ActiveFrames + "+" + spec.RecoveryFrames +
                 " colliders=" + colliderCount +
                 " projEvents=" + projCount +
                 " rmKeys=" + rmKeys);
            return true;
        }

        private static void RebuildSections(TimelineActionData td, ShieldActionFixSpec spec, FP totalDuration)
        {
            var sections = td.Sections;
            if (sections == null) return;
            sections.Clear();
            sections.Add(MakeSection(QuantumActionSectionId.InterruptibleByAction, FrameFP(spec.InterruptActionFrame), totalDuration));
            sections.Add(MakeSection(QuantumActionSectionId.InterruptibleByNextAttack, FrameFP(spec.InterruptActionFrame), totalDuration));
            sections.Add(MakeSection(QuantumActionSectionId.InterruptibleByAll, FrameFP(spec.InterruptAllFrame), totalDuration));
            sections.Add(MakeSection(QuantumActionSectionId.AllowActionQueueing, FrameFP(spec.QueueingStartFrame), totalDuration));
        }

        private static ActionSection2 MakeSection(QuantumActionSectionId id, FP start, FP end) => new()
        {
            Id = id,
            Start = start,
            End = end,
            WindowsStartTime = start,
            WindowEndTime = end,
            Mask = ActionType.Everything,
        };

        private static int CopyCurveKeys<T>(CurveKeyStorage<T> src, CurveKeyStorage<T> dst, FP totalDuration)
            where T : new()
        {
            if (src == null || dst == null || src.Keys == null || src.Keys.Length == 0)
                return 0;

            var srcKeys = src.Keys;
            int count = srcKeys.Length;
            var converted = new Il2CppReferenceArray<CurveKeyValuePair<T>>(count + 1);
            for (int i = 0; i < count; ++i)
            {
                converted[i] = new CurveKeyValuePair<T>
                {
                    Time = FrameFP(i),
                    Value = srcKeys[i].Value,
                };
            }
            converted[count] = new CurveKeyValuePair<T>
            {
                Time = totalDuration,
                Value = srcKeys[count - 1].Value,
            };
            dst.Keys = converted;
            return converted.Length;
        }

        private static int RebuildWeaponColliders(
            TimelineActionData td,
            QuantumAnimationData anim,
            ShieldActionFixSpec spec,
            FP totalDuration)
        {
            var list = td.WeaponColliders;
            if (list == null) return 0;

            list.Clear();
            if (spec.ColliderWindows == null || spec.ColliderWindows.Length == 0)
                return 0;

            var boneId = (CharacterBoneId)spec.BoneId;
            bool hasBone = anim.GetBoneInfo(boneId, out var boneInfo) && boneInfo != null;
            var srcPos = hasBone ? boneInfo.Positions : null;
            var srcRot = hasBone ? boneInfo.Rotations : null;

            foreach (var w in spec.ColliderWindows)
            {
                FP start = FrameFP(w.StartFrame);
                FP end = FrameFP(w.EndFrame);
                var posCurve = new FPVector3Curve();
                CopyCurveKeys(srcPos, posCurve, totalDuration);
                var rotCurve = new FPQuaternionCurve();
                CopyCurveKeys(srcRot, rotCurve, totalDuration);

                list.Add(new QuantumWeaponCollider
                {
                    BoneId = boneId,
                    ColliderIdRef = new AssetRefWeaponColliderID { Id = MakeGuid(w.ColliderGuid) },
                    StartTime = start,
                    EndTime = end,
                    WindowsStartTime = start,
                    WindowEndTime = end,
                    SubDamageId = w.SubDamageId,
                    UseAlternateStrikeData = false,
                    IsProjectile = false,
                    IsOptional = false,
                    PositionCurve = posCurve,
                    RotationCurve = rotCurve,
                    DirectionCurve = new FPVector3Curve(),
                    StrikeData = new DamageBalanceData { DamagePercentageModifier = FP.FromRaw(-ArsenalBucklerCatalog.RawFpOne) },
                });
            }
            return list.Count;
        }

        // ---- Equipped Shield & Projectile View Hooks ------------------------------------------

        private static void AfterHeroShieldOnEquip(HeroShieldView __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { RegisterHeroShieldView(__instance); }
            catch (Exception e) { ReportError("shield-equip", e); }
        }

        private static void BeforeHeroShieldRemoved(HeroShieldView __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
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
            }
            catch (Exception e) { ReportError("shield-unequip", e); }
        }

        private static void AfterHeroShieldOnUpdate(HeroShieldView __instance, float __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (__instance == null) return;
                ulong ownerRaw = RegisterHeroShieldView(__instance);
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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (__instance == null) return;
                // A pooled view can be re-bound (e.g. to a regular throwing axe) without our cleanup having run:
                // restore it first so no shield mesh or hidden axe renderer carries over.
                CleanupBoomerangVisual(__instance.Pointer);
                if (__0 == null || !__1.IsValid) return;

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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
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
                ? Quaternion.Euler(0.0f, 0.0f, 90.0f)
                : (sz.z <= sz.y && sz.z <= sz.x ? Quaternion.Euler(90.0f, 0.0f, 0.0f) : Quaternion.identity);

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
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.DamageId)).ToInt32() != 0x0C ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.State)).ToInt32() != 0x14 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.Data)).ToInt32() != 0x20 ||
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
