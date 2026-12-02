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
    internal static unsafe class ArsenalBucklerRepair
    {
        private static bool _hooksInstalled;
        private static int _projectileIdx = -1;
        private static int _transformIdx = -1;
        private static Action<string> _log = _ => { };

        private sealed class BoomerangSimState
        {
            internal bool Returning;
            internal bool Caught;
            internal long TurnTimeRaw;
            internal long LastStateTimeRaw;
        }

        private sealed class BoomerangVisualState
        {
            internal ulong OwnerRaw;
            internal bool VisualBuilt;
            internal bool CountedHandShield;
            internal GameObject VisualHost;
            internal readonly List<MeshRenderer> HiddenPhysicalRenderers = new();
            internal Quaternion BaseAlignRotation = Quaternion.identity;
            internal float SpinAngleDeg;
        }

        // T-087 Round 3: per InstanceDataStorage pointer, true = clone registered in the native
        // EntityData slot and the boomerang event attached; false = degraded (event removed).
        private static readonly Dictionary<IntPtr, bool> StorageReady = new();
        private static int _guardLogs;
        internal static volatile bool BoomerangEnabled = true;

        private static readonly Dictionary<ulong, BoomerangSimState> SimStates = new();
        private static readonly Dictionary<IntPtr, ulong> ShieldOwnerByView = new();
        private static readonly Dictionary<ulong, HeroShieldView> EquippedShieldByOwner = new();
        private static readonly Dictionary<ulong, int> ActiveFlyingCountByOwner = new();
        private static readonly Dictionary<ulong, float> HiddenDeadlineByOwner = new();
        private static readonly Dictionary<IntPtr, BoomerangVisualState> ActiveBoomerangViews = new();

        internal static void ResetRuntimeState()
        {
            SimStates.Clear();
            ShieldOwnerByView.Clear();
            EquippedShieldByOwner.Clear();
            ActiveFlyingCountByOwner.Clear();
            HiddenDeadlineByOwner.Clear();
            ActiveBoomerangViews.Clear();
            lock (StorageReady) StorageReady.Clear();
            _projectileIdx = -1;
            _transformIdx = -1;
        }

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

        // ---- T-087 Round 3: native storage registration (InitializeContentSystem.OnInit POSTFIX) ----
        //
        // Native InitializeContentSystem.ExportRandomAssets only exports static QDB assets into the
        // InstanceDataStorageSystem slots; it never enumerates DynamicAssetDB. InstantiationAPI.Create
        // resolves the spawned EntityData through InstanceDataStorageSystem.Resolve(EntityDataId), which
        // throws InstanceDataLookupException on a miss. ActionSystem.UpdateActionLayerAction catches it
        // before advancing the action clock, so an unregistered clone throws every tick until the native
        // ProblemWatchDog quits the game (excavation session 2026-12-02 22:23). Register the clone here,
        // read it back through the same native Resolve path, and fail closed by removing the
        // ProjectileEvent when anything does not check out.
        internal static void EnsureSimulationReady(Frame f)
        {
            if (f == null) return;
            InstanceDataStorageSystem storage;
            try { storage = f.InstanceDataStorage; }
            catch (Exception e) { ReportError("buckler-storage", e); return; }
            if (storage == null) return;

            // New simulation session: boomerang phases keyed by entity raw must not leak from the previous one.
            SimStates.Clear();

            string reason = BoomerangEnabled ? "clone not in DynamicAssetDB" : "disabled by enable_buckler_boomerang=false";
            bool ok = false;
            try { ok = BoomerangEnabled && EnsureBucklerProjectileRegistered(f) && RegisterCloneInStorage(f, storage, out reason) && EnsureBoomerangEventAttached(f, out reason); }
            catch (Exception e) { reason = e.GetType().Name + ": " + e.Message; ReportError("buckler-storage", e); }

            if (!ok)
            {
                try { DetachBoomerangEvent(f, reason); }
                catch (Exception e) { ReportError("buckler-detach", e); }
            }
            lock (StorageReady) StorageReady[storage.Pointer] = ok;
            _log("buckler projectile " + ArsenalBucklerPolicy.ReadinessLabel(ok) + " storage=" + storage.Pointer +
                 (ok ? "" : " reason=" + reason));
        }

        private static bool RegisterCloneInStorage(Frame f, InstanceDataStorageSystem storage, out string reason)
        {
            long id = ArsenalBucklerCatalog.BucklerThrowProjectileGuid;
            var clone = f.DynamicAssetDB?.FindAsset(MakeGuid(id))?.TryCast<ProjectileData>();
            if (clone == null || clone.Guid.Value != id) { reason = "clone missing from DynamicAssetDB"; return false; }

            var slot = storage.m_storageEntityData;
            var lookup = slot?.m_lookup;
            var list = slot?.m_storage;
            if (lookup == null || list == null) { reason = "EntityData slot unavailable"; return false; }

            // OnInit swallows native Initialize failures; require proof the static export ran.
            bool templateExported = lookup.ContainsKey(ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
            bool present = lookup.TryGetValue(id, out int idx);
            var action = ArsenalBucklerPolicy.DecideRegistration(templateExported, present);
            if (action == BucklerRegistrationAction.Fail) { reason = "native EntityData export missing (template not in storage)"; return false; }
            if (action == BucklerRegistrationAction.Add)
            {
                EntityData asEntityData = clone; // typed local selects Add(EntityData); native insert throws on duplicates
                var added = storage.Add(asEntityData);
                if (!lookup.TryGetValue(id, out idx) || idx != added.m_index) { reason = "Add readback mismatch"; return false; }
            }

            if (!ArsenalBucklerPolicy.IsValidStorageIndex(idx, list.Count)) { reason = "storage index out of range " + idx + "/" + list.Count; return false; }
            var stored = list[idx - 1];
            if (stored == null || stored.Pointer != clone.Pointer) { reason = "foreign object under clone GUID"; return false; }

            // Same lookup InstantiationAPI.Create performs.
            var viaNative = storage.Resolve(new EntityDataId { InternalId = id }).Get(f);
            if (viaNative == null || viaNative.Pointer != clone.Pointer) { reason = "native Resolve readback mismatch"; return false; }

            long viewData = clone.ViewData.Id.Value;
            _log("buckler EntityData registered index=" + idx + " added=" + (action == BucklerRegistrationAction.Add) +
                 " viewData=" + viewData + (viewData == ArsenalBucklerCatalog.ThrowAxeViewDataGuid ? "" : " (UNEXPECTED)"));
            reason = "";
            return true;
        }

        private static bool EnsureBoomerangEventAttached(Frame f, out string reason)
        {
            var td = ResolveAsset<ActionData>(f, ArsenalBucklerCatalog.ShieldThrowActionGuid)?.TimelineData;
            var events = td?.ProjectileEvents;
            if (events == null) { reason = "shield_throw TimelineData missing"; return false; }
            if (CountBoomerangEvents(events) == 1 && events.Count == 1) { reason = ""; return true; }
            // A previous session may have detached it, or a reused storage address skipped the prefix.
            int n = RebuildProjectileEvents(td, ArsenalBucklerCatalog.ThrowReleaseFrame);
            if (n != 1 || CountBoomerangEvents(events) != 1) { reason = "ProjectileEvent rebuild failed"; return false; }
            _log("buckler shield_throw ProjectileEvent re-attached");
            reason = "";
            return true;
        }

        private static int CountBoomerangEvents(Il2CppSystem.Collections.Generic.List<ActionProjectileEvent> events)
        {
            int n = 0;
            for (int i = 0; i < events.Count; ++i)
            {
                var e = events[i];
                if (e != null && e.OverrideProjectile.Id.Value == ArsenalBucklerCatalog.BucklerThrowProjectileGuid) ++n;
            }
            return n;
        }

        private static void DetachBoomerangEvent(Frame f, string reason)
        {
            var td = ResolveAsset<ActionData>(f, ArsenalBucklerCatalog.ShieldThrowActionGuid)?.TimelineData;
            td?.ProjectileEvents?.Clear();
            _log("WARN buckler projectile NOT ready (" + reason + "); shield_throw ProjectileEvents removed, throw plays as animation only");
        }

        // Hook 13 (last resort). Read-only: never adds to storage, never creates assets, never skips the
        // native method. Only acts on our clone GUID; substitutes the natively registered throwAxe data when
        // the clone is not registered for this storage, so Spawn and Release complete instead of throwing
        // every tick.
        private static void AfterGetProjectileData(Frame __0, ActionProjectileEvent __2, ref ProjectileData __result)
        {
            try
            {
                if (__0 == null || __2 == null ||
                    __2.OverrideProjectile.Id.Value != ArsenalBucklerCatalog.BucklerThrowProjectileGuid)
                    return;

                var storage = __0.InstanceDataStorage;
                bool known = false, ready = false;
                if (storage != null)
                {
                    // Only the OnInit postfix publishes readiness; this hook may also run on the main thread
                    // (BowAttackView.UpdateAimLine), so it never writes the cache.
                    lock (StorageReady) known = StorageReady.TryGetValue(storage.Pointer, out ready);
                    if (!known)
                        ready = storage.m_storageEntityData?.m_lookup?.ContainsKey(ArsenalBucklerCatalog.BucklerThrowProjectileGuid) == true;
                }
                if (!ArsenalBucklerPolicy.NeedsFallback(ready, __result != null)) return;

                var fallback = ResolveAsset<ProjectileData>(__0, ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
                if (fallback != null) __result = fallback;
                if (System.Threading.Interlocked.Increment(ref _guardLogs) <= 5)
                    _log("WARN buckler guard fallback applied=" + (fallback != null) + " known=" + known);
            }
            catch (Exception e) { ReportError("buckler-guard", e); }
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

        private static bool EnsureBucklerProjectileRegistered(Frame f)
        {
            var dyn = f.DynamicAssetDB;
            if (dyn == null)
            {
                _log("WARN buckler projectile skipped: DynamicAssetDB null");
                return false;
            }

            var projGuid = MakeGuid(ArsenalBucklerCatalog.BucklerThrowProjectileGuid);
            if (dyn.FindAsset(projGuid)?.TryCast<ProjectileData>() != null)
                return true;

            var template = ResolveAsset<ProjectileData>(f, ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
            if (template == null)
            {
                _log("WARN missing ProjectileData template throwAxeThrowableData=" +
                     ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
                return false;
            }

            var serializer = f.Context?.AssetSerializer;
            if (serializer == null)
            {
                _log("WARN AssetSerializer null; cannot clone ProjectileData");
                return false;
            }

            var rawBytes = IAssetSerializerExtensions.AssetToByteArray(serializer, template);
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer, rawBytes);
            var clone = copies != null && copies.Length == 1 ? copies[0]?.TryCast<ProjectileData>() : null;
            if (clone == null || clone.Pointer == template.Pointer)
            {
                _log("WARN ProjectileData deep clone failed");
                return false;
            }

            clone.Path = "NRFW/Arsenal/BucklerThrowProjectile";
            clone.Guid = default;
            clone.Mode = ProjectileMode.Linear;
            clone.Speed = SecOrValFP(ArsenalBucklerCatalog.BoomerangOutboundSpeed);
            clone.Lifetime = SecOrValFP(ArsenalBucklerCatalog.BoomerangLifetimeSeconds);
            clone.Gravity = FP._0;
            clone.Allow3DRotation = false;
            clone.AlignToVelocity = false;
            clone.ExplodeOnExpiration = false;
            clone.BreaksBlock = true;
            clone.HitResponse = new ProjectileCollisionResponse
            {
                ResponseType = ProjectileCollisionResponseType.Pierce,
            };
            clone.BlockResponse = new ProjectileCollisionResponse
            {
                ResponseType = ProjectileCollisionResponseType.Stop,
            };

            var strikes = clone.StrikeDamageData;
            if (strikes != null && strikes.Length > 0)
            {
                var d0 = strikes[0];
                d0.BasePoiseOffset = FP._2;
                d0.KickbackMulti = FP._1;
                d0.DamageCompoundingPercentageModifier = FP.FromRaw(-19661L); // 0.7x of throw action's 4.0x
                strikes[0] = d0;
            }

            f.AddAsset(clone, projGuid);
            var readback = dyn.FindAsset(projGuid)?.TryCast<ProjectileData>();
            if (readback == null || readback.Pointer != clone.Pointer)
            {
                _log("WARN BucklerThrowProjectile AddAsset readback mismatch");
                return false;
            }
            return true;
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

        private static int RebuildProjectileEvents(TimelineActionData td, int releaseFrame)
        {
            var list = td.ProjectileEvents;
            if (list == null) return 0;

            list.Clear();
            FP t = FrameFP(releaseFrame);
            list.Add(new ActionProjectileEvent
            {
                SpawnTime = t,
                ReleaseTime = t,
                WindowsStartTime = t,
                WindowEndTime = t,
                OverrideProjectile = new AssetRefProjectileData
                {
                    Id = MakeGuid(ArsenalBucklerCatalog.BucklerThrowProjectileGuid),
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = CharacterBoneId.LeftHandWeaponSocket,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3
                    {
                        X = FP._0,
                        Y = FP._1,
                        Z = FP.FromRaw(16384L), // 0.25m ahead at chest height so point-blank hits connect
                    },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = true,
                    UseSpawnDirectionAsFallback = true,
                    SpawnDirection = new FPVector3 { Z = FP._1 },
                },
                FollowSpawnTransform = false,
                TargetGroup = DamageTargetGroup.Enemies,
                TargetMode = ActionProjectileTargetMode.ActionTarget,
                DirectionSettings = new ActionProjectileDirectionSettings
                {
                    Enabled = true,
                    IncludeMovement = true,
                    TargetSnapConeAngle = FP.FromRaw(45L * ArsenalBucklerCatalog.RawFpOne),
                    HorizontalAngleMax = FP.FromRaw(30L * ArsenalBucklerCatalog.RawFpOne),
                },
                BehaviorOverride = new BehaviorOverrideSettings
                {
                    PierceThroughEnemies = true,
                    SpeedMultiplier = FP._1,
                },
                Charge = FP.FromRaw(-ArsenalBucklerCatalog.RawFpOne),
            });
            return list.Count;
        }

        // ---- Boomerang Simulation Hooks -------------------------------------------------------

        private static bool BeforeUpdateReleasedProjectile(ProjectileData __instance, Frame __0, EntityRef __1, FP __2)
        {
            // Native UpdateReleasedProjectile itself ends with StopProjectile (05B4FF46) and returns, so
            // "stop, then skip the original" mirrors the native terminal branch. Once a stop was attempted the
            // original must not run for this call, even if the stop threw.
            bool stopAttempted = false;
            try
            {
                if (__instance == null || __0 == null || !__1.IsValid ||
                    __instance.Guid.Value != ArsenalBucklerCatalog.BucklerThrowProjectileGuid)
                    return true;

                EnsureComponentIndices();
                if (_projectileIdx <= 0 || _transformIdx <= 0 ||
                    !__0.Has(__1, _projectileIdx) || !__0.Has(__1, _transformIdx))
                    return true;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _transformIdx);
                if (proj == null || projTf == null || proj->State != ProjectileState.Released)
                    return true;

                var state = GetOrCreateSimState(__1.Raw);
                long curTimeRaw = proj->StateTime.RawValue;
                if (curTimeRaw < state.LastStateTimeRaw)
                {
                    // Quantum predicted-frame rollback: re-derive phase cleanly from StateTime & TurnTime.
                    state.Caught = false;
                    state.Returning = curTimeRaw >= state.TurnTimeRaw;
                }
                state.LastStateTimeRaw = curTimeRaw;

                if (state.Caught)
                {
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                long maxRaw = ArsenalBucklerCatalog.SecondsToRawFP(ArsenalBucklerCatalog.BoomerangMaxSeconds);
                if (curTimeRaw >= maxRaw)
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                if (!state.Returning && curTimeRaw >= state.TurnTimeRaw)
                {
                    state.Returning = true;
                    proj->DamageId += 1;
                }

                if (!state.Returning)
                {
                    proj->Velocity.Y = FP._0;
                    return true;
                }

                if (!TryGetOwnerChestPosition(__0, proj->InstigatorRef, out var targetPos))
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                if (ComputeReturnVelocity(projTf->RawPosition, targetPos, ArsenalBucklerCatalog.BoomerangReturnSpeed,
                        ArsenalBucklerCatalog.BoomerangCatchRadius, out var retVel))
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                proj->Velocity = retVel;
            }
            catch (Exception e) { ReportError("boomerang-sim", e); }

            return !stopAttempted;
        }

        private static void AfterShouldMissileStop(ProjectileData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            try
            {
                if (__instance == null || __0 == null || !__1.IsValid ||
                    __instance.Guid.Value != ArsenalBucklerCatalog.BucklerThrowProjectileGuid)
                    return;

                EnsureComponentIndices();
                if (_projectileIdx <= 0 || _transformIdx <= 0 ||
                    !__0.Has(__1, _projectileIdx) || !__0.Has(__1, _transformIdx))
                    return;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _transformIdx);
                if (proj == null || projTf == null) return;

                var state = GetOrCreateSimState(__1.Raw);
                if (state.Returning)
                {
                    // Never allow walls/ground slopes to trap the returning shield.
                    __result = false;
                    return;
                }

                if (!__result) return;

                // Outbound shield hit static geometry: bounce back immediately as a boomerang return!
                state.Returning = true;
                if (proj->StateTime.RawValue < state.TurnTimeRaw)
                    state.TurnTimeRaw = proj->StateTime.RawValue;
                proj->DamageId += 1;

                if (TryGetOwnerChestPosition(__0, proj->InstigatorRef, out var targetPos))
                {
                    if (ComputeReturnVelocity(projTf->RawPosition, targetPos, ArsenalBucklerCatalog.BoomerangReturnSpeed,
                            ArsenalBucklerCatalog.BoomerangCatchRadius, out var retVel))
                    {
                        state.Caught = true;
                        __result = true;
                        return;
                    }
                    proj->Velocity = retVel;
                }
                else
                {
                    proj->Velocity.X = FP.FromRaw(-proj->Velocity.X.RawValue);
                    proj->Velocity.Y = FP._0;
                    proj->Velocity.Z = FP.FromRaw(-proj->Velocity.Z.RawValue);
                }

                __result = false;
            }
            catch (Exception e) { ReportError("boomerang-wall-bounce", e); }
        }

        private static BoomerangSimState GetOrCreateSimState(ulong entityRaw)
        {
            if (!SimStates.TryGetValue(entityRaw, out var state))
            {
                if (SimStates.Count > 64) SimStates.Clear();
                state = new BoomerangSimState
                {
                    TurnTimeRaw = ArsenalBucklerCatalog.SecondsToRawFP(ArsenalBucklerCatalog.BoomerangOutboundSeconds),
                };
                SimStates[entityRaw] = state;
            }
            return state;
        }

        private static bool TryGetOwnerChestPosition(Frame f, EntityRef owner, out FPVector3 chestPos)
        {
            chestPos = default;
            if (!owner.IsValid || _transformIdx <= 0 || !f.Has(owner, _transformIdx) ||
                !EntityRefExtensions.ExistsAndNotPendingDestruction(owner, f))
                return false;

            var tf = (TransformComponent*)f.GetPointer(owner, _transformIdx);
            if (tf == null) return false;
            chestPos = new FPVector3
            {
                X = tf->RawPosition.X,
                Y = FP.FromRaw(tf->RawPosition.Y.RawValue + ArsenalBucklerCatalog.RawFpOne),
                Z = tf->RawPosition.Z,
            };
            return true;
        }

        private static bool ComputeReturnVelocity(
            FPVector3 currentPos,
            FPVector3 targetPos,
            double speed,
            double catchRadius,
            out FPVector3 velocity)
        {
            double dx = (targetPos.X.RawValue - currentPos.X.RawValue) / (double)ArsenalBucklerCatalog.RawFpOne;
            double dy = (targetPos.Y.RawValue - currentPos.Y.RawValue) / (double)ArsenalBucklerCatalog.RawFpOne;
            double dz = (targetPos.Z.RawValue - currentPos.Z.RawValue) / (double)ArsenalBucklerCatalog.RawFpOne;
            double distSq = dx * dx + dy * dy + dz * dz;
            if (distSq <= catchRadius * catchRadius || distSq <= 1e-6)
            {
                velocity = default;
                return true;
            }
            double invDist = speed / System.Math.Sqrt(distSq);
            velocity = new FPVector3
            {
                X = FP.FromRaw((long)System.Math.Round(dx * invDist * ArsenalBucklerCatalog.RawFpOne)),
                Y = FP.FromRaw((long)System.Math.Round(dy * invDist * ArsenalBucklerCatalog.RawFpOne)),
                Z = FP.FromRaw((long)System.Math.Round(dz * invDist * ArsenalBucklerCatalog.RawFpOne)),
            };
            return false;
        }

        // ---- Equipped Shield & Projectile View Hooks ------------------------------------------

        private static void AfterHeroShieldOnEquip(HeroShieldView __instance)
        {
            try { RegisterHeroShieldView(__instance); }
            catch (Exception e) { ReportError("shield-equip", e); }
        }

        private static void BeforeHeroShieldRemoved(HeroShieldView __instance)
        {
            if (__instance == null) return;
            try
            {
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
            if (__instance == null) return;
            try
            {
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
            try
            {
                if (__instance == null) return;
                // A pooled view can be re-bound (e.g. to a regular throwing axe) without our cleanup having run:
                // restore it first so no shield mesh or hidden axe renderer carries over.
                if (ActiveBoomerangViews.ContainsKey(__instance.Pointer)) CleanupBoomerangVisual(__instance);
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
            if (__instance == null) return;
            try
            {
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
            if (__instance == null) return;
            try
            {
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
            if (__instance == null) return;
            try { CleanupBoomerangVisual(__instance); }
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

        private static void CleanupBoomerangVisual(ProjectileView view)
        {
            if (!ActiveBoomerangViews.TryGetValue(view.Pointer, out var state)) return;
            ActiveBoomerangViews.Remove(view.Pointer);

            // Each step isolated so one failure never leaves the pooled view or the hand shield half-restored.
            try
            {
                if (state.VisualHost != null) UnityObject.Destroy(state.VisualHost);
            }
            catch (Exception e) { ReportError("proj-view-cleanup-host", e); }
            state.VisualHost = null;

            for (int i = 0; i < state.HiddenPhysicalRenderers.Count; ++i)
            {
                try
                {
                    var mr = state.HiddenPhysicalRenderers[i];
                    if (mr != null) mr.enabled = true;
                }
                catch (Exception e) { ReportError("proj-view-cleanup-renderer", e); }
            }
            state.HiddenPhysicalRenderers.Clear();

            // Only undo what AttachShieldSpinVisual actually counted (it can return early before hiding).
            if (state.OwnerRaw != 0 && state.CountedHandShield)
            {
                state.CountedHandShield = false;
                if (ActiveFlyingCountByOwner.TryGetValue(state.OwnerRaw, out int count) && count > 1)
                {
                    ActiveFlyingCountByOwner[state.OwnerRaw] = count - 1;
                }
                else
                {
                    ActiveFlyingCountByOwner.Remove(state.OwnerRaw);
                    HiddenDeadlineByOwner.Remove(state.OwnerRaw);
                    if (EquippedShieldByOwner.TryGetValue(state.OwnerRaw, out var shieldView) && shieldView != null)
                    {
                        var shieldGo = shieldView.Shield;
                        if (shieldGo != null && !shieldGo.activeSelf)
                            shieldGo.SetActive(true);
                    }
                }
            }
        }

        // ---- Infrastructure Helpers -----------------------------------------------------------

        private static void EnsureComponentIndices()
        {
            if (_projectileIdx <= 0)
                _projectileIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
            if (_transformIdx <= 0)
                _transformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
        }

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

        private static void ReportError(string stage, Exception e) =>
            _log("ERROR[" + stage + "] " + e.GetType().Name + ": " + e.Message);

        private static AssetGuid MakeGuid(long value) => new() { Value = value };
        private static FP FrameFP(int frame) => FP.FromRaw(ArsenalBucklerCatalog.FrameToRawFP(frame));
        private static FP SecOrValFP(double val) => FP.FromRaw(ArsenalBucklerCatalog.SecondsToRawFP(val));

        private static T ResolveAsset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context?.ResourceManager?.GetAsset(MakeGuid(guid))?.TryCast<T>();
    }
}
