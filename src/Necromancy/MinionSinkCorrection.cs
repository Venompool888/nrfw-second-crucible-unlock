using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        // T-037 round 2: a raised minion more than 1 m below its owner, with no floor under its feet but a floor a little
        // above it, is inside the ground. Lift it onto that floor. The test reads only simulation state (positions and
        // the native floor query), so predicted and verified frames make the same decision; it is stateless, so a minion
        // that is pulled down again is lifted again on the next frame. Logging alone is limited by wall-clock samples.
        private static bool _sinkCorrectionEnabled = true;
        private static bool _sinkCorrectionFailed;
        private static int _sinkCorrectionLines;
        private static readonly Dictionary<ulong, long> SinkCorrectionSamples = new();

        private static unsafe void CorrectSunkMinions(Frame f)
        {
            if (!_sinkCorrectionEnabled || _sinkCorrectionFailed || !_enabled || f == null) return;
            try
            {
                // Same scope as the T-035 landing writes: a local game, where every frame runs this same code.
                if (f.Game?.IsOffline != true) return;
                foreach (var pair in f.GetComponentIterator<RaisedMinionComponent>())
                {
                    var minion = pair.Entity;
                    var comp = EntityRefExtensions.Get<RaisedMinionComponent>(minion, f);
                    if (comp == null) continue;
                    var transform = GetSimTransform(f, minion);
                    var ownerTransform = GetSimTransform(f, comp->Owner);
                    if (transform == null || ownerTransform == null) continue;
                    var pos = transform->RawPosition;
                    long dyRaw = ownerTransform->RawPosition.Y.RawValue - pos.Y.RawValue;
                    if (!NecromancyPolicy.IsSinkCorrectionCandidate(dyRaw, IsMinionGroundRising(minion.Raw))) continue;

                    // Ground right under the feet: normally a real lower floor (stairs, a slope, under a bridge).
                    // If the minion dropped >= 8 m straight down into a pit below the owner, rescue it back to ownerFloor.
                    var feet = pos;
                    feet.Y.RawValue += NecromancyPolicy.SinkFeetProbeStart;
                    if (Physics.TryProjectToFloor(f, feet, new FP { RawValue = NecromancyPolicy.SinkFeetProbeStart + 65536 }, out _))
                    {
                        var ownerPos = ownerTransform->RawPosition;
                        double horiz = NecromancyPolicy.HorizontalDistanceRaw(ownerPos.X.RawValue, ownerPos.Z.RawValue, pos.X.RawValue, pos.Z.RawValue);
                        if (NecromancyPolicy.IsDeepDropRescueCandidate(dyRaw, horiz) && TryFindOwnerFloor(f, ownerPos, out var ownerFloor))
                        {
                            long rescueRiseRaw = ownerFloor.Y.RawValue - pos.Y.RawValue;
                            transform->RawPosition = ownerFloor;
                            transform->SetHasDiscontinuousMovement();
                            comp->LastCheckedPosition = ownerFloor;
                            LogSinkCorrection(f, minion, comp, rescueRiseRaw, dyRaw, deepRescue: true);
                        }
                        continue;
                    }

                    // Probe down from no higher than 1 m above the owner, so a roof above both is never picked.
                    long start = NecromancyPolicy.SinkCorrectionProbeStart(dyRaw);
                    var probe = pos;
                    probe.Y.RawValue += start;
                    if (!Physics.TryProjectToFloor(f, probe, new FP { RawValue = start + FloorProjectionStartOffset }, out var floor)) continue;
                    long riseRaw = floor.Y.RawValue - pos.Y.RawValue;
                    if (!NecromancyPolicy.IsSinkCorrectionRise(riseRaw, dyRaw)) continue;

                    transform->RawPosition = floor;
                    transform->SetHasDiscontinuousMovement();
                    // The native stuck check measures movement from here; the lift is not the minion walking.
                    comp->LastCheckedPosition = floor;
                    LogSinkCorrection(f, minion, comp, riseRaw, dyRaw);
                }
            }
            catch (Exception e)
            {
                _sinkCorrectionFailed = true;
                Write("minion SINK correction disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static unsafe void LogSinkCorrection(Frame f, EntityRef minion, RaisedMinionComponent* comp, long riseRaw, long dyRaw, bool deepRescue = false)
        {
            if (!f.IsVerified || _sinkCorrectionLines >= SinkLineLimit) return;
            long now = f.TimeSinceStart.RawValue;
            if (SinkCorrectionSamples.TryGetValue(minion.Raw, out long last) && now - last < (1L << 16)) return;
            SinkCorrectionSamples[minion.Raw] = now;
            string verb = deepRescue ? "deep-rescue" : "lifted";
            Write(FormattableString.Invariant(
                $"minion SINK {verb} entity={NecromancyPolicy.EntityLabel(minion.Raw)} A=0x{comp->RaiseActionGuid.Value:X16} rise={riseRaw / 65536.0:0.##}m dyBefore={dyRaw / 65536.0:0.##}m IsFollowing={(comp->IsFollowing.Value != 0)}"));
            if (++_sinkCorrectionLines == SinkLineLimit)
                Write($"minion sink correction log reached {SinkLineLimit} lines; corrections continue without logging");
        }
    }
}
