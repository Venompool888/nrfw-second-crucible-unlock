using System;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleUnlock
{
    // Both room placement and blink arrivals refer to a nominal plane below
    // parts of the arena floor. Preserve the two overlapping downward probes.
    internal static class BossRoomGround
    {
        internal static bool TrySnap(Frame frame, FPVector3 desired, out FPVector3 snapped)
        {
            long yRaw = desired.Y.RawValue;
            var highProbe = new FPVector3 { X = desired.X, Y = FP.FromRaw(yRaw + BossRoomEncounterPolicy.GroundSnapHighLiftRaw), Z = desired.Z };
            FPVector3 highSnapped = highProbe;
            try { highSnapped = SpawningAPI.SnapPositionToGround(frame, highProbe); }
            catch (Exception) { }
            var lowProbe = new FPVector3 { X = desired.X, Y = FP.FromRaw(yRaw + BossRoomEncounterPolicy.GroundSnapLowLiftRaw), Z = desired.Z };
            FPVector3 lowSnapped = lowProbe;
            if (highSnapped.Y.RawValue >= highProbe.Y.RawValue)
            {
                try { lowSnapped = SpawningAPI.SnapPositionToGround(frame, lowProbe); }
                catch (Exception) { }
            }
            int stage = BossRoomEncounterPolicy.SelectGroundSnapStage(
                highProbe.Y.RawValue, highSnapped.Y.RawValue, lowProbe.Y.RawValue, lowSnapped.Y.RawValue);
            snapped = stage == 1 ? highSnapped : (stage == 2 ? lowSnapped : desired);
            return stage != 0;
        }
    }
}
