using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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
            public Nrfw.ActorStamp Actor { get; }
            public SimRequestKind Kind { get; }
            public string TargetId { get; }
            public long TargetGuid { get; }
            public bool RecordOrigin { get; }
            public Action<string> Receipt { get; }

            public SimRequest(SimRequestKind kind, string targetId, long targetGuid, bool recordOrigin = false)
            {
                Actor = _actor;
                Receipt = Nrfw.Ui.HubActionReceipt.Capture("sandbox_tools/" + kind + "/" + targetId);
                Kind = kind;
                TargetId = targetId ?? "";
                TargetGuid = targetGuid;
                RecordOrigin = recordOrigin;
            }
        }

        [ThreadStatic] private static Action<string> _consumerReceipt;
        private static readonly ConcurrentQueue<SimRequest> PendingSimRequests = new();
        private static readonly List<EntityRef> TrackedSpawns = new();

        private static volatile Nrfw.ActorStamp _actor = new(0, 0);
        private static int _sessionOfflineState; // 0 = unknown, 1 = offline solo, 2 = online/multiplayer
        private static int _spawnSpreadCounter;
        private static int _transformCompIndex = -1;
        private static OriginAnchor _savedOrigin;

        // Snapshot fields read by IMGUI on the main thread
        private static volatile bool[] _presetSafe;
        private static volatile int _trackedSpawnCountSnapshot;
        private static volatile bool _hasOriginSnapshot;
        private static volatile string _originSummarySnapshot = "未记录";
        private sealed record Position(long X, long Y, long Z)
        {
            public override string ToString() => FormattableString.Invariant($"({X / 65536.0:0.0}, {Y / 65536.0:0.0}, {Z / 65536.0:0.0})");
        }
        private static volatile Position _heroPosition;
        private static string _heroPosSummarySnapshot => _heroPosition?.ToString() ?? "未进入世界";
        private static volatile string _sessionModeSnapshot = "待检测";

        // ---- Main-thread request enqueue helpers ----------------------------------------

        private static bool EnqueueTeleportSpot(ScenicSpotDefinition spot)
        {
            bool recordOrigin = spot.Category != ScenicSpotCategory.SafeReturn;
            if (!QueueRequest(new SimRequest(SimRequestKind.TeleportSpot, spot.Id, spot.SpawnPointGuid, recordOrigin))) return false;
            SetStatus("已请求传送至：" + spot.DisplayName);
            return true;
        }

        private static bool EnqueueTeleportOrigin()
        {
            if (!_hasOriginSnapshot)
            {
                SetStatus("尚无传送前原点记录，请先传送到任意景点");
                return false;
            }
            if (!QueueRequest(new SimRequest(SimRequestKind.TeleportOrigin, "origin", 0L))) return false;
            SetStatus("已请求返回传送前原点：" + _originSummarySnapshot);
            return true;
        }

        private static void EnqueueSpawnPreset(SandboxNpcPreset preset)
        {
            if (!QueueRequest(new SimRequest(SimRequestKind.SpawnPreset, preset.AssetName, preset.NpcGuid))) return;
            SetStatus("已请求在前方生成：" + preset.DisplayName);
        }

        private static void EnqueueClearTrackedSpawns()
        {
            if (!QueueRequest(new SimRequest(SimRequestKind.ClearTrackedSpawns, "clear", 0L))) return;
            SetStatus("已请求清理全部已生成实体");
        }

        private static bool QueueRequest(SimRequest request)
        {
            if (request.Actor.Hero == 0 || Nrfw.HookFaults.Disabled(nameof(AfterEndOfFrame)))
            { SetStatus("未取得离线角色或沙盒已熔断"); return false; }
            PendingSimRequests.Enqueue(request);
            return true;
        }

        // ---- Simulation-thread Harmony callbacks ----------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!_enabled || __result == null) return;
                ResetSimulation();
            }
            catch (Exception e) { RecordRuntimeError(nameof(AfterCreateSystems), e); }
        }

        private static void BeforeGameDestroy()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { ResetSimulation(); }
            catch (Exception e) { RecordRuntimeError(nameof(BeforeGameDestroy), e); }
        }

        private static void ResetSimulation()
        {
                _actor = new(_actor.Generation + 1, 0);
                Nrfw.HookFaults.Reset();
                DropRequests("new-session");
                _transformCompIndex = -1;
                TrackedSpawns.Clear();
                _savedOrigin = default;
                _spawnSpreadCounter = 0;
                _sessionOfflineState = 0;
                _presetSafe = null;
                _trackedSpawnCountSnapshot = 0;
                _hasOriginSnapshot = false;
                _originSummarySnapshot = "未记录";
                _heroPosition = null;
                _sessionModeSnapshot = "待检测";
                Log("sandbox state reset: generation=" + _actor.Generation);
        }

        // Prefix on CommandProcessingSystem.DispatchPlayerCommand (0x06041CB0):
        // Native ExecuteCheatPlayerCommand (0x009D7000) is a 3-byte folded ret stub inlined out of DispatchPlayerCommand.
        // Both the identifier and the serializer payload must use the private read cursor.
        private static bool BeforeDispatchPlayerCommand(
            CommandProcessingSystem __instance,
            Frame __0,
            int __1,
            BitStream __2,
            FrameSerializer __3)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            try
            {
                if (!_enabled || Nrfw.HookFaults.Disabled(nameof(BeforeDispatchPlayerCommand)) || __0 == null || __2 == null || __3 == null || __2.Done || !__2.Reading) return true;
                if (__3.Stream?.Pointer != __2.Pointer || __2.Capacity * 8L - __2.Position < 16) return true;
                var probe = new BitStream(__2.Data, __2.Capacity, __2.Offset) { Reading = true, Position = __2.Position };
                if (probe.ReadUShort() != SandboxToolsPolicy.PlayerCommandIdCheat)
                { Nrfw.HookFaults.Success(nameof(BeforeDispatchPlayerCommand)); return true; }
                var serializer = new FrameSerializer(__3.Mode, __0, probe.Cast<IBitStream>()) { InputMode = __3.InputMode };
                var command = new CheatPlayerCommand();
                command.SerializeCommand(probe, serializer);
                if (probe.Overflowing) throw new InvalidOperationException("truncated cheat command");

                bool isOffline = IsOfflineSinglePlayer(__0);
                bool isVerified = __0.IsVerified;
                if (isOffline && isVerified) PruneTrackedSpawns(__0);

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
                    __2.Position = probe.Position;
                    Nrfw.HookFaults.Success(nameof(BeforeDispatchPlayerCommand));
                    return false;
                }

                switch (decision.Action)
                {
                    case CheatRouteAction.SpawnEnemy:
                        ExecuteCheatSpawnEnemy(__0, __1, spawnData);
                        break;

                    case CheatRouteAction.DespawnTracked:
                        int cleared = ClearTrackedSpawnsInternal(__0);
                        Log("cheat-router DespawnEnemies cleared " + cleared + " tracked sandbox entity(ies).");
                        SetStatus("刷怪器已清理 " + cleared + " 个追踪实体");
                        break;

                    case CheatRouteAction.DestroyTrackedEntity:
                        DestroyTrackedEntityInternal(__0, command.Data.DestroyEntityData.Entity);
                        break;
                }

                __2.Position = probe.Position;
                Nrfw.HookFaults.Success(nameof(BeforeDispatchPlayerCommand));
                return false;
            }
            catch (Exception e)
            {
                RecordRuntimeError(nameof(BeforeDispatchPlayerCommand), e);
                return true;
            }
        }

        private static unsafe void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!_enabled || Nrfw.HookFaults.Disabled(nameof(AfterEndOfFrame)) || __0 == null) return;
                if (!__0.IsVerified) { if (!PendingSimRequests.IsEmpty) DropRequests("unverified"); return; }
                bool isOffline = IsOfflineSinglePlayer(__0);
                PlayerRef playerRef = default;
                EntityRef hero = isOffline ? ResolveLocalHero(__0, out playerRef) : default;
                if (_actor.Hero != hero.Raw)
                {
                    _actor = new(_actor.Generation, hero.Raw);
                    _heroPosition = null;
                    _savedOrigin = default; _hasOriginSnapshot = false; _originSummarySnapshot = "未记录";
                }

                if (isOffline && hero.IsValid && _presetSafe == null)
                {
                    var presets = SandboxToolsPolicy.NpcPresets;
                    var safe = new bool[presets.Length];
                    for (int i = 0; i < presets.Length; i++)
                    {
                        string miss = NpcPreflight.Inspect(__0, presets[i].NpcGuid);
                        safe[i] = miss == null;
                        if (miss != null) Warn("preset hidden: " + miss);
                    }
                    _presetSafe = safe;
                }
                if (hero.IsValid && (__0.Number & 15) == 0 && PositionVisible)
                {
                    TransformComponent* heroTransform = GetSimTransform(__0, hero);
                    if (heroTransform != null)
                    {
                        FPVector3 pos = heroTransform->RawPosition;
                        _heroPosition = new(pos.X.RawValue, pos.Y.RawValue, pos.Z.RawValue);
                    }
                }

                if ((__0.Number & 15) == 0)
                {
                    PruneTrackedSpawns(__0);
                }

                while (PendingSimRequests.TryDequeue(out SimRequest request))
                {
                    _consumerReceipt = request.Receipt;
                    if (!request.Actor.Allows(_actor, true, isOffline))
                    {
                        Warn("blocked sandbox simulation request (" + request.Kind + "): stale or offline guard; generation=" + request.Actor.Generation + "; hero=" + request.Actor.Hero + ". ");
                        SetStatus("仅限单机离线模式：联机会话已拦截沙盒写入");
                        continue;
                    }

                    if (!hero.IsValid || !playerRef.IsValid)
                    {
                        Warn("skipped sandbox request (" + request.Kind + "): local hero not bound yet.");
                        SetStatus("本地角色尚未就绪，请进入游戏世界后重试");
                        continue;
                    }

                    string site = request.Kind.ToString();
                    if (Nrfw.HookFaults.Disabled(site)) { Warn("dropped disabled request: " + site); request.Receipt?.Invoke("拒绝：功能已熔断"); continue; }
                    try
                    {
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
                        Nrfw.HookFaults.Success(site);
                    }
                    catch (Exception e) { request.Receipt?.Invoke("失败：" + e.Message); RecordRuntimeError(site, e); }
                    finally { _consumerReceipt = null; }
                }
                Nrfw.HookFaults.Success(nameof(AfterEndOfFrame));
            }
            catch (Exception e)
            {
                _consumerReceipt?.Invoke("失败：" + e.Message);
                if (_actor.Hero != 0) _actor = new(_actor.Generation, 0);
                DropRequests("frame unavailable");
                RecordRuntimeError(nameof(AfterEndOfFrame), e);
            }
            finally { _consumerReceipt = null; }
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
                FP targetRot = new FP { RawValue = (long)Math.Round(spot.Rotation * 65536.0) };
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
        }

        private static unsafe void ExecuteCheatSpawnEnemy(Frame frame, int playerIndex, SpawnEnemyCheatData spawnData)
        {
            PlayerRef playerRef = playerIndex;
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
            string miss = NpcPreflight.Inspect(frame, npcRef.Id.Value);
            if (miss != null)
            {
                Warn("spawn blocked (" + source + "): " + miss);
                SetStatus("拒绝生成：" + miss);
                return default;
            }
            EntityRef scopeEntity = StreamingAPI.FindScopeEntityForChunkContainingEntity(frame, hero);
            if (!scopeEntity.IsValid)
            {
                SetStatus("生成失败：区块未就绪");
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
                SetStatus("生成失败：详见日志");
                Warn("SpawningAPI.SpawnEntity returned invalid EntityRef for guid=" + npcRef.Id.Value + " (source=" + source + ")");
                return default;
            }

            // Ensure runtime-only lifecycle: no realm-save persistence and automatic cleanup when chunk culls.
            TrackedSpawns.Add(spawned);
            try { SpawningAPI.AddDespawnOnCulledComponent(frame, spawned); }
            catch { frame.Destroy(spawned); TrackedSpawns.Remove(spawned); throw; }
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
            bool offline = frame.Game?.IsOffline == true && frame.PlayerConnectedCount == 1;
            int state = offline ? 1 : 2;
            if (_sessionOfflineState == state) return offline;
            _sessionOfflineState = state;
            _sessionModeSnapshot = offline ? "单机离线（已启用）" : "联机会话（沙盒写入已锁定）";
            Log("session mode detected: offlineSolo=" + offline + "; players=" + frame.PlayerConnectedCount + "/" + frame.PlayerCount);
            return offline;
        }

        private static void DropRequests(string reason)
        {
            int n = 0; while (PendingSimRequests.TryDequeue(out var request)) { request.Receipt?.Invoke("拒绝：" + reason); ++n; }
            if (n > 0) Warn($"dropped {n} sandbox requests: {reason}; generation={_actor.Generation}");
        }

        private static EntityRef ResolveLocalHero(Frame frame, out PlayerRef playerRef)
        {
            playerRef = default;
            // Resolve the current binding in the simulation, not from a previous view frame.
            int maxPlayers = Math.Min(frame.PlayerCount, 8);
            for (int i = 0; i < maxPlayers; i++)
            {
                PlayerRef pr = i;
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
                X = new FP { RawValue = (long)Math.Round(x * 65536.0) },
                Y = new FP { RawValue = (long)Math.Round(y * 65536.0) },
                Z = new FP { RawValue = (long)Math.Round(z * 65536.0) },
            };
    }
}
