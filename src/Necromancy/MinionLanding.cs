using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private const long FloorProjectionStartOffset = 1311; // The native floor helper raises its ray origin by 0.02 m.
        private static readonly List<(EntityRef Entity, FPVector3 Landing)> MinionLandingCorrections = new();
        private static bool _minionLandingFailed;

        private static unsafe string ApplyMinionLanding(Frame frame, EntityRef minion, FPVector3 source,
            FPVector3 nativeTarget, EventRaisedMinionTeleported raised, out FPVector3 landing)
        {
            landing = nativeTarget;
            if (_minionLandingFailed || frame == null || raised == null || SamePosition(source, nativeTarget)) return "native";
            try
            {
                // This writes the same simulation fields in predicted and verified frames of a local game.
                if (!Nrfw.FrameWriteGate.Allows(frame) || !EntityRefExtensions.Has<RaisedMinionComponent>(minion, frame))
                    return "native";
                var component = EntityRefExtensions.Get<RaisedMinionComponent>(minion, frame);
                var transform = GetSimTransform(frame, minion);
                if (component == null || transform == null || !SamePosition(transform->RawPosition, nativeTarget))
                    return "native";

                // Native RaisedMinionSystem writes RawPosition without marking the jump for interpolation.
                transform->SetHasDiscontinuousMovement();
                var ownerTransform = GetSimTransform(frame, component->Owner);
                if (ownerTransform == null) return "owner-unavailable";
                var owner = ownerTransform->RawPosition;
                if (!NecromancyPolicy.NeedsMinionLandingCorrection(nativeTarget.Y.RawValue, owner.Y.RawValue)) return "native-snap";

                if (!TryFindMinionLanding(frame, owner, nativeTarget, out var corrected)) return "owner-level-unavailable";

                // The event was just queued. Its particle destination and the simulation landing must agree.
                MinionLandingCorrections.Add((minion, corrected));
                raised.TargetPosition = corrected;
                transform->RawPosition = corrected;
                landing = corrected;
                return "owner-level";
            }
            catch (Exception e)
            {
                DisableMinionLanding(e);
                return "unavailable";
            }
        }

        private static bool TryFindMinionLanding(Frame frame, FPVector3 owner, FPVector3 nativeTarget, out FPVector3 corrected)
        {
            // The shipped floor query uses simulation collision geometry.
            // Start just above the owner's feet to keep a jumping or falling owner from anchoring a landing.
            var ownerProbe = owner;
            ownerProbe.Y.RawValue += NecromancyPolicy.MinionLandingOwnerFootTolerance;
            var ownerProbeDistance = new FP { RawValue = 2 * NecromancyPolicy.MinionLandingOwnerFootTolerance + FloorProjectionStartOffset };
            corrected = default;
            if (!Physics.TryProjectToFloor(frame, ownerProbe, ownerProbeDistance, out var floor) ||
                !NecromancyPolicy.IsOwnerOnMinionLandingFloor(owner.Y.RawValue, floor.Y.RawValue)) return false;

            var probe = nativeTarget;
            probe.Y.RawValue = floor.Y.RawValue + NecromancyPolicy.MinionLandingFloorBand;
            var probeDistance = new FP { RawValue = 2 * NecromancyPolicy.MinionLandingFloorBand + FloorProjectionStartOffset };
            if (TryProbeMinionLanding(frame, probe, probeDistance, floor.Y.RawValue, out corrected)) return true;

            // The native point can be over a ledge. Look to either side at the same distance from the owner.
            long dx = nativeTarget.X.RawValue - owner.X.RawValue, dz = nativeTarget.Z.RawValue - owner.Z.RawValue;
            if (dx == 0 && dz == 0) return false;
            probe.X.RawValue = owner.X.RawValue + dz;
            probe.Z.RawValue = owner.Z.RawValue - dx;
            if (TryProbeMinionLanding(frame, probe, probeDistance, floor.Y.RawValue, out corrected)) return true;
            probe.X.RawValue = owner.X.RawValue - dz;
            probe.Z.RawValue = owner.Z.RawValue + dx;
            return TryProbeMinionLanding(frame, probe, probeDistance, floor.Y.RawValue, out corrected);
        }

        private static bool TryProbeMinionLanding(Frame frame, FPVector3 probe, FP distance, long floorY, out FPVector3 landing) =>
            Physics.TryProjectToFloor(frame, probe, distance, out landing) &&
            NecromancyPolicy.IsMinionLandingOnOwnerLevel(landing.Y.RawValue, floorY);

        private static bool SamePosition(FPVector3 left, FPVector3 right) =>
            left.X.RawValue == right.X.RawValue && left.Y.RawValue == right.Y.RawValue && left.Z.RawValue == right.Z.RawValue;

        private static unsafe void FinishMinionLandings(Frame frame)
        {
            try
            {
                foreach (var (entity, landing) in MinionLandingCorrections)
                {
                    var transform = GetSimTransform(frame, entity);
                    if (transform == null || !SamePosition(transform->RawPosition, landing) ||
                        !EntityRefExtensions.Has<RaisedMinionComponent>(entity, frame)) continue;
                    var component = EntityRefExtensions.Get<RaisedMinionComponent>(entity, frame);
                    // The native stuck branch writes its original landing to LastCheckedPosition after raising the event.
                    if (component != null) component->LastCheckedPosition = landing;
                }
            }
            catch (Exception e) { DisableMinionLanding(e); }
            finally { MinionLandingCorrections.Clear(); }
        }

        private static void DisableMinionLanding(Exception error)
        {
            _minionLandingFailed = true;
            Write("minion landing UNAVAILABLE " + error.GetType().Name + ": " + error.Message);
        }
    }
}
