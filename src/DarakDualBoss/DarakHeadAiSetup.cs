using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using Tree = Il2CppQuantum.Tree;

namespace DarakDualBoss
{
    /// <summary>
    /// Registers private DynamicAssetDB clones and InstanceDataStorageSystem entries for the
    /// Darak Phase-2 severed head (npcDarakMutantHead) without mutating shipped QDB NPC assets:
    ///   1. Clones darakAiControllerData -> SyntheticHeadControllerGuid, trimmed to leapAttack + handSwipe.
    ///   2. Clones npcDarakMutantHead -> PrivateHeadNpcGuid with ControllerData pointing to SyntheticHeadControllerGuid.
    ///   3. Compiles BehaviorTree and registers RuntimeNpcAttachments + dependencies into InstanceDataStorageSystem.
    ///   4. Optionally wires darakHeadPoisonPuddleData onto darakMutantHeadLeapAttackData.TimelineData.SpawnEntityEvents.
    /// </summary>
    internal static class DarakHeadAiSetup
    {
        private sealed class StorageOwnership
        {
            public readonly Dictionary<long, AssetObject> Assets = new();
            public readonly Dictionary<long, Tree> Trees = new();
            public readonly Dictionary<long, RuntimeNpcAttachments> Blocks = new();
        }

        private static readonly object Sync = new();
        private static readonly Dictionary<IntPtr, StorageOwnership> OwnersByStorage = new();
        private static readonly HashSet<IntPtr> AppliedLeapAssets = new();

        private static DarakDualBossConfig _config;
        private static volatile bool _enabled;
        private static volatile bool _ready;
        private static long _activeStoragePtr;
        private static int _errors;

        internal static bool ReadyForCurrentGame => _ready;

        internal static void Install(HarmonyLib.Harmony owner, DarakDualBossConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _errors = 0;
            ResetSession();

            DarakDualBossLog.Patch(
                owner,
                typeof(InitializeContentSystem),
                "OnInit",
                new[] { typeof(Frame) },
                typeof(DarakHeadAiSetup),
                postfix: nameof(AfterContentInit),
                expectedReturnType: typeof(void));

            _enabled = true;
            DarakDualBossLog.Write("[ai-setup] installed InitializeContentSystem.OnInit postfix");
        }

        internal static void ResetSession()
        {
            lock (Sync)
            {
                _ready = false;
                Volatile.Write(ref _activeStoragePtr, 0L);
                OwnersByStorage.Clear();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterContentInit(Frame __0)
        {
            DarakDualBossRuntime.ResetSession(__0);
            ResetSession();
            if (!_enabled || __0 == null || _config == null || !_config.Enabled.Value) return;
            EnsureReady(__0);
        }

        internal static bool EnsureReady(Frame frame)
        {
            if (!_enabled || frame == null || _config == null || !_config.Enabled.Value) return false;
            if (!DarakDualBossRuntime.IsConfirmedOffline(frame)) return false;

            var storage = frame.InstanceDataStorage;
            if (storage == null || storage.Pointer == IntPtr.Zero) return false;
            long storagePtr = storage.Pointer.ToInt64();

            if (_ready && Volatile.Read(ref _activeStoragePtr) == storagePtr)
                return true;

            lock (Sync)
            {
                if (_ready && Volatile.Read(ref _activeStoragePtr) == storagePtr)
                    return true;

                try
                {
                    if (!OwnersByStorage.TryGetValue(storage.Pointer, out var owned))
                    {
                        owned = new StorageOwnership();
                        OwnersByStorage[storage.Pointer] = owned;
                    }

                    RegisterAllAssetsLocked(frame, storage, owned);
                    Volatile.Write(ref _activeStoragePtr, storagePtr);
                    _ready = true;
                    return true;
                }
                catch (Exception error)
                {
                    _ready = false;
                    if (++_errors <= 3)
                        DarakDualBossLog.Error("[ai-setup] ERROR " + error.GetType().Name + ": " + error.Message);
                    if (_errors >= 3)
                    {
                        _enabled = false;
                        DarakDualBossLog.Error("[ai-setup] disabled after 3 errors; restart required");
                    }
                    return false;
                }
            }
        }

        private static void RegisterAllAssetsLocked(Frame frame, InstanceDataStorageSystem storage, StorageOwnership owned)
        {
            var rm = frame.Context?.ResourceManager
                ?? throw new InvalidOperationException("Frame ResourceManager unavailable.");
            var serializer = frame.Context?.AssetSerializer
                ?? throw new InvalidOperationException("Frame AssetSerializer unavailable.");

            var leapAction = FindShippedAsset<MeleeAttackData>(rm, DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid)
                ?? throw new InvalidOperationException("Missing darakMutantHeadLeapAttackData.");
            var swipeAction = FindShippedAsset<MeleeAttackData>(rm, DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid)
                ?? throw new InvalidOperationException("Missing darakMutantHeadSwipeAttackData.");

            // 1. Private cloned NpcEntityData for npcDarakMutantHead:
            //    Shipped darakMutantHeadData has DamageReceiversConfigs=[], PhysicsColliderType.None,
            //    Immovable=true, IsBoss=false, CullingBoundsExtents=(0,0,0), and broken CharCtrlData.
            var headEntity = FindDynamicAsset<NpcEntityData>(frame, DarakDualBossPolicy.PrivateHeadEntityDataGuid);
            if (headEntity == null)
            {
                var shippedHeadEntity = FindShippedAsset<NpcEntityData>(rm, DarakDualBossPolicy.DarakMutantHeadEntityDataGuid)
                    ?? throw new InvalidOperationException("Missing shipped darakMutantHeadData.");
                var shippedMutantEntity = FindShippedAsset<NpcEntityData>(rm, DarakDualBossPolicy.DarakMutantEntityDataGuid)
                    ?? throw new InvalidOperationException("Missing shipped darakMutantData donor.");

                headEntity = DeepCloneAsset<NpcEntityData>(serializer, shippedHeadEntity, "darakMutantHeadData");
                // Transiently deep-clone darakMutantData (never registered) to steal valid PhysicsShapeConfig
                // and DamageReceiverConfig templates with initialized internal subfields.
                var donorMutantEntity = DeepCloneAsset<NpcEntityData>(serializer, shippedMutantEntity, "darakMutantData");

                ConfigureHeadEntityData(headEntity, donorMutantEntity);
                RegisterDynamicAsset(frame, owned, headEntity, DarakDualBossPolicy.PrivateHeadEntityDataGuid, DarakDualBossPolicy.PrivateHeadEntityDataPath);
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadEntityDataGuid] = headEntity;
            }

            // 2. Private cloned GenericBossAiControllerData trimmed to leapAttack + handSwipe.
            var headAi = FindDynamicAsset<GenericBossAiControllerData>(frame, DarakDualBossPolicy.SyntheticHeadControllerGuid);
            if (headAi == null)
            {
                var donor = FindShippedAsset<GenericBossAiControllerData>(rm, DarakDualBossPolicy.TemplateBossControllerGuid)
                    ?? throw new InvalidOperationException("Missing donor darakAiControllerData.");
                byte[] bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, donor);
                headAi = CloneBossController(serializer, bytes, donor.Pointer);
                var scratchPool = CollectScratchActions(CloneBossController(serializer, bytes, donor.Pointer));
                if (scratchPool.Count < DarakDualBossPolicy.HeadMoves.Length)
                    throw new InvalidOperationException("Insufficient ActionSelection templates in donor controller.");

                ConfigureHeadLocomotionAndPerception(headAi);
                RebuildHeadActionList(headAi, scratchPool);
                RegisterDynamicAsset(frame, owned, headAi, DarakDualBossPolicy.SyntheticHeadControllerGuid, DarakDualBossPolicy.SyntheticHeadControllerPath);
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.SyntheticHeadControllerGuid] = headAi;
            }

            // 3. Private cloned NpcGenericData wiring PrivateHeadEntityDataGuid + SyntheticHeadControllerGuid.
            var headNpc = FindDynamicAsset<NpcGenericData>(frame, DarakDualBossPolicy.PrivateHeadNpcGuid);
            if (headNpc == null)
            {
                var shippedNpc = FindShippedAsset<NpcGenericData>(rm, DarakDualBossPolicy.NpcDarakMutantHeadGuid)
                    ?? throw new InvalidOperationException("Missing shipped npcDarakMutantHead.");
                headNpc = DeepCloneAsset<NpcGenericData>(serializer, shippedNpc, "npcDarakMutantHead");

                var privateEntityRef = new AssetRefEntityData { Id = new AssetGuid { Value = DarakDualBossPolicy.PrivateHeadEntityDataGuid } };
                headNpc.EntityData = privateEntityRef;
                headNpc.EntityDataAssetRef = privateEntityRef;

                var synthAiRef = new AssetRefAiControllerData { Id = new AssetGuid { Value = DarakDualBossPolicy.SyntheticHeadControllerGuid } };
                headNpc.ControllerData = synthAiRef;
                headNpc.ControllerDataAssetRef = synthAiRef;

                RegisterDynamicAsset(frame, owned, headNpc, DarakDualBossPolicy.PrivateHeadNpcGuid, DarakDualBossPolicy.PrivateHeadNpcPath);
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadNpcGuid] = headNpc;
            }

            RegisterHeadNpcGraphInStorage(frame, rm, storage, owned, headNpc, headEntity, headAi);

            if (_config.EnablePoisonPuddle.Value)
                EnsureLeapPoisonPuddle(rm, leapAction);

            DarakDualBossLog.Milestone("[ai-setup] READY privateNpc=0x" + DarakDualBossPolicy.PrivateHeadNpcGuid.ToString("X16") +
                "; entityData=0x" + DarakDualBossPolicy.PrivateHeadEntityDataGuid.ToString("X16") +
                "; controller=0x" + DarakDualBossPolicy.SyntheticHeadControllerGuid.ToString("X16") +
                "; swipe=" + swipeAction.Guid.Value +
                "; poisonPuddle=" + _config.EnablePoisonPuddle.Value);
        }

        private static void ConfigureHeadEntityData(NpcEntityData headEntity, NpcEntityData donorMutantEntity)
        {
            headEntity.IsBoss = true;
            headEntity.Immovable = false;
            headEntity.CullingBoundsExtents = new FPVector3
            {
                X = FP.FromRaw(DarakDualBossPolicy.HeadCullingBoundsRaw),
                Y = FP.FromRaw(DarakDualBossPolicy.HeadCullingBoundsRaw),
                Z = FP.FromRaw(DarakDualBossPolicy.HeadCullingBoundsRaw),
            };
            headEntity.CharacterControllerData = new AssetRefCharacterControllerData
            {
                Id = new AssetGuid { Value = DarakDualBossPolicy.DarakMutantCharCtrlDataGuid },
            };

            var colShape = donorMutantEntity.CollisionShapeConfig;
            colShape.ColliderType = PhysicsColliderType.Cylinder;
            colShape.Center = default;
            colShape.Radius = FP.FromRaw(DarakDualBossPolicy.HeadColliderRadiusRaw);
            colShape.CylinderHeight = FP.FromRaw(DarakDualBossPolicy.HeadColliderHeightRaw);
            colShape.PlaceBottomOnGround = true;
            headEntity.CollisionShapeConfig = colShape;

            var donorRecvs = donorMutantEntity.DamageReceiversConfigs;
            if (donorRecvs == null || donorRecvs.Length == 0 || donorRecvs[0] == null)
                throw new InvalidOperationException("Donor darakMutantData has no DamageReceiversConfigs.");

            var recv = donorRecvs[0];
            recv.CanBeTargetLocked = true;
            recv.TargetLockId = 0;
            recv.LocalPosition = default;
            recv.LocalRotation = default;
            recv.RelativeToJointWithName = "";
            var recvShape = recv.Shape;
            recvShape.ColliderType = PhysicsColliderType.Cylinder;
            recvShape.Center = default;
            recvShape.Radius = FP.FromRaw(DarakDualBossPolicy.HeadDamageReceiverRadiusRaw);
            recvShape.CylinderHeight = FP.FromRaw(DarakDualBossPolicy.HeadDamageReceiverHeightRaw);
            recvShape.PlaceBottomOnGround = true;
            recv.Shape = recvShape;

            headEntity.DamageReceiversConfigs = donorRecvs.Length == 1
                ? donorRecvs
                : ToDamageReceiverArray(recv);
        }

        private static void RegisterDynamicAsset(
            Frame frame,
            StorageOwnership owned,
            AssetObject asset,
            long guid,
            string path)
        {
            if (!DarakDualBossPolicy.IsDynamicExplicitGuid(guid) || !DarakDualBossPolicy.IsPrivateDynamicGuid(guid))
                throw new InvalidOperationException("Refusing non-DynamicExplicit private GUID: 0x" + guid.ToString("X16"));

            asset.Path = path;
            // Native DynamicAssetDB.AddAsset(asset, explicitGuid) rejects assets whose Guid is nonzero.
            asset.Guid = new AssetGuid { Value = 0L };
            frame.AddAsset(asset, new AssetGuid { Value = guid });

            var readback = frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = guid });
            if (readback == null || readback.Pointer != asset.Pointer)
                throw new InvalidOperationException("DynamicAssetDB AddAsset readback mismatch for guid=0x" + guid.ToString("X16"));

            owned.Assets[guid] = asset;
        }

        private static void RegisterHeadNpcGraphInStorage(
            Frame frame,
            IResourceManager rm,
            InstanceDataStorageSystem storage,
            StorageOwnership owned,
            NpcGenericData headNpc,
            NpcEntityData headEntity,
            GenericBossAiControllerData headAi)
        {
            long npcGuid = headNpc.Guid.Value;
            long aiGuid = headAi.Guid.Value;
            long entityDataGuid = headEntity.Guid.Value;

            long viewGuid = headNpc.GetViewData().Id.Value;
            if (viewGuid == 0L)
            {
                var withView = headEntity.TryCast<EntityDataWithViewData>();
                if (withView != null) viewGuid = withView.ViewData.Id.Value;
            }
            if (viewGuid != 0L)
            {
                var viewData = FindAnyAsset<EntityViewData>(frame, rm, viewGuid);
                if (viewData != null) EnsureInStorage(viewGuid, viewData, LookupView, x => storage.Add(x), storage);
            }

            EnsureInStorage(entityDataGuid, (EntityData)headEntity, LookupEntityData, x => storage.Add(x), storage);
            EnsureInStorage(aiGuid, (ControllerData)headAi, LookupController, x => storage.Add(x), storage);
            EnsureInStorage(aiGuid, (EntityData)headAi, LookupEntityData, x => storage.Add(x), storage);
            EnsureInStorage(npcGuid, (NpcData)headNpc, LookupNpc, x => storage.Add(x), storage);

            var raw = new SerializedNpcAttachments();
            headNpc.ExportNpcBlock(frame, raw);
            raw.Id = npcGuid;
            raw.NpcData = new AssetRefNpcData { Id = new AssetGuid { Value = npcGuid } };

            if (raw.TeamData.Id.Value != 0L)
            {
                var team = FindAnyAsset<TeamData>(frame, rm, raw.TeamData.Id.Value);
                if (team != null) EnsureInStorage(raw.TeamData.Id.Value, team, LookupTeam, x => storage.Add(x), storage);
            }
            if (raw.InteractionController.Id.Value != 0L)
            {
                var ic = FindAnyAsset<InteractionControllerData>(frame, rm, raw.InteractionController.Id.Value);
                if (ic != null) EnsureInStorage(raw.InteractionController.Id.Value, ic, LookupInteraction, x => storage.Add(x), storage);
            }
            if (raw.Spawner.Id.Value != 0L)
            {
                var sp = FindAnyAsset<NpcSpawnerData>(frame, rm, raw.Spawner.Id.Value);
                if (sp != null) EnsureInStorage(raw.Spawner.Id.Value, sp, LookupSpawner, x => storage.Add(x), storage);
            }

            var existingTree = LookupTree(storage, aiGuid);
            if (existingTree == null)
            {
                var tree = headAi.CreateBehaviorTree(frame.Cast<IAssetResolutionContext>());
                if (tree == null || tree.RootNode == null || tree.InstanceMemorySize <= 0)
                    throw new InvalidOperationException("BehaviorTree build failed for Darak head AI.");
                tree.OwnerGuid = new AssetGuid { Value = aiGuid };
                owned.Trees[aiGuid] = tree;
                storage.Add(tree);
            }
            else
            {
                owned.Trees[aiGuid] = existingTree;
            }

            var existingBlock = LookupBlock(storage, npcGuid);
            if (existingBlock == null)
            {
                var block = RuntimeNpcAttachments.FromSerializedNpcBlock(frame, raw);
                if (block == null)
                    throw new InvalidOperationException("RuntimeNpcAttachments build failed for private Darak head NPC.");
                owned.Blocks[npcGuid] = block;
                storage.Add(block);
            }
            else
            {
                owned.Blocks[npcGuid] = existingBlock;
            }
        }

        private static T FindDynamicAsset<T>(Frame frame, long guid) where T : AssetObject
            => frame?.DynamicAssetDB?.FindAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static T FindShippedAsset<T>(IResourceManager rm, long guid) where T : AssetObject
            => rm?.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static T FindAnyAsset<T>(Frame frame, IResourceManager rm, long guid) where T : AssetObject
            => FindDynamicAsset<T>(frame, guid) ?? FindShippedAsset<T>(rm, guid);

        private static T DeepCloneAsset<T>(IAssetSerializer serializer, T source, string label) where T : AssetObject
        {
            byte[] bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, source);
            var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
            var copy = clones != null && clones.Length == 1 ? clones[0]?.TryCast<T>() : null;
            if (copy == null || copy.Pointer == source.Pointer)
                throw new InvalidOperationException("Deep clone failed for " + label + ".");
            return copy;
        }

        private static GenericBossAiControllerData CloneBossController(
            IAssetSerializer serializer,
            byte[] bytes,
            IntPtr donorPtr)
        {
            var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
            var copy = clones != null && clones.Length == 1 ? clones[0]?.TryCast<GenericBossAiControllerData>() : null;
            if (copy == null || copy.Pointer == donorPtr)
                throw new InvalidOperationException("GenericBossAiControllerData clone failed.");
            return copy;
        }

        private static void ConfigureHeadLocomotionAndPerception(GenericBossAiControllerData headAi)
        {
            headAi.EnableLod = false;
            headAi.AffixMoveset = default;

            if (headAi.RangedRetaliationConfig != null)
                headAi.RangedRetaliationConfig.Enabled = false;

            if (headAi.UnlockActions != null)
                headAi.UnlockActions.Actions = new Il2CppReferenceArray<UnlockActionSelection>(0);

            if (headAi.PerceptionData != null)
            {
                headAi.PerceptionData.VisionRadius = FP.FromRaw(DarakDualBossPolicy.HeadVisionRadiusRaw);
                headAi.PerceptionData.VisionAngle = FP.FromRaw(DarakDualBossPolicy.HeadVisionAngleRaw);
                headAi.PerceptionData.HearingRadiusLoud = FP.FromRaw(DarakDualBossPolicy.HeadVisionRadiusRaw);
                headAi.PerceptionData.MaxDistanceFromOrigin = FP._0;
            }

            if (headAi.IdleConfig != null)
            {
                headAi.IdleConfig.WalkSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMainCombatSpeedRaw);
                headAi.IdleConfig.PatrolSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMainCombatSpeedRaw);
            }

            if (headAi.CombatConfig != null)
            {
                headAi.CombatConfig.MainCombatSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMainCombatSpeedRaw);
                headAi.CombatConfig.AcceptanceDist = FP.FromRaw(DarakDualBossPolicy.HeadAcceptanceDistRaw);
                headAi.CombatConfig.AllowActionBasedTurns = false;
                if (headAi.CombatConfig.StrafeConfig != null)
                    headAi.CombatConfig.StrafeConfig.EnableStrafe = false;
                if (headAi.CombatConfig.ChaseConfig != null)
                    headAi.CombatConfig.ChaseConfig.EnableChase = false;
            }
        }

        private static void RebuildHeadActionList(
            GenericBossAiControllerData headAi,
            List<ActionSelection> scratchPool)
        {
            var actionList = headAi.ActionList
                ?? throw new InvalidOperationException("Cloned controller has null ActionList.");
            actionList.Conditions = new Il2CppStructArray<ConditionData>(0);

            var groups = actionList.ActionGroups;
            if (groups == null || groups.Length == 0)
                throw new InvalidOperationException("Cloned controller has no ActionGroups.");

            var headActions = new ActionSelection[DarakDualBossPolicy.HeadMoves.Length];
            for (int i = 0; i < DarakDualBossPolicy.HeadMoves.Length; ++i)
            {
                var template = scratchPool[i];
                ConfigureActionSelection(template, DarakDualBossPolicy.HeadMoves[i]);
                headActions[i] = template;
            }

            var emptyConditions = new Il2CppStructArray<ConditionData>(0);
            var emptyActions = new Il2CppReferenceArray<ActionSelection>(0);

            if (groups[0].DebugParams != null)
            {
                groups[0].DebugParams.Mute = false;
                groups[0].DebugParams.Solo = false;
            }

            SetGroupField(groups, 0, "Conditions", emptyConditions.Pointer);
            SetGroupField(groups, 0, "Actions", ToRefArray(headActions).Pointer);

            for (int g = 1; g < groups.Length; ++g)
            {
                SetGroupField(groups, g, "Conditions", emptyConditions.Pointer);
                SetGroupField(groups, g, "Actions", emptyActions.Pointer);
            }
        }

        private static void ConfigureActionSelection(ActionSelection selection, HeadMoveSpec spec)
        {
            if (selection.DebugParams != null)
            {
                selection.DebugParams.Name = spec.DebugName;
                selection.DebugParams.Mute = false;
                selection.DebugParams.Solo = false;
            }

            selection.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = spec.ActionGuid } };
            selection.ActionId = ActionId.Default;
            selection.ComboParams = new Il2CppReferenceArray<ComboParams>(0);

            var sp = selection.SelectionParams;
            if (sp == null) return;

            sp.SelectionChance = FP.FromRaw(DarakDualBossPolicy.FpOne);
            sp.BaseWeight = FP.FromRaw(spec.WeightRaw);
            sp.Additives = new Il2CppStructArray<WeightData>(0);
            sp.Multipliers = new Il2CppStructArray<WeightData>(0);

            var distCond = spec.MinDistanceRaw > 0L
                ? Cond(DarakDualBossPolicy.CondDistance, DarakDualBossPolicy.CmpInRange, spec.MinDistanceRaw, spec.MaxDistanceRaw)
                : Cond(DarakDualBossPolicy.CondDistance, DarakDualBossPolicy.CmpLessOrEqual, 0L, spec.MaxDistanceRaw);

            sp.Conditions = MakeConditions(
                Cond(DarakDualBossPolicy.CondAngle, DarakDualBossPolicy.CmpAngle, spec.MaxAngleDegRaw, 0L),
                distCond);

            if (sp.Cooldown != null)
            {
                sp.Cooldown.Flags = CooldownFlags.None;
                sp.Cooldown.ReceiveChannels = CooldownChannel.None;
                sp.Cooldown.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
                sp.Cooldown.BaseCooldown = new VariableCooldown
                {
                    BaseValue = FP.FromRaw(spec.CooldownRaw),
                    VariationFrac = FP.FromRaw(13107L), // 0.2
                };
            }
        }

        private static void EnsureLeapPoisonPuddle(IResourceManager rm, MeleeAttackData leapAction)
        {
            if (!AppliedLeapAssets.Add(leapAction.Pointer)) return;

            var puddle = rm.GetAsset(new AssetGuid { Value = DarakDualBossPolicy.DarakHeadPoisonPuddleGuid });
            if (puddle == null)
            {
                DarakDualBossLog.Write("[ai-setup] SKIP poison puddle asset missing: " + DarakDualBossPolicy.DarakHeadPoisonPuddleGuid);
                return;
            }

            var events = leapAction.TimelineData?.SpawnEntityEvents;
            if (events == null) return;

            for (int i = 0; i < events.Count; ++i)
            {
                var existing = events[i];
                if (existing != null && existing.entityToSpawn.Id.Value == DarakDualBossPolicy.DarakHeadPoisonPuddleGuid)
                    return;
            }

            FP spawnTime = FP.FromRaw((long)Math.Round(DarakDualBossPolicy.LeapPoisonSpawnFrame / 60.0 * DarakDualBossPolicy.FpOne));
            FP unspawnTime = FP.FromRaw((long)Math.Round(DarakDualBossPolicy.LeapPoisonUnspawnFrame / 60.0 * DarakDualBossPolicy.FpOne));
            FP forwardOffset = FP.FromRaw((long)Math.Round(DarakDualBossPolicy.LeapPoisonForwardOffsetMeters * DarakDualBossPolicy.FpOne));

            events.Add(new ActionSpawnEntityEvent
            {
                WindowsStartTime = spawnTime,
                WindowEndTime = unspawnTime,
                spawnTime = spawnTime,
                unspawnTime = unspawnTime,
                fireAndForget = true,
                TerrainCheckHeight = new FPVector2 { X = FP.FromRaw(-DarakDualBossPolicy.FpOne), Y = FP.FromRaw(DarakDualBossPolicy.FpOne) },
                SpawnInSafePosition = false,
                IgnoreTriggersForSafePosition = true,
                entityToSpawn = new AssetRefEntityData
                {
                    Id = new AssetGuid { Value = DarakDualBossPolicy.DarakHeadPoisonPuddleGuid },
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = (CharacterBoneId)0,
                    PosType = SpawnPositioningType.ExplicitPivot,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3 { X = FP._0, Y = FP._0, Z = forwardOffset },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = false,
                    UseSpawnDirectionAsFallback = false,
                    SpawnDirection = default,
                },
            });

            DarakDualBossLog.Write("[ai-setup] wired poison puddle " + DarakDualBossPolicy.DarakHeadPoisonPuddleGuid +
                " onto leapAttack (" + DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid + ")");
        }

        private static void EnsureInStorage<T>(
            long id,
            T data,
            Func<InstanceDataStorageSystem, long, T> lookup,
            Action<T> add,
            InstanceDataStorageSystem storage) where T : Il2CppObjectBase
        {
            var existing = lookup(storage, id);
            if (existing != null)
            {
                if (existing.Pointer != data.Pointer)
                    throw new InvalidOperationException("Storage identity collision for guid=" + id + " type=" + typeof(T).Name);
                return;
            }
            add(data);
        }

        private static NpcData LookupNpc(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageNpcData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static ControllerData LookupController(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageControllerData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static EntityData LookupEntityData(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageEntityData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static EntityViewData LookupView(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageEntityViewData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static TeamData LookupTeam(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageTeamData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static InteractionControllerData LookupInteraction(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageInteractionControllerData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static NpcSpawnerData LookupSpawner(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageNpcSpawnerData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static Tree LookupTree(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageTree;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static RuntimeNpcAttachments LookupBlock(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageRuntimeNpcAttachments;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static List<ActionSelection> CollectScratchActions(GenericBossAiControllerData copy)
        {
            var pool = new List<ActionSelection>();
            var groups = copy.ActionList?.ActionGroups;
            if (groups == null) return pool;
            for (int g = 0; g < groups.Length; ++g)
            {
                var actions = groups[g].Actions;
                if (actions == null) continue;
                for (int i = 0; i < actions.Length; ++i)
                    if (actions[i] != null) pool.Add(actions[i]);
            }
            return pool;
        }

        private static ConditionData Cond(int param, int packedBits, long fp0Raw, long fp1Raw) => new()
        {
            Parameter = (ConditionType)param,
            Flags = 0,
            PackedBits = packedBits,
            Fp0 = FP.FromRaw(fp0Raw),
            Fp1 = FP.FromRaw(fp1Raw),
        };

        private static Il2CppStructArray<ConditionData> MakeConditions(params ConditionData[] items)
        {
            var arr = new Il2CppStructArray<ConditionData>(items.Length);
            for (int i = 0; i < items.Length; ++i) arr[i] = items[i];
            return arr;
        }

        private static Il2CppReferenceArray<CharacterData.DamageReceiverConfig> ToDamageReceiverArray(CharacterData.DamageReceiverConfig item)
        {
            var arr = new Il2CppReferenceArray<CharacterData.DamageReceiverConfig>(1);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(arr.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("DamageReceiverConfig reference array ABI is incompatible.");
            var target = IntPtr.Add(arr.Pointer, checked(4 * IntPtr.Size));
            IL2CPP.il2cpp_gc_wbarrier_set_field(arr.Pointer, target, item.Pointer);
            return arr;
        }

        private static Il2CppReferenceArray<ActionSelection> ToRefArray(ActionSelection[] items)
        {
            var arr = new Il2CppReferenceArray<ActionSelection>(items.Length);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(arr.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("ActionSelection reference array ABI is incompatible.");
            for (int i = 0; i < items.Length; ++i)
            {
                if (items[i] == null) throw new InvalidOperationException("Null ActionSelection.");
                var target = IntPtr.Add(arr.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(arr.Pointer, target, items[i].Pointer);
            }
            return arr;
        }

        private static void SetGroupField(
            Il2CppReferenceArray<ActionSelectionGroup> groups,
            int index,
            string fieldName,
            IntPtr valuePtr)
        {
            var groupClass = Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            uint alignment = 0;
            var valueSize = IL2CPP.il2cpp_class_value_size(groupClass, ref alignment);
            var arrayClass = IL2CPP.il2cpp_object_get_class(groups.Pointer);
            var elementSize = IL2CPP.il2cpp_array_element_size(arrayClass);
            var field = IL2CPP.il2cpp_class_get_field_from_name(groupClass, fieldName);
            if (field == IntPtr.Zero || valueSize <= 0 || valueSize != elementSize ||
                !IL2CPP.il2cpp_class_is_valuetype(groupClass))
                throw new InvalidOperationException("ActionSelectionGroup array ABI is incompatible.");
            var offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
            if (offset < 0 || offset + IntPtr.Size > elementSize || index < 0 || index >= groups.Length)
                throw new InvalidOperationException("ActionSelectionGroup field offset is invalid: " + fieldName);
            var target = IntPtr.Add(groups.Pointer, checked(4 * IntPtr.Size + index * elementSize + offset));
            IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer, target, valuePtr);
        }
    }
}
