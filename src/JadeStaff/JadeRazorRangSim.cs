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
            internal RazorRangGuide Guide;
            internal RazorRangGround Ground;
            internal RazorRangAscent Ascent;
            internal RazorRangIntent Intent;
            internal ulong OrbitLock;
            internal bool OrbitChecked;
            internal bool MovedBeforeSpawn;
            internal FPVector3 OutboundVelocity;
            internal bool Trace;
            internal ulong CastLock, CastPreferred, TraceTarget;
            internal RazorRangApproach Approach;
            internal ulong TraceOriginal;
            internal RazorRangApproach OriginalApproach;
            internal double LaunchY;
            internal double NextTrace;
            internal bool LoggedSlope;
            internal bool LoggedGap;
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
        private static readonly Dictionary<ulong, RazorRangCast> CastsByHero = new();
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
        private static int _loggedFlights;
        private static int _retrySurfaceFrame;
        private static int _retryFloorFrame;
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
            CastsByHero.Clear();
            FlightStatesByProjectile.Clear();
            StraightPhaseFlags.Clear();
            Quarantine.Clear();
            LoggedFirstActions.Clear();
            ComboTraces.Clear();
            JadeContactObserver.Reset();
            JadeImpactListener.ClearSimulation();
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
            _loggedFlights = 0;
            _retrySurfaceFrame = 0;
            _retryFloorFrame = 0;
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

            if (JadeStaffPolicy.IsJadeRazorRangActionGuid(activeActionGuid))
            {
                if (!CastsByHero.TryGetValue(hero.Raw, out var cast))
                    CastsByHero[hero.Raw] = cast = new RazorRangCast();
                var manual = ReadLock(f, hero, out var soft, out _, out _, out bool moving);
                cast.Observe(f.Number, activeActionGuid == JadeStaffPolicy.ActionRazorRang2Guid,
                    ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer], ac->ActionCtx.Time.RawValue,
                    manual.EntityRaw, soft.IsValid ? soft.Raw : ac->ActionCtx.Target.Raw, moving);
            }
            else CastsByHero.Remove(hero.Raw);

            if (hero.Raw == JadeStaffMod.BoundHeroRaw && session.Specs.TryGetValue(activeActionGuid, out var activeSpec) &&
                JadeStudioCombo.IsStaffChain(activeSpec))
                JadeImpactListener.Track(hero.Raw, f.Number, ac->ActionCtx.DamageId,
                    ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer], activeActionGuid);

            // Only verified, offline samples from the matching Studio take. Reuse the existing
            // action observation hook and leave all simulation state untouched.
            if (session.B2124Spec.Studio is { UseComboCadence: true })
            {
                JadeContactObserver.Observe(f, session, hero.Raw, ac, activeActionGuid);
                if (!ComboTraces.TryGetValue(hero.Raw, out var trace) &&
                    activeActionGuid is JadeStaffPolicy.ActionJadeB1Guid or JadeStaffPolicy.ActionJadeB2Guid)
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
                session.Projectiles.ContainsKey(JadeStaffPolicy.RazorRangSecondProjectileGuid) &&
                focus != null &&
                session.Actions.TryGetValue(JadeStaffPolicy.ActionRazorRang2Guid, out var secondAction) &&
                secondAction != null)
            {
                // ActionRazorRang2Guid carries Cost = Focus: secondCost; ActionComponent.Execute ->
                // ActionData.Execute -> Hero.TryConsumeCost atomically drains Focus once (and respects
                // Focus cost reduction modifiers + FocusSpent events). Do not drain manually here.
                int execResult = ac->Execute(f, secondAction, null, false, FP._0, ActionComponent.ActionLayer, false, true, default);
                if (CastsByHero.TryGetValue(hero.Raw, out var firstCast)) firstCast.FollowUpQueued = true;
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
                    !JadeStaffPolicy.IsJadeRazorRangProjectileGuid(__2.OverrideProjectile.Id.Value))
                    return;

                var session = JadeStaffRegistry.SessionFor(__0);
                if (session != null && session.ProjectileSimReady &&
                    session.Projectiles.TryGetValue(__2.OverrideProjectile.Id.Value, out var registered) &&
                    __result != null && __result.Pointer == registered.Pointer)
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

        // The existing "Straight" phase and audio flag denote everything after the orbit.

        private static bool BeforeUpdateReleasedProjectile(ProjectileData __instance, Frame __0, EntityRef __1, FP __2)
        {
            bool stopAttempted = false;
            RazorRangFlightState? state = null;
            try
            {
                if (__instance == null || __0 == null || !__1.IsValid ||
                    !JadeStaffPolicy.IsJadeRazorRangProjectileGuid(__instance.Guid.Value))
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
                bool second = __instance.Guid.Value == JadeStaffPolicy.RazorRangSecondProjectileGuid;
                if (!FlightStatesByProjectile.TryGetValue(__1.Raw, out state))
                {
                    if (!verified)
                        return true;
                    FlightStatesByProjectile[__1.Raw] = state = new RazorRangFlightState();
                    state.Intent = CaptureCast(__0, proj->InstigatorRef, second);
                    state.CastLock = state.Intent.Manual;
                    state.CastPreferred = state.Intent.Preferred;
                    state.MovedBeforeSpawn = state.Intent.MoveInput;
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
                bool advance = verified && curTimeRaw != state.LastStateTimeRaw;
                if (verified)
                {
                    // Let the game perform collision and dodge checks without adding a
                    // second steering pass from the projectile template.
                    proj->DisableHoming = true;
                    if (curTimeRaw < state.LastStateTimeRaw)
                    {
                        state.Expired = false;
                        state.Ground = default;
                        state.Guide = default;
                        state.Ascent = default;
                        if (!second) state.Intent.Pair?.Rewind(__1.Raw);
                        state.Intent = default;
                        state.CastLock = state.CastPreferred = state.TraceTarget = state.TraceOriginal = 0;
                        state.Approach = state.OriginalApproach = default;
                        state.Trace = state.LoggedGap = state.LoggedSlope = false;
                        state.OrbitChecked = false;
                        state.OrbitLock = 0;
                        state.MovedBeforeSpawn = false;
                        state.StraightEntered = curTimeRaw >= JadeStaffPolicy.SecondsToRawFP(JadeStaffPolicy.RazorRangOrbitDurationSeconds);
                        if (state.StraightEntered)
                        {
                            // Restore the rewound heading. Do not reacquire or refresh DamageId.
                            state.Guide.Begin(second, 0, 0, proj->Velocity.X.RawValue, proj->Velocity.Z.RawValue,
                                Array.Empty<RazorRangSoftLockCandidate>());
                        }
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

                if (!state.StraightEntered && proj->InstigatorRef.IsValid && __0.Has(proj->InstigatorRef, _transformIdx))
                {
                    var ownerTf = (TransformComponent*)__0.GetPointer(proj->InstigatorRef, _transformIdx);
                    if (ownerTf != null)
                    {
                        ownerX = ownerTf->RawPosition.X.RawValue * invFp;
                        ownerY = ownerTf->RawPosition.Y.RawValue * invFp;
                        ownerZ = ownerTf->RawPosition.Z.RawValue * invFp;

                        var fwd = ownerTf->GetForward2D();
                        aimX = fwd.X.RawValue * invFp;
                        aimZ = fwd.Y.RawValue * invFp;
                        if (!state.HasOrbitOrigin)
                        {
                            state.OrbitStartAngleRad = JadeStaffPolicy.ComputeInitialOrbitAngleRad(curX, curZ, ownerX, ownerZ, aimX, aimZ);
                            state.HasOrbitOrigin = true;
                        }
                        if (verified)
                        {
                            state.AimDirX = aimX;
                            state.AimDirZ = aimZ;
                        }
                    }
                }

                double stateTimeSec = curTimeRaw * invFp;
                double dtSec = __2.RawValue > 0 ? __2.RawValue * invFp : (1.0 / JadeStaffPolicy.TargetFramerate);

                var owner = proj->InstigatorRef;
                var ascent = state.Ascent;
                var intent = state.Intent;
                RazorRangSoftLockCandidate locked = default;
                bool remembered = false, manual = false, moving = false;
                ulong rawLock = 0;
                string lockStatus = "none", chain = "none";
                double? castHeading = null;
                double exitX = curX, exitZ = curZ;
                if (!state.StraightEntered)
                {
                    locked = ReadLock(__0, owner, out var soft, out rawLock, out lockStatus, out moving);
                    intent.Observe(locked.EntityRaw, soft.Raw, moving);
                    if (verified) state.Intent = intent;
                    if (locked.EntityRaw == 0 && intent.Manual != 0)
                        remembered = TryReadEnemy(__0, owner, new EntityRef { Raw = intent.Manual }, out locked);
                    manual = locked.EntityRaw != 0;
                    if (state.HasOrbitOrigin && state.CastPreferred != 0 && state.CastPreferred == intent.Preferred)
                        castHeading = state.OrbitStartAngleRad;
                    if (stateTimeSec < JadeStaffPolicy.RazorRangOrbitDurationSeconds && state.HasOrbitOrigin)
                    {
                        // Assess from the projected release, never from the back half of the circle.
                        exitX = ownerX + JadeStaffPolicy.RazorRangOrbitRadiusMeters * Math.Cos(state.OrbitStartAngleRad);
                        exitZ = ownerZ + JadeStaffPolicy.RazorRangOrbitRadiusMeters * Math.Sin(state.OrbitStartAngleRad);
                    }
                    if (second && intent.Pair is { Target: not 0 } pair)
                    {
                        RazorRangSoftLockCandidate first = default;
                        string status = manual ? "manual" : ReadEnemy(__0, owner, new EntityRef { Raw = pair.Target }, out first);
                        locked = intent.ResolveLock(true, exitX, ownerY, exitZ, locked, first, out chain);
                        if (chain == "unavailable") chain = status;
                    }
                }
                // Keep a level preview too. Turning during the last half orbit
                // must not silently discard it. Only upper targets need lift.
                double orbitHeight = JadeStaffPolicy.RazorRangChestHeightOffsetMeters;
                if (!state.StraightEntered && stateTimeSec < JadeStaffPolicy.RazorRangOrbitDurationSeconds &&
                    stateTimeSec + dtSec > RazorRangAscent.HalfOrbit)
                {
                    var planned = locked;
                    if (!state.OrbitChecked && planned.EntityRaw == 0)
                    {
                        var preview = new RazorRangGuide();
                        var candidate = BeginFlight(__0, owner, exitX, ownerY, exitZ, aimX, aimZ, second, default,
                            intent, castHeading, ref preview, out var previewSource, out var search);
                        intent.Preview = candidate.EntityRaw;
                        if (verified) state.Intent = intent;
                        if (candidate.EntityRaw != 0 && candidate.Y - ownerY >= RazorRangAscent.MinRise)
                            planned = candidate;
                        if (verified && _loggedFlights < 160)
                            JadeStaffMod.Write($"razorRang preview entity={__1.Raw} rawLock={rawLock} lockStatus={lockStatus}" +
                                $" preferred={intent.Preferred} picked={candidate.EntityRaw} upperPlan={planned.EntityRaw}" +
                                $" source={previewSource} moveInput={intent.MoveInput} initial={intent.InitialPreferred} {search}");
                    }
                    else if (planned.EntityRaw == 0 && ascent.Planned && intent.Preview != 0)
                        TryReadEnemy(__0, owner, new EntityRef { Raw = intent.Preview }, out planned);
                    if (planned.EntityRaw != state.OrbitLock)
                    {
                        ascent = PlanAscent(__0, ownerX, ownerY, ownerZ, planned);
                    }
                    if (verified)
                    {
                        state.OrbitChecked = true;
                        state.Ascent = ascent;
                        state.OrbitLock = planned.EntityRaw;
                    }
                    var offset = JadeStaffPolicy.OrbitOffset(stateTimeSec + dtSec, JadeStaffPolicy.RazorRangOrbitDurationSeconds,
                        JadeStaffPolicy.RazorRangOrbitRadiusMeters, state.OrbitStartAngleRad);
                    double lift = ascent.OrbitLift(stateTimeSec + dtSec);
                    if (stateTimeSec + dtSec > RazorRangGround.BlendStart)
                    {
                        double surface = SampleFloor(__0, ownerX + offset.X, ownerY, ownerZ + offset.Z, 1.1, out _);
                        double local = RazorRangGround.OrbitLift(stateTimeSec + dtSec, surface - ownerY);
                        lift = lift > 0 ? Math.Max(lift, local) : local;
                    }
                    orbitHeight += lift;
                }

                var step = JadeStaffPolicy.ComputeRazorRangFlightStep(
                    stateTimeSec, dtSec,
                    JadeStaffPolicy.RazorRangOrbitDurationSeconds,
                    JadeStaffPolicy.RazorRangOrbitRadiusMeters,
                    orbitHeight,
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
                    FinishTraces(__1.Raw, state, "expired");
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, (ProjectileStopReason)JadeStaffPolicy.ProjectileStopReasonExpired, projTf->RawPosition, default);
                    FlightStatesByProjectile.Remove(__1.Raw);
                    StraightPhaseFlags.TryRemove(__1.Raw, out _);
                    return false;
                }

                if (step.Phase == RazorRangFlightPhase.Orbit)
                {
                    proj->Velocity = Vector(step.VelocityX, step.VelocityY, step.VelocityZ);
                    return true;
                }

                if (!advance && state.StraightEntered)
                {
                    proj->Velocity = state.OutboundVelocity;
                    return true;
                }

                // A predicted first outbound tick must aim at the same lock. Use
                // value copies until verification, including steering time and pitch.
                var guide = state.Guide;
                var ground = state.Ground;
                RazorRangSoftLockCandidate target = default;
                if (step.EnteredStraightThisTick)
                {
                    target = BeginFlight(__0, owner, curX, ownerY, curZ, aimX, aimZ, second, locked,
                        intent, castHeading, ref guide, out string source, out var search,
                        inherited: !manual && locked.EntityRaw != 0);
                    if (remembered) source = "retained";
                    else if (source == "preview" && ascent.Planned && target.EntityRaw == state.OrbitLock) source = "upper";
                    if (target.EntityRaw != state.OrbitLock)
                        ascent = PlanAscent(__0, ownerX, ownerY, ownerZ, target);
                    double lip = ascent.Planned ? FindPlatformStart(__0, curX, curZ, target) : .8;
                    ascent.Launch(curX, curY, curZ, target, lip);
                    if (advance)
                    {
                        state.StraightEntered = true;
                        if (!second) intent.Pair?.Publish(__1.Raw, target.EntityRaw);
                        StraightPhaseFlags[__1.Raw] = true;
                        // Only this transition permits an orbit and outbound hit on the same foe.
                        proj->DamageId += 1;
                        state.Trace = _loggedFlights++ < 160;
                        ulong original = second ? intent.Pair?.Target ?? 0 : 0;
                        if (state.Trace)
                        {
                            state.TraceTarget = target.EntityRaw;
                            if (original != target.EntityRaw) state.TraceOriginal = original;
                        }
                        state.LaunchY = curY;
                        state.NextTrace = stateTimeSec + .12;
                        if (state.Trace)
                            JadeStaffMod.Write($"razorRang orbit->straight entity={__1.Raw} throw={(second ? 2 : 1)} manual={manual} target={target.EntityRaw}" +
                                $" forward=({aimX:F2},{aimZ:F2}) aim=({guide.X:F2},{guide.Z:F2}) climb={ascent.Active} lip={lip:F2}" +
                                $" source={source} castLock={state.CastLock} orbitLock={state.OrbitLock} preferred={intent.Preferred}" +
                                $" moveBeforeSpawn={state.MovedBeforeSpawn} moveInput={intent.MoveInput} moveNow={moving}" +
                                $" initial={intent.InitialPreferred} previewTarget={intent.Preview}" +
                                (target.EntityRaw == 0 ? "" : $" relative=({target.X - curX:F2},{target.Y - ownerY:F2},{target.Z - curZ:F2}) lift={curY - ownerY - orbitHeight:F2}") +
                                $" firstProjectile={intent.Pair?.Projectile ?? 0} firstTarget={original} chain={chain}" +
                                $" rawLock={rawLock} lockStatus={lockStatus} {search}");
                    }
                }
                else if (guide.Target != 0)
                {
                    TryReadEnemy(__0, owner, new EntityRef { Raw = guide.Target }, out target);
                }

                bool tracking = guide.Target != 0;
                guide.Steer(dtSec, curX, curZ, target);
                double dirX = guide.X, dirZ = guide.Z;
                double speed = JadeStaffPolicy.RazorRangStraightSpeedMetersPerSec;
                double distance = RazorRangGround.ProbeSpacing(dtSec);
                double here = SampleFloor(__0, curX, curY - JadeStaffPolicy.RazorRangChestHeightOffsetMeters, curZ, .96, out string centreSource);
                double next = double.NaN, ahead = double.NaN;
                string nextSource = "skipped";
                if (double.IsFinite(here))
                {
                    double dx = dirX * distance, dz = dirZ * distance;
                    double band = .12 + .85 * distance;
                    next = SampleFloor(__0, curX + dx, here, curZ + dz, band, out nextSource);
                    if (RazorRangGround.Continuous(here, next, distance))
                        ahead = SampleFloor(__0, curX + 2 * dx, next, curZ + 2 * dz, band, out _);
                }
                double terrainGrade = ground.Follow(dtSec, curY, distance, here, next, ahead);
                double grade = ascent.Grade(dtSec, curX, curY, curZ, terrainGrade, ground.HasSurface);
                double horizontal = speed / Math.Sqrt(1 + grade * grade);
                proj->Velocity = Vector(dirX * horizontal, grade * horizontal, dirZ * horizontal);
                if (!advance) return true;
                state.OutboundVelocity = proj->Velocity;
                state.Ascent = ascent;
                state.Guide = guide;
                state.Ground = ground;
                if (state.Trace)
                {
                    // Read the original enemy even during coasting. These samples
                    // must never be passed back to the guide after commitment.
                    if (state.TraceTarget != 0)
                    {
                        var observed = target;
                        if (!tracking && !step.EnteredStraightThisTick)
                            TryReadEnemy(__0, owner, new EntityRef { Raw = state.TraceTarget }, out observed);
                        if (observed.EntityRaw != state.TraceTarget)
                            FinishApproach(__1.Raw, state, "target-unavailable");
                        else if (state.Approach.Observe(stateTimeSec, curX - observed.X,
                            curY - observed.Y - JadeStaffPolicy.RazorRangChestHeightOffsetMeters, curZ - observed.Z, dirX, dirZ))
                            FinishApproach(__1.Raw, state, "passed");
                    }
                    if (state.TraceOriginal != 0)
                    {
                        if (!TryReadEnemy(__0, owner, new EntityRef { Raw = state.TraceOriginal }, out var previous))
                            FinishOriginal(__1.Raw, state, "target-unavailable");
                        else if (state.OriginalApproach.Observe(stateTimeSec, curX - previous.X,
                            curY - previous.Y - JadeStaffPolicy.RazorRangChestHeightOffsetMeters, curZ - previous.Z, dirX, dirZ))
                            FinishOriginal(__1.Raw, state, "passed");
                    }
                    if (stateTimeSec >= state.NextTrace)
                    {
                        state.NextTrace += .20;
                        JadeStaffMod.Write($"razorRang path entity={__1.Raw} time={stateTimeSec:F3} dir=({dirX:F2},{dirZ:F2})" +
                            $" dy={curY - state.LaunchY:F2} grade={grade:F2} clearance={curY - here:F2} floor={centreSource}/{nextSource} climb={ascent.Active} bridge={ascent.Bridging}");
                    }
                    if (tracking && state.Guide.Target == 0)
                        JadeStaffMod.Write($"razorRang coast entity={__1.Raw} time={stateTimeSec:F3} dir=({dirX:F2},{dirZ:F2})");
                    if (!ground.HasSurface && !ascent.Active && !state.LoggedGap)
                    {
                        state.LoggedGap = true;
                        JadeStaffMod.Write($"razorRang gap entity={__1.Raw} time={stateTimeSec:F3} floor={centreSource}/{nextSource} clearance={curY - here:F2} rise={next - here:F2} bridge={ascent.Bridging} grade={grade:F2}");
                    }
                    if (!state.LoggedSlope && Math.Abs(grade) > 0.05)
                    {
                        state.LoggedSlope = true;
                        JadeStaffMod.Write($"razorRang slope entity={__1.Raw} grade={grade:F2} clearance={curY - here:F2} floor={centreSource}/{nextSource} climb={ascent.Active}");
                    }
                }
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
                    !JadeStaffPolicy.IsJadeRazorRangProjectileGuid(__instance.Guid.Value))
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

        private static FPVector3 Vector(double x, double y, double z) => new()
        {
            X = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(x)),
            Y = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(y)),
            Z = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(z)),
        };

        private static double SampleFloor(Frame f, double x, double y, double z, double band, out string source)
        {
            // Use the same simulation collision floor as landing and companion
            // placement. Probe a narrow vertical band, never the closest ledge.
            source = "none";
            if (f.Number >= _retryFloorFrame)
            {
                try
                {
                    var ray = Vector(x, y + band, z);
                    var reach = FP.FromRaw(JadeStaffPolicy.ValueToRawFP(band * 2 + .02));
                    if (Physics.TryProjectToFloor(f, ray, reach, out var floor))
                    {
                        source = "collision";
                        return floor.Y.RawValue / (double)JadeStaffPolicy.RawFpOne;
                    }
                }
                catch (Exception e)
                {
                    _retryFloorFrame = f.Number + 60;
                    JadeStaffMod.ReportError("razorRang-floor (nav only for 60 ticks)", e);
                }
            }
            if (f.Number < _retrySurfaceFrame) return double.NaN;
            try
            {
                var probe = Vector(x, y, z);
                var nav = NavMeshAPI.GetActiveNavMeshFor(f, probe, false) ??
                          NavMeshAPI.GetActiveNavMeshFor(f, probe, true);
                if (nav?.NavMesh == null) return double.NaN;
                // Only a vertical projection. A nearest-point query could snap sideways
                // to a ledge or to the other side of a wall.
                int tri = nav.NavMesh.FindTriangle(f, probe, nav.NavMeshDynamicData,
                    out FPVector3 hit, uint.MaxValue, false, -1);
                if (tri < 0) return double.NaN;
                if (Math.Abs(hit.X.RawValue - probe.X.RawValue) > 1024 ||
                    Math.Abs(hit.Z.RawValue - probe.Z.RawValue) > 1024)
                {
                    source = "side";
                    return double.NaN;
                }
                source = "nav";
                return hit.Y.RawValue / (double)JadeStaffPolicy.RawFpOne;
            }
            catch (Exception e)
            {
                _retrySurfaceFrame = f.Number + 60;
                JadeStaffMod.ReportError("razorRang-surface (collision only for 60 ticks)", e);
                return double.NaN;
            }
        }

        private static RazorRangAscent PlanAscent(Frame f, double x, double y, double z,
            RazorRangSoftLockCandidate target)
        {
            if (target.EntityRaw == 0 || target.Y - y < RazorRangAscent.MinRise) return default;
            double dx = target.X - x, dz = target.Z - z;
            double range = Math.Sqrt(dx * dx + dz * dz);
            // A ramp near the midpoint of the line to the enemy already provides
            // a continuous height reference. An open gap below the line does not.
            double mid = SampleFloor(f, x + dx * .5, (target.Y + y) * .5, z + dz * .5, .45, out _);
            return RazorRangAscent.Plan(y, range, target.Y, mid);
        }

        private static double FindPlatformStart(Frame f, double x, double z, RazorRangSoftLockCandidate target)
        {
            // Search back from the target's floor, once at release. If that
            // floor extends toward the caster, crest before the leading edge.
            double lo = 0, hi = .8;
            for (int i = 0; i < 5; i++)
            {
                double t = i == 0 ? hi : (lo + hi) * .5;
                double floor = SampleFloor(f, x + (target.X - x) * t, target.Y,
                    z + (target.Z - z) * t, .4, out _);
                if (Math.Abs(floor - target.Y) <= .35) hi = t;
                else if (i == 0) return .8;
                else lo = t;
            }
            return lo;
        }

        private static bool TryReadEnemy(Frame f, EntityRef owner, EntityRef e, out RazorRangSoftLockCandidate candidate) =>
            ReadEnemy(f, owner, e, out candidate) == "valid";

        private static string ReadEnemy(Frame f, EntityRef owner, EntityRef e, out RazorRangSoftLockCandidate candidate)
        {
            candidate = default;
            if (!e.IsValid) return "none";
            if (!owner.IsValid || !f.Exists(owner) || _npcIdx <= 0) return "owner";
            if (e.Raw == owner.Raw || !f.Exists(e)) return "missing";
            if (!f.Has(e, _npcIdx)) return "non-npc";
            if (!f.Has(e, _transformIdx)) return "transform";
            if (!AiUtils.ExistsAlive(f, e)) return "dead";
            if (TeamUtils.AreAllies(f, owner, e)) return "ally";
            var tf = (TransformComponent*)f.GetPointer(e, _transformIdx);
            if (tf == null) return "transform";
            const double scale = 1.0 / JadeStaffPolicy.RawFpOne;
            candidate = new RazorRangSoftLockCandidate(e.Raw, tf->RawPosition.X.RawValue * scale,
                tf->RawPosition.Z.RawValue * scale, tf->RawPosition.Y.RawValue * scale);
            return "valid";
        }

        private static RazorRangSoftLockCandidate ReadLock(Frame f, EntityRef owner, out EntityRef preferred,
            out ulong raw, out string status, out bool moving)
        {
            preferred = default;
            moving = false;
            raw = 0;
            status = "no-controller";
            if (!owner.IsValid || !f.Exists(owner) || _pawnIdx <= 0 || _playerCtrlIdx <= 0 || !f.Has(owner, _pawnIdx))
                return default;
            var pawn = (PawnComponent*)f.GetPointer(owner, _pawnIdx);
            if (pawn == null || !pawn->ControllerRef.IsValid || !f.Exists(pawn->ControllerRef) ||
                !f.Has(pawn->ControllerRef, _playerCtrlIdx)) return default;
            var pc = (PlayerControllerComponent*)f.GetPointer(pawn->ControllerRef, _playerCtrlIdx);
            if (pc == null) return default;
            Input* input = f.GetPlayerInput(pc->Player);
            moving = input != null && input->IsMovementValid();
            preferred = pc->SoftLockTargetInternal;
            raw = pc->LockedTargetInternal.Raw;
            status = ReadEnemy(f, owner, pc->LockedTargetInternal, out var locked);
            return locked;
        }

        // Once per throw. Subsequent ticks look up only the captured entity.
        private static RazorRangIntent CaptureCast(Frame f, EntityRef owner, bool second)
        {
            if (!owner.IsValid || !f.Exists(owner) || _actionIdx <= 0 || !f.Has(owner, _actionIdx) ||
                !CastsByHero.TryGetValue(owner.Raw, out var cast)) return default;
            var ac = (ActionComponent*)f.GetPointer(owner, _actionIdx);
            if (ac == null || ac->ActionLayerData.Id.Value != (second ?
                JadeStaffPolicy.ActionRazorRang2Guid : JadeStaffPolicy.ActionRazorRang1Guid)) return default;
            return cast.Capture(f.Number, second, ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer],
                ac->ActionCtx.Time.RawValue);
        }

        private struct SearchTrace
        {
            internal ulong Preferred, Upper;
            internal string? PreferredStatus;
            internal ulong Selected;
            internal string? SelectedStatus;
            internal double SelectedRange, SelectedAngle;
            internal int Count;
            internal double Distance, Rise;
            internal RazorRangEligibility Gate;

            internal void Observe(RazorRangSoftLockCandidate enemy, bool second, double x, double y, double z,
                double forwardX, double forwardZ)
            {
                ++Count;
                if (enemy.Y - y < RazorRangAscent.MinRise) return;
                double len = Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
                var gate = enemy.Assess(x, z, len > 1e-5 ? forwardX / len : 0, len > 1e-5 ? forwardZ / len : 1,
                    RazorRangGuide.Range(second), RazorRangGuide.MinDot(second), y, out double distance, out _);
                if (Upper != 0 && (distance > Distance || (distance == Distance && enemy.EntityRaw > Upper))) return;
                (Upper, Distance, Rise, Gate) = (enemy.EntityRaw, distance, enemy.Y - y, gate);
            }

            public override readonly string ToString() =>
                $"tested={Preferred} preferredStatus={PreferredStatus ?? "skip"} candidates={Count} nearestUpper={Upper}" +
                (Selected == 0 ? "" : $" selected={Selected} selectedStatus={SelectedStatus}" +
                    (double.IsNaN(SelectedRange) ? "" : $" selectedRange={SelectedRange:F2} selectedAngle={SelectedAngle:F1}")) +
                (Upper == 0 ? "" : $" upperRange={Distance:F2} upperRise={Rise:F2} upperGate={Gate}");
        }

        private static RazorRangSoftLockCandidate BeginFlight(Frame f, EntityRef owner, double x, double y, double z,
            double forwardX, double forwardZ, bool second, RazorRangSoftLockCandidate locked, in RazorRangIntent intent,
            double? castHeading, ref RazorRangGuide guide, out string source, out SearchTrace trace, bool inherited = false)
        {
            source = "none";
            trace = default;
            SoftLockCandidateBuffer.Clear();
            if (!owner.IsValid || !f.Exists(owner) || _npcIdx <= 0)
                return guide.Begin(second, x, z, forwardX, forwardZ, SoftLockCandidateBuffer);
            if (locked.EntityRaw != 0)
            {
                SoftLockCandidateBuffer.Add(locked);
                source = inherited ? "chain" : "manual";
                return guide.Begin(second, x, z, forwardX, forwardZ, SoftLockCandidateBuffer,
                    manual: !inherited, inherited: inherited);
            }
            // After a manual lock or a held pair, recheck the exact preview
            // (or native cast choice while moving) before any new cone search.
            if (intent.Selected != 0)
            {
                trace.Selected = intent.Selected;
                trace.SelectedRange = double.NaN;
                trace.SelectedStatus = ReadEnemy(f, owner, new EntityRef { Raw = intent.Selected }, out var selected);
                if (selected.EntityRaw != 0)
                {
                    double dx = selected.X - x, dz = selected.Z - z;
                    trace.SelectedRange = Math.Sqrt(dx * dx + dz * dz);
                    trace.SelectedAngle = Math.Atan2(forwardX * dz - forwardZ * dx, forwardX * dx + forwardZ * dz) * 180 / Math.PI;
                    SoftLockCandidateBuffer.Add(selected);
                    var kept = guide.BeginSelected(second, x, y, z, forwardX, forwardZ, intent, SoftLockCandidateBuffer, out var gate);
                    trace.SelectedStatus = gate.ToString();
                    if (kept.EntityRaw != 0)
                    {
                        source = intent.Preview != 0 ? "preview" : "moving";
                        return kept;
                    }
                    SoftLockCandidateBuffer.Clear();
                }
            }
            var preferred = new EntityRef { Raw = intent.Preferred };
            if (!preferred.IsValid && _actionIdx > 0 && f.Has(owner, _actionIdx))
            {
                var ac = (ActionComponent*)f.GetPointer(owner, _actionIdx);
                if (ac != null) preferred = ac->ActionCtx.Target;
            }
            trace.Preferred = preferred.Raw;
            RazorRangSoftLockCandidate native = default;
            trace.PreferredStatus = trace.Selected != 0 && preferred.Raw == trace.Selected
                ? trace.SelectedStatus : ReadEnemy(f, owner, preferred, out native);
            if (native.EntityRaw != 0)
            {
                SoftLockCandidateBuffer.Add(native);
                // A dead preview can leave a different controller target. Only
                // that exact suggestion gets a second chance, never the scan.
                bool replacement = native.EntityRaw == intent.Replacement;
                RazorRangEligibility rejection = default;
                var chosen = replacement
                    ? guide.BeginSelected(second, x, y, z, forwardX, forwardZ, intent, SoftLockCandidateBuffer,
                        out rejection, afterLoss: true)
                    : guide.Begin(second, x, z, forwardX, forwardZ, SoftLockCandidateBuffer,
                        preferredHeading: castHeading, groundY: y);
                if (chosen.EntityRaw != 0)
                {
                    source = replacement ? "replacement" : "native";
                    return chosen;
                }
                if (!replacement)
                    rejection = native.Assess(x, z, guide.X, guide.Z, RazorRangGuide.Range(second),
                        RazorRangGuide.MinDot(second), y, out _, out _);
                trace.PreferredStatus = rejection.ToString();
                SoftLockCandidateBuffer.Clear();
            }

            _softLockScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _softLockScanBuffer.Clear();
            f.GetAllEntityRefs(_softLockScanBuffer);
            for (int i = 0; i < _softLockScanBuffer.Count; ++i)
            {
                var entity = _softLockScanBuffer[i];
                if (entity.IsValid && f.Has(entity, _npcIdx) && TryReadEnemy(f, owner, entity, out var candidate))
                {
                    trace.Observe(candidate, second, x, y, z, forwardX, forwardZ);
                    SoftLockCandidateBuffer.Add(candidate);
                }
            }
            var scanned = guide.Begin(second, x, z, forwardX, forwardZ, SoftLockCandidateBuffer, groundY: y);
            if (scanned.EntityRaw != 0) source = "scan";
            return scanned;
        }

        private static void FinishApproach(ulong entity, RazorRangFlightState state, string reason)
        {
            if (state.TraceTarget == 0) return;
            var a = state.Approach;
            JadeStaffMod.Write($"razorRang approach entity={entity} target={state.TraceTarget} end={reason}" +
                $" time={a.Time:F3} horizontal={a.Horizontal:F2} vertical={a.Vertical:F2}");
            state.TraceTarget = 0;
        }

        private static void FinishOriginal(ulong entity, RazorRangFlightState state, string reason)
        {
            if (state.TraceOriginal == 0) return;
            var a = state.OriginalApproach;
            JadeStaffMod.Write($"razorRang originalApproach entity={entity} target={state.TraceOriginal} end={reason}" +
                (a.Time <= 0 ? " sample=none" : $" time={a.Time:F3} horizontal={a.Horizontal:F2} vertical={a.Vertical:F2}"));
            state.TraceOriginal = 0;
        }

        private static void FinishTraces(ulong entity, RazorRangFlightState state, string reason)
        {
            FinishApproach(entity, state, reason);
            FinishOriginal(entity, state, reason);
        }

        private static void PruneDeadProjectiles(Frame f)
        {
            if (FlightStatesByProjectile.Count == 0 || (f.Number % 30) != 0) return;
            foreach (ulong raw in new List<ulong>(FlightStatesByProjectile.Keys))
            {
                var e = new EntityRef { Raw = raw };
                if (!EntityRefExtensions.ExistsAndNotPendingDestruction(e, f))
                {
                    FinishTraces(raw, FlightStatesByProjectile[raw], "removed");
                    FlightStatesByProjectile.Remove(raw);
                    StraightPhaseFlags.TryRemove(raw, out _);
                }
            }
        }
    }
}
