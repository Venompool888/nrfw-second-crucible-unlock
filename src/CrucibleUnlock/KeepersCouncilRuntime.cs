using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    /// <summary>
    /// Runtime orchestrator for T-072 Keepers 3-Boss Council live coordinated encounter
    /// (BossBattleType=110, AiCoordinatorSystem::UpdateKeepers).
    /// Strictly gated by ExcavationModeReady + offline solo mode; zero save serialization.
    /// </summary>
    internal static class KeepersCouncilRuntime
    {
        private enum RequestKind
        {
            Summon = 1,
            Dismiss = 2,
        }

        internal const string OwnerId = "NRFW.CrucibleUnlock.KeepersCouncilRuntime";
        private const string ExcavationStateKey = "NRFW.ExcavationMode.State";

        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static volatile bool _isOfflineSession;
        private static volatile bool _excavationReady;
        private static volatile bool _coordinatorAssetReady;
        private static volatile bool _hasActiveCouncil;
        private static volatile bool _hasTrackedEphemeral;
        private static long _boundHeroRaw;
        private static double _lastSummonClockSeconds = -100.0;
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private static readonly ConcurrentQueue<RequestKind> PendingRequests = new ConcurrentQueue<RequestKind>();
        private static readonly object Sync = new object();
        private static readonly KeepersCouncilTracker Tracker = new KeepersCouncilTracker();
        private static readonly HashSet<ulong> RetiredEphemeralRaw = new HashSet<ulong>();
        private static readonly List<ulong> PruneBuffer = new List<ulong>(8);

        private static ulong _activeGsRaw;
        private static ulong _activeSs1Raw;
        private static ulong _activeSs2Raw;
        private static ulong _activeCoordRaw;

        private static NpcInstanceData _gsInstanceData;
        private static NpcInstanceData _ss1InstanceData;
        private static NpcInstanceData _ss2InstanceData;

        private static int _transformComponentIndex = -1;
        private static int _healthComponentIndex = -1;
        private static int _aiCoordinatorComponentIndex = -1;
        private static int _healthAmountOffset = -1;
        private static int _healthMaxAmountOffset = -1;
        private static int _aiPhaseOffset = -1;
        private static bool _healthOffsetsValid;
        private static bool _aiPhaseOffsetValid;
        private static bool _indicesResolved;

        private static volatile KeepersCouncilSnapshot _snapshot = new KeepersCouncilSnapshot();
        private static string _statusMessage = "待命（按下方按钮召唤守誓者三人议会）";

        internal static bool Enabled => _enabled;
        internal static KeepersCouncilSnapshot CurrentSnapshot => _snapshot;

        internal static void Install()
        {
            if (_harmony != null) throw new InvalidOperationException("Keepers council runtime is already installed.");
            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(
                    owner,
                    typeof(EndOfFrameSystem),
                    "Update",
                    new[] { typeof(Frame) },
                    typeof(KeepersCouncilRuntime),
                    postfix: nameof(AfterEndOfFrame));

                TrialRepairLog.Patch(
                    owner,
                    typeof(AttachmentAPI.NpcData),
                    "GetNpcInstanceData",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(KeepersCouncilRuntime),
                    postfix: nameof(AfterGetNpcInstanceData));

                TrialRepairLog.Patch(
                    owner,
                    typeof(GameSaveData),
                    "StoreEntitySaveData",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AssetGuid) },
                    typeof(KeepersCouncilRuntime),
                    prefix: nameof(BeforeStoreEntitySaveData),
                    returnType: typeof(bool));

                _harmony = owner;
                _enabled = true;
                TrialRepairLog.Write("[keepers-council] installed 3 runtime hooks (EndOfFrameSystem.Update, NpcData.GetNpcInstanceData, GameSaveData.StoreEntitySaveData)");
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        internal static void ResetSessionState(Frame frame)
        {
            while (PendingRequests.TryDequeue(out _)) { }
            Interlocked.Exchange(ref _boundHeroRaw, 0L);

            lock (Sync)
            {
                RetiredEphemeralRaw.Clear();
                ClearActiveIdsLocked();
                Tracker.Reset();
                _lastSummonClockSeconds = -100.0;
                _excavationReady = ReadExcavationReady();
                _isOfflineSession = frame != null && frame.Game != null && frame.Game.IsOffline;
                _coordinatorAssetReady = frame != null && CrucibleExpansionRuntime.IsCoordinatorAssetReady(frame);
                _statusMessage = "待命（按下方按钮召唤守誓者三人议会）";
                PublishSnapshotLocked(frame);
            }
        }

        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            ResetSessionState(null);
        }

        internal static void CaptureHeroFromMainThread()
        {
            try
            {
                ulong raw = 0UL;
                var viewFrame = ViewFrame.Active;
                if (viewFrame != null && !viewFrame.IsDisposed)
                {
                    var players = viewFrame.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                Interlocked.Exchange(ref _boundHeroRaw, unchecked((long)raw));
            }
            catch
            {
                // Ignore transient view teardown on main thread.
            }
        }

        internal static bool RequestSummon()
        {
            if (!_enabled) return false;
            CaptureHeroFromMainThread();
            PendingRequests.Enqueue(RequestKind.Summon);
            return true;
        }

        internal static bool RequestDismiss()
        {
            if (!_enabled) return false;
            PendingRequests.Enqueue(RequestKind.Dismiss);
            return true;
        }

        private static bool ReadExcavationReady() =>
            string.Equals(AppDomain.CurrentDomain.GetData(ExcavationStateKey) as string, "ready", StringComparison.Ordinal);

        private static bool BeforeStoreEntitySaveData(EntityRef __1)
        {
            if (!_hasTrackedEphemeral) return true;
            ulong raw = __1.Raw;
            if (raw == 0UL) return true;
            if (raw == _activeGsRaw || raw == _activeSs1Raw || raw == _activeSs2Raw || raw == _activeCoordRaw)
                return false;
            lock (Sync)
            {
                if (RetiredEphemeralRaw.Contains(raw) || Tracker.IsEphemeralEntity(raw))
                    return false;
            }
            return true;
        }

        private static void AfterGetNpcInstanceData(EntityRef __1, ref NpcInstanceData __result)
        {
            if (!_hasActiveCouncil || __result != null) return;
            if (!KeepersCouncilPolicy.TryResolvePureId(__1.Raw, _activeGsRaw, _activeSs1Raw, _activeSs2Raw, out long pureId))
                return;

            if (pureId == KeepersCouncilPolicy.GreatSwordPureId)
                __result = _gsInstanceData;
            else if (pureId == KeepersCouncilPolicy.SwordShield1PureId)
                __result = _ss1InstanceData;
            else if (pureId == KeepersCouncilPolicy.SwordShield2PureId)
                __result = _ss2InstanceData;
        }

        private static unsafe void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;

            bool isOffline = __0.Game != null && __0.Game.IsOffline;
            bool excavationReady = ReadExcavationReady();
            _isOfflineSession = isOffline;
            _excavationReady = excavationReady;

            try
            {
                while (PendingRequests.TryDequeue(out var req))
                {
                    if (req == RequestKind.Dismiss)
                    {
                        DismissInternal(__0, "已解散守誓者三人议会。");
                        continue;
                    }

                    if (req == RequestKind.Summon)
                    {
                        double elapsed = Clock.Elapsed.TotalSeconds - _lastSummonClockSeconds;
                        bool enemiesReady = EnemyRestorationRuntime.IsSimulationViewsReady(__0);
                        bool coordReady = CrucibleExpansionRuntime.IsCoordinatorAssetReady(__0);
                        if (!KeepersCouncilPolicy.CanSummon(
                            CrucibleExpansionRuntime.Config.EnableKeepersCoordinator,
                            excavationReady,
                            isOffline,
                            enemiesReady,
                            coordReady,
                            elapsed,
                            out string rejectReason))
                        {
                            SetStatus(rejectReason);
                            TrialRepairLog.Write("[keepers-council] SUMMON REJECTED: " + rejectReason);
                            continue;
                        }

                        ulong heroRaw = unchecked((ulong)Interlocked.Read(ref _boundHeroRaw));
                        var hero = new EntityRef { Raw = heroRaw };
                        if (!hero.IsValid || !EntityRefExtensions.Exists(hero, __0))
                        {
                            const string msg = "未检测到有效主角实体，请先进入游戏世界后再召唤。";
                            SetStatus(msg);
                            TrialRepairLog.Write("[keepers-council] SUMMON REJECTED: invalid hero entity");
                            continue;
                        }

                        SummonInternal(__0, hero);
                    }
                }

                UpdateCouncilState(__0);
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[keepers-council] ERROR in EndOfFrame: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void ResolveIndicesAndOffsets()
        {
            if (_indicesResolved) return;
            _transformComponentIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
            _healthComponentIndex = ComponentTypeId.GetComponentIndex("HealthComponent");
            _aiCoordinatorComponentIndex = ComponentTypeId.GetComponentIndex("AiCoordinatorComponent");

            try
            {
                IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
                IntPtr fAmount = healthClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount") : IntPtr.Zero;
                IntPtr fMaxAmount = healthClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_maxAmount") : IntPtr.Zero;
                if (fAmount != IntPtr.Zero && fMaxAmount != IntPtr.Zero)
                {
                    int amountOff = checked((int)IL2CPP.il2cpp_field_get_offset(fAmount)) - 2 * IntPtr.Size;
                    int maxOff = checked((int)IL2CPP.il2cpp_field_get_offset(fMaxAmount)) - 2 * IntPtr.Size;
                    if (KeepersCouncilPolicy.ValidateHealthOffsets(amountOff, maxOff))
                    {
                        _healthAmountOffset = amountOff;
                        _healthMaxAmountOffset = maxOff;
                        _healthOffsetsValid = true;
                    }
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[keepers-council] health offset probe failed: " + e.GetType().Name + ": " + e.Message);
            }

            try
            {
                IntPtr coordClass = Il2CppClassPointerStore<AiCoordinatorComponent>.NativeClassPtr;
                IntPtr fPhase = coordClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(coordClass, "Phase") : IntPtr.Zero;
                if (fPhase != IntPtr.Zero)
                {
                    _aiPhaseOffset = checked((int)IL2CPP.il2cpp_field_get_offset(fPhase)) - 2 * IntPtr.Size;
                    _aiPhaseOffsetValid = _aiPhaseOffset >= 0;
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[keepers-council] coordinator phase offset probe failed: " + e.GetType().Name + ": " + e.Message);
            }

            _indicesResolved = true;
        }

        private static EntityRef ResolveSpawnScopeEntity(Frame frame, EntityRef hero)
        {
            if (hero.IsValid && EntityRefExtensions.Exists(hero, frame))
            {
                EntityRef chunkScope = StreamingAPI.FindScopeEntityForChunkContainingEntity(frame, hero);
                if (chunkScope.IsValid && EntityRefExtensions.Exists(chunkScope, frame))
                    return chunkScope;
            }
            EntityRef rootScope = IntegrationAPI.GetRootIntegrationGroup(frame);
            if (rootScope.IsValid && EntityRefExtensions.Exists(rootScope, frame))
                return rootScope;
            return default;
        }

        private static unsafe void SummonInternal(Frame frame, EntityRef hero)
        {
            ResolveIndicesAndOffsets();

            if (!EnemyRestorationRuntime.TryGetNpc(frame, KeepersCouncilPolicy.GreatSwordProfileKey, out AssetRefNpcData gsNpcRef) ||
                !EnemyRestorationRuntime.TryGetNpc(frame, KeepersCouncilPolicy.SwordShieldProfileKey, out AssetRefNpcData ssNpcRef))
            {
                SetStatus("守誓者 NPC 资产尚未就绪，请稍候再试。");
                TrialRepairLog.Write("[keepers-council] SUMMON REJECTED: EnemyRestorationRuntime NPC refs unavailable");
                return;
            }

            EntityRef scopeEntity = ResolveSpawnScopeEntity(frame, hero);
            if (!scopeEntity.IsValid || !EntityRefExtensions.Exists(scopeEntity, frame))
            {
                SetStatus("当前区块未就绪（缺少有效 scopeEntity），暂不可召唤。");
                TrialRepairLog.Write("[keepers-council] SUMMON REJECTED: no valid scopeEntity");
                return;
            }

            if (_transformComponentIndex <= 0 || !frame.Has(hero, _transformComponentIndex))
            {
                SetStatus("无法读取主角坐标，暂不可召唤。");
                return;
            }

            var heroTransform = (TransformComponent*)frame.GetPointer(hero, _transformComponentIndex);
            if (heroTransform == null)
            {
                SetStatus("主角坐标指针为空，暂不可召唤。");
                return;
            }

            DismissInternal(frame, null);

            FPVector3 heroPos = heroTransform->RawPosition;
            var fwd2 = heroTransform->GetForward2D();
            var formation = KeepersCouncilPolicy.ComputeTriangleFormation(
                (float)(heroPos.X.RawValue / 65536.0),
                (float)(heroPos.Y.RawValue / 65536.0),
                (float)(heroPos.Z.RawValue / 65536.0),
                (float)(fwd2.X.RawValue / 65536.0),
                (float)(fwd2.Y.RawValue / 65536.0));

            FP faceBackRot = FP.FromFloat_UNSAFE((float)Math.Atan2(-(fwd2.X.RawValue / 65536.0), -(fwd2.Y.RawValue / 65536.0)));

            EntityRef gsEntity = SpawnKeeperMember(frame, gsNpcRef, formation.GreatSwordX, formation.GreatSwordY, formation.GreatSwordZ, faceBackRot, scopeEntity);
            EntityRef ss1Entity = SpawnKeeperMember(frame, ssNpcRef, formation.SwordShield1X, formation.SwordShield1Y, formation.SwordShield1Z, faceBackRot, scopeEntity);
            EntityRef ss2Entity = SpawnKeeperMember(frame, ssNpcRef, formation.SwordShield2X, formation.SwordShield2Y, formation.SwordShield2Z, faceBackRot, scopeEntity);

            if (!gsEntity.IsValid || !ss1Entity.IsValid || !ss2Entity.IsValid)
            {
                SafeDestroy(frame, gsEntity);
                SafeDestroy(frame, ss1Entity);
                SafeDestroy(frame, ss2Entity);
                SetStatus("召唤失败：守誓者实体生成不完整，已回滚清理。");
                TrialRepairLog.Write("[keepers-council] SUMMON FAILED: partial spawn rolled back");
                return;
            }

            EnsureSyntheticInstanceDataInitialized();

            // Publish the 3 active agent IDs BEFORE CreateAiCoordinator so TryPopulateRequiredAgents
            // and SortAgentArray resolve synthetic PureIds on the very first frame.
            _activeGsRaw = gsEntity.Raw;
            _activeSs1Raw = ss1Entity.Raw;
            _activeSs2Raw = ss2Entity.Raw;
            _activeCoordRaw = 0UL;
            _hasActiveCouncil = true;
            _hasTrackedEphemeral = true;

            var arenaCenter = new FPVector3
            {
                X = FP.FromRaw((long)Math.Round(formation.ArenaCenterX * 65536.0)),
                Y = FP.FromRaw((long)Math.Round(formation.ArenaCenterY * 65536.0)),
                Z = FP.FromRaw((long)Math.Round(formation.ArenaCenterZ * 65536.0)),
            };

            if (!CrucibleExpansionRuntime.UpdateKeepersCoordinatorForLiveCouncil(
                frame,
                arenaCenter,
                KeepersCouncilPolicy.SwordShield1PureId,
                KeepersCouncilPolicy.SwordShield2PureId,
                KeepersCouncilPolicy.GreatSwordPureId))
            {
                SafeDestroy(frame, gsEntity);
                SafeDestroy(frame, ss1Entity);
                SafeDestroy(frame, ss2Entity);
                lock (Sync)
                {
                    ClearActiveIdsLocked();
                }
                SetStatus("召唤失败：KeepersBossAiCoordinatorData 更新失败。");
                return;
            }

            var settings = new AiCoordinatorSettings
            {
                BossBattle = (BossBattleType)KeepersCoordinatorPolicy.BossBattleTypeKeepers,
                Data = new AssetRefAiCoordinatorData
                {
                    Id = new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid }
                },
            };

            var agentsArray = new Il2CppStructArray<EntityRef>(3);
            agentsArray[0] = ss1Entity;
            agentsArray[1] = ss2Entity;
            agentsArray[2] = gsEntity;
            var agentsSpan = new Il2CppSystem.Span<EntityRef>(agentsArray);

            EntityRef coordEntity = AiCoordinatorSystem.CreateAiCoordinator(frame, settings, agentsSpan, 0, default);
            if (!coordEntity.IsValid || !EntityRefExtensions.Exists(coordEntity, frame))
            {
                SafeDestroy(frame, gsEntity);
                SafeDestroy(frame, ss1Entity);
                SafeDestroy(frame, ss2Entity);
                lock (Sync)
                {
                    ClearActiveIdsLocked();
                }
                SetStatus("召唤失败：AiCoordinatorSystem.CreateAiCoordinator 返回无效实体。");
                TrialRepairLog.Write("[keepers-council] SUMMON FAILED: CreateAiCoordinator returned invalid entity");
                return;
            }

            _activeCoordRaw = coordEntity.Raw;
            _lastSummonClockSeconds = Clock.Elapsed.TotalSeconds;

            lock (Sync)
            {
                Tracker.Start(gsEntity.Raw, ss1Entity.Raw, ss2Entity.Raw, coordEntity.Raw);
                _statusMessage = "激战中！守誓者三人议会已进入 UpdateKeepers 协同（非序列化临时实体）。";
                PublishSnapshotLocked(frame);
            }

            TrialRepairLog.Write("[keepers-council] SUMMONED gs=" + gsEntity.Raw +
                " ss1=" + ss1Entity.Raw + " ss2=" + ss2Entity.Raw +
                " coordinator=" + coordEntity.Raw +
                " center=(" + formation.ArenaCenterX.ToString("0.0") + "," +
                formation.ArenaCenterY.ToString("0.0") + "," +
                formation.ArenaCenterZ.ToString("0.0") + ")");
        }

        private static EntityRef SpawnKeeperMember(
            Frame frame,
            AssetRefNpcData npcRef,
            float x,
            float y,
            float z,
            FP rotation,
            EntityRef scopeEntity)
        {
            var desired = new FPVector3
            {
                X = FP.FromRaw((long)Math.Round(x * 65536.0)),
                Y = FP.FromRaw((long)Math.Round(y * 65536.0)),
                Z = FP.FromRaw((long)Math.Round(z * 65536.0)),
            };
            var probe = new FPVector3
            {
                X = desired.X,
                Y = FP.FromRaw(desired.Y.RawValue + 2L * 65536L),
                Z = desired.Z,
            };
            FPVector3 grounded = Il2CppQuantum.Physics.TryProjectToFloor(frame, probe, FP.FromRaw(8L * 65536L), out var floorHit)
                ? floorHit
                : SpawningAPI.SnapPositionToGround(frame, desired);

            EntityRef entity = SpawningAPI.SpawnEntity(frame, npcRef, grounded, rotation, scopeEntity, EnemyDifficulty.Normal);
            if (!entity.IsValid || !EntityRefExtensions.Exists(entity, frame))
                return default;

            SpawningAPI.AddDespawnOnCulledComponent(frame, entity);
            return entity;
        }

        private static unsafe void UpdateCouncilState(Frame frame)
        {
            lock (Sync)
            {
                PruneRetiredEphemeralLocked(frame);
                bool coordReadyNow = CrucibleExpansionRuntime.IsCoordinatorAssetReady(frame);

                if (Tracker.State != KeepersCouncilState.Active)
                {
                    if (_snapshot.ExcavationReady != _excavationReady ||
                        _snapshot.IsOffline != _isOfflineSession ||
                        _snapshot.CoordinatorAssetReady != coordReadyNow)
                    {
                        PublishSnapshotLocked(frame);
                    }
                    return;
                }

                ResolveIndicesAndOffsets();
                int phase = ReadCoordinatorPhase(frame, Tracker.CoordinatorRaw);

                bool victory = Tracker.Update(entityRaw =>
                {
                    var e = new EntityRef { Raw = entityRaw };
                    if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e, frame))
                        return (false, 0.0, 1.0);

                    if (_healthOffsetsValid && _healthComponentIndex > 0 && frame.Has(e, _healthComponentIndex))
                    {
                        var hpPtr = (byte*)frame.GetPointer(e, _healthComponentIndex);
                        if (hpPtr != null)
                        {
                            long curRaw = *(long*)(hpPtr + _healthAmountOffset);
                            long maxRaw = *(long*)(hpPtr + _healthMaxAmountOffset);
                            double cur = curRaw / 65536.0;
                            double max = maxRaw > 0 ? maxRaw / 65536.0 : 1.0;
                            return (curRaw > 0L, cur, max);
                        }
                    }
                    return (true, 1.0, 1.0);
                }, phase);

                if (victory)
                {
                    ulong coordRaw = _activeCoordRaw;
                    if (coordRaw != 0UL)
                        SafeDestroy(frame, new EntityRef { Raw = coordRaw });

                    RetireEphemeralIfExistsLocked(frame, _activeGsRaw);
                    RetireEphemeralIfExistsLocked(frame, _activeSs1Raw);
                    RetireEphemeralIfExistsLocked(frame, _activeSs2Raw);

                    _hasActiveCouncil = false;
                    _activeGsRaw = 0UL;
                    _activeSs1Raw = 0UL;
                    _activeSs2Raw = 0UL;
                    _activeCoordRaw = 0UL;
                    _hasTrackedEphemeral = RetiredEphemeralRaw.Count > 0;
                    _statusMessage = "讨伐成功！守誓者三人议会已全部击败，协同器已安全清理。";
                    TrialRepairLog.Write("[keepers-council] VICTORY phase=" + phase + "; coordinator destroyed=" + coordRaw + "; retiredTracked=" + RetiredEphemeralRaw.Count);
                }

                PublishSnapshotLocked(frame);
            }
        }

        private static unsafe int ReadCoordinatorPhase(Frame frame, ulong coordRaw)
        {
            if (coordRaw == 0UL || !_aiPhaseOffsetValid || _aiCoordinatorComponentIndex <= 0) return 0;
            var e = new EntityRef { Raw = coordRaw };
            if (!e.IsValid || !EntityRefExtensions.Exists(e, frame) || !frame.Has(e, _aiCoordinatorComponentIndex))
                return 0;
            var ptr = (byte*)frame.GetPointer(e, _aiCoordinatorComponentIndex);
            return ptr != null ? *(int*)(ptr + _aiPhaseOffset) : 0;
        }

        private static void DismissInternal(Frame frame, string statusMessage)
        {
            ulong gs = _activeGsRaw;
            ulong ss1 = _activeSs1Raw;
            ulong ss2 = _activeSs2Raw;
            ulong coord = _activeCoordRaw;

            SafeDestroy(frame, new EntityRef { Raw = coord });
            SafeDestroy(frame, new EntityRef { Raw = gs });
            SafeDestroy(frame, new EntityRef { Raw = ss1 });
            SafeDestroy(frame, new EntityRef { Raw = ss2 });

            lock (Sync)
            {
                bool hadCouncil = Tracker.HasActiveEntities;
                ClearActiveIdsLocked();
                Tracker.Reset();
                if (!string.IsNullOrEmpty(statusMessage))
                    _statusMessage = statusMessage;
                PublishSnapshotLocked(frame);
                if (hadCouncil)
                    TrialRepairLog.Write("[keepers-council] DISMISSED gs=" + gs + " ss1=" + ss1 + " ss2=" + ss2 + " coordinator=" + coord);
            }
        }

        private static void ClearActiveIdsLocked()
        {
            _hasActiveCouncil = false;
            _activeGsRaw = 0UL;
            _activeSs1Raw = 0UL;
            _activeSs2Raw = 0UL;
            _activeCoordRaw = 0UL;
            _hasTrackedEphemeral = RetiredEphemeralRaw.Count > 0;
        }

        private static void RetireEphemeralIfExistsLocked(Frame frame, ulong raw)
        {
            if (raw == 0UL || frame == null) return;
            var e = new EntityRef { Raw = raw };
            if (e.IsValid && EntityRefExtensions.Exists(e, frame))
                RetiredEphemeralRaw.Add(raw);
        }

        private static void PruneRetiredEphemeralLocked(Frame frame)
        {
            if (RetiredEphemeralRaw.Count == 0 || frame == null) return;
            PruneBuffer.Clear();
            foreach (ulong raw in RetiredEphemeralRaw)
            {
                var e = new EntityRef { Raw = raw };
                if (!e.IsValid || !EntityRefExtensions.Exists(e, frame))
                    PruneBuffer.Add(raw);
            }
            for (int i = 0; i < PruneBuffer.Count; i++)
                RetiredEphemeralRaw.Remove(PruneBuffer[i]);
            _hasTrackedEphemeral = _hasActiveCouncil || Tracker.HasActiveEntities || RetiredEphemeralRaw.Count > 0;
        }

        private static void EnsureSyntheticInstanceDataInitialized()
        {
            if (_gsInstanceData == null)
            {
                _gsInstanceData = new NpcInstanceData();
                _gsInstanceData.SetPureIdInternal(new PureId(KeepersCouncilPolicy.GreatSwordPureId));
            }
            if (_ss1InstanceData == null)
            {
                _ss1InstanceData = new NpcInstanceData();
                _ss1InstanceData.SetPureIdInternal(new PureId(KeepersCouncilPolicy.SwordShield1PureId));
            }
            if (_ss2InstanceData == null)
            {
                _ss2InstanceData = new NpcInstanceData();
                _ss2InstanceData.SetPureIdInternal(new PureId(KeepersCouncilPolicy.SwordShield2PureId));
            }
        }

        private static void SafeDestroy(Frame frame, EntityRef entity)
        {
            if (frame == null || !entity.IsValid) return;
            try
            {
                if (EntityRefExtensions.Exists(entity, frame))
                    EntityRefExtensions.Destroy(entity, frame);
            }
            catch
            {
                // Best-effort entity teardown.
            }
        }

        private static void SetStatus(string msg)
        {
            lock (Sync)
            {
                _statusMessage = msg ?? "";
                PublishSnapshotLocked(null);
            }
        }

        private static void PublishSnapshotLocked(Frame frame)
        {
            var membersCopy = new KeepersMemberStatus[Tracker.Members.Length];
            Array.Copy(Tracker.Members, membersCopy, membersCopy.Length);
            if (frame != null)
                _coordinatorAssetReady = CrucibleExpansionRuntime.IsCoordinatorAssetReady(frame);
            _snapshot = new KeepersCouncilSnapshot
            {
                State = Tracker.State,
                CoordinatorRaw = Tracker.CoordinatorRaw,
                CoordinatorPhase = Tracker.CoordinatorPhase,
                ExcavationReady = _excavationReady,
                IsOffline = _isOfflineSession,
                CoordinatorAssetReady = _coordinatorAssetReady,
                StatusMessage = _statusMessage,
                Members = membersCopy,
            };
        }
    }
}
