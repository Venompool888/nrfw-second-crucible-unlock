using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Arsenal
{
    internal static unsafe partial class ArsenalBucklerRepair
    {
        private static int _projectileIdx = -1;
        private static int _transformIdx = -1;
        private static int _npcIdx = -1;
        private static int _healthIdx = -1;
        private static int _healthAmountOffset = -1;
        private static int _healthMaxAmountOffset = -1;
        private static bool _healthOffsetsResolved;
        private static bool _healthOffsetsValid;
        internal static volatile bool RicochetEnabled = true;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _entityScanBuffer;
        private static readonly List<RicochetCandidate> CandidateBuffer = new(32);

        static partial void ResolveHealthFieldOffsets(ref int amountOffset, ref int maxAmountOffset, ref bool offsetsValid);

        private sealed class BoomerangSimState
        {
            internal bool Returning;
            internal bool Caught;
            internal bool HasOutboundDir;
            internal bool Ricocheting;
            internal bool EnteredTargetProximity;
            internal bool HasLegOrigin;
            internal bool PendingDamageIdBump;
            internal int CurrentDamagePass;
            internal bool WeaponBound;
            internal bool HasMainhandWeapon;
            internal double OutboundDirX;
            internal double OutboundDirZ;
            internal double LegStartX;
            internal double LegStartZ;
            internal double ClearanceOriginX;
            internal double ClearanceOriginZ;
            internal int StopFailures;
            internal int BounceCount;
            internal int UniqueEnemiesHit;
            internal long TurnTimeRaw;
            internal long LastStateTimeRaw;
            internal long LegStartTimeRaw;
            internal long ProximityEnterTimeRaw;
            internal long ClearanceStartTimeRaw;
            internal ulong TargetEntityRaw;
            internal ulong LastHitEntityRaw;
            internal ulong ClearanceEntityRaw;
            internal readonly HashSet<ulong> HitEntities = new();
            internal readonly Dictionary<ulong, int> HitCountByEntity = new();
            internal readonly Dictionary<ulong, int> UniqueOrderByEntity = new();
        }

        private static readonly Dictionary<ulong, BoomerangSimState> SimStates = new();
        // Eight independent triple-stop faults are enough to disable this optional flight for the world.
        private const int QuarantineLimit = 8, QuarantineFrames = 600; // ~10s, versus a normal 1.65s flight
        private static readonly Dictionary<ulong, long> Quarantine = new();
        private static long _quarantineFrames;
        private const int QuarantineLogLimit = 8;
        private static int _quarantineLogs;
        private static bool _flightDisabled;

        internal static void TickQuarantine(Frame f)
        {
            if (Quarantine.Count == 0 || f == null || !f.IsVerified || f.Game?.IsOffline != true) return;
            if (++_quarantineFrames % 60 != 0) return;
            SweepQuarantine(f);
        }

        private static void SweepQuarantine(Frame f)
        {
            int removed = 0;
            foreach (var (raw, deadline) in Quarantine)
            {
                if (EntityRefExtensions.ExistsAndNotPendingDestruction(new EntityRef { Raw = raw }, f))
                {
                    if (_quarantineFrames < deadline) continue;
                    DisableFlight("expired");
                    return;
                }
                Quarantine.Remove(raw); // .NET 6 permits Remove during Dictionary enumeration
                SimStates.Remove(raw);
                ++removed;
            }
            if (removed > 0 && _quarantineLogs < QuarantineLogLimit)
            {
                ++_quarantineLogs;
                _log("buckler quarantine evicted=" + removed + " reason=gone remaining=" + Quarantine.Count);
            }
        }

        private static void DisableFlight(string reason)
        {
            _flightDisabled = true;
            int count = Quarantine.Count;
            Quarantine.Clear();
            SimStates.Clear();
            _log("buckler quarantine evicted=" + count + " limit=" + QuarantineLimit + " reason=" + reason + " flight=disabled until next world");
            ResetRegistration();
        }

        internal readonly struct BoomerangHitContext
        {
            internal BoomerangHitContext(int bounce, int damageId, bool returning, double scale, double poise, double distMeters, double targetHp, double targetMaxHp, long tickMs)
            {
                Bounce = bounce;
                DamageId = damageId;
                Returning = returning;
                Scale = scale;
                Poise = poise;
                DistanceMeters = distMeters;
                TargetHp = targetHp;
                TargetMaxHp = targetMaxHp;
                TickMs = tickMs;
            }
            internal readonly int Bounce;
            internal readonly int DamageId;
            internal readonly bool Returning;
            internal readonly double Scale;
            internal readonly double Poise;
            internal readonly double DistanceMeters;
            internal readonly double TargetHp;
            internal readonly double TargetMaxHp;
            internal readonly long TickMs;
        }

        private static readonly Dictionary<ulong, BoomerangHitContext> RecentHitContexts = new();

        internal static bool TryGetHitContext(ulong projRaw, out BoomerangHitContext ctx)
        {
            if (projRaw != 0 && RecentHitContexts.TryGetValue(projRaw, out ctx))
                return true;
            ctx = default;
            return false;
        }

        internal static void BeginSimulation()
        {
            _flightDisabled = false;
            _quarantineLogs = 0;
            _quarantineFrames = 0;
            Quarantine.Clear();
            SimStates.Clear();
            RecentHitContexts.Clear();
            CandidateBuffer.Clear();
            _entityScanBuffer?.Clear();
            ResetRegistration();
            OnResetFeedback();
        }

        // ---- Boomerang Simulation Hooks -------------------------------------------------------

        private static bool BeforeUpdateReleasedProjectile(ProjectileData __instance, Frame __0, EntityRef __1, FP __2)
        {
            // Native UpdateReleasedProjectile itself ends with StopProjectile (05B4FF46) and returns, so
            // "stop, then skip the original" mirrors the native terminal branch. Once a stop was attempted the
            // original must not run for this call, even if the stop threw.
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            bool stopAttempted = false;
            BoomerangSimState state = null;
            try
            {
                // The original has its own StopProjectile branch. Quarantine until the entity is gone,
                // rather than sending a failed stop back into that branch on the following tick.
                if (__instance == null || __0 == null || !__1.IsValid ||
                    __instance.Guid.Value != ArsenalBucklerCatalog.BucklerThrowProjectileGuid)
                    return true;
                if (_flightDisabled || Quarantine.ContainsKey(__1.Raw)) return false;

                EnsureComponentIndices();
                if (_projectileIdx <= 0 || _transformIdx <= 0 ||
                    !__0.Has(__1, _projectileIdx) || !__0.Has(__1, _transformIdx))
                    return true;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _transformIdx);
                if (proj == null || projTf == null || proj->State != ProjectileState.Released)
                    return true;

                if (!__0.IsVerified || __0.Game?.IsOffline != true) return true;
                state = GetOrCreateSimState(__0, __1.Raw);
                EnsureMainhandWeaponBound(__0, proj, state);
                if (!state.HasOutboundDir)
                {
                    double vx0 = proj->Velocity.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double vz0 = proj->Velocity.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double len = System.Math.Sqrt(vx0 * vx0 + vz0 * vz0);
                    if (len > 1e-4)
                    {
                        state.OutboundDirX = vx0 / len;
                        state.OutboundDirZ = vz0 / len;
                        state.HasOutboundDir = true;
                    }
                }
                long curTimeRaw = proj->StateTime.RawValue;
                if (curTimeRaw < state.LastStateTimeRaw)
                {
                    // Quantum predicted-frame rollback: re-derive phase cleanly from StateTime & TurnTime.
                    state.Caught = false;
                    ResetRicochetState(state);
                    if (curTimeRaw < state.TurnTimeRaw) state.TurnTimeRaw = ArsenalBucklerCatalog.SecondsToRawFP(ArsenalBucklerCatalog.BoomerangOutboundSeconds);
                    state.Returning = curTimeRaw >= state.TurnTimeRaw;
                }
                state.LastStateTimeRaw = curTimeRaw;

                double curX = projTf->RawPosition.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double curY = projTf->RawPosition.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double curZ = projTf->RawPosition.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                StepPendingDamageIdBump(__0, proj, state, curTimeRaw, curX, curZ);

                if (state.Caught)
                {
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                long maxRaw = ArsenalBucklerCatalog.SecondsToRawFP(ArsenalBucklerCatalog.BoomerangMaxSeconds);
                if (curTimeRaw >= maxRaw)
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                double heroMaxHp = TryReadHealth(__0, proj->InstigatorRef, out _, out double hmHp) ? hmHp : 0.0;

                if (!state.Returning && !state.Ricocheting && curTimeRaw >= state.TurnTimeRaw)
                {
                    TransitionToReturn(state, proj, curTimeRaw, curX, curZ);
                    ApplyHpAwareStrike(__1.Raw, __instance, state.BounceCount + 1, proj->DamageId, state.UniqueEnemiesHit, 0, 0.0, 0.0, heroMaxHp, CandidateBuffer.Count, true, 3.0, !state.HasMainhandWeapon);
                }

                if (!TryGetEntityChestPosition(__0, proj->InstigatorRef, out var targetPos))
                {
                    if (!state.Returning && !state.Ricocheting)
                    {
                        proj->Velocity.Y = FP._0;
                        return true;
                    }
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                double stateTimeSec = curTimeRaw / (double)ArsenalBucklerCatalog.RawFpOne;
                double turnTimeSec = state.TurnTimeRaw / (double)ArsenalBucklerCatalog.RawFpOne;
                double tgtX = targetPos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double tgtY = targetPos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double tgtZ = targetPos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;

                if (!state.HasLegOrigin)
                {
                    state.HasLegOrigin = true;
                    state.LegStartX = curX;
                    state.LegStartZ = curZ;
                    ApplyHpAwareStrike(__1.Raw, __instance, 0, proj->DamageId, 0, 0, 0.0, 0.0, heroMaxHp, 1, false, 3.0, !state.HasMainhandWeapon);
                }

                if (RicochetEnabled && ArsenalBucklerTuning.Current.RicochetEnabled && !state.Returning &&
                    TryStepRicochet(__1.Raw, __instance, __0, proj, state, curTimeRaw, stateTimeSec, curX, curY, curZ, tgtX, tgtZ, heroMaxHp))
                {
                    return true;
                }

                ArsenalBucklerPolicy.ComputeBoomerangVelocity(
                    stateTimeSec, state.Returning, turnTimeSec,
                    curX, curY, curZ, tgtX, tgtY, tgtZ,
                    state.OutboundDirX, state.OutboundDirZ,
                    ArsenalBucklerCatalog.BoomerangCatchRadius,
                    out double vx, out double vy, out double vz, out bool shouldCatch);

                if (shouldCatch)
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                SetProjectileVelocity(proj, vx, vy, vz);
            }
            catch (Exception e)
            {
                if (stopAttempted && ++state.StopFailures == 3)
                {
                    if (Quarantine.Count == 0) _quarantineFrames = 0;
                    // Indexer, not Add: this runs inside a catch block, so a duplicate key must not throw out of the hook.
                    Quarantine[__1.Raw] = _quarantineFrames + QuarantineFrames;
                    if (_quarantineLogs < QuarantineLogLimit)
                    {
                        ++_quarantineLogs;
                        _log("buckler stop quarantined entity=" + __1.Raw + " attempts=3; native update suppressed");
                    }
                    if (Quarantine.Count >= QuarantineLimit) DisableFlight("capacity");
                }
                ReportError("boomerang-sim", e);
            }

            return !stopAttempted;
        }

        private static bool TryStepRicochet(
            ulong projRaw,
            ProjectileData projData,
            Frame f,
            ProjectileComponent* proj,
            BoomerangSimState state,
            long curTimeRaw,
            double stateTimeSec,
            double curX, double curY, double curZ,
            double ownerX, double ownerZ,
            double heroMaxHp)
        {
            if (_npcIdx <= 0) return false;
            var tuning = ArsenalBucklerTuning.Current;

            double curVx = proj->Velocity.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            double curVy = proj->Velocity.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            double curVz = proj->Velocity.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;

            if (!state.Ricocheting)
            {
                GatherHostileNpcCandidates(f, proj->InstigatorRef, ownerX, ownerZ);
                if (CandidateBuffer.Count == 0)
                {
                    state.TargetEntityRaw = 0;
                    return false;
                }

                // Detect pass-through AFTER the shield sweeps across target center so native CheckHitsByRaycast hits first.
                ulong hitRaw = 0;
                if (state.TargetEntityRaw != 0 &&
                    TryGetEntityAimPosition(f, new EntityRef { Raw = state.TargetEntityRaw }, ArsenalBucklerCatalog.EnemyAimHeightMeters, out var lockPos))
                {
                    double lx = lockPos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double ly = lockPos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double lz = lockPos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double elapsed = (curTimeRaw - state.LegStartTimeRaw) / (double)ArsenalBucklerCatalog.RawFpOne;
                    double proxElapsed = state.EnteredTargetProximity
                        ? (curTimeRaw - state.ProximityEnterTimeRaw) / (double)ArsenalBucklerCatalog.RawFpOne
                        : 0.0;
                    if (ArsenalBucklerPolicy.HasPassedThroughTarget(
                            curX, curY, curZ, curVx, curVy, curVz, lx, ly, lz,
                            elapsed, state.EnteredTargetProximity,
                            ArsenalBucklerCatalog.RicochetHitCoreRadius,
                            ArsenalBucklerCatalog.RicochetHitPassRadius,
                            ArsenalBucklerCatalog.RicochetMinLegSeconds, out bool nowProx, proxElapsed))
                    {
                        hitRaw = state.TargetEntityRaw;
                    }
                    else if (!state.EnteredTargetProximity && nowProx)
                    {
                        state.EnteredTargetProximity = true;
                        state.ProximityEnterTimeRaw = curTimeRaw;
                    }
                }

                if (hitRaw == 0 && ArsenalBucklerPolicy.FindImmediateContactCandidate(
                        curX, curY, curZ, curVx, curVz, CandidateBuffer, ArsenalBucklerCatalog.RicochetHitPassRadius,
                        state.LastHitEntityRaw, out var touched))
                {
                    hitRaw = touched.EntityRaw;
                }

                if (hitRaw != 0)
                {
                    RecordTargetHit(state, hitRaw);
                    if (ChainNextTargetOrReturn(projRaw, projData, proj, state, curTimeRaw, curX, curY, curZ, ownerX, ownerZ, heroMaxHp))
                        return true;
                    return false; // transitioned to smooth boomerang return
                }

                // Gentle forward-cone lock on early outbound so throws into a pack initiate ricochets reliably.
                if (state.TargetEntityRaw == 0 && stateTimeSec < ArsenalBucklerCatalog.BoomerangTurnStartSeconds &&
                    ArsenalBucklerPolicy.SelectInitialForwardTarget(
                        curX, curY, curZ, state.OutboundDirX, state.OutboundDirZ, ownerX, ownerZ,
                        CandidateBuffer, ArsenalBucklerCatalog.RicochetOutboundAssistRadius,
                        tuning.MaxOwnerRadius,
                        ArsenalBucklerCatalog.RicochetOutboundAssistMinDot, out var initialTarget))
                {
                    state.TargetEntityRaw = initialTarget.EntityRaw;
                    state.EnteredTargetProximity = false;
                    state.ProximityEnterTimeRaw = 0;
                    state.LegStartTimeRaw = curTimeRaw;
                    state.LegStartX = curX;
                    state.LegStartZ = curZ;
                    double initDist = System.Math.Sqrt(
                        (initialTarget.X - curX) * (initialTarget.X - curX) +
                        (initialTarget.Z - curZ) * (initialTarget.Z - curZ));
                    ApplyHpAwareStrike(projRaw, projData, 0, proj->DamageId, 0, 0, initialTarget.CurrentHp, initialTarget.MaxHp, heroMaxHp, CandidateBuffer.Count, false, initDist, !state.HasMainhandWeapon);
                }

                if (state.TargetEntityRaw != 0 &&
                    TryGetEntityAimPosition(f, new EntityRef { Raw = state.TargetEntityRaw }, ArsenalBucklerCatalog.EnemyAimHeightMeters, out var chasePos))
                {
                    double cx = chasePos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double cy = chasePos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double cz = chasePos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double travelDist = System.Math.Sqrt(
                        (curX - state.LegStartX) * (curX - state.LegStartX) +
                        (curZ - state.LegStartZ) * (curZ - state.LegStartZ));
                    double assistSpeed = System.Math.Max(
                        tuning.RicochetMinSpeed,
                        ArsenalBucklerPolicy.ComputeOutboundSpeed(travelDist, stateTimeSec, ArsenalBucklerCatalog.BoomerangTurnStartSeconds));
                    ArsenalBucklerPolicy.ComputeHomingVelocity(
                        curX, curY, curZ, cx, cy, cz,
                        assistSpeed,
                        out double avx, out double avy, out double avz);
                    SetProjectileVelocity(proj, avx, avy, avz);
                    return true;
                }

                state.TargetEntityRaw = 0;
                return false;
            }

            // Active ricochet leg: home at high speed through the locked enemy, then chain to the next one.
            double legElapsed = (curTimeRaw - state.LegStartTimeRaw) / (double)ArsenalBucklerCatalog.RawFpOne;
            var targetRef = new EntityRef { Raw = state.TargetEntityRaw };
            FPVector3 chainPos = default;
            bool alive = targetRef.IsValid && AiUtils.ExistsAlive(f, targetRef) &&
                         TryGetEntityAimPosition(f, targetRef, ArsenalBucklerCatalog.EnemyAimHeightMeters, out chainPos);

            if (!alive || legElapsed > ArsenalBucklerCatalog.RicochetMaxLegSeconds)
            {
                GatherHostileNpcCandidates(f, proj->InstigatorRef, ownerX, ownerZ);
                if (state.BounceCount < tuning.MaxBounces &&
                    ArsenalBucklerPolicy.SelectNextRicochetTarget(
                        curX, curY, curZ, ownerX, ownerZ,
                        state.TargetEntityRaw, state.HitEntities, CandidateBuffer,
                        tuning.SearchRadius,
                        tuning.MaxOwnerRadius, out var replacement,
                        state.HitCountByEntity, tuning.MaxHitsPerEntity, heroMaxHp))
                {
                    int repHits = state.HitCountByEntity.TryGetValue(replacement.EntityRaw, out int rhc) ? rhc : 0;
                    int repOrder = state.UniqueOrderByEntity.TryGetValue(replacement.EntityRaw, out int ruo) ? ruo : state.UniqueEnemiesHit;
                    if (repHits > state.CurrentDamagePass)
                    {
                        state.CurrentDamagePass = repHits;
                        ArmDamageIdBump(state, proj, curTimeRaw, curX, curZ);
                    }
                    state.TargetEntityRaw = replacement.EntityRaw;
                    state.LegStartTimeRaw = curTimeRaw;
                    state.LegStartX = curX;
                    state.LegStartZ = curZ;
                    state.EnteredTargetProximity = false;
                    state.ProximityEnterTimeRaw = 0;
                    double repDist = System.Math.Sqrt(
                        (replacement.X - curX) * (replacement.X - curX) +
                        (replacement.Z - curZ) * (replacement.Z - curZ));
                    ApplyHpAwareStrike(projRaw, projData, state.BounceCount, proj->DamageId, repOrder, repHits,
                        replacement.CurrentHp, replacement.MaxHp, heroMaxHp, CandidateBuffer.Count, false, repDist, !state.HasMainhandWeapon);
                    double repSpeed = ArsenalBucklerPolicy.ComputeRicochetSpeed(state.BounceCount, repDist);
                    ArsenalBucklerPolicy.ComputeHomingVelocity(
                        curX, curY, curZ, replacement.X, replacement.Y, replacement.Z,
                        repSpeed, out double rvx, out double rvy, out double rvz);
                    SetProjectileVelocity(proj, rvx, rvy, rvz);
                    return true;
                }

                TransitionToReturn(state, proj, curTimeRaw, curX, curZ);
                ApplyHpAwareStrike(projRaw, projData, state.BounceCount + 1, proj->DamageId, state.UniqueEnemiesHit, 0, 0.0, 0.0, heroMaxHp, CandidateBuffer.Count, true, 3.0, !state.HasMainhandWeapon);
                return false;
            }

            double tx = chainPos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            double ty = chainPos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            double tz = chainPos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            double chainProxElapsed = state.EnteredTargetProximity
                ? (curTimeRaw - state.ProximityEnterTimeRaw) / (double)ArsenalBucklerCatalog.RawFpOne
                : 0.0;
            if (ArsenalBucklerPolicy.HasPassedThroughTarget(
                    curX, curY, curZ, curVx, curVy, curVz, tx, ty, tz,
                    legElapsed, state.EnteredTargetProximity,
                    ArsenalBucklerCatalog.RicochetHitCoreRadius,
                    ArsenalBucklerCatalog.RicochetHitPassRadius,
                    ArsenalBucklerCatalog.RicochetMinLegSeconds, out bool nowInProximity, chainProxElapsed))
            {
                RecordTargetHit(state, state.TargetEntityRaw);
                GatherHostileNpcCandidates(f, proj->InstigatorRef, ownerX, ownerZ);
                if (ChainNextTargetOrReturn(projRaw, projData, proj, state, curTimeRaw, curX, curY, curZ, ownerX, ownerZ, heroMaxHp))
                    return true;
                return false;
            }

            if (!state.EnteredTargetProximity && nowInProximity)
            {
                state.EnteredTargetProximity = true;
                state.ProximityEnterTimeRaw = curTimeRaw;
            }
            double legDist = System.Math.Sqrt(
                (tx - state.LegStartX) * (tx - state.LegStartX) +
                (tz - state.LegStartZ) * (tz - state.LegStartZ));
            double curRicochetSpeed = ArsenalBucklerPolicy.ComputeRicochetSpeed(state.BounceCount, legDist);
            ArsenalBucklerPolicy.ComputeHomingVelocity(
                curX, curY, curZ, tx, ty, tz,
                curRicochetSpeed,
                out double hvx, out double hvy, out double hvz);
            SetProjectileVelocity(proj, hvx, hvy, hvz);
            return true;
        }

        private static bool ChainNextTargetOrReturn(
            ulong projRaw,
            ProjectileData projData,
            ProjectileComponent* proj,
            BoomerangSimState state,
            long curTimeRaw,
            double curX, double curY, double curZ,
            double ownerX, double ownerZ,
            double heroMaxHp)
        {
            var tuning = ArsenalBucklerTuning.Current;
            if (state.BounceCount < tuning.MaxBounces &&
                ArsenalBucklerPolicy.SelectNextRicochetTarget(
                    curX, curY, curZ, ownerX, ownerZ,
                    state.LastHitEntityRaw, state.HitEntities, CandidateBuffer,
                    tuning.SearchRadius,
                    tuning.MaxOwnerRadius, out var next,
                    state.HitCountByEntity, tuning.MaxHitsPerEntity, heroMaxHp))
            {
                int nextHits = state.HitCountByEntity.TryGetValue(next.EntityRaw, out int hc) ? hc : 0;
                int nextOrder = state.UniqueOrderByEntity.TryGetValue(next.EntityRaw, out int uo) ? uo : state.UniqueEnemiesHit;
                BeginRicochetLeg(state, proj, curTimeRaw, next.EntityRaw, curX, curZ, nextHits);
                double hopDist = System.Math.Sqrt(
                    (next.X - curX) * (next.X - curX) +
                    (next.Z - curZ) * (next.Z - curZ));
                ApplyHpAwareStrike(projRaw, projData, state.BounceCount, proj->DamageId, nextOrder, nextHits,
                    next.CurrentHp, next.MaxHp, heroMaxHp, CandidateBuffer.Count, false, hopDist, !state.HasMainhandWeapon);
                double hopSpeed = ArsenalBucklerPolicy.ComputeRicochetSpeed(state.BounceCount, hopDist);
                ArsenalBucklerPolicy.ComputeHomingVelocity(
                    curX, curY, curZ, next.X, next.Y, next.Z,
                    hopSpeed,
                    out double vx, out double vy, out double vz);
                SetProjectileVelocity(proj, vx, vy, vz);
                return true;
            }

            TransitionToReturn(state, proj, curTimeRaw, curX, curZ);
            ApplyHpAwareStrike(projRaw, projData, state.BounceCount + 1, proj->DamageId, state.UniqueEnemiesHit, 0, 0.0, 0.0, heroMaxHp, CandidateBuffer.Count, true, 3.0, !state.HasMainhandWeapon);
            return false;
        }

        private static void AfterShouldMissileStop(ProjectileData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (__instance == null || __0 == null || !__1.IsValid ||
                    __instance.Guid.Value != ArsenalBucklerCatalog.BucklerThrowProjectileGuid)
                    return;

                EnsureComponentIndices();
                if (_projectileIdx <= 0 || _transformIdx <= 0 ||
                    !__0.Has(__1, _projectileIdx) || !__0.Has(__1, _transformIdx))
                    return;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _transformIdx);
                if (proj == null || projTf == null) return;

                if (!__0.IsVerified || __0.Game?.IsOffline != true) return;
                if (_flightDisabled || Quarantine.ContainsKey(__1.Raw)) return;
                var state = GetOrCreateSimState(__0, __1.Raw);
                if (state.Returning)
                {
                    // Never allow walls/ground slopes to trap the returning shield.
                    __result = false;
                    return;
                }

                if (!__result) return;

                // Outbound or ricocheting shield hit static geometry: bounce toward a nearby enemy if possible,
                // otherwise rebound directly back to the owner.
                long curTimeRaw = proj->StateTime.RawValue;
                double curX = projTf->RawPosition.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double curY = projTf->RawPosition.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double curZ = projTf->RawPosition.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double heroMaxHp = TryReadHealth(__0, proj->InstigatorRef, out _, out double hmHp) ? hmHp : 0.0;
                var tuning = ArsenalBucklerTuning.Current;
                if (RicochetEnabled && tuning.RicochetEnabled && _npcIdx > 0 && state.BounceCount < tuning.MaxBounces &&
                    TryGetEntityChestPosition(__0, proj->InstigatorRef, out var ownerChest))
                {
                    double ownerX = ownerChest.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double ownerZ = ownerChest.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    GatherHostileNpcCandidates(__0, proj->InstigatorRef, ownerX, ownerZ);
                    if (ChainNextTargetOrReturn(__1.Raw, __instance, proj, state, curTimeRaw, curX, curY, curZ, ownerX, ownerZ, heroMaxHp))
                    {
                        __result = false;
                        return;
                    }
                }

                TransitionToReturn(state, proj, curTimeRaw, curX, curZ);
                ApplyHpAwareStrike(__1.Raw, __instance, state.BounceCount + 1, proj->DamageId, state.UniqueEnemiesHit, 0, 0.0, 0.0, heroMaxHp, CandidateBuffer.Count, true, 3.0, !state.HasMainhandWeapon);
                if (TryGetEntityChestPosition(__0, proj->InstigatorRef, out var targetPos))
                {
                    if (ComputeReturnVelocity(projTf->RawPosition, targetPos, tuning.ReturnStartSpeed,
                            ArsenalBucklerCatalog.BoomerangCatchRadius, out var retVel))
                    {
                        state.Caught = true;
                        __result = true;
                        return;
                    }
                    proj->Velocity = retVel;
                }
                else
                {
                    proj->Velocity.X = FP.FromRaw(-proj->Velocity.X.RawValue);
                    proj->Velocity.Y = FP._0;
                    proj->Velocity.Z = FP.FromRaw(-proj->Velocity.Z.RawValue);
                }

                __result = false;
            }
            catch (Exception e) { ReportError("boomerang-wall-bounce", e); }
        }

        private static void GatherHostileNpcCandidates(Frame f, EntityRef owner, double ownerX, double ownerZ)
        {
            CandidateBuffer.Clear();
            if (!owner.IsValid || _npcIdx <= 0 || _transformIdx <= 0) return;

            _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _entityScanBuffer.Clear();
            f.GetAllEntityRefs(_entityScanBuffer);

            long aimHeightRaw = (long)System.Math.Round(ArsenalBucklerCatalog.EnemyAimHeightMeters * ArsenalBucklerCatalog.RawFpOne);
            var tuning = ArsenalBucklerTuning.Current;
            double maxScanSq = (tuning.MaxOwnerRadius + tuning.SearchRadius) *
                               (tuning.MaxOwnerRadius + tuning.SearchRadius);
            int count = _entityScanBuffer.Count;
            for (int i = 0; i < count; ++i)
            {
                var entity = _entityScanBuffer[i];
                if (!entity.IsValid || entity.Raw == owner.Raw) continue;
                if (!f.Has(entity, _npcIdx) || !f.Has(entity, _transformIdx)) continue;
                if (!AiUtils.ExistsAlive(f, entity) || !AiUtils.AreEnemies(f, owner, entity)) continue;

                var tf = (TransformComponent*)f.GetPointer(entity, _transformIdx);
                if (tf == null) continue;
                double x = tf->RawPosition.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double y = (tf->RawPosition.Y.RawValue + aimHeightRaw) / (double)ArsenalBucklerCatalog.RawFpOne;
                double z = tf->RawPosition.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double dx = x - ownerX;
                double dz = z - ownerZ;
                if (dx * dx + dz * dz > maxScanSq) continue;

                TryReadHealth(f, entity, out double curHp, out double maxHp);
                CandidateBuffer.Add(new RicochetCandidate(entity.Raw, x, y, z, curHp, maxHp));
            }
        }

        private static bool TryReadHealth(Frame f, EntityRef entity, out double amount, out double maxAmount)
        {
            amount = 0.0;
            maxAmount = 0.0;
            if (!_healthOffsetsValid || _healthIdx <= 0 || f == null || !entity.IsValid || !f.Has(entity, _healthIdx))
                return false;

            byte* ptr = (byte*)f.GetPointer(entity, _healthIdx);
            if (ptr == null) return false;
            long rawAmt = *(long*)(ptr + _healthAmountOffset);
            long rawMax = *(long*)(ptr + _healthMaxAmountOffset);
            amount = rawAmt / (double)ArsenalBucklerCatalog.RawFpOne;
            maxAmount = rawMax / (double)ArsenalBucklerCatalog.RawFpOne;
            return maxAmount > 0.0 && amount >= 0.0;
        }

        private static void RecordTargetHit(BoomerangSimState state, ulong targetRaw)
        {
            if (targetRaw == 0) return;
            state.LastHitEntityRaw = targetRaw;
            if (state.PendingDamageIdBump)
                state.ClearanceEntityRaw = targetRaw;
            state.HitEntities.Add(targetRaw);
            state.HitCountByEntity[targetRaw] = state.HitCountByEntity.TryGetValue(targetRaw, out int cnt) ? cnt + 1 : 1;
            if (!state.UniqueOrderByEntity.ContainsKey(targetRaw))
            {
                state.UniqueOrderByEntity[targetRaw] = state.UniqueEnemiesHit;
                state.UniqueEnemiesHit += 1;
            }
        }

        private static void StepPendingDamageIdBump(
            Frame f,
            ProjectileComponent* proj,
            BoomerangSimState state,
            long curTimeRaw,
            double curX,
            double curZ)
        {
            if (!state.PendingDamageIdBump) return;
            double refX = state.ClearanceOriginX;
            double refZ = state.ClearanceOriginZ;
            if (state.ClearanceEntityRaw != 0 &&
                TryGetEntityAimPosition(f, new EntityRef { Raw = state.ClearanceEntityRaw }, ArsenalBucklerCatalog.EnemyAimHeightMeters, out var clrPos))
            {
                refX = clrPos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                refZ = clrPos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            }
            double cdx = curX - refX;
            double cdz = curZ - refZ;
            double clrElapsed = (curTimeRaw - state.ClearanceStartTimeRaw) / (double)ArsenalBucklerCatalog.RawFpOne;
            if (cdx * cdx + cdz * cdz >= ArsenalBucklerCatalog.RicochetDamageIdClearanceRadius * ArsenalBucklerCatalog.RicochetDamageIdClearanceRadius ||
                clrElapsed >= ArsenalBucklerCatalog.RicochetDamageIdFallbackSeconds)
            {
                proj->DamageId += 1;
                state.PendingDamageIdBump = false;
            }
        }

        private static void EnsureMainhandWeaponBound(Frame f, ProjectileComponent* proj, BoomerangSimState state)
        {
            if (state.WeaponBound) return;
            proj->DamageFlags &= ~DamageFlags.IgnoreEntityBaseDamage;
            var mainhand = EquipmentAPI.GetEquippedMainhand(f, proj->InstigatorRef);
            if (mainhand.IsValid)
            {
                proj->FiringWeaponData = mainhand;
                state.HasMainhandWeapon = true;
            }
            else
            {
                state.HasMainhandWeapon = false;
            }
            state.WeaponBound = true;
        }

        private static void ApplyHpAwareStrike(
            ulong projRaw,
            ProjectileData projData,
            int bounceIndex,
            int damageId,
            int targetUniqueOrder,
            int targetHitCount,
            double targetCurrentHp,
            double targetMaxHp,
            double heroMaxHp,
            int packSize,
            bool isReturnLeg,
            double hitDistanceMeters = 3.0,
            bool useUnarmedFallback = false)
        {
            var strikes = projData?.StrikeDamageData;
            if (strikes == null || strikes.Length == 0) return;

            ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(
                bounceIndex, targetUniqueOrder, targetHitCount,
                targetCurrentHp, targetMaxHp, heroMaxHp, packSize, isReturnLeg,
                hitDistanceMeters, out double dmgMod, out double poise);

            var tuning = ArsenalBucklerTuning.Current;
            var d0 = strikes[0];
            d0.BaseDamage = useUnarmedFallback
                ? FP.FromRaw((long)System.Math.Round(tuning.UnarmedFallbackBaseDamage * ArsenalBucklerCatalog.RawFpOne))
                : FP._0;
            d0.DamageCompoundingPercentageModifier = FP.FromRaw((long)System.Math.Round(dmgMod * ArsenalBucklerCatalog.RawFpOne));
            d0.BasePoiseOffset = FP.FromRaw((long)System.Math.Round(poise * ArsenalBucklerCatalog.RawFpOne));
            strikes[0] = d0;

            if (projRaw != 0)
            {
                if (RecentHitContexts.Count > 64) RecentHitContexts.Clear();
                RecentHitContexts[projRaw] = new BoomerangHitContext(
                    bounceIndex, damageId, isReturnLeg, 1.0 + dmgMod, poise, hitDistanceMeters,
                    targetCurrentHp, targetMaxHp, Environment.TickCount64);
            }
        }

        private static void ArmDamageIdBump(BoomerangSimState state, ProjectileComponent* proj, long curTimeRaw, double curX, double curZ)
        {
            if (state.LastHitEntityRaw != 0)
            {
                state.PendingDamageIdBump = true;
                state.ClearanceEntityRaw = state.LastHitEntityRaw;
                state.ClearanceOriginX = curX;
                state.ClearanceOriginZ = curZ;
                state.ClearanceStartTimeRaw = curTimeRaw;
            }
            else
            {
                proj->DamageId += 1;
                state.PendingDamageIdBump = false;
            }
        }

        private static void BeginRicochetLeg(
            BoomerangSimState state,
            ProjectileComponent* proj,
            long curTimeRaw,
            ulong nextTargetRaw,
            double curX,
            double curZ,
            int revisitHits = 0)
        {
            state.Ricocheting = true;
            state.BounceCount += 1;
            state.TargetEntityRaw = nextTargetRaw;
            state.LegStartTimeRaw = curTimeRaw;
            state.LegStartX = curX;
            state.LegStartZ = curZ;
            state.EnteredTargetProximity = false;
            state.ProximityEnterTimeRaw = 0;

            // Keep DamageId shared across Pass-1 fresh enemies so clustered mobs do not trigger
            // a mid-pack bump into the next fresh enemy; bump once whenever entering a new hit pass.
            if (revisitHits > state.CurrentDamagePass)
            {
                state.CurrentDamagePass = revisitHits;
                ArmDamageIdBump(state, proj, curTimeRaw, curX, curZ);
            }
        }

        private static void TransitionToReturn(BoomerangSimState state, ProjectileComponent* proj, long curTimeRaw, double curX, double curZ)
        {
            state.Ricocheting = false;
            state.Returning = true;
            state.TargetEntityRaw = 0;
            state.EnteredTargetProximity = false;
            state.ProximityEnterTimeRaw = 0;
            if (curTimeRaw < state.TurnTimeRaw)
                state.TurnTimeRaw = curTimeRaw;

            // Solo-target throws bump once for the return catch; multi-enemy runs that already bumped
            // into pass 2 must not bump an extra time on return.
            if (state.CurrentDamagePass == 0 && (state.UniqueEnemiesHit <= 1 || state.BounceCount > 0))
            {
                state.CurrentDamagePass = 1;
                ArmDamageIdBump(state, proj, curTimeRaw, curX, curZ);
            }
        }

        private static void ResetRicochetState(BoomerangSimState state)
        {
            state.Ricocheting = false;
            state.BounceCount = 0;
            state.UniqueEnemiesHit = 0;
            state.TargetEntityRaw = 0;
            state.LastHitEntityRaw = 0;
            state.ClearanceEntityRaw = 0;
            state.PendingDamageIdBump = false;
            state.CurrentDamagePass = 0;
            state.WeaponBound = false;
            state.HasMainhandWeapon = false;
            state.EnteredTargetProximity = false;
            state.HasLegOrigin = false;
            state.LegStartTimeRaw = 0;
            state.ProximityEnterTimeRaw = 0;
            state.ClearanceStartTimeRaw = 0;
            state.HitEntities.Clear();
            state.HitCountByEntity.Clear();
            state.UniqueOrderByEntity.Clear();
        }

        private static void SetProjectileVelocity(ProjectileComponent* proj, double vx, double vy, double vz)
        {
            proj->Velocity = new FPVector3
            {
                X = FP.FromRaw((long)System.Math.Round(vx * ArsenalBucklerCatalog.RawFpOne)),
                Y = FP.FromRaw((long)System.Math.Round(vy * ArsenalBucklerCatalog.RawFpOne)),
                Z = FP.FromRaw((long)System.Math.Round(vz * ArsenalBucklerCatalog.RawFpOne)),
            };
        }

        private static BoomerangSimState GetOrCreateSimState(Frame f, ulong entityRaw)
        {
            if (!SimStates.TryGetValue(entityRaw, out var state))
            {
                if (SimStates.Count >= 64)
                    foreach (var raw in new List<ulong>(SimStates.Keys))
                        if (!EntityRefExtensions.ExistsAndNotPendingDestruction(new EntityRef { Raw = raw }, f)) SimStates.Remove(raw);
                state = new BoomerangSimState
                {
                    TurnTimeRaw = ArsenalBucklerCatalog.SecondsToRawFP(ArsenalBucklerCatalog.BoomerangOutboundSeconds),
                };
                SimStates[entityRaw] = state;
            }
            return state;
        }

        private static bool TryGetEntityChestPosition(Frame f, EntityRef entity, out FPVector3 chestPos) =>
            TryGetEntityAimPosition(f, entity, 1.0, out chestPos);

        private static bool TryGetEntityAimPosition(Frame f, EntityRef entity, double heightMeters, out FPVector3 aimPos)
        {
            aimPos = default;
            if (!entity.IsValid || _transformIdx <= 0 || !f.Has(entity, _transformIdx) ||
                !EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f))
                return false;

            var tf = (TransformComponent*)f.GetPointer(entity, _transformIdx);
            if (tf == null) return false;
            aimPos = new FPVector3
            {
                X = tf->RawPosition.X,
                Y = FP.FromRaw(tf->RawPosition.Y.RawValue + (long)System.Math.Round(heightMeters * ArsenalBucklerCatalog.RawFpOne)),
                Z = tf->RawPosition.Z,
            };
            return true;
        }

        private static bool ComputeReturnVelocity(
            FPVector3 currentPos,
            FPVector3 targetPos,
            double speed,
            double catchRadius,
            out FPVector3 velocity)
        {
            double dx = (targetPos.X.RawValue - currentPos.X.RawValue) / (double)ArsenalBucklerCatalog.RawFpOne;
            double dy = (targetPos.Y.RawValue - currentPos.Y.RawValue) / (double)ArsenalBucklerCatalog.RawFpOne;
            double dz = (targetPos.Z.RawValue - currentPos.Z.RawValue) / (double)ArsenalBucklerCatalog.RawFpOne;
            double distSq = dx * dx + dy * dy + dz * dz;
            if (distSq <= catchRadius * catchRadius || distSq <= 1e-6)
            {
                velocity = default;
                return true;
            }
            double invDist = speed / System.Math.Sqrt(distSq);
            velocity = new FPVector3
            {
                X = FP.FromRaw((long)System.Math.Round(dx * invDist * ArsenalBucklerCatalog.RawFpOne)),
                Y = FP.FromRaw((long)System.Math.Round(dy * invDist * ArsenalBucklerCatalog.RawFpOne)),
                Z = FP.FromRaw((long)System.Math.Round(dz * invDist * ArsenalBucklerCatalog.RawFpOne)),
            };
            return false;
        }

        private static void EnsureComponentIndices()
        {
            if (_projectileIdx <= 0)
                _projectileIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
            if (_transformIdx <= 0)
                _transformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (_npcIdx <= 0)
                _npcIdx = ComponentTypeId.GetComponentIndex("NpcComponent");
            if (_healthIdx <= 0)
                _healthIdx = ComponentTypeId.GetComponentIndex("HealthComponent");
            if (!_healthOffsetsResolved)
            {
                _healthOffsetsResolved = true;
                ResolveHealthFieldOffsets(ref _healthAmountOffset, ref _healthMaxAmountOffset, ref _healthOffsetsValid);
            }
        }

        private static void ReportError(string stage, Exception e) =>
            ArsenalMod.Error(stage, e);
    }
}
