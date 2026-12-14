using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppQuantum;

namespace CrucibleUnlock
{
    internal static partial class FourthKeepersRuntime
    {
        // ---- coordinator guard: one call of native UpdateKeepers ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeUpdateKeepers(Frame __0, AiCoordinatorComponent* __1, out int __state)
        {
            __state = -1;
            if (!RouteActive || __0 == null || __1 == null) return true;
            if (*(long*)((byte*)__1 + OffsetStaticData) != FourthKeepersPolicy.CoordinatorGuid) return true; // not ours
            __state = *(int*)((byte*)__1 + OffsetPhase);
            __1->ZoneGuid = FourthKeepersPolicy.TargetingZoneGuid; // native target selection reads it
            if (GuardUpdateKeepers(__0, __1)) return true;
            __state = -1;
            return false;
        }

        private static unsafe bool GuardUpdateKeepers(Frame frame, AiCoordinatorComponent* coordinator)
        {
            byte* component = (byte*)coordinator;
            EntityRef owner = *(EntityRef*)(component + OffsetOwner);
            int phase = *(int*)(component + OffsetPhase);
            EntityRef* agents = (EntityRef*)(component + OffsetAgents);
            EntityRef first = agents[0], second = agents[1], third = agents[2];
            try
            {
                // Destruction is only queued: a coordinator this guard already removed can be
                // visited again before the engine frees it. Nothing more to do with it.
                if (!Exists(frame, owner)) return false;
                bool firstAlive = Probe(frame, first, out bool firstBroken);
                bool secondAlive = Probe(frame, second, out bool secondBroken);
                bool thirdAlive = Probe(frame, third, out bool thirdBroken);
                var action = FourthKeepersPolicy.DecideGuard(phase, firstAlive, secondAlive, thirdAlive,
                    firstBroken || secondBroken || thirdBroken);
                switch (action)
                {
                    case FourthKeepersGuardAction.RunNative:
                        if (phase == 2)
                        {
                            bool allowRelay = UpdateActiveGrabLock(frame, third, partner: second);
                            if (!allowRelay || !ReadyForCoordinator(frame, third, second))
                            {
                                UpdateActiveGrabLock(frame, second, shield: true);
                                TrackBlinks(frame, third, second);
                                return false;
                            }
                            TryGreatSwordGrab(frame, third, second);
                        }
                        else if (frame.IsVerified)
                        {
                            _phaseTwoStart = -1;
                            _gsOutcome = _ssOutcome = 0;
                        }
                        ReportDiagnostics(frame, coordinator, owner, phase, agents);
                        return true;
                    case FourthKeepersGuardAction.EnterPhaseOne:
                        // Native phase 0 = sort by instance id, switch the pair off, phase 1, signal.
                        // The agents were created in native order, so the sort is not needed. Ensure ss1
                        // has active fight-state before switching ss2 and gs off.
                        SetActive(frame, first, true);
                        SetActive(frame, second, false);
                        SetActive(frame, third, false);
                        *(int*)(component + OffsetPhase) = 1;
                        if (frame.IsVerified)
                        {
                            _lastObservedPhase = 0;
                            ResetGrabState();
                            _ss2Action = 0;
                            _gsAction = 0;
                        }
                        try { frame.Signals.OnAiCoordinatorPhaseChanged(owner, 1); }
                        catch (Exception signalError) { Report(ref _errorLogs, frame, "phase signal failed (ignored): " + signalError.Message); }
                        Report(ref _guardLogs, frame, "PHASE 1: sword-shield keeper " + first.Raw + " fights alone; pair " +
                            second.Raw + "/" + third.Raw + " waits; coordinator=" + owner.Raw);
                        return false;
                    default:
                        // A keeper with health but no controller is not a state the fight can recover
                        // from: no second coordinator in this game.
                        if (frame.IsVerified && (firstBroken || secondBroken || thirdBroken))
                            Volatile.Write(ref _faults, MaxFaultsPerGame);
                        if (FourthKeepersPolicy.ShouldWakePairOnDestroy(phase)) WakePair(frame, second, third);
                        if (FourthKeepersPolicy.ContinueSoloGrab(phase, firstAlive, secondAlive, thirdAlive,
                            firstBroken || secondBroken || thirdBroken))
                        {
                            if (frame.IsVerified)
                            {
                                _soloKeeperRaw = third.Raw;
                                long now = frame.TimeSinceStart.RawValue;
                                _nextGrabCheck = System.Math.Max(_nextGrabCheck, FourthKeepersPolicy.NextGrabWindow(now, false));
                            }
                            UpdateActiveGrabLock(frame, third);
                            Report(ref _guardLogs, frame, "GS SOLO: shield down, relay ended; keeping grab cooldown");
                        }
                        else if (phase == 2 && !firstAlive && secondAlive && !thirdAlive &&
                            !firstBroken && !secondBroken && !thirdBroken)
                        {
                            if (frame.IsVerified) _soloKeeperRaw = second.Raw;
                            UpdateActiveGrabLock(frame, second, shield: true);
                            Report(ref _guardLogs, frame, "SS SOLO: no new relay, finish current windup");
                        }
                        else if (frame.IsVerified) ResetGrabState();
                        ReleaseAgents(agents);
                        DestroyCoordinator(frame, owner);
                        Report(ref _guardLogs, frame, "COORDINATOR DESTROYED phase=" + phase + "; alive=" + firstAlive + "/" +
                            secondAlive + "/" + thirdAlive + "; coordinator=" + owner.Raw);
                        return false;
                }
            }
            catch (Exception error)
            {
                // Never let native code run on a coordinator this guard could not validate:
                // its unchecked agent reads throw every tick. Wake whoever may have been switched
                // off and remove the coordinator instead.
                if (frame.IsVerified)
                {
                    Volatile.Write(ref _faults, MaxFaultsPerGame);
                    ResetGrabState();
                }
                if (FourthKeepersPolicy.ShouldWakePairOnDestroy(phase)) WakePair(frame, second, third);
                ReleaseAgents(agents);
                try { DestroyCoordinator(frame, owner); } catch (Exception) { }
                Report(ref _errorLogs, frame, "ERROR guard phase=" + phase + "; coordinator=" + owner.Raw + " destroyed: " + error);
                return false;
            }
        }

        // The engine's per-tick agent pass still runs once on a coordinator queued for destruction.
        // With no agents listed it has nothing to read.
        private static unsafe void ReleaseAgents(EntityRef* agents)
        {
            for (int i = 0; i < 4; ++i) agents[i] = default;
        }

        // alive: exists, AI controlled, health left. broken: health left but no AI controller.
        private static bool Probe(Frame frame, EntityRef entity, out bool broken)
        {
            broken = false;
            if (!IsAlive(frame, entity)) return false;
            if (AiUtils.IsAiControlled(frame, entity)) return true;
            broken = true;
            return false;
        }

        // Best effort, one keeper at a time: native SetActive writes the AI flag first, so even a
        // call that then throws has switched the AI back on.
        private static void WakePair(Frame frame, EntityRef second, EntityRef third)
        {
            WakeOne(frame, second);
            WakeOne(frame, third);
        }

        private static void WakeOne(Frame frame, EntityRef keeper)
        {
            try
            {
                if (Exists(frame, keeper) && AiUtils.IsAiControlled(frame, keeper)) SetActive(frame, keeper, true);
            }
            catch (Exception) { }
        }
    }
}
