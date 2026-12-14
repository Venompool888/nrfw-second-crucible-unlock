using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static CrucibleUnlock.FourthKeepersPolicy;

namespace CrucibleUnlock
{
    internal static partial class FourthKeepersRuntime
    {
        private struct BlinkOrder
        {
            public ulong Actor;
            public int Request;
            public FPVector3 Point;
            public FPVector2 Facing;
        }

        private static BlinkOrder _gsBlink, _ssBlink;
        private static int _blinkLogs;
        private const long StepScale = SimulationSecondRaw / 16;
        private const long NavTolerance = 3 * SimulationSecondRaw / 4;
        private const long FlankDistance = 519024; // sqrt(2) * 5.6 m

        internal static unsafe int ActionRequest(ActionComponent* action) =>
            ((int*)&action->CurrentExecutionRequestId)[ActionComponent.ActionLayer];

        private static void TrackBlinks(Frame frame, EntityRef gs, EntityRef ss)
        {
            UpdateBlink(frame, gs, shield: false, relay: false);
            UpdateBlink(frame, ss, shield: true, relay: ActionGuid(frame, gs) != KeepersBlinkGuid);
        }

        // One native ID is required for the two section-5 checks. Only shape
        // the local root motion and the controller's one-shot destination.
        // ApplyTeleportRegions still performs the actual move and turn.
        private static unsafe void UpdateBlink(Frame frame, EntityRef actor, bool shield, bool relay)
        {
            ref var order = ref (shield ? ref _ssBlink : ref _gsBlink);
            try
            {
                var action = (ActionComponent*)ComponentPointer(frame, actor, Volatile.Read(ref _actionIndex));
                if (action == null || action->ActionLayerData.Id.Value != KeepersBlinkGuid)
                {
                    if (order.Actor == actor.Raw && actor.Raw != 0 && Exists(frame, actor))
                    {
                        var previous = (AiControllerComponent*)FindKeeperController(frame, actor);
                        // A freeze, interruption or partner loss can bypass the native
                        // clear. Do not consume an order supplied by a different action.
                        if (previous != null && SameOrder(previous, order))
                        {
                            previous->OverrideDestination = default;
                            previous->OverrideOrientation = default;
                        }
                    }
                    if (frame.IsVerified) order = default;
                    return;
                }

                int request = ActionRequest(action);
                ref var ctx = ref action->ActionCtx;
                if (ctx.Time.RawValue >= TeleportStart ||
                    (order.Actor == actor.Raw && order.Request == request && ctx.RootMotionScale.Z.RawValue == StepScale)) return;
                var ai = (AiControllerComponent*)FindKeeperController(frame, actor);
                if (ai == null) return;
                var goal = ai->OverrideDestination;
                var facing = ai->OverrideOrientation;
                if (goal.X.RawValue == 0 && goal.Z.RawValue == 0) return;
                var scale = ctx.RootMotionScale;
                scale.X = FP.FromRaw(shield ? -StepScale : StepScale);
                scale.Z = FP.FromRaw(StepScale);
                ctx.RootMotionScale = scale;

                bool found = TryBlinkLanding(frame, goal, facing, relay, out var landing);
                if (!found)
                {
                    // Zero means a new unconstrained AI search, so keep the
                    // already occupied position instead, without a random warp.
                    landing = ctx.StartPosition;
                    if (landing.X.RawValue == 0 && landing.Z.RawValue == 0)
                    {
                        if (!frame.TryGet<TransformComponent>(actor, out var current)) return;
                        landing = current.Position;
                    }
                }
                else if (!relay && (landing.X.RawValue != goal.X.RawValue || landing.Z.RawValue != goal.Z.RawValue))
                {
                    // Keep aiming at the original target point, never track a rolling player.
                    var toward = new FPVector2(
                        FP.FromRaw(goal.X.RawValue - landing.X.RawValue + MulRaw(facing.X.RawValue, FlankDistance)),
                        FP.FromRaw(goal.Z.RawValue - landing.Z.RawValue + MulRaw(facing.Y.RawValue, FlankDistance)));
                    if (toward.X.RawValue != 0 || toward.Y.RawValue != 0) facing = toward.Normalized;
                }
                ai->OverrideDestination = landing;
                ai->OverrideOrientation = facing;
                if (frame.IsVerified) order = new BlinkOrder { Actor = actor.Raw, Request = request, Point = landing, Facing = facing };
                if (_blinkLogs < MaxLogs && frame.IsVerified)
                    Report(ref _blinkLogs, frame, $"BLINK {(shield ? "SS" : "GS")} request={request} relay={relay} floor={found}");
            }
            catch (Exception ex)
            {
                Report(ref _blinkLogs, frame, "BLINK placement unavailable " + ex.Message);
            }
        }

        private static unsafe bool SameOrder(AiControllerComponent* ai, BlinkOrder order) =>
            ai->OverrideDestination.X.RawValue == order.Point.X.RawValue &&
            ai->OverrideDestination.Y.RawValue == order.Point.Y.RawValue &&
            ai->OverrideDestination.Z.RawValue == order.Point.Z.RawValue &&
            ai->OverrideOrientation.X.RawValue == order.Facing.X.RawValue &&
            ai->OverrideOrientation.Y.RawValue == order.Facing.Y.RawValue;

        private static long MulRaw(long a, long b) => (a * b + 32768) >> 16;

        private static bool CanPlaceRelay(Frame frame, EntityRef attacker)
        {
            if (!frame.TryGet<TransformComponent>(attacker, out var actor)) return false;
            var front = actor.Forward;
            if (front.X.RawValue == 0 && front.Z.RawValue == 0) return false;
            var goal = actor.Position;
            goal.X = FP.FromRaw(goal.X.RawValue + MulRaw(front.X.RawValue, RelayOffsetRaw));
            goal.Z = FP.FromRaw(goal.Z.RawValue + MulRaw(front.Z.RawValue, RelayOffsetRaw));
            var toward = new FPVector2(FP.FromRaw(-front.X.RawValue), FP.FromRaw(-front.Z.RawValue));
            return TryBlinkLanding(frame, goal, toward, relay: true, out _);
        }

        private static bool TryBlinkLanding(Frame frame, FPVector3 desired, FPVector2 facing, bool relay, out FPVector3 landing)
        {
            landing = default;
            if (!InArena(desired)) return false;
            // The native flank is first. Then step up to two metres toward the
            // aim point, and finally toward the arena centre. The catch cannot
            // move sideways or collapse onto the outgoing throw.
            var dir = facing;
            for (int i = 0; i <= (relay ? 2 : 8); ++i)
            {
                if (i == 5)
                {
                    var inward = new FPVector2(FP.FromRaw(ArenaCenterXRaw - desired.X.RawValue),
                        FP.FromRaw(ArenaCenterZRaw - desired.Z.RawValue));
                    if (inward.X.RawValue == 0 && inward.Y.RawValue == 0) break;
                    dir = inward.Normalized;
                }
                long correction = (i > 4 ? i - 4 : i) * (SimulationSecondRaw / 2);
                var candidate = desired;
                candidate.X = FP.FromRaw(candidate.X.RawValue + MulRaw(dir.X.RawValue, correction));
                candidate.Z = FP.FromRaw(candidate.Z.RawValue + MulRaw(dir.Y.RawValue, correction));
                if (!TryGroundedPoint(frame, candidate, out var point)) continue;
                if (relay)
                {
                    // Include the nav projection in the final displacement. At the
                    // far end of the handoff window, even a short sideways slide
                    // can put a stationary player outside the catch cone.
                    long x = point.X.RawValue - desired.X.RawValue;
                    long z = point.Z.RawValue - desired.Z.RawValue;
                    long along = MulRaw(x, facing.X.RawValue) + MulRaw(z, facing.Y.RawValue);
                    long lateral = MulRaw(x, facing.Y.RawValue) - MulRaw(z, facing.X.RawValue);
                    const long margin = SimulationSecondRaw / 20;
                    if (along < -margin || along > SimulationSecondRaw + 4 || Math.Abs(lateral) > margin) continue;
                }
                landing = point;
                return true;
            }
            return false;
        }

        private static bool InArena(FPVector3 p)
        {
            long x = p.X.RawValue - ArenaCenterXRaw, z = p.Z.RawValue - ArenaCenterZRaw;
            return x >= -ArenaRadiusRaw && x <= ArenaRadiusRaw && z >= -ArenaRadiusRaw && z <= ArenaRadiusRaw &&
                x * x + z * z <= ArenaRadiusRaw * ArenaRadiusRaw;
        }

        private static bool TryGroundedPoint(Frame frame, FPVector3 candidate, out FPVector3 landing)
        {
            landing = default;
            var probe = candidate;
            probe.Y = FP.FromRaw(ArenaCenterYRaw + SimulationSecondRaw / 2);
            FPVector3 nav;
            try
            {
                if (!NavMeshAPI.TryGetNavMeshPosition(frame, probe, out nav,
                        new Il2CppSystem.Nullable<FP>(FP.FromRaw(NavTolerance)))) return false;
            }
            catch (Exception)
            {
                // The measured inner octagon is entirely on the BossC floor.
                // Use it only if the navigation API itself is unavailable.
                if (!InsideMeasuredFloor(candidate)) return false;
                nav = probe;
            }
            long dx = nav.X.RawValue - probe.X.RawValue, dz = nav.Z.RawValue - probe.Z.RawValue;
            long dy = nav.Y.RawValue - probe.Y.RawValue;
            if (!InArena(nav) || dx < -NavTolerance || dx > NavTolerance || dz < -NavTolerance || dz > NavTolerance ||
                dy < -NavTolerance || dy > NavTolerance || dx * dx + dy * dy + dz * dz > NavTolerance * NavTolerance)
                return false;
            nav.Y = FP.FromRaw(ArenaCenterYRaw);
            return BossRoomGround.TrySnap(frame, nav, out landing) && InArena(landing) &&
                landing.Y.RawValue >= ArenaCenterYRaw - SimulationSecondRaw &&
                landing.Y.RawValue <= ArenaCenterYRaw + SimulationSecondRaw;
        }

        private static bool InsideMeasuredFloor(FPVector3 p)
        {
            const long m = SimulationSecondRaw;
            long x = p.X.RawValue - ArenaCenterXRaw, z = p.Z.RawValue - ArenaCenterZRaw;
            return x >= -9 * m && x <= 12 * m && z >= -18 * m && z <= 10 * m &&
                x + z >= -20 * m && x + z <= 14 * m && x - z >= -15 * m && x - z <= 24 * m;
        }

        // Retain the private arena zone for UpdateBossBattle.
        // When native UpdateKeepers just woke the pair (phase 1 -> 2), also re-enable their fight state
        // through BossBattleDirector.SetAvailableForFightStateOnEnemy so child DamageReceiver colliders
        // disabled during phase-1 unculling are turned back on.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void AfterUpdateKeepers(Frame __0, AiCoordinatorComponent* __1, int __state)
        {
            if (__state < 0 || !RouteActive || __1 == null) return;
            if (*(long*)((byte*)__1 + OffsetStaticData) != FourthKeepersPolicy.CoordinatorGuid) return;
            __1->ZoneGuid = FourthKeepersPolicy.CoordinatorZoneGuid;
            if (__0 != null && FourthKeepersPolicy.ShouldEnablePairFightState(__state, *(int*)((byte*)__1 + OffsetPhase)))
                HandlePhaseTwoWake(__0, __1);
            else if (__0 != null && __state == 2 && __1->Phase == 2)
            {
                var actors = (EntityRef*)((byte*)__1 + OffsetAgents);
                // The coordinator may have just started the shield director.
                // Resolve its first windup before it leaves this very tick.
                UpdateActiveGrabLock(__0, actors[1], shield: true);
                TrackBlinks(__0, actors[2], actors[1]);
            }
        }

        private static void EnsureBlinkPatched(Frame f)
        {
            var data = f.FindAsset<AssetObject>(new AssetGuid { Value = KeepersBlinkGuid })?.TryCast<AnimatedActionData>();
            var main = data?.TimelineData ?? throw new InvalidOperationException("Missing KeepersBlink timeline.");
            if (data.MovementAllowedDuringAction) throw new InvalidOperationException("Unknown KeepersBlink movement mode.");
            var timelines = new List<TimelineActionData> { main };
            var seen = new HashSet<IntPtr> { main.Pointer };
            var states = data.States;
            for (int i = 0; states != null && i < states.Count; i++)
            {
                var state = states[i];
                if (state != null && seen.Add(state.Pointer)) timelines.Add(state);
            }

            var originals = new List<TimelineActionData>();
            var createdLists = new HashSet<IntPtr>();
            foreach (var timeline in timelines)
            {
                var shape = ReadBlinkShape(timeline);
                if (shape == BlinkTimelineShape.Unknown) throw new InvalidOperationException("Unknown KeepersBlink timeline shape.");
                if (shape == BlinkTimelineShape.Original) originals.Add(timeline);
            }
            try
            {
                foreach (var timeline in originals)
                {
                    // Different timelines can share their section/region lists.
                    if (ReadBlinkShape(timeline) == BlinkTimelineShape.Patched) continue;
                    var region = new QuantumTeleportRegion
                    {
                        StartTime = FP.FromRaw(TeleportStart), WindowsStartTime = FP.FromRaw(TeleportStart),
                        EndTime = FP.FromRaw(TeleportEnd), WindowEndTime = FP.FromRaw(TeleportEnd),
                        AiSettings = new AiPointSearchParams
                        {
                            Source = (AiPointSearchSource)SearchSource, Mode = (AiPointSearchMode)SearchMode,
                            OrientToTarget = SearchOrient, MinDist = FP.FromRaw(SearchMin), MaxDist = FP.FromRaw(SearchMax),
                            MaxDistY = FP.FromRaw(SearchY), MaxDistFromTarget = FP.FromRaw(SearchMax),
                            MaxDistFromTargetY = FP.FromRaw(SearchY), AngleFromTargetFwd = FP.FromRaw(SearchAngle)
                        }
                    };
                    var section = new ActionSection2
                    {
                        Id = (QuantumActionSectionId)SectionId, Mask = unchecked((ActionType)SectionMask),
                        Start = FP.FromRaw(SectionStart), WindowsStartTime = FP.FromRaw(SectionStart),
                        End = FP.FromRaw(BlinkDuration), WindowEndTime = FP.FromRaw(BlinkDuration)
                    };
                    if (timeline.TeleportRegions == null)
                    {
                        createdLists.Add(timeline.Pointer);
                        timeline.TeleportRegions = new Il2CppSystem.Collections.Generic.List<QuantumTeleportRegion>();
                    }
                    if (timeline.TeleportRegions.Count == 0) timeline.TeleportRegions.Add(region);
                    if (timeline.Sections.Count == 2) timeline.Sections.Add(section);
                }
                foreach (var timeline in timelines)
                    if (ReadBlinkShape(timeline) != BlinkTimelineShape.Patched)
                        throw new InvalidOperationException("KeepersBlink readback mismatch.");
            }
            catch
            {
                // A write can throw before readback. Undo only regions/sections
                // added to timelines proven original during this attempt.
                foreach (var t in originals)
                {
                    if (t.Sections?.Count == 3 && (int)t.Sections[2].Id == SectionId) t.Sections.RemoveAt(2);
                    if (createdLists.Contains(t.Pointer)) t.TeleportRegions = null;
                    else if (t.TeleportRegions?.Count == 1) t.TeleportRegions.Clear();
                }
                throw;
            }
            TrialRepairLog.Write("[fourth-keepers] BLINK PATCH " + (originals.Count == 0 ? "already patched" : "applied") +
                ": teleport 0.40-0.45, section5 0.42-0.82, timelines=" + timelines.Count);
        }

        private static BlinkTimelineShape ReadBlinkShape(TimelineActionData timeline)
        {
            var sections = timeline.Sections;
            var ids = new int[sections?.Count ?? 0];
            bool sectionMatches = false, regionMatches = false;
            for (int i = 0; i < ids.Length; ++i)
            {
                var s = sections[i];
                ids[i] = s == null ? -1 : (int)s.Id;
                // Preserve both shipped windows,
                // including the inverted section 2. A newer authored variant
                // must not silently inherit our old section-5 timing.
                if (ids[i] == 2 || ids[i] == 7)
                {
                    long start = ids[i] == 2 ? SimulationSecondRaw : 0;
                    long end = ids[i] == 2 ? BlinkDuration : TeleportStart;
                    if ((int)s.Mask != SectionMask || s.Start.RawValue != start || s.WindowsStartTime.RawValue != start ||
                        s.End.RawValue != end || s.WindowEndTime.RawValue != end) return BlinkTimelineShape.Unknown;
                }
                if (ids[i] == SectionId)
                    sectionMatches = (int)s.Mask == SectionMask && s.Start.RawValue == SectionStart && s.WindowsStartTime.RawValue == SectionStart &&
                        s.End.RawValue == BlinkDuration && s.WindowEndTime.RawValue == BlinkDuration;
            }
            var regions = timeline.TeleportRegions;
            if (regions?.Count == 1 && regions[0] is QuantumTeleportRegion r)
            {
                var ai = r.AiSettings;
                regionMatches = r.StartTime.RawValue == TeleportStart && r.WindowsStartTime.RawValue == TeleportStart &&
                    r.EndTime.RawValue == TeleportEnd && r.WindowEndTime.RawValue == TeleportEnd &&
                    (int)ai.Source == SearchSource && (int)ai.Mode == SearchMode && ai.OrientToTarget == SearchOrient &&
                    ai.MinDist.RawValue == SearchMin && ai.MaxDist.RawValue == SearchMax && ai.MaxDistY.RawValue == SearchY &&
                    ai.MaxDistFromTarget.RawValue == SearchMax && ai.MaxDistFromTargetY.RawValue == SearchY && ai.AngleFromTargetFwd.RawValue == SearchAngle;
            }
            return BlinkShape(timeline.Duration.RawValue, ids, regions?.Count ?? 0, regionMatches, sectionMatches);
        }

    }
}
