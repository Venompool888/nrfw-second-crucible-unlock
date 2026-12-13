using System;
using System.Threading;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static CrucibleUnlock.FourthKeepersPolicy;

namespace CrucibleUnlock
{
    internal static partial class FourthKeepersRuntime
    {
        private static long _phaseTwoStart, _lastGrab, _ss2Action, _gsAction;
        private static int _grabFaults, _grabLogs, _moveLogs;
        private static ulong _gsOutcome, _ssOutcome, _relayDirector;
        private enum RelayWait { Shield = 1, Victim = 2, Landing = 4 }
        private static RelayWait _relayReported;

        private static long _greatSwordDriver, _shieldDriver;

        // Resolve both bakes once for this game. The dummy is normally shared,
        // but a converted action can supply a different one. Cache IDs only.
        private static void PrepareKeeperPairs(Frame frame)
        {
            long gs = KeeperDriver(frame, GreatSwordGrabGuid, GreatSwordContactRaw, 152917);
            long ss = KeeperDriver(frame, SwordShieldGrabGuid, SwordShieldContactRaw, 131072);
            Volatile.Write(ref _greatSwordDriver, gs);
            Volatile.Write(ref _shieldDriver, ss);
        }

        private static long KeeperDriver(Frame frame, long guid, long contact, long missedDuration)
        {
            var data = frame.FindAsset<AssetObject>(new AssetGuid { Value = guid })?.TryCast<PairedActionData>();
            var bake = data?.Baked;
            var actor = bake?.AttackerData;
            var missed = bake?.AttackerMissedData;
            var victim = bake?.VictimData;
            if (actor?.TimelineData?.Duration.RawValue != 316757 || actor.TimeOffset.RawValue != 0 ||
                victim?.TimelineData?.Duration.RawValue != HeldDurationRaw || victim.TimeOffset.RawValue != contact ||
                missed?.TimelineData?.Duration.RawValue != missedDuration || missed.TimeOffset.RawValue != contact)
                throw new InvalidOperationException("Unrecognized paired action timing " + guid);
            long id = data.GetDummy(frame)?.Guid.Value ?? 0;
            if (id == 0) throw new InvalidOperationException("Missing paired action driver " + guid);
            return id;
        }

        private static long _nextGrabCheck, _nextGrabWaitLog;
        private static int _grabWaitLogs;

        private static void ResetGrabState()
        {
            _phaseTwoStart = _lastGrab = -1;
            _gsOutcome = _ssOutcome = _relayDirector = 0;
            _relayReported = 0;
            _ssBlink = _gsBlink = default;
            _soloKeeperRaw = 0;
            _nextGrabCheck = _nextGrabWaitLog = 0;
        }

        private static unsafe void HandlePhaseTwoWake(Frame frame, AiCoordinatorComponent* coordinator)
        {
            try
            {
                byte* component = (byte*)coordinator;
                EntityRef owner = *(EntityRef*)(component + OffsetOwner);
                EntityRef* agents = (EntityRef*)(component + OffsetAgents);
                WakePair(frame, agents[1], agents[2]);
                // UpdateKeepers has already armed a random 5–8 s cooldown. Give
                // only the opening pass the first idle frame. The engine still
                // checks both actors, selects a target, and schedules every repeat.
                if (frame.IsVerified) _phaseTwoStart = frame.TimeSinceStart.RawValue;
                coordinator->RuntimeData._Keepers.CoordinatedDashTimestamp = frame.TimeSinceStart;
                Report(ref _guardLogs, frame, "PHASE 2 FIGHT-STATE ENABLED: ss2=" + agents[1].Raw +
                    " gs=" + agents[2].Raw + "; coordinator=" + owner.Raw);
            }
            catch (Exception error)
            {
                Report(ref _errorLogs, frame, "ERROR phase-2 wake: " + error.Message);
            }
        }

        // Only the surviving greatsword can initiate a solo throw. Either actor
        // can already be in windup when the other dies. Keep checking that lock.
        private static bool TickSoloKeeper(Frame frame)
        {
            var actor = new EntityRef { Raw = _soloKeeperRaw };
            if (!IsAlive(frame, actor) || !KeepersBossConfigRepair.TryIdentifyKeepersBoss(frame, actor, out bool greatSword) ||
                !CollectActiveFightingKeepers(frame, out var only, out _, out _, out int count) ||
                count != 1 || only.Raw != actor.Raw || HasCoordinator(frame, actor))
            {
                ResetGrabState();
                return false;
            }
            UpdateBlink(frame, actor, shield: !greatSword, relay: false);
            UpdateActiveGrabLock(frame, actor, shield: !greatSword);
            if (greatSword && !IsKeeperDisabled(frame, actor)) TryGreatSwordGrab(frame, actor, default);
            return true;
        }

        // A pawn may have a separate controller. Never fall back to a stale
        // local component when an existing pawn points to a different entity.
        private static unsafe byte* FindKeeperController(Frame frame, EntityRef keeper)
        {
            int pawnIndex = Volatile.Read(ref _pawnIndex), controllerIndex = Volatile.Read(ref _controllerIndex);
            if (controllerIndex <= 0 || pawnIndex <= 0 || !Exists(frame, keeper)) return null;
            EntityRef host = keeper;
            if (frame.Has(keeper, pawnIndex))
            {
                var pawn = (PawnComponent*)frame.GetPointer(keeper, pawnIndex);
                if (pawn == null || !Exists(frame, pawn->ControllerRef)) return null;
                host = pawn->ControllerRef;
            }
            var ai = (AiControllerComponent*)ComponentPointer(frame, host, controllerIndex);
            return ai != null && ai->ControlledEntityRef.Raw == keeper.Raw ? (byte*)ai : null;
        }

        private static bool TryMeasureTargetGeometry(Frame frame, EntityRef attacker, EntityRef victim,
            out long distSq, out long dy, out long cos, long bound = GrabMaxDistRaw)
        {
            distSq = 0; dy = 0; cos = 0;
            if (!frame.TryGet<TransformComponent>(attacker, out var attackerTransform) ||
                !frame.TryGet<TransformComponent>(victim, out var victimTransform))
                return false;
            var delta = victimTransform.Position - attackerTransform.Position;
            var forward = attackerTransform.Forward;
            long dx = delta.X.RawValue, dz = delta.Z.RawValue;
            // A teleport or invalid target outside the room must not overflow the fixed-point square.
            if (dx < -bound || dx > bound || dz < -bound || dz > bound)
            {
                distSq = long.MaxValue;
                return true;
            }
            distSq = dx * dx + dz * dz;
            dy = delta.Y.RawValue;
            if (distSq == 0)
            {
                cos = SimulationSecondRaw;
                return true;
            }
            var direction = new FPVector2(delta.X, delta.Z);
            var facing = new FPVector2(forward.X, forward.Z);
            if (facing.X.RawValue == 0 && facing.Y.RawValue == 0) return false;
            cos = FPVector2.Dot(direction.Normalized, facing.Normalized).RawValue;
            return true;
        }

        // Execute can silently reject a new action. Check the same layer as
        // PairedActionSystem before it commits its locked flags and signals.
        private static unsafe bool AcceptsAction(ActionComponent* layer) =>
            layer != null && !layer->BlockActionExecution &&
            (layer->ExclusiveLayerMask & (1 << ActionComponent.ActionLayer)) == 0;

        private static unsafe bool CanPlayVictim(Frame frame, EntityRef victim)
        {
            var layer = (ActionComponent*)ComponentPointer(frame, victim, Volatile.Read(ref _actionIndex));
            if (!AcceptsAction(layer)) return false;
            long id = layer->ActionLayerData.Id.Value;
            return id == 0 || frame.FindAsset<AssetObject>(new AssetGuid { Value = id })?.TryCast<PairedActionDummyActionData>() == null;
        }

        // Native UpdateKeepers writes two controller orders before starting
        // either action. Do not leave those writes behind on a silent refusal.
        // The two section-5 follow-ups concern already executing actions.
        private static unsafe bool ReadyForCoordinator(Frame frame, EntityRef gs, EntityRef ss)
        {
            int index = Volatile.Read(ref _actionIndex);
            var first = (ActionComponent*)ComponentPointer(frame, gs, index);
            var second = (ActionComponent*)ComponentPointer(frame, ss, index);
            if (first == null || second == null) return false;
            if (first->ActionLayerData.Id.Value != 0 || second->ActionLayerData.Id.Value != 0) return true;
            return AcceptsAction(first) && AcceptsAction(second) &&
                FindKeeperController(frame, gs) != null && FindKeeperController(frame, ss) != null;
        }

        // Each attack has its own director. During handoff the two coexist. Only read
        // a dummy currently owned by this attacker, never a victim's playback or an old director.
        internal static unsafe bool TryReadKeeperPair(Frame frame, EntityRef actor, long action, bool shield,
            out EntityRef director, out PairedActionComponent* component)
        {
            director = default;
            component = null;
            if (action == 0 || action != (shield ? Volatile.Read(ref _shieldDriver) : Volatile.Read(ref _greatSwordDriver)))
                return false;
            var dummy = frame.FindAsset<AssetObject>(new AssetGuid { Value = action })?.TryCast<PairedActionDummyActionData>();
            if (dummy == null) return false;
            director = dummy.GetDirector(frame, actor);
            var current = (PairedActionComponent*)ComponentPointer(frame, director, Volatile.Read(ref _pairedActionIndex));
            if (current == null || current->Data.Id.Value != (shield ? SwordShieldGrabGuid : GreatSwordGrabGuid) ||
                current->InstanceData.Attacker.Raw != actor.Raw || !current->InstanceData.AttackerLocked) return false;
            component = current;
            return true;
        }

        private static void ReportRelayWait(Frame frame, EntityRef director, RelayWait reason)
        {
            if (!frame.IsVerified || _grabLogs >= MaxLogs) return;
            if (director.Raw != _relayDirector)
            {
                _relayDirector = director.Raw;
                _relayReported = 0;
            }
            if ((_relayReported & reason) != 0) return;
            _relayReported |= reason;
            Report(ref _grabLogs, frame, $"SS RELAY wait={reason.ToString().ToLowerInvariant()} director={director.Raw}");
        }

        private static unsafe bool AllowRelay(Frame frame, EntityRef gs, EntityRef ss, EntityRef director,
            ref PairedActionInstanceData state)
        {
            long action = ActionGuid(frame, ss);
            bool blinking = action == KeepersBlinkGuid;
            bool window = state.Time.RawValue >= ReleaseWindowMinRaw && state.Time.RawValue <= ReleaseWindowMaxRaw;
            if (!blinking && (action != 0 || state.Time.RawValue > ReleaseWindowMaxRaw))
            {
                if (window) ReportRelayWait(frame, director, RelayWait.Shield);
                return true; // a busy partner cannot start the native relay
            }
            // Gate two reads only VictimLocked and a nonzero entity. The
            // player may die during the blink, after the first check passed.
            if (state.FailedLockVictim || !IsAlive(frame, state.Victim) || !frame.IsPlayerControlled(state.Victim) ||
                !HasActionComponent(frame, state.Victim))
            {
                if (blinking || window) ReportRelayWait(frame, director, RelayWait.Victim);
                return !blinking && !window;
            }

            var ai = (AiControllerComponent*)FindKeeperController(frame, ss);
            if (ai == null || BuildupAPI.IsFrozen(frame, ss) ||
                (!blinking && !AcceptsAction((ActionComponent*)ComponentPointer(frame, ss, Volatile.Read(ref _actionIndex)))))
            {
                if (blinking || window) ReportRelayWait(frame, director, RelayWait.Shield);
                return !blinking && !window;
            }
            if (blinking) return true;
            if (window && !CanPlaceRelay(frame, gs))
            {
                ReportRelayWait(frame, director, RelayWait.Landing);
                return false;
            }
            // Delay only selection of the next attack, in 100 ms increments,
            // without cancelling an attack or shortening a native cooldown.
            long until = frame.TimeSinceStart.RawValue + 6554;
            if (ai->CombatActionAllowedTimestamp.RawValue < until)
                ai->CombatActionAllowedTimestamp = FP.FromRaw(until);
            return true;
        }

        // false skips this one coordinator tick when a waiting shield
        // cannot safely start a relay. The greatsword director keeps running.
        private static unsafe bool UpdateActiveGrabLock(Frame frame, EntityRef attacker, bool shield = false, EntityRef partner = default)
        {
            try
            {
                long action = ActionGuid(frame, attacker);
                if (!TryReadKeeperPair(frame, attacker, action, shield, out var director, out var pair))
                {
                    // The second native check accepts any paired dummy. Do not
                    // pass on a stale director, or a keeper in the victim role.
                    return shield || partner.Raw == 0 || action == 0 || action != Volatile.Read(ref _greatSwordDriver);
                }
                ref var state = ref pair->InstanceData;
                if (state.VictimLocked || state.WasVictimLocked || state.FailedLockVictim)
                {
                    ref ulong logged = ref (shield ? ref _ssOutcome : ref _gsOutcome);
                    if (logged != director.Raw && frame.IsVerified)
                    {
                        logged = director.Raw;
                        Report(ref _grabLogs, frame, (shield ? "SS RELAY " : "GS GRAB ") +
                            (state.FailedLockVictim ? "whiffed" : "locked victim") + " director=" + director.Raw);
                    }
                    return shield || partner.Raw == 0 || !state.VictimLocked ||
                        AllowRelay(frame, attacker, partner, director, ref state);
                }

                // Direct ExecuteAction seeds ShouldLockVictim=true. As in the native
                // PairedActionTask, re-evaluate only during windup. Leave all damage,
                // release, knockdown and miss recovery to the original paired action.
                var victim = state.Victim;
                state.ShouldLockVictim = false;
                if (!IsAlive(frame, attacker) || BuildupAPI.IsFrozen(frame, attacker) ||
                    !IsAlive(frame, victim) || !frame.IsPlayerControlled(victim) || !CanPlayVictim(frame, victim) ||
                    !TryMeasureTargetGeometry(frame, attacker, victim, out long distSq, out long dy, out long cos,
                        shield ? RelayReachRaw : GrabMaxDistRaw)) return true;
                bool invincible = StatsSystemUtility.IsInvincible(frame, victim);
                if (shield ? CanCatchRelay(distSq, dy, cos, invincible) : CanLockGrabVictim(distSq, dy, cos, invincible))
                    state.ShouldLockVictim = true;
                return true;
            }
            catch (Exception error)
            {
                Report(ref _grabLogs, frame, (shield ? "SS RELAY" : "GS GRAB") + " lock update error " + error.Message);
                return shield || partner.Raw == 0;
            }
        }

        // Bounded samples are separate from the start/lock/whiff log budget.
        private static void ReportGrabWait(Frame frame, long now, string reason, long action = 0)
        {
            if (now < _nextGrabWaitLog || _grabWaitLogs >= 16 || !frame.IsVerified) return;
            _nextGrabWaitLog = now + 5 * SimulationSecondRaw;
            Report(ref _grabWaitLogs, frame, $"GS WAIT reason={reason} action={action}");
        }

        private static unsafe void TryGreatSwordGrab(Frame frame, EntityRef gs, EntityRef partner)
        {
            if (!frame.IsVerified || _grabFaults >= 3) return;
            try
            {
                long now = frame.TimeSinceStart.RawValue;
                if (_phaseTwoStart < 0) _phaseTwoStart = now;
                if (Volatile.Read(ref _pairedActionIndex) <= 0 || !HasActionComponent(frame, gs))
                { ReportGrabWait(frame, now, "components"); return; }

                long action = ActionGuid(frame, gs);
                if (IsJointMove(action) || (partner.Raw != 0 && IsJointMove(ActionGuid(frame, partner))))
                {
                    _nextGrabCheck = Math.Max(_nextGrabCheck, NextGrabWindow(now, false));
                    return;
                }
                if (now < _nextGrabCheck || !GrabClocksReady(now, _phaseTwoStart, _lastGrab)) return;
                if (action != 0 || BuildupAPI.IsFrozen(frame, gs) ||
                    !AcceptsAction((ActionComponent*)ComponentPointer(frame, gs, Volatile.Read(ref _actionIndex))))
                { ReportGrabWait(frame, now, "busy", action); return; }
                var controller = (AiControllerComponent*)FindKeeperController(frame, gs);
                if (controller == null) { ReportGrabWait(frame, now, "controller"); return; }
                var target = controller->AttackTargetRef;
                if (!IsAlive(frame, target) || !frame.IsPlayerControlled(target))
                { ReportGrabWait(frame, now, "no-player-target"); return; }
                if (!TryMeasureTargetGeometry(frame, gs, target, out long distSq, out long dy, out long cos))
                { ReportGrabWait(frame, now, "transform"); return; }
                if (!CanStartGrab(distSq, dy, cos, now, _phaseTwoStart, _lastGrab))
                { ReportGrabWait(frame, now, "distance-or-angle"); return; }
                if (StatsSystemUtility.IsInvincible(frame, target))
                { ReportGrabWait(frame, now, "invincible"); return; }
                if (!CanPlayVictim(frame, target))
                { ReportGrabWait(frame, now, "victim-busy"); return; }

                var grab = new AssetRefPairedActionData { Id = new AssetGuid { Value = GreatSwordGrabGuid } };
                var director = frame.GetSystem<PairedActionSystem>().ExecuteAction(frame, grab, gs, target, default);
                if (director.Raw == 0)
                {
                    // A refusal (victim busy, dodging, ...) is not a fault: try again shortly.
                    _nextGrabCheck = NextGrabWindow(now, true);
                    Report(ref _grabLogs, frame, "GS GRAB refused by the paired-action system; retry in 3 s");
                    return;
                }
                _lastGrab = now;
                _grabFaults = 0;
                UpdateActiveGrabLock(frame, gs);
                Report(ref _grabLogs, frame, $"GS GRAB started gs={gs.Raw} victim={target.Raw} director={director.Raw}");
            }
            catch (Exception error)
            {
                _grabFaults++;
                Report(ref _grabLogs, frame, "GS GRAB failed: " + error.Message);
                if (_grabFaults == 3) TrialRepairLog.Write("[fourth-keepers] GS GRAB disabled for this game after three failures");
            }
        }

        // Index path only (see _actionIndex): no managed generic over ActionComponent.
        private static unsafe long ActionGuid(Frame frame, EntityRef keeper)
        {
            var action = (ActionComponent*)ComponentPointer(frame, keeper, Volatile.Read(ref _actionIndex));
            return action == null ? 0 : action->ActionLayerData.Id.Value;
        }

        private static unsafe bool HasActionComponent(Frame frame, EntityRef keeper) =>
            ComponentPointer(frame, keeper, Volatile.Read(ref _actionIndex)) != null;

        private static unsafe void* ComponentPointer(Frame frame, EntityRef entity, int index) =>
            index > 0 && Exists(frame, entity) && frame.Has(entity, index) ? frame.GetPointer(entity, index) : null;

        private static void ReportMove(Frame frame, EntityRef keeper, string slot, ref long previous)
        {
            if (_moveLogs >= 200) return;
            long guid = ActionGuid(frame, keeper);
            if (guid == previous) return;
            previous = guid;
            if (_moveLogs >= 200 || guid == 0) return;
            string name;
            switch (guid)
            {
                case KeepersBlinkGuid: name = "blink"; break;
                case GreatSwordDashGuid: name = "greatsword dash"; break;
                case SwordShieldDashGuid: name = "sword-shield dash"; break;
                default:
                    if (frame.FindAsset<AssetObject>(new AssetGuid { Value = guid })?.TryCast<PairedActionDummyActionData>() == null) return;
                    name = "paired";
                    break;
            }
            _moveLogs++;
            TrialRepairLog.Write(FormattableString.Invariant($"[fourth-keepers] MOVE {slot} -> {name}/{guid} t={frame.TimeSinceStart.RawValue / (double)SimulationSecondRaw:0.00}"));
        }
    }
}
