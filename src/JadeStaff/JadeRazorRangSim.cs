#nullable enable
using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace NRFWJadeStaff
{
    internal static unsafe class JadeRazorRangSim
    {
        private sealed class RazorRangFlightState
        {
            internal bool StraightEntered;
            internal bool WeaponBound;
            internal bool HasOrbitOrigin;
            internal double OrbitStartAngleRad;
            internal double AimDirX;
            internal double AimDirZ;
            internal long LastStateTimeRaw;
            internal bool Expired;
        }

        private static readonly Dictionary<ulong, RazorRangHoldState> HoldStatesByHero = new();
        private static readonly Dictionary<ulong, RazorRangFlightState> FlightStatesByProjectile = new();
        private static readonly List<EntityRef> TrackedHeroes = new();
        private static Il2CppSystem.Collections.Generic.List<EntityRef>? _entityScanBuffer;
        private static int _lastHeroScanFrame = -999;

        private static int _heroIdx = -1;
        private static int _actionIdx = -1;
        private static int _focusIdx = -1;
        private static int _pawnIdx = -1;
        private static int _playerCtrlIdx = -1;
        private static int _weaponIdx = -1;
        private static int _projectileIdx = -1;
        private static int _transformIdx = -1;
        private static bool _indicesResolved;
        private static int _guardFallbackLogs;

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            JadeStaffMod.PatchPostfix(harmony, typeof(EndOfFrameSystem), "Update",
                new[] { typeof(Frame) }, typeof(void),
                typeof(JadeRazorRangSim), nameof(AfterEndOfFrame));

            JadeStaffMod.PatchPostfix(harmony, typeof(ActionData), "GetProjectileData",
                new[] { typeof(Frame), typeof(EntityRef), typeof(ActionProjectileEvent) }, typeof(ProjectileData),
                typeof(JadeRazorRangSim), nameof(AfterGetProjectileData));

            JadeStaffMod.PatchPrefix(harmony, typeof(ProjectileData), "UpdateReleasedProjectile",
                new[] { typeof(Frame), typeof(EntityRef), typeof(FP) }, typeof(void),
                typeof(JadeRazorRangSim), nameof(BeforeUpdateReleasedProjectile));

            JadeStaffMod.PatchPostfix(harmony, typeof(ProjectileData), "ShouldMissileStop",
                new[] { typeof(Frame), typeof(EntityRef) }, typeof(bool),
                typeof(JadeRazorRangSim), nameof(AfterShouldMissileStop));
        }

        internal static void ResetRuntime()
        {
            HoldStatesByHero.Clear();
            FlightStatesByProjectile.Clear();
            TrackedHeroes.Clear();
            _entityScanBuffer?.Clear();
            _lastHeroScanFrame = -999;
            _guardFallbackLogs = 0;
        }

        private static void EnsureComponentIndices()
        {
            if (_indicesResolved) return;
            _heroIdx = ComponentTypeId.GetComponentIndex("HeroComponent");
            _actionIdx = ComponentTypeId.GetComponentIndex("ActionComponent");
            _focusIdx = ComponentTypeId.GetComponentIndex("FocusComponent");
            _pawnIdx = ComponentTypeId.GetComponentIndex("PawnComponent");
            _playerCtrlIdx = ComponentTypeId.GetComponentIndex("PlayerControllerComponent");
            _weaponIdx = ComponentTypeId.GetComponentIndex("WeaponComponent");
            _projectileIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
            _transformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
            _indicesResolved = true;
        }

        // ---- Verified End-of-Frame Tick: Hold-to-Chain 2nd Throw + Static Slot + Shop ---------

        private static void AfterEndOfFrame(Frame __0)
        {
            try
            {
                if (!JadeStaffMod.IsEnabled || __0 == null || !__0.IsVerified) return;
                var session = JadeStaffRegistry.SessionFor(__0);
                if (session == null) return;

                JadeStaffShop.TickShopAndGrants(__0, session);
                if (!JadeStaffMod.IsOfflineFrame(__0)) return;

                EnsureComponentIndices();
                if (_heroIdx <= 0 || _actionIdx <= 0) return;

                RefreshHeroesIfNeeded(__0);
                for (int i = 0; i < TrackedHeroes.Count; ++i)
                {
                    var hero = TrackedHeroes[i];
                    if (!hero.IsValid || !__0.Exists(hero) || !__0.Has(hero, _actionIdx)) continue;

                    EnsureJadeStaffStaticRuneSlot(__0, hero);
                    StepHeroHoldToChain(__0, session, hero);
                }

                PruneDeadProjectiles(__0);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("end-of-frame", e);
            }
        }

        private static void RefreshHeroesIfNeeded(Frame f)
        {
            if (f.Number - _lastHeroScanFrame < 15 && TrackedHeroes.Count > 0) return;
            _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _entityScanBuffer.Clear();
            f.GetAllEntityRefs(_entityScanBuffer);
            TrackedHeroes.Clear();
            for (int i = 0; i < _entityScanBuffer.Count; ++i)
            {
                var e = _entityScanBuffer[i];
                if (e.IsValid && f.Has(e, _heroIdx) && f.Has(e, _actionIdx))
                    TrackedHeroes.Add(e);
            }
            _lastHeroScanFrame = f.Number;
        }

        private static void EnsureJadeStaffStaticRuneSlot(Frame f, EntityRef hero)
        {
            if (_weaponIdx <= 0) return;
            var mainhand = EquipmentAPI.GetEquippedMainhand(f, hero);
            if (!mainhand.IsValid || !f.Has(mainhand, _weaponIdx)) return;

            var arm = ArmamentAPI.TryGetRuntimeArmament(f, mainhand);
            if (arm == null || arm.Id.Value != JadeStaffPolicy.ArmamentGuid) return;

            var wc = (WeaponComponent*)f.GetPointer(mainhand, _weaponIdx);
            if (wc == null) return;

            var slots = (HeroRuneSlot*)&wc->_RuneSlots_;
            if (slots[0].Rune.m_index == 0 &&
                (slots[0].IsStaticSlot.Value == 0 || slots[0].Unlocked.Value == 0 || slots[0].SlotOverwritten.Value != 0))
            {
                slots[0].IsStaticSlot = new QBoolean { Value = 1 };
                slots[0].Unlocked = new QBoolean { Value = 1 };
                slots[0].SlotOverwritten = default;
                f.Events.RuneWeaponModificationEvent(hero, RuneModificationType.ArmamentReload, default, mainhand, 0);
                JadeStaffMod.Write("synced static Razor-Rang slot on equipped Jade Staff entity=" + mainhand.Raw);
            }
        }

        private static void StepHeroHoldToChain(Frame f, JadeStaffRegistry.RegistrySession session, EntityRef hero)
        {
            var ac = (ActionComponent*)f.GetPointer(hero, _actionIdx);
            if (ac == null) return;

            long activeActionGuid = ac->ActionLayerData.Id.Value;
            if (activeActionGuid != JadeStaffPolicy.ActionRazorRang1Guid)
            {
                HoldStatesByHero.Remove(hero.Raw);
                return;
            }

            int reqId = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
            long curTimeRaw = ac->ActionCtx.Time.RawValue;
            bool isHolding = ReadIsHoldingRuneInput(f, hero, ac);

            int secondCost = JadeStaffMod.ConfiguredFocusCost;
            FP secondCostFp = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(secondCost));
            FocusComponent* focus = _focusIdx > 0 && f.Has(hero, _focusIdx)
                ? (FocusComponent*)f.GetPointer(hero, _focusIdx)
                : null;
            bool hasEnoughFocus = focus != null && focus->HasAmount(secondCostFp);

            if (!HoldStatesByHero.TryGetValue(hero.Raw, out var state))
                HoldStatesByHero[hero.Raw] = state = new RazorRangHoldState();

            var outcome = JadeStaffPolicy.StepRazorRangHold(
                state,
                reqId,
                curTimeRaw,
                session.RazorRang1Spec.HoldBranchFrame,
                isHolding,
                hasEnoughFocus);

            if (outcome == RazorRangHoldOutcome.TriggerSecondThrow &&
                focus != null &&
                session.Actions.TryGetValue(JadeStaffPolicy.ActionRazorRang2Guid, out var secondAction) &&
                secondAction != null)
            {
                // ActionRazorRang2Guid carries Cost = Focus: secondCost; ActionComponent.Execute ->
                // ActionData.Execute -> Hero.TryConsumeCost atomically drains Focus once (and respects
                // Focus cost reduction modifiers + FocusSpent events). Do not drain manually here.
                int execResult = ac->Execute(f, secondAction, null, false, FP._0, ActionComponent.ActionLayer, false, true, default);
                JadeStaffMod.Write("razorRang hold-chain 2nd throw hero=" + hero.Raw +
                                   " heldTicks=" + state.HeldFrames + " focusCost=" + secondCost + " exec=" + execResult);
            }
            else if (outcome == RazorRangHoldOutcome.FinishInsufficientFocus)
            {
                JadeStaffMod.Write("razorRang hold-chain skipped (insufficient focus) hero=" + hero.Raw +
                                   " need=" + secondCost);
            }
        }

        private static bool ReadIsHoldingRuneInput(Frame f, EntityRef hero, ActionComponent* ac)
        {
            if (ac->ActionCtx.HoldingInput.Value != 0)
                return true;

            if (_pawnIdx <= 0 || _playerCtrlIdx <= 0 || !f.Has(hero, _pawnIdx))
                return false;

            var pawn = (PawnComponent*)f.GetPointer(hero, _pawnIdx);
            if (pawn == null || !pawn->ControllerRef.IsValid || !f.Has(pawn->ControllerRef, _playerCtrlIdx))
                return false;

            var pc = (PlayerControllerComponent*)f.GetPointer(pawn->ControllerRef, _playerCtrlIdx);
            if (pc == null) return false;

            Input* inp = f.GetPlayerInput(pc->Player);
            if (inp == null) return false;

            var holdBtn = PlayerControllerUtils.GetHoldButtonForAttack(pc->CurrentActionInfo.AttackType);
            if (holdBtn != InputButtonId.Invalid && inp->IsButtonDown(holdBtn))
                return true;

            int mods = (int)inp->Modifiers;
            return (mods & JadeStaffPolicy.InputModifierSpecialAttackMask) != 0 ||
                   ((mods & JadeStaffPolicy.InputModifierSpecial) != 0 && inp->Attack.IsDown);
        }

        // ---- Last-Resort Unregistered Clone Guard (ActionData.GetProjectileData Postfix) ------

        private static void AfterGetProjectileData(Frame __0, ActionProjectileEvent __2, ref ProjectileData __result)
        {
            try
            {
                if (__0 == null || __2 == null ||
                    __2.OverrideProjectile.Id.Value != JadeStaffPolicy.RazorRangProjectileGuid)
                    return;

                var session = JadeStaffRegistry.SessionFor(__0);
                if (session != null && session.ProjectileSimReady && session.Projectile != null &&
                    __result != null && __result.Pointer == session.Projectile.Pointer)
                    return;

                var fallback = JadeStaffMod.ResolveAsset<ProjectileData>(__0, JadeStaffPolicy.ThrowAxeProjectileTemplateGuid);
                if (fallback != null) __result = fallback;
                if (++_guardFallbackLogs <= 5)
                    JadeStaffMod.Write("WARN razorRang GetProjectileData guard fallback applied=" + (fallback != null));
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("proj-guard", e);
            }
        }

        // ---- 2-Phase Boomerang Simulation (Orbit 1 full loop -> Straight High-Speed Pierce) ---

        private static bool BeforeUpdateReleasedProjectile(ProjectileData __instance, Frame __0, EntityRef __1, FP __2)
        {
            bool stopAttempted = false;
            try
            {
                if (__instance == null || __0 == null || !__1.IsValid ||
                    __instance.Guid.Value != JadeStaffPolicy.RazorRangProjectileGuid)
                    return true;

                if (!__0.IsVerified || !JadeStaffMod.IsOfflineFrame(__0))
                    return true;

                EnsureComponentIndices();
                if (_projectileIdx <= 0 || _transformIdx <= 0 ||
                    !__0.Has(__1, _projectileIdx) || !__0.Has(__1, _transformIdx))
                    return true;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _transformIdx);
                if (proj == null || projTf == null || proj->State != ProjectileState.Released)
                    return true;

                if (!FlightStatesByProjectile.TryGetValue(__1.Raw, out var state))
                    FlightStatesByProjectile[__1.Raw] = state = new RazorRangFlightState();

                if (!state.WeaponBound)
                {
                    proj->DamageFlags &= ~DamageFlags.IgnoreEntityBaseDamage;
                    var mainhand = EquipmentAPI.GetEquippedMainhand(__0, proj->InstigatorRef);
                    if (mainhand.IsValid) proj->FiringWeaponData = mainhand;
                    state.WeaponBound = true;
                }

                long curTimeRaw = proj->StateTime.RawValue;
                if (curTimeRaw < state.LastStateTimeRaw)
                {
                    state.Expired = false;
                    state.StraightEntered = curTimeRaw >= JadeStaffPolicy.SecondsToRawFP(JadeStaffPolicy.RazorRangOrbitDurationSeconds);
                }
                state.LastStateTimeRaw = curTimeRaw;

                if (state.Expired)
                {
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, (ProjectileStopReason)JadeStaffPolicy.ProjectileStopReasonExpired, projTf->RawPosition, default);
                    FlightStatesByProjectile.Remove(__1.Raw);
                    return false;
                }

                const double invFp = 1.0 / JadeStaffPolicy.RawFpOne;
                double curX = projTf->RawPosition.X.RawValue * invFp;
                double curY = projTf->RawPosition.Y.RawValue * invFp;
                double curZ = projTf->RawPosition.Z.RawValue * invFp;
                double ownerX = curX, ownerY = curY - JadeStaffPolicy.RazorRangChestHeightOffsetMeters, ownerZ = curZ;
                double aimX = state.AimDirX, aimZ = state.AimDirZ;

                if (proj->InstigatorRef.IsValid && __0.Has(proj->InstigatorRef, _transformIdx))
                {
                    var ownerTf = (TransformComponent*)__0.GetPointer(proj->InstigatorRef, _transformIdx);
                    if (ownerTf != null)
                    {
                        ownerX = ownerTf->RawPosition.X.RawValue * invFp;
                        ownerY = ownerTf->RawPosition.Y.RawValue * invFp;
                        ownerZ = ownerTf->RawPosition.Z.RawValue * invFp;

                        if (!state.HasOrbitOrigin)
                        {
                            var fwd = ownerTf->GetForward2D();
                            double fx = fwd.X.RawValue * invFp;
                            double fz = fwd.Y.RawValue * invFp;
                            double flen = Math.Sqrt(fx * fx + fz * fz);
                            if (flen > 1e-4) { fx /= flen; fz /= flen; }
                            else { fx = 0.0; fz = 1.0; }

                            // Start orbiting smoothly from the actual spawn offset around the thrower (no frame-0 snap).
                            state.OrbitStartAngleRad = JadeStaffPolicy.ComputeInitialOrbitAngleRad(curX, curZ, ownerX, ownerZ, fx, fz);
                            state.AimDirX = fx;
                            state.AimDirZ = fz;
                            state.HasOrbitOrigin = true;
                        }

                        if (!state.StraightEntered)
                        {
                            ResolveLiveAimDirection(__0, proj->InstigatorRef, ownerTf, ownerX, ownerZ, out aimX, out aimZ);
                            state.AimDirX = aimX;
                            state.AimDirZ = aimZ;
                        }
                    }
                }

                double stateTimeSec = curTimeRaw * invFp;
                double dtSec = __2.RawValue > 0 ? __2.RawValue * invFp : (1.0 / JadeStaffPolicy.TargetFramerate);

                var step = JadeStaffPolicy.ComputeRazorRangFlightStep(
                    stateTimeSec, dtSec,
                    JadeStaffPolicy.RazorRangOrbitDurationSeconds,
                    JadeStaffPolicy.RazorRangOrbitRadiusMeters,
                    JadeStaffPolicy.RazorRangChestHeightOffsetMeters,
                    JadeStaffPolicy.RazorRangStraightSpeedMetersPerSec,
                    JadeStaffPolicy.RazorRangMaxLifetimeSeconds,
                    state.OrbitStartAngleRad,
                    state.StraightEntered,
                    curX, curY, curZ,
                    ownerX, ownerY, ownerZ,
                    state.AimDirX, state.AimDirZ);

                if (step.ShouldExpire)
                {
                    state.Expired = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, (ProjectileStopReason)JadeStaffPolicy.ProjectileStopReasonExpired, projTf->RawPosition, default);
                    FlightStatesByProjectile.Remove(__1.Raw);
                    return false;
                }

                if (step.EnteredStraightThisTick)
                {
                    state.StraightEntered = true;
                    // Refresh DamageId on orbit -> straight transition so close-range foes hit during orbit
                    // can also take the straight launch strike.
                    proj->DamageId += 1;
                }

                proj->Velocity = new FPVector3
                {
                    X = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(step.VelocityX)),
                    Y = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(step.VelocityY)),
                    Z = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(step.VelocityZ)),
                };
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("razorRang-flight", e);
            }

            return !stopAttempted;
        }

        private static void AfterShouldMissileStop(ProjectileData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            try
            {
                if (!__result || __instance == null || __0 == null || !__1.IsValid ||
                    __instance.Guid.Value != JadeStaffPolicy.RazorRangProjectileGuid)
                    return;

                // Never let walls or slopes destroy the glaive during its close-body orbit phase.
                if (FlightStatesByProjectile.TryGetValue(__1.Raw, out var state) && !state.StraightEntered)
                    __result = false;
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("razorRang-stop", e);
            }
        }

        private static void ResolveLiveAimDirection(
            Frame f, EntityRef owner, TransformComponent* ownerTf,
            double ownerX, double ownerZ, out double dirX, out double dirZ)
        {
            const double invFp = 1.0 / JadeStaffPolicy.RawFpOne;

            // Prefer locked / soft-locked target from PlayerControllerComponent, then ActionCtx.Target, then hero Forward2D.
            EntityRef target = default;
            if (_pawnIdx > 0 && _playerCtrlIdx > 0 && f.Has(owner, _pawnIdx))
            {
                var pawn = (PawnComponent*)f.GetPointer(owner, _pawnIdx);
                if (pawn != null && pawn->ControllerRef.IsValid && f.Has(pawn->ControllerRef, _playerCtrlIdx))
                {
                    var pc = (PlayerControllerComponent*)f.GetPointer(pawn->ControllerRef, _playerCtrlIdx);
                    if (pc != null)
                        target = pc->LockedTargetInternal.IsValid ? pc->LockedTargetInternal : pc->SoftLockTargetInternal;
                }
            }
            if (!target.IsValid && _actionIdx > 0 && f.Has(owner, _actionIdx))
            {
                var ac = (ActionComponent*)f.GetPointer(owner, _actionIdx);
                if (ac != null) target = ac->ActionCtx.Target;
            }

            if (target.IsValid && AiUtils.ExistsAlive(f, target) && f.Has(target, _transformIdx))
            {
                var tTf = (TransformComponent*)f.GetPointer(target, _transformIdx);
                if (tTf != null)
                {
                    double dx = tTf->RawPosition.X.RawValue * invFp - ownerX;
                    double dz = tTf->RawPosition.Z.RawValue * invFp - ownerZ;
                    double len = Math.Sqrt(dx * dx + dz * dz);
                    if (len > 1e-4)
                    {
                        dirX = dx / len;
                        dirZ = dz / len;
                        return;
                    }
                }
            }

            var fwd = ownerTf->GetForward2D();
            double fx = fwd.X.RawValue * invFp;
            double fz = fwd.Y.RawValue * invFp;
            double flen = Math.Sqrt(fx * fx + fz * fz);
            if (flen > 1e-4) { dirX = fx / flen; dirZ = fz / flen; }
            else { dirX = 0.0; dirZ = 1.0; }
        }

        private static void PruneDeadProjectiles(Frame f)
        {
            if (FlightStatesByProjectile.Count == 0 || (f.Number % 30) != 0) return;
            foreach (ulong raw in new List<ulong>(FlightStatesByProjectile.Keys))
            {
                var e = new EntityRef { Raw = raw };
                if (!EntityRefExtensions.ExistsAndNotPendingDestruction(e, f))
                    FlightStatesByProjectile.Remove(raw);
            }
        }
    }
}
