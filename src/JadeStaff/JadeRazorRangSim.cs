#nullable enable
using System;
using System.Collections.Concurrent;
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
            internal bool HasExplicitLock;
            internal double OrbitStartAngleRad;
            internal double AimDirX;
            internal double AimDirZ;
            internal long LastStateTimeRaw;
            internal bool Expired;
            internal int StopFailures;
        }

        private const int QuarantineLimit = 8;
        private const int QuarantineFrames = 600;

        private static readonly Dictionary<ulong, RazorRangHoldState> HoldStatesByHero = new();
        private static readonly Dictionary<ulong, RazorRangFlightState> FlightStatesByProjectile = new();
        private static readonly ConcurrentDictionary<ulong, bool> StraightPhaseFlags = new();
        private static readonly Dictionary<ulong, long> Quarantine = new();
        private static readonly HashSet<long> LoggedFirstActions = new();
        private static readonly Dictionary<ulong, JadeStudioCombo.CadenceTrace> ComboTraces = new();
        private static readonly Dictionary<ulong, JadeComboChainTrace> ComboChainTraces = new();
        private static readonly List<EntityRef> TrackedHeroes = new();
        private static readonly List<RazorRangSoftLockCandidate> SoftLockCandidateBuffer = new(32);
        private static Il2CppSystem.Collections.Generic.List<EntityRef>? _entityScanBuffer;
        private static Il2CppSystem.Collections.Generic.List<EntityRef>? _softLockScanBuffer;
        private static int _lastHeroScanFrame = -999;
        private static long _quarantineTicks;
        private static bool _flightDisabled;
        private static bool _loggedFirstProjSpawn;
        private static bool _loggedFirstProjStraight;
        private static bool _loggedFirstSecondThrow;

        private static int _heroIdx = -1;
        private static int _npcIdx = -1;
        private static int _actionIdx = -1;
        private static int _focusIdx = -1;
        private static int _pawnIdx = -1;
        private static int _playerCtrlIdx = -1;
        private static int _weaponIdx = -1;
        private static int _comboIdx = -1;
        private static int _projectileIdx = -1;
        private static int _transformIdx = -1;
        private static bool _indicesResolved;
        private static int _guardFallbackLogs;
        private static int _comboDiagErrors;

        /// <summary>
        /// Thread-safe query for JadeRazorRangVisual so the projectile SoundHost can fire the
        /// straight-launch Wwise cue the instant the glaive exits its close-body orbit phase.
        /// </summary>
        internal static bool IsProjectileInStraightPhase(ulong entityRaw) =>
            entityRaw != 0UL && StraightPhaseFlags.TryGetValue(entityRaw, out bool straight) && straight;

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
            StraightPhaseFlags.Clear();
            Quarantine.Clear();
            LoggedFirstActions.Clear();
            ComboTraces.Clear();
            ComboChainTraces.Clear();
            JadeRunSimulation.Reset();
            TrackedHeroes.Clear();
            SoftLockCandidateBuffer.Clear();
            _entityScanBuffer?.Clear();
            _softLockScanBuffer?.Clear();
            _lastHeroScanFrame = -999;
            _guardFallbackLogs = 0;
            _comboDiagErrors = 0;
            _quarantineTicks = 0;
            _flightDisabled = false;
            _loggedFirstProjSpawn = false;
            _loggedFirstProjStraight = false;
            _loggedFirstSecondThrow = false;
            JadeHeavyAndParryMoves.ResetChargeState();
        }

        private static void EnsureComponentIndices()
        {
            if (_indicesResolved) return;
            _heroIdx = ComponentTypeId.GetComponentIndex("HeroComponent");
            _npcIdx = ComponentTypeId.GetComponentIndex("NpcComponent");
            _actionIdx = ComponentTypeId.GetComponentIndex("ActionComponent");
            _focusIdx = ComponentTypeId.GetComponentIndex("FocusComponent");
            _pawnIdx = ComponentTypeId.GetComponentIndex("PawnComponent");
            _playerCtrlIdx = ComponentTypeId.GetComponentIndex("PlayerControllerComponent");
            _weaponIdx = ComponentTypeId.GetComponentIndex("WeaponComponent");
            _comboIdx = ComponentTypeId.GetComponentIndex("ComboComponent");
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

                    JadeBonusRunes.SyncStaticRuneSlots(__0, hero, _weaponIdx);
                    StepHeroActions(__0, session, hero);
                }

                JadeLiveRuntime.TickSim(__0, session, TrackedHeroes, _actionIdx);
                PruneDeadProjectiles(__0);
                TickQuarantine(__0);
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

        private static void StepHeroActions(Frame f, JadeStaffRegistry.RegistrySession session, EntityRef hero)
        {
            var ac = (ActionComponent*)f.GetPointer(hero, _actionIdx);
            if (ac == null) return;

            long activeActionGuid = ac->ActionLayerData.Id.Value;

            // Only verified, offline samples from the matching Studio take. Reuse the existing
            // action observation hook and leave all simulation state untouched.
            if (session.B2124Spec.Studio is { UseComboCadence: true })
            {
                if (!ComboTraces.TryGetValue(hero.Raw, out var trace) && activeActionGuid == JadeStaffPolicy.ActionJadeB1Guid)
                    ComboTraces[hero.Raw] = trace = new JadeStudioCombo.CadenceTrace();
                if (trace != null && !trace.Finished)
                {
                    long? staminaRaw = activeActionGuid is JadeStaffPolicy.ActionJadeB2124Guid or JadeStaffPolicy.ActionJadeB2124KicksGuid
                        ? JadeHeavyAndParryMoves.ReadStaminaRaw(f, hero) : null;
                    var row = trace.Observe(activeActionGuid, ac->ActionCtx.Time.RawValue, f.Number, Environment.TickCount64, staminaRaw);
                    if (row != null) JadeStaffMod.Write(row);
                }

                ObserveComboChainDiag(f, session, hero, ac, activeActionGuid);
            }

            // Throttled first-occurrence diagnostic telemetry (1 line per custom action/rune per world).
            if (activeActionGuid != 0 &&
                JadeStaffPolicy.TryGetClipIdForActionGuid(activeActionGuid, out string activeClip) &&
                LoggedFirstActions.Add(activeActionGuid))
            {
                double focusNow = -1.0;
                if (_focusIdx > 0 && f.Has(hero, _focusIdx))
                {
                    var fc = (FocusComponent*)f.GetPointer(hero, _focusIdx);
                    if (fc != null)
                        focusNow = fc->m_amount.RawValue / (double)JadeStaffPolicy.RawFpOne;
                }
                JadeStaffMod.Write("action FIRST SEEN clip=" + activeClip +
                                   " guid=0x" + unchecked((ulong)activeActionGuid).ToString("X16") +
                                   " focus=" + focusNow.ToString("0.0"));
            }

            // A fresh attack after the dash and the other verified melee branches.
            if (JadeRunSimulation.Observe(f, hero, ac, activeActionGuid, session, _pawnIdx, _playerCtrlIdx) ||
                JadeHeavyAndParryMoves.StepHeroCombat(f, hero, ac, activeActionGuid, session))
            {
                HoldStatesByHero.Remove(hero.Raw);
                return;
            }

            // 2. Hold Rune 1 (Razor-Rang) -> seamlessly chain 2nd throw at branch frame (atomic engine Focus cost).
            if (activeActionGuid != JadeStaffPolicy.ActionRazorRang1Guid)
            {
                HoldStatesByHero.Remove(hero.Raw);
                return;
            }

            int reqId = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
            long curTimeRaw = ac->ActionCtx.Time.RawValue;
            bool isHolding = ReadIsHoldingRuneInput(f, hero, ac);

            int secondCost = JadeStaffPolicy.ComputeSecondThrowFocusCost(JadeStaffMod.ConfiguredFocusCost);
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
                if (!_loggedFirstSecondThrow)
                {
                    _loggedFirstSecondThrow = true;
                    JadeStaffMod.Write("razorRang FIRST hold-chain 2nd throw hero=" + hero.Raw +
                                       " heldTicks=" + state.HeldFrames + " focusCost=" + secondCost + " exec=" + execResult);
                }
            }
            else if (outcome == RazorRangHoldOutcome.FinishInsufficientFocus)
            {
                JadeStaffMod.Write("razorRang hold-chain skipped (insufficient focus) hero=" + hero.Raw +
                                   " need=" + secondCost);
            }
        }

        // T-196 Phase 1: strictly read-only continuous-combo diagnostic observer on EndOfFrameSystem.Update.
        private static void ObserveComboChainDiag(
            Frame f,
            JadeStaffRegistry.RegistrySession session,
            EntityRef hero,
            ActionComponent* ac,
            long activeActionGuid)
        {
            int spinNext = session.B2124Spec.NextAttackStartFrame;
            int spinTotal = session.B2124Spec.TotalFrames;
            try
            {
                if (!ComboChainTraces.TryGetValue(hero.Raw, out var trace))
                {
                    if (activeActionGuid != JadeStaffPolicy.ActionJadeB1Guid)
                        return;
                    ComboChainTraces[hero.Raw] = trace = new JadeComboChainTrace(spinNext);
                }

                if (trace.Finished)
                    return;

                if (!trace.IsTracking && activeActionGuid != JadeStaffPolicy.ActionJadeB1Guid)
                    return;

                int reqId = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
                int localFrame = (int)Math.Floor((ac->ActionCtx.Time.RawValue + 0.5) * JadeStaffPolicy.TargetFramerate / JadeStaffPolicy.RawFpOne);
                long? staminaRaw = JadeHeavyAndParryMoves.ReadStaminaRaw(f, hero);

                bool hasController = false;
                bool attackDown = false;
                bool attackWasPressed = false;
                bool attackWasReleased = false;
                int inputModifiers = 0;
                bool hasMoveInput = false;
                int queuedPluginIndex = -1;
                bool wasAttackReleased = false;
                bool shouldUpdateCombo = false;
                int mhAtkType = 0;
                int mhHeroAtkType = 0;

                if (_pawnIdx > 0 && _playerCtrlIdx > 0 && f.Has(hero, _pawnIdx))
                {
                    var pawn = (PawnComponent*)f.GetPointer(hero, _pawnIdx);
                    if (pawn != null && pawn->ControllerRef.IsValid && f.Exists(pawn->ControllerRef) && f.Has(pawn->ControllerRef, _playerCtrlIdx))
                    {
                        var pc = (PlayerControllerComponent*)f.GetPointer(pawn->ControllerRef, _playerCtrlIdx);
                        if (pc != null)
                        {
                            hasController = true;
                            queuedPluginIndex = pc->QueuedPluginIndex;
                            var mh = pc->PluginInstanceData.Mainhand;
                            wasAttackReleased = mh.WasAttackReleased.Value != 0;
                            shouldUpdateCombo = mh.ShouldUpdateCombo.Value != 0;
                            mhAtkType = (int)mh.AttackType;
                            mhHeroAtkType = (int)mh.HeroAttackType;

                            Input* inp = f.GetPlayerInput(pc->Player);
                            if (inp != null)
                            {
                                attackDown = inp->Attack.IsDown;
                                attackWasPressed = inp->Attack.WasPressed;
                                attackWasReleased = inp->Attack.WasReleased;
                                inputModifiers = (int)inp->Modifiers;
                                hasMoveInput = inp->IsMovementValid();
                            }
                        }
                    }
                }

                int comboLength = -1;
                if (_comboIdx > 0 && f.Has(hero, _comboIdx))
                {
                    var cc = (ComboComponent*)f.GetPointer(hero, _comboIdx);
                    if (cc != null)
                        comboLength = cc->CurrentLength;
                }

                long comboNextGuid = 0;
                bool? allowsQueue = null;
                bool? interruptibleNext = null;
                bool? canAffordKicks = null;
                bool? interruptibleByKicks = null;

                bool isNormalCombo = JadeComboChainTrace.IsNormalComboAction(activeActionGuid);
                bool queueChanged = queuedPluginIndex != trace.LastQueuedPluginIndex;
                bool queueDropped = trace.LastQueuedPluginIndex >= 0 && queuedPluginIndex < 0;

                if (isNormalCombo && session.Actions.TryGetValue(activeActionGuid, out var curAction) && curAction != null)
                {
                    if (attackWasPressed || attackDown || queueChanged ||
                        (activeActionGuid == JadeStaffPolicy.ActionJadeB2124Guid &&
                         localFrame >= spinNext - 2 && localFrame <= spinNext + 5))
                    {
                        allowsQueue = curAction.AllowsActionQueueing(f, hero, ActionType.Melee);
                    }

                    if (activeActionGuid == JadeStaffPolicy.ActionJadeB2124Guid)
                    {
                        if (localFrame <= 2 || !trace.HasSpinComboNext || queueDropped)
                        {
                            var nextInfo = ActionUtils.GetNextActionRefInCombo(f, hero, curAction);
                            if (nextInfo is { IsValid: true })
                                comboNextGuid = nextInfo.Action.Id.Value;
                        }

                        if (session.Actions.TryGetValue(JadeStaffPolicy.ActionJadeB2124KicksGuid, out var kicksAction) && kicksAction != null)
                        {
                            if (localFrame <= 2 || queueChanged ||
                                (localFrame >= spinNext - 2 && localFrame <= spinNext + 5) ||
                                localFrame >= spinTotal - 3)
                                canAffordKicks = kicksAction.CanAffordAction(f, hero, Il2Cpp.CostWarnMode.Suppress);

                            if ((localFrame >= spinNext - 2 && localFrame <= spinNext + 5) || queueDropped)
                            {
                                interruptibleNext = curAction.IsInterruptibleByNextAttack(f, hero);
                                interruptibleByKicks = ac->IsExecutingActionInterruptibleByAction(f, kicksAction, ActionComponent.ActionLayer);
                            }
                        }
                    }
                }

                var sample = new JadeComboChainSample(
                    ActionGuid: activeActionGuid,
                    RequestId: reqId,
                    LocalFrame: localFrame,
                    SimTick: f.Number,
                    WallMs: Environment.TickCount64,
                    StaminaRaw: staminaRaw,
                    HasController: hasController,
                    AttackDown: attackDown,
                    AttackWasPressed: attackWasPressed,
                    AttackWasReleased: attackWasReleased,
                    InputModifiers: inputModifiers,
                    HasMoveInput: hasMoveInput,
                    QueuedPluginIndex: queuedPluginIndex,
                    WasAttackReleased: wasAttackReleased,
                    ShouldUpdateCombo: shouldUpdateCombo,
                    MainhandAttackType: mhAtkType,
                    MainhandHeroAttackType: mhHeroAtkType,
                    HoldingInput: ac->ActionCtx.HoldingInput.Value != 0,
                    ComboLength: comboLength,
                    ComboNextGuid: comboNextGuid,
                    AllowsQueue: allowsQueue,
                    InterruptibleNext: interruptibleNext,
                    CanAffordKicks: canAffordKicks,
                    InterruptibleByKicks: interruptibleByKicks);

                var lines = trace.Observe(in sample);
                for (int i = 0; i < lines.Count; i++)
                    JadeStaffMod.Write(lines[i]);
            }
            catch (Exception e)
            {
                if (++_comboDiagErrors <= 3)
                    JadeStaffMod.Write("WARN combo-diag: " + e.GetType().Name + ": " + e.Message);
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
            RazorRangFlightState? state = null;
            try
            {
                if (__instance == null || __0 == null || !__1.IsValid ||
                    __instance.Guid.Value != JadeStaffPolicy.RazorRangProjectileGuid)
                    return true;

                if (_flightDisabled || Quarantine.ContainsKey(__1.Raw))
                    return false;

                if (!JadeStaffMod.IsOfflineFrame(__0))
                    return true;

                EnsureComponentIndices();
                if (_projectileIdx <= 0 || _transformIdx <= 0 ||
                    !__0.Has(__1, _projectileIdx) || !__0.Has(__1, _transformIdx))
                    return true;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _transformIdx);
                if (proj == null || projTf == null || proj->State != ProjectileState.Released)
                    return true;

                bool verified = __0.IsVerified;
                if (!FlightStatesByProjectile.TryGetValue(__1.Raw, out state))
                {
                    if (!verified)
                        return true;
                    FlightStatesByProjectile[__1.Raw] = state = new RazorRangFlightState();
                    StraightPhaseFlags[__1.Raw] = false;
                    if (!_loggedFirstProjSpawn)
                    {
                        _loggedFirstProjSpawn = true;
                        JadeStaffMod.Write("razorRang FIRST projectile released entity=" + __1.Raw + " owner=" + proj->InstigatorRef.Raw);
                    }
                }

                if (verified && !state.WeaponBound)
                {
                    proj->DamageFlags &= ~DamageFlags.IgnoreEntityBaseDamage;
                    var mainhand = EquipmentAPI.GetEquippedMainhand(__0, proj->InstigatorRef);
                    if (mainhand.IsValid) proj->FiringWeaponData = mainhand;
                    state.WeaponBound = true;
                }

                long curTimeRaw = proj->StateTime.RawValue;
                if (verified)
                {
                    if (curTimeRaw < state.LastStateTimeRaw)
                    {
                        state.Expired = false;
                        state.StraightEntered = curTimeRaw >= JadeStaffPolicy.SecondsToRawFP(JadeStaffPolicy.RazorRangOrbitDurationSeconds);
                        StraightPhaseFlags[__1.Raw] = state.StraightEntered;
                    }
                    state.LastStateTimeRaw = curTimeRaw;

                    if (state.Expired)
                    {
                        stopAttempted = true;
                        __instance.StopProjectile(__0, __1, (ProjectileStopReason)JadeStaffPolicy.ProjectileStopReasonExpired, projTf->RawPosition, default);
                        FlightStatesByProjectile.Remove(__1.Raw);
                        StraightPhaseFlags.TryRemove(__1.Raw, out _);
                        return false;
                    }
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

                            // Start orbiting smoothly from the actual chest-front spawn offset around the thrower.
                            state.OrbitStartAngleRad = JadeStaffPolicy.ComputeInitialOrbitAngleRad(curX, curZ, ownerX, ownerZ, fx, fz);
                            state.AimDirX = fx;
                            state.AimDirZ = fz;
                            state.HasOrbitOrigin = true;
                        }

                        if (!state.StraightEntered)
                        {
                            bool explicitLock = ResolveLiveAimDirection(__0, proj->InstigatorRef, ownerTf, ownerX, ownerZ, out aimX, out aimZ);
                            if (verified)
                            {
                                state.AimDirX = aimX;
                                state.AimDirZ = aimZ;
                                state.HasExplicitLock = explicitLock;
                            }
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
                    aimX, aimZ);

                if (step.ShouldExpire)
                {
                    if (!verified)
                        return false;
                    state.Expired = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, (ProjectileStopReason)JadeStaffPolicy.ProjectileStopReasonExpired, projTf->RawPosition, default);
                    FlightStatesByProjectile.Remove(__1.Raw);
                    StraightPhaseFlags.TryRemove(__1.Raw, out _);
                    return false;
                }

                double outVx = step.VelocityX;
                double outVy = step.VelocityY;
                double outVz = step.VelocityZ;

                if (verified && step.EnteredStraightThisTick)
                {
                    // One-shot forward cone soft-lock micro-aim (+-30 deg / 9.5m / max 18 deg correction)
                    // when player has no manual/native target lock; never curves after launch.
                    bool softLocked = false;
                    if (!state.HasExplicitLock && proj->InstigatorRef.IsValid &&
                        TryApplyForwardSoftLockAim(__0, proj->InstigatorRef, curX, ownerY, curZ, aimX, aimZ, out double assistedX, out double assistedZ))
                    {
                        aimX = assistedX;
                        aimZ = assistedZ;
                        state.AimDirX = aimX;
                        state.AimDirZ = aimZ;
                        outVx = aimX * JadeStaffPolicy.RazorRangStraightSpeedMetersPerSec;
                        outVy = 0.0;
                        outVz = aimZ * JadeStaffPolicy.RazorRangStraightSpeedMetersPerSec;
                        softLocked = true;
                    }

                    state.StraightEntered = true;
                    StraightPhaseFlags[__1.Raw] = true;
                    // Refresh DamageId on orbit -> straight transition so close-range foes hit during orbit
                    // can also take the straight launch strike.
                    proj->DamageId += 1;
                    if (!_loggedFirstProjStraight)
                    {
                        _loggedFirstProjStraight = true;
                        JadeStaffMod.Write("razorRang FIRST orbit->straight entity=" + __1.Raw +
                                           " aim=(" + aimX.ToString("0.00") + "," + aimZ.ToString("0.00") + ")" +
                                           " softLock=" + softLocked);
                    }
                }

                proj->Velocity = new FPVector3
                {
                    X = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(outVx)),
                    Y = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(outVy)),
                    Z = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(outVz)),
                };
            }
            catch (Exception e)
            {
                // Buckler-style triple-stop quarantine circuit breaker prevents ProblemWatchDog shutdowns.
                if (stopAttempted && state != null && ++state.StopFailures >= 3)
                {
                    Quarantine[__1.Raw] = _quarantineTicks + QuarantineFrames;
                    JadeStaffMod.Write("WARN razorRang stop quarantined entity=" + __1.Raw + " failures=" + state.StopFailures);
                    if (Quarantine.Count >= QuarantineLimit)
                    {
                        _flightDisabled = true;
                        Quarantine.Clear();
                        FlightStatesByProjectile.Clear();
                        StraightPhaseFlags.Clear();
                        JadeStaffMod.Write("WARN razorRang flight circuit-breaker tripped; disabled until next world");
                    }
                }
                JadeStaffMod.ReportError("razorRang-flight", e);
            }

            return !stopAttempted;
        }

        private static void TickQuarantine(Frame f)
        {
            if (Quarantine.Count == 0 || f == null || !f.IsVerified) return;
            if (++_quarantineTicks % 60 != 0) return;

            foreach (var kv in new List<KeyValuePair<ulong, long>>(Quarantine))
            {
                if (!EntityRefExtensions.ExistsAndNotPendingDestruction(new EntityRef { Raw = kv.Key }, f))
                {
                    Quarantine.Remove(kv.Key);
                    FlightStatesByProjectile.Remove(kv.Key);
                    StraightPhaseFlags.TryRemove(kv.Key, out _);
                }
                else if (_quarantineTicks >= kv.Value)
                {
                    _flightDisabled = true;
                    Quarantine.Clear();
                    FlightStatesByProjectile.Clear();
                    StraightPhaseFlags.Clear();
                    JadeStaffMod.Write("WARN razorRang quarantine expired; flight disabled until next world");
                    return;
                }
            }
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

        private static bool ResolveLiveAimDirection(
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
                        return true;
                    }
                }
            }

            var fwd = ownerTf->GetForward2D();
            double fx = fwd.X.RawValue * invFp;
            double fz = fwd.Y.RawValue * invFp;
            double flen = Math.Sqrt(fx * fx + fz * fz);
            if (flen > 1e-4) { dirX = fx / flen; dirZ = fz / flen; }
            else { dirX = 0.0; dirZ = 1.0; }
            return false;
        }

        private static bool TryApplyForwardSoftLockAim(
            Frame f, EntityRef owner,
            double originX, double ownerY, double originZ,
            double baseAimX, double baseAimZ,
            out double outAimX, out double outAimZ)
        {
            outAimX = baseAimX;
            outAimZ = baseAimZ;
            if (_npcIdx <= 0 || _transformIdx <= 0) return false;

            const double invFp = 1.0 / JadeStaffPolicy.RawFpOne;
            double maxRange = JadeStaffPolicy.RazorRangSoftLockRadiusMeters;
            double maxRangeSq = maxRange * maxRange;

            _softLockScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _softLockScanBuffer.Clear();
            f.GetAllEntityRefs(_softLockScanBuffer);
            SoftLockCandidateBuffer.Clear();

            for (int i = 0; i < _softLockScanBuffer.Count; ++i)
            {
                var e = _softLockScanBuffer[i];
                if (!e.IsValid || e.Raw == owner.Raw) continue;
                if (!f.Has(e, _npcIdx) || !f.Has(e, _transformIdx)) continue;
                if (!AiUtils.ExistsAlive(f, e) || TeamUtils.AreAllies(f, owner, e)) continue;

                var tf = (TransformComponent*)f.GetPointer(e, _transformIdx);
                if (tf == null) continue;
                double ex = tf->RawPosition.X.RawValue * invFp;
                double ey = tf->RawPosition.Y.RawValue * invFp;
                double ez = tf->RawPosition.Z.RawValue * invFp;
                if (Math.Abs(ey - ownerY) > 2.5) continue;

                double dx = ex - originX;
                double dz = ez - originZ;
                if (dx * dx + dz * dz > maxRangeSq) continue;

                SoftLockCandidateBuffer.Add(new RazorRangSoftLockCandidate(e.Raw, ex, ez));
            }

            if (SoftLockCandidateBuffer.Count == 0)
                return false;

            return JadeStaffPolicy.ComputeRazorRangSoftLockAim(
                originX, originZ, baseAimX, baseAimZ,
                SoftLockCandidateBuffer,
                maxRange,
                JadeStaffPolicy.RazorRangSoftLockMinDot,
                JadeStaffPolicy.RazorRangSoftLockMaxCorrectionDeg,
                out outAimX, out outAimZ);
        }

        private static void PruneDeadProjectiles(Frame f)
        {
            if (FlightStatesByProjectile.Count == 0 || (f.Number % 30) != 0) return;
            foreach (ulong raw in new List<ulong>(FlightStatesByProjectile.Keys))
            {
                var e = new EntityRef { Raw = raw };
                if (!EntityRefExtensions.ExistsAndNotPendingDestruction(e, f))
                {
                    FlightStatesByProjectile.Remove(raw);
                    StraightPhaseFlags.TryRemove(raw, out _);
                }
            }
        }
    }
}
