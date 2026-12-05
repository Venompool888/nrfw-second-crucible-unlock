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
        internal static volatile bool RicochetEnabled = true;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _entityScanBuffer;
        private static readonly List<RicochetCandidate> CandidateBuffer = new(32);

        private sealed class BoomerangSimState
        {
            internal bool Returning;
            internal bool Caught;
            internal bool HasOutboundDir;
            internal bool Ricocheting;
            internal bool EnteredTargetProximity;
            internal bool HasLegOrigin;
            internal double OutboundDirX;
            internal double OutboundDirZ;
            internal double LegStartX;
            internal double LegStartZ;
            internal int StopFailures;
            internal int BounceCount;
            internal long TurnTimeRaw;
            internal long LastStateTimeRaw;
            internal long LegStartTimeRaw;
            internal ulong TargetEntityRaw;
            internal ulong LastHitEntityRaw;
            internal readonly HashSet<ulong> HitEntities = new();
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

        internal static void BeginSimulation()
        {
            _flightDisabled = false;
            _quarantineLogs = 0;
            _quarantineFrames = 0;
            Quarantine.Clear();
            SimStates.Clear();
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

                if (!state.Returning && !state.Ricocheting && curTimeRaw >= state.TurnTimeRaw)
                {
                    TransitionToReturn(state, proj, curTimeRaw);
                    ApplyDynamicStrike(__instance, state.BounceCount + 1, 4.0, 0.28, ArsenalBucklerCatalog.BoomerangReturnSpeed);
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
                double curX = projTf->RawPosition.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double curY = projTf->RawPosition.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double curZ = projTf->RawPosition.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double tgtX = targetPos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double tgtY = targetPos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double tgtZ = targetPos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;

                if (!state.HasLegOrigin)
                {
                    state.HasLegOrigin = true;
                    state.LegStartX = curX;
                    state.LegStartZ = curZ;
                    ApplyDynamicStrike(__instance, 0, 0.0, 0.25, ArsenalBucklerCatalog.BoomerangOutboundStartSpeed);
                }

                if (RicochetEnabled && !state.Returning &&
                    TryStepRicochet(__instance, __0, proj, state, curTimeRaw, stateTimeSec, curX, curY, curZ, tgtX, tgtZ))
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
            ProjectileData projData,
            Frame f,
            ProjectileComponent* proj,
            BoomerangSimState state,
            long curTimeRaw,
            double stateTimeSec,
            double curX, double curY, double curZ,
            double ownerX, double ownerZ)
        {
            if (_npcIdx <= 0) return false;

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
                    TryGetEntityChestPosition(f, new EntityRef { Raw = state.TargetEntityRaw }, out var lockPos))
                {
                    double lx = lockPos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double ly = lockPos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double lz = lockPos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double elapsed = (curTimeRaw - state.LegStartTimeRaw) / (double)ArsenalBucklerCatalog.RawFpOne;
                    if (ArsenalBucklerPolicy.HasPassedThroughTarget(
                            curX, curY, curZ, curVx, curVy, curVz, lx, ly, lz,
                            elapsed, state.EnteredTargetProximity,
                            ArsenalBucklerCatalog.RicochetHitCoreRadius,
                            ArsenalBucklerCatalog.RicochetHitPassRadius,
                            ArsenalBucklerCatalog.RicochetMinLegSeconds, out bool nowProx))
                    {
                        hitRaw = state.TargetEntityRaw;
                    }
                    else
                    {
                        state.EnteredTargetProximity = nowProx;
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
                    state.LastHitEntityRaw = hitRaw;
                    state.HitEntities.Add(hitRaw);
                    if (ChainNextTargetOrReturn(projData, proj, state, curTimeRaw, curX, curY, curZ, ownerX, ownerZ))
                        return true;
                    return false; // transitioned to smooth boomerang return
                }

                // Gentle forward-cone lock on early outbound so throws into a pack initiate ricochets reliably.
                if (state.TargetEntityRaw == 0 && stateTimeSec < ArsenalBucklerCatalog.BoomerangTurnStartSeconds &&
                    ArsenalBucklerPolicy.SelectInitialForwardTarget(
                        curX, curY, curZ, state.OutboundDirX, state.OutboundDirZ, ownerX, ownerZ,
                        CandidateBuffer, ArsenalBucklerCatalog.RicochetOutboundAssistRadius,
                        ArsenalBucklerCatalog.RicochetMaxOwnerRadius,
                        ArsenalBucklerCatalog.RicochetOutboundAssistMinDot, out var initialTarget))
                {
                    state.TargetEntityRaw = initialTarget.EntityRaw;
                    state.EnteredTargetProximity = false;
                    state.LegStartTimeRaw = curTimeRaw;
                    state.LegStartX = curX;
                    state.LegStartZ = curZ;
                    double legDist = System.Math.Sqrt((initialTarget.X - curX) * (initialTarget.X - curX) + (initialTarget.Z - curZ) * (initialTarget.Z - curZ));
                    ApplyDynamicStrike(projData, 0, legDist, 0.25, ArsenalBucklerCatalog.RicochetOutboundAssistSpeed);
                }

                if (state.TargetEntityRaw != 0 &&
                    TryGetEntityChestPosition(f, new EntityRef { Raw = state.TargetEntityRaw }, out var chasePos))
                {
                    double cx = chasePos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double cy = chasePos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double cz = chasePos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    ArsenalBucklerPolicy.ComputeHomingVelocity(
                        curX, curY, curZ, cx, cy, cz,
                        ArsenalBucklerCatalog.RicochetOutboundAssistSpeed,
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
                         TryGetEntityChestPosition(f, targetRef, out chainPos);

            if (!alive || legElapsed > ArsenalBucklerCatalog.RicochetMaxLegSeconds)
            {
                GatherHostileNpcCandidates(f, proj->InstigatorRef, ownerX, ownerZ);
                if (state.BounceCount < ArsenalBucklerCatalog.RicochetMaxBounces &&
                    ArsenalBucklerPolicy.SelectNextRicochetTarget(
                        curX, curY, curZ, ownerX, ownerZ,
                        state.TargetEntityRaw, state.HitEntities, CandidateBuffer,
                        ArsenalBucklerCatalog.RicochetSearchRadius,
                        ArsenalBucklerCatalog.RicochetMaxOwnerRadius, out var replacement))
                {
                    state.TargetEntityRaw = replacement.EntityRaw;
                    state.LegStartTimeRaw = curTimeRaw;
                    state.LegStartX = curX;
                    state.LegStartZ = curZ;
                    state.EnteredTargetProximity = false;
                    ArsenalBucklerPolicy.ComputeHomingVelocity(
                        curX, curY, curZ, replacement.X, replacement.Y, replacement.Z,
                        ArsenalBucklerCatalog.RicochetSpeed, out double rvx, out double rvy, out double rvz);
                    SetProjectileVelocity(proj, rvx, rvy, rvz);
                    return true;
                }

                TransitionToReturn(state, proj, curTimeRaw);
                ApplyDynamicStrike(projData, state.BounceCount + 1, 4.0, System.Math.Max(0.15, legElapsed), ArsenalBucklerCatalog.BoomerangReturnSpeed);
                return false;
            }

            double tx = chainPos.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            double ty = chainPos.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            double tz = chainPos.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
            if (ArsenalBucklerPolicy.HasPassedThroughTarget(
                    curX, curY, curZ, curVx, curVy, curVz, tx, ty, tz,
                    legElapsed, state.EnteredTargetProximity,
                    ArsenalBucklerCatalog.RicochetHitCoreRadius,
                    ArsenalBucklerCatalog.RicochetHitPassRadius,
                    ArsenalBucklerCatalog.RicochetMinLegSeconds, out bool nowInProximity))
            {
                state.LastHitEntityRaw = state.TargetEntityRaw;
                state.HitEntities.Add(state.TargetEntityRaw);
                GatherHostileNpcCandidates(f, proj->InstigatorRef, ownerX, ownerZ);
                if (ChainNextTargetOrReturn(projData, proj, state, curTimeRaw, curX, curY, curZ, ownerX, ownerZ))
                    return true;
                return false;
            }

            state.EnteredTargetProximity = nowInProximity;
            ArsenalBucklerPolicy.ComputeHomingVelocity(
                curX, curY, curZ, tx, ty, tz,
                ArsenalBucklerCatalog.RicochetSpeed,
                out double hvx, out double hvy, out double hvz);
            SetProjectileVelocity(proj, hvx, hvy, hvz);
            return true;
        }

        private static bool ChainNextTargetOrReturn(
            ProjectileData projData,
            ProjectileComponent* proj,
            BoomerangSimState state,
            long curTimeRaw,
            double curX, double curY, double curZ,
            double ownerX, double ownerZ)
        {
            double legDur = System.Math.Max(0.10, (curTimeRaw - state.LegStartTimeRaw) / (double)ArsenalBucklerCatalog.RawFpOne);
            if (state.BounceCount < ArsenalBucklerCatalog.RicochetMaxBounces &&
                ArsenalBucklerPolicy.SelectNextRicochetTarget(
                    curX, curY, curZ, ownerX, ownerZ,
                    state.LastHitEntityRaw, state.HitEntities, CandidateBuffer,
                    ArsenalBucklerCatalog.RicochetSearchRadius,
                    ArsenalBucklerCatalog.RicochetMaxOwnerRadius, out var next))
            {
                double nextDist = System.Math.Sqrt((next.X - curX) * (next.X - curX) + (next.Z - curZ) * (next.Z - curZ));
                BeginRicochetLeg(state, proj, curTimeRaw, next.EntityRaw, curX, curZ);
                ApplyDynamicStrike(projData, state.BounceCount, nextDist, legDur, ArsenalBucklerCatalog.RicochetSpeed);
                ArsenalBucklerPolicy.ComputeHomingVelocity(
                    curX, curY, curZ, next.X, next.Y, next.Z,
                    ArsenalBucklerCatalog.RicochetSpeed,
                    out double vx, out double vy, out double vz);
                SetProjectileVelocity(proj, vx, vy, vz);
                return true;
            }

            TransitionToReturn(state, proj, curTimeRaw);
            ApplyDynamicStrike(projData, state.BounceCount + 1, 4.0, legDur, ArsenalBucklerCatalog.BoomerangReturnSpeed);
            return false;
        }

        private static void AfterShouldMissileStop(ProjectileData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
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
                if (RicochetEnabled && _npcIdx > 0 && state.BounceCount < ArsenalBucklerCatalog.RicochetMaxBounces &&
                    TryGetEntityChestPosition(__0, proj->InstigatorRef, out var ownerChest))
                {
                    double curX = projTf->RawPosition.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double curY = projTf->RawPosition.Y.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double curZ = projTf->RawPosition.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double ownerX = ownerChest.X.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    double ownerZ = ownerChest.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                    GatherHostileNpcCandidates(__0, proj->InstigatorRef, ownerX, ownerZ);
                    if (ChainNextTargetOrReturn(__instance, proj, state, curTimeRaw, curX, curY, curZ, ownerX, ownerZ))
                    {
                        __result = false;
                        return;
                    }
                }

                TransitionToReturn(state, proj, curTimeRaw);
                ApplyDynamicStrike(__instance, state.BounceCount + 1, 4.0, 0.25, ArsenalBucklerCatalog.BoomerangReturnSpeed);
                if (TryGetEntityChestPosition(__0, proj->InstigatorRef, out var targetPos))
                {
                    if (ComputeReturnVelocity(projTf->RawPosition, targetPos, ArsenalBucklerCatalog.BoomerangReturnStartSpeed,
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

            double maxScanSq = (ArsenalBucklerCatalog.RicochetMaxOwnerRadius + ArsenalBucklerCatalog.RicochetSearchRadius) *
                               (ArsenalBucklerCatalog.RicochetMaxOwnerRadius + ArsenalBucklerCatalog.RicochetSearchRadius);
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
                double y = (tf->RawPosition.Y.RawValue + ArsenalBucklerCatalog.RawFpOne) / (double)ArsenalBucklerCatalog.RawFpOne;
                double z = tf->RawPosition.Z.RawValue / (double)ArsenalBucklerCatalog.RawFpOne;
                double dx = x - ownerX;
                double dz = z - ownerZ;
                if (dx * dx + dz * dz > maxScanSq) continue;

                CandidateBuffer.Add(new RicochetCandidate(entity.Raw, x, y, z));
            }
        }

        private static void ApplyDynamicStrike(ProjectileData projData, int bounceIndex, double legDistanceMeters, double legDurationSec, double speedMps)
        {
            var strikes = projData?.StrikeDamageData;
            if (strikes == null || strikes.Length == 0) return;

            ArsenalBucklerPolicy.ComputeDynamicRicochetStrike(
                bounceIndex, legDistanceMeters, legDurationSec, speedMps,
                out double dmgMod, out double poise);

            var d0 = strikes[0];
            d0.DamageCompoundingPercentageModifier = FP.FromRaw((long)System.Math.Round(dmgMod * ArsenalBucklerCatalog.RawFpOne));
            d0.BasePoiseOffset = FP.FromRaw((long)System.Math.Round(poise * ArsenalBucklerCatalog.RawFpOne));
            strikes[0] = d0;
        }

        private static void BeginRicochetLeg(BoomerangSimState state, ProjectileComponent* proj, long curTimeRaw, ulong nextTargetRaw, double curX, double curZ)
        {
            state.Ricocheting = true;
            state.BounceCount += 1;
            state.TargetEntityRaw = nextTargetRaw;
            state.LegStartTimeRaw = curTimeRaw;
            state.LegStartX = curX;
            state.LegStartZ = curZ;
            state.EnteredTargetProximity = false;
            proj->DamageId += 1;
        }

        private static void TransitionToReturn(BoomerangSimState state, ProjectileComponent* proj, long curTimeRaw)
        {
            state.Ricocheting = false;
            state.Returning = true;
            state.TargetEntityRaw = 0;
            state.EnteredTargetProximity = false;
            if (curTimeRaw < state.TurnTimeRaw)
                state.TurnTimeRaw = curTimeRaw;
            proj->DamageId += 1;
        }

        private static void ResetRicochetState(BoomerangSimState state)
        {
            state.Ricocheting = false;
            state.BounceCount = 0;
            state.TargetEntityRaw = 0;
            state.LastHitEntityRaw = 0;
            state.EnteredTargetProximity = false;
            state.HasLegOrigin = false;
            state.LegStartTimeRaw = 0;
            state.HitEntities.Clear();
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

        private static bool TryGetEntityChestPosition(Frame f, EntityRef entity, out FPVector3 chestPos)
        {
            chestPos = default;
            if (!entity.IsValid || _transformIdx <= 0 || !f.Has(entity, _transformIdx) ||
                !EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f))
                return false;

            var tf = (TransformComponent*)f.GetPointer(entity, _transformIdx);
            if (tf == null) return false;
            chestPos = new FPVector3
            {
                X = tf->RawPosition.X,
                Y = FP.FromRaw(tf->RawPosition.Y.RawValue + ArsenalBucklerCatalog.RawFpOne),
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
        }

        private static void ReportError(string stage, Exception e) =>
            ArsenalMod.Error(stage, e);
    }
}
