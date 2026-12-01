using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        // T-037 round 1 (read-only): a raised False Ones greatsword kept its simulated position about 2 m below its owner
        // while the other minions stood at owner height. For every raised minion that is more than SinkMinDy below its
        // owner, once a second: floor probes above and at the minion (Physics.TryProjectToFloor, the native floor helper
        // T-035 already calls) and the NavMeshTracker positions. A floor hit above the minion means it is under a
        // walkable surface (inside the ground); a hit at its feet with none above means it stands on a real lower floor.
        private const long SinkMinDy = 65536;            // 1.0 m below the owner
        private const long SinkHeadProbe = 3 * 65536;    // probe from 3 m above the minion down to its feet
        private const long SinkFeetProbe = 19661;        // 0.3 m above the feet, 1.0 m down
        private const int SinkLineLimit = 400;
        private static int _sinkLines;
        private static bool _sinkFailed;
        private static readonly Dictionary<ulong, long> SinkSamples = new();

        private static unsafe void LogMinionSink(Frame f)
        {
            if (!_followDiagnosticsEnabled || _sinkFailed || _sinkLines >= SinkLineLimit) return;
            try
            {
                if (!_enabled || f == null || !f.IsVerified) return;
                long now = f.TimeSinceStart.RawValue;
                foreach (var pair in f.GetComponentIterator<RaisedMinionComponent>())
                {
                    var minion = pair.Entity;
                    if (SinkSamples.TryGetValue(minion.Raw, out long last) && now - last < (1L << 16)) continue;
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                    if (comp == null) continue;
                    var minionTransform = GetSimTransform(f, minion);
                    var ownerTransform = GetSimTransform(f, comp->Owner);
                    if (minionTransform == null || ownerTransform == null) continue;
                    var pos = minionTransform->RawPosition;
                    var owner = ownerTransform->RawPosition;
                    long dyRaw = owner.Y.RawValue - pos.Y.RawValue;
                    if (dyRaw <= SinkMinDy) continue;
                    SinkSamples[minion.Raw] = now;

                    string above = ProbeFloor(f, pos, SinkHeadProbe, SinkHeadProbe + FloorProbeSlack);
                    string feet = ProbeFloor(f, pos, SinkFeetProbe, SinkFeetProbe + 65536);
                    string ownerFeet = ProbeFloor(f, owner, SinkFeetProbe, SinkFeetProbe + 65536);
                    double horiz = Math.Sqrt(Sq(owner.X.RawValue - pos.X.RawValue) + Sq(owner.Z.RawValue - pos.Z.RawValue));
                    Write(FormattableString.Invariant(
                        $"minion SINK entity={NecromancyPolicy.EntityLabel(minion.Raw)} A=0x{comp->RaiseActionGuid.Value:X16} dy={dyRaw / 65536.0:0.##}m horiz={horiz:0.##}m floorAbove={above} floorFeet={feet} ownerFloor={ownerFeet} {TrackerSummary(f, minion, pos)} IsFollowing={(comp->IsFollowing.Value != 0)}"));
                    if (++_sinkLines == SinkLineLimit)
                    {
                        Write($"minion sink diagnostics reached {SinkLineLimit} lines; stopped for this session");
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                _sinkFailed = true;
                Write("minion sink diagnostics disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private const long FloorProbeSlack = 1311; // the native floor helper raises its ray origin by 0.02 m (T-035)

        private static double Sq(long raw) { double m = raw / 65536.0; return m * m; }

        // Floor hit height relative to the probed position ("+1.97" = 1.97 m above it), or "none".
        private static string ProbeFloor(Frame f, FPVector3 at, long startAbove, long distance)
        {
            var probe = at;
            probe.Y.RawValue += startAbove;
            if (!Physics.TryProjectToFloor(f, probe, new FP { RawValue = distance }, out var hit)) return "none";
            return ((hit.Y.RawValue - at.Y.RawValue) / 65536.0).ToString("+0.##;-0.##;0", System.Globalization.CultureInfo.InvariantCulture);
        }

        // NavMeshTracker state plus its first / last on-navmesh heights relative to the minion (index path as T-016).
        private static unsafe string TrackerSummary(Frame f, EntityRef minion, FPVector3 pos)
        {
            if (_bossNavFailed) return "tracker=?";
            if (_trackerComponentIndex < 0 && !ResolveNavComponentIndices(f, minion)) return "tracker=?";
            if (!f.Has(minion, _trackerComponentIndex)) return "tracker=none";
            var t = (NavMeshTrackerComponent*)f.GetPointer(minion, _trackerComponentIndex);
            if (t == null) return "tracker=none";
            return FormattableString.Invariant(
                $"trackerState={(int)t->State} navFirstDy={(t->FirstPosOnNavmesh.Y.RawValue - pos.Y.RawValue) / 65536.0:+0.##;-0.##;0} navLastDy={(t->LastPosOnNavmesh.Y.RawValue - pos.Y.RawValue) / 65536.0:+0.##;-0.##;0}");
        }
    }
}
