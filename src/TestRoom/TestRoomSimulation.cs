using System;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace TestRoom
{
    internal static unsafe class TestRoomSimulation
    {
        private sealed class PresentationSink : ITestRoomPresentationSink
        {
            public void EnqueueViewBuild(RoomRenderBuildCommand cmd) => TestRoomViews.EnqueueBuildRoom(cmd);
            public void EnqueueViewRetire(int gen, string reason) => TestRoomViews.EnqueueRetireRoom(gen, reason);
            public void EnqueueAudioCommand(bool isStopAll, int gen, uint eventId)
            {
                if (isStopAll) TestRoomViews.EnqueueStopRoomAudio(gen);
                else if (eventId != 0u) TestRoomViews.EnqueueAudioCue(gen, eventId);
            }
            public void PublishRenderAndHud(RoomRenderUpdateSnapshot renderUpdate, RoomHudSnapshot hud)
            {
                _ = hud;
                if (renderUpdate != null) TestRoomViews.EnqueueRenderUpdate(renderUpdate);
            }
            public void LogInfo(string msg) => TestRoomMod.Log(msg);
            public void LogWarn(string msg) => TestRoomMod.Warn(msg);
            public void LogError(string msg) => TestRoomMod.Error(msg);
        }

        // Per-tick immutable frame binding (R3-P0-02): no singleton shared Frame/PlayerRef state across callbacks.
        private sealed class FrameBoundNativeBridge : ITestRoomNativeBridge
        {
            private readonly Frame _frame;
            private readonly PlayerRef _playerRef;
            private readonly ulong _heroRaw;

            public FrameBoundNativeBridge(Frame frame, PlayerRef playerRef, ulong heroRaw)
            {
                _frame = frame;
                _playerRef = playerRef;
                _heroRaw = heroRaw;
            }

            public bool EntityExists(ulong entityRaw)
            {
                if (_frame == null || entityRaw == 0UL) return false;
                var e = new EntityRef { Raw = entityRaw };
                return e.IsValid && _frame.Exists(e);
            }

            public bool TryCaptureHostFloor(HostChunkSpec host, float heroX, float heroY, float heroZ, out float anchorX, out float anchorY, out float anchorZ, out bool anchorNav)
            {
                anchorX = heroX;
                anchorY = heroY;
                anchorZ = heroZ;
                anchorNav = false;
                if (_frame == null) return false;

                FPVector3 snapped = SpawningAPI.SnapPositionToGround(_frame, MakeFPVector3(heroX, heroY + 1.5f, heroZ));
                float snappedY = (float)(snapped.Y.RawValue / 65536.0);
                if (MathF.Abs(snappedY - heroY) <= 6.0f)
                    anchorY = snappedY;

                RuntimeNavigationData nav = NavMeshAPI.GetActiveNavMeshFor(_frame, MakeFPVector3(anchorX, anchorY, anchorZ), false);
                anchorNav = nav != null && nav.IsValid;
                return true;
            }

            public bool CheckNavAtPoint(float x, float y, float z)
            {
                if (_frame == null) return false;
                RuntimeNavigationData nav = NavMeshAPI.GetActiveNavMeshFor(_frame, MakeFPVector3(x, y, z), false);
                return nav != null && nav.IsValid;
            }

            public bool TryBuildGeometry(TestRoomLayoutPlan plan, float ax, float ay, float az, RoomOwnershipRegistry reg, out string failReason)
            {
                if (_frame == null)
                {
                    failReason = "no active simulation frame";
                    return false;
                }
                return TestRoomGeometryBuilder.TryBuildRoomPhysicsGeometry(_frame, plan, ax, ay, az, reg, out failReason, _heroRaw);
            }

            public void CleanupEntity(OwnedEntityEntry entry, RoomOwnershipRegistry reg)
            {
                if (entry.EntityRaw == 0UL) return;

                // R10-P0-03, R30-P0-03 & R35-P0-02: Never execute destructive cleanup on an entity matching the active local hero or any protected active/archived historical hero.
                if ((_heroRaw != 0UL && entry.EntityRaw == _heroRaw) || (reg != null && reg.IsProtectedHeroInActiveOrMatchingArchive(entry.EntityRaw)))
                {
                    TestRoomMod.Error("[sim] refused destructive cleanup on entity matching protected hero raw=" + entry.EntityRaw);
                    reg?.ConfirmDestroyed(entry.EntityRaw);
                    return;
                }

                // R3-P0-01: Mark pending FIRST for every entity kind so failed or deferred destruction remains supervised.
                reg?.MarkPendingCleanup(entry.EntityRaw);

                if (_frame == null) return;
                var e = new EntityRef { Raw = entry.EntityRaw };
                if (!e.IsValid)
                {
                    reg?.ConfirmDestroyed(entry.EntityRaw);
                    return;
                }

                if (entry.Kind == OwnedEntityKind.StaticGeometry)
                {
                    TestRoomGeometryBuilder.CleanupGeometryEntity(_frame, entry, reg);
                    return;
                }

                // R30-P1-01: Delegate non-geometry cleanup to shared policy so DestroyResult.EntityDoesNotExist retires immediately.
                NonGeometryCleanupPolicy.ExecuteNonGeometryCleanup(
                    entry,
                    _heroRaw,
                    reg,
                    probeExists: raw =>
                    {
                        try { return _frame.Exists(new EntityRef { Raw = raw }); }
                        catch { return null; }
                    },
                    requestDestroy: raw =>
                    {
                        try
                        {
                            var target = new EntityRef { Raw = raw };
                            if (!target.IsValid)
                                return NonGeometryDestroyOutcome.AlreadyGone;
                            if (!EntityRefExtensions.ExistsAndNotPendingDestruction(target, _frame))
                                return NonGeometryDestroyOutcome.QueuedOrPending;
                            DestroyResult res = _frame.Destroy(target);
                            return res switch
                            {
                                DestroyResult.EntityDoesNotExist => NonGeometryDestroyOutcome.AlreadyGone,
                                DestroyResult.DestructionAlreadyPending => NonGeometryDestroyOutcome.QueuedOrPending,
                                DestroyResult.DestructionQueued => NonGeometryDestroyOutcome.QueuedOrPending,
                                _ => NonGeometryDestroyOutcome.FailedOrUnavailable,
                            };
                        }
                        catch
                        {
                            return NonGeometryDestroyOutcome.FailedOrUnavailable;
                        }
                    });
            }

            public bool TryTeleportToHost(HostChunkSpec host)
            {
                if (_frame == null || !_playerRef.IsValid) return false;
                try
                {
                    if (host.SpawnPointGuid > 0)
                    {
                        var spawnRef = new AssetRefWorldSpawnPointData { Id = new AssetGuid { Value = host.SpawnPointGuid } };
                        TeleportAPI.TeleportToSpawnPoint(
                            _frame, _playerRef, spawnRef, "NRFWTestRoom:" + host.Id,
                            TeleportAPI.BaseHeroTpResetFlags, false, 600, false);
                    }
                    else
                    {
                        FPVector3 target = MakeFPVector3(host.AnchorX, host.AnchorY, host.AnchorZ);
                        FP rot = TestRoomGeometryBuilder.ToFp(host.DefaultYaw);
                        TeleportAPI.TeleportToPosition(
                            _frame, _playerRef, target, rot, "NRFWTestRoom:" + host.Id,
                            false, false, TeleportAPI.BaseHeroTpResetFlags, default, 600);
                    }
                    return true;
                }
                catch (Exception e)
                {
                    TestRoomMod.Warn("[sim] TryTeleportToHost error: " + e.Message);
                    return false;
                }
            }

            public bool TryTeleportHero(float x, float y, float z, long rotRaw, string reason, bool resetMovement)
            {
                if (_frame == null || !_playerRef.IsValid) return false;
                try
                {
                    HeroResetFlags flags = resetMovement
                        ? (HeroResetFlags.FallHeight | HeroResetFlags.Movement)
                        : HeroResetFlags.FallHeight;
                    TeleportAPI.TeleportToPosition(
                        _frame, _playerRef, MakeFPVector3(x, y, z), new FP { RawValue = rotRaw },
                        reason, false, false, flags, default, 120);
                    return true;
                }
                catch (Exception e)
                {
                    TestRoomMod.Warn("[sim] TryTeleportHero error: " + e.Message);
                    return false;
                }
            }

            public bool TryTeleportToSacrament(string reason)
            {
                if (_frame == null || !_playerRef.IsValid) return false;
                try
                {
                    var sacRef = new AssetRefWorldSpawnPointData { Id = new AssetGuid { Value = TestRoomCatalog.FallbackSacramentWhisperGuid } };
                    TeleportAPI.TeleportToSpawnPoint(
                        _frame, _playerRef, sacRef, reason,
                        TeleportAPI.BaseHeroTpResetFlags, false, 600, false);
                    return true;
                }
                catch (Exception e)
                {
                    TestRoomMod.Warn("[sim] TryTeleportToSacrament error: " + e.Message);
                    return false;
                }
            }

            public bool TrySpawnNpc(
                TestRoomNpcPreset preset,
                float x,
                float y,
                float z,
                float yaw,
                ulong expectedScopeRaw,
                string source,
                RoomOwnershipRegistry reg,
                out ulong pawnRaw,
                out ulong ctrlRaw,
                out ulong interactCtrlRaw,
                out string failReason)
            {
                pawnRaw = 0UL;
                ctrlRaw = 0UL;
                interactCtrlRaw = 0UL;
                failReason = "";
                if (_frame == null || !_playerRef.IsValid)
                {
                    failReason = "no-active-frame";
                    return false;
                }

                if (TeleportAPI.IsTeleporting(_frame, _playerRef))
                {
                    failReason = "player-teleporting";
                    return false;
                }

                if (TryResolveMinionIndex() <= 0 || TryResolveProjectileIndex() <= 0)
                {
                    failReason = "descendant-indices-unavailable";
                    return false;
                }

                // R3-P0-01, R5-P1-02, R6-P1-01 & R21-P2-01: Single captured _heroRaw snapshot & shared rollback policy.
                if (!TryResolveHeroInFrame(_heroRaw, out EntityRef hero))
                {
                    failReason = "hero-not-valid";
                    return false;
                }
                EntityRef scope = StreamingAPI.FindScopeEntityForChunkContainingEntity(_frame, hero);
                bool scopeValidAndMatches =
                    scope.IsValid &&
                    EntityRefExtensions.ExistsAndNotPendingDestruction(scope, _frame) &&
                    (expectedScopeRaw == 0UL || scope.Raw == expectedScopeRaw);

                if (!scopeValidAndMatches)
                {
                    failReason = "scope-invalid-or-mismatch";
                    return false;
                }

                FPVector3 grounded = SpawningAPI.SnapPositionToGround(_frame, MakeFPVector3(x, y + 1.0f, z));
                RuntimeNavigationData preNav = NavMeshAPI.GetActiveNavMeshFor(_frame, grounded, false);
                if (preNav == null || !preNav.IsValid)
                {
                    failReason = "no-navmesh-near-dock";
                    return false;
                }

                var searchRadius = new Il2CppSystem.Nullable<FP>(TestRoomGeometryBuilder.ToFp(1.75f));
                if (!NavMeshAPI.TryGetNavMeshPosition(_frame, grounded, out FPVector3 navPos, searchRadius))
                {
                    failReason = "try-get-navmesh-failed";
                    return false;
                }

                RuntimeNavigationData finalNav = NavMeshAPI.GetActiveNavMeshFor(_frame, navPos, false);
                bool finalNavOk = finalNav != null && finalNav.IsValid;

                double nX = navPos.X.RawValue / 65536.0;
                double nY = navPos.Y.RawValue / 65536.0;
                double nZ = navPos.Z.RawValue / 65536.0;
                if (!NavAdmissionPolicy.ValidateFinalSpawnPlacement(x, y, z, nX, nY, nZ, scopeValidAndMatches, finalNavOk, out string navReject))
                {
                    failReason = navReject;
                    return false;
                }

                EntityRef pawn = default;
                EntityRef ctrl = default;
                EntityRef ictrl = default;
                bool committed = false;
                bool controllerReadComplete = false;
                bool ctrlOwnedExclusively = false;
                bool ictrlOwnedExclusively = false;
                bool pawnIdentityTerminated = false;

                try
                {
                    System.Collections.Generic.HashSet<ulong> confirmedAbsentHeroes = AllocationAdmissionPolicy.SnapshotConfirmedAbsentHistoricalHeroes(
                        reg,
                        _heroRaw,
                        h =>
                        {
                            var hr = new EntityRef { Raw = h };
                            return hr.IsValid && _frame.Exists(hr);
                        });

                    var npcRef = new AssetRefNpcData { Id = new AssetGuid { Value = preset.NpcGuid } };
                    pawn = SpawningAPI.SpawnEntity(_frame, npcRef, navPos, TestRoomGeometryBuilder.ToFp(yaw), scope, EnemyDifficulty.Normal);
                    if (!pawn.IsValid)
                    {
                        failReason = "spawn-entity-failed";
                        return false;
                    }

                    // R3-P0-03, R31-P1-01, R32-P1-01 & R33-P1-01: Provenance-aware admission prevents destroying pre-existing heroes
                    // while routing newly allocated handle reuse through finally controller/descendant discovery and SpawnRollbackPolicy.
                    AllocationAdmissionOutcome pawnAllocOutcome = AllocationAdmissionPolicy.AdmitProvisionalAllocation(
                        pawn.Raw,
                        OwnedEntityKind.NpcPawn,
                        _heroRaw,
                        reg,
                        confirmedAbsentHeroes.Contains(pawn.Raw),
                        cleanupNonHeroAllocation: null,
                        deferCleanupToCallerRollback: true);
                    if (pawnAllocOutcome == AllocationAdmissionOutcome.RejectedProtectedHeroCollision)
                    {
                        failReason = "spawned-pawn-protected-hero-collision";
                        pawn = default;
                        pawnRaw = 0UL;
                        return false;
                    }
                    if (pawnAllocOutcome != AllocationAdmissionOutcome.Admitted)
                    {
                        failReason = "spawned-pawn-historical-hero-raw-reclaimed";
                        pawnRaw = 0UL;
                        return false;
                    }
                    pawnRaw = pawn.Raw;

                    bool pawnExists;
                    try { pawnExists = _frame.Exists(pawn); }
                    catch
                    {
                        failReason = "spawned-pawn-exists-fault";
                        return false;
                    }
                    if (!pawnExists)
                    {
                        reg.ConfirmDestroyedRetainingAncestry(pawn.Raw, retainAncestry: true);
                        try { _ = DiscoverOwnedDescendants(reg, _heroRaw); }
                        catch { }
                        failReason = "spawned-pawn-missing";
                        pawn = default;
                        pawnRaw = 0UL;
                        return false;
                    }

                    SpawningAPI.AddDespawnOnCulledComponent(_frame, pawn);

                    PawnControllerProbeStatus initReadStatus = TryReadPawnControllers(_frame, pawn, out ctrl, out ictrl);
                    if (initReadStatus == PawnControllerProbeStatus.Absent || initReadStatus == PawnControllerProbeStatus.IncompatibleEntity)
                    {
                        pawnIdentityTerminated = true;
                        controllerReadComplete = true;
                        failReason = initReadStatus == PawnControllerProbeStatus.Absent
                            ? "spawned-pawn-absent-on-ctrl-read"
                            : "spawned-pawn-incompatible";
                        return false;
                    }
                    if (initReadStatus != PawnControllerProbeStatus.CompatiblePawn)
                    {
                        controllerReadComplete = false;
                        failReason = "spawned-pawn-ctrl-read-fault";
                        return false;
                    }
                    controllerReadComplete = true;
                    if (ctrl.IsValid && ctrl.Raw != pawn.Raw && ctrl.Raw != _heroRaw)
                    {
                        ctrlOwnedExclusively = reg.TryRegisterExclusiveProvisionalController(ctrl.Raw, OwnedEntityKind.AiController, pawn.Raw, _heroRaw);
                        if (ctrlOwnedExclusively) ctrlRaw = ctrl.Raw;
                    }
                    if (ictrl.IsValid && ictrl.Raw != pawn.Raw && ictrl.Raw != ctrl.Raw && ictrl.Raw != _heroRaw)
                    {
                        ictrlOwnedExclusively = reg.TryRegisterExclusiveProvisionalController(ictrl.Raw, OwnedEntityKind.InteractionController, pawn.Raw, _heroRaw);
                        if (ictrlOwnedExclusively) interactCtrlRaw = ictrl.Raw;
                    }

                    bool? ProbeEntityExists(ulong entRaw)
                    {
                        try { return _frame.Exists(new EntityRef { Raw = entRaw }); }
                        catch { return null; }
                    }

                    if (!RoomOwnershipRegistry.TryValidateProvisionalControllerExistence(
                            ctrl.IsValid && ctrl.Raw != pawn.Raw && ctrl.Raw != _heroRaw ? ctrl.Raw : 0UL,
                            ctrlOwnedExclusively,
                            pawn.Raw,
                            ProbeEntityExists,
                            reg,
                            out ulong validatedCtrlRaw,
                            out bool hasCtrl,
                            _heroRaw) ||
                        !RoomOwnershipRegistry.TryValidateProvisionalControllerExistence(
                            ictrl.IsValid && ictrl.Raw != pawn.Raw && ictrl.Raw != ctrl.Raw && ictrl.Raw != _heroRaw ? ictrl.Raw : 0UL,
                            ictrlOwnedExclusively,
                            pawn.Raw,
                            ProbeEntityExists,
                            reg,
                            out ulong validatedInteractRaw,
                            out _,
                            _heroRaw))
                    {
                        failReason = "controller-exists-probe-fault";
                        return false;
                    }

                    ctrlRaw = validatedCtrlRaw;
                    interactCtrlRaw = validatedInteractRaw;
                    if (!hasCtrl) ctrlOwnedExclusively = false;
                    if (validatedInteractRaw == 0UL) ictrlOwnedExclusively = false;

                    bool indicesValid = _useNavDataIdx > 0 && _aiControllerIdx > 0 && _pathFollowingIdx > 0;
                    EntityNavProbeOutcome pawnNavOutcome = EvaluateEntityNavState(_frame, pawn, out bool pawnConsumer, out bool pawnNav);
                    if (pawnNavOutcome != EntityNavProbeOutcome.Evaluated)
                    {
                        if (pawnNavOutcome == EntityNavProbeOutcome.Absent)
                            pawnIdentityTerminated = true;
                        failReason = pawnNavOutcome == EntityNavProbeOutcome.Absent ? "spawned-pawn-nav-absent" : "spawned-pawn-nav-fault";
                        return false;
                    }
                    bool ctrlConsumer = false, ctrlNav = false;
                    if (hasCtrl)
                    {
                        EntityNavProbeOutcome ctrlNavOutcome = EvaluateEntityNavState(_frame, ctrl, out ctrlConsumer, out ctrlNav);
                        if (ctrlNavOutcome == EntityNavProbeOutcome.Absent)
                        {
                            reg.RetireConfirmedAbsentController(ctrl.Raw);
                            ctrlOwnedExclusively = false;
                            ctrlRaw = 0UL;
                            hasCtrl = false;
                        }
                        else if (ctrlNavOutcome == EntityNavProbeOutcome.Faulted)
                        {
                            failReason = "controller-nav-probe-fault";
                            return false;
                        }
                    }

                    if (!NavAdmissionPolicy.EvaluateNavigationGraph(indicesValid, pawnConsumer, pawnNav, hasCtrl, ctrlConsumer, ctrlNav, out string graphReject))
                    {
                        failReason = graphReject;
                        return false;
                    }

                    reg.PromotePawnGraph(pawn.Raw, ctrlRaw, interactCtrlRaw);
                    if (!reg.TryGet(pawn.Raw, out var livePawnEntry) ||
                        livePawnEntry.Kind != OwnedEntityKind.NpcPawn ||
                        livePawnEntry.Stage != OwnedEntityLifecycleStage.Live)
                    {
                        failReason = "spawned-pawn-commit-rejected";
                        return false;
                    }
                    committed = true;
                    return true;
                }
                catch (Exception e)
                {
                    failReason = e.GetType().Name + ": " + e.Message;
                    return false;
                }
                finally
                {
                    if (!committed && pawn.IsValid)
                    {
                        if (!pawnIdentityTerminated && (!controllerReadComplete || (!ctrl.IsValid && !ictrl.IsValid)))
                        {
                            try
                            {
                                PawnControllerProbeStatus retryStatus = TryReadPawnControllers(_frame, pawn, out ctrl, out ictrl);
                                if (retryStatus == PawnControllerProbeStatus.Absent || retryStatus == PawnControllerProbeStatus.IncompatibleEntity)
                                {
                                    pawnIdentityTerminated = true;
                                    controllerReadComplete = true;
                                    ctrl = default;
                                    ictrl = default;
                                }
                                else if (retryStatus == PawnControllerProbeStatus.CompatiblePawn)
                                {
                                    controllerReadComplete = true;
                                    if (ctrl.IsValid && ctrl.Raw != pawn.Raw && ctrl.Raw != _heroRaw)
                                        ctrlOwnedExclusively = reg.TryRegisterExclusiveProvisionalController(ctrl.Raw, OwnedEntityKind.AiController, pawn.Raw, _heroRaw);
                                    if (ictrl.IsValid && ictrl.Raw != pawn.Raw && ictrl.Raw != ctrl.Raw && ictrl.Raw != _heroRaw)
                                        ictrlOwnedExclusively = reg.TryRegisterExclusiveProvisionalController(ictrl.Raw, OwnedEntityKind.InteractionController, pawn.Raw, _heroRaw);
                                }
                                else
                                {
                                    controllerReadComplete = false;
                                }
                            }
                            catch
                            {
                                controllerReadComplete = false;
                            }
                        }

                        bool descendantScanComplete = false;
                        try { descendantScanComplete = DiscoverOwnedDescendants(reg, _heroRaw); }
                        catch { descendantScanComplete = false; }

                        SpawnRollbackPolicy.ExecuteFailedSpawnRollback(
                            pawn.Raw,
                            ctrl.IsValid ? ctrl.Raw : 0UL,
                            ctrlOwnedExclusively,
                            ictrl.IsValid ? ictrl.Raw : 0UL,
                            ictrlOwnedExclusively,
                            _heroRaw,
                            reg,
                            e => CleanupEntity(e, reg),
                            controllerReadComplete,
                            descendantScanComplete,
                            pawnIdentityTerminated);
                        pawnRaw = 0UL;
                        ctrlRaw = 0UL;
                        interactCtrlRaw = 0UL;
                    }
                }
            }

            private static bool TryResolveHeroInFrame(ulong heroRaw, out EntityRef hero)
            {
                hero = heroRaw != 0UL ? new EntityRef { Raw = heroRaw } : default;
                return hero.IsValid;
            }

            private readonly System.Collections.Generic.List<DescendantLinkCandidate> _descendantCandidateBuffer = new();

            // R22-P0-01, R22-P0-02 & R23-P1-02: Require resolved component indices & non-null pointers, probe Minion/Projectile independently,
            // and compute transitive fixed-point closure independent of entity iteration order.
            public bool DiscoverOwnedDescendants(RoomOwnershipRegistry reg, ulong heroRaw)
            {
                if (_frame == null || reg == null)
                    return false;

                int mIdx = TryResolveMinionIndex();
                int pIdx = TryResolveProjectileIndex();
                if (mIdx <= 0 || pIdx <= 0)
                    return false;

                if (!reg.HasAnyAncestrySources())
                    return true;

                bool scanComplete = true;
                _descendantCandidateBuffer.Clear();
                try
                {
                    _descendantScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
                    _descendantScanBuffer.Clear();
                    _frame.GetAllEntityRefs(_descendantScanBuffer);
                    int total = _descendantScanBuffer.Count;
                    for (int i = 0; i < total; i++)
                    {
                        EntityRef ent = _descendantScanBuffer[i];
                        if (!ent.IsValid || (heroRaw != 0UL && ent.Raw == heroRaw))
                            continue;

                        SaveEntityProbeResult res = SaveComponentProbeHelper.ProbeMinionAndProjectile(
                            TryResolveMinionIndex,
                            idx => ReadMinionLink(_frame, ent, idx),
                            TryResolveProjectileIndex,
                            idx => ReadProjectileLink(_frame, ent, idx));

                        if (res.MinionStatus == ComponentProbeStatus.IndexUnavailable ||
                            res.MinionStatus == ComponentProbeStatus.EntityReadFaultOrNull ||
                            res.ProjStatus == ComponentProbeStatus.IndexUnavailable ||
                            res.ProjStatus == ComponentProbeStatus.EntityReadFaultOrNull)
                        {
                            scanComplete = false;
                        }

                        if (res.MinionParentRaw != 0UL || res.ProjInstigatorRaw != 0UL)
                            _descendantCandidateBuffer.Add(new DescendantLinkCandidate(ent.Raw, res.MinionParentRaw, res.ProjInstigatorRaw));
                    }
                }
                catch
                {
                    scanComplete = false;
                }

                if (_descendantCandidateBuffer.Count > 0)
                    DescendantDiscoveryPolicy.RegisterTransitiveDescendants(_descendantCandidateBuffer, reg, heroRaw);
                return scanComplete;
            }

            public PawnControllerProbeStatus ProbePawnCompatibility(ulong pawnRaw) =>
                ProbePawnCompatibilityCore(pawnRaw, out _, out _);

            public PawnControllerProbeStatus ProbeExistingPawnCompatibility(ulong pawnRaw)
            {
                if (_frame == null || pawnRaw == 0UL)
                    return PawnControllerProbeStatus.FaultedOrUnavailable;
                var pawn = new EntityRef { Raw = pawnRaw };
                if (!pawn.IsValid)
                    return PawnControllerProbeStatus.Absent;
                return TryReadExistingPawnControllers(_frame, pawn, out _, out _);
            }

            private PawnControllerProbeStatus ProbePawnCompatibilityCore(ulong pawnRaw, out EntityRef liveCtrl, out EntityRef liveIctrl)
            {
                liveCtrl = default;
                liveIctrl = default;
                if (_frame == null || pawnRaw == 0UL)
                    return PawnControllerProbeStatus.FaultedOrUnavailable;
                var pawn = new EntityRef { Raw = pawnRaw };
                if (!pawn.IsValid)
                    return PawnControllerProbeStatus.Absent;
                return TryReadPawnControllers(_frame, pawn, out liveCtrl, out liveIctrl);
            }

            public PawnControllerProbeStatus ProbePawnControllers(ulong pawnRaw, RoomOwnershipRegistry reg, out ulong aiCtrlRaw, out ulong interactCtrlRaw)
            {
                aiCtrlRaw = 0UL;
                interactCtrlRaw = 0UL;
                PawnControllerProbeStatus status = ProbePawnCompatibilityCore(pawnRaw, out EntityRef liveCtrl, out EntityRef liveIctrl);
                if (status != PawnControllerProbeStatus.CompatiblePawn)
                    return status;

                try
                {
                    bool? ProbeStrict(ulong entRaw)
                    {
                        try { return _frame.Exists(new EntityRef { Raw = entRaw }); }
                        catch { return null; }
                    }

                    bool aiOk = ControllerProbePolicy.ResolveLiveControllerRef(
                        liveCtrl.IsValid ? liveCtrl.Raw : 0UL,
                        pawnRaw,
                        _heroRaw,
                        0UL,
                        ProbeStrict,
                        reg,
                        out aiCtrlRaw,
                        out _);

                    bool icOk = ControllerProbePolicy.ResolveLiveControllerRef(
                        liveIctrl.IsValid ? liveIctrl.Raw : 0UL,
                        pawnRaw,
                        _heroRaw,
                        liveCtrl.IsValid ? liveCtrl.Raw : 0UL,
                        ProbeStrict,
                        reg,
                        out interactCtrlRaw,
                        out _);

                    return (aiOk && icOk) ? PawnControllerProbeStatus.CompatiblePawn : PawnControllerProbeStatus.FaultedOrUnavailable;
                }
                catch
                {
                    aiCtrlRaw = 0UL;
                    interactCtrlRaw = 0UL;
                    return PawnControllerProbeStatus.FaultedOrUnavailable;
                }
            }

            public void ReadLiveControllers(ulong pawnRaw, RoomOwnershipRegistry reg, out ulong aiCtrlRaw, out ulong interactCtrlRaw)
            {
                if (ProbePawnControllers(pawnRaw, reg, out aiCtrlRaw, out interactCtrlRaw) == PawnControllerProbeStatus.FaultedOrUnavailable)
                    throw new InvalidOperationException("ReadLiveControllers failed or pawn identity unavailable.");
            }

            public void RefreshAndAuditNpc(
                TrackedNpcState npc,
                ulong heroRaw,
                float hx,
                float hy,
                float hz,
                RoomOwnershipRegistry reg,
                out NpcLivenessStatus liveness,
                out bool navValid,
                out ulong newCtrlRaw,
                out ulong newInteractRaw,
                out float horizMeters,
                out float vertDelta,
                out string rejectReason)
            {
                _ = heroRaw;
                liveness = NpcLivenessStatus.Missing;
                navValid = false;
                newCtrlRaw = npc.ControllerRaw;
                newInteractRaw = npc.InteractionControllerRaw;
                horizMeters = -1f;
                vertDelta = 0f;
                rejectReason = "";

                if (_frame == null || npc.PawnRaw == 0UL) return;
                var pawn = new EntityRef { Raw = npc.PawnRaw };
                if (!pawn.IsValid)
                {
                    liveness = NpcLivenessStatus.Missing;
                    return;
                }

                // R21-P1-06 & R26-P0-02: Validate existence AND PawnComponent compatibility BEFORE corpse liveness evaluation so incompatible non-pawns return Missing, never Dead.
                try
                {
                    if (!_frame.Exists(pawn))
                    {
                        liveness = NpcLivenessStatus.Missing;
                        return;
                    }
                }
                catch
                {
                    liveness = NpcLivenessStatus.Unknown;
                    rejectReason = "liveness-query-exception";
                    return;
                }

                PawnControllerProbeStatus ctrlReadStatus = TryReadPawnControllers(_frame, pawn, out EntityRef liveCtrl, out EntityRef liveIctrl);
                if (ctrlReadStatus == PawnControllerProbeStatus.Absent || ctrlReadStatus == PawnControllerProbeStatus.IncompatibleEntity)
                {
                    liveness = NpcLivenessStatus.Missing;
                    rejectReason = ctrlReadStatus == PawnControllerProbeStatus.IncompatibleEntity ? "incompatible-non-pawn-entity" : "";
                    return;
                }
                if (ctrlReadStatus != PawnControllerProbeStatus.CompatiblePawn)
                {
                    liveness = NpcLivenessStatus.Unknown;
                    newCtrlRaw = npc.ControllerRaw;
                    newInteractRaw = npc.InteractionControllerRaw;
                    rejectReason = "controller-read-fault";
                    return;
                }

                try
                {
                    liveness = AiUtils.ExistsAlive(_frame, pawn) ? NpcLivenessStatus.Alive : NpcLivenessStatus.Dead;
                }
                catch
                {
                    liveness = NpcLivenessStatus.Unknown;
                    rejectReason = "liveness-query-exception";
                    return;
                }

                if (liveness != NpcLivenessStatus.Alive) return;

                bool? ProbeSafe(ulong entRaw)
                {
                    try { return _frame.Exists(new EntityRef { Raw = entRaw }); }
                    catch { return null; }
                }

                if (!ControllerProbePolicy.ResolveLiveControllerRef(
                        liveCtrl.IsValid ? liveCtrl.Raw : 0UL,
                        npc.PawnRaw,
                        _heroRaw,
                        0UL,
                        ProbeSafe,
                        reg,
                        out ulong resolvedAi,
                        out _) ||
                    !ControllerProbePolicy.ResolveLiveControllerRef(
                        liveIctrl.IsValid ? liveIctrl.Raw : 0UL,
                        npc.PawnRaw,
                        _heroRaw,
                        liveCtrl.IsValid ? liveCtrl.Raw : 0UL,
                        ProbeSafe,
                        reg,
                        out ulong resolvedInteract,
                        out _))
                {
                    liveness = NpcLivenessStatus.Unknown;
                    newCtrlRaw = npc.ControllerRaw;
                    newInteractRaw = npc.InteractionControllerRaw;
                    rejectReason = "controller-exists-probe-fault";
                    return;
                }

                bool indicesValid = _useNavDataIdx > 0 && _aiControllerIdx > 0 && _pathFollowingIdx > 0;
                ulong navCtrlRaw = resolvedAi;
                if (!ControllerProbePolicy.EvaluateAuditNavigation(
                        npc.PawnRaw,
                        ref navCtrlRaw,
                        entRaw =>
                        {
                            var o = EvaluateEntityNavState(_frame, new EntityRef { Raw = entRaw }, out bool cons, out bool nav);
                            return (o, cons, nav);
                        },
                        reg,
                        indicesValid,
                        out NpcLivenessStatus navLiveness,
                        out navValid,
                        out rejectReason))
                {
                    liveness = navLiveness;
                    newCtrlRaw = navLiveness == NpcLivenessStatus.Unknown ? npc.ControllerRaw : 0UL;
                    newInteractRaw = navLiveness == NpcLivenessStatus.Unknown ? npc.InteractionControllerRaw : 0UL;
                    return;
                }

                newCtrlRaw = navCtrlRaw;
                newInteractRaw = resolvedInteract;

                try
                {
                    if (_transformIdx > 0 && _frame.Has(pawn, _transformIdx))
                    {
                        var tx = (TransformComponent*)_frame.GetPointer(pawn, _transformIdx);
                        if (tx != null)
                        {
                            float dx = (float)(tx->RawPosition.X.RawValue / 65536.0) - hx;
                            float dy = (float)(tx->RawPosition.Y.RawValue / 65536.0) - hy;
                            float dz = (float)(tx->RawPosition.Z.RawValue / 65536.0) - hz;
                            horizMeters = MathF.Sqrt(dx * dx + dz * dz);
                            vertDelta = dy;
                        }
                    }
                }
                catch { }
            }

            public HeroAssistCapabilities QueryAssistCaps(ulong heroRaw)
            {
                if (_frame == null || heroRaw == 0UL) return default;
                var hero = new EntityRef { Raw = heroRaw };
                if (!hero.IsValid || !_frame.Exists(hero)) return default;

                bool hasDmg = _damageResolverIdx > 0 && _frame.Has(hero, _damageResolverIdx);
                bool hasHpInf = _healthSizeValid && _healthIdx > 0 && _healthInfiniteOffset >= 0 && _frame.Has(hero, _healthIdx);
                bool hasHpRestore = hasHpInf && _healthAmountOffset >= 0 && _healthCapOffset >= 0 && _healthMaxOffset >= 0;
                bool hasFocus = _focusIdx > 0 && _frame.Has(hero, _focusIdx);
                bool hasStamInf = _staminaSizeValid && _staminaIdx > 0 && _staminaInfiniteOffset >= 0 && _frame.Has(hero, _staminaIdx);
                bool hasStamRestore = _staminaSizeValid && _staminaIdx > 0 && _staminaAmountOffset >= 0 && _staminaCapOffset >= 0 && _staminaMaxOffset >= 0 && _frame.Has(hero, _staminaIdx);
                return new HeroAssistCapabilities(hasHpInf || hasDmg, hasHpRestore, hasFocus, hasStamInf, hasStamRestore);
            }

            public bool ReadAssistFlags(ulong heroRaw, out int ignoreDmg, out int hpInf, out int focusInf, out int stamInf, out AssistFieldMask presentMask)
            {
                ignoreDmg = -1; hpInf = -1; focusInf = -1; stamInf = -1;
                presentMask = AssistFieldMask.None;
                if (_frame == null || heroRaw == 0UL) return false;
                var hero = new EntityRef { Raw = heroRaw };
                if (!hero.IsValid || !_frame.Exists(hero)) return false;

                if (_damageResolverIdx > 0 && _frame.Has(hero, _damageResolverIdx))
                {
                    var dr = (DamageResolverComponent*)_frame.GetPointer(hero, _damageResolverIdx);
                    if (dr != null)
                    {
                        ignoreDmg = dr->IgnoreDamage.Value;
                        presentMask |= AssistFieldMask.IgnoreDamage;
                    }
                }
                if (_healthSizeValid && _healthIdx > 0 && _healthInfiniteOffset >= 0 && _frame.Has(hero, _healthIdx))
                {
                    byte* hp = (byte*)_frame.GetPointer(hero, _healthIdx);
                    if (hp != null)
                    {
                        hpInf = *(int*)(hp + _healthInfiniteOffset);
                        presentMask |= AssistFieldMask.HealthInfinite;
                    }
                }
                if (_focusIdx > 0 && _frame.Has(hero, _focusIdx))
                {
                    var fc = (FocusComponent*)_frame.GetPointer(hero, _focusIdx);
                    if (fc != null)
                    {
                        focusInf = fc->m_infiniteEnabled.Value;
                        presentMask |= AssistFieldMask.FocusInfinite;
                    }
                }
                if (_staminaSizeValid && _staminaIdx > 0 && _staminaInfiniteOffset >= 0 && _frame.Has(hero, _staminaIdx))
                {
                    byte* st = (byte*)_frame.GetPointer(hero, _staminaIdx);
                    if (st != null)
                    {
                        stamInf = *(int*)(st + _staminaInfiniteOffset);
                        presentMask |= AssistFieldMask.StaminaInfinite;
                    }
                }
                return presentMask != AssistFieldMask.None;
            }

            // R5-P1-06: Updates writtenSoFar IMMEDIATELY after each field mutation so partial writes survive a mid-batch exception.
            public void WriteAssistFlagsTransactional(ulong heroRaw, int? ignoreDmg, int? hpInf, int? focusInf, int? stamInf, ref AssistFieldMask writtenSoFar)
            {
                if (_frame == null || heroRaw == 0UL) return;
                var hero = new EntityRef { Raw = heroRaw };
                if (!hero.IsValid || !_frame.Exists(hero)) return;

                if (ignoreDmg.HasValue && _damageResolverIdx > 0 && _frame.Has(hero, _damageResolverIdx))
                {
                    var dr = (DamageResolverComponent*)_frame.GetPointer(hero, _damageResolverIdx);
                    if (dr != null)
                    {
                        dr->IgnoreDamage = new QBoolean { Value = ignoreDmg.Value };
                        writtenSoFar |= AssistFieldMask.IgnoreDamage;
                    }
                }
                if (hpInf.HasValue && _healthSizeValid && _healthIdx > 0 && _healthInfiniteOffset >= 0 && _frame.Has(hero, _healthIdx))
                {
                    byte* hp = (byte*)_frame.GetPointer(hero, _healthIdx);
                    if (hp != null)
                    {
                        *(int*)(hp + _healthInfiniteOffset) = hpInf.Value;
                        writtenSoFar |= AssistFieldMask.HealthInfinite;
                    }
                }
                if (focusInf.HasValue && _focusIdx > 0 && _frame.Has(hero, _focusIdx))
                {
                    var fc = (FocusComponent*)_frame.GetPointer(hero, _focusIdx);
                    if (fc != null)
                    {
                        fc->m_infiniteEnabled = new QBoolean { Value = focusInf.Value };
                        writtenSoFar |= AssistFieldMask.FocusInfinite;
                    }
                }
                if (stamInf.HasValue && _staminaSizeValid && _staminaIdx > 0 && _staminaInfiniteOffset >= 0 && _frame.Has(hero, _staminaIdx))
                {
                    byte* st = (byte*)_frame.GetPointer(hero, _staminaIdx);
                    if (st != null)
                    {
                        *(int*)(st + _staminaInfiniteOffset) = stamInf.Value;
                        writtenSoFar |= AssistFieldMask.StaminaInfinite;
                    }
                }
            }

            public void ZeroHeroVelocity(ulong heroRaw)
            {
                if (_frame == null || heroRaw == 0UL || _physicsIdx <= 0) return;
                var hero = new EntityRef { Raw = heroRaw };
                if (!hero.IsValid || !_frame.Has(hero, _physicsIdx)) return;
                var phys = (PhysicsComponent*)_frame.GetPointer(hero, _physicsIdx);
                if (phys != null) phys->LinearVelocity = default;
            }

            public bool TryRestoreLivingHeroResources(ulong heroRaw, HeroAssistCapabilities caps, out string detail)
            {
                detail = "";
                if (_frame == null || heroRaw == 0UL) { detail = "无有效帧"; return false; }
                var hero = new EntityRef { Raw = heroRaw };
                if (!hero.IsValid || !_frame.Exists(hero) || !TryQueryHeroAliveNative(_frame, hero, out bool aliveNow) || !aliveNow)
                {
                    detail = "英雄不可恢复";
                    return false;
                }

                var verified = new System.Collections.Generic.List<string>(2);
                bool focusRequested = false;
                if (caps.HealthRestoreSupported)
                {
                    byte* hpPtr = (byte*)_frame.GetPointer(hero, _healthIdx);
                    if (hpPtr != null)
                    {
                        long curAmt = *(long*)(hpPtr + _healthAmountOffset);
                        long maxAmt = *(long*)(hpPtr + _healthMaxOffset);
                        long cap = *(long*)(hpPtr + _healthCapOffset);
                        long targetHp = TestRoomPolicy.ComputeClampedRestoreRaw(maxAmt, cap);
                        if (targetHp > curAmt)
                            *(long*)(hpPtr + _healthAmountOffset) = targetHp;
                        long finalHp = *(long*)(hpPtr + _healthAmountOffset);
                        if (targetHp > 0L && finalHp >= targetHp)
                            verified.Add("生命");
                    }
                }
                if (caps.FocusAssistSupported)
                {
                    var fc = (FocusComponent*)_frame.GetPointer(hero, _focusIdx);
                    if (fc != null)
                    {
                        fc->RestoreFull(_frame, hero);
                        focusRequested = true;
                    }
                }
                if (caps.StaminaRestoreSupported)
                {
                    byte* stPtr = (byte*)_frame.GetPointer(hero, _staminaIdx);
                    if (stPtr != null)
                    {
                        long curSt = *(long*)(stPtr + _staminaAmountOffset);
                        long maxSt = *(long*)(stPtr + _staminaMaxOffset);
                        long capSt = *(long*)(stPtr + _staminaCapOffset);
                        long targetSt = TestRoomPolicy.ComputeClampedRestoreRaw(maxSt, capSt);
                        if (targetSt > curSt)
                            *(long*)(stPtr + _staminaAmountOffset) = targetSt;
                        long finalSt = *(long*)(stPtr + _staminaAmountOffset);
                        if (targetSt > 0L && finalSt >= targetSt)
                            verified.Add("体力");
                    }
                }

                detail = (verified.Count > 0, focusRequested) switch
                {
                    (true, true) => string.Join("/", verified) + "已恢复 · 专注已请求",
                    (true, false) => string.Join("/", verified) + "已恢复",
                    (false, true) => "专注已请求",
                    (false, false) => "无可恢复资源",
                };
                return verified.Count > 0 || focusRequested;
            }
        }

        private static readonly PresentationSink Sink = new();
        private static readonly TestRoomCoordinator Coordinator = new(Sink);

        private static int _shuttingDown;
        private static int _inSimTick;
        private static int _inCreateSystems;
        private static int _nativeCreateSystemsEpoch = 1;
        private static readonly object EpochGateLock = new();
        private static readonly object CreateSystemsSerialLock = new();
        private static long _boundHeroRaw;
        private static int _lastTimeSecValid;
        private static float _lastSimTimeSec;
        private static int _serializationSuppressLogs;

        private static int _transformIdx = -1;
        private static int _physicsIdx = -1;
        private static int _charCtrlIdx = -1;
        private static int _pawnIdx = -1;
        private static int _useNavDataIdx = -1;
        private static int _aiControllerIdx = -1;
        private static int _pathFollowingIdx = -1;
        private static int _healthIdx = -1;
        private static int _focusIdx = -1;
        private static int _staminaIdx = -1;
        private static int _damageResolverIdx = -1;
        private static readonly DescendantIndexLatch _descendantIndexLatch = new();
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _descendantScanBuffer;

        private static bool _offsetsProbed;
        private static bool _healthSizeValid;
        private static bool _staminaSizeValid;
        private static int _healthInfiniteOffset = -1;
        private static int _healthAmountOffset = -1;
        private static int _healthCapOffset = -1;
        private static int _healthMaxOffset = -1;
        private static int _staminaInfiniteOffset = -1;
        private static int _staminaAmountOffset = -1;
        private static int _staminaCapOffset = -1;
        private static int _staminaMaxOffset = -1;

        internal static bool IsInsideTestRoom => Coordinator.IsInsideRoom;
        internal static bool ShouldPollEmergencyExit => Coordinator.ShouldPollEmergencyExit;
        internal static int CurrentRoomGeneration => Coordinator.RoomGeneration;
        internal static int CurrentSlowMoPresetIndex => Coordinator.SlowMoPresetIndex;
        internal static RoomHudSnapshot GetHudSnapshot() => Coordinator.LatestHud;

        internal static void SyncConfig(TestRoomConfig cfg, bool pluginEnabled) =>
            Coordinator.SetConfiguration(cfg, pluginEnabled);

        internal static bool IsSaveGuardSafeToUnpatch => Coordinator.SaveSnapshot.IsEmpty;

        internal static void BeginShutdown()
        {
            lock (EpochGateLock)
            {
                Volatile.Write(ref _shuttingDown, 1);
            }
            Coordinator.BeginShutdown();
        }

        internal static bool WaitForIdleSimTick(int maxWaitMs = 250)
        {
            long start = Environment.TickCount64;
            while ((Volatile.Read(ref _inSimTick) > 0 || Volatile.Read(ref _inCreateSystems) > 0) &&
                   Environment.TickCount64 - start < maxWaitMs)
                Thread.SpinWait(64);
            return Volatile.Read(ref _inSimTick) == 0 && Volatile.Read(ref _inCreateSystems) == 0;
        }

        internal static void CaptureHeroMainThread()
        {
            try
            {
                ViewFrame view = ViewFrame.Active;
                if (view != null)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                    {
                        Interlocked.Exchange(ref _boundHeroRaw, unchecked((long)hero.Raw));
                        return;
                    }
                }
            }
            catch { }
            Interlocked.Exchange(ref _boundHeroRaw, 0L);
        }

        internal static bool TryAcquireEnterToken(out TestRoomCoordinator.EnterRequestToken token, out string rejectReason) =>
            Coordinator.TryAcquireEnterToken(Environment.TickCount64, out token, out rejectReason);

        internal static void RequestEnterTestRoom(TestRoomCoordinator.EnterRequestToken token) => Coordinator.QueueEnterRequest(token);
        internal static void ReleaseEnterToken(TestRoomCoordinator.EnterRequestToken token) => Coordinator.ReleaseEnterToken(token);
        internal static void RequestLeaveTestRoom() => Coordinator.QueueRequest(TestRoomCoordinator.RequestKind.LeaveTestRoom);
        internal static void RequestEmergencyExit() => Coordinator.QueueRequest(TestRoomCoordinator.RequestKind.EmergencyExit);
        internal static void NotifyViewBuildResult(int roomGen, bool success, string error) => Coordinator.NotifyViewBuildResult(roomGen, success, error);
        internal static void NotifyPresentationLost(int roomGen, string reason) => Coordinator.NotifyPresentationLost(roomGen, reason);

        internal static void ResetSession(string reason, int epoch)
        {
            if (Volatile.Read(ref _shuttingDown) != 0)
                return;
            _lastTimeSecValid = 0;
            _lastSimTimeSec = 0f;
            _serializationSuppressLogs = 0;
            Coordinator.OnSystemsCreated(new SessionIdentity(IntPtr.Zero, IntPtr.Zero, epoch), reason);
        }

        // R6-P0-02: Terminal shutdown keeps _shuttingDown=1 rather than reopening session state.
        internal static void ShutdownSession(string reason)
        {
            Volatile.Write(ref _shuttingDown, 1);
            _lastTimeSecValid = 0;
            _lastSimTimeSec = 0f;
            Coordinator.OnTerminalShutdown(reason);
        }

        internal static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            _ = __result;
            // R8-P0-01: Serialize CreateSystems epoch allocation + ResetSession application end-to-end so out-of-order resets cannot interleave.
            lock (CreateSystemsSerialLock)
            {
                int newEpoch;
                lock (EpochGateLock)
                {
                    if (Volatile.Read(ref _shuttingDown) != 0) return;
                    Interlocked.Increment(ref _inCreateSystems);
                    newEpoch = Interlocked.Increment(ref _nativeCreateSystemsEpoch);
                }
                try
                {
                    ResetSession("CreateSystems", newEpoch);
                }
                finally
                {
                    Interlocked.Decrement(ref _inCreateSystems);
                }
            }
        }

        internal static bool BeforeStoreEntitySaveData(Frame __0, EntityRef __1, AssetGuid __2)
        {
            _ = __2;
            if (!__1.IsValid) return true;

            SaveOwnershipSnapshot snap = Coordinator.SaveSnapshot;
            if (snap.IsEmpty) return true;

            IntPtr frameGamePtr = IntPtr.Zero;
            IntPtr frameStoragePtr = IntPtr.Zero;
            try
            {
                frameGamePtr = __0 != null && __0.Game != null ? __0.Game.Pointer : IntPtr.Zero;
                frameStoragePtr = __0 != null && __0.InstanceDataStorage != null ? __0.InstanceDataStorage.Pointer : IntPtr.Zero;
            }
            catch { }

            if (snap.IsProtectedHeroForSession(frameGamePtr, frameStoragePtr, __1.Raw))
                return true;

            if (snap.IsEntityProtectedFailClosed(frameGamePtr, frameStoragePtr, __1.Raw))
            {
                if (Interlocked.Increment(ref _serializationSuppressLogs) <= 24)
                    TestRoomMod.Log("[save-guard] suppressed serialization of TestRoom entity=" + __1.Raw + " (direct)");
                return false;
            }

            SessionIdentity boundSess = Coordinator.BoundSession;
            ulong heroRaw = (boundSess.IsValid && frameGamePtr == boundSess.GamePtr && frameStoragePtr == boundSess.StoragePtr)
                ? unchecked((ulong)Interlocked.Read(ref _boundHeroRaw))
                : 0UL;

            SaveEntityProbeResult ProbeSaveEntity(ulong entRaw)
            {
                if (__0 == null || entRaw == 0UL)
                    return new SaveEntityProbeResult(ComponentProbeStatus.EntityReadFaultOrNull, 0UL, ComponentProbeStatus.EntityReadFaultOrNull, 0UL);

                EntityRef ent = new EntityRef { Raw = entRaw };
                if (!ent.IsValid)
                    return new SaveEntityProbeResult(ComponentProbeStatus.ConfirmedAbsent, 0UL, ComponentProbeStatus.ConfirmedAbsent, 0UL);

                return SaveComponentProbeHelper.ProbeMinionAndProjectile(
                    TryResolveMinionIndex,
                    idx => ReadMinionLink(__0, ent, idx),
                    TryResolveProjectileIndex,
                    idx => ReadProjectileLink(__0, ent, idx));
            }

            if (SaveAncestryProbePolicy.EvaluateSaveProtection(
                snap,
                frameGamePtr,
                frameStoragePtr,
                __1.Raw,
                heroRaw,
                ProbeSaveEntity,
                out var regChain))
            {
                for (int i = 0; i < regChain.Count; i++)
                {
                    var link = regChain[i];
                    if (link.Entity != 0UL && !snap.DirectOwnedRaws.Contains(link.Entity))
                    {
                        Coordinator.Ownership.RegisterProtectedDescendantIfSessionMatches(
                            frameGamePtr,
                            frameStoragePtr,
                            snap.SessionGeneration,
                            link.Entity,
                            link.ParentA,
                            link.ParentB,
                            heroRaw);
                    }
                }
                if (Interlocked.Increment(ref _serializationSuppressLogs) <= 24)
                    TestRoomMod.Log("[save-guard] suppressed serialization of TestRoom entity=" + __1.Raw + " (chainLen=" + regChain.Count + ")");
                return false;
            }
            return true;
        }

        // R3-P1-01: Full outer exception boundary prevents any interop error from escaping Harmony EndOfFrameSystem.Update.
        internal static void AfterEndOfFrame(Frame __0)
        {
            if (__0 == null)
                return;

            int entryEpoch;
            lock (EpochGateLock)
            {
                if (!TestRoomMod.IsEnabled || Volatile.Read(ref _shuttingDown) != 0 || Volatile.Read(ref _inCreateSystems) > 0)
                    return;
                // R7-P0-01 & R8-P0-01: Atomically bind callback entry epoch & _inSimTick while excluding active CreateSystems resets.
                entryEpoch = Volatile.Read(ref _nativeCreateSystemsEpoch);
                Interlocked.Increment(ref _inSimTick);
            }
            try
            {
                if (Volatile.Read(ref _shuttingDown) != 0 || !__0.IsVerified) return;

                EnsureIndicesAndOffsetsResolved();

                float simTimeSec = __0.TimeSinceStart.AsFloat;
                float dtSec = 0f;
                if (_lastTimeSecValid != 0)
                {
                    dtSec = simTimeSec - _lastSimTimeSec;
                    if (dtSec < 0f || dtSec > 0.25f) dtSec = 1f / 60f;
                }
                _lastTimeSecValid = 1;
                _lastSimTimeSec = simTimeSec;

                IntPtr gamePtr = IntPtr.Zero;
                IntPtr storagePtr = IntPtr.Zero;
                try
                {
                    gamePtr = __0.Game != null ? __0.Game.Pointer : IntPtr.Zero;
                    storagePtr = __0.InstanceDataStorage != null ? __0.InstanceDataStorage.Pointer : IntPtr.Zero;
                }
                catch { }

                bool gateAllows = Nrfw.FrameWriteGate.Allows(__0);
                EntityRef hero = ResolveLocalHero(__0, out PlayerRef playerRef);
                bool heroExists = hero.IsValid && __0.Exists(hero);
                bool heroAlive = false;
                bool heroLivenessKnown = heroExists && TryQueryHeroAliveNative(__0, hero, out heroAlive);
                bool isTeleporting = heroExists && playerRef.IsValid && TeleportAPI.IsTeleporting(__0, playerRef);

                // R2-P2-06: Use RuntimeConfig.User.SurvivalEnabled directly as runtime truth (conservative true on read error if Survival loaded).
                bool runtimeSurvival = false;
                try
                {
                    runtimeSurvival = __0.RuntimeConfig?.User?.SurvivalEnabled == true;
                }
                catch
                {
                    runtimeSurvival = TestRoomMod.IsSurvivalModeActive;
                }

                bool hasValidHeroTx = false;
                float hx = 0f, hy = 0f, hz = 0f;
                long hrot = 0L;
                bool isGrounded = false;
                float groundNormalY = 1.0f;
                ulong scopeRaw = 0UL;
                bool scopeValid = false;
                bool hostChunkMatches = false;
                bool hostChunkResolved = false;

                if (heroExists)
                {
                    TransformComponent* tx = GetPtr<TransformComponent>(__0, hero, _transformIdx);
                    if (tx != null)
                    {
                        hasValidHeroTx = true;
                        hx = (float)(tx->RawPosition.X.RawValue / 65536.0);
                        hy = (float)(tx->RawPosition.Y.RawValue / 65536.0);
                        hz = (float)(tx->RawPosition.Z.RawValue / 65536.0);
                        hrot = tx->Rotation.RawValue;
                    }
                    CharacterControllerComponent* cc = GetPtr<CharacterControllerComponent>(__0, hero, _charCtrlIdx);
                    if (cc != null)
                    {
                        isGrounded = cc->IsGrounded;
                        groundNormalY = (float)(cc->GroundNormal.Y.RawValue / 65536.0);
                    }

                    EntityRef scope = StreamingAPI.FindScopeEntityForChunkContainingEntity(__0, hero);
                    scopeValid = scope.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(scope, __0);
                    scopeRaw = scopeValid ? scope.Raw : 0UL;

                    if (scopeValid)
                    {
                        HostChunkSpec targetHost = TestRoomCatalog.ResolveHostChunk(TestRoomMod.Config.HostChunkId);
                        var node = StreamingAPI.FindStreamingNode(__0, new AssetGuid { Value = targetHost.ChunkGuid });
                        if (node != null)
                        {
                            EntityRef hostScope = StreamingAPI.FindStreamingNodeScopeEntity(__0, node);
                            if (hostScope.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(hostScope, __0))
                            {
                                hostChunkResolved = true;
                                hostChunkMatches = hostScope.Raw == scope.Raw;
                            }
                        }
                    }
                }

                int curEpochNow = Volatile.Read(ref _nativeCreateSystemsEpoch);
                if (Volatile.Read(ref _shuttingDown) != 0 ||
                    Volatile.Read(ref _inCreateSystems) > 0 ||
                    !SessionEpochGate.IsTickEpochValid(entryEpoch, curEpochNow, Coordinator.MinAcceptedEpoch))
                    return;

                var fs = new NativeFrameState
                {
                    Session = new SessionIdentity(gamePtr, storagePtr, entryEpoch),
                    FrameNumber = __0.Number,
                    IsVerified = __0.IsVerified,
                    GateAllows = gateAllows,
                    ConnectedPlayers = __0.PlayerConnectedCount,
                    SimTimeSec = simTimeSec,
                    DtSec = dtSec,
                    RuntimeSurvivalEnabled = runtimeSurvival,
                    HeroBoundValid = hero.IsValid,
                    HeroRaw = heroExists ? hero.Raw : 0UL,
                    HeroExists = heroExists,
                    HeroLivenessKnown = heroLivenessKnown,
                    HeroAlive = heroLivenessKnown && heroAlive,
                    PlayerRefValid = playerRef.IsValid,
                    IsTeleporting = isTeleporting,
                    HasValidHeroTransform = hasValidHeroTx,
                    HeroX = hx,
                    HeroY = hy,
                    HeroZ = hz,
                    HeroRotRaw = hrot,
                    IsGrounded = isGrounded,
                    GroundNormalY = groundNormalY,
                    ScopeRaw = scopeRaw,
                    ScopeValid = scopeValid,
                    HostChunkMatches = hostChunkMatches,
                    HostChunkResolved = hostChunkResolved,
                    DescendantInfraUnavailable = !ResolveDescendantIndices().BothReady,
                };

                var tickBridge = new FrameBoundNativeBridge(__0, playerRef, fs.HeroRaw);
                Coordinator.TickFrame(in fs, tickBridge);
            }
            catch (Exception e)
            {
                if (Coordinator.GameplayBreaker.Record(e, TestRoomMod.Error))
                    TestRoomMod.Error("[sim] outer AfterEndOfFrame breaker tripped: " + e.GetType().Name + ": " + e.Message);
                else
                    TestRoomMod.Warn("[sim] outer AfterEndOfFrame exception contained: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                Interlocked.Decrement(ref _inSimTick);
            }
        }

        private static PawnControllerProbeStatus TryReadExistingPawnControllers(Frame frame, EntityRef pawn, out EntityRef ctrl, out EntityRef ictrl)
        {
            ctrl = default;
            ictrl = default;
            if (frame == null || !pawn.IsValid)
                return PawnControllerProbeStatus.FaultedOrUnavailable;
            try
            {
                int pIdx = TryResolveComponentIndex(ref _pawnIdx, "PawnComponent");
                if (pIdx <= 0)
                    return PawnControllerProbeStatus.FaultedOrUnavailable;
                if (!frame.Has(pawn, pIdx))
                    return PawnControllerProbeStatus.IncompatibleEntity;
                var pawnComp = (PawnComponent*)frame.GetPointer(pawn, pIdx);
                if (pawnComp == null)
                    return PawnControllerProbeStatus.FaultedOrUnavailable;
                ctrl = pawnComp->ControllerRef;
                ictrl = pawnComp->InteractionControllerRef;
                return PawnControllerProbeStatus.CompatiblePawn;
            }
            catch
            {
                ctrl = default;
                ictrl = default;
                return PawnControllerProbeStatus.FaultedOrUnavailable;
            }
        }

        private static PawnControllerProbeStatus TryReadPawnControllers(Frame frame, EntityRef pawn, out EntityRef ctrl, out EntityRef ictrl)
        {
            ctrl = default;
            ictrl = default;
            if (frame == null || !pawn.IsValid)
                return PawnControllerProbeStatus.FaultedOrUnavailable;
            try
            {
                if (!frame.Exists(pawn))
                    return PawnControllerProbeStatus.Absent;
            }
            catch
            {
                return PawnControllerProbeStatus.FaultedOrUnavailable;
            }
            return TryReadExistingPawnControllers(frame, pawn, out ctrl, out ictrl);
        }

        private static EntityNavProbeOutcome EvaluateEntityNavState(Frame frame, EntityRef entity, out bool isNavConsumer, out bool hasValidNav)
        {
            isNavConsumer = false;
            hasValidNav = false;
            if (frame == null || !entity.IsValid)
                return EntityNavProbeOutcome.Absent;

            try
            {
                if (!frame.Exists(entity))
                    return EntityNavProbeOutcome.Absent;

                bool hasUseNav = _useNavDataIdx > 0 && frame.Has(entity, _useNavDataIdx);
                bool hasAi = _aiControllerIdx > 0 && frame.Has(entity, _aiControllerIdx);
                bool hasPath = _pathFollowingIdx > 0 && frame.Has(entity, _pathFollowingIdx);
                isNavConsumer = hasUseNav || hasAi || hasPath;
                if (!hasUseNav)
                    return EntityNavProbeOutcome.Evaluated;

                RuntimeNavigationData nav = AttachmentAPI.TryResolveNavDataAttachment(frame, entity);
                hasValidNav = nav != null && nav.IsValid;
                return EntityNavProbeOutcome.Evaluated;
            }
            catch
            {
                isNavConsumer = false;
                hasValidNav = false;
                return EntityNavProbeOutcome.Faulted;
            }
        }

        private static bool TryQueryHeroAliveNative(Frame frame, EntityRef hero, out bool alive)
        {
            alive = false;
            if (frame == null || !hero.IsValid || !frame.Exists(hero)) return false;
            try
            {
                if (!AiUtils.ExistsAlive(frame, hero))
                {
                    alive = false;
                    return true;
                }
            }
            catch
            {
                return false;
            }

            try
            {
                if (_healthSizeValid && _healthIdx > 0 && _healthInfiniteOffset >= 0 && _healthAmountOffset >= 0 && frame.Has(hero, _healthIdx))
                {
                    byte* hpPtr = (byte*)frame.GetPointer(hero, _healthIdx);
                    if (hpPtr != null)
                    {
                        int inf = *(int*)(hpPtr + _healthInfiniteOffset);
                        long curAmt = *(long*)(hpPtr + _healthAmountOffset);
                        alive = inf > 0 || curAmt > 0L;
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }

            alive = true;
            return true;
        }

        private static EntityRef ResolveLocalHero(Frame frame, out PlayerRef playerRef)
        {
            playerRef = default;
            if (frame == null) return default;

            ulong boundRaw = unchecked((ulong)Interlocked.Read(ref _boundHeroRaw));
            if (boundRaw == 0UL) return default;

            var candidate = new EntityRef { Raw = boundRaw };
            if (candidate.IsValid && frame.Exists(candidate) && frame.TryGetPlayerRef(candidate, out playerRef) && playerRef.IsValid)
                return candidate;

            playerRef = default;
            return default;
        }

        private static int TryResolveComponentIndex(ref int cache, string componentName)
        {
            if (cache > 0) return cache;
            int idx = SaveComponentProbeHelper.TryResolveComponentIndex(() => ComponentTypeId.GetComponentIndex(componentName));
            if (idx > 0) cache = idx;
            return idx;
        }

        private static (bool Has, bool PtrNonNull, ulong ParentRaw) ReadMinionLink(Frame frame, EntityRef ent, int mIdx)
        {
            bool hasMinion = mIdx > 0 && frame.Has(ent, mIdx);
            MinionComponent* minion = hasMinion ? (MinionComponent*)frame.GetPointer(ent, mIdx) : null;
            return (hasMinion, minion != null, minion != null && minion->Parent.IsValid ? minion->Parent.Raw : 0UL);
        }

        private static (bool Has, bool PtrNonNull, ulong InstigatorRaw) ReadProjectileLink(Frame frame, EntityRef ent, int pIdx)
        {
            bool hasProj = pIdx > 0 && frame.Has(ent, pIdx);
            ProjectileComponent* proj = hasProj ? (ProjectileComponent*)frame.GetPointer(ent, pIdx) : null;
            return (hasProj, proj != null, proj != null && proj->InstigatorRef.IsValid ? proj->InstigatorRef.Raw : 0UL);
        }

        private static (int MinionIdx, int ProjectileIdx, bool BothReady) ResolveDescendantIndices() =>
            _descendantIndexLatch.ResolveOrLatched(
                () => ComponentTypeId.GetComponentIndex("MinionComponent"),
                () => ComponentTypeId.GetComponentIndex("ProjectileComponent"));

        private static int TryResolveMinionIndex() => ResolveDescendantIndices().MinionIdx;

        private static int TryResolveProjectileIndex() => ResolveDescendantIndices().ProjectileIdx;

        private static void EnsureIndicesAndOffsetsResolved()
        {
            _ = TryResolveComponentIndex(ref _transformIdx, "TransformComponent");
            _ = TryResolveComponentIndex(ref _physicsIdx, "PhysicsComponent");
            _ = TryResolveComponentIndex(ref _charCtrlIdx, "CharacterControllerComponent");
            _ = TryResolveComponentIndex(ref _pawnIdx, "PawnComponent");
            _ = TryResolveComponentIndex(ref _useNavDataIdx, "UseNavDataComponent");
            _ = TryResolveComponentIndex(ref _aiControllerIdx, "AiControllerComponent");
            _ = TryResolveComponentIndex(ref _pathFollowingIdx, "PathFollowingComponent");
            _ = TryResolveComponentIndex(ref _healthIdx, "HealthComponent");
            _ = TryResolveComponentIndex(ref _focusIdx, "FocusComponent");
            _ = TryResolveComponentIndex(ref _staminaIdx, "StaminaComponent");
            _ = TryResolveComponentIndex(ref _damageResolverIdx, "DamageResolverComponent");
            _ = TryResolveMinionIndex();
            _ = TryResolveProjectileIndex();

            if (!_offsetsProbed)
            {
                uint hAlign = 0, sAlign = 0;
                int hSize = ProbeValueSize<HealthComponent>(ref hAlign);
                int sSize = ProbeValueSize<StaminaComponent>(ref sAlign);
                _healthSizeValid = hSize >= 0x48;
                _staminaSizeValid = sSize >= 0x28;

                _healthInfiniteOffset = ProbeFieldOffset<HealthComponent>("m_infiniteEnabled", expectedOffset: 0x04);
                _healthAmountOffset = ProbeFieldOffset<HealthComponent>("m_amount", expectedOffset: 0x10);
                _healthCapOffset = ProbeFieldOffset<HealthComponent>("m_cap", expectedOffset: 0x20);
                _healthMaxOffset = ProbeFieldOffset<HealthComponent>("m_maxAmount", expectedOffset: 0x40);
                _staminaInfiniteOffset = ProbeFieldOffset<StaminaComponent>("m_infiniteEnabled", expectedOffset: 0x00);
                _staminaAmountOffset = ProbeFieldOffset<StaminaComponent>("m_amount", expectedOffset: 0x08);
                _staminaCapOffset = ProbeFieldOffset<StaminaComponent>("m_cap", expectedOffset: 0x10);
                _staminaMaxOffset = ProbeFieldOffset<StaminaComponent>("m_maxAmount", expectedOffset: 0x20);

                _offsetsProbed = true;
                TestRoomMod.Log($"[sim] component ABI probe: healthSize=0x{hSize:X}(ok={_healthSizeValid}) staminaSize=0x{sSize:X}(ok={_staminaSizeValid}) " +
                    $"health=(inf=0x{_healthInfiniteOffset:X},amt=0x{_healthAmountOffset:X},cap=0x{_healthCapOffset:X},max=0x{_healthMaxOffset:X}) " +
                    $"stamina=(inf=0x{_staminaInfiniteOffset:X},amt=0x{_staminaAmountOffset:X},cap=0x{_staminaCapOffset:X},max=0x{_staminaMaxOffset:X})");
            }
        }

        private static int ProbeValueSize<T>(ref uint align)
        {
            try
            {
                IntPtr cls = Il2CppClassPointerStore<T>.NativeClassPtr;
                if (cls == IntPtr.Zero) return -1;
                return IL2CPP.il2cpp_class_value_size(cls, ref align);
            }
            catch
            {
                return -1;
            }
        }

        private static int ProbeFieldOffset<T>(string fieldName, int expectedOffset)
        {
            try
            {
                IntPtr cls = Il2CppClassPointerStore<T>.NativeClassPtr;
                if (cls == IntPtr.Zero) return -1;
                IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(cls, fieldName);
                if (field == IntPtr.Zero) return -1;
                int unboxed = (int)IL2CPP.il2cpp_field_get_offset(field) - (2 * IntPtr.Size);
                if (unboxed == expectedOffset) return unboxed;
                TestRoomMod.Warn("[sim] field offset mismatch on " + typeof(T).Name + "." + fieldName + ": got 0x" + unboxed.ToString("X") + " expected 0x" + expectedOffset.ToString("X"));
                return -1;
            }
            catch
            {
                return -1;
            }
        }

        private static T* GetPtr<T>(Frame frame, EntityRef entity, int compIdx) where T : unmanaged
        {
            if (frame == null || !entity.IsValid || compIdx <= 0 || !frame.Has(entity, compIdx)) return null;
            return (T*)frame.GetPointer(entity, compIdx);
        }

        private static FPVector3 MakeFPVector3(float x, float y, float z) => new FPVector3
        {
            X = TestRoomGeometryBuilder.ToFp(x),
            Y = TestRoomGeometryBuilder.ToFp(y),
            Z = TestRoomGeometryBuilder.ToFp(z),
        };
    }
}
