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
    /// Darak Phase-2 severed head (npcDarakMutantHead) without mutating shipped QDB NPC/puddle assets:
    ///   1. Clones darakMutantHeadData -> PrivateHeadEntityDataGuid (Cylinder collider + hurtbox + boss flags).
    ///   2. Clones darakHeadPoisonPuddleData -> PrivateHeadPoisonPuddleGuid (continuous Plague DoT, 1.75m radius).
    ///   3. Clones darakAiControllerData -> SyntheticHeadControllerGuid, trimmed to leapAttack + handSwipe.
    ///   4. Clones npcDarakMutantHead -> PrivateHeadNpcGuid wiring PrivateHeadEntityDataGuid + SyntheticHeadControllerGuid.
    ///   5. Registers all 4 assets into FrameVerified.DynamicAssetDB first (plus temporary fresh clones on an in-flight
    ///      FramePredicted if needed) so FramePredicted.CopyFrom(FrameVerified) preserves them across every tick.
    ///   6. Compiles BehaviorTree and registers RuntimeNpcAttachments + EntityData/ViewData dependencies in InstanceDataStorageSystem.
    ///   7. Syncs leapAttack TimelineData.SpawnEntityEvents with PrivateHeadPoisonPuddleGuid according to EnablePoisonPuddle.
    /// </summary>
    internal static class DarakHeadAiSetup
    {
        private sealed class StorageOwnership
        {
            public readonly Dictionary<long, AssetObject> Assets = new();
            public readonly Dictionary<long, Tree> Trees = new();
            public readonly Dictionary<long, RuntimeNpcAttachments> Blocks = new();
        }

        private const int MaxErrorStrikes = 10;
        private const long ErrorStrikeCooldownMs = 1000L;
        private const long OfflineSkipLogCooldownMs = 10000L;

        private static readonly object Sync = new();
        private static readonly Dictionary<IntPtr, StorageOwnership> OwnersByStorage = new();
        private static readonly HashSet<IntPtr> AppliedLeapAssets = new();

        private static DarakDualBossConfig _config;
        private static volatile bool _hooksInstalled;
        private static volatile bool _enabled;
        private static volatile bool _ready;
        private static long _activeStoragePtr;
        private static int _lastPoisonPuddleEnabled = -1;
        private static int _errors;
        private static long _lastErrorTick;
        private static int _disabledLogged;
        private static long _lastOfflineSkipLogTick;

        internal static bool ReadyForCurrentGame => _ready;

        internal static void Install(HarmonyLib.Harmony owner, DarakDualBossConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _hooksInstalled = false;
            ResetSession();

            DarakDualBossLog.Patch(
                owner,
                typeof(InitializeContentSystem),
                "OnInit",
                new[] { typeof(Frame) },
                typeof(DarakHeadAiSetup),
                postfix: nameof(AfterContentInit),
                expectedReturnType: typeof(void));

            _hooksInstalled = true;
            _enabled = true;
            DarakDualBossLog.Write("[ai-setup] installed InitializeContentSystem.OnInit postfix");
        }

        internal static void Disable()
        {
            _hooksInstalled = false;
            _enabled = false;
            _ready = false;
        }

        internal static void ResetSession()
        {
            lock (Sync)
            {
                _ready = false;
                Volatile.Write(ref _activeStoragePtr, 0L);
                Volatile.Write(ref _lastPoisonPuddleEnabled, -1);
                Volatile.Write(ref _errors, 0);
                Volatile.Write(ref _lastErrorTick, 0L);
                Volatile.Write(ref _disabledLogged, 0);
                Volatile.Write(ref _lastOfflineSkipLogTick, 0L);
                OwnersByStorage.Clear();
                AppliedLeapAssets.Clear();
                if (_hooksInstalled)
                    _enabled = true;
            }
        }

        internal static bool IsReadyForFrame(Frame frame)
        {
            if (!_enabled || !_ready || frame == null || _config == null || !_config.Enabled.Value) return false;
            var storage = frame.InstanceDataStorage;
            if (storage == null || storage.Pointer == IntPtr.Zero) return false;
            if (Volatile.Read(ref _activeStoragePtr) != storage.Pointer.ToInt64()) return false;
            return HasAllPrivateAssets(frame);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterContentInit(Frame __0)
        {
            DarakDualBossRuntime.ResetSession(__0);
            ResetSession();
            if (!_enabled || __0 == null || _config == null || !_config.Enabled.Value) return;
            if (!EnsureReady(__0))
                DarakDualBossLog.Write("[ai-setup] OnInit reset complete; awaiting confirmed offline verified frame for private asset registration");
        }

        internal static bool EnsureReady(Frame frame)
        {
            if (!_enabled || frame == null || _config == null || !_config.Enabled.Value) return false;
            if (!DarakDualBossRuntime.IsConfirmedOffline(frame))
            {
                LogThrottledOfflineSkip(frame);
                return false;
            }

            var storage = frame.InstanceDataStorage;
            if (storage == null || storage.Pointer == IntPtr.Zero) return false;
            long storagePtr = storage.Pointer.ToInt64();
            int wantPoisonPuddle = _config.EnablePoisonPuddle.Value ? 1 : 0;

            Frame verifiedFrame = ResolveVerifiedFrame(frame);
            if (_ready &&
                Volatile.Read(ref _activeStoragePtr) == storagePtr &&
                Volatile.Read(ref _lastPoisonPuddleEnabled) == wantPoisonPuddle &&
                HasAllPrivateAssets(verifiedFrame) &&
                (frame.Pointer == verifiedFrame.Pointer || HasAllPrivateAssets(frame)))
            {
                return true;
            }

            lock (Sync)
            {
                if (!_enabled) return false;
                if (_ready &&
                    Volatile.Read(ref _activeStoragePtr) == storagePtr &&
                    Volatile.Read(ref _lastPoisonPuddleEnabled) == wantPoisonPuddle &&
                    HasAllPrivateAssets(verifiedFrame) &&
                    (frame.Pointer == verifiedFrame.Pointer || HasAllPrivateAssets(frame)))
                {
                    return true;
                }

                try
                {
                    if (!OwnersByStorage.TryGetValue(storage.Pointer, out var owned))
                    {
                        owned = new StorageOwnership();
                        OwnersByStorage[storage.Pointer] = owned;
                    }

                    RegisterAllAssetsLocked(frame, verifiedFrame, storage, owned, wantPoisonPuddle != 0);

                    if (!HasAllPrivateAssets(verifiedFrame) || !HasAllPrivateAssets(frame))
                        throw new InvalidOperationException("DynamicAssetDB post-registration verification failed.");

                    Volatile.Write(ref _activeStoragePtr, storagePtr);
                    Volatile.Write(ref _lastPoisonPuddleEnabled, wantPoisonPuddle);
                    _ready = true;
                    return true;
                }
                catch (Exception error)
                {
                    _ready = false;
                    RecordSetupError(error);
                    return false;
                }
            }
        }

        private static Frame ResolveVerifiedFrame(Frame frame)
        {
            if (frame == null || frame.IsVerified) return frame;
            try
            {
                var verified = frame.Game?.Frames?.Verified;
                if (verified != null && verified.Pointer != IntPtr.Zero && verified.DynamicAssetDB != null)
                    return verified;
            }
            catch (Exception e)
            {
                DarakDualBossLog.Warn("[ai-setup] Frame.Game.Frames.Verified lookup failed: " + e.GetType().Name + ": " + e.Message);
            }
            return frame;
        }

        private static bool HasAllPrivateAssets(Frame frame)
        {
            var db = frame?.DynamicAssetDB;
            if (db == null || db.Pointer == IntPtr.Zero) return false;
            var guids = DarakDualBossPolicy.AllPrivateDynamicGuids;
            for (int i = 0; i < guids.Length; ++i)
            {
                if (db.FindAsset(new AssetGuid { Value = guids[i] }) == null)
                    return false;
            }
            return true;
        }

        private static void LogThrottledOfflineSkip(Frame frame)
        {
            long now = Environment.TickCount64;
            long prev = Volatile.Read(ref _lastOfflineSkipLogTick);
            if (prev != 0L && now - prev < OfflineSkipLogCooldownMs) return;
            if (Interlocked.CompareExchange(ref _lastOfflineSkipLogTick, now, prev) != prev) return;
            DarakDualBossLog.Write("[ai-setup] skipped EnsureReady: ExcavationModeGate offline session not confirmed yet (frame=" +
                frame.Number + ", isVerified=" + frame.IsVerified + ")");
        }

        private static void RecordSetupError(Exception error)
        {
            long now = Environment.TickCount64;
            long prevTick = Volatile.Read(ref _lastErrorTick);
            if (prevTick != 0L && now - prevTick < ErrorStrikeCooldownMs)
                return;

            Volatile.Write(ref _lastErrorTick, now);
            int count = Interlocked.Increment(ref _errors);
            if (count <= MaxErrorStrikes)
                DarakDualBossLog.Error("[ai-setup] ERROR (" + count + "/" + MaxErrorStrikes + ") " + error.GetType().Name + ": " + error.Message);
            if (count >= MaxErrorStrikes && Interlocked.Exchange(ref _disabledLogged, 1) == 0)
            {
                _enabled = false;
                DarakDualBossLog.Error("[ai-setup] disabled after " + MaxErrorStrikes + " errors; reloads cleanly on next session");
            }
        }

        private static void RegisterAllAssetsLocked(
            Frame activeFrame,
            Frame verifiedFrame,
            InstanceDataStorageSystem storage,
            StorageOwnership owned,
            bool enablePoisonPuddle)
        {
            var rm = verifiedFrame.Context?.ResourceManager
                ?? activeFrame.Context?.ResourceManager
                ?? throw new InvalidOperationException("Frame ResourceManager unavailable.");
            var serializer = verifiedFrame.Context?.AssetSerializer
                ?? activeFrame.Context?.AssetSerializer
                ?? throw new InvalidOperationException("Frame AssetSerializer unavailable.");

            var leapAction = FindShippedAsset<MeleeAttackData>(rm, DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid)
                ?? throw new InvalidOperationException("Missing darakMutantHeadLeapAttackData.");
            var swipeAction = FindShippedAsset<MeleeAttackData>(rm, DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid)
                ?? throw new InvalidOperationException("Missing darakMutantHeadSwipeAttackData.");

            // Register all 4 canonical private assets on FrameVerified FIRST so every subsequent
            // FramePredicted.CopyFrom(FrameVerified) preserves them instead of wiping DynamicAssetDB.
            bool verifiedChanged = false;

            // 1. Private cloned NpcEntityData for npcDarakMutantHead:
            //    Shipped darakMutantHeadData has DamageReceiversConfigs=[], PhysicsColliderType.None,
            //    Immovable=true, IsBoss=false, CullingBoundsExtents=(0,0,0), and broken CharCtrlData.
            var headEntity = FindDynamicAsset<NpcEntityData>(verifiedFrame, DarakDualBossPolicy.PrivateHeadEntityDataGuid);
            if (headEntity == null)
            {
                headEntity = BuildHeadEntityDataClone(rm, serializer);
                RegisterDynamicAsset(verifiedFrame, owned, headEntity, DarakDualBossPolicy.PrivateHeadEntityDataGuid, DarakDualBossPolicy.PrivateHeadEntityDataPath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadEntityDataGuid] = headEntity;
            }

            // 2. Private cloned ContinuousAreaDamageData for darakHeadPoisonPuddleData (zero mutation of shipped asset):
            //    Shipped puddle has ApplyDamageOnce=true, DamageRadius=0.70m, StrikeData.DamageSchool=None.
            var headPuddle = FindDynamicAsset<ContinuousAreaDamageData>(verifiedFrame, DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid);
            if (headPuddle == null)
            {
                headPuddle = BuildHeadPoisonPuddleClone(rm, serializer);
                RegisterDynamicAsset(verifiedFrame, owned, headPuddle, DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid, DarakDualBossPolicy.PrivateHeadPoisonPuddlePath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid] = headPuddle;
            }

            // 3. Private cloned GenericBossAiControllerData trimmed to leapAttack + handSwipe.
            var headAi = FindDynamicAsset<GenericBossAiControllerData>(verifiedFrame, DarakDualBossPolicy.SyntheticHeadControllerGuid);
            if (headAi == null)
            {
                headAi = BuildHeadControllerClone(rm, serializer);
                RegisterDynamicAsset(verifiedFrame, owned, headAi, DarakDualBossPolicy.SyntheticHeadControllerGuid, DarakDualBossPolicy.SyntheticHeadControllerPath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.SyntheticHeadControllerGuid] = headAi;
            }

            // 4. Private cloned NpcGenericData wiring PrivateHeadEntityDataGuid + SyntheticHeadControllerGuid.
            var headNpc = FindDynamicAsset<NpcGenericData>(verifiedFrame, DarakDualBossPolicy.PrivateHeadNpcGuid);
            if (headNpc == null)
            {
                headNpc = BuildHeadNpcClone(rm, serializer);
                RegisterDynamicAsset(verifiedFrame, owned, headNpc, DarakDualBossPolicy.PrivateHeadNpcGuid, DarakDualBossPolicy.PrivateHeadNpcPath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadNpcGuid] = headNpc;
            }

            // 5. Register canonical asset graph, BehaviorTree, RuntimeNpcAttachments, and poison puddle EntityData/ViewData in InstanceDataStorageSystem.
            RegisterHeadNpcGraphInStorage(verifiedFrame, rm, storage, owned, headNpc, headEntity, headAi, headPuddle);

            // 6. If called mid-tick on an in-flight FramePredicted whose DynamicAssetDB was copied before verifiedFrame
            //    registered our assets, populate fresh independent bridge clones into activeFrame so this single tick
            //    resolves cleanly and the next FramePredicted.CopyFrom(FrameVerified) disposes only the bridge clones
            //    without touching verifiedFrame's canonical instances.
            int predictedBridged = 0;
            if (activeFrame.Pointer != verifiedFrame.Pointer)
            {
                if (FindDynamicAsset<NpcEntityData>(activeFrame, DarakDualBossPolicy.PrivateHeadEntityDataGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadEntityDataClone(rm, serializer),
                        DarakDualBossPolicy.PrivateHeadEntityDataGuid, DarakDualBossPolicy.PrivateHeadEntityDataPath);
                    predictedBridged++;
                }
                if (FindDynamicAsset<ContinuousAreaDamageData>(activeFrame, DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadPoisonPuddleClone(rm, serializer),
                        DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid, DarakDualBossPolicy.PrivateHeadPoisonPuddlePath);
                    predictedBridged++;
                }
                if (FindDynamicAsset<GenericBossAiControllerData>(activeFrame, DarakDualBossPolicy.SyntheticHeadControllerGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadControllerClone(rm, serializer),
                        DarakDualBossPolicy.SyntheticHeadControllerGuid, DarakDualBossPolicy.SyntheticHeadControllerPath);
                    predictedBridged++;
                }
                if (FindDynamicAsset<NpcGenericData>(activeFrame, DarakDualBossPolicy.PrivateHeadNpcGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadNpcClone(rm, serializer),
                        DarakDualBossPolicy.PrivateHeadNpcGuid, DarakDualBossPolicy.PrivateHeadNpcPath);
                    predictedBridged++;
                }
            }

            // 7. Wire or cleanly remove PrivateHeadPoisonPuddleGuid on leapAttack according to EnablePoisonPuddle.
            SyncLeapPoisonPuddle(leapAction, enablePoisonPuddle);

            if (verifiedChanged || predictedBridged > 0)
            {
                DarakDualBossLog.Milestone("[ai-setup] READY verifiedFrame=" + verifiedFrame.Number +
                    " (isVerified=" + verifiedFrame.IsVerified + ", predictedBridged=" + predictedBridged + ")" +
                    "; privateNpc=0x" + DarakDualBossPolicy.PrivateHeadNpcGuid.ToString("X16") +
                    "; entityData=0x" + DarakDualBossPolicy.PrivateHeadEntityDataGuid.ToString("X16") +
                    "; controller=0x" + DarakDualBossPolicy.SyntheticHeadControllerGuid.ToString("X16") +
                    "; poisonPuddle=0x" + DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid.ToString("X16") +
                    " (enabled=" + enablePoisonPuddle + ")" +
                    "; swipe=" + swipeAction.Guid.Value);
            }
        }

        private static NpcEntityData BuildHeadEntityDataClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var shippedHeadEntity = FindShippedAsset<NpcEntityData>(rm, DarakDualBossPolicy.DarakMutantHeadEntityDataGuid)
                ?? throw new InvalidOperationException("Missing shipped darakMutantHeadData.");
            var shippedMutantEntity = FindShippedAsset<NpcEntityData>(rm, DarakDualBossPolicy.DarakMutantEntityDataGuid)
                ?? throw new InvalidOperationException("Missing shipped darakMutantData donor.");

            var headEntity = DeepCloneAsset<NpcEntityData>(serializer, shippedHeadEntity, "darakMutantHeadData");
            // Transiently deep-clone darakMutantData (never registered) to steal valid PhysicsShapeConfig
            // and DamageReceiverConfig templates with initialized internal subfields.
            var donorMutantEntity = DeepCloneAsset<NpcEntityData>(serializer, shippedMutantEntity, "darakMutantData");
            ConfigureHeadEntityData(headEntity, donorMutantEntity);
            return headEntity;
        }

        private static ContinuousAreaDamageData BuildHeadPoisonPuddleClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var shippedPuddle = FindShippedAsset<ContinuousAreaDamageData>(rm, DarakDualBossPolicy.DarakHeadPoisonPuddleGuid)
                ?? throw new InvalidOperationException("Missing shipped darakHeadPoisonPuddleData.");
            var headPuddle = DeepCloneAsset<ContinuousAreaDamageData>(serializer, shippedPuddle, "darakHeadPoisonPuddleData");
            ConfigureHeadPoisonPuddle(headPuddle);
            return headPuddle;
        }

        private static GenericBossAiControllerData BuildHeadControllerClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var donor = FindShippedAsset<GenericBossAiControllerData>(rm, DarakDualBossPolicy.TemplateBossControllerGuid)
                ?? throw new InvalidOperationException("Missing donor darakAiControllerData.");
            byte[] bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, donor);
            var headAi = CloneBossController(serializer, bytes, donor.Pointer);
            var scratchPool = CollectScratchActions(CloneBossController(serializer, bytes, donor.Pointer));
            if (scratchPool.Count < DarakDualBossPolicy.HeadMoves.Length)
                throw new InvalidOperationException("Insufficient ActionSelection templates in donor controller.");

            ConfigureHeadLocomotionAndPerception(headAi);
            RebuildHeadActionList(headAi, scratchPool);
            return headAi;
        }

        private static NpcGenericData BuildHeadNpcClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var shippedNpc = FindShippedAsset<NpcGenericData>(rm, DarakDualBossPolicy.NpcDarakMutantHeadGuid)
                ?? throw new InvalidOperationException("Missing shipped npcDarakMutantHead.");
            var headNpc = DeepCloneAsset<NpcGenericData>(serializer, shippedNpc, "npcDarakMutantHead");

            var privateEntityRef = new AssetRefEntityData { Id = new AssetGuid { Value = DarakDualBossPolicy.PrivateHeadEntityDataGuid } };
            headNpc.EntityData = privateEntityRef;
            headNpc.EntityDataAssetRef = privateEntityRef;

            var synthAiRef = new AssetRefAiControllerData { Id = new AssetGuid { Value = DarakDualBossPolicy.SyntheticHeadControllerGuid } };
            headNpc.ControllerData = synthAiRef;
            headNpc.ControllerDataAssetRef = synthAiRef;
            return headNpc;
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

        private static void ConfigureHeadPoisonPuddle(ContinuousAreaDamageData puddle)
        {
            puddle.ApplyDamageOnce = false;
            puddle.DamageRadius = FP.FromRaw(DarakDualBossPolicy.HeadPoisonPuddleDamageRadiusRaw);
            puddle.ViewData = new AssetRefEntityViewData
            {
                Id = new AssetGuid { Value = DarakDualBossPolicy.PlagueBearLaserPoisonPuddleViewDataGuid },
            };
            var strike = puddle.StrikeData;
            strike.DamageSchool = DamageSchool.Plague;
            puddle.StrikeData = strike;
        }

        private static void RegisterDynamicAsset(
            Frame frame,
            StorageOwnership owned,
            AssetObject asset,
            long guid,
            string path)
        {
            RegisterAssetIntoFrameDb(frame, asset, guid, path);
            owned.Assets[guid] = asset;
        }

        private static void RegisterPredictedBridgeAsset(
            Frame predictedFrame,
            AssetObject asset,
            long guid,
            string path)
        {
            RegisterAssetIntoFrameDb(predictedFrame, asset, guid, path);
        }

        private static void RegisterAssetIntoFrameDb(
            Frame frame,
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
        }

        private static void RegisterHeadNpcGraphInStorage(
            Frame frame,
            IResourceManager rm,
            InstanceDataStorageSystem storage,
            StorageOwnership owned,
            NpcGenericData headNpc,
            NpcEntityData headEntity,
            GenericBossAiControllerData headAi,
            ContinuousAreaDamageData headPuddle)
        {
            long npcGuid = headNpc.Guid.Value;
            long aiGuid = headAi.Guid.Value;
            long entityDataGuid = headEntity.Guid.Value;
            long puddleGuid = headPuddle.Guid.Value;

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

            // Register private poison puddle EntityData + ViewData so InstantiationAPI.Create resolves it natively.
            EnsureInStorage(puddleGuid, (EntityData)headPuddle, LookupEntityData, x => storage.Add(x), storage);
            var resolvedPuddle = storage.Resolve(new EntityDataId { InternalId = puddleGuid }).Get(frame);
            if (resolvedPuddle == null || resolvedPuddle.Pointer != headPuddle.Pointer)
                throw new InvalidOperationException("Native Resolve readback mismatch for PrivateHeadPoisonPuddleGuid.");

            long puddleViewGuid = headPuddle.ViewData.Id.Value;
            if (puddleViewGuid == 0L)
                throw new InvalidOperationException("Private head poison puddle has empty ViewData GUID.");
            var puddleViewData = FindAnyAsset<EntityViewData>(frame, rm, puddleViewGuid)
                ?? throw new InvalidOperationException("Missing shipped EntityViewData for head poison puddle: " + puddleViewGuid);
            EnsureInStorage(puddleViewGuid, puddleViewData, LookupView, x => storage.Add(x), storage);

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
                int leapPatched = DisableHeadAttackRootMotionStretch(tree);
                if (leapPatched < 1)
                    throw new InvalidOperationException("Compiled Darak head BehaviorTree contains no Leap Attack MeleeAttackTask.");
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
                headAi.CombatConfig.OrientBypassAngle = FP.FromRaw(DarakDualBossPolicy.HeadOrientBypassAngleRaw);
                headAi.CombatConfig.OrientAcceptanceAngle = FP.FromRaw(DarakDualBossPolicy.HeadOrientAcceptanceAngleRaw);
                headAi.CombatConfig.ForceOrientToVelocity = false;
                headAi.CombatConfig.AllowActionBasedTurns = false;
                if (headAi.CombatConfig.StrafeConfig != null)
                    headAi.CombatConfig.StrafeConfig.EnableStrafe = false;
                if (headAi.CombatConfig.ChaseConfig != null)
                    headAi.CombatConfig.ChaseConfig.EnableChase = false;
            }
        }

        private static int DisableHeadAttackRootMotionStretch(Tree tree)
        {
            var nodes = tree?.m_nodes;
            if (nodes == null) return 0;

            int leapPatched = 0;
            int swipePatched = 0;
            for (int i = 0; i < nodes.Count; ++i)
            {
                var task = nodes[i]?.TryCast<MeleeAttackTask>();
                if (task == null) continue;
                long actionGuid = task.MeleeAttack != null ? task.MeleeAttack.Guid.Value : 0L;
                if (actionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid)
                {
                    task.RootMotionStretchMode = MeleeAttackTaskBase.RootMotionStretchModes.None;
                    leapPatched++;
                }
                else if (actionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid)
                {
                    task.RootMotionStretchMode = MeleeAttackTaskBase.RootMotionStretchModes.None;
                    swipePatched++;
                }
            }

            DarakDualBossLog.Write("[ai-setup] disabled RootMotionStretchMode on head BT MeleeAttackTasks: leap=" +
                leapPatched + " swipe=" + swipePatched + " totalNodes=" + nodes.Count);
            return leapPatched;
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

            var headActionsArr = ToRefArray(headActions);
            var emptyConditions = new Il2CppStructArray<ConditionData>(0);
            var emptyActions = new Il2CppReferenceArray<ActionSelection>(0);

            if (groups[0].DebugParams != null)
            {
                groups[0].DebugParams.Mute = false;
                groups[0].DebugParams.Solo = false;
            }

            SetGroupField(groups, 0, "Conditions", emptyConditions.Pointer);
            SetGroupField(groups, 0, "Actions", headActionsArr.Pointer);

            for (int g = 1; g < groups.Length; ++g)
            {
                SetGroupField(groups, g, "Conditions", emptyConditions.Pointer);
                SetGroupField(groups, g, "Actions", emptyActions.Pointer);
            }

            GC.KeepAlive(headActionsArr);
            GC.KeepAlive(emptyConditions);
            GC.KeepAlive(emptyActions);
            GC.KeepAlive(groups);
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
            if (sp == null)
            {
                DarakDualBossLog.Warn("[ai-setup] ActionSelection.SelectionParams is null for " + spec.DebugName);
                return;
            }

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

        private static void SyncLeapPoisonPuddle(MeleeAttackData leapAction, bool enablePoisonPuddle)
        {
            var events = leapAction.TimelineData?.SpawnEntityEvents;
            if (events == null)
            {
                DarakDualBossLog.Warn("[ai-setup] leapAction TimelineData.SpawnEntityEvents is null; cannot sync poison puddle");
                return;
            }

            if (!enablePoisonPuddle)
            {
                int removed = 0;
                for (int i = events.Count - 1; i >= 0; --i)
                {
                    var existing = events[i];
                    long id = existing != null ? existing.entityToSpawn.Id.Value : 0L;
                    if (id == DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid ||
                        id == DarakDualBossPolicy.DarakHeadPoisonPuddleGuid)
                    {
                        events.RemoveAt(i);
                        removed++;
                    }
                }
                AppliedLeapAssets.Remove(leapAction.Pointer);
                if (removed > 0)
                    DarakDualBossLog.Write("[ai-setup] removed " + removed + " poison puddle event(s) from leapAttack (EnablePoisonPuddle=false)");
                return;
            }

            if (AppliedLeapAssets.Contains(leapAction.Pointer))
                return;

            // Remove any stale shipped-GUID puddle event before ensuring our private cloned puddle event.
            bool hasPrivateEvent = false;
            for (int i = events.Count - 1; i >= 0; --i)
            {
                var existing = events[i];
                long id = existing != null ? existing.entityToSpawn.Id.Value : 0L;
                if (id == DarakDualBossPolicy.DarakHeadPoisonPuddleGuid)
                {
                    events.RemoveAt(i);
                }
                else if (id == DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid)
                {
                    hasPrivateEvent = true;
                    existing.TerrainCheckHeight = new FPVector2
                    {
                        X = FP.FromRaw(DarakDualBossPolicy.LeapPoisonTerrainCheckMinYRaw),
                        Y = FP.FromRaw(DarakDualBossPolicy.LeapPoisonTerrainCheckMaxYRaw),
                    };
                }
            }

            if (!hasPrivateEvent)
            {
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
                    TerrainCheckHeight = new FPVector2
                    {
                        X = FP.FromRaw(DarakDualBossPolicy.LeapPoisonTerrainCheckMinYRaw),
                        Y = FP.FromRaw(DarakDualBossPolicy.LeapPoisonTerrainCheckMaxYRaw),
                    },
                    SpawnInSafePosition = false,
                    IgnoreTriggersForSafePosition = true,
                    entityToSpawn = new AssetRefEntityData
                    {
                        Id = new AssetGuid { Value = DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid },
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

                DarakDualBossLog.Write("[ai-setup] wired private poison puddle 0x" +
                    DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid.ToString("X16") +
                    " onto leapAttack (" + DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid + ")");
            }

            AppliedLeapAssets.Add(leapAction.Pointer);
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
            GC.KeepAlive(item);
            GC.KeepAlive(arr);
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
                GC.KeepAlive(items[i]);
            }
            GC.KeepAlive(arr);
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
            GC.KeepAlive(groups);
        }
    }
}
