using System.Collections.Generic;

namespace Arsenal
{
    internal enum BucklerRegistrationAction
    {
        // Static export did not run (template missing from the native EntityData slot): do not register.
        Fail,
        // Clone missing from the EntityData slot: call InstanceDataStorageSystem.Add(EntityData).
        Add,
        // Clone already registered for this storage (re-run of OnInit): only read it back.
        Reuse,
    }

    internal readonly struct RicochetCandidate
    {
        internal readonly ulong EntityRaw;
        internal readonly double X;
        internal readonly double Y;
        internal readonly double Z;

        internal RicochetCandidate(ulong entityRaw, double x, double y, double z)
        {
            EntityRaw = entityRaw;
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>
    /// Pure-managed decisions for the T-087 Round 3 buckler projectile registration (no interop types,
    /// covered by tests/ArsenalTests). The native facts behind them, public build 22928553:
    /// InitializeContentSystem.ExportRandomAssets exports only static QDB assets into
    /// InstanceDataStorageSystem; Storage.Add inserts with ThrowOnExisting; Resolve(EntityDataId)
    /// throws InstanceDataLookupException on a miss; EntityDataRef indices are 1-based.
    /// </summary>
    internal static class ArsenalBucklerPolicy
    {
        internal static BucklerRegistrationAction DecideRegistration(bool templateExported, bool cloneAlreadyPresent)
        {
            if (!templateExported) return BucklerRegistrationAction.Fail;
            return cloneAlreadyPresent ? BucklerRegistrationAction.Reuse : BucklerRegistrationAction.Add;
        }

        internal static bool IsValidStorageIndex(int oneBasedIndex, int count) =>
            oneBasedIndex >= 1 && oneBasedIndex <= count;

        // GetProjectileData guard: substitute the shipped template only when the clone is not usable.
        internal static bool NeedsFallback(bool storageReady, bool nativeResultPresent) =>
            !storageReady || !nativeResultPresent;

        internal static string ReadinessLabel(bool ready) => ready ? "SIM READY" : "DEGRADED";

        /// <summary>
        /// Computes smooth boomerang velocity across outbound deceleration, lateral U-turn arc,
        /// and accelerating homing return. Pure managed so both Quantum sim and unit tests share
        /// identical deterministic kinematics.
        /// </summary>
        internal static void ComputeBoomerangVelocity(
            double stateTimeSec,
            bool returning,
            double turnTimeSec,
            double curX, double curY, double curZ,
            double targetX, double targetY, double targetZ,
            double dirX, double dirZ,
            double catchRadius,
            out double vx, out double vy, out double vz,
            out bool shouldCatch)
        {
            shouldCatch = false;
            double dx = targetX - curX;
            double dy = targetY - curY;
            double dz = targetZ - curZ;
            double distSq = dx * dx + dy * dy + dz * dz;

            if (returning && (distSq <= catchRadius * catchRadius || distSq <= 1e-6))
            {
                vx = vy = vz = 0.0;
                shouldCatch = true;
                return;
            }

            // Normalize fallback outbound axis if caller didn't capture launch velocity.
            double dirLen = System.Math.Sqrt(dirX * dirX + dirZ * dirZ);
            if (dirLen < 1e-4)
            {
                double hDist = System.Math.Sqrt(dx * dx + dz * dz);
                if (hDist > 1e-4) { dirX = -dx / hDist; dirZ = -dz / hDist; }
                else { dirX = 0.0; dirZ = 1.0; }
            }
            else
            {
                dirX /= dirLen;
                dirZ /= dirLen;
            }

            // Right-hand perpendicular vector in XZ plane for smooth U-turn arc.
            double perpX = dirZ;
            double perpZ = -dirX;

            double turnStart = System.Math.Min(ArsenalBucklerCatalog.BoomerangTurnStartSeconds, turnTimeSec);
            double turnEnd = turnTimeSec + 0.14;
            if (turnEnd < ArsenalBucklerCatalog.BoomerangTurnEndSeconds && turnTimeSec >= ArsenalBucklerCatalog.BoomerangOutboundSeconds - 0.01)
                turnEnd = ArsenalBucklerCatalog.BoomerangTurnEndSeconds;

            if (!returning && stateTimeSec < turnStart)
            {
                // Phase 1: Outbound ease-out deceleration (19.0 -> 5.5 m/s).
                double u = turnStart > 1e-4 ? System.Math.Clamp(stateTimeSec / turnStart, 0.0, 1.0) : 1.0;
                double speed = ArsenalBucklerCatalog.BoomerangOutboundStartSpeed -
                    (ArsenalBucklerCatalog.BoomerangOutboundStartSpeed - ArsenalBucklerCatalog.BoomerangOutboundEndSpeed) * (u * u);
                vx = dirX * speed;
                vy = 0.0;
                vz = dirZ * speed;
                return;
            }

            double dist = System.Math.Sqrt(System.Math.Max(distSq, 1e-6));
            double toTargetX = dx / dist;
            double toTargetY = dy / dist;
            double toTargetZ = dz / dist;

            if (stateTimeSec < turnEnd)
            {
                // Phase 2: Smooth lateral U-turn arc blending from decelerating outbound into return homing.
                double span = System.Math.Max(0.05, turnEnd - turnStart);
                double v = System.Math.Clamp((stateTimeSec - turnStart) / span, 0.0, 1.0);
                double lateral = ArsenalBucklerCatalog.BoomerangLateralArcSpeed * System.Math.Sin(System.Math.PI * v);
                if (!returning)
                {
                    double fwd = ArsenalBucklerCatalog.BoomerangOutboundEndSpeed * (1.0 - v);
                    vx = dirX * fwd + perpX * lateral;
                    vy = 0.0;
                    vz = dirZ * fwd + perpZ * lateral;
                }
                else
                {
                    double retBlend = System.Math.Clamp((stateTimeSec - turnTimeSec) / System.Math.Max(0.05, turnEnd - turnTimeSec), 0.0, 1.0);
                    double retSpeed = ArsenalBucklerCatalog.BoomerangReturnStartSpeed * retBlend;
                    vx = toTargetX * retSpeed + perpX * lateral;
                    vy = toTargetY * retSpeed;
                    vz = toTargetZ * retSpeed + perpZ * lateral;
                }
                return;
            }

            // Phase 3: Accelerating homing return (12.0 -> 24.0 m/s).
            double ramp = System.Math.Clamp((stateTimeSec - turnEnd) / 0.35, 0.0, 1.0);
            double finalSpeed = ArsenalBucklerCatalog.BoomerangReturnStartSpeed +
                (ArsenalBucklerCatalog.BoomerangReturnSpeed - ArsenalBucklerCatalog.BoomerangReturnStartSpeed) * ramp;
            vx = toTargetX * finalSpeed;
            vy = toTargetY * finalSpeed;
            vz = toTargetZ * finalSpeed;
        }

        internal static bool SelectInitialForwardTarget(
            double curX, double curY, double curZ,
            double dirX, double dirZ,
            double ownerX, double ownerZ,
            IReadOnlyList<RicochetCandidate> candidates,
            double searchRadius,
            double maxOwnerRadius,
            double minDot,
            out RicochetCandidate target)
        {
            target = default;
            if (candidates == null || candidates.Count == 0) return false;
            double dirLen = System.Math.Sqrt(dirX * dirX + dirZ * dirZ);
            if (dirLen < 1e-4) return false;
            double ndx = dirX / dirLen;
            double ndz = dirZ / dirLen;

            double maxSearchSq = searchRadius * searchRadius;
            double maxOwnerSq = maxOwnerRadius * maxOwnerRadius;
            double bestDistSq = double.MaxValue;
            bool found = false;

            for (int i = 0; i < candidates.Count; ++i)
            {
                var c = candidates[i];
                if (c.EntityRaw == 0) continue;

                double ox = c.X - ownerX;
                double oz = c.Z - ownerZ;
                if (ox * ox + oz * oz > maxOwnerSq) continue;

                double dx = c.X - curX;
                double dy = c.Y - curY;
                double dz = c.Z - curZ;
                double distSq = dx * dx + dy * dy + dz * dz;
                if (distSq > maxSearchSq || distSq > bestDistSq) continue;

                double hSq = dx * dx + dz * dz;
                if (hSq > 1e-6)
                {
                    double dot = (dx * ndx + dz * ndz) / System.Math.Sqrt(hSq);
                    if (dot < minDot) continue;
                }

                bestDistSq = distSq;
                target = c;
                found = true;
            }
            return found;
        }

        internal static bool FindImmediateContactCandidate(
            double curX, double curY, double curZ,
            double vx, double vz,
            IReadOnlyList<RicochetCandidate> candidates,
            double contactRadius,
            ulong excludeEntityRaw,
            out RicochetCandidate hit)
        {
            hit = default;
            if (candidates == null || candidates.Count == 0) return false;
            double maxSq = contactRadius * contactRadius;
            double bestSq = double.MaxValue;
            bool found = false;

            for (int i = 0; i < candidates.Count; ++i)
            {
                var c = candidates[i];
                if (c.EntityRaw == 0 || c.EntityRaw == excludeEntityRaw) continue;
                double dx = c.X - curX;
                double dy = c.Y - curY;
                double dz = c.Z - curZ;
                double dSq = dx * dx + dy * dy + dz * dz;
                // Only bounce after the projectile has swept past the target's center so native CheckHitsByRaycast hits first.
                if (dSq <= maxSq && (vx * dx + vz * dz) <= 0.0 && dSq < bestSq)
                {
                    bestSq = dSq;
                    hit = c;
                    found = true;
                }
            }
            return found;
        }

        internal static bool SelectNextRicochetTarget(
            double curX, double curY, double curZ,
            double ownerX, double ownerZ,
            ulong lastHitEntityRaw,
            ISet<ulong> hitEntities,
            IReadOnlyList<RicochetCandidate> candidates,
            double searchRadius,
            double maxOwnerRadius,
            out RicochetCandidate next)
        {
            next = default;
            if (candidates == null || candidates.Count == 0) return false;

            double maxSearchSq = searchRadius * searchRadius;
            double maxOwnerSq = maxOwnerRadius * maxOwnerRadius;

            bool foundFresh = false;
            double bestFreshSq = double.MaxValue;
            RicochetCandidate bestFresh = default;

            bool foundRepeat = false;
            double bestRepeatSq = double.MaxValue;
            RicochetCandidate bestRepeat = default;

            for (int i = 0; i < candidates.Count; ++i)
            {
                var c = candidates[i];
                if (c.EntityRaw == 0 || c.EntityRaw == lastHitEntityRaw) continue;

                double ox = c.X - ownerX;
                double oz = c.Z - ownerZ;
                if (ox * ox + oz * oz > maxOwnerSq) continue;

                double dx = c.X - curX;
                double dy = c.Y - curY;
                double dz = c.Z - curZ;
                double distSq = dx * dx + dy * dy + dz * dz;
                if (distSq > maxSearchSq) continue;

                bool alreadyHit = hitEntities != null && hitEntities.Contains(c.EntityRaw);
                if (!alreadyHit)
                {
                    if (distSq < bestFreshSq)
                    {
                        bestFreshSq = distSq;
                        bestFresh = c;
                        foundFresh = true;
                    }
                }
                else if (distSq < bestRepeatSq)
                {
                    bestRepeatSq = distSq;
                    bestRepeat = c;
                    foundRepeat = true;
                }
            }

            if (foundFresh)
            {
                next = bestFresh;
                return true;
            }
            if (foundRepeat)
            {
                next = bestRepeat;
                return true;
            }
            return false;
        }

        internal static bool HasPassedThroughTarget(
            double curX, double curY, double curZ,
            double vx, double vy, double vz,
            double tgtX, double tgtY, double tgtZ,
            double elapsedLegSec,
            bool enteredProximity,
            double coreRadius,
            double passRadius,
            double minLegSec,
            out bool nowInProximity)
        {
            double dx = tgtX - curX;
            double dy = tgtY - curY;
            double dz = tgtZ - curZ;
            double distSq = dx * dx + dy * dy + dz * dz;

            nowInProximity = enteredProximity || distSq <= passRadius * passRadius;
            if (elapsedLegSec < minLegSec || !nowInProximity) return false;
            if (distSq <= coreRadius * coreRadius) return true;
            // Require horizontal crossing (vx*dx + vz*dz <= 0) so native CheckHitsByRaycast sweeps through before redirect.
            return (vx * dx + vz * dz) <= 0.0;
        }

        internal static void ComputeDynamicRicochetStrike(
            int bounceIndex,
            double legDistanceMeters,
            double legDurationSec,
            double speedMps,
            out double damageCompoundingMod,
            out double basePoiseOffset)
        {
            int b = System.Math.Max(0, bounceIndex);
            double bounceDecay = 1.0 / (1.0 + b * 0.16);
            double clampedDur = System.Math.Clamp(legDurationSec, 0.10, 0.70);
            double freqBonus = b > 0 ? 1.0 + System.Math.Clamp(((1.0 / clampedDur) - 1.5) * 0.08, 0.0, 0.40) : 1.0;
            double distFactor = System.Math.Clamp(1.0 / (1.0 + System.Math.Max(0.0, legDistanceMeters - 4.0) * 0.06), 0.55, 1.0);
            double speedFactor = System.Math.Clamp(speedMps / 24.0, 0.85, 1.25);

            double scale = System.Math.Clamp(
                ArsenalBucklerCatalog.RicochetBaseDamageScale * bounceDecay * freqBonus * distFactor * speedFactor,
                0.18, 0.90);
            damageCompoundingMod = scale - 1.0;
            basePoiseOffset = System.Math.Clamp(
                ArsenalBucklerCatalog.RicochetBasePoiseOffset * freqBonus * distFactor * (1.0 / (1.0 + b * 0.10)),
                6.0, 20.0);
        }

        internal static void ComputeHomingVelocity(
            double curX, double curY, double curZ,
            double tgtX, double tgtY, double tgtZ,
            double speed,
            out double vx, out double vy, out double vz)
        {
            double dx = tgtX - curX;
            double dy = tgtY - curY;
            double dz = tgtZ - curZ;
            double dist = System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist <= 1e-5)
            {
                vx = vy = vz = 0.0;
                return;
            }
            double scale = speed / dist;
            vx = dx * scale;
            vy = dy * scale;
            vz = dz * scale;
        }
    }
}
