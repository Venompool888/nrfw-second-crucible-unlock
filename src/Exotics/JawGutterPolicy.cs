using System;
using System.Collections.Generic;

namespace NRFWExotics
{
    internal enum HookshotPullMode
    {
        None = 0,
        PullTargetToHero = 1,
        GrappleHeroToTarget = 2,
    }

    internal enum HookshotPhase
    {
        Idle = 0,
        Outbound = 1,
        LatchedPull = 2,
        MissRetract = 3,
        Spinning = 4,
    }

    internal readonly record struct HookshotCandidate(
        ulong EntityRaw,
        double X,
        double Y,
        double Z,
        int EnemyType);

    // Pure managed policy & math for Jaw Gutter (jawGutter, QDB 991199166842806880) restoration.
    // Zero Unity/IL2CPP dependencies so ExoticsTests & ExoticsHookAudit compile this file directly.
    internal static class JawGutterPolicy
    {
        // Reserved slots in ExoticsPolicy.GuidSubspaceBase (0x0000543035390000UL),
        // disjoint from Pipes (slots 0..3) and PlagueWhipRuntimeSlot (10).
        internal const int HookshotActionSlot = 11;
        internal const int ReflectActionSlot = 12;

        internal static long HookshotActionGuid =>
            unchecked((long)((ExoticsPolicy.GuidSubspaceBase + (ulong)HookshotActionSlot * 0x10UL + 1UL) | 0xC000000000000000UL));

        internal static long ReflectActionGuid =>
            unchecked((long)((ExoticsPolicy.GuidSubspaceBase + (ulong)ReflectActionSlot * 0x10UL + 1UL) | 0xC000000000000000UL));

        // ---- Verified QDB GUIDs (public / 22928553) -----------------------------------------
        internal const long MissingTentacleSpawnGuid = 3335164190140140999L;
        internal const long TentaclePopupEntityGuid = 1999764700697118155L;
        internal const long LightShieldBlockDataGuid = 3789562506794011799L;

        internal const long CastLassoAnimGuid = 1235841083945506508L;
        internal const long PullBackLassoAnimGuid = 3414736433028544872L;
        internal const long PullBackLassoVictimAnimGuid = 4566907218798499174L;
        internal const long ShieldSpecialMultiHitAnimGuid = 3665480330505221805L;

        internal const string HookshotIconResourceName = "NRFWExotics.Icons.jaw_gutter_hookshot.png";
        internal const string SpinIconResourceName = "NRFWExotics.Icons.jaw_gutter_spin.png";

        // ---- Verified IL2CPP Enum Constants (public / 22928553) -------------------------------
        internal const int EnemyTypeNormal = 0;
        internal const int EnemyTypeGiant = 1;
        internal const int EnemyTypeElite = 2;
        internal const int EnemyTypeBoss = 3;
        internal const int EnemyTypeCritters = 4;
        internal const int EnemyTypePlotEnemy = 5;

        internal const int ProjectileStateReleased = 1;
        internal const int DamageTargetGroupEnemies = 0;
        internal const int DamageVisualSlashHeavy = 3;
        internal const int DamageVisualPlague = 13;
        internal const int PoiseLevelMedium = 3;
        internal const int PoiseLevelHeavy = 4;

        // ---- Gameplay Tuning Constants --------------------------------------------------------
        internal const int MinDropLevel = 4;
        internal const int FocusCostHookshot = 20;
        internal const int FocusCostTentacle = 35;
        internal const int FocusCostReflect = 25;

        internal const double HookshotMaxRangeMeters = 12.0;
        internal const double HookshotMinRangeMeters = 1.6;
        internal const double HookshotConeMinDot = 0.80;
        internal const double HookshotMaxVerticalDeltaMeters = 4.5;
        internal const double HookshotOutboundSeconds = 0.27;
        internal const double HookshotPullSeconds = 0.35;
        internal const double HookshotMissRetractSeconds = 0.28;
        internal const double EnemyStopDistanceMeters = 1.65;
        internal const double BossStopDistanceMeters = 1.90;

        internal const double TentacleDefaultForwardMeters = 3.37;
        internal const double TentacleSpawnTimeSeconds = 0.65;
        internal const double TentacleActionDurationSeconds = 1.65;

        internal const double ReflectActiveStartSeconds = 0.15;
        internal const double ReflectActiveEndSeconds = 1.35;
        internal const double ReflectDurationSeconds = 1.483;
        internal const double ReflectRadiusMeters = 2.60;
        internal const double ReflectVerticalMeters = 2.20;
        internal const double ReflectedSpeedMultiplier = 1.25;
        internal const double SpinKnockbackRadiusMeters = 2.20;
        internal const double SpinOrbitRadiusMeters = 1.85;
        internal const double SpinOrbitRevsPerSecond = 3.5;

        internal const float HookshotBaseDamage = 18f;
        internal const float HookshotPoiseDamage = 28f;
        internal const float SpinPulseDamage = 12f;
        internal const float SpinPulsePoise = 18f;

        internal static long ResolveReplacementSpawnEntityGuid(long currentGuid) =>
            currentGuid == MissingTentacleSpawnGuid || currentGuid <= 0L
                ? TentaclePopupEntityGuid
                : currentGuid;

        internal static HookshotPullMode ClassifyHookshotPullMode(int enemyType) => enemyType switch
        {
            EnemyTypeGiant => HookshotPullMode.GrappleHeroToTarget,
            EnemyTypeBoss => HookshotPullMode.GrappleHeroToTarget,
            EnemyTypePlotEnemy => HookshotPullMode.GrappleHeroToTarget,
            EnemyTypeNormal => HookshotPullMode.PullTargetToHero,
            EnemyTypeElite => HookshotPullMode.PullTargetToHero,
            EnemyTypeCritters => HookshotPullMode.PullTargetToHero,
            _ => HookshotPullMode.PullTargetToHero,
        };

        internal static bool SelectHookshotTarget(
            double heroX,
            double heroY,
            double heroZ,
            double fwdX,
            double fwdZ,
            IReadOnlyList<HookshotCandidate> candidates,
            out HookshotCandidate selected)
        {
            selected = default;
            if (candidates == null || candidates.Count == 0)
                return false;

            double fwdLen = Math.Sqrt(fwdX * fwdX + fwdZ * fwdZ);
            if (!double.IsFinite(fwdLen) || fwdLen <= 1e-6)
                return false;
            double nx = fwdX / fwdLen;
            double nz = fwdZ / fwdLen;

            double bestScore = double.NegativeInfinity;
            bool found = false;

            for (int i = 0; i < candidates.Count; ++i)
            {
                var c = candidates[i];
                if (c.EntityRaw == 0UL) continue;

                double dx = c.X - heroX;
                double dz = c.Z - heroZ;
                double dy = Math.Abs(c.Y - heroY);
                if (!double.IsFinite(dx) || !double.IsFinite(dz) || !double.IsFinite(dy))
                    continue;
                if (dy > HookshotMaxVerticalDeltaMeters)
                    continue;

                double dist = Math.Sqrt(dx * dx + dz * dz);
                if (dist < HookshotMinRangeMeters || dist > HookshotMaxRangeMeters)
                    continue;

                double dot = (dx * nx + dz * nz) / dist;
                if (dot < HookshotConeMinDot)
                    continue;

                // Prioritize tight forward alignment first, then closer range.
                double distNorm = 1.0 - (dist - HookshotMinRangeMeters) / Math.Max(0.1, HookshotMaxRangeMeters - HookshotMinRangeMeters);
                double score = dot * 2.0 + distNorm * 0.65;
                if (score > bestScore)
                {
                    bestScore = score;
                    selected = c;
                    found = true;
                }
            }

            return found;
        }

        internal static void ComputePullDestination(
            double heroX,
            double heroZ,
            double targetX,
            double targetZ,
            HookshotPullMode mode,
            out double destX,
            out double destZ)
        {
            double dx = targetX - heroX;
            double dz = targetZ - heroZ;
            double dist = Math.Sqrt(dx * dx + dz * dz);
            if (!double.IsFinite(dist) || dist <= 1e-4)
            {
                destX = mode == HookshotPullMode.GrappleHeroToTarget ? heroX : targetX;
                destZ = mode == HookshotPullMode.GrappleHeroToTarget ? heroZ : targetZ;
                return;
            }

            double ux = dx / dist;
            double uz = dz / dist;

            if (mode == HookshotPullMode.PullTargetToHero)
            {
                double stopDist = Math.Min(dist, EnemyStopDistanceMeters);
                destX = heroX + ux * stopDist;
                destZ = heroZ + uz * stopDist;
            }
            else if (mode == HookshotPullMode.GrappleHeroToTarget)
            {
                double stopDist = Math.Min(dist, BossStopDistanceMeters);
                destX = targetX - ux * stopDist;
                destZ = targetZ - uz * stopDist;
            }
            else
            {
                destX = targetX;
                destZ = targetZ;
            }
        }

        internal static void EvaluateHookshotProgress(
            double elapsedSeconds,
            bool hitTarget,
            out HookshotPhase phase,
            out double t)
        {
            if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0.0)
            {
                phase = HookshotPhase.Idle;
                t = 0.0;
                return;
            }

            if (elapsedSeconds < HookshotOutboundSeconds)
            {
                phase = HookshotPhase.Outbound;
                t = Math.Clamp(elapsedSeconds / HookshotOutboundSeconds, 0.0, 1.0);
                return;
            }

            double returnElapsed = elapsedSeconds - HookshotOutboundSeconds;
            if (hitTarget)
            {
                if (returnElapsed < HookshotPullSeconds)
                {
                    phase = HookshotPhase.LatchedPull;
                    t = Math.Clamp(returnElapsed / HookshotPullSeconds, 0.0, 1.0);
                    return;
                }
            }
            else
            {
                if (returnElapsed < HookshotMissRetractSeconds)
                {
                    phase = HookshotPhase.MissRetract;
                    t = Math.Clamp(returnElapsed / HookshotMissRetractSeconds, 0.0, 1.0);
                    return;
                }
            }

            phase = HookshotPhase.Idle;
            t = 1.0;
        }

        internal static void ComputeReflectedVelocity(
            double projVx,
            double projVy,
            double projVz,
            double projX,
            double projY,
            double projZ,
            bool hasInstigatorPos,
            double instX,
            double instY,
            double instZ,
            double speedMult,
            out double outVx,
            out double outVy,
            out double outVz)
        {
            if (!double.IsFinite(speedMult) || speedMult <= 0.0)
                speedMult = 1.0;

            double inSpeed = Math.Sqrt(projVx * projVx + projVy * projVy + projVz * projVz);
            if (!double.IsFinite(inSpeed) || inSpeed < 1.0)
                inSpeed = 12.0;

            double targetSpeed = Math.Clamp(inSpeed * speedMult, 6.0, 45.0);

            if (hasInstigatorPos)
            {
                double dx = instX - projX;
                double dy = (instY + 1.0) - projY;
                double dz = instZ - projZ;
                double lenSq = dx * dx + dy * dy + dz * dz;
                if (double.IsFinite(lenSq) && lenSq > 1e-4)
                {
                    double xz = Math.Sqrt(dx * dx + dz * dz);
                    if (xz > 1e-4)
                    {
                        double maxVert = xz * 0.45;
                        dy = Math.Clamp(dy, -maxVert, maxVert);
                    }
                    double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    outVx = (dx / len) * targetSpeed;
                    outVy = (dy / len) * targetSpeed;
                    outVz = (dz / len) * targetSpeed;
                    return;
                }
            }

            double inLen = Math.Sqrt(projVx * projVx + projVy * projVy + projVz * projVz);
            if (!double.IsFinite(inLen) || inLen <= 1e-4)
            {
                outVx = 0.0;
                outVy = 0.0;
                outVz = targetSpeed;
                return;
            }

            outVx = -(projVx / inLen) * targetSpeed;
            outVy = Math.Clamp(-(projVy / inLen) * targetSpeed, -targetSpeed * 0.25, targetSpeed * 0.25);
            outVz = -(projVz / inLen) * targetSpeed;
        }

        internal static void ComputeRopeRibbonPoints(
            float ox,
            float oy,
            float oz,
            float ex,
            float ey,
            float ez,
            bool taut,
            int segments,
            float[] outX,
            float[] outY,
            float[] outZ)
        {
            if (segments < 1 || outX == null || outY == null || outZ == null)
                return;
            int count = Math.Min(segments + 1, Math.Min(outX.Length, Math.Min(outY.Length, outZ.Length)));
            if (count < 2) return;

            float dx = ex - ox;
            float dy = ey - oy;
            float dz = ez - oz;
            float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            float sag = taut ? 0f : Math.Clamp(dist * 0.06f, 0.04f, 0.45f);

            for (int i = 0; i < count; ++i)
            {
                float u = (float)i / (count - 1);
                float parabola = 4f * u * (1f - u);
                outX[i] = ox + dx * u;
                outY[i] = oy + dy * u - sag * parabola;
                outZ[i] = oz + dz * u;
            }
        }

        internal static long[] BuildEnabledJawGutterSpecials(ExoticsConfig cfg)
        {
            var list = new List<long>(3);
            if (cfg == null)
                return list.ToArray();

            if (cfg.EnableJawGutterHookshot)
                list.Add(HookshotActionGuid);
            if (cfg.EnableJawGutterTentacle)
                list.Add(ExoticsPolicy.JawGutterSkill2Guid);
            if (cfg.EnableJawGutterReflect)
                list.Add(ReflectActionGuid);
            return list.ToArray();
        }
    }
}
