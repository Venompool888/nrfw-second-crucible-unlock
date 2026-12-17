using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Playmode;
using Il2CppMoon.Pooling;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using MelonLoader;
using UnityEngine;

namespace SandboxTools
{
    internal static class CaretakerViewCache
    {
        // PoolingSystem.LoadPoolingData caches this WorldLUTAsset wrapper instead of publishing GeneratedLut.
        private const long OfficialWorldLutGuid = 8265928748392077239L;
        private static readonly object Gate = new object();
        private static readonly Dictionary<long, CaretakerViewSnapshot> Snapshots = new Dictionary<long, CaretakerViewSnapshot>();
        private static IntPtr _ctxPtr;
        private static IntPtr _poolPtr;
        private static bool _warmed;

        internal static void Reset()
        {
            lock (Gate)
            {
                Snapshots.Clear();
                _ctxPtr = IntPtr.Zero;
                _poolPtr = IntPtr.Zero;
                _warmed = false;
            }
        }

        internal static CaretakerViewSnapshot TryGet(long viewGuid)
        {
            lock (Gate)
            {
                return Snapshots.TryGetValue(viewGuid, out CaretakerViewSnapshot s) ? s : null;
            }
        }

        internal static bool IsWarmed(IntPtr ctxPtr, IntPtr poolPtr)
        {
            lock (Gate)
            {
                return _warmed && _ctxPtr == ctxPtr && _poolPtr == poolPtr;
            }
        }

        internal static void RefreshOnMainThread()
        {
            RuntimeAssetResolutionContext ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
            PoolingSystem pool = PoolingSystem.Active;
            IResourceManager rm = Core.ResourceManager;
            if (ctx == null || pool == null || rm == null) return;

            IntPtr ctxPtr = ctx.Pointer;
            IntPtr poolPtr = pool.Pointer;
            if (ctxPtr == IntPtr.Zero || poolPtr == IntPtr.Zero) return;

            lock (Gate)
            {
                if (_ctxPtr != ctxPtr || _poolPtr != poolPtr)
                {
                    Snapshots.Clear();
                    _ctxPtr = ctxPtr;
                    _poolPtr = poolPtr;
                    _warmed = false;
                }
            }

            if (!TryResolveWorldLut(ctx, out WorldLUTAsset lut))
                return;

            var guids = new HashSet<long>();
            AddEffectiveViewGuid(rm, CreepHeartCaretakerPolicy.CaretakerNpcGuid, CreepHeartCaretakerPolicy.CaretakerEntityGuid, guids);
            AddEffectiveViewGuid(rm, CreepHeartCaretakerPolicy.RabbitSkeetoNpcGuid, 0L, guids);
            AddEntityViewGuid(rm, CreepHeartCaretakerPolicy.TentaclePopupEntityGuid, guids);

            foreach (long g in guids)
            {
                CaretakerViewSnapshot snap = CaptureSnapshot(ctx, pool, rm, lut, g);
                lock (Gate)
                {
                    Snapshots[g] = snap;
                }
            }

            lock (Gate)
            {
                _warmed = true;
            }
        }

        private static bool TryResolveWorldLut(RuntimeAssetResolutionContext ctx, out WorldLUTAsset lut)
        {
            lut = InitializeQuantumAssetDatabase.GeneratedLut;
            if (lut != null) return true;
            if (ctx?.m_loadedWrappers == null) return false;
            var lutGuid = new AssetGuid { Value = OfficialWorldLutGuid };
            if (!ctx.m_loadedWrappers.TryGetValue(lutGuid, out AssetBase wrapper) || wrapper == null)
                return false;
            lut = wrapper.TryCast<WorldLUTAsset>();
            return lut != null && lut.AssetGuid.Value == OfficialWorldLutGuid;
        }

        private static void AddEffectiveViewGuid(IResourceManager rm, long npcGuid, long fallbackEntGuid, HashSet<long> target)
        {
            try
            {
                NpcGenericData gen = rm.GetAsset(new AssetGuid { Value = npcGuid })?.TryCast<NpcGenericData>();
                if (gen != null)
                {
                    if (gen.ViewDataOverride.Id.Value > 0)
                    {
                        target.Add(gen.ViewDataOverride.Id.Value);
                        return;
                    }
                    if (gen.EntityDataAssetRef.Id.Value > 0) fallbackEntGuid = gen.EntityDataAssetRef.Id.Value;
                }
                if (fallbackEntGuid > 0) AddEntityViewGuid(rm, fallbackEntGuid, target);
            }
            catch { }
        }

        private static void AddEntityViewGuid(IResourceManager rm, long entityGuid, HashSet<long> target)
        {
            try
            {
                EntityDataWithViewData ent = rm.GetAsset(new AssetGuid { Value = entityGuid })?.TryCast<EntityDataWithViewData>();
                if (ent != null && ent.ViewData.Id.Value > 0) target.Add(ent.ViewData.Id.Value);
            }
            catch { }
        }

        private static CaretakerViewSnapshot CaptureSnapshot(
            RuntimeAssetResolutionContext ctx,
            PoolingSystem pool,
            IResourceManager rm,
            WorldLUTAsset lut,
            long viewGuid)
        {
            EntityViewData simView = rm.GetAsset(new AssetGuid { Value = viewGuid })?.TryCast<EntityViewData>();
            bool existsInSim = simView != null && simView.Pointer != IntPtr.Zero;
            string viewName = existsInSim ? (simView.Path ?? "") : "";

            if (!ctx.TryFindWrapperImpl(new AssetGuid { Value = viewGuid }, out AssetBase wrapperBase, true) || wrapperBase == null)
            {
                return new CaretakerViewSnapshot { ViewGuid = viewGuid, ViewName = viewName, ExistsInSimulation = existsInSim };
            }

            EntityViewDataAsset wrapper = wrapperBase.TryCast<EntityViewDataAsset>();
            if (wrapper == null)
            {
                return new CaretakerViewSnapshot { ViewGuid = viewGuid, ViewName = viewName, ExistsInSimulation = existsInSim };
            }

            PooledPrefabRef prefabRef = wrapper.ViewPrefabRef;
            bool prefabResolved = pool.TryResolvePrefab(prefabRef, out int poolIndex) &&
                                  pool.m_prefabs != null && poolIndex >= 0 && poolIndex < pool.m_prefabs.Length;

            string prefabName = "";
            if (lut != null && lut.PooledPrefabs != null && lut.DebugNames != null)
            {
                int count = System.Math.Min(lut.PooledPrefabs.Length, lut.DebugNames.Length);
                var targetGuid = prefabRef.Guid;
                for (int i = 0; i < count; i++)
                {
                    var g = lut.PooledPrefabs[i].PrefabGuid;
                    if (g.m_data1 == targetGuid.m_data1 && g.m_data2 == targetGuid.m_data2)
                    {
                        prefabName = lut.DebugNames[i] ?? "";
                        break;
                    }
                }
            }

            bool rootInstantiated = false;
            string avatarName = "";
            if (prefabResolved)
            {
                PoolingSystem.PrefabData prefabData = pool.m_prefabs[poolIndex];
                GameObject root = prefabData?.RootInstance;
                if (root != null)
                {
                    rootInstantiated = true;
                    if (string.IsNullOrEmpty(prefabName)) prefabName = root.name ?? "";

                    Transform rootTf = root.transform;
                    if (rootTf != null)
                    {
                        int childCount = rootTf.childCount;
                        for (int c = 0; c < childCount; c++)
                        {
                            Transform child = rootTf.GetChild(c);
                            if (child == null) continue;
                            GameObject childGo = child.gameObject;
                            if (childGo == null || !childGo.activeSelf) continue;
                            string cn = childGo.name ?? "";
                            if (cn.EndsWith("Avatar", StringComparison.OrdinalIgnoreCase))
                            {
                                avatarName = cn;
                                break;
                            }
                        }
                    }
                }
                else if (string.IsNullOrEmpty(prefabName))
                {
                    prefabName = prefabData?.LoadKey ?? "";
                }
            }

            return new CaretakerViewSnapshot
            {
                ViewGuid = viewGuid,
                ViewName = viewName,
                ExistsInSimulation = existsInSim,
                WrapperLoaded = true,
                PrefabResolved = prefabResolved,
                IsRootInstantiated = rootInstantiated,
                PrefabName = prefabName,
                AvatarName = avatarName,
            };
        }
    }

    internal sealed class CaretakerNativeAssetReader : ICaretakerAssetReader
    {
        private readonly Frame _frame;
        private readonly IResourceManager _rm;

        public CaretakerNativeAssetReader(Frame frame)
        {
            _frame = frame ?? throw new ArgumentNullException(nameof(frame));
            _rm = frame.Context?.ResourceManager;
        }

        private AssetObject FindAsset(long guid)
        {
            if (guid <= 0) return null;
            var ag = new AssetGuid { Value = guid };
            AssetObject obj = _frame.DynamicAssetDB?.FindAsset(ag);
            if (obj == null && _rm != null) obj = _rm.GetAsset(ag);
            return obj;
        }

        public bool IsGuidStripped(long guid) => CreepHeartCaretakerPolicy.IsKnownStrippedGuid(guid);

        public CaretakerNpcSnapshot ReadNpc(long npcGuid)
        {
            AssetObject asset = FindAsset(npcGuid);
            if (asset == null) return null;

            NpcHumanoidEnemyData hum = asset.TryCast<NpcHumanoidEnemyData>();
            if (hum != null)
            {
                return new CaretakerNpcSnapshot
                {
                    Guid = hum.Guid.Value,
                    Name = hum.Path ?? "",
                    IsHumanoid = true,
                    EntityGuid = hum.EntityDataAssetRef.Id.Value,
                    ControllerGuid = hum.ControllerDataAssetRef.Id.Value,
                    ViewDataOverrideGuid = hum.ViewDataOverride.Id.Value,
                    TeamGuid = hum.TeamData.Id.Value,
                };
            }

            NpcGenericData gen = asset.TryCast<NpcGenericData>();
            if (gen == null) return null;
            long ent = gen.EntityDataAssetRef.Id.Value > 0 ? gen.EntityDataAssetRef.Id.Value : gen.EntityData.Id.Value;
            long ctrl = gen.ControllerDataAssetRef.Id.Value > 0 ? gen.ControllerDataAssetRef.Id.Value : gen.ControllerData.Id.Value;
            return new CaretakerNpcSnapshot
            {
                Guid = gen.Guid.Value,
                Name = gen.Path ?? "",
                IsHumanoid = false,
                EntityGuid = ent,
                ControllerGuid = ctrl,
                ViewDataOverrideGuid = gen.ViewDataOverride.Id.Value,
                TeamGuid = gen.TeamData.Id.Value,
                InteractionGuid = gen.InteractionDataAssetRef.Id.Value,
            };
        }

        public CaretakerEntitySnapshot ReadEntity(long entityGuid)
        {
            AssetObject asset = FindAsset(entityGuid);
            if (asset == null) return null;

            EntityDataWithViewData withView = asset.TryCast<EntityDataWithViewData>();
            CharacterData ch = asset.TryCast<CharacterData>();
            if (ch != null)
            {
                return new CaretakerEntitySnapshot
                {
                    Guid = ch.Guid.Value,
                    Name = ch.Path ?? "",
                    IsHumanoid = ch.IsHumanoid,
                    ViewDataGuid = withView != null ? withView.ViewData.Id.Value : 0L,
                    DamageResolverGuid = ch.DamageResolverData.Id.Value,
                    HasCollisionShape = ch.CollisionShapeConfig != null || ch.HasArticulatedCollisionShape,
                    DamageReceiverCount = ch.DamageReceiversConfigs?.Length ?? 0,
                };
            }
            if (withView != null)
            {
                return new CaretakerEntitySnapshot
                {
                    Guid = withView.Guid.Value,
                    Name = withView.Path ?? "",
                    IsHumanoid = false,
                    ViewDataGuid = withView.ViewData.Id.Value,
                };
            }
            return null;
        }

        public CaretakerControllerSnapshot ReadController(long controllerGuid)
        {
            AiControllerData ai = FindAsset(controllerGuid)?.TryCast<AiControllerData>();
            if (ai == null) return null;

            var actions = new List<long>();
            if (ai.ActionList?.ActionGroups != null)
            {
                var groups = ai.ActionList.ActionGroups;
                for (int g = 0; g < groups.Length; g++)
                {
                    var arr = groups[g]?.Actions;
                    if (arr == null) continue;
                    for (int a = 0; a < arr.Length; a++)
                    {
                        ActionSelection sel = arr[a];
                        if (sel == null) continue;
                        if (sel.Data.Id.Value > 0) actions.Add(sel.Data.Id.Value);
                        if (sel.ComboParams != null)
                        {
                            for (int c = 0; c < sel.ComboParams.Length; c++)
                            {
                                if (sel.ComboParams[c] != null && sel.ComboParams[c].Action.Id.Value > 0)
                                    actions.Add(sel.ComboParams[c].Action.Id.Value);
                            }
                        }
                    }
                }
            }
            if (ai.UnlockActions?.Actions != null)
            {
                var arr = ai.UnlockActions.Actions;
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr[i]?.Action != null && arr[i].Action.Data.Id.Value > 0)
                        actions.Add(arr[i].Action.Data.Id.Value);
                }
            }

            HumanoidEnemyAiControllerData humAi = ai.TryCast<HumanoidEnemyAiControllerData>();
            return new CaretakerControllerSnapshot
            {
                Guid = ai.Guid.Value,
                Name = ai.Path ?? "",
                IsHumanoid = humAi != null,
                MainWeaponGuid = humAi != null ? humAi.Weapon.Id.Value : 0L,
                OffhandWeaponGuid = humAi != null ? humAi.OffHandItem.Id.Value : 0L,
                ActionGuids = actions.ToArray(),
            };
        }

        public CaretakerViewSnapshot ReadView(long viewGuid)
        {
            if (viewGuid <= 0) return null;
            CaretakerViewSnapshot cached = CaretakerViewCache.TryGet(viewGuid);
            if (cached != null) return cached;

            EntityViewData simView = FindAsset(viewGuid)?.TryCast<EntityViewData>();
            return new CaretakerViewSnapshot
            {
                ViewGuid = viewGuid,
                ViewName = simView?.Path ?? "",
                ExistsInSimulation = simView != null && simView.Pointer != IntPtr.Zero,
                WrapperLoaded = false,
                PrefabResolved = false,
            };
        }

        public CaretakerActionSnapshot ReadAction(long actionGuid)
        {
            ActionData action = FindAsset(actionGuid)?.TryCast<ActionData>();
            if (action == null) return null;

            var followups = new List<long>();
            MeleeAttackDataBase melee = action.TryCast<MeleeAttackDataBase>();
            if (melee != null)
            {
                if (melee.AutoFollowupAction.Id.Value > 0) followups.Add(melee.AutoFollowupAction.Id.Value);
                if (melee.RecoilReaction.Id.Value > 0) followups.Add(melee.RecoilReaction.Id.Value);
                if (melee.ParriedHitReaction.Id.Value > 0) followups.Add(melee.ParriedHitReaction.Id.Value);
            }

            var spawnEntities = new List<long>();
            var spawnMinions = new List<CaretakerMinionSpawnRef>();
            var projectiles = new List<long>();

            TimelineActionData tl = action.TimelineData;
            if (tl != null)
            {
                if (tl.SpawnEntityEvents != null)
                {
                    for (int i = 0; i < tl.SpawnEntityEvents.Count; i++)
                    {
                        var ev = tl.SpawnEntityEvents[i];
                        if (ev != null && ev.entityToSpawn.Id.Value > 0) spawnEntities.Add(ev.entityToSpawn.Id.Value);
                    }
                }
                if (tl.SpawnMinionEvents != null)
                {
                    for (int i = 0; i < tl.SpawnMinionEvents.Count; i++)
                    {
                        var ev = tl.SpawnMinionEvents[i];
                        if (ev != null) spawnMinions.Add(new CaretakerMinionSpawnRef(ev.MinionToSpawn.Id.Value, ev.ActionToPlayOnSpawn.Id.Value));
                    }
                }
                if (tl.ProjectileEvents != null)
                {
                    for (int i = 0; i < tl.ProjectileEvents.Count; i++)
                    {
                        var ev = tl.ProjectileEvents[i];
                        if (ev != null && ev.OverrideProjectile.Id.Value > 0) projectiles.Add(ev.OverrideProjectile.Id.Value);
                    }
                }
            }

            return new CaretakerActionSnapshot
            {
                Guid = action.Guid.Value,
                Name = action.Path ?? "",
                FollowupActionGuids = followups.ToArray(),
                SpawnEntityGuids = spawnEntities.ToArray(),
                SpawnMinions = spawnMinions.ToArray(),
                ProjectileGuids = projectiles.ToArray(),
            };
        }

        public bool ProjectileExists(long projectileGuid) => projectileGuid > 0 && FindAsset(projectileGuid) != null;

        public CaretakerDamageResolverSnapshot ReadDamageResolver(long damageResolverGuid)
        {
            DamageResolverData dr = FindAsset(damageResolverGuid)?.TryCast<DamageResolverData>();
            if (dr == null) return null;
            return new CaretakerDamageResolverSnapshot
            {
                Guid = dr.Guid.Value,
                DefaultHitReactionGuid = dr.DefaultHitReaction.Id.Value,
                StaggerHitReactionGuid = dr.StaggerHitReaction.Id.Value,
                DeathHitReactionGuid = dr.DeathHitReaction.Id.Value,
            };
        }
    }

    internal static class CreepHeartCaretakerRuntime
    {
        private static readonly ConcurrentQueue<CaretakerSimRequest> PendingRequests = new();
        private static readonly CaretakerSandboxStateMachine StateMachine = new();
        private static readonly object StateLock = new();

        private static MelonPreferences_Entry<bool> _prefPreflightOnReady;
        private static MelonPreferences_Entry<bool> _prefSoloEnabled;
        private static MelonPreferences_Entry<bool> _prefAutoSoloOnce;

        private static long _sessionGenCounter;
        private static long _sessionGen;
        private static long _nextReqId;
        private static long _preflightedGen;
        private static long _autoSoloGen;

        private static int _minionCompIdx = -1;
        private static int _spawnerRefCompIdx = -1;
        private static int _identityCompIdx = -1;
        private static int _damageReceiverCompIdx = -1;
        private static Il2CppSystem.Collections.Generic.List<EntityRef> _entityScanList;

        internal static void RegisterPreferences(MelonPreferences_Category category)
        {
            _prefPreflightOnReady = category.CreateEntry("caretaker_preflight_on_ready", true,
                description: "Read-only: verify npcCreepHeartCareTaker Generic path once per confirmed-ready offline session (does not spawn).");
            _prefSoloEnabled = category.CreateEntry("caretaker_solo_entry_enabled", true,
                description: "Single-player confirmed-ready only: allow controlled solo Caretaker verification (max 1 active).");
            _prefAutoSoloOnce = category.CreateEntry("caretaker_auto_solo_test", false,
                description: "Optional single-shot test switch: spawn 1 npcCreepHeartCareTaker once per confirmed-ready offline session (false by default).");
        }

        internal static void OnUpdateMainThread()
        {
            RuntimeAssetResolutionContext ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
            PoolingSystem pool = PoolingSystem.Active;
            if (ctx == null || pool == null) return;
            if (!CaretakerViewCache.IsWarmed(ctx.Pointer, pool.Pointer))
            {
                CaretakerViewCache.RefreshOnMainThread();
            }
        }

        internal static void OnAfterCreateSystems()
        {
            while (PendingRequests.TryDequeue(out _)) { }
            long next = Interlocked.Increment(ref _sessionGenCounter);
            Interlocked.Exchange(ref _sessionGen, next);
            _preflightedGen = 0;
            _autoSoloGen = 0;
            CaretakerViewCache.Reset();
            lock (StateLock)
            {
                StateMachine.ResetForNewSession(next, IntPtr.Zero, IntPtr.Zero);
            }
            PublishSnapshot();
        }

        internal static void EnqueuePreflight()
        {
            long id = Interlocked.Increment(ref _nextReqId);
            PendingRequests.Enqueue(new CaretakerSimRequest(id, CaretakerRequestKind.Preflight, Interlocked.Read(ref _sessionGen)));
        }

        internal static void EnqueueSoloSpawn()
        {
            long id = Interlocked.Increment(ref _nextReqId);
            PendingRequests.Enqueue(new CaretakerSimRequest(id, CaretakerRequestKind.SoloSpawn, Interlocked.Read(ref _sessionGen)));
        }

        internal static void EnqueueSoloClear()
        {
            long id = Interlocked.Increment(ref _nextReqId);
            PendingRequests.Enqueue(new CaretakerSimRequest(id, CaretakerRequestKind.SoloClear, Interlocked.Read(ref _sessionGen)));
        }

        internal static string GetStatusSummary()
        {
            lock (StateLock)
            {
                if (StateMachine.Active == null) return StateMachine.Status;
                return string.Create(CultureInfo.InvariantCulture, $"active(rem={StateMachine.Active.RemainingAliveCount})");
            }
        }

        internal static bool TryHandleHubAction(string cmd, Action<string> setStatus)
        {
            switch (cmd)
            {
                case "caretaker_preflight":
                    EnqueuePreflight();
                    setStatus("已请求看守人之心（npcCreepHeartCareTaker）全链路预检");
                    return true;
                case "caretaker_spawn_solo":
                    if (_prefSoloEnabled?.Value != true) return false;
                    EnqueueSoloSpawn();
                    setStatus("已请求看守人之心（npcCreepHeartCareTaker）受控单体测试");
                    return true;
                case "caretaker_clear_solo":
                    EnqueueSoloClear();
                    setStatus("已请求清理看守人之心及其衍生物（灾蛾/触手）");
                    return true;
                case "caretaker_status":
                    setStatus("看守人之心状态：" + GetStatusSummary());
                    return true;
                default:
                    return false;
            }
        }

        internal static bool TryHandleCheatCommand(
            Frame frame,
            EntityRef hero,
            FPVector3 spawnPos,
            FP angleRot,
            bool useForwardPos,
            FP forwardDist,
            FP heroForwardX,
            FP heroForwardZ,
            FP heroPosX,
            FP heroPosY,
            FP heroPosZ,
            FP heroRot,
            Action<string> log,
            Action<string> setStatus)
        {
            CaretakerSessionContext ctx = BuildContext(frame);
            if (!ctx.IsConfirmedReady || !ctx.IsOfflineSolo || !ctx.IsVerifiedFrame || ctx.PlayerConnectedCount > 1)
            {
                log(CreepHeartCaretakerPolicy.FormatStructuredLog("reject", null, "rejected",
                    !ctx.IsConfirmedReady ? "excavation-mode-not-confirmed-ready" : "session-gate-blocked"));
                return false;
            }
            if (_prefSoloEnabled?.Value != true)
            {
                log(CreepHeartCaretakerPolicy.FormatStructuredLog("reject", null, "rejected", "caretaker-solo-disabled"));
                return false;
            }
            lock (StateLock)
            {
                StateMachine.BindFramePointers(ctx.GamePointer, ctx.StoragePointer);
                if (StateMachine.HasActive)
                {
                    log(CreepHeartCaretakerPolicy.FormatStructuredLog("reject", null, "rejected", "solo-active-cap-reached"));
                    setStatus("看守人之心已有激活实例，请先清理或击败（含衍生物）");
                    return false;
                }
            }
            return ExecuteSpawn(frame, hero, spawnPos, angleRot, useForwardPos, forwardDist, heroForwardX, heroForwardZ, heroPosX, heroPosY, heroPosZ, heroRot, "EnemySelectionScreen:caretaker", log, setStatus);
        }

        internal static int ClearIfActive(Frame frame, string reason, Action<string> log)
        {
            ulong[] toDestroy;
            lock (StateLock)
            {
                toDestroy = StateMachine.TakeEntitiesToClear();
            }
            int destroyed = 0;
            for (int i = 0; i < toDestroy.Length; i++)
            {
                var er = new EntityRef { Raw = toDestroy[i] };
                if (er.IsValid && frame.Exists(er))
                {
                    frame.Destroy(er);
                    destroyed++;
                }
            }
            if (toDestroy.Length > 0)
            {
                log(CreepHeartCaretakerPolicy.FormatStructuredLog("clear", null, "cleared", reason + ":destroyed=" + destroyed));
                PublishSnapshot();
            }
            return destroyed;
        }

        internal static bool TryDestroyTracked(Frame frame, EntityRef target, Action<string> log)
        {
            if (!target.IsValid) return false;
            bool tracked;
            bool isPrimary;
            lock (StateLock)
            {
                tracked = StateMachine.IsTrackedEntity(target.Raw);
                isPrimary = StateMachine.Active != null && StateMachine.Active.PrimaryEntityRaw == target.Raw;
            }
            if (!tracked) return false;

            if (isPrimary) ClearIfActive(frame, "cheat-destroy-primary", log);
            else if (frame.Exists(target))
            {
                frame.Destroy(target);
                log("[caretaker] op=clear-derivative entity=" + target.Raw + " result=cleared reason=cheat-destroy");
            }
            PublishSnapshot();
            return true;
        }

        internal static unsafe void ProcessFrame(
            Frame frame,
            EntityRef hero,
            PlayerRef playerRef,
            float forwardDist,
            Action<string> log,
            Action<string> setStatus)
        {
            CaretakerSessionContext ctx = BuildContext(frame);
            if (ctx.IsConfirmedReady && ctx.IsOfflineSolo && ctx.IsVerifiedFrame && ctx.GamePointer != IntPtr.Zero && ctx.StoragePointer != IntPtr.Zero)
            {
                bool changed = false;
                ulong primaryRaw = 0;
                lock (StateLock)
                {
                    StateMachine.BindFramePointers(ctx.GamePointer, ctx.StoragePointer);
                    primaryRaw = StateMachine.Active?.PrimaryEntityRaw ?? 0UL;
                }

                if (primaryRaw != 0)
                {
                    TrackDerivatives(frame, primaryRaw, log);
                    if (_damageReceiverCompIdx <= 0)
                        _damageReceiverCompIdx = ComponentTypeId.GetComponentIndex("DamageReceiverComponent");
                    bool completed;
                    int observed;
                    int clearedCount;
                    lock (StateLock)
                    {
                        observed = StateMachine.Active?.DerivativesObserved ?? 0;
                        completed = StateMachine.PruneAndCheckCompleted(
                            raw => frame.Exists(new EntityRef { Raw = raw }),
                            raw =>
                            {
                                var er = new EntityRef { Raw = raw };
                                if (!frame.Exists(er)) return false;
                                if (raw == primaryRaw || (_damageReceiverCompIdx > 0 && frame.Has(er, _damageReceiverCompIdx)))
                                    return AiUtils.ExistsAlive(frame, er);
                                return true;
                            });
                        clearedCount = observed;
                    }
                    if (completed)
                    {
                        changed = true;
                        log(CreepHeartCaretakerPolicy.FormatStructuredLog("complete", null, "solo_passed",
                            FormattableString.Invariant($"primary-and-derivatives-cleared:observed={observed},cleared={clearedCount}")));
                        setStatus("看守人之心单体测试完成（含灾蛾/触手清理）");
                    }
                }

                long gen = ctx.SessionGeneration;
                if (_prefPreflightOnReady?.Value == true &&
                    _preflightedGen != gen &&
                    Core.AssetCtx != null &&
                    PoolingSystem.Active != null &&
                    CaretakerViewCache.IsWarmed(Core.AssetCtx.TryCast<RuntimeAssetResolutionContext>()?.Pointer ?? IntPtr.Zero, PoolingSystem.Active.Pointer))
                {
                    _preflightedGen = gen;
                    RunPreflight(frame, log);
                    changed = true;
                }

                if (_prefSoloEnabled?.Value == true &&
                    _prefAutoSoloOnce?.Value == true &&
                    _autoSoloGen != gen &&
                    _preflightedGen == gen &&
                    hero.IsValid &&
                    playerRef.IsValid)
                {
                    _autoSoloGen = gen;
                    EnqueueSoloSpawn();
                }

                if (changed) PublishSnapshot();
            }

            while (PendingRequests.TryDequeue(out CaretakerSimRequest req))
            {
                bool allowed;
                string rejectReason;
                lock (StateLock)
                {
                    allowed = StateMachine.TryBeginConsumeRequest(req, ctx, out rejectReason);
                }
                if (!allowed)
                {
                    log(CreepHeartCaretakerPolicy.FormatStructuredLog("reject", null, "rejected", rejectReason));
                    continue;
                }

                switch (req.Kind)
                {
                    case CaretakerRequestKind.Preflight:
                        RunPreflight(frame, log);
                        PublishSnapshot();
                        break;

                    case CaretakerRequestKind.SoloSpawn:
                        if (_prefSoloEnabled?.Value != true)
                        {
                            log(CreepHeartCaretakerPolicy.FormatStructuredLog("reject", null, "rejected", "caretaker-solo-disabled"));
                            break;
                        }
                        if (!hero.IsValid || !playerRef.IsValid)
                        {
                            log(CreepHeartCaretakerPolicy.FormatStructuredLog("reject", null, "rejected", "local-hero-not-ready"));
                            break;
                        }
                        int idx = ComponentTypeId.GetComponentIndex("TransformComponent");
                        if (idx <= 0 || !frame.Has(hero, idx))
                        {
                            log(CreepHeartCaretakerPolicy.FormatStructuredLog("reject", null, "rejected", "missing-hero-transform"));
                            break;
                        }
                        TransformComponent* ht = (TransformComponent*)frame.GetPointer(hero, idx);
                        if (ht != null)
                        {
                            FP fd = new FP { RawValue = (long)System.Math.Round(forwardDist * 65536.0) };
                            ExecuteSpawn(frame, hero, default, default, true, fd, ht->Forward.X, ht->Forward.Z, ht->RawPosition.X, ht->RawPosition.Y, ht->RawPosition.Z, ht->Rotation, "solo-entry", log, setStatus);
                        }
                        break;

                    case CaretakerRequestKind.SoloClear:
                        int cnt = ClearIfActive(frame, "solo-clear", log);
                        setStatus("已清理看守人之心及其衍生物：" + cnt + " 个");
                        PublishSnapshot();
                        break;
                }
            }
        }

        private static CaretakerSessionContext BuildContext(Frame frame)
        {
            long gen = Interlocked.Read(ref _sessionGen);
            bool ready = Nrfw.FrameWriteGate.Allows(frame);
            MoonQuantumGame game = frame?.Game;
            bool offlineSolo = game != null && game.IsOffline && frame.PlayerConnectedCount <= 1;
            IntPtr gPtr = game != null ? game.Pointer : IntPtr.Zero;
            IntPtr sPtr = frame?.InstanceDataStorage != null ? frame.InstanceDataStorage.Pointer : IntPtr.Zero;
            return new CaretakerSessionContext(ready, offlineSolo, frame != null && frame.IsVerified, frame != null ? frame.PlayerConnectedCount : 0, gen, gPtr, sPtr);
        }

        private static CaretakerPreflightResult RunPreflight(Frame frame, Action<string> log)
        {
            var reader = new CaretakerNativeAssetReader(frame);
            CaretakerPreflightResult res = CreepHeartCaretakerPolicy.Verify(reader);
            lock (StateLock)
            {
                StateMachine.RecordPreflightResult(res);
            }
            log(CreepHeartCaretakerPolicy.FormatStructuredLog("preflight", res));
            return res;
        }

        private static bool ExecuteSpawn(
            Frame frame,
            EntityRef hero,
            FPVector3 explicitPos,
            FP explicitRot,
            bool useForwardPos,
            FP forwardDist,
            FP fwdX,
            FP fwdZ,
            FP posX,
            FP posY,
            FP posZ,
            FP heroRot,
            string source,
            Action<string> log,
            Action<string> setStatus)
        {
            CaretakerPreflightResult pre = RunPreflight(frame, log);
            if (!pre.Passed)
            {
                log(CreepHeartCaretakerPolicy.FormatStructuredLog("spawn", pre, "rejected", pre.Reason));
                setStatus("看守人之心预检未通过（已拒绝生成）：" + pre.Reason);
                PublishSnapshot();
                return false;
            }

            EntityRef scopeEntity = StreamingAPI.FindScopeEntityForChunkContainingEntity(frame, hero);
            if (!scopeEntity.IsValid)
            {
                log(CreepHeartCaretakerPolicy.FormatStructuredLog("spawn", pre, "rejected", "invalid-chunk-scope"));
                return false;
            }

            FPVector3 desiredPos = explicitPos;
            FP facing = explicitRot;
            if (useForwardPos)
            {
                var (sx, sy, sz) = SandboxToolsPolicy.ComputeForwardSpawnPosition(
                    (float)(posX.RawValue / 65536.0),
                    (float)(posY.RawValue / 65536.0),
                    (float)(posZ.RawValue / 65536.0),
                    (float)(fwdX.RawValue / 65536.0),
                    (float)(fwdZ.RawValue / 65536.0),
                    (float)(forwardDist.RawValue / 65536.0),
                    0);
                desiredPos = new FPVector3
                {
                    X = new FP { RawValue = (long)System.Math.Round(sx * 65536.0) },
                    Y = new FP { RawValue = (long)System.Math.Round(sy * 65536.0) },
                    Z = new FP { RawValue = (long)System.Math.Round(sz * 65536.0) },
                };
                facing = heroRot;
            }

            FPVector3 snappedPos = SpawningAPI.SnapPositionToGround(frame, desiredPos);
            EntityRef spawned = SpawningAPI.SpawnEntity(
                frame,
                new AssetRefNpcData { Id = new AssetGuid { Value = CreepHeartCaretakerPolicy.CaretakerNpcGuid } },
                snappedPos,
                facing,
                scopeEntity,
                EnemyDifficulty.Normal);

            if (!spawned.IsValid)
            {
                log(CreepHeartCaretakerPolicy.FormatStructuredLog("spawn", pre, "fail", "spawn-returned-invalid"));
                PublishSnapshot();
                return false;
            }

            SpawningAPI.AddDespawnOnCulledComponent(frame, spawned);
            bool recorded;
            long gen = Interlocked.Read(ref _sessionGen);
            lock (StateLock)
            {
                recorded = StateMachine.RecordSpawned(gen, spawned.Raw);
            }
            if (!recorded)
            {
                if (frame.Exists(spawned)) frame.Destroy(spawned);
                log(CreepHeartCaretakerPolicy.FormatStructuredLog("spawn", pre, "rejected", "state-machine-record-failed"));
                PublishSnapshot();
                return false;
            }

            log(CreepHeartCaretakerPolicy.FormatStructuredLog("spawn", pre, "spawned", source + ":entity=" + spawned.Raw));
            setStatus("已生成看守人之心（npcCreepHeartCareTaker）：entity=" + spawned.Raw);
            PublishSnapshot();
            return true;
        }

        private static unsafe void TrackDerivatives(Frame frame, ulong primaryRaw, Action<string> log)
        {
            if (frame == null || primaryRaw == 0) return;
            try
            {
                if (_minionCompIdx <= 0) _minionCompIdx = ComponentTypeId.GetComponentIndex("MinionComponent");
                if (_spawnerRefCompIdx <= 0) _spawnerRefCompIdx = ComponentTypeId.GetComponentIndex("SpawnerRefComponent");
                if (_identityCompIdx <= 0) _identityCompIdx = ComponentTypeId.GetComponentIndex("IdentityComponent");
                if (_minionCompIdx <= 0 && _spawnerRefCompIdx <= 0 && _identityCompIdx <= 0) return;

                _entityScanList ??= new Il2CppSystem.Collections.Generic.List<EntityRef>(256);
                _entityScanList.Clear();
                frame.GetAllEntityRefs(_entityScanList);

                int count = _entityScanList.Count;
                for (int i = 0; i < count; i++)
                {
                    EntityRef e = _entityScanList[i];
                    if (!e.IsValid || e.Raw == primaryRaw) continue;

                    string source = null;
                    if (_minionCompIdx > 0 && frame.Has(e, _minionCompIdx))
                    {
                        MinionComponent* mc = (MinionComponent*)frame.GetPointer(e, _minionCompIdx);
                        if (mc != null && IsTrackedParent(mc->Parent.Raw, primaryRaw)) source = "minion-parent";
                    }
                    if (source == null && _spawnerRefCompIdx > 0 && frame.Has(e, _spawnerRefCompIdx))
                    {
                        SpawnerRefComponent* sc = (SpawnerRefComponent*)frame.GetPointer(e, _spawnerRefCompIdx);
                        if (sc != null && IsTrackedParent(sc->SpawnerEntityRef.Raw, primaryRaw)) source = "spawner-ref";
                    }
                    if (source == null && _identityCompIdx > 0 && frame.Has(e, _identityCompIdx))
                    {
                        IdentityComponent* ic = (IdentityComponent*)frame.GetPointer(e, _identityCompIdx);
                        if (ic != null && IsTrackedParent(ic->Scope.Raw, primaryRaw)) source = "identity-scope";
                    }
                    if (source == null) continue;

                    bool added;
                    int remaining;
                    lock (StateLock)
                    {
                        added = StateMachine.RecordDerivative(e.Raw);
                        remaining = StateMachine.Active?.RemainingAliveCount ?? 0;
                    }
                    if (added)
                    {
                        log("[caretaker] op=derivative key=" + CreepHeartCaretakerPolicy.CandidateKey +
                            " primary=" + primaryRaw + " derivative=" + e.Raw +
                            " remaining=" + remaining + " result=tracked reason=" + source);
                    }
                }
            }
            catch { }
        }

        private static bool IsTrackedParent(ulong parentRaw, ulong primaryRaw)
        {
            if (parentRaw == 0) return false;
            if (parentRaw == primaryRaw) return true;
            lock (StateLock) return StateMachine.IsTrackedEntity(parentRaw);
        }

        private static void PublishSnapshot()
        {
            string status;
            lock (StateLock) status = StateMachine.Status;
            AppDomain.CurrentDomain.SetData(CreepHeartCaretakerPolicy.CaretakerStateAppDomainKey, status);
        }
    }
}
