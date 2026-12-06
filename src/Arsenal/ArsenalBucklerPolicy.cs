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
        internal readonly double CurrentHp;
        internal readonly double MaxHp;

        internal RicochetCandidate(ulong entityRaw, double x, double y, double z, double currentHp = 0.0, double maxHp = 0.0)
        {
            EntityRaw = entityRaw;
            X = x;
            Y = y;
            Z = z;
            CurrentHp = currentHp;
            MaxHp = maxHp;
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

        internal static double ComputeOutboundSpeed(double travelDistanceMeters, double stateTimeSec, double turnStartSec)
        {
            double dNorm = System.Math.Clamp(travelDistanceMeters / ArsenalBucklerCatalog.BoomerangOutboundDecayMeters, 0.0, 1.0);
            double tNorm = turnStartSec > 1e-4 ? System.Math.Clamp(stateTimeSec / turnStartSec, 0.0, 1.0) : 1.0;
            double decay = System.Math.Max(dNorm, tNorm * tNorm);
            return ArsenalBucklerCatalog.BoomerangOutboundStartSpeed -
                (ArsenalBucklerCatalog.BoomerangOutboundStartSpeed - ArsenalBucklerCatalog.BoomerangOutboundEndSpeed) * System.Math.Pow(decay, 0.85);
        }

        internal static double ComputeRicochetSpeed(int bounceIndex, double legDistanceMeters)
        {
            int b = System.Math.Max(0, bounceIndex);
            double raw = ArsenalBucklerCatalog.RicochetSpeed
                - b * ArsenalBucklerCatalog.RicochetBounceSpeedStep
                - System.Math.Max(0.0, legDistanceMeters - 3.5) * ArsenalBucklerCatalog.RicochetDistanceSpeedDrag;
            return System.Math.Clamp(raw, ArsenalBucklerCatalog.RicochetMinSpeed, ArsenalBucklerCatalog.RicochetSpeed);
        }

        internal static double ComputeDistanceDamageFactor(double distanceMeters, int bounceIndex)
        {
            double excess = System.Math.Max(0.0, distanceMeters - ArsenalBucklerCatalog.RicochetDistanceFalloffStart);
            if (bounceIndex <= 0)
                return System.Math.Clamp(1.0 / (1.0 + excess * ArsenalBucklerCatalog.RicochetInitialDistanceSlope), 0.50, 1.0);
            return System.Math.Clamp(1.0 / (1.0 + excess * ArsenalBucklerCatalog.RicochetHopDistanceSlope), 0.65, 1.0);
        }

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
                // Phase 1: High-velocity outbound with combined distance & time deceleration.
                double travelDist = System.Math.Sqrt(dx * dx + dz * dz);
                double speed = ComputeOutboundSpeed(travelDist, stateTimeSec, turnStart);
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

            // Phase 3: Accelerating homing return.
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
                if (distSq > maxSearchSq) continue;
                if (found && distSq > bestDistSq + 1e-9) continue;
                if (found && System.Math.Abs(distSq - bestDistSq) <= 1e-9 && c.EntityRaw >= target.EntityRaw) continue;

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
                if (dSq <= maxSq && (vx * dx + vz * dz) <= 0.0 &&
                    (!found || dSq < bestSq - 1e-9 || (System.Math.Abs(dSq - bestSq) <= 1e-9 && c.EntityRaw < hit.EntityRaw)))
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
            out RicochetCandidate next,
            IReadOnlyDictionary<ulong, int> hitCounts = null,
            int maxHitsPerEntity = ArsenalBucklerCatalog.RicochetMaxHitsPerEntity,
            double heroMaxHp = 0.0)
        {
            next = default;
            if (candidates == null || candidates.Count == 0) return false;

            double maxSearchSq = searchRadius * searchRadius;
            double maxOwnerSq = maxOwnerRadius * maxOwnerRadius;

            bool foundFresh = false;
            double bestFreshSq = double.MaxValue;
            RicochetCandidate bestFresh = default;

            bool foundWoundedRepeat = false;
            double bestWoundedRatio = double.MaxValue;
            double bestWoundedDistSq = double.MaxValue;
            RicochetCandidate bestWoundedRepeat = default;

            bool foundOtherRepeat = false;
            double bestOtherRepeatSq = double.MaxValue;
            RicochetCandidate bestOtherRepeat = default;

            for (int i = 0; i < candidates.Count; ++i)
            {
                var c = candidates[i];
                if (c.EntityRaw == 0 || c.EntityRaw == lastHitEntityRaw) continue;

                int hits = 0;
                if (hitCounts != null && hitCounts.TryGetValue(c.EntityRaw, out int hc))
                    hits = hc;
                else if (hitEntities != null && hitEntities.Contains(c.EntityRaw))
                    hits = 1;

                if (hits >= maxHitsPerEntity) continue;

                double ox = c.X - ownerX;
                double oz = c.Z - ownerZ;
                if (ox * ox + oz * oz > maxOwnerSq) continue;

                double dx = c.X - curX;
                double dy = c.Y - curY;
                double dz = c.Z - curZ;
                double distSq = dx * dx + dy * dy + dz * dz;
                if (distSq > maxSearchSq) continue;

                if (hits == 0)
                {
                    if (!foundFresh || distSq < bestFreshSq - 1e-9 ||
                        (System.Math.Abs(distSq - bestFreshSq) <= 1e-9 && c.EntityRaw < bestFresh.EntityRaw))
                    {
                        bestFreshSq = distSq;
                        bestFresh = c;
                        foundFresh = true;
                    }
                    continue;
                }

                bool hasHp = c.MaxHp > 0.0;
                double sizeRatio = (hasHp && heroMaxHp > 0.0) ? (c.MaxHp / System.Math.Max(heroMaxHp, 100.0)) : 1.0;
                double hpRatio = hasHp ? System.Math.Clamp(c.CurrentHp / c.MaxHp, 0.0, 1.0) : 1.0;
                if (hasHp && sizeRatio < 2.2 && hpRatio <= 0.65)
                {
                    if (!foundWoundedRepeat ||
                        hpRatio < bestWoundedRatio - 0.02 ||
                        (System.Math.Abs(hpRatio - bestWoundedRatio) <= 0.02 &&
                         (distSq < bestWoundedDistSq - 1e-9 ||
                          (System.Math.Abs(distSq - bestWoundedDistSq) <= 1e-9 && c.EntityRaw < bestWoundedRepeat.EntityRaw))))
                    {
                        bestWoundedRatio = hpRatio;
                        bestWoundedDistSq = distSq;
                        bestWoundedRepeat = c;
                        foundWoundedRepeat = true;
                    }
                }
                else if (!foundOtherRepeat || distSq < bestOtherRepeatSq - 1e-9 ||
                         (System.Math.Abs(distSq - bestOtherRepeatSq) <= 1e-9 && c.EntityRaw < bestOtherRepeat.EntityRaw))
                {
                    bestOtherRepeatSq = distSq;
                    bestOtherRepeat = c;
                    foundOtherRepeat = true;
                }
            }

            if (foundFresh)
            {
                next = bestFresh;
                return true;
            }
            if (foundWoundedRepeat)
            {
                next = bestWoundedRepeat;
                return true;
            }
            if (foundOtherRepeat)
            {
                next = bestOtherRepeat;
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
            out bool nowInProximity,
            double elapsedInProximitySec = 0.0)
        {
            double dx = tgtX - curX;
            double dy = tgtY - curY;
            double dz = tgtZ - curZ;
            double distSq = dx * dx + dy * dy + dz * dz;

            nowInProximity = enteredProximity || distSq <= passRadius * passRadius;
            if (elapsedLegSec < minLegSec || !nowInProximity) return false;

            // Never redirect before crossing target center in XZ so native CheckHitsByRaycast sweeps through first.
            double dot = vx * dx + vz * dz;
            if (dot > 0.0) return false;

            double hSpeedSq = vx * vx + vz * vz;
            double pastAlong = hSpeedSq > 1e-6 ? (-dot / System.Math.Sqrt(hSpeedSq)) : 0.0;
            if (pastAlong >= ArsenalBucklerCatalog.RicochetPassAlongMeters) return true;
            if (distSq <= coreRadius * coreRadius) return true;
            return elapsedInProximitySec >= ArsenalBucklerCatalog.RicochetProximityStaleSeconds;
        }

        internal static void ComputeHpAwareRicochetStrike(
            int bounceIndex,
            int targetUniqueOrder,
            int targetHitCount,
            double targetCurrentHp,
            double targetMaxHp,
            double heroMaxHp,
            int packSize,
            bool isReturnLeg,
            out double damageCompoundingMod,
            out double basePoiseOffset)
        {
            ComputeHpAwareRicochetStrike(
                bounceIndex, targetUniqueOrder, targetHitCount,
                targetCurrentHp, targetMaxHp, heroMaxHp, packSize, isReturnLeg,
                3.0, out damageCompoundingMod, out basePoiseOffset);
        }

        internal static void ComputeHpAwareRicochetStrike(
            int bounceIndex,
            int targetUniqueOrder,
            int targetHitCount,
            double targetCurrentHp,
            double targetMaxHp,
            double heroMaxHp,
            int packSize,
            bool isReturnLeg,
            double hitDistanceMeters,
            out double damageCompoundingMod,
            out double basePoiseOffset)
        {
            double bounceDecay = System.Math.Max(ArsenalBucklerCatalog.RicochetBounceDecayFloor, System.Math.Pow(ArsenalBucklerCatalog.RicochetBounceDecayBase, System.Math.Max(0, bounceIndex)));
            double distFactor = ComputeDistanceDamageFactor(hitDistanceMeters, bounceIndex);

            double scale;
            if (targetMaxHp > 0.0)
            {
                double denom = heroMaxHp > 0.0 ? System.Math.Max(heroMaxHp, 100.0) : 100.0;
                double sizeRatio = heroMaxHp > 0.0 ? (targetMaxHp / denom) : 1.0;
                double hpRatio = System.Math.Clamp(targetCurrentHp / targetMaxHp, 0.0, 1.0);

                if (sizeRatio >= 2.2)
                {
                    // Elite/Boss: match Fire-Throw tier with gentle giant-boss taper instead of overly harsh suppression.
                    double bossTaper = System.Math.Clamp(1.0 / System.Math.Pow(sizeRatio / 2.2, 0.12), 0.85, 1.0);
                    double bossBase = ArsenalBucklerCatalog.RicochetBossScale * bossTaper;
                    scale = (isReturnLeg ? System.Math.Min(bossBase, ArsenalBucklerCatalog.RicochetBossReturnScale) : bossBase) * bounceDecay * distFactor;
                }
                else if (isReturnLeg)
                {
                    scale = (packSize <= 1 ? ArsenalBucklerCatalog.RicochetReturnSoloScale : ArsenalBucklerCatalog.RicochetReturnPackScale) * System.Math.Max(0.65, bounceDecay);
                }
                else if (targetHitCount >= 1 && hpRatio <= 0.65)
                {
                    // Follow-up hit finishes off already-weakened regular mobs cleanly.
                    scale = ArsenalBucklerCatalog.RicochetBaseDamageScale * 1.08 * bounceDecay * distFactor;
                }
                else if (hpRatio >= 0.80)
                {
                    // Opener against full-HP regular mobs calibrated near vanilla Fire Throw (25 Focus).
                    scale = (targetUniqueOrder < 2 ? ArsenalBucklerCatalog.RicochetBaseDamageScale : ArsenalBucklerCatalog.RicochetBaseDamageScale * 0.90) * bounceDecay * distFactor;
                }
                else
                {
                    scale = (targetUniqueOrder < 2 ? ArsenalBucklerCatalog.RicochetBaseDamageScale * 0.94 : ArsenalBucklerCatalog.RicochetBaseDamageScale * 0.84) * bounceDecay * distFactor;
                }
            }
            else
            {
                scale = isReturnLeg
                    ? (packSize <= 1 ? ArsenalBucklerCatalog.RicochetReturnSoloScale : ArsenalBucklerCatalog.RicochetReturnPackScale) * System.Math.Max(0.65, bounceDecay)
                    : ArsenalBucklerCatalog.RicochetBaseDamageScale * bounceDecay * distFactor;
            }

            scale = System.Math.Clamp(scale, ArsenalBucklerCatalog.RicochetMinScale, ArsenalBucklerCatalog.RicochetMaxScale);
            damageCompoundingMod = scale - 1.0;
            basePoiseOffset = System.Math.Clamp(
                ArsenalBucklerCatalog.RicochetBasePoiseOffset * (scale / System.Math.Max(0.25, ArsenalBucklerCatalog.RicochetBaseDamageScale)),
                5.0, 26.0);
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
                ArsenalBucklerCatalog.RicochetBaseDamageScale * 0.72 * bounceDecay * freqBonus * distFactor * speedFactor,
                ArsenalBucklerCatalog.RicochetMinScale, ArsenalBucklerCatalog.RicochetMaxScale);
            damageCompoundingMod = scale - 1.0;
            basePoiseOffset = System.Math.Clamp(
                ArsenalBucklerCatalog.RicochetBasePoiseOffset * freqBonus * distFactor * (1.0 / (1.0 + b * 0.10)),
                6.0, 22.0);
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

    internal enum BucklerViewWrapperAction
    {
        Idle = 0,
        Retire = 1,
        Insert = 2,
        Keep = 3,
    }

    internal static class ArsenalBucklerViewPolicy
    {
        internal static BucklerViewWrapperAction DecideBucklerViewWrapper(
            bool viewActive,
            bool enabled,
            bool hasReadyTicket,
            bool storageMatches,
            bool cloneMatchesCurrent,
            bool ctxMatchesCurrent,
            bool hasActiveWrapper,
            bool pendingDrain,
            bool failedForCtx)
        {
            if (!viewActive || !enabled || !hasReadyTicket || !storageMatches)
                return hasActiveWrapper ? BucklerViewWrapperAction.Retire : BucklerViewWrapperAction.Idle;

            if (hasActiveWrapper)
            {
                return cloneMatchesCurrent && ctxMatchesCurrent
                    ? BucklerViewWrapperAction.Keep
                    : BucklerViewWrapperAction.Retire;
            }

            if (pendingDrain || failedForCtx)
                return BucklerViewWrapperAction.Idle;

            return BucklerViewWrapperAction.Insert;
        }
    }
}
