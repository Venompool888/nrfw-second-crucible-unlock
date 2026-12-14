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
    /// Registers 7 private DynamicAssetDB clones and InstanceDataStorageSystem entries for the
    /// Darak Phase-2 severed head (npcDarakMutantHead) without mutating shipped QDB assets:
    ///   1. Clones darakMutantHeadMovementData -> PrivateHeadMovementDataGuid (330 deg/s turning, MaxPlanarSpeed = 0).
    ///   2. Clones darakMutantHeadData -> PrivateHeadEntityDataGuid (Cylinder collider + hurtbox + boss flags + fast MovementData).
    ///   3. Clones darakHeadPoisonPuddleData -> PrivateHeadPoisonPuddleGuid (continuous Plague DoT, 1.75m radius, polished VFX).
    ///   4. Clones spikedSludgeProjectileData -> PrivateHeadSludgeOrbGuid (100% textured linear plague spit orb, no untextured explosion/puddle).
    ///   5. Clones tentacleAoESmallData -> PrivateHeadEruptionRingGuid (100% textured 3.2m plague shockwave ring).
    ///   6. Clones darakAiControllerData -> SyntheticHeadControllerGuid (snappy turning, 5-pattern tactical moveset or 2-move classic).
    ///   7. Clones npcDarakMutantHead -> PrivateHeadNpcGuid wiring PrivateHeadEntityDataGuid + SyntheticHeadControllerGuid.
    ///   8. Registers all 7 assets into FrameVerified.DynamicAssetDB first (plus temporary fresh bridge clones on an in-flight
    ///      FramePredicted if needed) + registers EntityData/ViewData (including shipped tentaclePopupEntityData) in InstanceDataStorageSystem.
    ///   9. Compiles BehaviorTree (disabling RootMotionStretchMode on all MeleeAttackTasks and setting 1.12x SpeedScale on Double-Swipe Combo).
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
        private static int _lastExpandedKitEnabled = -1;
        private static int _errors;
        private static long _lastErrorTick;
        private static int _disabledLogged;
        private static long _lastOfflineSkipLogTick;
        private static int _leapPuddleInjected;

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
                Volatile.Write(ref _lastExpandedKitEnabled, -1);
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

        internal static ProjectileData ResolveHeadSludgeOrbData(Frame frame)
            => FindDynamicAsset<ProjectileData>(frame, DarakDualBossPolicy.PrivateHeadSludgeOrbGuid);

        internal static ContinuousAreaDamageData ResolveHeadEruptionRingData(Frame frame)
            => FindDynamicAsset<ContinuousAreaDamageData>(frame, DarakDualBossPolicy.PrivateHeadEruptionRingGuid);

        internal static EntityData ResolveTentaclePopupData(Frame frame)
        {
            var rm = frame?.Context?.ResourceManager;
            return FindShippedAsset<EntityData>(rm, DarakDualBossPolicy.TentaclePopupEntityDataGuid);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterContentInit(Frame __0)
        {
            DarakDualBossRuntime.ResetSession(__0);
            ResetSession();
            TryCleanLeapPoisonPuddleIfInjected(__0);
            if (!_enabled || __0 == null || _config == null || !_config.Enabled.Value) return;
            if (!EnsureReady(__0))
                DarakDualBossLog.Write("[ai-setup] OnInit reset complete; awaiting offline verified frame for private asset registration");
        }

        internal static void TryCleanLeapPoisonPuddleIfInjected(Frame frame)
        {
            if (Volatile.Read(ref _leapPuddleInjected) == 0 || frame == null) return;
            lock (Sync)
            {
                if (Volatile.Read(ref _leapPuddleInjected) == 0) return;
                try
                {
                    var rm = frame.Context?.ResourceManager;
                    var leapAction = FindShippedAsset<MeleeAttackData>(rm, DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid);
                    if (leapAction != null)
                        SyncLeapPoisonPuddle(leapAction, enablePoisonPuddle: false);
                    else
                        Volatile.Write(ref _leapPuddleInjected, 0);
                }
                catch (Exception e)
                {
                    DarakDualBossLog.Warn("[ai-setup] leap poison puddle cleanup warning: " + e.GetType().Name + ": " + e.Message);
                }
            }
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
            int wantExpandedKit = _config.EnableExpandedKit.Value ? 1 : 0;

            Frame verifiedFrame = ResolveVerifiedFrame(frame);
            if (_ready &&
                Volatile.Read(ref _activeStoragePtr) == storagePtr &&
                Volatile.Read(ref _lastPoisonPuddleEnabled) == wantPoisonPuddle &&
                Volatile.Read(ref _lastExpandedKitEnabled) == wantExpandedKit &&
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
                    Volatile.Read(ref _lastExpandedKitEnabled) == wantExpandedKit &&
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

                    RegisterAllAssetsLocked(frame, verifiedFrame, storage, owned, wantPoisonPuddle != 0, wantExpandedKit != 0);

                    if (!HasAllPrivateAssets(verifiedFrame) || !HasAllPrivateAssets(frame))
                        throw new InvalidOperationException("DynamicAssetDB post-registration verification failed.");

                    Volatile.Write(ref _activeStoragePtr, storagePtr);
                    Volatile.Write(ref _lastPoisonPuddleEnabled, wantPoisonPuddle);
                    Volatile.Write(ref _lastExpandedKitEnabled, wantExpandedKit);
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
            DarakDualBossLog.Write("[ai-setup] skipped EnsureReady: session is not confirmed offline (Frame.Game.IsOffline != true; frame=" +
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
            bool enablePoisonPuddle,
            bool enableExpandedKit)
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

            // Register all 7 canonical private assets on FrameVerified FIRST so every subsequent
            // FramePredicted.CopyFrom(FrameVerified) preserves them instead of wiping DynamicAssetDB.
            bool verifiedChanged = false;

            // 1. Private cloned MovementData (330 deg/s turning, MaxPlanarSpeed = 0 preserved).
            var headMovement = FindDynamicAsset<MovementData>(verifiedFrame, DarakDualBossPolicy.PrivateHeadMovementDataGuid);
            if (headMovement == null)
            {
                headMovement = BuildHeadMovementDataClone(rm, serializer);
                RegisterDynamicAsset(verifiedFrame, owned, headMovement, DarakDualBossPolicy.PrivateHeadMovementDataGuid, DarakDualBossPolicy.PrivateHeadMovementDataPath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadMovementDataGuid] = headMovement;
            }

            // 2. Private cloned NpcEntityData for npcDarakMutantHead:
            //    Shipped darakMutantHeadData has DamageReceiversConfigs=[], PhysicsColliderType.None,
            //    Immovable=true, IsBoss=false, CullingBoundsExtents=(0,0,0), broken CharCtrlData, and 180 deg/s MovementData.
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

            // 3. Private cloned ContinuousAreaDamageData for darakHeadPoisonPuddleData (zero mutation of shipped asset).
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

            // 4. Private cloned ProjectileData for plague sludge spit volley (20/20 textured, ExplodeOnHit=None).
            var headSludgeOrb = FindDynamicAsset<ProjectileData>(verifiedFrame, DarakDualBossPolicy.PrivateHeadSludgeOrbGuid);
            if (headSludgeOrb == null)
            {
                headSludgeOrb = BuildHeadSludgeOrbClone(rm, serializer);
                RegisterDynamicAsset(verifiedFrame, owned, headSludgeOrb, DarakDualBossPolicy.PrivateHeadSludgeOrbGuid, DarakDualBossPolicy.PrivateHeadSludgeOrbPath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadSludgeOrbGuid] = headSludgeOrb;
            }

            // 5. Private cloned ContinuousAreaDamageData for sludge-flesh eruption shockwave ring (14/14 textured, 3.2m).
            var headEruptionRing = FindDynamicAsset<ContinuousAreaDamageData>(verifiedFrame, DarakDualBossPolicy.PrivateHeadEruptionRingGuid);
            if (headEruptionRing == null)
            {
                headEruptionRing = BuildHeadEruptionRingClone(rm, serializer);
                RegisterDynamicAsset(verifiedFrame, owned, headEruptionRing, DarakDualBossPolicy.PrivateHeadEruptionRingGuid, DarakDualBossPolicy.PrivateHeadEruptionRingPath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.PrivateHeadEruptionRingGuid] = headEruptionRing;
            }

            // 6. Private cloned GenericBossAiControllerData configured with 5-pattern tactical moveset (or 2-move classic).
            var headAi = FindDynamicAsset<GenericBossAiControllerData>(verifiedFrame, DarakDualBossPolicy.SyntheticHeadControllerGuid);
            if (headAi == null)
            {
                headAi = BuildHeadControllerClone(rm, serializer, enableExpandedKit);
                RegisterDynamicAsset(verifiedFrame, owned, headAi, DarakDualBossPolicy.SyntheticHeadControllerGuid, DarakDualBossPolicy.SyntheticHeadControllerPath);
                verifiedChanged = true;
            }
            else
            {
                owned.Assets[DarakDualBossPolicy.SyntheticHeadControllerGuid] = headAi;
            }

            // 7. Private cloned NpcGenericData wiring PrivateHeadEntityDataGuid + SyntheticHeadControllerGuid.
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

            // 8. Register canonical asset graph, BehaviorTree, RuntimeNpcAttachments, and all hazard/projectile EntityData + ViewData in InstanceDataStorageSystem.
            RegisterHeadNpcGraphInStorage(verifiedFrame, rm, storage, owned, headNpc, headEntity, headAi, headPuddle, headSludgeOrb, headEruptionRing);

            // 9. Bridge fresh independent clones into an in-flight FramePredicted if needed.
            int predictedBridged = 0;
            if (activeFrame.Pointer != verifiedFrame.Pointer)
            {
                if (FindDynamicAsset<MovementData>(activeFrame, DarakDualBossPolicy.PrivateHeadMovementDataGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadMovementDataClone(rm, serializer),
                        DarakDualBossPolicy.PrivateHeadMovementDataGuid, DarakDualBossPolicy.PrivateHeadMovementDataPath);
                    predictedBridged++;
                }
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
                if (FindDynamicAsset<ProjectileData>(activeFrame, DarakDualBossPolicy.PrivateHeadSludgeOrbGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadSludgeOrbClone(rm, serializer),
                        DarakDualBossPolicy.PrivateHeadSludgeOrbGuid, DarakDualBossPolicy.PrivateHeadSludgeOrbPath);
                    predictedBridged++;
                }
                if (FindDynamicAsset<ContinuousAreaDamageData>(activeFrame, DarakDualBossPolicy.PrivateHeadEruptionRingGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadEruptionRingClone(rm, serializer),
                        DarakDualBossPolicy.PrivateHeadEruptionRingGuid, DarakDualBossPolicy.PrivateHeadEruptionRingPath);
                    predictedBridged++;
                }
                if (FindDynamicAsset<GenericBossAiControllerData>(activeFrame, DarakDualBossPolicy.SyntheticHeadControllerGuid) == null)
                {
                    RegisterPredictedBridgeAsset(activeFrame, BuildHeadControllerClone(rm, serializer, enableExpandedKit),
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

            // 10. Wire or cleanly remove PrivateHeadPoisonPuddleGuid on leapAttack according to EnablePoisonPuddle.
            SyncLeapPoisonPuddle(leapAction, enablePoisonPuddle);

            if (verifiedChanged || predictedBridged > 0)
            {
                DarakDualBossLog.Milestone("[ai-setup] READY verifiedFrame=" + verifiedFrame.Number +
                    " (isVerified=" + verifiedFrame.IsVerified + ", predictedBridged=" + predictedBridged + ")" +
                    "; privateNpc=0x" + DarakDualBossPolicy.PrivateHeadNpcGuid.ToString("X16") +
                    "; entityData=0x" + DarakDualBossPolicy.PrivateHeadEntityDataGuid.ToString("X16") +
                    "; movementData=0x" + DarakDualBossPolicy.PrivateHeadMovementDataGuid.ToString("X16") +
                    "; controller=0x" + DarakDualBossPolicy.SyntheticHeadControllerGuid.ToString("X16") +
                    "; poisonPuddle=0x" + DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid.ToString("X16") +
                    " (enabled=" + enablePoisonPuddle + ")" +
                    "; sludgeOrb=0x" + DarakDualBossPolicy.PrivateHeadSludgeOrbGuid.ToString("X16") +
                    "; eruptionRing=0x" + DarakDualBossPolicy.PrivateHeadEruptionRingGuid.ToString("X16") +
                    "; expandedKit=" + enableExpandedKit +
                    "; swipe=" + swipeAction.Guid.Value);
            }
        }

        private static MovementData BuildHeadMovementDataClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var shippedMovement = FindShippedAsset<MovementData>(rm, DarakDualBossPolicy.DarakMutantHeadMovementDataGuid)
                ?? throw new InvalidOperationException("Missing shipped darakMutantHeadMovementData.");
            var movement = DeepCloneAsset<MovementData>(serializer, shippedMovement, "darakMutantHeadMovementData");
            movement.RotationChangeSpeed = FP.FromRaw(DarakDualBossPolicy.HeadRotationChangeSpeedRaw); // 330 deg/s
            movement.MaxPlanarSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMaxPlanarSpeedRaw);           // 0 m/s (zero skating)
            return movement;
        }

        private static NpcEntityData BuildHeadEntityDataClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var shippedHeadEntity = FindShippedAsset<NpcEntityData>(rm, DarakDualBossPolicy.DarakMutantHeadEntityDataGuid)
                ?? throw new InvalidOperationException("Missing shipped darakMutantHeadData.");
            var shippedMutantEntity = FindShippedAsset<NpcEntityData>(rm, DarakDualBossPolicy.DarakMutantEntityDataGuid)
                ?? throw new InvalidOperationException("Missing shipped darakMutantData donor.");

            var headEntity = DeepCloneAsset<NpcEntityData>(serializer, shippedHeadEntity, "darakMutantHeadData");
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

        private static ProjectileData BuildHeadSludgeOrbClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var shippedOrb = FindShippedAsset<ProjectileData>(rm, DarakDualBossPolicy.SpikedSludgeProjectileDataGuid)
                ?? throw new InvalidOperationException("Missing shipped spikedSludgeProjectileData.");
            var orb = DeepCloneAsset<ProjectileData>(serializer, shippedOrb, "spikedSludgeProjectileData");
            ConfigureHeadSludgeOrb(orb);
            return orb;
        }

        private static ContinuousAreaDamageData BuildHeadEruptionRingClone(IResourceManager rm, IAssetSerializer serializer)
        {
            var shippedRing = FindShippedAsset<ContinuousAreaDamageData>(rm, DarakDualBossPolicy.TentacleAoeSmallDataGuid)
                ?? throw new InvalidOperationException("Missing shipped tentacleAoESmallData.");
            var ring = DeepCloneAsset<ContinuousAreaDamageData>(serializer, shippedRing, "tentacleAoESmallData");
            ConfigureHeadEruptionRing(ring);
            return ring;
        }

        private static GenericBossAiControllerData BuildHeadControllerClone(
            IResourceManager rm,
            IAssetSerializer serializer,
            bool enableExpandedKit)
        {
            var donor = FindShippedAsset<GenericBossAiControllerData>(rm, DarakDualBossPolicy.TemplateBossControllerGuid)
                ?? throw new InvalidOperationException("Missing donor darakAiControllerData.");
            byte[] bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, donor);
            var headAi = CloneBossController(serializer, bytes, donor.Pointer);
            var activeMoves = DarakDualBossPolicy.GetActiveHeadMoves(enableExpandedKit);

            var scratchPool = CollectScratchActions(CloneBossController(serializer, bytes, donor.Pointer));
            int extraClones = 0;
            while (scratchPool.Count < activeMoves.Length && extraClones < 4)
            {
                scratchPool.AddRange(CollectScratchActions(CloneBossController(serializer, bytes, donor.Pointer)));
                extraClones++;
            }
            if (scratchPool.Count < activeMoves.Length)
                throw new InvalidOperationException("Insufficient ActionSelection templates in donor controller.");

            ConfigureHeadLocomotionAndPerception(headAi, enableExpandedKit);
            RebuildHeadActionList(headAi, scratchPool, activeMoves);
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
            headEntity.MovementData = new AssetRefMovementData(
                new AssetGuid { Value = DarakDualBossPolicy.PrivateHeadMovementDataGuid });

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

        private static void ConfigureHeadSludgeOrb(ProjectileData orb)
        {
            // Block untextured plagueBearFastProjectileExplosionView and puddle spam on multi-orb volleys.
            orb.ExplodeOnHit = ProjectileData.ExplodeOnHitFlags.None;
            orb.ExplodeOnExpiration = false;
            orb.OnStopInstantiation = default;
            orb.Mode = ProjectileMode.Linear;
            orb.Speed = FP.FromRaw(DarakDualBossPolicy.HeadSludgeOrbSpeedRaw);
            orb.Gravity = FP.FromRaw(DarakDualBossPolicy.HeadSludgeOrbGravityRaw);
            orb.Lifetime = FP.FromRaw(DarakDualBossPolicy.HeadSludgeOrbLifetimeRaw);
            orb.ViewData = new AssetRefEntityViewData
            {
                Id = new AssetGuid { Value = DarakDualBossPolicy.SpikedSludgeProjectileViewDataGuid },
            };

            var strikes = orb.StrikeDamageData;
            if (strikes != null && strikes.Length > 0)
            {
                for (int i = 0; i < strikes.Length; ++i)
                {
                    var s = strikes[i];
                    s.DamageSchool = DamageSchool.Plague;
                    strikes[i] = s;
                }
            }
        }

        private static void ConfigureHeadEruptionRing(ContinuousAreaDamageData ring)
        {
            ring.AnticipationDuration = FP.FromRaw(DarakDualBossPolicy.HeadEruptionAnticipationRaw);
            ring.ActiveDuration = FP.FromRaw(DarakDualBossPolicy.HeadEruptionActiveRaw);
            ring.ApplyDamageOnce = true;
            ring.DamageRadius = FP.FromRaw(DarakDualBossPolicy.HeadEruptionDamageRadiusRaw);
            ring.DisableFriendlyFire = true;
            ring.ViewData = new AssetRefEntityViewData
            {
                Id = new AssetGuid { Value = DarakDualBossPolicy.TentacleAoeSmallViewDataGuid },
            };
            var strike = ring.StrikeData;
            strike.DamageSchool = DamageSchool.Plague;
            ring.StrikeData = strike;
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
            ContinuousAreaDamageData headPuddle,
            ProjectileData headSludgeOrb,
            ContinuousAreaDamageData headEruptionRing)
        {
            long npcGuid = headNpc.Guid.Value;
            long aiGuid = headAi.Guid.Value;
            long entityDataGuid = headEntity.Guid.Value;
            long puddleGuid = headPuddle.Guid.Value;
            long orbGuid = headSludgeOrb.Guid.Value;
            long ringGuid = headEruptionRing.Guid.Value;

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

            // Register private poison puddle EntityData + ViewData and verify Resolve readback.
            RegisterEntityAndViewInStorage(frame, rm, storage, puddleGuid, headPuddle, headPuddle.ViewData.Id.Value, "PrivateHeadPoisonPuddleGuid");

            // Register private sludge spit orb EntityData + ViewData (2932509416740954746L) and verify Resolve readback.
            RegisterEntityAndViewInStorage(frame, rm, storage, orbGuid, headSludgeOrb, DarakDualBossPolicy.SpikedSludgeProjectileViewDataGuid, "PrivateHeadSludgeOrbGuid");

            // Register private eruption ring EntityData + ViewData (4236665518916754509L) and verify Resolve readback.
            RegisterEntityAndViewInStorage(frame, rm, storage, ringGuid, headEruptionRing, DarakDualBossPolicy.TentacleAoeSmallViewDataGuid, "PrivateHeadEruptionRingGuid");

            // Ensure shipped tentaclePopupEntityData (1999764700697118155L) + ViewData (2065042340752511473L) are registered for enraged ground-spike ambush.
            var popupData = FindShippedAsset<EntityData>(rm, DarakDualBossPolicy.TentaclePopupEntityDataGuid)
                ?? throw new InvalidOperationException("Missing shipped tentaclePopupEntityData.");
            RegisterEntityAndViewInStorage(frame, rm, storage, DarakDualBossPolicy.TentaclePopupEntityDataGuid, popupData, DarakDualBossPolicy.TentaclePopupViewDataGuid, "TentaclePopupEntityDataGuid");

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
                int leapPatched = ConfigureCompiledHeadBehaviorTree(tree);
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

        private static void RegisterEntityAndViewInStorage(
            Frame frame,
            IResourceManager rm,
            InstanceDataStorageSystem storage,
            long entityGuid,
            EntityData entityData,
            long viewGuid,
            string label)
        {
            EnsureInStorage(entityGuid, entityData, LookupEntityData, x => storage.Add(x), storage);
            var resolved = storage.Resolve(new EntityDataId { InternalId = entityGuid }).Get(frame);
            if (resolved == null || resolved.Pointer != entityData.Pointer)
                throw new InvalidOperationException("Native Resolve readback mismatch for " + label + ".");

            if (viewGuid == 0L)
                throw new InvalidOperationException(label + " has empty ViewData GUID.");
            var viewData = FindAnyAsset<EntityViewData>(frame, rm, viewGuid)
                ?? throw new InvalidOperationException("Missing shipped EntityViewData for " + label + ": " + viewGuid);
            EnsureInStorage(viewGuid, viewData, LookupView, x => storage.Add(x), storage);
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

        private static void ConfigureHeadLocomotionAndPerception(GenericBossAiControllerData headAi, bool enableExpandedKit)
        {
            headAi.EnableLod = false;
            headAi.AffixMoveset = default;
            headAi.TargetPredictionLookaheadTime = FP.FromRaw(DarakDualBossPolicy.HeadTargetPredictionLookaheadRaw);

            if (headAi.RangedRetaliationConfig != null)
            {
                headAi.RangedRetaliationConfig.Enabled = enableExpandedKit;
                if (enableExpandedKit)
                {
                    headAi.RangedRetaliationConfig.MinRangedHits = DarakDualBossPolicy.HeadRangedRetaliationMinHits;
                    headAi.RangedRetaliationConfig.MaxDistance = FP.FromRaw(DarakDualBossPolicy.HeadRangedRetaliationMaxDistRaw);
                    headAi.RangedRetaliationConfig.RaycastCheck = false;
                }
            }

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
                // Clear donor humanoid Darak AggroAction so npcDarakMutantHead never stalls on an incompatible clip.
                headAi.CombatConfig.AggroAction = default;
                headAi.CombatConfig.FirstCombatActionDelay = default;
                headAi.CombatConfig.MainCombatSpeed = FP.FromRaw(DarakDualBossPolicy.HeadMainCombatSpeedRaw);
                headAi.CombatConfig.AcceptanceDist = FP.FromRaw(DarakDualBossPolicy.HeadAcceptanceDistRaw);
                headAi.CombatConfig.OrientBypassAngle = FP.FromRaw(DarakDualBossPolicy.HeadOrientBypassAngleRaw);
                headAi.CombatConfig.OrientAcceptanceAngle = FP.FromRaw(DarakDualBossPolicy.HeadOrientAcceptanceAngleRaw);
                // NEVER set OrientAnglesMulByDist to null: Quantum.OrientToTask.GetAngleMultiplier dereferences it
                // without a null check and triggers a 60Hz NullReferenceException watchdog crash on every OrientToTask.OnEnter!
                // Use a valid constant-1.0 BalanceCurve (inherits FPCurve) so orient thresholds stay exact at all distances.
                var flatOrientCurve = BalanceCurve.CreateSingleValueCurve(FP._1);
                if (flatOrientCurve != null)
                    headAi.CombatConfig.OrientAnglesMulByDist = flatOrientCurve;
                headAi.CombatConfig.ForceOrientToVelocity = false;
                headAi.CombatConfig.AllowActionBasedTurns = false;
                if (headAi.CombatConfig.StrafeConfig != null)
                    headAi.CombatConfig.StrafeConfig.EnableStrafe = false;
                if (headAi.CombatConfig.ChaseConfig != null)
                    headAi.CombatConfig.ChaseConfig.EnableChase = false;
            }
        }

        private static int ConfigureCompiledHeadBehaviorTree(Tree tree)
        {
            var nodes = tree?.m_nodes;
            if (nodes == null) return 0;

            int leapPatched = 0;
            int swipePatched = 0;
            int comboSpeedPatched = 0;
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

                    // Double-Swipe Combo runs inside an ActionComboSequence whose first child is handSwipe;
                    // set native ActionTask.SpeedScale = 1.12x so close combos feel fast and punish single-roll counterattacks.
                    var seq = task.Parent?.TryCast<ActionComboSequence>();
                    if (seq != null && seq.Children != null && seq.Children.Count > 0)
                    {
                        var first = seq.Children[0]?.TryCast<MeleeAttackTask>();
                        if (first?.MeleeAttack != null &&
                            first.MeleeAttack.Guid.Value == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid)
                        {
                            task.SpeedScale = FP.FromRaw(DarakDualBossPolicy.DoubleSwipeSpeedScaleRaw);
                            comboSpeedPatched++;
                        }
                    }
                }
            }

            DarakDualBossLog.Write("[ai-setup] configured compiled head BT MeleeAttackTasks: leap=" +
                leapPatched + " swipe=" + swipePatched + " doubleSwipeSpeedBoosted=" + comboSpeedPatched + " totalNodes=" + nodes.Count);
            return leapPatched;
        }

        private static void RebuildHeadActionList(
            GenericBossAiControllerData headAi,
            List<ActionSelection> scratchPool,
            HeadMoveSpec[] moves)
        {
            var actionList = headAi.ActionList
                ?? throw new InvalidOperationException("Cloned controller has null ActionList.");
            actionList.Conditions = new Il2CppStructArray<ConditionData>(0);

            var groups = actionList.ActionGroups;
            if (groups == null || groups.Length == 0)
                throw new InvalidOperationException("Cloned controller has no ActionGroups.");

            var headActions = new ActionSelection[moves.Length];
            for (int i = 0; i < moves.Length; ++i)
            {
                var template = scratchPool[i];
                ConfigureActionSelection(template, moves[i]);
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

            if (spec.HasCombo)
            {
                var follow = (selection.ComboParams != null && selection.ComboParams.Length > 0 && selection.ComboParams[0] != null)
                    ? selection.ComboParams[0]
                    : new ComboParams();
                follow.Action = new AssetRefCommonActionData { Id = new AssetGuid { Value = spec.ComboActionGuid } };
                follow.Probability = FP.FromRaw(spec.ComboProbabilityRaw);
                follow.IgnoreTarget = false;
                follow.Skippable = false;
                follow.Timeout = spec.ComboTimeoutRaw > 0L
                    ? (NullableFP)FP.FromRaw(spec.ComboTimeoutRaw)
                    : default;
                follow.Conditions = MakeConditions(
                    Cond(DarakDualBossPolicy.CondDistance, DarakDualBossPolicy.CmpLessOrEqual, 0L, spec.ComboMaxDistanceRaw));
                selection.ComboParams = BuildComboArray(follow);
            }
            else
            {
                selection.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            }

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

            var angleCond = Cond(DarakDualBossPolicy.CondAngle, DarakDualBossPolicy.CmpAngle, spec.MaxAngleDegRaw, 0L);
            var distCond = spec.MinDistanceRaw > 0L
                ? Cond(DarakDualBossPolicy.CondDistance, DarakDualBossPolicy.CmpInRange, spec.MinDistanceRaw, spec.MaxDistanceRaw)
                : Cond(DarakDualBossPolicy.CondDistance, DarakDualBossPolicy.CmpLessOrEqual, 0L, spec.MaxDistanceRaw);

            if (spec.HasExtraCondition)
            {
                var extraCond = Cond(
                    spec.ExtraConditionType,
                    spec.ExtraConditionPackedBits,
                    spec.ExtraConditionFp0Raw,
                    spec.ExtraConditionFp1Raw);
                sp.Conditions = MakeConditions(angleCond, distCond, extraCond);
            }
            else
            {
                sp.Conditions = MakeConditions(angleCond, distCond);
            }

            if (sp.Cooldown != null)
            {
                sp.Cooldown.Flags = (CooldownFlags)spec.CooldownFlagsInt;
                sp.Cooldown.ReceiveChannels = CooldownChannel.None;
                sp.Cooldown.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
                sp.Cooldown.BaseCooldown = new VariableCooldown
                {
                    BaseValue = FP.FromRaw(spec.CooldownRaw),
                    VariationFrac = FP.FromRaw(DarakDualBossPolicy.HeadCooldownVariationFracRaw),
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
                Volatile.Write(ref _leapPuddleInjected, 0);
                if (removed > 0)
                    DarakDualBossLog.Write("[ai-setup] removed " + removed + " poison puddle event(s) from leapAttack (EnablePoisonPuddle=false)");
                return;
            }

            if (AppliedLeapAssets.Contains(leapAction.Pointer))
            {
                Volatile.Write(ref _leapPuddleInjected, 1);
                return;
            }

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
            Volatile.Write(ref _leapPuddleInjected, 1);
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

        private static Il2CppReferenceArray<ComboParams> BuildComboArray(params ComboParams[] items)
        {
            var arr = new Il2CppReferenceArray<ComboParams>(items.Length);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(arr.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("ComboParams reference array ABI is incompatible.");
            for (int i = 0; i < items.Length; ++i)
            {
                if (items[i] == null) throw new InvalidOperationException("Null ComboParams.");
                var target = IntPtr.Add(arr.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(arr.Pointer, target, items[i].Pointer);
                GC.KeepAlive(items[i]);
            }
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
