using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace TestRoom
{
    internal static unsafe class TestRoomGeometryBuilder
    {
        private static int _transformIdx = -1;
        private static int _physicsIdx = -1;
        private static int _physicsFlagsIdx = -1;

        private static int ResolveIndex(ref int cached, string name)
        {
            if (cached > 0) return cached;
            int idx = ComponentTypeId.GetComponentIndex(name);
            if (idx > 0) cached = idx;
            return idx;
        }

        internal static bool EnsureComponentIndicesResolved()
        {
            int t = ResolveIndex(ref _transformIdx, "TransformComponent");
            int p = ResolveIndex(ref _physicsIdx, "PhysicsComponent");
            int pf = ResolveIndex(ref _physicsFlagsIdx, "PhysicsFlagsComponent");
            return t > 0 && p > 0 && pf > 0;
        }

        internal static bool TryBuildRoomPhysicsGeometry(
            Frame frame,
            TestRoomLayoutPlan plan,
            float anchorX,
            float anchorY,
            float anchorZ,
            RoomOwnershipRegistry registry,
            out string failureReason,
            ulong activeHeroRaw = 0UL)
        {
            failureReason = "";
            if (frame == null || plan == null || plan.Boxes == null || registry == null)
            {
                failureReason = "null frame, plan, or ownership registry";
                return false;
            }

            if (!EnsureComponentIndicesResolved())
            {
                failureReason = "ComponentTypeId lookup failed for Transform/Physics/PhysicsFlags";
                TestRoomMod.Error("[geometry] " + failureReason);
                return false;
            }

            int solidLayer = ResolveLevelCollisionLayer();
            var createdThisPass = new List<EntityRef>(plan.Boxes.Length);

            for (int i = 0; i < plan.Boxes.Length; i++)
            {
                GeometryBoxSpec spec = plan.Boxes[i];
                if (!spec.IsSolidCollider) continue;

                if (!TryCreateStaticBoxCollider(
                    frame, spec, anchorX, anchorY, anchorZ, solidLayer, registry, out EntityRef entity, out string boxError, activeHeroRaw))
                {
                    if (entity.IsValid) createdThisPass.Add(entity);
                    failureReason = "box '" + spec.Id + "' failed: " + boxError;
                    TestRoomMod.Error("[geometry] transactional build aborted (" + failureReason + "); rolling back " + createdThisPass.Count + " boxes.");

                    for (int r = createdThisPass.Count - 1; r >= 0; r--)
                    {
                        EntityRef roll = createdThisPass[r];
                        registry.MarkPendingCleanup(roll.Raw);
                        if (registry.TryGet(roll.Raw, out OwnedEntityEntry rollEntry))
                            CleanupGeometryEntity(frame, rollEntry, registry);
                        else
                            CleanupGeometryEntity(frame, new OwnedEntityEntry(roll.Raw, OwnedEntityKind.StaticGeometry, 0UL, OwnedEntityLifecycleStage.PendingCleanup, cleanupStage: GeometryCleanupStage.Allocated), registry);
                    }
                    return false;
                }

                createdThisPass.Add(entity);
            }

            TestRoomMod.Log("[geometry] registered " + createdThisPass.Count + " static Quantum PhysicsComponent boxes at layer=" + solidLayer);
            return true;
        }

        private sealed unsafe class NativeGeometryCleanupOps : IGeometryCleanupOps
        {
            private readonly Frame _frame;
            public NativeGeometryCleanupOps(Frame frame) => _frame = frame;

            public bool? TryEntityExists(ulong entityRaw)
            {
                if (_frame == null || entityRaw == 0UL) return null;
                try { return _frame.Exists(new EntityRef { Raw = entityRaw }); }
                catch { return null; }
            }

            public GeometryStepOutcome TryRemoveFromStaticBroadphase(ulong entityRaw)
            {
                if (_frame == null || entityRaw == 0UL) return GeometryStepOutcome.FailedOrUnavailable;
                var entity = new EntityRef { Raw = entityRaw };
                try
                {
                    int physIdx = ResolveIndex(ref _physicsIdx, "PhysicsComponent");
                    if (physIdx <= 0)
                        return GeometryStepOutcome.FailedOrUnavailable;
                    if (!_frame.Has(entity, physIdx))
                        return GeometryStepOutcome.AlreadyAbsent;

                    var phys = (PhysicsComponent*)_frame.GetPointer(entity, physIdx);
                    if (phys == null || !phys->IsCorrectlyInitialized(_frame))
                        return GeometryStepOutcome.FailedOrUnavailable;

                    phys->RemoveFromStaticBP(_frame, entity);
                    return GeometryStepOutcome.Confirmed;
                }
                catch (Exception ex)
                {
                    TestRoomMod.Warn("[geometry] RemoveFromStaticBP failed entity=" + entityRaw + ": " + ex.Message);
                    return GeometryStepOutcome.FailedOrUnavailable;
                }
            }

            public GeometryStepOutcome TryDisablePhysicsFlags(ulong entityRaw)
            {
                if (_frame == null || entityRaw == 0UL) return GeometryStepOutcome.FailedOrUnavailable;
                var entity = new EntityRef { Raw = entityRaw };
                try
                {
                    int pfIdx = ResolveIndex(ref _physicsFlagsIdx, "PhysicsFlagsComponent");
                    if (pfIdx <= 0)
                        return GeometryStepOutcome.FailedOrUnavailable;
                    if (!_frame.Has(entity, pfIdx))
                        return GeometryStepOutcome.AlreadyAbsent;

                    var pf = (PhysicsFlagsComponent*)_frame.GetPointer(entity, pfIdx);
                    if (pf == null)
                        return GeometryStepOutcome.FailedOrUnavailable;

                    pf->Disable(_frame);
                    return GeometryStepOutcome.Confirmed;
                }
                catch (Exception ex)
                {
                    TestRoomMod.Warn("[geometry] PhysicsFlags.Disable failed entity=" + entityRaw + ": " + ex.Message);
                    return GeometryStepOutcome.FailedOrUnavailable;
                }
            }

            public GeometryDestroyOutcome TryRequestDestroy(ulong entityRaw)
            {
                if (_frame == null || entityRaw == 0UL) return GeometryDestroyOutcome.Failed;
                var entity = new EntityRef { Raw = entityRaw };
                try
                {
                    if (!_frame.Exists(entity))
                        return GeometryDestroyOutcome.AlreadyGone;

                    if (!EntityRefExtensions.ExistsAndNotPendingDestruction(entity, _frame))
                        return GeometryDestroyOutcome.QueuedOrPending;

                    DestroyResult res = _frame.Destroy(entity);
                    return res switch
                    {
                        DestroyResult.EntityDoesNotExist => GeometryDestroyOutcome.AlreadyGone,
                        DestroyResult.DestructionAlreadyPending => GeometryDestroyOutcome.QueuedOrPending,
                        DestroyResult.DestructionQueued => GeometryDestroyOutcome.QueuedOrPending,
                        _ => GeometryDestroyOutcome.Failed,
                    };
                }
                catch (Exception ex)
                {
                    TestRoomMod.Warn("[geometry] Frame.Destroy failed entity=" + entityRaw + ": " + ex.Message);
                    return GeometryDestroyOutcome.Failed;
                }
            }
        }

        // R4-P0-02: Delegates strictly to shared GeometryCleanupProtocol so production & fault-injection tests enforce identical stage rules.
        internal static void CleanupGeometryEntity(Frame frame, OwnedEntityEntry entry, RoomOwnershipRegistry registry)
        {
            if (entry.EntityRaw == 0UL)
                return;
            if (frame == null)
            {
                registry?.MarkPendingCleanup(entry.EntityRaw);
                return;
            }
            GeometryCleanupProtocol.Execute(entry, registry, new NativeGeometryCleanupOps(frame));
        }

        private static bool TryCreateStaticBoxCollider(
            Frame frame,
            GeometryBoxSpec spec,
            float anchorX,
            float anchorY,
            float anchorZ,
            int solidLayer,
            RoomOwnershipRegistry registry,
            out EntityRef entity,
            out string error,
            ulong activeHeroRaw = 0UL)
        {
            error = "";
            entity = default;

            HashSet<ulong> confirmedAbsentHeroes = AllocationAdmissionPolicy.SnapshotConfirmedAbsentHistoricalHeroes(
                registry,
                activeHeroRaw,
                h =>
                {
                    var hr = new EntityRef { Raw = h };
                    return hr.IsValid && frame.Exists(hr);
                });

            try
            {
                entity = frame.Create();
            }
            catch (Exception e)
            {
                error = "Frame.Create threw " + e.GetType().Name + ": " + e.Message;
                return false;
            }

            if (!entity.IsValid)
            {
                error = "Frame.Create returned invalid EntityRef";
                entity = default;
                return false;
            }

            // R3-P0-03, R31-P1-01, R32-P1-01 & R33-P1-01: Admit provisional geometry via provenance-aware allocation protocol.
            AllocationAdmissionOutcome geomAllocOutcome = AllocationAdmissionPolicy.AdmitProvisionalAllocation(
                entity.Raw,
                OwnedEntityKind.StaticGeometry,
                activeHeroRaw,
                registry,
                confirmedAbsentHeroes.Contains(entity.Raw),
                cleanupEntry =>
                {
                    CleanupGeometryEntity(frame, cleanupEntry, registry);
                    if (registry != null && registry.TryGet(cleanupEntry.EntityRaw, out _))
                        return false;
                    try
                    {
                        var checkRef = new EntityRef { Raw = cleanupEntry.EntityRaw };
                        return !checkRef.IsValid || !frame.Exists(checkRef);
                    }
                    catch
                    {
                        return false;
                    }
                });
            if (geomAllocOutcome != AllocationAdmissionOutcome.Admitted)
            {
                error = geomAllocOutcome == AllocationAdmissionOutcome.RejectedProtectedHeroCollision
                    ? "provisional geometry collided with protected hero"
                    : "provisional geometry registration rejected";
                entity = default;
                return false;
            }

            try
            {
                if (!frame.Exists(entity))
                {
                    error = "newly created EntityRef does not exist";
                    registry.ConfirmDestroyed(entity.Raw);
                    entity = default;
                    return false;
                }

                void* txAdd = null;
                frame.Add(entity, _transformIdx, out txAdd);
                void* pfAdd = null;
                frame.Add(entity, _physicsFlagsIdx, out pfAdd);
                void* physAdd = null;
                frame.Add(entity, _physicsIdx, out physAdd);

                if (!frame.Has(entity, _transformIdx) ||
                    !frame.Has(entity, _physicsFlagsIdx) ||
                    !frame.Has(entity, _physicsIdx))
                {
                    error = "missing one or more components after Frame.Add";
                    registry.MarkPendingCleanup(entity.Raw);
                    return false;
                }

                var tx = (TransformComponent*)frame.GetPointer(entity, _transformIdx);
                if (tx == null)
                {
                    error = "null TransformComponent pointer";
                    registry.MarkPendingCleanup(entity.Raw);
                    return false;
                }

                tx->RawPosition = new FPVector3
                {
                    X = ToFp(anchorX + spec.Dx),
                    Y = ToFp(anchorY + spec.Dy),
                    Z = ToFp(anchorZ + spec.Dz),
                };
                tx->Has3DRotation = true;
                var rawQuat = new FPQuaternion
                {
                    X = ToFp(spec.QuatX),
                    Y = ToFp(spec.QuatY),
                    Z = ToFp(spec.QuatZ),
                    W = ToFp(spec.QuatW),
                };
                tx->RotationQuat = rawQuat.Normalized;

                var pf = (PhysicsFlagsComponent*)frame.GetPointer(entity, _physicsFlagsIdx);
                if (pf == null)
                {
                    error = "null PhysicsFlagsComponent pointer";
                    registry.MarkPendingCleanup(entity.Raw);
                    return false;
                }
                pf->SetEnable(frame, true);
                pf->IsNotClimbable = spec.MaterialRole != BoxMaterialRole.ClimbLedge
                                  && spec.MaterialRole != BoxMaterialRole.PlatformDeck;

                var phys = (PhysicsComponent*)frame.GetPointer(entity, _physicsIdx);
                if (phys == null)
                {
                    error = "null PhysicsComponent pointer prior to Init";
                    registry.MarkPendingCleanup(entity.Raw);
                    return false;
                }
                phys->OwnerEntityRef = entity;

                var shape = new PhysicsShapeConfig
                {
                    ColliderType = PhysicsColliderType.Box,
                    BoxExtents = new FPVector3
                    {
                        X = ToFp(spec.HalfX),
                        Y = ToFp(spec.HalfY),
                        Z = ToFp(spec.HalfZ),
                    },
                    Center = default,
                    PlaceBottomOnGround = false,
                    HandleDeepPenetration = true,
                };

                phys->Init(frame, ref shape, solidLayer, isTrigger: false, isArticulated: false);

                phys = (PhysicsComponent*)frame.GetPointer(entity, _physicsIdx);
                if (phys == null)
                {
                    error = "null PhysicsComponent pointer after Init";
                    registry.MarkPendingCleanup(entity.Raw);
                    return false;
                }

                // R4-P0-02: Mark BroadphaseAttempted BEFORE UpdateInStaticBroadphase and BroadphaseRegistered ONLY AFTER success!
                registry.SetCleanupStage(entity.Raw, GeometryCleanupStage.BroadphaseAttempted);
                phys->UpdateInStaticBroadphase(frame, entity, true);
                registry.SetCleanupStage(entity.Raw, GeometryCleanupStage.BroadphaseRegistered);

                phys = (PhysicsComponent*)frame.GetPointer(entity, _physicsIdx);
                if (phys == null || !phys->IsCorrectlyInitialized(frame))
                {
                    error = "PhysicsComponent.IsCorrectlyInitialized returned false";
                    registry.MarkPendingCleanup(entity.Raw);
                    return false;
                }

                if (!registry.TryRegister(entity.Raw, OwnedEntityKind.StaticGeometry, parentPawnRaw: 0UL, provisional: false, hasBroadphase: true))
                {
                    error = "final geometry registration rejected";
                    if (registry.IsProtectedHeroInActiveOrMatchingArchive(entity.Raw) || (activeHeroRaw != 0UL && entity.Raw == activeHeroRaw))
                        entity = default;
                    else
                        registry.MarkPendingCleanup(entity.Raw);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                registry.MarkPendingCleanup(entity.Raw);
                return false;
            }
        }

        private static int ResolveLevelCollisionLayer()
        {
            try
            {
                int layer = LayersUtils.LevelCollision;
                if (layer >= 0 && layer < 32) return layer;
                layer = LayersUtils.Solids;
                if (layer >= 0 && layer < 32) return layer;
            }
            catch { }
            return 0;
        }

        internal static FP ToFp(float v) => new FP { RawValue = (long)Math.Round((double)v * 65536.0) };
    }
}
