using System;
using System.Collections.Generic;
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

        private static void EnsureBlinkPatched(Frame f)
        {
            var data = f.FindAsset<AssetObject>(new AssetGuid { Value = KeepersBlinkGuid })?.TryCast<AnimatedActionData>();
            var main = data?.TimelineData ?? throw new InvalidOperationException("Missing KeepersBlink timeline.");
            var timelines = new List<TimelineActionData> { main };
            var seen = new HashSet<IntPtr> { main.Pointer };
            var states = data.States;
            for (int i = 0; states != null && i < states.Count; i++)
            {
                var state = states[i];
                if (state != null && seen.Add(state.Pointer)) timelines.Add(state);
            }

            var originals = new List<TimelineActionData>();
            foreach (var timeline in timelines)
            {
                var shape = ReadBlinkShape(timeline);
                if (shape == BlinkTimelineShape.Unknown) throw new InvalidOperationException("Unknown KeepersBlink timeline shape.");
                if (shape == BlinkTimelineShape.Original) originals.Add(timeline);
            }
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
                timeline.TeleportRegions ??= new Il2CppSystem.Collections.Generic.List<QuantumTeleportRegion>();
                if (timeline.TeleportRegions.Count == 0) timeline.TeleportRegions.Add(region);
                if (timeline.Sections.Count == 2) timeline.Sections.Add(section);
            }
            foreach (var timeline in timelines)
            {
                if (ReadBlinkShape(timeline) == BlinkTimelineShape.Patched) continue;
                // Never leave a half patch (a teleport without the follow-up section, or the reverse):
                // put back the original two sections and no teleport region, then report.
                foreach (var t in originals)
                {
                    while (t.Sections != null && t.Sections.Count > 2) t.Sections.RemoveAt(t.Sections.Count - 1);
                    t.TeleportRegions?.Clear();
                }
                throw new InvalidOperationException("KeepersBlink readback mismatch; original timeline restored.");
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

        private static unsafe void TryGreatSwordGrab(Frame frame, EntityRef gs)
        {
            if (_grabFaults >= 3) return;
            try
            {
                long now = frame.TimeSinceStart.RawValue;
                if (_phaseTwoStart < 0) _phaseTwoStart = now;
                if (!GrabClocksReady(now, _phaseTwoStart, _lastGrab)) return;
                if (BuildupAPI.IsFrozen(frame, gs) || !HasActionComponent(frame, gs) || ActionGuid(frame, gs) != 0) return;
                var controller = (AiControllerComponent*)FindKeeperController(frame, gs);
                if (controller == null) return;
                var target = controller->AttackTargetRef;
                if (!IsAlive(frame, target) || !frame.IsPlayerControlled(target) ||
                    !frame.TryGet<TransformComponent>(gs, out var attacker) || !frame.TryGet<TransformComponent>(target, out var victim)) return;
                var delta = victim.Position - attacker.Position;
                var forward = attacker.Forward;
                var direction = new FPVector2(delta.X, delta.Z);
                var facing = new FPVector2(forward.X, forward.Z);
                long dx = delta.X.RawValue, dz = delta.Z.RawValue;
                if (!CanStartGrab(dx * dx + dz * dz, delta.Y.RawValue, FPVector2.Dot(direction.Normalized, facing.Normalized).RawValue,
                    now, _phaseTwoStart, _lastGrab)) return;
                // Not while the player is already held (for example by the sword-shield relay grab).
                long victimAction = ActionGuid(frame, target);
                if (victimAction != 0 && frame.FindAsset<AssetObject>(new AssetGuid { Value = victimAction })?.TryCast<PairedActionDummyActionData>() != null) return;

                var grab = new AssetRefPairedActionData { Id = new AssetGuid { Value = GreatSwordGrabGuid } };
                var director = frame.GetSystem<PairedActionSystem>().ExecuteAction(frame, grab, gs, target, default);
                if (director.Raw == 0)
                {
                    // A refusal (victim busy, dodging, ...) is not a fault: try again shortly.
                    _lastGrab = now - GrabCooldownRaw + GrabRejectRetryRaw;
                    Report(ref _grabLogs, frame, "GS GRAB refused by the paired-action system; retry in 2 s");
                    return;
                }
                _lastGrab = now;
                _grabFaults = 0;
                Report(ref _grabLogs, frame, $"GS GRAB started gs={gs.Raw} victim={target.Raw}");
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
