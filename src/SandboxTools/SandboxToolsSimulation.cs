using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace SandboxTools
{
    public sealed partial class SandboxToolsMod
    {
        private enum SimRequestKind
        {
            TeleportSpot = 1,
            TeleportOrigin = 2,
            SpawnPreset = 3,
            ClearTrackedSpawns = 4,
        }

        private readonly struct SimRequest
        {
            public SimRequestKind Kind { get; }
            public string TargetId { get; }
            public long TargetGuid { get; }
            public bool RecordOrigin { get; }

            public SimRequest(SimRequestKind kind, string targetId, long targetGuid, bool recordOrigin = false)
            {
                Kind = kind;
                TargetId = targetId ?? "";
                TargetGuid = targetGuid;
                RecordOrigin = recordOrigin;
            }
        }

        private static readonly ConcurrentQueue<SimRequest> PendingSimRequests = new();
        private static readonly List<EntityRef> TrackedSpawns = new();
        private static readonly ConcurrentQueue<CandidateSimRequest> PendingCandidateRequests = new();
        private static readonly CandidateSandboxStateMachine CandidateStateMachine = new();
        private static readonly object CandidateStateLock = new();

        private static long _heroRaw;
        private static int _sessionOfflineState; // 0 = unknown, 1 = offline solo, 2 = online/multiplayer
        private static int _spawnSpreadCounter;
        private static int _transformCompIndex = -1;
        private static int _minionCompIndex = -1;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _candidateEntityScanList;
        private static OriginAnchor _savedOrigin;
        private static long _sessionGenerationCounter;
        private static long _sessionGeneration;
        private static long _nextCandidateRequestId;
        private static long _preflightedSessionGeneration;
        private static long _autoSoloAttemptedGeneration;

        // Snapshot fields read by IMGUI on the main thread
        private static volatile int _trackedSpawnCountSnapshot;
        private static volatile bool _hasOriginSnapshot;
        private static volatile string _originSummarySnapshot = "未记录";
        private static volatile string _heroPosSummarySnapshot = "未进入世界";
        private static volatile string _sessionModeSnapshot = "待检测";
        private static volatile string _candidateSoloSummarySnapshot = "空闲";

        // ---- Main-thread request enqueue helpers ----------------------------------------

        private static void EnqueueTeleportSpot(ScenicSpotDefinition spot)
        {
            bool recordOrigin = spot.Category != ScenicSpotCategory.SafeReturn;
            PendingSimRequests.Enqueue(new SimRequest(SimRequestKind.TeleportSpot, spot.Id, spot.SpawnPointGuid, recordOrigin));
            SetStatus("已请求传送至：" + spot.DisplayName);
        }

        private static void EnqueueTeleportOrigin()
        {
            if (!_hasOriginSnapshot)
            {
                SetStatus("尚无传送前原点记录，请先传送到任意景点");
                return;
            }
            PendingSimRequests.Enqueue(new SimRequest(SimRequestKind.TeleportOrigin, "origin", 0L));
            SetStatus("已请求返回传送前原点：" + _originSummarySnapshot);
        }

        private static void EnqueueSpawnPreset(SandboxNpcPreset preset)
        {
            PendingSimRequests.Enqueue(new SimRequest(SimRequestKind.SpawnPreset, preset.AssetName, preset.NpcGuid));
            SetStatus("已请求在前方生成：" + preset.DisplayName);
        }

        private static void EnqueueClearTrackedSpawns()
        {
            PendingSimRequests.Enqueue(new SimRequest(SimRequestKind.ClearTrackedSpawns, "clear", 0L));
            SetStatus("已请求清理全部已生成实体");
        }

        internal static void EnqueueCandidatePreflightAll()
        {
            long id = Interlocked.Increment(ref _nextCandidateRequestId);
            long gen = Interlocked.Read(ref _sessionGeneration);
            PendingCandidateRequests.Enqueue(new CandidateSimRequest(id, CandidateRequestKind.PreflightAll, "", gen));
            SetStatus("已请求候选全链路预检");
        }

        internal static void EnqueueCandidatePreflightOne(string key)
        {
            long id = Interlocked.Increment(ref _nextCandidateRequestId);
            long gen = Interlocked.Read(ref _sessionGeneration);
            PendingCandidateRequests.Enqueue(new CandidateSimRequest(id, CandidateRequestKind.PreflightOne, key ?? "", gen));
            SetStatus("已请求候选预检：" + (key ?? "-"));
        }

        internal static void EnqueueCandidateSoloSpawn(string key)
        {
            long id = Interlocked.Increment(ref _nextCandidateRequestId);
            long gen = Interlocked.Read(ref _sessionGeneration);
            PendingCandidateRequests.Enqueue(new CandidateSimRequest(id, CandidateRequestKind.SoloSpawn, key ?? "", gen));
            SetStatus("已请求受控单体沙盒测试：" + (key ?? "-"));
        }

        internal static void EnqueueCandidateSoloClear()
        {
            long id = Interlocked.Increment(ref _nextCandidateRequestId);
            long gen = Interlocked.Read(ref _sessionGeneration);
            PendingCandidateRequests.Enqueue(new CandidateSimRequest(id, CandidateRequestKind.SoloClear, "", gen));
            SetStatus("已请求清理受控单体沙盒实体");
        }

        private static void TryWarmCandidateViewCacheMainThread()
        {
            try
            {
                RuntimeAssetResolutionContext ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                PoolingSystem pool = PoolingSystem.Active;
                if (ctx == null || pool == null) return;
                if (ViewPreflightCache.HasWarmSnapshotForCandidates(ctx.Pointer, pool.Pointer)) return;
                ViewPreflightCache.RefreshOnMainThread();
            }
            catch (Exception e)
            {
                RecordRuntimeError("TryWarmCandidateViewCacheMainThread", e);
            }
        }

        private static void PublishCandidateAppDomainSnapshot()
        {
            IReadOnlyDictionary<string, string> snapshot;
            string soloSummary;
            lock (CandidateStateLock)
            {
                snapshot = CandidateStateMachine.CreateStateSnapshot();
                soloSummary = CandidateStateMachine.ActiveSolo != null
                    ? "active:" + CandidateStateMachine.ActiveSolo.CandidateKey
                    : "idle";
            }
            _candidateSoloSummarySnapshot = soloSummary;
            AppDomain.CurrentDomain.SetData(CandidateRegistry.CandidateStateAppDomainKey, snapshot);
        }

        private static void CaptureHeroMainThread()
        {
            try
            {
                ViewFrame view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                    {
                        raw = hero.Raw;
                    }
                }
                Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
            }
            catch (Exception e)
            {
                RecordRuntimeError("CaptureHeroMainThread", e);
            }
        }

        // ---- Simulation-thread Harmony callbacks ----------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (!_enabled || __result == null) return;
            try
            {
                while (PendingSimRequests.TryDequeue(out _)) { }
                while (PendingCandidateRequests.TryDequeue(out _)) { }
                TrackedSpawns.Clear();
                _savedOrigin = default;
                _spawnSpreadCounter = 0;
                _sessionOfflineState = 0;
                _trackedSpawnCountSnapshot = 0;
                _hasOriginSnapshot = false;
                _originSummarySnapshot = "未记录";
                _heroPosSummarySnapshot = "加载中";
                _sessionModeSnapshot = "待检测";
                long nextGen = Interlocked.Increment(ref _sessionGenerationCounter);
                Interlocked.Exchange(ref _sessionGeneration, nextGen);
                _preflightedSessionGeneration = 0;
                _autoSoloAttemptedGeneration = 0;
                ViewPreflightCache.Reset();
                lock (CandidateStateLock)
                {
                    CandidateStateMachine.ResetForNewSession(nextGen, IntPtr.Zero, IntPtr.Zero);
                }
                PublishCandidateAppDomainSnapshot();
                Log("simulation session initialized: sandbox tracking state reset (gen=" + nextGen + ").");
            }
            catch (Exception e)
            {
                RecordRuntimeError("AfterCreateSystems", e);
            }
        }

        // Prefix on CommandProcessingSystem.DispatchPlayerCommand (0x06041CB0):
        // Native ExecuteCheatPlayerCommand (0x009D7000) is a 3-byte folded ret stub inlined out of DispatchPlayerCommand.
        // We peek the UInt16 command identifier; non-cheat commands rewind BitStream.Position losslessly and run vanilla.
        private static bool BeforeDispatchPlayerCommand(
            CommandProcessingSystem __instance,
            Frame __0,
            int __1,
            BitStream __2,
            FrameSerializer __3)
        {
            if (!_enabled || __0 == null || __2 == null || __3 == null) return true;
            if (__2.Done) return true;

            int savedPosition = __2.Position;
            ushort commandId;
            try
            {
                commandId = __2.ReadUShort();
            }
            catch (Exception e)
            {
                __2.Position = savedPosition;
                RecordRuntimeError("BeforeDispatchPlayerCommand:peek", e);
                return true;
            }

            if (commandId != SandboxToolsPolicy.PlayerCommandIdCheat)
            {
                __2.Position = savedPosition;
                return true;
            }

            try
            {
                var command = new CheatPlayerCommand();
                command.SerializeCommand(__2, __3);

                bool isOffline = IsOfflineSinglePlayer(__0);
                bool isVerified = __0.IsVerified;
                PruneTrackedSpawns(__0);

                int cheatValue = (int)command.Cheat;
                SpawnEnemyCheatData spawnData = command.Data.SpawnEnemyData;
                long npcGuid = spawnData.NPC.Id.Value;

                CheatRouteDecision decision = SandboxToolsPolicy.EvaluateCheatRoute(
                    _enabled,
                    _settings.EnableSandboxSpawner,
                    isOffline,
                    isVerified,
                    cheatValue,
                    npcGuid,
                    TrackedSpawns.Count,
                    _settings.MaxActiveSpawns);

                if (!decision.Allowed)
                {
                    if (isVerified)
                    {
                        Log("cheat-router ignored: player=" + __1 + "; cheat=" + command.Cheat + " (" + cheatValue +
                            "); npcGuid=" + npcGuid + "; reason=" + decision.Reason +
                            "; tracked=" + TrackedSpawns.Count + "/" + _settings.MaxActiveSpawns);
                    }
                    return false;
                }

                switch (decision.Action)
                {
                    case CheatRouteAction.SpawnEnemy:
                        if (CandidateRegistry.TryGetByNpcGuid(npcGuid, out CandidateSpec candidateSpec))
                        {
                            ExecuteCandidateCheatSpawn(__0, __1, candidateSpec, spawnData);
                        }
                        else
                        {
                            ExecuteCheatSpawnEnemy(__0, __1, spawnData);
                        }
                        break;

                    case CheatRouteAction.DespawnTracked:
                        int cleared = ClearTrackedSpawnsInternal(__0);
                        int candidateCleared = ClearCandidateEntitiesInternal(__0, "cheat-despawn");
                        Log("cheat-router DespawnEnemies cleared " + cleared + " tracked + " + candidateCleared + " candidate entity(ies).");
                        SetStatus("刷怪器已清理 " + (cleared + candidateCleared) + " 个追踪实体");
                        break;

                    case CheatRouteAction.DestroyTrackedEntity:
                        if (!TryDestroyTrackedCandidateEntity(__0, command.Data.DestroyEntityData.Entity))
                        {
                            DestroyTrackedEntityInternal(__0, command.Data.DestroyEntityData.Entity);
                        }
                        break;
                }

                // We consumed the exact CheatPlayerCommand bytes from BitStream; skip the dead native branch.
                return false;
            }
            catch (Exception e)
            {
                RecordRuntimeError("BeforeDispatchPlayerCommand:cheat", e);
                return false;
            }
        }

        private static unsafe void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;

            try
            {
                bool isOffline = IsOfflineSinglePlayer(__0);
                EntityRef hero = ResolveLocalHero(__0, out PlayerRef playerRef);

                if (hero.IsValid)
                {
                    TransformComponent* heroTransform = GetSimTransform(__0, hero);
                    if (heroTransform != null)
                    {
                        FPVector3 pos = heroTransform->RawPosition;
                        _heroPosSummarySnapshot = FormattableString.Invariant(
                            $"({pos.X.RawValue / 65536.0:0.0}, {pos.Y.RawValue / 65536.0:0.0}, {pos.Z.RawValue / 65536.0:0.0})");
                    }
                }

                if ((__0.Number & 15) == 0)
                {
                    PruneTrackedSpawns(__0);
                }

                while (PendingSimRequests.TryDequeue(out SimRequest request))
                {
                    if (!isOffline)
                    {
                        Warn("blocked sandbox simulation request (" + request.Kind + "): multiplayer/online session detected.");
                        SetStatus("仅限单机离线模式：联机会话已拦截沙盒写入");
                        continue;
                    }

                    if (!hero.IsValid || !playerRef.IsValid)
                    {
                        Warn("skipped sandbox request (" + request.Kind + "): local hero not bound yet.");
                        SetStatus("本地角色尚未就绪，请进入游戏世界后重试");
                        continue;
                    }

                    switch (request.Kind)
                    {
                        case SimRequestKind.TeleportSpot:
                            ExecuteTeleportSpot(__0, hero, playerRef, request.TargetId, request.TargetGuid, request.RecordOrigin);
                            break;

                        case SimRequestKind.TeleportOrigin:
                            ExecuteTeleportOrigin(__0, playerRef);
                            break;

                        case SimRequestKind.SpawnPreset:
                            ExecuteSpawnPreset(__0, hero, request.TargetId, request.TargetGuid);
                            break;

                        case SimRequestKind.ClearTrackedSpawns:
                            int cleared = ClearTrackedSpawnsInternal(__0);
                            SetStatus("已清理 " + cleared + " 个沙盒生成实体");
                            Log("cleared tracked sandbox spawns: count=" + cleared);
                            break;
                    }
                }

                ProcessCandidateSimulationFrame(__0, hero, playerRef);
            }
            catch (Exception e)
            {
                RecordRuntimeError("AfterEndOfFrame", e);
            }
        }

        // ---- Simulation execution helpers -----------------------------------------------

        private static unsafe void ExecuteTeleportSpot(
            Frame frame,
            EntityRef hero,
            PlayerRef playerRef,
            string spotId,
            long spawnPointGuid,
            bool recordOrigin)
        {
            if (TeleportAPI.IsTeleporting(frame, playerRef))
            {
                SetStatus("正在传送中，请等待当前传送完成");
                Log("teleport skipped (" + spotId + "): player already teleporting.");
                return;
            }

            if (recordOrigin)
            {
                TransformComponent* t = GetSimTransform(frame, hero);
                if (t != null)
                {
                    FPVector3 p = t->RawPosition;
                    FP rot = t->Rotation;
                    _savedOrigin = new OriginAnchor(p.X.RawValue, p.Y.RawValue, p.Z.RawValue, rot.RawValue, spotId);
                    _hasOriginSnapshot = true;
                    _originSummarySnapshot = FormattableString.Invariant($"({_savedOrigin.X:0.0}, {_savedOrigin.Y:0.0}, {_savedOrigin.Z:0.0})");
                    Log("recorded pre-teleport origin: " + _originSummarySnapshot + " before jumping to " + spotId);
                }
            }

            if (spawnPointGuid > 0)
            {
                var spawnRef = new AssetRefWorldSpawnPointData { Id = new AssetGuid { Value = spawnPointGuid } };
                TeleportAPI.TeleportToSpawnPoint(
                    frame,
                    playerRef,
                    spawnRef,
                    "NRFWSandboxTools:" + spotId,
                    TeleportAPI.BaseHeroTpResetFlags,
                    false,
                    600,
                    false);

                Log("teleport issued: spot=" + spotId + "; spawnPointGuid=" + spawnPointGuid + "; player=" + (int)playerRef);
                SetStatus("正在传送：" + spotId + "（可随时点「回到原点」或「圣礼城回城」）");
            }
            else if (SandboxToolsPolicy.TryFindSpot(spotId, out ScenicSpotDefinition spot))
            {
                FPVector3 targetPos = MakeFPVector3(spot.X, spot.Y, spot.Z);
                FP targetRot = new FP { RawValue = (long)System.Math.Round(spot.Rotation * 65536.0) };
                TeleportAPI.TeleportToPosition(
                    frame,
                    playerRef,
                    targetPos,
                    targetRot,
                    "NRFWSandboxTools:" + spotId,
                    false,
                    false,
                    TeleportAPI.BaseHeroTpResetFlags,
                    default,
                    600);

                Log("teleport issued (position): spot=" + spotId + "; chunkGuid=" + spot.ChunkGuid +
                    "; pos=(" + spot.X.ToString("0.##", CultureInfo.InvariantCulture) + "," +
                    spot.Y.ToString("0.##", CultureInfo.InvariantCulture) + "," +
                    spot.Z.ToString("0.##", CultureInfo.InvariantCulture) + "); player=" + (int)playerRef);
                SetStatus("正在坐标传送：" + spot.DisplayName + "（可随时点「回到原点」或「圣礼城回城」）");
            }
            else
            {
                SetStatus("未知景点 ID：" + spotId);
            }
        }

        private static void ExecuteTeleportOrigin(Frame frame, PlayerRef playerRef)
        {
            if (!_savedOrigin.HasValue)
            {
                SetStatus("尚无传送前原点记录");
                return;
            }
            if (TeleportAPI.IsTeleporting(frame, playerRef))
            {
                SetStatus("正在传送中，请稍后再试");
                return;
            }

            var targetPos = new FPVector3
            {
                X = new FP { RawValue = _savedOrigin.RawX },
                Y = new FP { RawValue = _savedOrigin.RawY },
                Z = new FP { RawValue = _savedOrigin.RawZ },
            };
            var targetRot = new FP { RawValue = _savedOrigin.RawRotation };

            TeleportAPI.TeleportToPosition(
                frame,
                playerRef,
                targetPos,
                targetRot,
                "NRFWSandboxTools:origin",
                false,
                false,
                TeleportAPI.BaseHeroTpResetFlags,
                default,
                600);

            Log("teleport back to origin: " + _originSummarySnapshot);
            SetStatus("正在返回传送前原点：" + _originSummarySnapshot);
        }

        private static unsafe void ExecuteSpawnPreset(Frame frame, EntityRef hero, string assetName, long npcGuid)
        {
            PruneTrackedSpawns(frame);
            if (!SandboxToolsPolicy.CanSpawnSandboxPreset(
                _enabled,
                IsOfflineSinglePlayer(frame),
                npcGuid,
                TrackedSpawns.Count,
                _settings.MaxActiveSpawns,
                out string rejectReason))
            {
                Warn("spawn preset blocked (" + assetName + "): " + rejectReason + " (" + TrackedSpawns.Count + "/" + _settings.MaxActiveSpawns + ")");
                SetStatus("生成受限（" + rejectReason + "），当前 " + TrackedSpawns.Count + "/" + _settings.MaxActiveSpawns);
                return;
            }

            TransformComponent* heroTransform = GetSimTransform(frame, hero);
            if (heroTransform == null)
            {
                SetStatus("无法读取角色位置");
                return;
            }

            FPVector3 heroPos = heroTransform->RawPosition;
            FPVector3 heroForward = heroTransform->Forward;
            var (sx, sy, sz) = SandboxToolsPolicy.ComputeForwardSpawnPosition(
                (float)(heroPos.X.RawValue / 65536.0),
                (float)(heroPos.Y.RawValue / 65536.0),
                (float)(heroPos.Z.RawValue / 65536.0),
                (float)(heroForward.X.RawValue / 65536.0),
                (float)(heroForward.Z.RawValue / 65536.0),
                _settings.SpawnForwardDistance,
                _spawnSpreadCounter++);

            FPVector3 desiredPos = MakeFPVector3(sx, sy, sz);
            FP facing = heroTransform->Rotation;

            EntityRef spawned = SpawnNonPersistentNpc(frame, hero, new AssetRefNpcData { Id = new AssetGuid { Value = npcGuid } }, desiredPos, facing, "preset:" + assetName);
            if (spawned.IsValid)
            {
                SetStatus("已生成 " + assetName + "（追踪 " + TrackedSpawns.Count + "/" + _settings.MaxActiveSpawns + "，不写存档）");
            }
            else
            {
                SetStatus("生成失败：" + assetName + "（详见日志）");
            }
        }

        private static unsafe void ExecuteCheatSpawnEnemy(Frame frame, int playerIndex, SpawnEnemyCheatData spawnData)
        {
            var playerRef = new PlayerRef { _index = playerIndex };
            EntityRef hero = frame.GetPlayerHero(playerRef);
            if (!hero.IsValid)
            {
                hero = ResolveLocalHero(frame, out _);
            }
            if (!hero.IsValid)
            {
                Warn("cheat-router SpawnEnemy aborted: no valid hero entity for player=" + playerIndex);
                return;
            }

            FPVector3 targetPos = spawnData.Position;
            if (targetPos.X.RawValue == 0 && targetPos.Y.RawValue == 0 && targetPos.Z.RawValue == 0)
            {
                TransformComponent* heroTransform = GetSimTransform(frame, hero);
                if (heroTransform != null)
                {
                    FPVector3 hp = heroTransform->RawPosition;
                    FPVector3 hf = heroTransform->Forward;
                    var (sx, sy, sz) = SandboxToolsPolicy.ComputeForwardSpawnPosition(
                        (float)(hp.X.RawValue / 65536.0),
                        (float)(hp.Y.RawValue / 65536.0),
                        (float)(hp.Z.RawValue / 65536.0),
                        (float)(hf.X.RawValue / 65536.0),
                        (float)(hf.Z.RawValue / 65536.0),
                        _settings.SpawnForwardDistance,
                        _spawnSpreadCounter++);
                    targetPos = MakeFPVector3(sx, sy, sz);
                }
            }

            EntityRef spawned = SpawnNonPersistentNpc(
                frame,
                hero,
                spawnData.NPC,
                targetPos,
                spawnData.AngleRotation,
                "EnemySelectionScreen");

            if (spawned.IsValid)
            {
                SetStatus("刷怪器已生成 GUID " + spawnData.NPC.Id.Value + "（追踪 " + TrackedSpawns.Count + "/" + _settings.MaxActiveSpawns + "）");
            }
        }

        private static EntityRef SpawnNonPersistentNpc(
            Frame frame,
            EntityRef hero,
            AssetRefNpcData npcRef,
            FPVector3 desiredPos,
            FP angleRotation,
            string source)
        {
            EntityRef scopeEntity = StreamingAPI.FindScopeEntityForChunkContainingEntity(frame, hero);
            if (!scopeEntity.IsValid)
            {
                Warn("spawn aborted (" + source + "): FindScopeEntityForChunkContainingEntity returned invalid EntityRef.");
                return default;
            }

            FPVector3 snappedPos = SpawningAPI.SnapPositionToGround(frame, desiredPos);
            EntityRef spawned = SpawningAPI.SpawnEntity(
                frame,
                npcRef,
                snappedPos,
                angleRotation,
                scopeEntity,
                EnemyDifficulty.Normal);

            if (!spawned.IsValid)
            {
                Warn("SpawningAPI.SpawnEntity returned invalid EntityRef for guid=" + npcRef.Id.Value + " (source=" + source + ")");
                return default;
            }

            // Ensure runtime-only lifecycle: no realm-save persistence and automatic cleanup when chunk culls.
            SpawningAPI.AddDespawnOnCulledComponent(frame, spawned);
            TrackedSpawns.Add(spawned);
            _trackedSpawnCountSnapshot = TrackedSpawns.Count;

            Log("spawned non-persistent NPC: source=" + source +
                "; guid=" + npcRef.Id.Value +
                "; entity=" + spawned.Raw +
                "; scope=" + scopeEntity.Raw +
                "; pos=(" + (snappedPos.X.RawValue / 65536.0).ToString("0.00", CultureInfo.InvariantCulture) + ", " +
                (snappedPos.Y.RawValue / 65536.0).ToString("0.00", CultureInfo.InvariantCulture) + ", " +
                (snappedPos.Z.RawValue / 65536.0).ToString("0.00", CultureInfo.InvariantCulture) + ")" +
                "; tracked=" + TrackedSpawns.Count + "/" + _settings.MaxActiveSpawns);

            return spawned;
        }

        private static int ClearTrackedSpawnsInternal(Frame frame)
        {
            int destroyed = 0;
            for (int i = TrackedSpawns.Count - 1; i >= 0; i--)
            {
                EntityRef entity = TrackedSpawns[i];
                if (entity.IsValid && frame.Exists(entity))
                {
                    frame.Destroy(entity);
                    destroyed++;
                }
            }
            TrackedSpawns.Clear();
            _trackedSpawnCountSnapshot = 0;
            _spawnSpreadCounter = 0;
            return destroyed;
        }

        private static void DestroyTrackedEntityInternal(Frame frame, EntityRef target)
        {
            if (!target.IsValid) return;
            for (int i = TrackedSpawns.Count - 1; i >= 0; i--)
            {
                if (TrackedSpawns[i].Raw == target.Raw)
                {
                    if (frame.Exists(target))
                    {
                        frame.Destroy(target);
                    }
                    TrackedSpawns.RemoveAt(i);
                    _trackedSpawnCountSnapshot = TrackedSpawns.Count;
                    Log("cheat-router DestroyEntity removed tracked entity=" + target.Raw);
                    return;
                }
            }
            Log("cheat-router DestroyEntity ignored non-tracked entity=" + target.Raw);
        }

        private static void PruneTrackedSpawns(Frame frame)
        {
            for (int i = TrackedSpawns.Count - 1; i >= 0; i--)
            {
                EntityRef e = TrackedSpawns[i];
                if (!e.IsValid || !frame.Exists(e))
                {
                    TrackedSpawns.RemoveAt(i);
                }
            }
            _trackedSpawnCountSnapshot = TrackedSpawns.Count;
        }

        private static bool IsOfflineSinglePlayer(Frame frame)
        {
            if (frame == null) return false;
            bool confirmedOffline = false;
            try
            {
                confirmedOffline = Nrfw.FrameWriteGate.Allows(frame) && frame.PlayerConnectedCount <= 1;
            }
            catch { }

            int newState = confirmedOffline ? 1 : 2;
            if (_sessionOfflineState != newState)
            {
                _sessionOfflineState = newState;
                _sessionModeSnapshot = confirmedOffline ? "单机离线（已确认）" : "联机或未就绪（沙盒写入已锁定）";
                Log("session mode updated: confirmedOfflineSolo=" + confirmedOffline + "; players=" + frame.PlayerConnectedCount + "/" + frame.PlayerCount);
            }
            return confirmedOffline;
        }

        private static EntityRef ResolveLocalHero(Frame frame, out PlayerRef playerRef)
        {
            playerRef = default;
            var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
            if (hero.IsValid && frame.Exists(hero) && frame.TryGetPlayerRef(hero, out playerRef) && playerRef.IsValid)
            {
                return hero;
            }

            // Fallback in single-player: scan player slots 0..PlayerCount-1.
            int maxPlayers = System.Math.Min(frame.PlayerCount, 8);
            for (int i = 0; i < maxPlayers; i++)
            {
                var pr = new PlayerRef { _index = i };
                EntityRef candidate = frame.GetPlayerHero(pr);
                if (candidate.IsValid && frame.Exists(candidate))
                {
                    playerRef = pr;
                    return candidate;
                }
            }
            return default;
        }

        private static unsafe TransformComponent* GetSimTransform(Frame frame, EntityRef entity)
        {
            if (frame == null || !entity.IsValid) return null;
            if (_transformCompIndex <= 0)
                _transformCompIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (_transformCompIndex <= 0 || !frame.Has(entity, _transformCompIndex))
                return null;
            return (TransformComponent*)frame.GetPointer(entity, _transformCompIndex);
        }

        private static FPVector3 MakeFPVector3(float x, float y, float z) =>
            new FPVector3
            {
                X = new FP { RawValue = (long)System.Math.Round(x * 65536.0) },
                Y = new FP { RawValue = (long)System.Math.Round(y * 65536.0) },
                Z = new FP { RawValue = (long)System.Math.Round(z * 65536.0) },
            };

        // ---- Candidate Full-Chain Preflight & Controlled Solo Sandbox -------------------

        private static CandidateSessionContext BuildCandidateSessionContext(Frame frame)
        {
            long gen = Interlocked.Read(ref _sessionGeneration);
            bool confirmedReady = Nrfw.FrameWriteGate.Allows(frame);
            MoonQuantumGame game = frame?.Game;
            bool offlineSolo = game != null && game.IsOffline && frame.PlayerConnectedCount <= 1;
            IntPtr gamePtr = game != null ? game.Pointer : IntPtr.Zero;
            IntPtr storagePtr = frame?.InstanceDataStorage != null ? frame.InstanceDataStorage.Pointer : IntPtr.Zero;
            return new CandidateSessionContext(
                confirmedReady,
                offlineSolo,
                frame != null && frame.IsVerified,
                frame != null ? frame.PlayerConnectedCount : 0,
                gen,
                gamePtr,
                storagePtr);
        }

        private static void ProcessCandidateSimulationFrame(Frame frame, EntityRef hero, PlayerRef playerRef)
        {
            CandidateSessionContext ctx = BuildCandidateSessionContext(frame);
            if (ctx.IsConfirmedReady && ctx.IsOfflineSolo && ctx.IsVerifiedFrame && ctx.GamePointer != IntPtr.Zero && ctx.StoragePointer != IntPtr.Zero)
            {
                bool changed = false;
                ulong activePrimaryRaw = 0;
                lock (CandidateStateLock)
                {
                    CandidateStateMachine.BindFramePointers(ctx.GamePointer, ctx.StoragePointer);
                    if (CandidateStateMachine.ActiveSolo != null)
                    {
                        activePrimaryRaw = CandidateStateMachine.ActiveSolo.PrimaryEntityRaw;
                    }
                }

                if (activePrimaryRaw != 0)
                {
                    TrackCandidateDerivatives(frame, activePrimaryRaw);
                    string completedKey;
                    bool completed;
                    lock (CandidateStateLock)
                    {
                        completed = CandidateStateMachine.PruneAndCheckSoloCompleted(
                            raw => frame.Exists(new EntityRef { Raw = raw }),
                            raw => AiUtils.ExistsAlive(frame, new EntityRef { Raw = raw }),
                            out completedKey);
                    }
                    if (completed && !string.IsNullOrEmpty(completedKey))
                    {
                        changed = true;
                        Log(CandidatePreflightFormatter.FormatStructuredLog(
                            "complete",
                            new PreflightResult
                            {
                                Key = completedKey,
                                NpcDisplay = completedKey,
                                ViewDisplay = "-",
                                AvatarDisplay = "-",
                                CostumeDisplay = "-",
                                Passed = true,
                            },
                            "solo_passed",
                            "primary-and-derivatives-cleared"));
                        SetStatus("候选单体测试完成：" + completedKey);
                    }
                }

                long currentGen = ctx.SessionGeneration;
                if (_self?._prefCandidatePreflightOnReady?.Value == true &&
                    _preflightedSessionGeneration != currentGen &&
                    Core.AssetCtx != null &&
                    PoolingSystem.Active != null &&
                    ViewPreflightCache.HasWarmSnapshotForCandidates(Core.AssetCtx.Pointer, PoolingSystem.Active.Pointer))
                {
                    _preflightedSessionGeneration = currentGen;
                    RunCandidatePreflightAll(frame);
                    changed = true;
                }

                string autoPreset = _self?._prefCandidateSoloPreset?.Value;
                if (_self?._prefCandidateSoloEnabled?.Value == true &&
                    !string.IsNullOrWhiteSpace(autoPreset) &&
                    _autoSoloAttemptedGeneration != currentGen &&
                    _preflightedSessionGeneration == currentGen &&
                    hero.IsValid &&
                    playerRef.IsValid)
                {
                    _autoSoloAttemptedGeneration = currentGen;
                    if (CandidateRegistry.TryGetByKey(autoPreset.Trim(), out CandidateSpec autoSpec))
                    {
                        EnqueueCandidateSoloSpawn(autoSpec.Key);
                    }
                    else
                    {
                        Warn("[candidate] op=reject key=" + autoPreset.Trim() + " npc=- view=- avatar=- costume=- result=rejected reason=unknown-candidate-preset");
                    }
                }

                if (changed)
                {
                    PublishCandidateAppDomainSnapshot();
                }
            }

            while (PendingCandidateRequests.TryDequeue(out CandidateSimRequest req))
            {
                string rejectReason;
                bool allowed;
                lock (CandidateStateLock)
                {
                    allowed = CandidateStateMachine.TryBeginConsumeRequest(req, ctx, out rejectReason);
                }

                if (!allowed)
                {
                    Log(CandidatePreflightFormatter.FormatStructuredLog(
                        "reject",
                        new PreflightResult
                        {
                            Key = string.IsNullOrWhiteSpace(req.CandidateKey) ? "-" : req.CandidateKey,
                            NpcDisplay = "-",
                            ViewDisplay = "-",
                            AvatarDisplay = "-",
                            CostumeDisplay = "-",
                        },
                        "rejected",
                        rejectReason));
                    SetStatus("候选请求已拒绝：" + rejectReason);
                    continue;
                }

                switch (req.Kind)
                {
                    case CandidateRequestKind.PreflightAll:
                        RunCandidatePreflightAll(frame);
                        PublishCandidateAppDomainSnapshot();
                        break;

                    case CandidateRequestKind.PreflightOne:
                        if (CandidateRegistry.TryGetByKey(req.CandidateKey, out CandidateSpec oneSpec))
                        {
                            RunCandidatePreflightOne(frame, oneSpec);
                            PublishCandidateAppDomainSnapshot();
                        }
                        break;

                    case CandidateRequestKind.SoloSpawn:
                        if (_self?._prefCandidateSoloEnabled?.Value != true)
                        {
                            Log(CandidatePreflightFormatter.FormatStructuredLog(
                                "reject",
                                new PreflightResult { Key = req.CandidateKey },
                                "rejected",
                                "candidate-solo-entry-disabled"));
                            break;
                        }
                        if (!hero.IsValid || !playerRef.IsValid)
                        {
                            Log(CandidatePreflightFormatter.FormatStructuredLog(
                                "reject",
                                new PreflightResult { Key = req.CandidateKey },
                                "rejected",
                                "local-hero-not-ready"));
                            break;
                        }
                        if (CandidateRegistry.TryGetByKey(req.CandidateKey, out CandidateSpec spawnSpec))
                        {
                            ExecuteCandidateSoloSpawn(frame, hero, spawnSpec, default, default, useForwardPos: true, source: "solo-entry");
                        }
                        break;

                    case CandidateRequestKind.SoloClear:
                        int cleared = ClearCandidateEntitiesInternal(frame, "solo-clear");
                        SetStatus("已清理受控单体候选实体：" + cleared + " 个");
                        PublishCandidateAppDomainSnapshot();
                        break;
                }
            }
        }

        private static unsafe void TrackCandidateDerivatives(Frame frame, ulong activePrimaryRaw)
        {
            if (frame == null || activePrimaryRaw == 0) return;
            try
            {
                if (_minionCompIndex <= 0)
                    _minionCompIndex = ComponentTypeId.GetComponentIndex("MinionComponent");
                if (_minionCompIndex <= 0) return;

                _candidateEntityScanList ??= new Il2CppSystem.Collections.Generic.List<EntityRef>(256);
                _candidateEntityScanList.Clear();
                frame.GetAllEntityRefs(_candidateEntityScanList);

                int count = _candidateEntityScanList.Count;
                for (int i = 0; i < count; i++)
                {
                    EntityRef minion = _candidateEntityScanList[i];
                    if (!minion.IsValid || minion.Raw == activePrimaryRaw) continue;
                    if (!frame.Has(minion, _minionCompIndex)) continue;
                    MinionComponent* comp = (MinionComponent*)frame.GetPointer(minion, _minionCompIndex);
                    if (comp == null || comp->Parent.Raw != activePrimaryRaw) continue;
                    bool added;
                    lock (CandidateStateLock)
                    {
                        added = CandidateStateMachine.RecordDerivativeEntity(minion.Raw);
                    }
                    if (added)
                    {
                        Log("[candidate] op=derivative key=" + (CandidateStateMachine.ActiveSolo?.CandidateKey ?? "-") +
                            " primary=" + activePrimaryRaw + " derivative=" + minion.Raw + " result=tracked reason=minion-parent-match");
                    }
                }
            }
            catch (Exception e)
            {
                RecordRuntimeError("TrackCandidateDerivatives", e);
            }
        }

        private static void RunCandidatePreflightAll(Frame frame)
        {
            int passedCount = 0;
            foreach (CandidateSpec spec in CandidateRegistry.Candidates)
            {
                PreflightResult result = RunCandidatePreflightOne(frame, spec);
                if (result.Passed) passedCount++;
            }
            Log("[candidate] preflight summary: passed=" + passedCount + "/" + CandidateRegistry.Candidates.Length);
            SetStatus("候选预检完成：" + passedCount + "/" + CandidateRegistry.Candidates.Length + " 通过");
        }

        private static PreflightResult RunCandidatePreflightOne(Frame frame, CandidateSpec spec)
        {
            var reader = new SandboxCandidateAssetReader(frame);
            PreflightResult result = CandidatePreflightEngine.Verify(spec, reader);
            lock (CandidateStateLock)
            {
                CandidateStateMachine.RecordPreflightResult(result);
            }
            Log(CandidatePreflightFormatter.FormatStructuredLog("preflight", result));
            return result;
        }

        private static unsafe void ExecuteCandidateCheatSpawn(
            Frame frame,
            int playerIndex,
            CandidateSpec spec,
            SpawnEnemyCheatData spawnData)
        {
            CandidateSessionContext ctx = BuildCandidateSessionContext(frame);
            if (!ctx.IsConfirmedReady || !ctx.IsOfflineSolo || !ctx.IsVerifiedFrame || ctx.PlayerConnectedCount > 1)
            {
                Log(CandidatePreflightFormatter.FormatStructuredLog(
                    "reject",
                    new PreflightResult { Key = spec.Key, NpcDisplay = spec.NpcAssetName + ":" + spec.NpcGuid },
                    "rejected",
                    !ctx.IsConfirmedReady ? "excavation-mode-not-confirmed-ready" : "session-gate-blocked"));
                return;
            }
            if (_self?._prefCandidateSoloEnabled?.Value != true)
            {
                Log(CandidatePreflightFormatter.FormatStructuredLog(
                    "reject",
                    new PreflightResult { Key = spec.Key, NpcDisplay = spec.NpcAssetName + ":" + spec.NpcGuid },
                    "rejected",
                    "candidate-solo-entry-disabled"));
                return;
            }
            lock (CandidateStateLock)
            {
                CandidateStateMachine.BindFramePointers(ctx.GamePointer, ctx.StoragePointer);
                if (CandidateStateMachine.HasAnyActiveSolo)
                {
                    Log(CandidatePreflightFormatter.FormatStructuredLog(
                        "reject",
                        new PreflightResult { Key = spec.Key, NpcDisplay = spec.NpcAssetName + ":" + spec.NpcGuid },
                        "rejected",
                        "solo-active-cap-reached"));
                    SetStatus("候选单体测试已有激活个体，请先清理后再生成");
                    return;
                }
            }

            var playerRef = new PlayerRef { _index = playerIndex };
            EntityRef hero = frame.GetPlayerHero(playerRef);
            if (!hero.IsValid) hero = ResolveLocalHero(frame, out _);
            if (!hero.IsValid)
            {
                Warn("candidate cheat spawn aborted: no valid hero entity.");
                return;
            }

            FPVector3 targetPos = spawnData.Position;
            bool useForward = targetPos.X.RawValue == 0 && targetPos.Y.RawValue == 0 && targetPos.Z.RawValue == 0;
            ExecuteCandidateSoloSpawn(frame, hero, spec, targetPos, spawnData.AngleRotation, useForward, "EnemySelectionScreen:candidate");
        }

        private static unsafe void ExecuteCandidateSoloSpawn(
            Frame frame,
            EntityRef hero,
            CandidateSpec spec,
            FPVector3 explicitPos,
            FP explicitRot,
            bool useForwardPos,
            string source)
        {
            PreflightResult preflight = RunCandidatePreflightOne(frame, spec);
            if (!preflight.Passed)
            {
                Log(CandidatePreflightFormatter.FormatStructuredLog("spawn", preflight, "rejected", preflight.Reason));
                SetStatus("候选预检未通过（已拒绝生成）：" + spec.Key + " -> " + preflight.Reason);
                PublishCandidateAppDomainSnapshot();
                return;
            }

            EntityRef scopeEntity = StreamingAPI.FindScopeEntityForChunkContainingEntity(frame, hero);
            if (!scopeEntity.IsValid)
            {
                Log(CandidatePreflightFormatter.FormatStructuredLog("spawn", preflight, "rejected", "invalid-chunk-scope"));
                return;
            }

            FPVector3 desiredPos = explicitPos;
            FP facing = explicitRot;
            if (useForwardPos)
            {
                TransformComponent* heroTransform = GetSimTransform(frame, hero);
                if (heroTransform == null)
                {
                    Log(CandidatePreflightFormatter.FormatStructuredLog("spawn", preflight, "rejected", "missing-hero-transform"));
                    return;
                }
                FPVector3 hp = heroTransform->RawPosition;
                FPVector3 hf = heroTransform->Forward;
                var (sx, sy, sz) = SandboxToolsPolicy.ComputeForwardSpawnPosition(
                    (float)(hp.X.RawValue / 65536.0),
                    (float)(hp.Y.RawValue / 65536.0),
                    (float)(hp.Z.RawValue / 65536.0),
                    (float)(hf.X.RawValue / 65536.0),
                    (float)(hf.Z.RawValue / 65536.0),
                    _settings.SpawnForwardDistance,
                    0);
                desiredPos = MakeFPVector3(sx, sy, sz);
                facing = heroTransform->Rotation;
            }

            FPVector3 snappedPos = SpawningAPI.SnapPositionToGround(frame, desiredPos);
            var npcRef = new AssetRefNpcData { Id = new AssetGuid { Value = spec.NpcGuid } };
            EntityRef spawned = SpawningAPI.SpawnEntity(
                frame,
                npcRef,
                snappedPos,
                facing,
                scopeEntity,
                EnemyDifficulty.Normal);

            if (!spawned.IsValid)
            {
                Log(CandidatePreflightFormatter.FormatStructuredLog("spawn", preflight, "fail", "spawn-entity-returned-invalid"));
                SetStatus("候选生成失败：" + spec.Key);
                PublishCandidateAppDomainSnapshot();
                return;
            }

            SpawningAPI.AddDespawnOnCulledComponent(frame, spawned);
            bool recorded;
            long gen = Interlocked.Read(ref _sessionGeneration);
            lock (CandidateStateLock)
            {
                recorded = CandidateStateMachine.RecordSoloSpawned(spec.Key, gen, spawned.Raw);
            }
            if (!recorded)
            {
                if (frame.Exists(spawned)) frame.Destroy(spawned);
                Log(CandidatePreflightFormatter.FormatStructuredLog("spawn", preflight, "rejected", "state-machine-solo-record-failed"));
                PublishCandidateAppDomainSnapshot();
                return;
            }

            Log(CandidatePreflightFormatter.FormatStructuredLog("spawn", preflight, "spawned", source + ":entity=" + spawned.Raw));
            SetStatus("已生成候选单体：" + spec.DisplayName + "（entity=" + spawned.Raw + "）");
            PublishCandidateAppDomainSnapshot();
        }

        private static int ClearCandidateEntitiesInternal(Frame frame, string reason)
        {
            ulong[] toDestroy;
            string clearedKey;
            lock (CandidateStateLock)
            {
                toDestroy = CandidateStateMachine.TakeEntitiesToClear(out clearedKey);
            }

            int destroyed = 0;
            for (int i = 0; i < toDestroy.Length; i++)
            {
                var entity = new EntityRef { Raw = toDestroy[i] };
                if (entity.IsValid && frame.Exists(entity))
                {
                    frame.Destroy(entity);
                    destroyed++;
                }
            }

            if (!string.IsNullOrEmpty(clearedKey))
            {
                Log(CandidatePreflightFormatter.FormatStructuredLog(
                    "clear",
                    new PreflightResult
                    {
                        Key = clearedKey,
                        NpcDisplay = clearedKey,
                        ViewDisplay = "-",
                        AvatarDisplay = "-",
                        CostumeDisplay = "-",
                    },
                    "cleared",
                    reason + ":destroyed=" + destroyed));
            }
            return destroyed;
        }

        private static bool TryDestroyTrackedCandidateEntity(Frame frame, EntityRef target)
        {
            if (!target.IsValid) return false;
            bool isTracked;
            lock (CandidateStateLock)
            {
                isTracked = CandidateStateMachine.IsTrackedEntity(target.Raw);
            }
            if (!isTracked) return false;

            if (CandidateStateMachine.ActiveSolo != null && CandidateStateMachine.ActiveSolo.PrimaryEntityRaw == target.Raw)
            {
                ClearCandidateEntitiesInternal(frame, "cheat-destroy-primary");
            }
            else if (frame.Exists(target))
            {
                frame.Destroy(target);
                Log("[candidate] op=clear-derivative entity=" + target.Raw + " result=cleared reason=cheat-destroy");
            }
            PublishCandidateAppDomainSnapshot();
            return true;
        }
    }
}
