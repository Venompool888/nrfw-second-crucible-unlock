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
        private sealed class BoomerangSimState
        {
            internal bool Returning;
            internal bool Caught;
            internal int StopFailures;
            internal long TurnTimeRaw;
            internal long LastStateTimeRaw;
        }

        private static readonly Dictionary<ulong, BoomerangSimState> SimStates = new();
        internal static void BeginSimulation()
        {
            SimStates.Clear();
            ResetRegistration();
        }

        // ---- Boomerang Simulation Hooks -------------------------------------------------------

        private static bool BeforeUpdateReleasedProjectile(ProjectileData __instance, Frame __0, EntityRef __1, FP __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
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
                if (SimStates.TryGetValue(__1.Raw, out state) && state.StopFailures >= 3) return false;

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
                long curTimeRaw = proj->StateTime.RawValue;
                if (curTimeRaw < state.LastStateTimeRaw)
                {
                    // Quantum predicted-frame rollback: re-derive phase cleanly from StateTime & TurnTime.
                    state.Caught = false;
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

                if (!state.Returning && curTimeRaw >= state.TurnTimeRaw)
                {
                    state.Returning = true;
                    proj->DamageId += 1;
                }

                if (!state.Returning)
                {
                    proj->Velocity.Y = FP._0;
                    return true;
                }

                if (!TryGetOwnerChestPosition(__0, proj->InstigatorRef, out var targetPos))
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                if (ComputeReturnVelocity(projTf->RawPosition, targetPos, ArsenalBucklerCatalog.BoomerangReturnSpeed,
                        ArsenalBucklerCatalog.BoomerangCatchRadius, out var retVel))
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                proj->Velocity = retVel;
            }
            catch (Exception e)
            {
                if (stopAttempted && ++state.StopFailures == 3)
                    _log("buckler stop quarantined entity=" + __1.Raw + " attempts=3; native update suppressed");
                ReportError("boomerang-sim", e);
            }

            return !stopAttempted;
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
                var state = GetOrCreateSimState(__0, __1.Raw);
                if (state.Returning)
                {
                    // Never allow walls/ground slopes to trap the returning shield.
                    __result = false;
                    return;
                }

                if (!__result) return;

                // Outbound shield hit static geometry: bounce back immediately as a boomerang return!
                state.Returning = true;
                if (proj->StateTime.RawValue < state.TurnTimeRaw)
                    state.TurnTimeRaw = proj->StateTime.RawValue;
                proj->DamageId += 1;

                if (TryGetOwnerChestPosition(__0, proj->InstigatorRef, out var targetPos))
                {
                    if (ComputeReturnVelocity(projTf->RawPosition, targetPos, ArsenalBucklerCatalog.BoomerangReturnSpeed,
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

        private static bool TryGetOwnerChestPosition(Frame f, EntityRef owner, out FPVector3 chestPos)
        {
            chestPos = default;
            if (!owner.IsValid || _transformIdx <= 0 || !f.Has(owner, _transformIdx) ||
                !EntityRefExtensions.ExistsAndNotPendingDestruction(owner, f))
                return false;

            var tf = (TransformComponent*)f.GetPointer(owner, _transformIdx);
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
        }

        private static void ReportError(string stage, Exception e) =>
            ArsenalMod.Error(stage, e);
    }
}
