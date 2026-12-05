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

            // Phase 3: Accelerating homing return (12.0 -> 22.0 m/s).
            double ramp = System.Math.Clamp((stateTimeSec - turnEnd) / 0.35, 0.0, 1.0);
            double finalSpeed = ArsenalBucklerCatalog.BoomerangReturnStartSpeed +
                (ArsenalBucklerCatalog.BoomerangReturnSpeed - ArsenalBucklerCatalog.BoomerangReturnStartSpeed) * ramp;
            vx = toTargetX * finalSpeed;
            vy = toTargetY * finalSpeed;
            vz = toTargetZ * finalSpeed;
        }
    }
}
