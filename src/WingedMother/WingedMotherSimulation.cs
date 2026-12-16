using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;
using MelonLoader.NativeUtils;
using Nrfw;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Simulation-thread controller for The Winged Mother boss encounter (T-175):
    /// - Lifecycle state machine, grounded spawn, single-settlement reward, exhaustive cleanup (incl. Pawn controllers)
    /// - Abdominal egg-laying detach spawn (ActionData.UpdateMinionSpawns postfix)
    /// - Scream ceiling-drop summon override (SpiderBatBossScreamAttackData.Spawn prefix)
    /// - PairedAction (PincerGrab) director resolution for accurate telemetry & hit/miss audio
    /// - Save-file isolation (GameSaveData.StoreEntitySaveData prefix + RecentEventsLog.Add x64 NativeHook)
    /// - Strict two-way Necromancy isolation (never touches RaisedMinionComponent entities; purges private CorpseMarkers)
    /// </summary>
    internal static class WingedMotherSimulation
    {
        private const double BossCorpseDespawnDelaySec = 5.0;
        private const double ParasiteCorpseDespawnDelaySec = 3.5;
        private const float PincerGrabMissTimeOffsetSec = 1.26666f;
        private const double NativeEggLayBaseCooldownSec = 25.0;
        private const double TunedScreamBaseCooldownSec = WingedMotherCatalog.ScreamTunedCooldownSec;

        private static readonly object Sync = new();
        private static readonly WingedMotherEncounterStateMachine StateMachine = new();
        private static readonly EggLayTracker EggTracker = new();
        private static readonly ScreamTracker ScreamSpawnTracker = new();
        private static readonly ScreamInterruptTracker ScreamInterrupt = new();

        // TrackedParasites maps entityRaw -> spawnFrame (predicted + verified spawns, pruned on Quantum rollback).
        private static readonly Dictionary<ulong, int> TrackedParasites = new();
        // TrackedEphemeralControllers maps controllerRaw -> (ownerPawnRaw, spawnFrame) for save-guarding Boss/Parasite controllers.
        private static readonly Dictionary<ulong, (ulong OwnerPawnRaw, int SpawnFrame)> TrackedEphemeralControllers = new();
        // VerifiedLiveParasites is strictly updated on verified frames only (zero rollback phantom PARASITE_DIED).
        private static readonly HashSet<ulong> VerifiedLiveParasites = new();
        private static readonly Dictionary<ulong, double> DeadParasiteCorpseDespawnSec = new();
        private static readonly List<ulong> ScratchIds = new(16);
        private static readonly List<ulong> PruneScratch = new(16);

        // Per-encounter diagnostics & telemetry (verified frames only).
        private static readonly Dictionary<long, int> ObservedMoveCounts = new();
        private static readonly HashSet<ulong> ObservedFrenzyProjectiles = new();
        private static readonly Dictionary<int, int> ScreamSpawnsByCastId = new();
        private static readonly FrenzyBoulderScatterPolicy FrenzyScatter = new();
        private static int _activeFrenzyCastId = -1;
        private static long _activeFrenzyActionGuid;
        private static int _activeFrenzyProjectileCount;

        private static readonly WingedMotherCircuitBreaker SimBreaker = new("simulation", maxErrors: 5);
        private static readonly WingedMotherCircuitBreaker SummonBreaker = new("summon", maxErrors: 5);
        private static readonly WingedMotherCircuitBreaker ProjectileBreaker = new("frenzy_projectile", maxErrors: 5);

        private static Il2CppSystem.Collections.Generic.List<EntityRef> _entityScanBuffer;

        // I1-MEDIUM-1: Epoch counter incremented in ResetSession() (possibly Unity main thread) and drained exclusively on the sim thread
        // so ScratchIds, ObservedFrenzyProjectiles, _lastCheckedLayer1*/_lastCheckedDummyAsset, and _entityScanBuffer are never mutated cross-thread.
        private static int _simScratchResetEpoch;
        private static int _appliedScratchResetEpoch;

        private static volatile int _pendingStartOrRetry;
        private static volatile int _pendingAbort;
        private static bool _hooksInstalled;

        // R10-CRITICAL-1: Direct NativeHook on RecentEventsLog.Add(Frame, RealmEventData) (21-byte native struct passed by pointer in RDX;
        // Il2CppInterop truncates managed RealmEventData to 2 bytes, so HarmonyX would corrupt the x64 calling convention).
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate void RecentEventsLogAddNative(IntPtr frame, byte* data, IntPtr methodInfo);

        private static unsafe readonly RecentEventsLogAddNative RecentEventsLogAddDetour = DetourRecentEventsLogAdd;
        private static NativeHook<RecentEventsLogAddNative> _recentEventsLogAddHook;
        private const int ExpectedNativeRealmEventDataSize = 21;
        private const int ExpectedRealmEventDataGuidOffset = 5; // Data (1) + Boss/KillerEnemy/Enemy (4)

        // Tracked encounter entities (0 = none).
        private static long _activeBossRaw;
        private static long _lingeringBossCorpseRaw;
        private static double _lingeringBossCorpseDespawnAtSec = -1.0;
        private static double _lingeringBossDeathStartSimSec = -1.0;
        private static int _lingeringBossDeathCastId = -1;
        private static bool _lingeringBossCorpseOwnedByScene;
        private static volatile int _ownershipMode;
        private static volatile bool _sceneBattlePending;
        private static volatile int _pendingSceneResetCleanup;
        private static string _sceneEncounterId = "";
        private static string _scenePresetKey = "";
        private static bool _bossDiedInCombat;
        private static long _lastLoggedActionGuid;
        private static int _lastLoggedCastId = -1;
        private static float _lastKnownActionTimeSec;
        private static int _lastObservedLiveParasiteCount;
        private static int _lastVerifiedFrame = -1;
        private static int _saveBlockLogCount;
        private static int _diaryBlockLogCount;
        private static int _pendingCorpseMarkerPurgeTicks;
        private static int _lastScreamSkipLoggedCastId = -1;
        private static int _lastEggSkipLoggedCastId = -1;
        private static int _lastScatterLoggedCastId = -1;
        private static bool _forceParasiteDiscoveryScan;
        private static double _lastEggCastSimTimeSec = -1.0;
        private static double _lastEggCastSincePrevSec = -1.0;
        private static double _lastScreamCastSimTimeSec = -1.0;
        private static double _lastScreamCastSincePrevSec = -1.0;

        // PincerGrab verified state telemetry & P18-LOW-2 / P21-A-LOW-1 Layer-1 dummy cache.
        private static int _activePincerCastId = -1;
        private static long _activePincerActionGuid;
        private static bool _activePincerHitLogged;
        private static bool _activePincerMissLogged;
        private static long _lastCheckedLayer1Guid;
        private static long _lastCheckedLayer1StoragePtr;
        private static PairedActionDummyActionData _lastCheckedDummyAsset;

        // Deterministic per-(encounterId, castId) egg-lay detach origin cache (LOW-3 rollback safety).
        private static int _cachedEggOriginEncounterId = -1;
        private static int _cachedEggOriginCastId = -1;
        private static FPVector3 _cachedEggOriginPos;
        private static string _cachedEggOriginSource = "";

        // Cross-thread snapshots for HUD & Audio presentation (guarded by Sync).
        private static ulong _hudBossRaw;
        private static float _hudHpRatio = 1.0f;
        private static bool _hudActive;
        private static int _hudEncounterId;

        private static ulong _actBossRaw;
        private static long _actActionGuid;
        private static int _actCastId = -1;
        private static float _actTimeSec;
        private static bool _actBossAlive;
        private static int _actEncounterId;
        private static bool _actIsPairedMiss;

        // Abdomen spawnLocation2 world position published from Unity main thread by WingedMotherViews.
        private static ulong _abdomenBossRaw;
        private static float _abdomenX;
        private static float _abdomenY;
        private static float _abdomenZ;
        private static bool _abdomenValid;
        private static long _abdomenUpdatedTick;

        // Non-generic Quantum component indices (resolved once per session via ComponentTypeId).
        private static bool _indicesResolved;
        private static int _transformIdx = -1;
        private static int _healthIdx = -1;
        private static int _actionIdx = -1;
        private static int _minionIdx = -1;
        private static int _projectileIdx = -1;
        private static int _useNavIdx = -1;
        private static int _raisedMinionIdx = -1;
        private static int _pawnIdx = -1;
        private static int _aiControllerIdx = -1;
        private static int _levelIdx = -1;
        private static int _attrIdx = -1;
        private static int _statsIdx = -1;
        private static int _affixIdx = -1;
        private static int _movementIdx = -1;
        private static int _heroIdx = -1;
        private static int _entityIdx = -1;
        private static int _corpseMarkerIdx = -1;
        private static int _healthAmountOffset = -1;
        private static int _healthMaxAmountOffset = -1;
        private static bool _healthOffsetsValid;
        private static int _movementKnockdownOffset = -1;
        private static bool _movementKnockdownOffsetValid;

        internal static void InstallHooks(HarmonyLib.Harmony owner)
        {
            if (_hooksInstalled) return;

            WingedMotherLog.Patch(
                owner,
                typeof(SystemSetup),
                "CreateSystems",
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                typeof(WingedMotherSimulation),
                postfix: nameof(AfterCreateSystems),
                expectedReturnType: typeof(Il2CppReferenceArray<SystemBase>));

            WingedMotherLog.Patch(
                owner,
                typeof(EndOfFrameSystem),
                "Update",
                new[] { typeof(Frame) },
                typeof(WingedMotherSimulation),
                postfix: nameof(AfterEndOfFrame),
                expectedReturnType: typeof(void));

            WingedMotherLog.Patch(
                owner,
                typeof(ActionData),
                "UpdateMinionSpawns",
                new[] { typeof(Frame), typeof(EntityRef), typeof(FP), typeof(FP) },
                typeof(WingedMotherSimulation),
                postfix: nameof(AfterUpdateMinionSpawns),
                expectedReturnType: typeof(void));

            WingedMotherLog.Patch(
                owner,
                typeof(SpiderBatBossScreamAttackData),
                "Spawn",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(WingedMotherSimulation),
                prefix: nameof(BeforeScreamSpawn),
                expectedReturnType: typeof(bool));

            WingedMotherLog.Patch(
                owner,
                typeof(PhaseTransitioningProjectileAttackData),
                "LaunchProjectile",
                new[] { typeof(Frame), typeof(EntityRef), typeof(FPVector3), typeof(PredictedSpawnId) },
                typeof(WingedMotherSimulation),
                prefix: nameof(BeforeLaunchFrenzyProjectile),
                expectedReturnType: typeof(void));

            WingedMotherLog.Patch(
                owner,
                typeof(GameSaveData),
                "StoreEntitySaveData",
                new[] { typeof(Frame), typeof(EntityRef), typeof(AssetGuid) },
                typeof(WingedMotherSimulation),
                prefix: nameof(BeforeStoreEntitySaveData),
                expectedReturnType: typeof(void));

            // P24-E-MEDIUM-1 / D-MEDIUM-1 / R10-CRITICAL-1: Direct NativeHook suppressing Realm Diary persistence of private 0xC00054313735xxxx NpcData GUIDs.
            InstallRecentEventsLogNativeHook();

            _hooksInstalled = true;
            WingedMotherLog.Info("[simulation] installed 6 Harmony hooks + 1 NativeHook (CreateSystems, EndOfFrame, UpdateMinionSpawns, ScreamSpawn, LaunchFrenzyProjectile, StoreEntitySaveData, Native:RecentEventsLog.Add)");
        }

        internal static void UninstallNativeHooks()
        {
            var hook = Volatile.Read(ref _recentEventsLogAddHook);
            if (hook != null)
            {
                try
                {
                    hook.Detach();
                }
                catch (Exception ex)
                {
                    WingedMotherLog.Warn("[simulation] RecentEventsLog.Add NativeHook detach failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                Volatile.Write(ref _recentEventsLogAddHook, null);
            }
            _hooksInstalled = false;
        }

        private static unsafe void InstallRecentEventsLogNativeHook()
        {
            if (Volatile.Read(ref _recentEventsLogAddHook) != null)
                return;

            if (IntPtr.Size != 8)
                throw new InvalidOperationException("RecentEventsLog.Add NativeHook requires Windows x64.");

            RuntimeHelpers.RunClassConstructor(typeof(RecentEventsLog).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(RealmEventData).TypeHandle);

            IntPtr eventClass = Il2CppClassPointerStore<RealmEventData>.NativeClassPtr;
            uint align = 0;
            int nativeSize = eventClass != IntPtr.Zero ? IL2CPP.il2cpp_class_value_size(eventClass, ref align) : -1;
            int kindOff = Marshal.OffsetOf<RealmEventData>(nameof(RealmEventData.Kind)).ToInt32();
            int dataOff = Marshal.OffsetOf<RealmEventData>(nameof(RealmEventData.Data)).ToInt32();
            int bossOff = Marshal.OffsetOf<BossKillEvent>(nameof(BossKillEvent.Boss)).ToInt32();
            int killerOff = Marshal.OffsetOf<PlayerDeathEvent>(nameof(PlayerDeathEvent.KillerEnemy)).ToInt32();
            int enemyOff = Marshal.OffsetOf<EnemyKillEvent>(nameof(EnemyKillEvent.Enemy)).ToInt32();

            if (nativeSize != ExpectedNativeRealmEventDataSize ||
                kindOff != 0 || dataOff != 1 || bossOff != 4 || killerOff != 4 || enemyOff != 4)
            {
                throw new InvalidOperationException(
                    "RealmEventData native layout mismatch (size=" + nativeSize +
                    " kind=" + kindOff + " data=" + dataOff +
                    " boss=" + bossOff + " killer=" + killerOff + " enemy=" + enemyOff + ").");
            }

            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            FieldInfo nativeField = typeof(RecentEventsLog).GetField(
                "NativeMethodInfoPtr_Add_Internal_Static_Void_Frame_RealmEventData_0",
                flags);
            if (nativeField?.GetValue(null) is not IntPtr methodInfoPtr || methodInfoPtr == IntPtr.Zero)
                throw new MissingFieldException(typeof(RecentEventsLog).FullName, "NativeMethodInfoPtr_Add_Internal_Static_Void_Frame_RealmEventData_0");

            IntPtr nativeTarget = Marshal.ReadIntPtr(methodInfoPtr);
            if (nativeTarget == IntPtr.Zero)
                throw new InvalidOperationException("RecentEventsLog.Add native target pointer resolved to zero.");

            var hook = new NativeHook<RecentEventsLogAddNative>(
                nativeTarget,
                Marshal.GetFunctionPointerForDelegate(RecentEventsLogAddDetour));
            // Publish hook reference BEFORE Attach so any immediate concurrent call sees a valid hook.Trampoline.
            Volatile.Write(ref _recentEventsLogAddHook, hook);
            try
            {
                hook.Attach();
            }
            catch
            {
                Volatile.Write(ref _recentEventsLogAddHook, null);
                throw;
            }
        }

        internal static void ResetSession()
        {
            Interlocked.Exchange(ref _pendingStartOrRetry, 0);
            Interlocked.Exchange(ref _pendingAbort, 0);
            Interlocked.Exchange(ref _activeBossRaw, 0L);
            Interlocked.Exchange(ref _lingeringBossCorpseRaw, 0L);
            Interlocked.Exchange(ref _pendingSceneResetCleanup, 0);
            _ownershipMode = (int)EncounterOwnershipMode.None;
            _sceneBattlePending = false;
            Interlocked.Increment(ref _simScratchResetEpoch);

            lock (Sync)
            {
                StateMachine.ResetAll();
                EggTracker.Reset();
                ScreamSpawnTracker.Reset();
                ScreamInterrupt.Reset();
                TrackedParasites.Clear();
                TrackedEphemeralControllers.Clear();
                VerifiedLiveParasites.Clear();
                DeadParasiteCorpseDespawnSec.Clear();
                PruneScratch.Clear();
                ObservedMoveCounts.Clear();
                ScreamSpawnsByCastId.Clear();
                FrenzyScatter.Reset();

                _activeFrenzyCastId = -1;
                _activeFrenzyActionGuid = 0L;
                _activeFrenzyProjectileCount = 0;
                _lingeringBossCorpseDespawnAtSec = -1.0;
                _lingeringBossDeathStartSimSec = -1.0;
                _lingeringBossDeathCastId = -1;
                _lingeringBossCorpseOwnedByScene = false;
                _sceneEncounterId = "";
                _scenePresetKey = "";
                _bossDiedInCombat = false;
                _lastLoggedActionGuid = 0L;
                _lastLoggedCastId = -1;
                _lastKnownActionTimeSec = 0f;
                _lastObservedLiveParasiteCount = 0;
                _lastVerifiedFrame = -1;
                _saveBlockLogCount = 0;
                _diaryBlockLogCount = 0;
                _pendingCorpseMarkerPurgeTicks = 0;
                _lastScreamSkipLoggedCastId = -1;
                _lastEggSkipLoggedCastId = -1;
                _lastScatterLoggedCastId = -1;
                _forceParasiteDiscoveryScan = false;
                _lastEggCastSimTimeSec = -1.0;
                _lastEggCastSincePrevSec = -1.0;
                _lastScreamCastSimTimeSec = -1.0;
                _lastScreamCastSincePrevSec = -1.0;
                _activePincerCastId = -1;
                _activePincerActionGuid = 0L;
                _activePincerHitLogged = false;
                _activePincerMissLogged = false;
                _cachedEggOriginEncounterId = -1;
                _cachedEggOriginCastId = -1;
                _cachedEggOriginSource = "";

                _hudBossRaw = 0UL;
                _hudHpRatio = 1.0f;
                _hudActive = false;
                _hudEncounterId = 0;

                _actBossRaw = 0UL;
                _actActionGuid = 0L;
                _actCastId = -1;
                _actTimeSec = 0f;
                _actBossAlive = false;
                _actEncounterId = 0;
                _actIsPairedMiss = false;

                _abdomenBossRaw = 0UL;
                _abdomenValid = false;
                _abdomenUpdatedTick = 0L;

                _indicesResolved = false;
                _transformIdx = -1;
                _healthIdx = -1;
                _actionIdx = -1;
                _minionIdx = -1;
                _projectileIdx = -1;
                _useNavIdx = -1;
                _raisedMinionIdx = -1;
                _pawnIdx = -1;
                _aiControllerIdx = -1;
                _levelIdx = -1;
                _attrIdx = -1;
                _statsIdx = -1;
                _affixIdx = -1;
                _movementIdx = -1;
                _heroIdx = -1;
                _entityIdx = -1;
                _corpseMarkerIdx = -1;
                _healthAmountOffset = -1;
                _healthMaxAmountOffset = -1;
                _healthOffsetsValid = false;
                _movementKnockdownOffset = -1;
                _movementKnockdownOffsetValid = false;
            }

            SimBreaker.Reset();
            SummonBreaker.Reset();
            ProjectileBreaker.Reset();
        }

        private static void FlushPendingSimScratchResetIfNeeded()
        {
            int epoch = Volatile.Read(ref _simScratchResetEpoch);
            if (epoch == _appliedScratchResetEpoch) return;
            _appliedScratchResetEpoch = epoch;

            ScratchIds.Clear();
            ObservedFrenzyProjectiles.Clear();
            _lastCheckedLayer1Guid = 0L;
            _lastCheckedLayer1StoragePtr = 0L;
            _lastCheckedDummyAsset = null;
            _entityScanBuffer?.Clear();
            _entityScanBuffer = null;
        }

        internal static void RequestStartOrRetry()
        {
            Interlocked.Exchange(ref _pendingStartOrRetry, 1);
            WingedMotherLog.Info("[simulation] queued start/retry request");
        }

        internal static void RequestAbort()
        {
            Interlocked.Exchange(ref _pendingAbort, 1);
            WingedMotherLog.Info("[simulation] queued abort request");
        }

        internal static bool IsActiveWingedMotherBoss(EntityRef entity)
        {
            if (!entity.IsValid) return false;
            ulong active = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            return active != 0UL && entity.Raw == active;
        }

        internal static bool IsStandaloneWingedMotherBoss(EntityRef entity) =>
            _ownershipMode == (int)EncounterOwnershipMode.StandaloneF7 && IsActiveWingedMotherBoss(entity);

        internal static bool IsActiveOrCorpseWingedMotherBoss(EntityRef entity)
        {
            if (!entity.IsValid) return false;
            ulong raw = entity.Raw;
            ulong active = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            if (active != 0UL && raw == active) return true;
            ulong corpse = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));
            return corpse != 0UL && raw == corpse;
        }

        internal static unsafe bool IsTrackedParasite(Frame f, EntityRef entity)
        {
            if (f == null || !entity.IsValid) return false;
            ulong activeBoss = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            if (activeBoss == 0UL || _minionIdx <= 0) return false;
            if (!EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f)) return false;
            if (HasRaisedMinion(f, entity)) return false;
            return IsOwnedMinionOf(f, entity, activeBoss, 0UL);
        }

        internal static bool TryGetBossHudSnapshot(out EntityRef bossEntity, out float hpRatio, out bool active, out int encounterId)
        {
            lock (Sync)
            {
                bossEntity = new EntityRef { Raw = _hudBossRaw };
                hpRatio = _hudHpRatio;
                active = _hudActive && _hudBossRaw != 0UL;
                encounterId = _hudEncounterId;
                return active;
            }
        }

        internal static bool TryGetBossActionSnapshot(
            out ulong bossRaw,
            out long actionGuid,
            out int castId,
            out float actionTimeSec,
            out bool bossAlive,
            out int encounterId,
            out bool isPairedMiss)
        {
            lock (Sync)
            {
                bossRaw = _actBossRaw;
                actionGuid = _actActionGuid;
                castId = _actCastId;
                actionTimeSec = _actTimeSec;
                bossAlive = _actBossAlive;
                encounterId = _actEncounterId;
                isPairedMiss = _actIsPairedMiss;
                return bossRaw != 0UL;
            }
        }

        internal static void ReportAbdomenSpawnWorldPos(ulong bossRaw, float x, float y, float z, bool valid)
        {
            lock (Sync)
            {
                _abdomenBossRaw = bossRaw;
                _abdomenX = x;
                _abdomenY = y;
                _abdomenZ = z;
                _abdomenValid = valid && bossRaw != 0UL && float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);
                _abdomenUpdatedTick = Environment.TickCount64;
            }
        }

        // ---- Harmony Hooks ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (__result == null) return;
            try
            {
                WingedMotherMod.OnSessionReset();
                WingedMotherLog.Info("[simulation] new world simulation detected (systems=" + __result.Length + "); session reset");
            }
            catch (Exception ex)
            {
                SimBreaker.Record("SystemSetup.CreateSystems", ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterEndOfFrame(Frame __0)
        {
            if (__0 == null || !__0.IsVerified) return;
            FlushPendingSimScratchResetIfNeeded();

            if (SimBreaker.IsTripped)
            {
                // P32-I2-LOW-1: Keep Shift+F7 emergency abort operational even after SimBreaker trips.
                if (Interlocked.Exchange(ref _pendingAbort, 0) != 0 && FrameWriteGate.Allows(__0))
                {
                    try
                    {
                        EnsureComponentIndices();
                        HandleManualAbort(__0);
                    }
                    catch (Exception ex)
                    {
                        WingedMotherLog.Error("[simulation] degraded-mode abort failed: " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
                return;
            }

            if (!WingedMotherConfig.Current.Enabled) return;

            try
            {
                TickVerifiedFrame(__0);
            }
            catch (Exception ex)
            {
                SimBreaker.Record("EndOfFrameSystem.Update", ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void AfterUpdateMinionSpawns(ActionData __instance, Frame __0, EntityRef __1, FP __2, FP __3)
        {
            if (__instance == null || __0 == null || SummonBreaker.IsTripped) return;
            if (!IsActiveWingedMotherBoss(__1)) return;
            if (__instance.Guid.Value != WingedMotherCatalog.SpawnParasitesAction) return;
            if (!WingedMotherConfig.Current.Enabled || !FrameWriteGate.Allows(__0)) return;

            try
            {
                HandleEggLayUpdate(__0, __1, __2, __3);
            }
            catch (Exception ex)
            {
                SummonBreaker.Record("ActionData.UpdateMinionSpawns", ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeScreamSpawn(SpiderBatBossScreamAttackData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (__instance == null || __0 == null || SummonBreaker.IsTripped) return true;
            if (!IsActiveWingedMotherBoss(__1)) return true;
            if (!WingedMotherConfig.Current.Enabled || !FrameWriteGate.Allows(__0)) return true;

            // Strict Necromancy isolation: never hijack a raised friendly spider_bat.
            if (HasRaisedMinion(__0, __1)) return true;

            try
            {
                __result = HandleScreamSpawn(__0, __1);
                return false;
            }
            catch (Exception ex)
            {
                SummonBreaker.Record("SpiderBatBossScreamAttackData.Spawn", ex);
                __result = false;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void BeforeLaunchFrenzyProjectile(
            PhaseTransitioningProjectileAttackData __instance,
            Frame __0,
            EntityRef __1,
            ref FPVector3 __2,
            PredictedSpawnId __3)
        {
            if (__instance == null || __0 == null || ProjectileBreaker.IsTripped) return;
            if (!WingedMotherConfig.Current.Enabled || !WingedMotherConfig.Current.EnableFrenzyProjectileFix) return;
            if (__instance.Guid.Value != WingedMotherCatalog.PrivateFrenzyProjectileActionGuid) return;
            if (!IsActiveWingedMotherBoss(__1) || !FrameWriteGate.Allows(__0)) return;
            if (HasRaisedMinion(__0, __1)) return;

            try
            {
                FlushPendingSimScratchResetIfNeeded();
                EnsureComponentIndices();
                int castId = ReadLayer1ExecutionId(__0, __1);
                if (castId < 0) castId = 0;
                int frameNumber = __0.Number;

                // R4-M2 / R4-MEDIUM-1: Prune stale predicted samples >= frameNumber on Quantum rollback before sampling.
                lock (Sync)
                {
                    FrenzyScatter.PruneForFrame(castId, frameNumber);
                }

                FP minRange = new FP { RawValue = (long)Math.Round(WingedMotherCatalog.FrenzyBoulderRangeMin * 65536.0) };
                FP maxRange = new FP { RawValue = (long)Math.Round(WingedMotherCatalog.FrenzyBoulderRangeMax * 65536.0) };
                FP twoPi = new FP { RawValue = WingedMotherCatalog.TwoPiRaw }; // 2 * PI

                double bestWorldDx = 0.0;
                double bestWorldDz = WingedMotherCatalog.FrenzyBoulderRangeMin;
                bool foundClear = false;
                for (int attempt = 0; attempt < WingedMotherCatalog.FrenzyBoulderMaxAttempts; ++attempt)
                {
                    double distMeters = __0.RNG->Next(minRange, maxRange).RawValue / 65536.0;
                    double angleRad = __0.RNG->Next(default(FP), twoPi).RawValue / 65536.0;
                    FrenzyBoulderScatterPolicy.PolarToRingOffset(angleRad, distMeters, out double candDx, out double candDz);

                    bool isClear;
                    lock (Sync)
                    {
                        isClear = FrenzyScatter.IsClearOfRecent(castId, candDx, candDz, WingedMotherCatalog.FrenzyBoulderMinSpacing);
                    }
                    bestWorldDx = candDx;
                    bestWorldDz = candDz;
                    if (isClear)
                    {
                        foundClear = true;
                        break;
                    }
                }

                lock (Sync)
                {
                    FrenzyScatter.RecordSample(castId, bestWorldDx, bestWorldDz, frameNumber);
                }

                // Rotate world-space ring offset by -bossYaw so LocalToWorldPosition lands at exact (boss.X + worldDx, boss.Y + 8.39m, boss.Z + worldDz)
                // even while Winged Mother spins 360 degrees during Frenzy!
                double localX = bestWorldDx;
                double localZ = bestWorldDz;
                if (_transformIdx > 0 && __0.Has(__1, _transformIdx))
                {
                    var btf = (TransformComponent*)__0.GetPointer(__1, _transformIdx);
                    if (btf != null)
                    {
                        double bossYawRad = btf->Rotation.RawValue / 65536.0;
                        WingedMotherCatalog.WorldOffsetToLocalOffset(bestWorldDx, bestWorldDz, bossYawRad, out localX, out localZ);
                    }
                }

                if (!double.IsFinite(localX) || !double.IsFinite(localZ))
                    return;
                localX = Math.Clamp(localX, -100.0, 100.0);
                localZ = Math.Clamp(localZ, -100.0, 100.0);

                __2 = new FPVector3
                {
                    X = new FP { RawValue = (long)Math.Round(localX * 65536.0) },
                    Y = new FP { RawValue = (long)Math.Round(WingedMotherCatalog.FrenzyBoulderHeightY * 65536.0) },
                    Z = new FP { RawValue = (long)Math.Round(localZ * 65536.0) },
                };

                if (__0.IsVerified)
                {
                    if (_lastScatterLoggedCastId != castId)
                    {
                        _lastScatterLoggedCastId = castId;
                        WingedMotherLog.Diag("FRENZY_BOULDER_SCATTER",
                            "[NATIVE_BUG_FIX] encounter=" + StateMachine.EncounterId +
                            " castId=" + castId +
                            " firstWorldOffset=(" +
                            bestWorldDx.ToString("F2", CultureInfo.InvariantCulture) + "," +
                            bestWorldDz.ToString("F2", CultureInfo.InvariantCulture) + ")" +
                            " heightY=" + WingedMotherCatalog.FrenzyBoulderHeightY.ToString("F2", CultureInfo.InvariantCulture) +
                            " clear=" + foundClear);
                    }
                    else if (!foundClear && WingedMotherConfig.Current.VerboseDiagnostics)
                    {
                        WingedMotherLog.Diag("FRENZY_BOULDER_SCATTER",
                            "[NATIVE_BUG_FIX] castId=" + castId + " spacingFallback=true worldOffset=(" +
                            bestWorldDx.ToString("F2", CultureInfo.InvariantCulture) + "," +
                            bestWorldDz.ToString("F2", CultureInfo.InvariantCulture) + ")");
                    }
                }
            }
            catch (Exception ex)
            {
                ProjectileBreaker.Record("PhaseTransitioningProjectileAttackData.LaunchProjectile", ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeStoreEntitySaveData(Frame __0, EntityRef __1, AssetGuid __2)
        {
            if (!__1.IsValid) return true;

            ulong raw = __1.Raw;
            ulong activeBoss = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            ulong corpseBoss = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));

            bool block = (activeBoss != 0UL && raw == activeBoss) ||
                         (corpseBoss != 0UL && raw == corpseBoss);

            // R5 cold M-1: When Frame is available, prove minion ownership via live MinionComponent.Parent
            // (never blindly blocking a rolled-back recycled EntityRef).
            if (!block && __0 != null)
            {
                if (IsOwnedMinionOf(__0, __1, activeBoss, corpseBoss))
                    block = true;
            }
            else if (!block)
            {
                lock (Sync)
                {
                    if (TrackedParasites.ContainsKey(raw) || DeadParasiteCorpseDespawnSec.ContainsKey(raw))
                        block = true;
                }
            }

            // R5 cold M-2: Guard Boss & Parasite AiController / InteractionController entities
            // (which reference private 0xC00054313735xxxx DynamicAssetDB AI assets).
            if (!block)
            {
                bool hasTrackedCtrl = false;
                ulong ctrlOwnerRaw = 0UL;
                int ctrlSpawnFrame = 0;
                lock (Sync)
                {
                    if (TrackedEphemeralControllers.TryGetValue(raw, out var entry))
                    {
                        hasTrackedCtrl = true;
                        ctrlOwnerRaw = entry.OwnerPawnRaw;
                        ctrlSpawnFrame = entry.SpawnFrame;
                    }
                }

                if (hasTrackedCtrl)
                {
                    if (__0 == null)
                    {
                        block = true;
                    }
                    else if (ctrlSpawnFrame <= __0.Number && IsPawnControllerOf(__0, ctrlOwnerRaw, raw))
                    {
                        if ((activeBoss != 0UL && ctrlOwnerRaw == activeBoss) ||
                            (corpseBoss != 0UL && ctrlOwnerRaw == corpseBoss) ||
                            IsOwnedMinionOf(__0, new EntityRef { Raw = ctrlOwnerRaw }, activeBoss, corpseBoss))
                        {
                            block = true;
                        }
                    }
                }

                if (!block && __0 != null &&
                    (IsPawnControllerOf(__0, activeBoss, raw) || IsPawnControllerOf(__0, corpseBoss, raw)))
                {
                    block = true;
                }
            }

            if (!block && __0 != null && (activeBoss != 0UL || corpseBoss != 0UL) && _projectileIdx > 0 && __0.Has(__1, _projectileIdx))
            {
                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileIdx);
                if (proj != null && proj->InstigatorRef.IsValid)
                {
                    ulong instRaw = proj->InstigatorRef.Raw;
                    if ((activeBoss != 0UL && instRaw == activeBoss) || (corpseBoss != 0UL && instRaw == corpseBoss))
                        block = true;
                }
            }

            // P24-E-LOW-1 / R10-LOW-1: Stateless defense-in-depth fallback blocking any entity backed by a private 0xC00054313735xxxx EntityData GUID.
            if (!block && __0 != null && _entityIdx > 0 && __0.Has(__1, _entityIdx))
            {
                try
                {
                    var ec = (EntityComponent*)__0.GetPointer(__1, _entityIdx);
                    if (ec != null && ec->Data.m_index > 0 && __0.InstanceDataStorage != null)
                    {
                        var ed = __0.InstanceDataStorage.Get(ec->Data);
                        if (ed != null && WingedMotherCatalog.IsPrivateDynamicGuid(ed.Guid.Value))
                            block = true;
                    }
                }
                catch (Exception)
                {
                }
            }

            if (block)
            {
                if (Interlocked.Increment(ref _saveBlockLogCount) <= 20)
                    WingedMotherLog.Diag("SAVE_GUARD", "blocked StoreEntitySaveData for ephemeral entity=" + raw);
                return false;
            }

            return true;
        }

        // P24-E-MEDIUM-1 / D-MEDIUM-1 / R10-CRITICAL-1: Direct x64 native detour on RecentEventsLog.Add(Frame, RealmEventData*).
        // Inspects raw 21-byte native RealmEventData in place without truncating it, and forwards unmodified pointer on pass-through.
        private static unsafe void DetourRecentEventsLogAdd(IntPtr frame, byte* data, IntPtr methodInfo)
        {
            if (data != null)
            {
                try
                {
                    byte kind = *data;
                    if (kind == (byte)RealmEventDataKind.BossKillEvent ||
                        kind == (byte)RealmEventDataKind.PlayerDeathEvent ||
                        kind == (byte)RealmEventDataKind.EnemyKillEvent)
                    {
                        long guid = Unsafe.ReadUnaligned<long>(data + ExpectedRealmEventDataGuidOffset);
                        if (guid != 0L && WingedMotherCatalog.IsPrivateDynamicGuid(guid))
                        {
                            if (Interlocked.Increment(ref _diaryBlockLogCount) <= 20)
                                WingedMotherLog.Diag("SAVE_GUARD", "blocked RecentEventsLog.Add kind=" + (RealmEventDataKind)kind + " privateGuid=" + guid);
                            return;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Fail-open so ordinary vanilla Realm Diary events are never dropped on error.
                    if (Interlocked.Increment(ref _diaryBlockLogCount) <= 20)
                        WingedMotherLog.Warn("[simulation] DetourRecentEventsLogAdd error (fail-open): " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            var hook = Volatile.Read(ref _recentEventsLogAddHook);
            hook?.Trampoline(frame, data, methodInfo);
        }

        // ---- Verified EndOfFrame Loop ----

        private static unsafe void TickVerifiedFrame(Frame f)
        {
            int frameNum = f.Number;
            int prevFrame = _lastVerifiedFrame;
            if (prevFrame >= 0 && frameNum < prevFrame)
            {
                WingedMotherMod.OnSessionReset();
                FlushPendingSimScratchResetIfNeeded();
                WingedMotherLog.Info("[simulation] frame number regressed (" + prevFrame + " -> " + frameNum + "); reset session");
            }
            _lastVerifiedFrame = frameNum;

            if (!FrameWriteGate.Allows(f))
            {
                DrainPendingWhileBlocked("offline-gate-blocked");
                return;
            }

            bool isOfflineSolo = f.Game != null && f.Game.IsOffline && f.PlayerConnectedCount <= 1;
            if (!isOfflineSolo)
            {
                DrainPendingWhileBlocked("not-offline-solo");
                return;
            }

            EnsureComponentIndices();

            if (!WingedMotherAssets.IsReady)
                WingedMotherAssets.EnsureReady(f);

            // P18-LOW-1: Zero-overhead idle fast-path (skip Sync lock & ResolveLocalHero at 60 Hz when no encounter/corpse/request is active).
            ulong bossRaw = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            ulong corpseRaw = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));
            if (bossRaw == 0UL &&
                corpseRaw == 0UL &&
                _pendingStartOrRetry == 0 &&
                _pendingAbort == 0 &&
                _pendingSceneResetCleanup == 0 &&
                _pendingCorpseMarkerPurgeTicks <= 0 &&
                _ownershipMode == (int)EncounterOwnershipMode.None &&
                StateMachine.State == EncounterState.Idle)
            {
                return;
            }

            // R5 cold M-1: Prune any predicted parasite/controller tracking strictly beyond verified frameNum.
            lock (Sync)
            {
                PruneRolledBackTrackingLocked(frameNum, inclusive: false);
            }

            EntityRef hero = ResolveLocalHero(f);
            double simNowSec = f.TimeSinceStart.RawValue / 65536.0;

            // 0. Handle deferred Fourth Trial EncounterReset cleanup (never destroys scene boss).
            if (Interlocked.Exchange(ref _pendingSceneResetCleanup, 0) != 0 &&
                _ownershipMode == (int)EncounterOwnershipMode.ExternalScene)
            {
                FinishExternalSceneEncounter(f, new EntityRef { Raw = bossRaw }, bossDefeated: false, reason: "scene-reset", simNowSec: simNowSec);
                return;
            }

            // 1. Handle explicit Abort request.
            if (Interlocked.Exchange(ref _pendingAbort, 0) != 0)
            {
                HandleManualAbort(f);
                return;
            }

            // 2. Handle explicit Start / Retry request.
            if (Interlocked.Exchange(ref _pendingStartOrRetry, 0) != 0)
            {
                HandleStartOrRetry(f, hero, isOfflineSolo);
                return;
            }

            // 3. Evaluate active encounter tick (or lingering victory corpse).
            if (bossRaw == 0UL)
            {
                UpdateCorpseAndDeadParasiteDespawn(f, simNowSec);
                return;
            }

            var boss = new EntityRef { Raw = bossRaw };
            if (_ownershipMode == (int)EncounterOwnershipMode.ExternalScene)
            {
                TickExternalSceneEncounter(f, hero, boss, frameNum, simNowSec);
                return;
            }

            bool bossExists = boss.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(boss, f);

            // L-2 / P18-LOW-3: Cleanly disengage Winged Mother if a real overworld/Crucible boss battle starts mid-fight (4 Hz throttle, <=250ms latency).
            if ((frameNum % 15) == 0 && SafeIsInRealBossBattle(f))
            {
                int encId = StateMachine.EncounterId;
                WingedMotherLog.Info("[simulation] real boss battle became active during encounter=" + encId + "; disengaging Winged Mother cleanly");
                LogMoveCoverageSummary(encId, "real-boss-battle-started");
                CleanupEncounterEntities(f, boss, destroyBoss: true, reason: "real-boss-battle-started");
                _ownershipMode = (int)EncounterOwnershipMode.None;
                lock (Sync)
                {
                    StateMachine.RequestAbort("real-boss-battle-started");
                    StateMachine.CompleteCleanup();
                }
                PublishClearedSnapshots();
                return;
            }

            bool heroExists = hero.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(hero, f);
            bool heroAlive = heroExists && IsEntityAlive(f, hero, out _);

            float hpRatio = 0f;
            bool bossHpAlive = false;
            if (bossExists)
                bossHpAlive = IsEntityAlive(f, boss, out hpRatio);

            // Inspect current boss action (resolving PairedActionDummy -> PairedActionComponent for PincerGrab!).
            long curActionGuid = 0L;
            int curCastId = -1;
            float curActionTimeSec = 0f;
            bool curIsPairedMiss = false;
            bool curIsPairedHit = false;
            if (bossExists && ReadBossActionState(f, boss, out curActionGuid, out curCastId, out curActionTimeSec, out curIsPairedMiss, out curIsPairedHit))
            {
                if (curActionGuid == WingedMotherCatalog.DeathReactionAction)
                    _bossDiedInCombat = true;
            }
            if (bossExists && !bossHpAlive)
                _bossDiedInCombat = true;

            bool bossAlive = bossExists && bossHpAlive && curActionGuid != WingedMotherCatalog.DeathReactionAction;
            bool bossCulled = !bossExists && !_bossDiedInCombat;

            // Track move transitions, summon interruptions, cooldown intervals, and PincerGrab hit/miss/release.
            if (bossExists)
                TrackVerifiedBossMoveTelemetry(f, boss, curActionGuid, curCastId, curActionTimeSec, curIsPairedMiss, curIsPairedHit, frameNum, simNowSec);

            // Sync verified live parasites, detect true deaths, and auto-despawn dead parasite corpses (~3.5s) to free native AI cap.
            SyncVerifiedParasitesAndDespawnCorpses(f, boss, simNowSec);

            // Track falling projectiles during 360 Frenzy Projectile casts.
            TrackFrenzyProjectiles(f, boss, curActionGuid, curCastId);

            // Compute distance^2 and teleport status.
            float distSq = ComputeDistanceSq(f, hero, boss, bossExists, heroExists);
            bool heroTeleporting = heroExists && SafeIsTeleporting(f, hero);

            EncounterTransition transition;
            int encounterId;
            string endReason;
            lock (Sync)
            {
                transition = StateMachine.EvaluateActiveTick(
                    bossAlive,
                    heroAlive,
                    distSq,
                    WingedMotherConfig.Current.DisengageRadius,
                    heroTeleporting,
                    bossCulled,
                    isVerifiedFrame: true);
                encounterId = StateMachine.EncounterId;
                endReason = StateMachine.EndReason;
            }

            if (transition == EncounterTransition.None)
            {
                PublishSnapshots(bossRaw, hpRatio, bossAlive, encounterId, curActionGuid, curCastId, curActionTimeSec, curIsPairedMiss);
                return;
            }

            if (transition == EncounterTransition.VictorySettleReward)
            {
                HandleVictory(f, hero, boss, encounterId, curActionGuid, curCastId, curActionTimeSec, simNowSec);
                return;
            }

            // PlayerDefeated or Disengaged: log coverage summary & full cleanup including boss, controllers, parasites, and projectiles.
            LogMoveCoverageSummary(encounterId, endReason);
            WingedMotherLog.Info("[simulation] encounter=" + encounterId + " ended (" + transition + ", reason=" + endReason + "); running exhaustive cleanup");
            CleanupEncounterEntities(f, boss, destroyBoss: true, reason: endReason);
            _ownershipMode = (int)EncounterOwnershipMode.None;
            lock (Sync)
            {
                StateMachine.CompleteCleanup();
            }
            PublishClearedSnapshots();
        }

        private static void TrackVerifiedBossMoveTelemetry(
            Frame f,
            EntityRef boss,
            long curActionGuid,
            int curCastId,
            float curActionTimeSec,
            bool curIsPairedMiss,
            bool curIsPairedHit,
            int frameNum,
            double simNowSec)
        {
            bool isPincerNow = curActionGuid == WingedMotherCatalog.PrivatePincerGrabActionGuid ||
                               curActionGuid == WingedMotherCatalog.PincerGrabAction;

            // R2-M2: Emit PINCER_GRAB_RELEASE with explicit hadHit=/hadMiss= and dynamic provenance.
            if (_activePincerCastId >= 0 && (!isPincerNow || curCastId != _activePincerCastId))
            {
                string relProv = WingedMotherCatalog.FormatProvenanceTag(WingedMotherCatalog.GetMoveInfo(_activePincerActionGuid).Provenance);
                WingedMotherLog.Diag("PINCER_GRAB_RELEASE",
                    "[" + relProv + "] encounter=" + StateMachine.EncounterId +
                    " castId=" + _activePincerCastId +
                    " hadHit=" + _activePincerHitLogged +
                    " hadMiss=" + _activePincerMissLogged +
                    " nextAction=" + curActionGuid);
                _activePincerCastId = -1;
                _activePincerActionGuid = 0L;
                _activePincerHitLogged = false;
                _activePincerMissLogged = false;
            }

            // R2-LOW-1 & R2-M2: Use native VictimLocked/WasVictimLocked (curIsPairedHit) + dynamic provenance.
            if (isPincerNow)
            {
                if (curCastId != _activePincerCastId)
                {
                    _activePincerCastId = curCastId;
                    _activePincerActionGuid = curActionGuid;
                    _activePincerHitLogged = false;
                    _activePincerMissLogged = false;
                }
                string pincerProv = WingedMotherCatalog.FormatProvenanceTag(WingedMotherCatalog.GetMoveInfo(curActionGuid).Provenance);
                if (curIsPairedMiss && !_activePincerMissLogged)
                {
                    _activePincerMissLogged = true;
                    WingedMotherLog.Diag("PINCER_GRAB_MISS",
                        "[" + pincerProv + "] encounter=" + StateMachine.EncounterId +
                        " castId=" + curCastId +
                        " missTimeSec=" + curActionTimeSec.ToString("F2", CultureInfo.InvariantCulture));
                }
                else if (curIsPairedHit && !curIsPairedMiss && !_activePincerHitLogged)
                {
                    _activePincerHitLogged = true;
                    WingedMotherLog.Diag("PINCER_GRAB_HIT",
                        "[" + pincerProv + "] encounter=" + StateMachine.EncounterId +
                        " castId=" + curCastId +
                        " grabTimeSec=" + curActionTimeSec.ToString("F2", CultureInfo.InvariantCulture));
                }
            }

            // R2-M4: Pass exact spawn count for ScreamInterrupt.TrackedCastId so direct Scream->Scream transitions never misattribute!
            int trackedScreamCastId;
            bool screamInterrupted;
            lock (Sync)
            {
                trackedScreamCastId = ScreamInterrupt.TrackedCastId;
                int trackedCastSpawns = (trackedScreamCastId >= 0 && ScreamSpawnsByCastId.TryGetValue(trackedScreamCastId, out int sc))
                    ? sc
                    : 0;
                ScreamInterrupt.ObserveVerifiedAction(
                    curActionGuid,
                    curCastId,
                    curActionTimeSec,
                    trackedCastSpawns,
                    out screamInterrupted);
            }
            if (screamInterrupted)
            {
                WingedMotherLog.Diag("SCREAM_INTERRUPTED",
                    "encounter=" + StateMachine.EncounterId +
                    " prevCastId=" + trackedScreamCastId +
                    " interruptedAtSec=" + _lastKnownActionTimeSec.ToString("F2", CultureInfo.InvariantCulture) +
                    " newAction=" + curActionGuid);
            }

            if (curActionGuid != _lastLoggedActionGuid || curCastId != _lastLoggedCastId)
            {
                FlushFrenzyProjectileTelemetryIfExiting(curActionGuid, curCastId);

                bool interruptedEggLay;
                lock (Sync)
                {
                    interruptedEggLay = EggTracker.NotifyActionChanged(curActionGuid, curCastId, _lastKnownActionTimeSec, frameNum);
                }
                if (interruptedEggLay && _lastLoggedActionGuid == WingedMotherCatalog.SpawnParasitesAction)
                {
                    WingedMotherLog.Diag("EGG_LAY_INTERRUPTED",
                        "encounter=" + StateMachine.EncounterId +
                        " prevCastId=" + _lastLoggedCastId +
                        " interruptedAtSec=" + _lastKnownActionTimeSec.ToString("F2", CultureInfo.InvariantCulture) +
                        " newAction=" + curActionGuid);
                }

                if (curActionGuid != 0L && curActionGuid != WingedMotherCatalog.GroundMovement)
                {
                    long canonicalGuid = WingedMotherCatalog.ResolveShippedActionGuid(curActionGuid);
                    lock (Sync)
                    {
                        ObservedMoveCounts.TryGetValue(canonicalGuid, out int prevCount);
                        ObservedMoveCounts[canonicalGuid] = prevCount + 1;
                    }

                    var move = WingedMotherCatalog.GetMoveInfo(curActionGuid);
                    string provTag = WingedMotherCatalog.FormatProvenanceTag(move.Provenance);

                    string cdExtra = "";
                    if (curActionGuid == WingedMotherCatalog.SpawnParasitesAction)
                    {
                        double sincePrev = _lastEggCastSimTimeSec >= 0.0 ? (simNowSec - _lastEggCastSimTimeSec) : -1.0;
                        _lastEggCastSimTimeSec = simNowSec;
                        _lastEggCastSincePrevSec = sincePrev;
                        cdExtra = " cdBase=" + NativeEggLayBaseCooldownSec.ToString("F1", CultureInfo.InvariantCulture) +
                                  "s sincePrevCast=" + FormatSincePrev(sincePrev);
                    }
                    else if (curActionGuid == WingedMotherCatalog.ScreamAction)
                    {
                        double sincePrev = _lastScreamCastSimTimeSec >= 0.0 ? (simNowSec - _lastScreamCastSimTimeSec) : -1.0;
                        _lastScreamCastSimTimeSec = simNowSec;
                        _lastScreamCastSincePrevSec = sincePrev;
                        cdExtra = " cdBase=" + TunedScreamBaseCooldownSec.ToString("F1", CultureInfo.InvariantCulture) +
                                  "s sincePrevCast=" + FormatSincePrev(sincePrev);
                    }

                    if (WingedMotherConfig.Current.VerboseDiagnostics)
                    {
                        double tic = ReadBossTimeInCombatSec(f, boss);
                        int ownMinions;
                        lock (Sync) ownMinions = VerifiedLiveParasites.Count;
                        int cap = Math.Clamp(
                            WingedMotherConfig.Current.MaxLiveParasites,
                            WingedMotherCatalog.MinMaxLiveParasites,
                            WingedMotherCatalog.MaxMaxLiveParasites);
                        WingedMotherLog.Diag("MOVE",
                            "[" + provTag + "] encounter=" + StateMachine.EncounterId +
                            " key=" + move.Key +
                            " guid=" + curActionGuid +
                            " castId=" + curCastId +
                            " timeInCombat=" + tic.ToString("F1", CultureInfo.InvariantCulture) + "s" +
                            " ownMinions=" + ownMinions + "/" + cap + cdExtra);
                    }
                }

                _lastLoggedActionGuid = curActionGuid;
                _lastLoggedCastId = curCastId;
            }
            _lastKnownActionTimeSec = curActionTimeSec;
        }

        private static unsafe void TrackFrenzyProjectiles(Frame f, EntityRef boss, long curActionGuid, int curCastId)
        {
            bool isFrenzy = curActionGuid == WingedMotherCatalog.PrivateFrenzyProjectileActionGuid ||
                            curActionGuid == WingedMotherCatalog.FrenzyProjectileAction;
            if (!isFrenzy || _projectileIdx <= 0 || !boss.IsValid) return;

            bool newCast = false;
            if (_activeFrenzyCastId != curCastId)
            {
                FlushFrenzyProjectileTelemetryIfExiting(curActionGuid, curCastId);
                _activeFrenzyCastId = curCastId;
                _activeFrenzyActionGuid = curActionGuid;
                _activeFrenzyProjectileCount = 0;
                ObservedFrenzyProjectiles.Clear();
                newCast = true;
            }

            // P11-MEDIUM-1: Throttle full-world projectile scan to 10 Hz (boulders live ~78 frames, zero missed projectiles).
            if (!newCast && (f.Number % 6) != 0)
                return;

            _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _entityScanBuffer.Clear();
            f.GetAllEntityRefs(_entityScanBuffer);
            int total = _entityScanBuffer.Count;
            for (int i = 0; i < total; ++i)
            {
                var e = _entityScanBuffer[i];
                if (!e.IsValid || !f.Has(e, _projectileIdx)) continue;
                var pc = (ProjectileComponent*)f.GetPointer(e, _projectileIdx);
                if (pc != null && pc->InstigatorRef.Raw == boss.Raw && ObservedFrenzyProjectiles.Add(e.Raw))
                    _activeFrenzyProjectileCount++;
            }
        }

        private static void FlushFrenzyProjectileTelemetryIfExiting(long nextActionGuid, int nextCastId)
        {
            if (_activeFrenzyCastId < 0) return;
            bool stillSame = (nextActionGuid == WingedMotherCatalog.PrivateFrenzyProjectileActionGuid ||
                              nextActionGuid == WingedMotherCatalog.FrenzyProjectileAction) &&
                             nextCastId == _activeFrenzyCastId;
            if (stillSame) return;

            string frenzyProv = WingedMotherCatalog.FormatProvenanceTag(WingedMotherCatalog.GetMoveInfo(_activeFrenzyActionGuid).Provenance);
            WingedMotherLog.Diag("FRENZY_PROJECTILES",
                "[" + frenzyProv + "] encounter=" + StateMachine.EncounterId +
                " castId=" + _activeFrenzyCastId +
                " spawned=" + _activeFrenzyProjectileCount);
            _activeFrenzyCastId = -1;
            _activeFrenzyActionGuid = 0L;
            _activeFrenzyProjectileCount = 0;
            ObservedFrenzyProjectiles.Clear();
        }

        private static void LogMoveCoverageSummary(int encounterId, string endReason)
        {
            FlushFrenzyProjectileTelemetryIfExiting(0L, -1);

            var observed = new StringBuilder();
            var unobserved = new StringBuilder();
            int observedUnique = 0;

            lock (Sync)
            {
                for (int i = 0; i < WingedMotherCatalog.AllAiActionGuids.Length; ++i)
                {
                    long shippedGuid = WingedMotherCatalog.AllAiActionGuids[i];
                    long lookupGuid = shippedGuid;
                    if (shippedGuid == WingedMotherCatalog.FrenzyProjectileAction && WingedMotherConfig.Current.EnableFrenzyProjectileFix)
                        lookupGuid = WingedMotherCatalog.PrivateFrenzyProjectileActionGuid;
                    else if (shippedGuid == WingedMotherCatalog.PincerGrabAction && WingedMotherConfig.Current.EnablePincerGrabFix)
                        lookupGuid = WingedMotherCatalog.PrivatePincerGrabActionGuid;

                    var info = WingedMotherCatalog.GetMoveInfo(lookupGuid);
                    string prov = WingedMotherCatalog.FormatProvenanceTag(info.Provenance);
                    if (ObservedMoveCounts.TryGetValue(shippedGuid, out int cnt) && cnt > 0)
                    {
                        observedUnique++;
                        if (observed.Length > 0) observed.Append(',');
                        observed.Append(info.Key).Append(':').Append(cnt).Append('[').Append(prov).Append(']');
                    }
                    else
                    {
                        if (unobserved.Length > 0) unobserved.Append(',');
                        unobserved.Append(info.Key);
                    }
                }
            }

            WingedMotherLog.Diag("MOVE_COVERAGE",
                "encounter=" + encounterId +
                " endReason=" + endReason +
                " observed=" + observedUnique + "/" + WingedMotherCatalog.AllAiActionGuids.Length +
                " seen=[" + observed + "]" +
                " unseen=[" + unobserved + "]");
        }

        private static void DrainPendingWhileBlocked(string reason)
        {
            if (Interlocked.Exchange(ref _pendingStartOrRetry, 0) != 0)
                WingedMotherLog.Warn("[simulation] start/retry ignored: " + reason);
            if (Interlocked.Exchange(ref _pendingAbort, 0) != 0)
                WingedMotherLog.Warn("[simulation] abort ignored: " + reason);
        }

        private static void HandleManualAbort(Frame f)
        {
            if (_ownershipMode == (int)EncounterOwnershipMode.ExternalScene)
            {
                WingedMotherLog.Info("[simulation] manual abort ignored for Fourth Trial scene-owned Winged Mother boss");
                return;
            }

            ulong bossRaw = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            ulong corpseRaw = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));
            bool hadActive;
            int encId;
            lock (Sync)
            {
                hadActive = StateMachine.RequestAbort("manual-abort");
                encId = StateMachine.EncounterId;
            }

            if (!hadActive && bossRaw == 0UL && corpseRaw == 0UL)
            {
                WingedMotherLog.Info("[simulation] abort requested while idle (nothing to clean)");
                return;
            }

            if (hadActive)
                LogMoveCoverageSummary(encId, "manual-abort");

            if (bossRaw != 0UL)
                CleanupEncounterEntities(f, new EntityRef { Raw = bossRaw }, destroyBoss: true, reason: "manual-abort");
            if (corpseRaw != 0UL && corpseRaw != bossRaw && !_lingeringBossCorpseOwnedByScene)
                DestroyIfExists(f, new EntityRef { Raw = corpseRaw });
            Interlocked.Exchange(ref _lingeringBossCorpseRaw, 0L);
            _lingeringBossCorpseDespawnAtSec = -1.0;
            _lingeringBossDeathStartSimSec = -1.0;
            _lingeringBossDeathCastId = -1;
            _lingeringBossCorpseOwnedByScene = false;
            _ownershipMode = (int)EncounterOwnershipMode.None;

            lock (Sync)
            {
                TrackedEphemeralControllers.Clear();
                StateMachine.CompleteCleanup();
            }
            PublishClearedSnapshots();
            WingedMotherLog.Info("[simulation] encounter=" + encId + " aborted and cleaned up");
        }

        private static unsafe void HandleStartOrRetry(Frame f, EntityRef hero, bool isOfflineSolo)
        {
            if (_ownershipMode == (int)EncounterOwnershipMode.ExternalScene)
            {
                WingedMotherLog.Warn("[simulation] start rejected: external-scene-boss-active");
                return;
            }

            // Clean up any active encounter or lingering victory corpse before starting/retrying.
            ulong prevBoss = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            ulong prevCorpse = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));
            if (prevBoss != 0UL || StateMachine.IsBusy || StateMachine.NeedsCleanup)
            {
                WingedMotherLog.Info("[simulation] cleaning previous Winged Mother encounter before retry");
                if (StateMachine.IsBusy)
                    LogMoveCoverageSummary(StateMachine.EncounterId, "retry");
                if (prevBoss != 0UL)
                    CleanupEncounterEntities(f, new EntityRef { Raw = prevBoss }, destroyBoss: true, reason: "retry");
                _ownershipMode = (int)EncounterOwnershipMode.None;
                lock (Sync)
                {
                    StateMachine.RequestAbort("retry");
                    StateMachine.CompleteCleanup();
                }
            }
            if (prevCorpse != 0UL && prevCorpse != prevBoss)
            {
                if (!_lingeringBossCorpseOwnedByScene)
                    DestroyIfExists(f, new EntityRef { Raw = prevCorpse });
                lock (Sync) RemoveControllersForOwnerLocked(prevCorpse);
            }
            Interlocked.Exchange(ref _lingeringBossCorpseRaw, 0L);
            _lingeringBossCorpseDespawnAtSec = -1.0;
            _lingeringBossDeathStartSimSec = -1.0;
            _lingeringBossDeathCastId = -1;
            _lingeringBossCorpseOwnedByScene = false;
            PublishClearedSnapshots();

            bool heroAliveNow = hero.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(hero, f) && IsEntityAlive(f, hero, out _);
            if (heroAliveNow && SafeIsTeleporting(f, hero))
            {
                WingedMotherLog.Warn("[simulation] start rejected: hero-teleporting");
                return;
            }
            // F-1: Protect Sacrament town NPCs/guards by default unless AllowSacramentSpawn is explicitly enabled.
            if (heroAliveNow && !WingedMotherConfig.Current.AllowSacramentSpawn && SafeIsInSacrament(f, hero))
            {
                WingedMotherLog.Warn("[simulation] start rejected: sacrament-safe-zone");
                return;
            }
            // F-4: Reject spawn during non-cinematic NPC dialogue (InputBlockingActionData) or active cinematics.
            if (heroAliveNow && SafeIsHeroInputBlocked(f, hero))
            {
                WingedMotherLog.Warn("[simulation] start rejected: hero-input-blocked");
                return;
            }
            bool heroValid = heroAliveNow;
            bool inCrucible = SafeIsInCrucible(f, hero);
            bool inRealBoss = SafeIsInRealBossBattle(f, includeResetting: true);
            bool assetsReady = WingedMotherAssets.IsReady;

            int encounterId;
            string rejectReason;
            lock (Sync)
            {
                if (!StateMachine.TryBeginStart(isOfflineSolo, assetsReady, heroValid, inCrucible, inRealBoss, out rejectReason))
                {
                    WingedMotherLog.Warn("[simulation] start rejected: " + rejectReason);
                    return;
                }
                encounterId = StateMachine.EncounterId;
            }

            EntityRef scopeEntity = ResolveSpawnScopeEntity(f, hero);
            if (!scopeEntity.IsValid || !EntityRefExtensions.Exists(scopeEntity, f))
            {
                lock (Sync) StateMachine.MarkSpawnFailed("no-valid-scope");
                WingedMotherLog.Warn("[simulation] start aborted: no valid chunk/root scope entity");
                return;
            }

            if (_transformIdx <= 0 || !f.Has(hero, _transformIdx))
            {
                lock (Sync) StateMachine.MarkSpawnFailed("no-hero-transform");
                WingedMotherLog.Warn("[simulation] start aborted: hero TransformComponent missing");
                return;
            }

            var heroTf = (TransformComponent*)f.GetPointer(hero, _transformIdx);
            if (heroTf == null)
            {
                lock (Sync) StateMachine.MarkSpawnFailed("null-hero-transform");
                return;
            }

            FPVector3 heroPos = heroTf->RawPosition;
            FPVector2 fwd2 = heroTf->GetForward2D();
            double fx = fwd2.X.RawValue / 65536.0;
            double fz = fwd2.Y.RawValue / 65536.0;
            double flen = Math.Sqrt(fx * fx + fz * fz);
            if (flen < 0.001) { fx = 0.0; fz = 1.0; }
            else { fx /= flen; fz /= flen; }

            // F-2: Multi-angle NavMesh-only search (9.0/6.5/4.5m x 8 angles + hero fallback) requiring actual NavMesh triangle & |dY| <= 2.5m.
            if (!TryResolveBossSpawnPosition(f, hero, heroPos, fx, fz, out FPVector3 spawnPos))
            {
                lock (Sync) StateMachine.MarkSpawnFailed("no-navmesh-position");
                WingedMotherLog.Warn("[simulation] start rejected: no-navmesh-position");
                return;
            }

            // R2-MEDIUM-3: Aim boss directly toward hero from the actual clamped spawnPos (Forward2D = (sin(yaw), cos(yaw))).
            double toHeroX = (heroPos.X.RawValue - spawnPos.X.RawValue) / 65536.0;
            double toHeroZ = (heroPos.Z.RawValue - spawnPos.Z.RawValue) / 65536.0;
            double yawRad = (toHeroX * toHeroX + toHeroZ * toHeroZ) >= 0.0025
                ? Math.Atan2(toHeroX, toHeroZ)
                : Math.Atan2(-fx, -fz);
            var bossYaw = new FP { RawValue = (long)Math.Round(yawRad * 65536.0) };

            var bossNpcRef = new AssetRefNpcData(new AssetGuid(WingedMotherCatalog.PrivateBossNpcGuid));
            EntityRef boss = SpawningAPI.SpawnEntity(
                f,
                bossNpcRef,
                spawnPos,
                bossYaw,
                scopeEntity,
                EnemyDifficulty.Normal);

            if (!boss.IsValid || !EntityRefExtensions.Exists(boss, f))
            {
                lock (Sync) StateMachine.MarkSpawnFailed("spawn-entity-returned-invalid");
                WingedMotherLog.Error("[simulation] SpawningAPI.SpawnEntity failed for PrivateBossNpcGuid");
                return;
            }

            if (!EnsureUseNavData(f, boss, hero, spawnPos))
                WingedMotherLog.Warn("[simulation] Winged Mother boss UseNavDataComponent could not resolve navIndex at spawnPos");
            SpawningAPI.AddDespawnOnCulledComponent(f, boss);
            ApplyHeroLevelFloorScaling(f, boss, hero, "boss");

            TrySetAiTarget(f, boss, hero);

            _ownershipMode = (int)EncounterOwnershipMode.StandaloneF7;
            _sceneBattlePending = false;
            _lingeringBossCorpseOwnedByScene = false;
            Interlocked.Exchange(ref _activeBossRaw, unchecked((long)boss.Raw));
            lock (Sync)
            {
                _bossDiedInCombat = false;
                _pendingCorpseMarkerPurgeTicks = 0;
                _lastLoggedActionGuid = 0L;
                _lastLoggedCastId = -1;
                _lastKnownActionTimeSec = 0f;
                _lastObservedLiveParasiteCount = 0;
                _lastScreamSkipLoggedCastId = -1;
                _lastEggSkipLoggedCastId = -1;
                _lastScatterLoggedCastId = -1;
                _forceParasiteDiscoveryScan = false;
                _lastEggCastSimTimeSec = -1.0;
                _lastEggCastSincePrevSec = -1.0;
                _lastScreamCastSimTimeSec = -1.0;
                _lastScreamCastSincePrevSec = -1.0;
                _activePincerCastId = -1;
                _activePincerActionGuid = 0L;
                _activePincerHitLogged = false;
                _activePincerMissLogged = false;
                _activeFrenzyCastId = -1;
                _activeFrenzyActionGuid = 0L;
                _activeFrenzyProjectileCount = 0;
                _cachedEggOriginEncounterId = -1;
                _cachedEggOriginCastId = -1;
                _cachedEggOriginSource = "";
                EggTracker.Reset();
                ScreamSpawnTracker.Reset();
                ScreamInterrupt.Reset();
                TrackedParasites.Clear();
                TrackedEphemeralControllers.Clear();
                VerifiedLiveParasites.Clear();
                DeadParasiteCorpseDespawnSec.Clear();
                ObservedMoveCounts.Clear();
                ObservedFrenzyProjectiles.Clear();
                ScreamSpawnsByCastId.Clear();
                FrenzyScatter.Reset();
                StateMachine.MarkBossSpawned(boss.Raw, f.Number);
            }

            RecordEphemeralControllers(f, boss);
            PublishSnapshots(boss.Raw, 1.0f, true, encounterId, 0L, -1, 0f, false);

            WingedMotherLog.Info(
                "[simulation] encounter=" + encounterId + " round=" + StateMachine.RoundCount +
                " spawned Winged Mother boss=" + boss.Raw +
                " pos=(" + FormatFp(spawnPos.X) + "," + FormatFp(spawnPos.Y) + "," + FormatFp(spawnPos.Z) + ")" +
                " parasiteAvatarReady=" + WingedMotherViews.IsParasiteAvatarSourceReady +
                " pincerViewBound=" + WingedMotherViews.IsPincerGrabViewBound);
        }

        private static void HandleVictory(
            Frame f,
            EntityRef hero,
            EntityRef boss,
            int encounterId,
            long curActionGuid,
            int curCastId,
            float curActionTimeSec,
            double simNowSec)
        {
            int rewardCopper = Math.Max(0, WingedMotherConfig.Current.VictoryRewardCopper);
            int grantedCopper = 0;
            bool rewardGranted = false;
            if (rewardCopper > 0 && hero.IsValid && EntityRefExtensions.Exists(hero, f))
            {
                try
                {
                    // MEDIUM-1: suppressNotification = false so player sees gold notification; capture actual Int32 added amount.
                    grantedCopper = InventoryAPI.AddGold(f, hero, rewardCopper, NewInventoryItemSource.Loot, false);
                    rewardGranted = grantedCopper > 0;
                }
                catch (Exception ex)
                {
                    WingedMotherLog.Error("[simulation] InventoryAPI.AddGold failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            LogMoveCoverageSummary(encounterId, "boss-defeated");

            // Clean up all parasites and boss projectiles immediately (also purges private CorpseMarkers), preserving boss corpse for 4.0s death animation.
            CleanupEncounterEntities(f, boss, destroyBoss: false, reason: "victory");
            // P29-G-MEDIUM-1: Arm 2-tick follow-up CorpseMarker purge in case OnNpcDied fires 1 tick after DeathReactionAction.
            _pendingCorpseMarkerPurgeTicks = 2;

            // CRITICAL-2 / R2-MEDIUM-2: Publish lingering corpse & ONE pinned negative synthetic deathCastId BEFORE zeroing _activeBossRaw
            // so IsActiveOrCorpseWingedMotherBoss never flickers false and EvVoxDeath fires strictly once!
            int deathCastId = -(encounterId * 1000 + 999);
            _lingeringBossCorpseOwnedByScene = false;
            Interlocked.Exchange(ref _lingeringBossCorpseRaw, unchecked((long)boss.Raw));
            _lingeringBossCorpseDespawnAtSec = simNowSec + BossCorpseDespawnDelaySec;
            _lingeringBossDeathStartSimSec = simNowSec;
            _lingeringBossDeathCastId = deathCastId;

            float deathTimeSec = curActionGuid == WingedMotherCatalog.DeathReactionAction ? curActionTimeSec : 0f;

            lock (Sync)
            {
                _hudActive = false;
                _hudHpRatio = 0f;
                _hudBossRaw = 0UL;

                _actBossRaw = boss.Raw;
                _actActionGuid = WingedMotherCatalog.DeathReactionAction;
                _actCastId = deathCastId;
                _actTimeSec = deathTimeSec;
                _actBossAlive = false;
                _actEncounterId = encounterId;
                _actIsPairedMiss = false;

                StateMachine.CompleteCleanup();
            }

            _ownershipMode = (int)EncounterOwnershipMode.None;
            Interlocked.Exchange(ref _activeBossRaw, 0L);

            WingedMotherLog.Info(
                "[simulation] VICTORY encounter=" + encounterId +
                " boss=" + boss.Raw +
                " rewardCopper=" + rewardCopper +
                " grantedCopper=" + grantedCopper +
                " granted=" + rewardGranted +
                " (corpse preserved for 4.0s death animation; auto-despawn at +5.0s)");
        }

        private static unsafe void UpdateCorpseAndDeadParasiteDespawn(Frame f, double simNowSec)
        {
            if (_pendingCorpseMarkerPurgeTicks > 0)
            {
                _pendingCorpseMarkerPurgeTicks--;
                PurgePrivateCorpseMarkers(f);
            }

            ulong corpseRaw = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));
            if (corpseRaw == 0UL) return;

            var corpse = new EntityRef { Raw = corpseRaw };
            bool exists = corpse.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(corpse, f);
            bool expired = _lingeringBossCorpseDespawnAtSec > 0.0 && simNowSec >= _lingeringBossCorpseDespawnAtSec;

            if (!exists || expired)
            {
                if (exists && !_lingeringBossCorpseOwnedByScene)
                {
                    DestroyIfExists(f, corpse);
                    WingedMotherLog.Diag("CLEANUP", "auto-despawned lingering boss corpse=" + corpseRaw + " after death animation");
                }
                else if (exists && _lingeringBossCorpseOwnedByScene)
                {
                    WingedMotherLog.Diag("CLEANUP", "released scene-owned boss corpse tracking corpse=" + corpseRaw + " (corpse owned by Crucible)");
                }
                lock (Sync) RemoveControllersForOwnerLocked(corpseRaw);
                Interlocked.Exchange(ref _lingeringBossCorpseRaw, 0L);
                _lingeringBossCorpseDespawnAtSec = -1.0;
                _lingeringBossDeathStartSimSec = -1.0;
                _lingeringBossDeathCastId = -1;
                _lingeringBossCorpseOwnedByScene = false;
                PublishClearedSnapshots();
                return;
            }

            // R2-MEDIUM-2: Keep pinned DeathReactionAction & synthetic _lingeringBossDeathCastId while corpse exists
            // so EvVoxDeath never double-fires or gets wiped by a 1-frame stale attack action on mid-attack kill!
            float nextDeathTime = _lingeringBossDeathStartSimSec >= 0.0
                ? Math.Max(0f, (float)(simNowSec - _lingeringBossDeathStartSimSec))
                : 0f;
            if (ReadBossActionState(f, corpse, out long actGuid, out _, out float actTime, out _, out _) &&
                actGuid == WingedMotherCatalog.DeathReactionAction)
            {
                nextDeathTime = actTime;
            }

            lock (Sync)
            {
                _actBossRaw = corpseRaw;
                _actActionGuid = WingedMotherCatalog.DeathReactionAction;
                _actCastId = _lingeringBossDeathCastId;
                _actTimeSec = Math.Max(_actTimeSec, nextDeathTime);
                _actBossAlive = false;
                _actIsPairedMiss = false;
            }
        }

        // ---- Fourth Trial Scene-Owned Boss Adoption (T-185 Reflection Bridge) ----

        internal static void OnFourthTrialEncounterPrepared(Frame f, FourthTrialEncounterPayload payload)
        {
            if (payload == null || !WingedMotherConfig.Current.Enabled || SimBreaker.IsTripped)
                return;

            try
            {
                if (f != null && !WingedMotherAssets.IsReady && FrameWriteGate.Allows(f))
                    WingedMotherAssets.EnsureReady(f);

                if (WingedMotherFourthTrialPolicy.IsWingedMotherPresetKey(payload.PresetKey) &&
                    !WingedMotherFourthTrialPolicy.ContainsPrivateBossNpcGuid(payload.MemberNpcGuids))
                {
                    WingedMotherLog.Info(
                        "[fourth-trial] EncounterPrepared preset='" + payload.PresetKey +
                        "' id='" + payload.EncounterId +
                        "' resolved fallback NPC at OnInit (assetsReady=" + WingedMotherAssets.IsReady +
                        "); private 0xC000543137350001 will resolve at Floor 1 spawn once offline gate confirms");
                }
            }
            catch (Exception ex)
            {
                SimBreaker.Record("FourthTrial.EncounterPrepared", ex);
            }
        }

        internal static unsafe void OnFourthTrialBossesSpawned(Frame f, FourthTrialEncounterPayload payload)
        {
            if (payload == null || !WingedMotherConfig.Current.Enabled || SimBreaker.IsTripped)
                return;

            try
            {
                SceneAdoptionDecision decision = WingedMotherFourthTrialPolicy.EvaluateBossesSpawned(
                    payload.PresetKey,
                    payload.MemberEntityRaws,
                    payload.MemberNpcGuids,
                    out ulong bossRaw,
                    out int memberIndex);

                if (decision == SceneAdoptionDecision.Ignore)
                    return;

                if (decision == SceneAdoptionDecision.WarnFallbackVanillaBoss)
                {
                    WingedMotherLog.Warn(
                        "[fourth-trial] preset='" + payload.PresetKey +
                        "' id='" + payload.EncounterId +
                        "' spawned vanilla fallback NpcSpiderBatBoss instead of private 0xC000543137350001" +
                        " (assetsReady=" + WingedMotherAssets.IsReady +
                        " memberGuids=[" + string.Join(",", payload.MemberNpcGuids) + "]);" +
                        " skipping scene adoption");
                    return;
                }

                if (f == null || !FrameWriteGate.Allows(f))
                {
                    WingedMotherLog.Warn("[fourth-trial] BossesSpawned ignored: offline write gate not confirmed");
                    return;
                }

                AdoptExternalSceneBoss(f, bossRaw, memberIndex, payload, startPendingImmediately: false);
            }
            catch (Exception ex)
            {
                SimBreaker.Record("FourthTrial.BossesSpawned", ex);
            }
        }

        internal static unsafe void OnFourthTrialBattleEnteredPending(Frame f, FourthTrialEncounterPayload payload)
        {
            if (payload == null || !WingedMotherConfig.Current.Enabled || SimBreaker.IsTripped)
                return;

            try
            {
                ulong activeRaw = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
                if (_ownershipMode == (int)EncounterOwnershipMode.ExternalScene &&
                    WingedMotherFourthTrialPolicy.MatchesAdoptedBoss(activeRaw, payload.MemberEntityRaws))
                {
                    _sceneBattlePending = true;
                    WingedMotherLog.Info(
                        "[fourth-trial] BATTLE_ENTERED_PENDING encounter=" + StateMachine.EncounterId +
                        " boss=" + activeRaw +
                        " preset='" + payload.PresetKey +
                        "' id='" + payload.EncounterId + "'");
                    return;
                }

                // Defense-in-depth: if BattleEnteredPending arrives with our private boss GUID before adoption, adopt immediately.
                SceneAdoptionDecision decision = WingedMotherFourthTrialPolicy.EvaluateBossesSpawned(
                    payload.PresetKey,
                    payload.MemberEntityRaws,
                    payload.MemberNpcGuids,
                    out ulong bossRaw,
                    out int memberIndex);
                if (decision == SceneAdoptionDecision.AdoptPrivateBoss && f != null && FrameWriteGate.Allows(f))
                    AdoptExternalSceneBoss(f, bossRaw, memberIndex, payload, startPendingImmediately: true);
            }
            catch (Exception ex)
            {
                SimBreaker.Record("FourthTrial.BattleEnteredPending", ex);
            }
        }

        internal static void OnFourthTrialBattleCleared(Frame f, FourthTrialEncounterPayload payload)
        {
            if (_ownershipMode != (int)EncounterOwnershipMode.ExternalScene)
                return;

            try
            {
                ulong activeRaw = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
                if (payload != null && payload.MemberEntityRaws.Length > 0 &&
                    activeRaw != 0UL && !WingedMotherFourthTrialPolicy.MatchesAdoptedBoss(activeRaw, payload.MemberEntityRaws))
                {
                    return;
                }

                if (f != null && FrameWriteGate.Allows(f))
                {
                    double simNowSec = f.TimeSinceStart.RawValue / 65536.0;
                    FinishExternalSceneEncounter(f, new EntityRef { Raw = activeRaw }, bossDefeated: true, reason: "scene-battle-cleared", simNowSec: simNowSec);
                }
                else
                {
                    _sceneBattlePending = false;
                    Interlocked.Exchange(ref _pendingSceneResetCleanup, 1);
                }
            }
            catch (Exception ex)
            {
                SimBreaker.Record("FourthTrial.BattleCleared", ex);
            }
        }

        internal static void OnFourthTrialEncounterReset()
        {
            if (_ownershipMode != (int)EncounterOwnershipMode.ExternalScene)
                return;

            _sceneBattlePending = false;
            Interlocked.Exchange(ref _pendingSceneResetCleanup, 1);
            PublishClearedSnapshots();
            WingedMotherLog.Info("[fourth-trial] EncounterReset received; queued scene minion/projectile cleanup");
        }

        private static unsafe void AdoptExternalSceneBoss(
            Frame f,
            ulong bossRaw,
            int memberIndex,
            FourthTrialEncounterPayload payload,
            bool startPendingImmediately)
        {
            EnsureComponentIndices();
            FlushPendingSimScratchResetIfNeeded();

            var boss = new EntityRef { Raw = bossRaw };
            if (!boss.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(boss, f))
                return;
            if (HasRaisedMinion(f, boss))
                return;

            ulong prevBossRaw = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
            int prevMode = _ownershipMode;
            if (prevMode == (int)EncounterOwnershipMode.ExternalScene && prevBossRaw == bossRaw)
            {
                if (startPendingImmediately)
                    _sceneBattlePending = true;
                return;
            }

            if (prevBossRaw != 0UL)
            {
                bool destroyPrev = prevMode == (int)EncounterOwnershipMode.StandaloneF7;
                if (StateMachine.IsBusy)
                    LogMoveCoverageSummary(StateMachine.EncounterId, destroyPrev ? "scene-takeover" : "scene-respawn");
                CleanupEncounterEntities(f, new EntityRef { Raw = prevBossRaw }, destroyBoss: destroyPrev, reason: destroyPrev ? "scene-takeover" : "scene-respawn");
                lock (Sync)
                {
                    StateMachine.RequestAbort(destroyPrev ? "scene-takeover" : "scene-respawn");
                    StateMachine.CompleteCleanup();
                }
            }

            ulong prevCorpseRaw = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));
            if (prevCorpseRaw != 0UL)
            {
                if (!_lingeringBossCorpseOwnedByScene)
                    DestroyIfExists(f, new EntityRef { Raw = prevCorpseRaw });
                lock (Sync) RemoveControllersForOwnerLocked(prevCorpseRaw);
                Interlocked.Exchange(ref _lingeringBossCorpseRaw, 0L);
                _lingeringBossCorpseDespawnAtSec = -1.0;
                _lingeringBossDeathStartSimSec = -1.0;
                _lingeringBossDeathCastId = -1;
                _lingeringBossCorpseOwnedByScene = false;
            }

            EntityRef hero = ResolveLocalHero(f);
            FPVector3 bossPos = default;
            if (_transformIdx > 0 && f.Has(boss, _transformIdx))
            {
                var btf = (TransformComponent*)f.GetPointer(boss, _transformIdx);
                if (btf != null) bossPos = btf->RawPosition;
            }
            if (!EnsureUseNavData(f, boss, hero, bossPos))
                WingedMotherLog.Warn("[fourth-trial] adopted scene boss UseNavDataComponent could not resolve navIndex");

            int encounterId;
            lock (Sync)
            {
                _bossDiedInCombat = false;
                _pendingCorpseMarkerPurgeTicks = 0;
                _lastLoggedActionGuid = 0L;
                _lastLoggedCastId = -1;
                _lastKnownActionTimeSec = 0f;
                _lastObservedLiveParasiteCount = 0;
                _lastScreamSkipLoggedCastId = -1;
                _lastEggSkipLoggedCastId = -1;
                _lastScatterLoggedCastId = -1;
                _forceParasiteDiscoveryScan = false;
                _lastEggCastSimTimeSec = -1.0;
                _lastEggCastSincePrevSec = -1.0;
                _lastScreamCastSimTimeSec = -1.0;
                _lastScreamCastSincePrevSec = -1.0;
                _activePincerCastId = -1;
                _activePincerActionGuid = 0L;
                _activePincerHitLogged = false;
                _activePincerMissLogged = false;
                _activeFrenzyCastId = -1;
                _activeFrenzyActionGuid = 0L;
                _activeFrenzyProjectileCount = 0;
                _cachedEggOriginEncounterId = -1;
                _cachedEggOriginCastId = -1;
                _cachedEggOriginSource = "";
                EggTracker.Reset();
                ScreamSpawnTracker.Reset();
                ScreamInterrupt.Reset();
                TrackedParasites.Clear();
                TrackedEphemeralControllers.Clear();
                VerifiedLiveParasites.Clear();
                DeadParasiteCorpseDespawnSec.Clear();
                ObservedMoveCounts.Clear();
                ObservedFrenzyProjectiles.Clear();
                ScreamSpawnsByCastId.Clear();
                FrenzyScatter.Reset();

                _sceneEncounterId = payload?.EncounterId ?? "";
                _scenePresetKey = payload?.PresetKey ?? "";
                StateMachine.TryBeginExternalScene(bossRaw, f.Number);
                encounterId = StateMachine.EncounterId;
            }

            Interlocked.Exchange(ref _pendingSceneResetCleanup, 0);
            _ownershipMode = (int)EncounterOwnershipMode.ExternalScene;
            _sceneBattlePending = startPendingImmediately;
            Interlocked.Exchange(ref _activeBossRaw, unchecked((long)bossRaw));

            RecordEphemeralControllers(f, boss);
            PublishClearedSnapshots();

            int bossLv = ReadEntityEffectiveLevel(f, boss);
            WingedMotherLog.Info(
                "[fourth-trial] ADOPTED scene boss=" + bossRaw +
                " encounter=" + encounterId +
                " memberIdx=" + memberIndex +
                " preset='" + _scenePresetKey +
                "' id='" + _sceneEncounterId +
                "' zone=" + (payload?.DonorZoneGuid ?? 0) +
                " bossLv=" + bossLv +
                " pending=" + startPendingImmediately +
                " pos=(" + FormatFp(bossPos.X) + "," + FormatFp(bossPos.Y) + "," + FormatFp(bossPos.Z) + ")" +
                " parasiteAvatarReady=" + WingedMotherViews.IsParasiteAvatarSourceReady +
                " pincerViewBound=" + WingedMotherViews.IsPincerGrabViewBound);
        }

        private static unsafe void TickExternalSceneEncounter(
            Frame f,
            EntityRef hero,
            EntityRef boss,
            int frameNum,
            double simNowSec)
        {
            bool inCrucibleRun = SafeIsCrucibleRunInProgress(f);
            bool bossExists = boss.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(boss, f);
            bool heroExists = hero.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(hero, f);
            bool heroAlive = heroExists && IsEntityAlive(f, hero, out _);

            bool bossHpAlive = bossExists && IsEntityAlive(f, boss, out _);
            long curActionGuid = 0L;
            int curCastId = -1;
            float curActionTimeSec = 0f;
            bool curIsPairedMiss = false;
            bool curIsPairedHit = false;
            if (bossExists && ReadBossActionState(f, boss, out curActionGuid, out curCastId, out curActionTimeSec, out curIsPairedMiss, out curIsPairedHit))
            {
                if (curActionGuid == WingedMotherCatalog.DeathReactionAction)
                    _bossDiedInCombat = true;
            }
            if (bossExists && !bossHpAlive)
                _bossDiedInCombat = true;

            bool bossAlive = bossExists && bossHpAlive && curActionGuid != WingedMotherCatalog.DeathReactionAction;

            ExternalSceneTickAction action = WingedMotherFourthTrialPolicy.EvaluateExternalSceneTick(
                bossExists,
                bossAlive,
                heroAlive,
                inCrucibleRun,
                out string endReason);

            if (action == ExternalSceneTickAction.Continue)
            {
                if (_sceneBattlePending)
                {
                    TrackVerifiedBossMoveTelemetry(f, boss, curActionGuid, curCastId, curActionTimeSec, curIsPairedMiss, curIsPairedHit, frameNum, simNowSec);
                    SyncVerifiedParasitesAndDespawnCorpses(f, boss, simNowSec);
                    TrackFrenzyProjectiles(f, boss, curActionGuid, curCastId);
                    PublishExternalSceneActionSnapshot(
                        boss.Raw,
                        bossAlive,
                        StateMachine.EncounterId,
                        curActionGuid,
                        curCastId,
                        curActionTimeSec,
                        curIsPairedMiss);
                }
                else
                {
                    PublishClearedSnapshots();
                }
                return;
            }

            FinishExternalSceneEncounter(
                f,
                boss,
                bossDefeated: action == ExternalSceneTickAction.BossDefeatedCleanupMinions,
                reason: endReason,
                simNowSec: simNowSec,
                curActionGuid: curActionGuid,
                curActionTimeSec: curActionTimeSec);
        }

        private static void FinishExternalSceneEncounter(
            Frame f,
            EntityRef boss,
            bool bossDefeated,
            string reason,
            double simNowSec,
            long curActionGuid = 0L,
            float curActionTimeSec = 0f)
        {
            if (_ownershipMode != (int)EncounterOwnershipMode.ExternalScene)
                return;

            int encounterId = StateMachine.EncounterId;
            bool wasPending = _sceneBattlePending;

            LogMoveCoverageSummary(encounterId, reason);

            // Immediately destroy all boss-owned Bat Parasites and falling boulders and purge private CorpseMarkers;
            // NEVER destroy the Crucible scene boss (Crucible BossBattleDirector owns boss corpse & floor clear).
            CleanupEncounterEntities(f, boss, destroyBoss: false, reason: reason);
            _pendingCorpseMarkerPurgeTicks = 2;

            if (bossDefeated && boss.IsValid)
            {
                int deathCastId = -(encounterId * 1000 + 999);
                _lingeringBossCorpseOwnedByScene = true;
                Interlocked.Exchange(ref _lingeringBossCorpseRaw, unchecked((long)boss.Raw));
                _lingeringBossCorpseDespawnAtSec = simNowSec + BossCorpseDespawnDelaySec;
                _lingeringBossDeathStartSimSec = simNowSec;
                _lingeringBossDeathCastId = deathCastId;

                float deathTimeSec = curActionGuid == WingedMotherCatalog.DeathReactionAction ? curActionTimeSec : 0f;
                bool playDeathAudio = WingedMotherFourthTrialPolicy.ShouldPublishExternalSceneAudio(wasPending, bossAlive: false, isDeathAction: true);

                lock (Sync)
                {
                    _hudActive = false;
                    _hudHpRatio = 0f;
                    _hudBossRaw = 0UL;

                    if (playDeathAudio)
                    {
                        _actBossRaw = boss.Raw;
                        _actActionGuid = WingedMotherCatalog.DeathReactionAction;
                        _actCastId = deathCastId;
                        _actTimeSec = deathTimeSec;
                        _actBossAlive = false;
                        _actEncounterId = encounterId;
                        _actIsPairedMiss = false;
                    }
                    else
                    {
                        _actBossRaw = 0UL;
                        _actActionGuid = 0L;
                        _actCastId = -1;
                        _actTimeSec = 0f;
                        _actBossAlive = false;
                        _actEncounterId = 0;
                        _actIsPairedMiss = false;
                    }

                    StateMachine.CompleteCleanup();
                }

                WingedMotherLog.Info(
                    "[fourth-trial] SCENE_VICTORY encounter=" + encounterId +
                    " boss=" + boss.Raw +
                    " reason=" + reason +
                    " (parasites+projectiles cleaned immediately; boss corpse & rewards owned by Crucible)");
            }
            else
            {
                lock (Sync)
                {
                    StateMachine.CompleteCleanup();
                }
                PublishClearedSnapshots();
                WingedMotherLog.Info(
                    "[fourth-trial] SCENE_ENDED encounter=" + encounterId +
                    " boss=" + boss.Raw +
                    " reason=" + reason +
                    " (parasites+projectiles cleaned; boss owned by Crucible)");
            }

            _sceneBattlePending = false;
            _ownershipMode = (int)EncounterOwnershipMode.None;
            Interlocked.Exchange(ref _activeBossRaw, 0L);
        }

        private static void PublishExternalSceneActionSnapshot(
            ulong bossRaw,
            bool bossAlive,
            int encounterId,
            long actionGuid,
            int castId,
            float actionTimeSec,
            bool isPairedMiss)
        {
            lock (Sync)
            {
                // Crucible FourthTrialCustomBossRepair owns the Floor 1 Boss HUD; never drive F7 HUD here.
                _hudBossRaw = 0UL;
                _hudHpRatio = 0f;
                _hudActive = false;
                _hudEncounterId = 0;

                _actBossRaw = bossRaw;
                _actActionGuid = actionGuid;
                _actCastId = castId;
                _actTimeSec = actionTimeSec;
                _actBossAlive = bossAlive;
                _actEncounterId = encounterId;
                _actIsPairedMiss = isPairedMiss;
            }
        }

        private static bool SafeIsCrucibleRunInProgress(Frame f)
        {
            if (f == null) return false;
            try { return InfiniteDungeonAPI.IsCrucibleRunInProgress(f); }
            catch (Exception) { return false; }
        }

        private static unsafe int ReadEntityEffectiveLevel(Frame f, EntityRef entity)
        {
            if (f == null || !entity.IsValid || _levelIdx <= 0 ||
                !EntityRefExtensions.ExistsAndNotPendingDestruction(entity, f) ||
                !f.Has(entity, _levelIdx))
            {
                return 0;
            }
            var lv = (LevelComponent*)f.GetPointer(entity, _levelIdx);
            return lv != null ? (lv->m_level + lv->m_levelOffset) : 0;
        }

        // ---- Summon 1: Abdominal Egg-Laying (ActionData.UpdateMinionSpawns Postfix) ----

        private static unsafe void HandleEggLayUpdate(Frame f, EntityRef boss, FP prevTime, FP deltaTime)
        {
            if (HasRaisedMinion(f, boss)) return;

            int castId = ReadLayer1ExecutionId(f, boss);
            if (castId < 0) return;

            var cfg = WingedMotherConfig.Current;
            int maxCap = Math.Clamp(cfg.MaxLiveParasites, WingedMotherCatalog.MinMaxLiveParasites, WingedMotherCatalog.MaxMaxLiveParasites);
            int perCast = Math.Clamp(cfg.EggLaySpawnCount, WingedMotherCatalog.MinPerCastSpawns, WingedMotherCatalog.MaxPerCastSpawns);

            if (maxCap <= 0 || perCast <= 0)
            {
                double pSec = prevTime.RawValue / 65536.0;
                double dSec = deltaTime.RawValue / 65536.0;
                if (f.IsVerified && pSec < WingedMotherCatalog.EggLayDetachTimeSec && (pSec + dSec) >= WingedMotherCatalog.EggLayDetachTimeSec &&
                    _lastEggSkipLoggedCastId != castId)
                {
                    _lastEggSkipLoggedCastId = castId;
                    WingedMotherLog.Diag("EGG_LAY_SPAWN_SKIP",
                        "encounter=" + StateMachine.EncounterId + " castId=" + castId +
                        " reason=disabled-by-config maxCap=" + maxCap + " perCast=" + perCast);
                }
                return;
            }

            // P11-MEDIUM-1: Only scan full world on the exact frame crossing 4.767s detach threshold (zero behavior change!).
            double prevSec = prevTime.RawValue / 65536.0;
            double deltaSec = deltaTime.RawValue / 65536.0;
            bool crossingDetach = prevSec < WingedMotherCatalog.EggLayDetachTimeSec &&
                                  (prevSec + deltaSec) >= WingedMotherCatalog.EggLayDetachTimeSec;
            int liveBefore = crossingDetach ? CountLiveOwnMinions(f, boss) : 0;
            bool shouldSpawn;
            int spawnCount;
            bool skippedAtCap;
            lock (Sync)
            {
                // R2-M3: Use out bool skippedAtCap from EggLayTracker so rollback verified replay still logs EGG_LAY_SPAWN_SKIP!
                shouldSpawn = EggTracker.ShouldTriggerEggLay(
                    castId,
                    prevSec,
                    deltaSec,
                    f.Number,
                    liveBefore,
                    maxCap,
                    perCast,
                    out spawnCount,
                    out skippedAtCap);
            }

            if (!shouldSpawn)
            {
                if (skippedAtCap && f.IsVerified && _lastEggSkipLoggedCastId != castId)
                {
                    _lastEggSkipLoggedCastId = castId;
                    WingedMotherLog.Diag("EGG_LAY_SPAWN_SKIP",
                        "encounter=" + StateMachine.EncounterId + " castId=" + castId +
                        " reason=total-cap-reached live=" + liveBefore + "/" + maxCap);
                }
                return;
            }

            // LOW-3: Cache first resolved detach coordinate per (encounterId, castId) for rollback determinism.
            FPVector3 rawDetachPos = ResolveDeterministicEggLayOrigin(f, boss, StateMachine.EncounterId, castId, out string originSource);
            double tic = ReadBossTimeInCombatSec(f, boss);

            EntityRef target = default;
            AiUtils.TryGetTarget(f, boss, out target);

            var parasiteRef = new AssetRefNpcData(new AssetGuid(WingedMotherCatalog.PrivateParasiteNpcGuid));
            var defaultSpawnAction = WingedMotherAssets.FindAnyAsset<ActionData>(f, WingedMotherCatalog.ParasiteSpawnAAction);
            if (defaultSpawnAction == null && f.IsVerified)
                WingedMotherLog.Warn("[summon] EGG_LAY missing ParasiteSpawnAAction (" + WingedMotherCatalog.ParasiteSpawnAAction + "); spawning without birth clip");

            var eggStartTime = new FP { RawValue = WingedMotherCatalog.EggLaySpawnStartTimeRaw }; // 1.66667s exact k[100] exit frame!

            FPVector3 bossPos = rawDetachPos;
            if (_transformIdx > 0 && f.Has(boss, _transformIdx))
            {
                var btfPos = (TransformComponent*)f.GetPointer(boss, _transformIdx);
                if (btfPos != null) bossPos = btfPos->RawPosition;
            }

            lock (Sync)
            {
                PruneRolledBackTrackingLocked(f.Number, inclusive: true);
            }

            for (int i = 0; i < spawnCount; ++i)
            {
                FPVector3 candidate = rawDetachPos;
                if (i > 0)
                {
                    long side = (i % 2 == 1 ? 1L : -1L) * (long)(0.9 * 65536.0);
                    candidate.X = new FP { RawValue = candidate.X.RawValue + side };
                }

                // R5 cold L-2 / F-2: Require actual NavMesh triangle near bossY (candidate first, then bossPos) so parasites never spawn off-NavMesh into void/ledges.
                double bossY = bossPos.Y.RawValue / 65536.0;
                bool foundEggNav =
                    TryProjectToNavMeshOnly(f, boss, candidate, out FPVector3 grounded, searchRadiusMeters: 4.0) &&
                    Math.Abs((grounded.Y.RawValue / 65536.0) - bossY) <= 3.0;
                if (!foundEggNav)
                {
                    foundEggNav =
                        TryProjectToNavMeshOnly(f, boss, bossPos, out grounded, searchRadiusMeters: 4.0) &&
                        Math.Abs((grounded.Y.RawValue / 65536.0) - bossY) <= 3.0;
                }
                if (!foundEggNav || ResolveNavDataIndex(f, boss, grounded) <= 0)
                {
                    if (f.IsVerified)
                        WingedMotherLog.Warn("[summon] PARASITE_SKIP_NO_NAVMESH src=egg_lay castId=" + castId + "; skipping unnavigable spawn");
                    continue;
                }

                EntityRef minion = SpawningAPI.SpawnMinion(f, boss, parasiteRef, false);
                if (!minion.IsValid || !EntityRefExtensions.Exists(minion, f))
                {
                    if (f.IsVerified)
                        WingedMotherLog.Warn("[summon] EGG_LAY_SPAWN failed: SpawningAPI.SpawnMinion returned invalid");
                    continue;
                }

                if (_transformIdx > 0 && f.Has(minion, _transformIdx))
                {
                    var mtf = (TransformComponent*)f.GetPointer(minion, _transformIdx);
                    if (mtf != null)
                    {
                        mtf->RawPosition = grounded;
                        if (f.Has(boss, _transformIdx))
                        {
                            var btf = (TransformComponent*)f.GetPointer(boss, _transformIdx);
                            // #74 Bug 1: Flip 180° around Y so +3.10m expulsion RootMotion exits OUT the rear abdomen, never through boss chest!
                            if (btf != null) mtf->Rotation = new FP { RawValue = WingedMotherCatalog.FlipYaw180Raw(btf->Rotation.RawValue) };
                        }
                    }
                }

                if (!EnsureUseNavData(f, minion, boss, grounded))
                {
                    if (f.IsVerified)
                        WingedMotherLog.Warn("[summon] PARASITE_SKIP_NO_NAVMESH src=egg_lay minion=" + minion.Raw + "; destroying unnavigable spawn");
                    DestroyIfExists(f, minion);
                    continue;
                }

                SpawningAPI.AddDespawnOnCulledComponent(f, minion);
                ApplyParasiteScaling(f, minion, boss);

                // #74 Bug 2: Seek SpawnA/B/C straight to 1.667s (k[100] exit frame) for crisp 0.567s / +3.10m expulsion slide!
                long spawnActGuid = WingedMotherCatalog.GetEggLaySpawnActionGuid(i);
                var spawnAction = spawnActGuid == WingedMotherCatalog.ParasiteSpawnAAction
                    ? defaultSpawnAction
                    : (WingedMotherAssets.FindAnyAsset<ActionData>(f, spawnActGuid) ?? defaultSpawnAction);
                long executedSpawnActionGuid = 0L;
                if (spawnAction != null)
                {
                    executedSpawnActionGuid = spawnAction.Guid.Value;
                    TryExecuteActionForce(f, minion, spawnAction, eggStartTime);
                }

                if (target.IsValid)
                    TrySetAiTarget(f, minion, target);

                lock (Sync)
                {
                    TrackedParasites[minion.Raw] = f.Number;
                    if (f.IsVerified) VerifiedLiveParasites.Add(minion.Raw);
                    _forceParasiteDiscoveryScan = true;
                }
                RecordEphemeralControllers(f, minion);

                int liveAfter = CountLiveOwnMinions(f, boss);
                if (f.IsVerified)
                {
                    _lastObservedLiveParasiteCount = liveAfter;
                    WingedMotherLog.Diag("EGG_LAY_SPAWN",
                        "[MOD_COMPLETION] encounter=" + StateMachine.EncounterId +
                        " minion=" + minion.Raw +
                        " parent=" + boss.Raw +
                        " castId=" + castId +
                        " timeInCombat=" + tic.ToString("F1", CultureInfo.InvariantCulture) + "s" +
                        " cdBase=" + NativeEggLayBaseCooldownSec.ToString("F1", CultureInfo.InvariantCulture) + "s" +
                        " sincePrevCast=" + FormatSincePrev(_lastEggCastSincePrevSec) +
                        " before=" + liveBefore +
                        " after=" + liveAfter + "/" + maxCap +
                        " origin=" + originSource +
                        " spawnAction=" + executedSpawnActionGuid +
                        " startSec=1.67" +
                        " pos=(" + FormatFp(grounded.X) + "," + FormatFp(grounded.Y) + "," + FormatFp(grounded.Z) + ")");
                }
                liveBefore = liveAfter;
            }
        }

        private static unsafe FPVector3 ResolveDeterministicEggLayOrigin(Frame f, EntityRef boss, int encounterId, int castId, out string source)
        {
            lock (Sync)
            {
                if (_cachedEggOriginEncounterId == encounterId && _cachedEggOriginCastId == castId)
                {
                    source = _cachedEggOriginSource;
                    return _cachedEggOriginPos;
                }

                if (_abdomenValid && _abdomenBossRaw == boss.Raw && (Environment.TickCount64 - _abdomenUpdatedTick) <= 2000L)
                {
                    _cachedEggOriginEncounterId = encounterId;
                    _cachedEggOriginCastId = castId;
                    _cachedEggOriginSource = "spawnLocation2";
                    _cachedEggOriginPos = new FPVector3
                    {
                        X = new FP { RawValue = (long)Math.Round(_abdomenX * 65536.0) },
                        Y = new FP { RawValue = (long)Math.Round(_abdomenY * 65536.0) },
                        Z = new FP { RawValue = (long)Math.Round(_abdomenZ * 65536.0) },
                    };
                    source = _cachedEggOriginSource;
                    return _cachedEggOriginPos;
                }
            }

            FPVector3 fallback = default;
            if (_transformIdx > 0 && f.Has(boss, _transformIdx))
            {
                var btf = (TransformComponent*)f.GetPointer(boss, _transformIdx);
                if (btf != null)
                {
                    fallback = btf->LocalToWorldPosition(new FPVector3
                    {
                        X = new FP { RawValue = 11469L },   // +0.175m
                        Y = new FP { RawValue = 54985L },   // +0.839m
                        Z = new FP { RawValue = -104858L }, // -1.600m
                    });
                }
            }

            lock (Sync)
            {
                _cachedEggOriginEncounterId = encounterId;
                _cachedEggOriginCastId = castId;
                _cachedEggOriginSource = "boss-rear-fallback";
                _cachedEggOriginPos = fallback;
            }
            source = "boss-rear-fallback";
            return fallback;
        }

        // ---- Summon 2: Scream Ceiling Drop (SpiderBatBossScreamAttackData.Spawn Prefix) ----

        private static unsafe bool HandleScreamSpawn(Frame f, EntityRef boss)
        {
            int castId = ReadLayer1ExecutionId(f, boss);
            if (castId < 0) return true;

            var cfg = WingedMotherConfig.Current;
            int maxCap = Math.Clamp(cfg.MaxLiveParasites, WingedMotherCatalog.MinMaxLiveParasites, WingedMotherCatalog.MaxMaxLiveParasites);
            int maxPerCast = Math.Clamp(cfg.ScreamMaxPerCast, WingedMotherCatalog.MinPerCastSpawns, WingedMotherCatalog.MaxPerCastSpawns);

            // MEDIUM-6: Fast-path check per-cast / disabled cap BEFORE scanning full world with CountLiveOwnMinions!
            bool preAllowed;
            string preReject;
            int spawnedThisCast;
            lock (Sync)
            {
                preAllowed = ScreamSpawnTracker.CanConsumeScreamSpawn(castId, f.Number, 0, maxCap, maxPerCast, out preReject);
                spawnedThisCast = ScreamSpawnTracker.SpawnedThisCast;
            }
            if (!preAllowed)
            {
                if (f.IsVerified && _lastScreamSkipLoggedCastId != castId)
                {
                    _lastScreamSkipLoggedCastId = castId;
                    WingedMotherLog.Diag("SCREAM_SPAWN_SKIP",
                        "encounter=" + StateMachine.EncounterId +
                        " castId=" + castId +
                        " reason=" + preReject +
                        " thisCast=" + spawnedThisCast + "/" + maxPerCast +
                        " maxCap=" + maxCap);
                }
                // Return true so native Update advances LastSpawnTime and throttles to 0.3s (zero 60 Hz scan storm!).
                return true;
            }

            int liveBefore = CountLiveOwnMinions(f, boss);
            bool allowed;
            string rejectReason;
            lock (Sync)
            {
                allowed = ScreamSpawnTracker.CanConsumeScreamSpawn(castId, f.Number, liveBefore, maxCap, maxPerCast, out rejectReason);
                spawnedThisCast = ScreamSpawnTracker.SpawnedThisCast;
            }
            if (!allowed)
            {
                if (f.IsVerified && _lastScreamSkipLoggedCastId != castId)
                {
                    _lastScreamSkipLoggedCastId = castId;
                    WingedMotherLog.Diag("SCREAM_SPAWN_SKIP",
                        "encounter=" + StateMachine.EncounterId +
                        " castId=" + castId +
                        " reason=" + rejectReason +
                        " live=" + liveBefore + "/" + maxCap +
                        " thisCast=" + spawnedThisCast + "/" + maxPerCast);
                }
                // Return true so native Update throttles calls to the native 0.3s cadence.
                return true;
            }

            if (_transformIdx <= 0 || !f.Has(boss, _transformIdx)) return true;
            var btf = (TransformComponent*)f.GetPointer(boss, _transformIdx);
            if (btf == null) return true;

            FPVector3 bossPos = btf->RawPosition;
            FP minRange = new FP { RawValue = (long)Math.Round(WingedMotherCatalog.DefaultScreamRangeMin * 65536.0) };
            FP maxRange = new FP { RawValue = (long)Math.Round(WingedMotherCatalog.DefaultScreamRangeMax * 65536.0) };
            FP twoPi = new FP { RawValue = WingedMotherCatalog.TwoPiRaw }; // 2 * PI

            // MEDIUM-4 / F-2: Retry up to 6 random ring candidates requiring actual NavMesh triangle within |dY| <= 3.0m (fallback: boss NavMesh pos; never void).
            double bossY = bossPos.Y.RawValue / 65536.0;
            FPVector3 navPos = default;
            bool foundNav = false;
            for (int attempt = 0; attempt < 6; ++attempt)
            {
                double distMeters = f.RNG->Next(minRange, maxRange).RawValue / 65536.0;
                double angleRad = f.RNG->Next(default(FP), twoPi).RawValue / 65536.0;

                var ringCandidate = new FPVector3
                {
                    X = new FP { RawValue = bossPos.X.RawValue + (long)Math.Round(Math.Sin(angleRad) * distMeters * 65536.0) },
                    Y = bossPos.Y,
                    Z = new FP { RawValue = bossPos.Z.RawValue + (long)Math.Round(Math.Cos(angleRad) * distMeters * 65536.0) },
                };

                if (TryProjectToNavMeshOnly(f, boss, ringCandidate, out navPos, searchRadiusMeters: 3.0) &&
                    Math.Abs((navPos.Y.RawValue / 65536.0) - bossY) <= 3.0)
                {
                    foundNav = true;
                    break;
                }
            }
            if (!foundNav)
            {
                foundNav = TryProjectToNavMeshOnly(f, boss, bossPos, out navPos, searchRadiusMeters: 4.0) &&
                           Math.Abs((navPos.Y.RawValue / 65536.0) - bossY) <= 3.0;
            }

            // R2-MEDIUM-1 / F-2: Pre-check NavMesh availability BEFORE SpawnMinion and return true on failure so native LastSpawnTime throttles to 0.3s!
            if (!foundNav || ResolveNavDataIndex(f, boss, navPos) <= 0)
            {
                if (f.IsVerified && _lastScreamSkipLoggedCastId != castId)
                {
                    _lastScreamSkipLoggedCastId = castId;
                    WingedMotherLog.Warn("[summon] PARASITE_SKIP_NO_NAVMESH src=scream castId=" + castId + "; throttling retries to 0.3s");
                }
                return true;
            }

            float safeDropHeight = WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(
                cfg.CeilingDropHeight,
                WingedMotherAssets.IsParasiteKillFallZeroed);

            // Fix native World-Y=0 bug (0x5AFCC6F-0x5AFCCF4): add drop height to navPos.Y, NEVER absolute 0!
            var dropPos = new FPVector3
            {
                X = navPos.X,
                Y = new FP { RawValue = navPos.Y.RawValue + (long)Math.Round(safeDropHeight * 65536.0) },
                Z = navPos.Z,
            };

            var parasiteRef = new AssetRefNpcData(new AssetGuid(WingedMotherCatalog.PrivateParasiteNpcGuid));
            EntityRef minion = SpawningAPI.SpawnMinion(f, boss, parasiteRef, false);
            if (!minion.IsValid || !EntityRefExtensions.Exists(minion, f))
            {
                if (f.IsVerified)
                    WingedMotherLog.Warn("[summon] SCREAM_SPAWN failed: SpawningAPI.SpawnMinion returned invalid");
                return true; // Throttle retries to native 0.3s cadence (R2-MEDIUM-1).
            }

            if (f.Has(minion, _transformIdx))
            {
                var mtf = (TransformComponent*)f.GetPointer(minion, _transformIdx);
                if (mtf != null)
                {
                    mtf->RawPosition = dropPos;
                    mtf->Rotation = f.RNG->Next(default(FP), twoPi);
                }
            }

            if (!EnsureUseNavData(f, minion, boss, navPos))
            {
                if (f.IsVerified)
                    WingedMotherLog.Warn("[summon] PARASITE_SKIP_NO_NAVMESH src=scream minion=" + minion.Raw + "; destroying unnavigable spawn");
                DestroyIfExists(f, minion);
                return true; // Throttle retries to native 0.3s cadence (R2-MEDIUM-1).
            }

            SpawningAPI.AddDespawnOnCulledComponent(f, minion);
            ApplyParasiteScaling(f, minion, boss);

            var dropAction = WingedMotherAssets.FindAnyAsset<ActionData>(f, WingedMotherCatalog.ParasiteSpawnFromCeilingAction);
            if (dropAction != null)
                TryExecuteActionForce(f, minion, dropAction);
            else if (f.IsVerified)
                WingedMotherLog.Warn("[summon] SCREAM missing ParasiteSpawnFromCeilingAction (" + WingedMotherCatalog.ParasiteSpawnFromCeilingAction + "); spawning without drop clip");

            if (AiUtils.TryGetTarget(f, boss, out EntityRef target) && target.IsValid)
                TrySetAiTarget(f, minion, target);

            // MEDIUM-4 / M-3: Commit spawn slot ONLY AFTER SpawnMinion & NavMesh binding succeed!
            int committedCount;
            lock (Sync)
            {
                PruneRolledBackTrackingLocked(f.Number, inclusive: true);
                ScreamSpawnTracker.CommitScreamSpawn(castId, f.Number);
                committedCount = ScreamSpawnTracker.SpawnedThisCast;
                if (f.IsVerified)
                    ScreamSpawnsByCastId[castId] = committedCount;
                TrackedParasites[minion.Raw] = f.Number;
                if (f.IsVerified) VerifiedLiveParasites.Add(minion.Raw);
                _forceParasiteDiscoveryScan = true;
            }
            RecordEphemeralControllers(f, minion);

            int liveAfter = CountLiveOwnMinions(f, boss);
            if (f.IsVerified)
            {
                _lastObservedLiveParasiteCount = liveAfter;
                double tic = ReadBossTimeInCombatSec(f, boss);

                WingedMotherLog.Diag("SCREAM_SPAWN",
                    "[MOD_SUBSTITUTION] encounter=" + StateMachine.EncounterId +
                    " minion=" + minion.Raw +
                    " parent=" + boss.Raw +
                    " castId=" + castId +
                    " thisCast=" + committedCount + "/" + maxPerCast +
                    " timeInCombat=" + tic.ToString("F1", CultureInfo.InvariantCulture) + "s" +
                    " cdBase=" + TunedScreamBaseCooldownSec.ToString("F1", CultureInfo.InvariantCulture) + "s" +
                    " sincePrevCast=" + FormatSincePrev(_lastScreamCastSincePrevSec) +
                    " before=" + liveBefore +
                    " after=" + liveAfter + "/" + maxCap +
                    " dropHeight=" + safeDropHeight.ToString("F1", CultureInfo.InvariantCulture) + "m" +
                    " navFound=" + foundNav +
                    " navPos=(" + FormatFp(navPos.X) + "," + FormatFp(navPos.Y) + "," + FormatFp(navPos.Z) + ")");
            }

            return true;
        }

        // ---- Exhaustive Cleanup & Verified Parasite Tracking ----

        private static unsafe void CleanupEncounterEntities(Frame f, EntityRef boss, bool destroyBoss, string reason)
        {
            int parasitesDestroyed = 0;
            int projectilesDestroyed = 0;

            lock (Sync)
            {
                ScratchIds.Clear();
                foreach (ulong id in TrackedParasites.Keys) ScratchIds.Add(id);
                foreach (ulong id in DeadParasiteCorpseDespawnSec.Keys)
                    if (!TrackedParasites.ContainsKey(id)) ScratchIds.Add(id);
                TrackedParasites.Clear();
                VerifiedLiveParasites.Clear();
                DeadParasiteCorpseDespawnSec.Clear();

                // R5 cold M-2: Keep boss controllers guarded during the 5.0s victory corpse window; clear all on boss destroy.
                if (destroyBoss || !boss.IsValid)
                {
                    TrackedEphemeralControllers.Clear();
                }
                else if (TrackedEphemeralControllers.Count > 0)
                {
                    PruneScratch.Clear();
                    foreach (var kv in TrackedEphemeralControllers)
                    {
                        if (kv.Value.OwnerPawnRaw != boss.Raw)
                            PruneScratch.Add(kv.Key);
                    }
                    for (int i = 0; i < PruneScratch.Count; ++i)
                        TrackedEphemeralControllers.Remove(PruneScratch[i]);
                }
            }

            // R5 cold M-1: Verify live MinionComponent.Parent == boss before destroying so a rolled-back recycled ID is never destroyed.
            for (int i = 0; i < ScratchIds.Count; ++i)
            {
                var candidate = new EntityRef { Raw = ScratchIds[i] };
                if (!boss.IsValid || !IsOwnedMinionOf(f, candidate, boss.Raw, 0UL))
                    continue;
                if (DestroyIfExists(f, candidate))
                    parasitesDestroyed++;
            }

            // Sweep any remaining MinionComponent.Parent == boss or ProjectileComponent.InstigatorRef == boss.
            if (boss.IsValid && (_minionIdx > 0 || _projectileIdx > 0))
            {
                _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
                _entityScanBuffer.Clear();
                f.GetAllEntityRefs(_entityScanBuffer);
                int total = _entityScanBuffer.Count;
                for (int i = 0; i < total; ++i)
                {
                    var e = _entityScanBuffer[i];
                    if (!e.IsValid || e.Raw == boss.Raw || !EntityRefExtensions.ExistsAndNotPendingDestruction(e, f))
                        continue;

                    if (_minionIdx > 0 && f.Has(e, _minionIdx))
                    {
                        var mc = (MinionComponent*)f.GetPointer(e, _minionIdx);
                        if (mc != null && mc->Parent.Raw == boss.Raw)
                        {
                            if (DestroyIfExists(f, e)) parasitesDestroyed++;
                            continue;
                        }
                    }

                    if (_projectileIdx > 0 && f.Has(e, _projectileIdx))
                    {
                        var pc = (ProjectileComponent*)f.GetPointer(e, _projectileIdx);
                        if (pc != null && pc->InstigatorRef.Raw == boss.Raw)
                        {
                            if (DestroyIfExists(f, e)) projectilesDestroyed++;
                        }
                    }
                }
            }

            // P21-B-MEDIUM-1: Synchronously abort any active PairedAction (PincerGrab) before destroying boss
            // so PairedActionSystem cannot hit CalculateDesiredVictimRotation on a destroyed attacker or leave hero locked/prone.
            if (boss.IsValid)
                AbortActiveBossPairedAction(f, boss);

            bool bossDestroyed = false;
            if (destroyBoss && boss.IsValid)
            {
                bossDestroyed = DestroyIfExists(f, boss);
                Interlocked.Exchange(ref _activeBossRaw, 0L);
            }

            PurgePrivateCorpseMarkers(f);

            lock (Sync)
            {
                EggTracker.Reset();
                ScreamSpawnTracker.Reset();
                ScreamInterrupt.Reset();
                ScreamSpawnsByCastId.Clear();
                FrenzyScatter.Reset();
                ObservedFrenzyProjectiles.Clear();
                _activeFrenzyCastId = -1;
                _activeFrenzyActionGuid = 0L;
                _activeFrenzyProjectileCount = 0;
                _lastLoggedActionGuid = 0L;
                _lastLoggedCastId = -1;
                _lastObservedLiveParasiteCount = 0;
                _lastScreamSkipLoggedCastId = -1;
                _lastEggSkipLoggedCastId = -1;
                _lastScatterLoggedCastId = -1;
                _forceParasiteDiscoveryScan = false;
                _lastEggCastSimTimeSec = -1.0;
                _lastEggCastSincePrevSec = -1.0;
                _lastScreamCastSimTimeSec = -1.0;
                _lastScreamCastSincePrevSec = -1.0;
                _activePincerCastId = -1;
                _activePincerActionGuid = 0L;
                _activePincerHitLogged = false;
                _activePincerMissLogged = false;
            }

            WingedMotherLog.Diag("CLEANUP",
                "reason=" + reason +
                " bossDestroyed=" + bossDestroyed +
                " parasitesDestroyed=" + parasitesDestroyed +
                " projectilesDestroyed=" + projectilesDestroyed);
        }

        private static unsafe void SyncVerifiedParasitesAndDespawnCorpses(Frame f, EntityRef boss, double simNowSec)
        {
            // 1. Discover any verified live minions owned by boss (handles spawns whose predicted frame rolled back).
            // P11-MEDIUM-1: Throttle fallback full-world discovery sweep to 4 Hz (plus immediate sweep right after spawns).
            if (boss.IsValid && _minionIdx > 0 && (_forceParasiteDiscoveryScan || (f.Number % 15) == 0))
            {
                _forceParasiteDiscoveryScan = false;
                _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
                _entityScanBuffer.Clear();
                f.GetAllEntityRefs(_entityScanBuffer);
                int total = _entityScanBuffer.Count;
                for (int i = 0; i < total; ++i)
                {
                    var e = _entityScanBuffer[i];
                    if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e, f)) continue;
                    if (!f.Has(e, _minionIdx)) continue;
                    var mc = (MinionComponent*)f.GetPointer(e, _minionIdx);
                    if (mc == null || mc->Parent.Raw != boss.Raw) continue;
                    if (IsEntityAlive(f, e, out _))
                    {
                        lock (Sync)
                        {
                            if (!TrackedParasites.ContainsKey(e.Raw))
                                TrackedParasites[e.Raw] = f.Number;
                            VerifiedLiveParasites.Add(e.Raw);
                        }
                        RecordEphemeralControllers(f, e);
                    }
                }
            }

            // 2. Check verified live parasites for real deaths & F-3 stranded-ledge reclaim (zero rollback phantoms!).
            ScratchIds.Clear();
            lock (Sync)
            {
                foreach (ulong id in VerifiedLiveParasites)
                    ScratchIds.Add(id);
            }

            bool hasBossPos = false;
            double bossX = 0.0, bossY = 0.0, bossZ = 0.0;
            if (boss.IsValid && _transformIdx > 0 && EntityRefExtensions.ExistsAndNotPendingDestruction(boss, f) && f.Has(boss, _transformIdx))
            {
                var btf = (TransformComponent*)f.GetPointer(boss, _transformIdx);
                if (btf != null)
                {
                    bossX = btf->RawPosition.X.RawValue / 65536.0;
                    bossY = btf->RawPosition.Y.RawValue / 65536.0;
                    bossZ = btf->RawPosition.Z.RawValue / 65536.0;
                    hasBossPos = true;
                }
            }

            bool anyDied = false;
            for (int i = 0; i < ScratchIds.Count; ++i)
            {
                var pe = new EntityRef { Raw = ScratchIds[i] };
                bool exists = pe.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(pe, f);
                bool alive = exists && IsEntityAlive(f, pe, out _);
                if (!alive)
                {
                    lock (Sync)
                    {
                        VerifiedLiveParasites.Remove(pe.Raw);
                        if (exists)
                            DeadParasiteCorpseDespawnSec[pe.Raw] = simNowSec + ParasiteCorpseDespawnDelaySec;
                        else
                        {
                            TrackedParasites.Remove(pe.Raw);
                            RemoveControllersForOwnerLocked(pe.Raw);
                        }
                    }
                    anyDied = true;
                    WingedMotherLog.Diag("PARASITE_DIED",
                        "encounter=" + StateMachine.EncounterId +
                        " minion=" + pe.Raw +
                        " exists=" + exists);
                    continue;
                }

                // F-3: Reclaim live parasites stranded far below or far away from Boss (e.g. solid lower ledge with KillFallHeight=0).
                if (hasBossPos && _transformIdx > 0 && f.Has(pe, _transformIdx))
                {
                    var ptf = (TransformComponent*)f.GetPointer(pe, _transformIdx);
                    if (ptf != null)
                    {
                        double pX = ptf->RawPosition.X.RawValue / 65536.0;
                        double pY = ptf->RawPosition.Y.RawValue / 65536.0;
                        double pZ = ptf->RawPosition.Z.RawValue / 65536.0;
                        if (WingedMotherPolicy.IsParasiteStranded(bossX, bossY, bossZ, pX, pY, pZ))
                        {
                            if (IsOwnedMinionOf(f, pe, boss.Raw, 0UL))
                                DestroyIfExists(f, pe);
                            lock (Sync)
                            {
                                VerifiedLiveParasites.Remove(pe.Raw);
                                DeadParasiteCorpseDespawnSec.Remove(pe.Raw);
                                TrackedParasites.Remove(pe.Raw);
                                RemoveControllersForOwnerLocked(pe.Raw);
                            }
                            anyDied = true;
                            double horizDist = Math.Sqrt((pX - bossX) * (pX - bossX) + (pZ - bossZ) * (pZ - bossZ));
                            WingedMotherLog.Info(
                                "[parasite] reclaimed stranded parasite=" + pe.Raw +
                                " encounter=" + StateMachine.EncounterId +
                                " dropY=" + (bossY - pY).ToString("F1", CultureInfo.InvariantCulture) + "m" +
                                " horizDist=" + horizDist.ToString("F1", CultureInfo.InvariantCulture) + "m");
                        }
                    }
                }
            }

            // 3. Auto-despawn dead parasite corpses after ~3.5s so native CheckOwnMinionCount frees the AI summon slot promptly (LOW-2).
            ScratchIds.Clear();
            lock (Sync)
            {
                foreach (var kv in DeadParasiteCorpseDespawnSec)
                {
                    if (simNowSec >= kv.Value)
                        ScratchIds.Add(kv.Key);
                }
            }
            for (int i = 0; i < ScratchIds.Count; ++i)
            {
                ulong deadRaw = ScratchIds[i];
                var deadEntity = new EntityRef { Raw = deadRaw };
                if (boss.IsValid && IsOwnedMinionOf(f, deadEntity, boss.Raw, 0UL))
                    DestroyIfExists(f, deadEntity);
                lock (Sync)
                {
                    DeadParasiteCorpseDespawnSec.Remove(deadRaw);
                    TrackedParasites.Remove(deadRaw);
                    RemoveControllersForOwnerLocked(deadRaw);
                }
            }

            if (anyDied)
            {
                // P29-G-MEDIUM-1: Immediately purge dead Bat Parasite CorpseMarkers so Necromancy Revive cannot raise unswapped green donor worms.
                PurgePrivateCorpseMarkers(f);
            }

            if (anyDied && boss.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(boss, f))
            {
                int nowLive;
                lock (Sync) nowLive = VerifiedLiveParasites.Count;
                if (nowLive != _lastObservedLiveParasiteCount)
                {
                    int cap = Math.Clamp(
                        WingedMotherConfig.Current.MaxLiveParasites,
                        WingedMotherCatalog.MinMaxLiveParasites,
                        WingedMotherCatalog.MaxMaxLiveParasites);
                    WingedMotherLog.Diag("PARASITE_COUNT",
                        "encounter=" + StateMachine.EncounterId +
                        " liveOwnMinions " + _lastObservedLiveParasiteCount + " -> " + nowLive +
                        "/" + cap);
                    _lastObservedLiveParasiteCount = nowLive;
                }
            }
        }

        private static unsafe int CountLiveOwnMinions(Frame f, EntityRef boss)
        {
            if (f == null || !boss.IsValid || _minionIdx <= 0) return 0;

            _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
            _entityScanBuffer.Clear();
            f.GetAllEntityRefs(_entityScanBuffer);

            int count = 0;
            int total = _entityScanBuffer.Count;
            for (int i = 0; i < total; ++i)
            {
                var e = _entityScanBuffer[i];
                if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e, f)) continue;
                if (!f.Has(e, _minionIdx)) continue;
                var mc = (MinionComponent*)f.GetPointer(e, _minionIdx);
                if (mc != null && mc->Parent.Raw == boss.Raw && IsEntityAlive(f, e, out _))
                    count++;
            }
            return count;
        }

        // ---- Quantum Non-Generic Component / Navigation / Utility Helpers ----

        private static void EnsureComponentIndices()
        {
            if (_indicesResolved) return;

            _transformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
            _healthIdx = ComponentTypeId.GetComponentIndex("HealthComponent");
            _actionIdx = ComponentTypeId.GetComponentIndex("ActionComponent");
            _minionIdx = ComponentTypeId.GetComponentIndex("MinionComponent");
            _projectileIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
            _useNavIdx = ComponentTypeId.GetComponentIndex("UseNavDataComponent");
            _raisedMinionIdx = ComponentTypeId.GetComponentIndex("RaisedMinionComponent");
            _pawnIdx = ComponentTypeId.GetComponentIndex("PawnComponent");
            _aiControllerIdx = ComponentTypeId.GetComponentIndex("AiControllerComponent");
            _levelIdx = ComponentTypeId.GetComponentIndex("LevelComponent");
            _attrIdx = ComponentTypeId.GetComponentIndex("AttributeComponent");
            _statsIdx = ComponentTypeId.GetComponentIndex("StatsComponent");
            _affixIdx = ComponentTypeId.GetComponentIndex("AffixComponent");
            _movementIdx = ComponentTypeId.GetComponentIndex("MovementComponent");
            _heroIdx = ComponentTypeId.GetComponentIndex("HeroComponent");
            _entityIdx = ComponentTypeId.GetComponentIndex("EntityComponent");
            _corpseMarkerIdx = ComponentTypeId.GetComponentIndex("CorpseMarkerComponent");

            try
            {
                IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
                IntPtr fAmt = healthClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount") : IntPtr.Zero;
                IntPtr fMax = healthClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_maxAmount") : IntPtr.Zero;
                if (fAmt != IntPtr.Zero && fMax != IntPtr.Zero)
                {
                    int amtOff = checked((int)IL2CPP.il2cpp_field_get_offset(fAmt)) - 2 * IntPtr.Size;
                    int maxOff = checked((int)IL2CPP.il2cpp_field_get_offset(fMax)) - 2 * IntPtr.Size;
                    if (WingedMotherCatalog.ValidateHealthComponentOffsets(amtOff, maxOff))
                    {
                        _healthAmountOffset = amtOff;
                        _healthMaxAmountOffset = maxOff;
                        _healthOffsetsValid = true;
                    }
                    else
                    {
                        WingedMotherLog.Error("[simulation] HealthComponent offset mismatch: amount=0x" +
                            amtOff.ToString("X") + " max=0x" + maxOff.ToString("X"));
                    }
                }
            }
            catch (Exception ex)
            {
                WingedMotherLog.Error("[simulation] HealthComponent offset check failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            try
            {
                RuntimeHelpers.RunClassConstructor(typeof(MovementComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(MovementInternal).TypeHandle);
                IntPtr mvClass = Il2CppClassPointerStore<MovementComponent>.NativeClassPtr;
                IntPtr mvIntClass = Il2CppClassPointerStore<MovementInternal>.NativeClassPtr;
                IntPtr fInternal = mvClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(mvClass, "Internal") : IntPtr.Zero;
                IntPtr fKnockdown = mvIntClass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(mvIntClass, "IsKnockdown") : IntPtr.Zero;
                if (fInternal != IntPtr.Zero && fKnockdown != IntPtr.Zero &&
                    IL2CPP.il2cpp_class_is_valuetype(mvClass) && IL2CPP.il2cpp_class_is_valuetype(mvIntClass))
                {
                    int internalOff = checked((int)IL2CPP.il2cpp_field_get_offset(fInternal)) - 2 * IntPtr.Size;
                    int kdOff = checked((int)IL2CPP.il2cpp_field_get_offset(fKnockdown)) - 2 * IntPtr.Size;
                    int totalOff = checked(internalOff + kdOff);
                    if (internalOff == 0x80 && kdOff == 0x14 && totalOff == 0x94)
                    {
                        _movementKnockdownOffset = totalOff;
                        _movementKnockdownOffsetValid = true;
                    }
                    else
                    {
                        WingedMotherLog.Warn("[simulation] MovementComponent knockdown offset mismatch: internal=0x" +
                            internalOff.ToString("X") + " kd=0x" + kdOff.ToString("X"));
                    }
                }
            }
            catch (Exception ex)
            {
                WingedMotherLog.Warn("[simulation] MovementComponent offset check failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            _indicesResolved = true;
            WingedMotherLog.Diag("INDICES",
                "transform=" + _transformIdx + " health=" + _healthIdx +
                " hpOffValid=" + _healthOffsetsValid + " action=" + _actionIdx +
                " minion=" + _minionIdx + " proj=" + _projectileIdx +
                " useNav=" + _useNavIdx + " raised=" + _raisedMinionIdx +
                " pawn=" + _pawnIdx + " aiCtrl=" + _aiControllerIdx + " level=" + _levelIdx +
                " attr=" + _attrIdx + " stats=" + _statsIdx + " affix=" + _affixIdx +
                " move=" + _movementIdx + " hero=" + _heroIdx + " entity=" + _entityIdx +
                " corpseMarker=" + _corpseMarkerIdx +
                " kdOffValid=" + _movementKnockdownOffsetValid);
        }

        private static unsafe void ApplyParasiteScaling(Frame f, EntityRef minion, EntityRef boss)
        {
            if (_ownershipMode == (int)EncounterOwnershipMode.ExternalScene)
            {
                ApplyExternalSceneParasiteScaling(f, minion, boss);
                return;
            }

            ApplyHeroLevelFloorScaling(f, minion, default, "parasite");
        }

        private static unsafe void ApplyExternalSceneParasiteScaling(Frame f, EntityRef minion, EntityRef boss)
        {
            if (f == null || !minion.IsValid || !EntityRefExtensions.Exists(minion, f)) return;

            bool shouldScale = false;
            int bossLv = ReadEntityEffectiveLevel(f, boss);
            int areaLv = 0;
            int targetLv = 0;
            LevelComponent* entLvComp = null;

            if (_levelIdx > 0 && f.Has(minion, _levelIdx))
            {
                entLvComp = (LevelComponent*)f.GetPointer(minion, _levelIdx);
                if (entLvComp != null)
                {
                    areaLv = entLvComp->m_level + entLvComp->m_levelOffset;
                    targetLv = WingedMotherFourthTrialPolicy.ComputeExternalSceneParasiteLevel(bossLv, areaLv);
                    shouldScale = bossLv > 0 && targetLv != areaLv;
                }
            }

            bool needSyncAffix = _affixIdx <= 0 || !f.Has(minion, _affixIdx);
            if (!shouldScale && !needSyncAffix) return;

            if (shouldScale && entLvComp != null)
            {
                entLvComp->m_level = targetLv;
                entLvComp->m_levelOffset = 0;
            }

            if (_attrIdx > 0 && f.Has(minion, _attrIdx) && _statsIdx > 0 && f.Has(minion, _statsIdx))
            {
                var attrPtr = (AttributeComponent*)f.GetPointer(minion, _attrIdx);
                var statsPtr = (StatsComponent*)f.GetPointer(minion, _statsIdx);
                if (attrPtr != null && statsPtr != null)
                {
                    var npcData = WingedMotherAssets.FindAnyAsset<NpcData>(f, WingedMotherCatalog.PrivateParasiteNpcGuid);
                    if (shouldScale)
                    {
                        attrPtr->Clear();
                        StatsSystem.Npc.DistributeAttributes(f, minion, npcData);
                    }
                    if (needSyncAffix && npcData != null)
                        AffixSystem.DistributeAffixes(f, minion, npcData);
                    StatsSystem.UpdateStatsCache(f, minion, attrPtr, statsPtr);
                    StatsSystem.Npc.RestoreInitialStats(f, minion, false);
                }
            }

            if (f.IsVerified)
            {
                double maxHp = 0.0;
                if (_healthOffsetsValid && _healthIdx > 0 && f.Has(minion, _healthIdx))
                {
                    byte* hptr = (byte*)f.GetPointer(minion, _healthIdx);
                    if (hptr != null)
                        maxHp = *(long*)(hptr + _healthMaxAmountOffset) / 65536.0;
                }
                if (shouldScale)
                {
                    WingedMotherLog.Diag("LEVEL_SCALED",
                        "[MOD_COMPLETION] role=parasite source=scene-boss" +
                        " entity=" + minion.Raw +
                        " areaLv=" + areaLv +
                        " bossLv=" + bossLv +
                        " effectiveLv=" + targetLv +
                        " maxHp=" + maxHp.ToString("F0", CultureInfo.InvariantCulture));
                }
                else if (needSyncAffix)
                {
                    WingedMotherLog.Diag("PARASITE_AFFIX_SYNC",
                        "[NATIVE_BUG_FIX] role=parasite source=scene-boss" +
                        " entity=" + minion.Raw +
                        " maxHp=" + maxHp.ToString("F0", CultureInfo.InvariantCulture));
                }
            }
        }

        private static unsafe void ApplyHeroLevelFloorScaling(Frame f, EntityRef entity, EntityRef hero, string role)
        {
            if (f == null || !entity.IsValid || !EntityRefExtensions.Exists(entity, f)) return;

            bool isBoss = role == "boss";
            bool shouldScale = false;
            int heroLv = 0;
            int areaLv = 0;
            int effectiveLv = 0;
            LevelComponent* entLvComp = null;

            if (WingedMotherConfig.Current.ScaleToHeroLevelFloor && _levelIdx > 0 && f.Has(entity, _levelIdx))
            {
                if (!hero.IsValid || !EntityRefExtensions.Exists(hero, f))
                    hero = ResolveLocalHero(f);
                if (hero.IsValid && f.Has(hero, _levelIdx))
                {
                    var heroLvComp = (LevelComponent*)f.GetPointer(hero, _levelIdx);
                    entLvComp = (LevelComponent*)f.GetPointer(entity, _levelIdx);
                    if (heroLvComp != null && entLvComp != null)
                    {
                        heroLv = heroLvComp->m_level + heroLvComp->m_levelOffset;
                        areaLv = entLvComp->m_level + entLvComp->m_levelOffset;
                        effectiveLv = WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(areaLv, heroLv);
                        shouldScale = effectiveLv > areaLv;
                    }
                }
            }

            // Native StatsSystem.Npc.InitializeStats (@ 0x5E0768A) only invokes AffixSystem.DistributeAffixes
            // synchronously for EnemyType.Boss (3); non-boss NPCs defer enemyAffixWorm (-80% HP, -50% Dmg) to
            // AffixSystem.UpdateAffixDistribution (only within 25m of a player), leaving newly spawned parasites
            // at 950 HP instead of 190 HP. DistributeAffixes (@ 0x5DE0460) is binary-verified idempotent
            // (Frame.AddOrGet<AffixComponent> @ 0x60D30, clears Affixes @ 0x5DE08F9, overwrites DefaultAffix
            // @ 0x5DE090D), and adding AffixComponent excludes the entity from UpdateAffixDistribution Loop 1.
            bool needSyncAffix = !isBoss && (_affixIdx <= 0 || !f.Has(entity, _affixIdx));
            if (!shouldScale && !needSyncAffix) return;

            if (shouldScale && entLvComp != null)
            {
                entLvComp->m_level = effectiveLv;
                entLvComp->m_levelOffset = 0;
            }

            if (_attrIdx > 0 && f.Has(entity, _attrIdx) && _statsIdx > 0 && f.Has(entity, _statsIdx))
            {
                var attrPtr = (AttributeComponent*)f.GetPointer(entity, _attrIdx);
                var statsPtr = (StatsComponent*)f.GetPointer(entity, _statsIdx);
                if (attrPtr != null && statsPtr != null)
                {
                    // R5 cold L-1: Pass private NpcData (matching native StatsSystem.Npc.InitializeStats) instead of null.
                    var npcData = WingedMotherAssets.FindAnyAsset<NpcData>(
                        f,
                        isBoss ? WingedMotherCatalog.PrivateBossNpcGuid : WingedMotherCatalog.PrivateParasiteNpcGuid);
                    if (shouldScale)
                    {
                        attrPtr->Clear();
                        StatsSystem.Npc.DistributeAttributes(f, entity, npcData);
                    }
                    if (needSyncAffix && npcData != null)
                        AffixSystem.DistributeAffixes(f, entity, npcData);
                    StatsSystem.UpdateStatsCache(f, entity, attrPtr, statsPtr);
                    StatsSystem.Npc.RestoreInitialStats(f, entity, false);
                }
            }

            if (f.IsVerified)
            {
                double maxHp = 0.0;
                if (_healthOffsetsValid && _healthIdx > 0 && f.Has(entity, _healthIdx))
                {
                    byte* hptr = (byte*)f.GetPointer(entity, _healthIdx);
                    if (hptr != null)
                        maxHp = *(long*)(hptr + _healthMaxAmountOffset) / 65536.0;
                }
                if (shouldScale)
                {
                    WingedMotherLog.Diag("LEVEL_SCALED",
                        "[MOD_COMPLETION] role=" + role +
                        " entity=" + entity.Raw +
                        " areaLv=" + areaLv +
                        " heroLv=" + heroLv +
                        " effectiveLv=" + effectiveLv +
                        " maxHp=" + maxHp.ToString("F0", CultureInfo.InvariantCulture));
                }
                else if (needSyncAffix)
                {
                    WingedMotherLog.Diag("PARASITE_AFFIX_SYNC",
                        "[NATIVE_BUG_FIX] role=" + role +
                        " entity=" + entity.Raw +
                        " maxHp=" + maxHp.ToString("F0", CultureInfo.InvariantCulture));
                }
            }
        }

        private static bool HasRaisedMinion(Frame f, EntityRef e)
            => _raisedMinionIdx > 0 && f != null && e.IsValid && f.Has(e, _raisedMinionIdx);

        private static unsafe bool IsEntityAlive(Frame f, EntityRef e, out float hpRatio)
        {
            hpRatio = 1.0f;
            if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e, f))
            {
                hpRatio = 0f;
                return false;
            }

            if (_healthOffsetsValid && _healthIdx > 0 && f.Has(e, _healthIdx))
            {
                byte* ptr = (byte*)f.GetPointer(e, _healthIdx);
                if (ptr != null)
                {
                    long curRaw = *(long*)(ptr + _healthAmountOffset);
                    long maxRaw = *(long*)(ptr + _healthMaxAmountOffset);
                    if (maxRaw > 0L)
                        hpRatio = Math.Clamp((float)((double)curRaw / maxRaw), 0f, 1f);
                    else
                        hpRatio = curRaw > 0L ? 1f : 0f;
                    return curRaw > 0L;
                }
            }

            return true;
        }

        private static unsafe int ReadLayer1ExecutionId(Frame f, EntityRef e)
        {
            if (_actionIdx <= 0 || !f.Has(e, _actionIdx)) return -1;
            byte* ac = (byte*)f.GetPointer(e, _actionIdx);
            if (ac == null) return -1;
            return *(int*)(ac + 0x18); // ActionComponent.CurrentExecutionRequestId[1]
        }

        private static unsafe bool ReadBossActionState(
            Frame f,
            EntityRef boss,
            out long actionGuid,
            out int castId,
            out float actionTimeSec,
            out bool isPairedMiss,
            out bool isPairedHit)
        {
            actionGuid = 0L;
            castId = -1;
            actionTimeSec = 0f;
            isPairedMiss = false;
            isPairedHit = false;
            if (_actionIdx <= 0 || !f.Has(boss, _actionIdx)) return false;

            byte* ac = (byte*)f.GetPointer(boss, _actionIdx);
            if (ac == null) return false;

            long layer1Guid = *(long*)(ac + 0x38); // ActionComponent._Data_[1]
            long layer0Guid = *(long*)(ac + 0x30); // ActionComponent._Data_[0]
            if (layer1Guid != 0L)
            {
                actionGuid = layer1Guid;
                castId = *(int*)(ac + 0x18); // CurrentExecutionRequestId[1]

                // CRITICAL-3 / HIGH-2 / R2-LOW-1 / P18-LOW-2 / P21-A-LOW-1: Resolve live PairedActionComponent director for PincerGrab
                // with single-entry (guid, storagePtr) per-realm cache so 28 non-dummy Layer-1 actions do 0 IL2CPP allocations at 60 Hz.
                long storagePtr = WingedMotherAssets.ActiveStoragePtr;
                PairedActionDummyActionData dummy;
                if (layer1Guid == _lastCheckedLayer1Guid && storagePtr == _lastCheckedLayer1StoragePtr)
                {
                    dummy = _lastCheckedDummyAsset;
                    if (dummy != null && dummy.Pointer == IntPtr.Zero)
                        dummy = null;
                }
                else
                {
                    dummy = WingedMotherAssets.FindAnyAsset<PairedActionDummyActionData>(f, layer1Guid);
                    _lastCheckedLayer1Guid = layer1Guid;
                    _lastCheckedLayer1StoragePtr = storagePtr;
                    _lastCheckedDummyAsset = dummy;
                }
                if (dummy != null)
                {
                    PairedActionComponent* pac = dummy.GetDirectorComponent(f, boss);
                    if (pac != null && pac->Data.Id.Value != 0L)
                    {
                        actionGuid = pac->Data.Id.Value;
                        isPairedMiss = pac->InstanceData.FailedLockVictim.Value != 0;
                        isPairedHit = pac->InstanceData.VictimLocked.Value != 0 || pac->InstanceData.WasVictimLocked.Value != 0;
                        float directorTime = (float)(pac->InstanceData.Time.RawValue / 65536.0);
                        actionTimeSec = isPairedMiss
                            ? Math.Max(0f, directorTime - PincerGrabMissTimeOffsetSec)
                            : directorTime;
                        return true;
                    }
                }
            }
            else
            {
                actionGuid = layer0Guid;
                castId = *(int*)(ac + 0x14); // CurrentExecutionRequestId[0]
            }

            long timeRaw = *(long*)(ac + 0xD8); // ActionCtx (+0x70) + Time (+0x68)
            actionTimeSec = (float)(timeRaw / 65536.0);
            return true;
        }

        // Replaces AiUtils.TryGetAiControllerComponentFromPawn(out AiControllerComponent*), whose Il2CppInterop
        // out-pointer wrapper emits UIntPtr..ctor(IntPtr) missing in .NET 6.0.36 (MissingMethodException).
        private static unsafe AiControllerComponent* TryResolveAiController(Frame f, EntityRef npc)
        {
            if (f == null || !npc.IsValid || _aiControllerIdx <= 0) return null;
            if (_pawnIdx > 0 && f.Has(npc, _pawnIdx))
            {
                var pawn = (PawnComponent*)f.GetPointer(npc, _pawnIdx);
                if (pawn != null)
                {
                    EntityRef ctrl = pawn->ControllerRef;
                    if (ctrl.IsValid && EntityRefExtensions.Exists(ctrl, f) && f.Has(ctrl, _aiControllerIdx))
                        return (AiControllerComponent*)f.GetPointer(ctrl, _aiControllerIdx);
                }
            }
            if (f.Has(npc, _aiControllerIdx))
                return (AiControllerComponent*)f.GetPointer(npc, _aiControllerIdx);
            return null;
        }

        private static unsafe double ReadBossTimeInCombatSec(Frame f, EntityRef boss)
        {
            var ai = TryResolveAiController(f, boss);
            if (ai != null)
                return ai->TimeInCombat(f).RawValue / 65536.0;
            return 0.0;
        }

        private static unsafe void TrySetAiTarget(Frame f, EntityRef npc, EntityRef target)
        {
            if (!npc.IsValid || !target.IsValid) return;
            var ai = TryResolveAiController(f, npc);
            if (ai != null)
                ai->SetAttackTarget(f, target);
        }

        private static unsafe void TryExecuteActionForce(Frame f, EntityRef npc, ActionData action, FP startTime = default)
        {
            if (action == null || _actionIdx <= 0 || !f.Has(npc, _actionIdx)) return;
            var ac = (ActionComponent*)f.GetPointer(npc, _actionIdx);
            if (ac == null) return;
            ac->Execute(f, action, null, false, startTime, ActionComponent.ActionLayer, false, true, default(RuntimeActionAndOverrideRef));
        }

        private static unsafe int ResolveNavDataIndex(Frame f, EntityRef referenceEntity, FPVector3 worldPos)
        {
            if (_useNavIdx <= 0) return 0;
            int navIndex = 0;

            // R5 cold L-2 / F-2: Prefer strict NavMesh containing worldPos (loose: false) first, then loose: true, then referenceEntity.
            var nav = NavMeshAPI.GetActiveNavMeshFor(f, worldPos, false) ??
                      NavMeshAPI.GetActiveNavMeshFor(f, worldPos, true);
            if (nav != null && f.InstanceDataStorage != null)
                navIndex = f.InstanceDataStorage.Lookup(nav).m_index;

            if (navIndex <= 0 && referenceEntity.IsValid && f.Has(referenceEntity, _useNavIdx))
                navIndex = *(int*)f.GetPointer(referenceEntity, _useNavIdx);

            return navIndex;
        }

        private static unsafe bool EnsureUseNavData(Frame f, EntityRef targetEntity, EntityRef referenceEntity, FPVector3 worldPos)
        {
            if (_useNavIdx <= 0 || !targetEntity.IsValid) return false;

            int navIndex = ResolveNavDataIndex(f, referenceEntity, worldPos);
            if (navIndex > 0)
            {
                int localCopy = navIndex; // Stack copy required: Frame.Set can reallocate component buffers!
                f.Set(targetEntity, _useNavIdx, &localCopy);
                return true;
            }

            return f.Has(targetEntity, _useNavIdx);
        }

        // F-2: Multi-angle NavMesh-only Boss spawn search (9.0/6.5/4.5m x 8 angles, then heroPos fallback) requiring actual NavMesh triangle & |dY| <= 2.5m.
        private static bool TryResolveBossSpawnPosition(
            Frame f,
            EntityRef hero,
            FPVector3 heroPos,
            double fx,
            double fz,
            out FPVector3 spawnPos)
        {
            spawnPos = default;
            double heroX = heroPos.X.RawValue / 65536.0;
            double heroY = heroPos.Y.RawValue / 65536.0;
            double heroZ = heroPos.Z.RawValue / 65536.0;

            var distances = WingedMotherPolicy.BossSpawnCandidateDistances;
            var angles = WingedMotherPolicy.BossSpawnCandidateAnglesDeg;
            for (int d = 0; d < distances.Length; ++d)
            {
                double dist = distances[d];
                for (int a = 0; a < angles.Length; ++a)
                {
                    WingedMotherPolicy.ComputeBossSpawnCandidate(
                        heroX, heroZ, fx, fz, angles[a], dist, out double candX, out double candZ);
                    var desired = new FPVector3
                    {
                        X = new FP { RawValue = (long)Math.Round(candX * 65536.0) },
                        Y = heroPos.Y,
                        Z = new FP { RawValue = (long)Math.Round(candZ * 65536.0) },
                    };
                    if (TryProjectToNavMeshOnly(f, hero, desired, out FPVector3 navHit, searchRadiusMeters: 2.5) &&
                        Math.Abs((navHit.Y.RawValue / 65536.0) - heroY) <= 2.5)
                    {
                        spawnPos = navHit;
                        return true;
                    }
                }
            }

            if (TryProjectToNavMeshOnly(f, hero, heroPos, out FPVector3 heroNavHit, searchRadiusMeters: 3.0) &&
                Math.Abs((heroNavHit.Y.RawValue / 65536.0) - heroY) <= 2.5)
            {
                spawnPos = heroNavHit;
                return true;
            }

            return false;
        }

        private static string FormatSincePrev(double sincePrevSec)
            => sincePrevSec >= 0.0 ? sincePrevSec.ToString("F1", CultureInfo.InvariantCulture) + "s" : "first";

        private static unsafe bool IsOwnedMinionOf(Frame f, EntityRef entity, ulong bossRawA, ulong bossRawB)
        {
            if (f == null || !entity.IsValid || _minionIdx <= 0) return false;
            if (bossRawA == 0UL && bossRawB == 0UL) return false;
            if (!EntityRefExtensions.Exists(entity, f) || !f.Has(entity, _minionIdx)) return false;
            var mc = (MinionComponent*)f.GetPointer(entity, _minionIdx);
            if (mc == null || !mc->Parent.IsValid) return false;
            ulong parentRaw = mc->Parent.Raw;
            return (bossRawA != 0UL && parentRaw == bossRawA) || (bossRawB != 0UL && parentRaw == bossRawB);
        }

        private static unsafe bool IsPawnControllerOf(Frame f, ulong pawnRaw, ulong controllerRaw)
        {
            if (f == null || pawnRaw == 0UL || controllerRaw == 0UL || _pawnIdx <= 0) return false;
            var pawn = new EntityRef { Raw = pawnRaw };
            if (!pawn.IsValid || !EntityRefExtensions.Exists(pawn, f) || !f.Has(pawn, _pawnIdx)) return false;
            var pc = (PawnComponent*)f.GetPointer(pawn, _pawnIdx);
            if (pc == null) return false;
            return (pc->ControllerRef.IsValid && pc->ControllerRef.Raw == controllerRaw) ||
                   (pc->InteractionControllerRef.IsValid && pc->InteractionControllerRef.Raw == controllerRaw);
        }

        private static unsafe void RecordEphemeralControllers(Frame f, EntityRef pawn)
        {
            if (f == null || !pawn.IsValid || _pawnIdx <= 0 || !EntityRefExtensions.Exists(pawn, f) || !f.Has(pawn, _pawnIdx))
                return;
            var pc = (PawnComponent*)f.GetPointer(pawn, _pawnIdx);
            if (pc == null) return;
            ulong ctrlRaw = pc->ControllerRef.IsValid && pc->ControllerRef.Raw != pawn.Raw ? pc->ControllerRef.Raw : 0UL;
            ulong interRaw = pc->InteractionControllerRef.IsValid && pc->InteractionControllerRef.Raw != pawn.Raw ? pc->InteractionControllerRef.Raw : 0UL;
            if (ctrlRaw == 0UL && interRaw == 0UL) return;

            int frameNum = f.Number;
            lock (Sync)
            {
                if (ctrlRaw != 0UL)
                    TrackedEphemeralControllers[ctrlRaw] = (pawn.Raw, frameNum);
                if (interRaw != 0UL)
                    TrackedEphemeralControllers[interRaw] = (pawn.Raw, frameNum);
            }
        }

        private static void PruneRolledBackTrackingLocked(int frameNumber, bool inclusive)
        {
            if (TrackedParasites.Count > 0)
            {
                PruneScratch.Clear();
                foreach (var kv in TrackedParasites)
                {
                    if (inclusive ? kv.Value >= frameNumber : kv.Value > frameNumber)
                        PruneScratch.Add(kv.Key);
                }
                for (int i = 0; i < PruneScratch.Count; ++i)
                    TrackedParasites.Remove(PruneScratch[i]);
            }

            if (TrackedEphemeralControllers.Count > 0)
            {
                ulong activeBoss = unchecked((ulong)Interlocked.Read(ref _activeBossRaw));
                ulong corpseBoss = unchecked((ulong)Interlocked.Read(ref _lingeringBossCorpseRaw));
                PruneScratch.Clear();
                foreach (var kv in TrackedEphemeralControllers)
                {
                    ulong owner = kv.Value.OwnerPawnRaw;
                    if ((activeBoss != 0UL && owner == activeBoss) || (corpseBoss != 0UL && owner == corpseBoss))
                        continue;
                    if (inclusive ? kv.Value.SpawnFrame >= frameNumber : kv.Value.SpawnFrame > frameNumber)
                        PruneScratch.Add(kv.Key);
                }
                for (int i = 0; i < PruneScratch.Count; ++i)
                    TrackedEphemeralControllers.Remove(PruneScratch[i]);
            }
        }

        private static void RemoveControllersForOwnerLocked(ulong ownerPawnRaw)
        {
            if (ownerPawnRaw == 0UL || TrackedEphemeralControllers.Count == 0) return;
            PruneScratch.Clear();
            foreach (var kv in TrackedEphemeralControllers)
            {
                if (kv.Value.OwnerPawnRaw == ownerPawnRaw)
                    PruneScratch.Add(kv.Key);
            }
            for (int i = 0; i < PruneScratch.Count; ++i)
                TrackedEphemeralControllers.Remove(PruneScratch[i]);
        }

        private static bool TryProjectToNavMeshOnly(
            Frame f,
            EntityRef refEntity,
            FPVector3 desired,
            out FPVector3 navPos,
            double searchRadiusMeters = 6.0)
        {
            navPos = desired;
            try
            {
                var nav = NavMeshAPI.GetActiveNavMeshFor(f, desired, false) ??
                          NavMeshAPI.GetActiveNavMeshFor(f, desired, true);
                if (nav == null && refEntity.IsValid)
                    nav = NavMeshAPI.TryGetNavMeshByEntityComponentEntity(f, refEntity);
                if (nav?.NavMesh != null)
                {
                    // F-2: First check direct vertical triangle hit (zero horizontal cliff-snapping).
                    int directTri = nav.NavMesh.FindTriangle(
                        f,
                        desired,
                        nav.NavMeshDynamicData,
                        out FPVector3 directHit,
                        uint.MaxValue,
                        false,
                        -1);
                    if (directTri >= 0)
                    {
                        navPos = directHit;
                        return true;
                    }

                    // Tight closest-triangle projection, then confirm hit actually lies on a walkable triangle via FindTriangle.
                    long radiusRaw = (long)Math.Round(Math.Max(0.5, searchRadiusMeters) * 65536.0);
                    int tri = nav.NavMesh.FindClosestTriangleAndPos(
                        f,
                        desired,
                        new FP { RawValue = radiusRaw },
                        nav.NavMeshDynamicData,
                        out FPVector3 hit,
                        uint.MaxValue);
                    if (tri >= 0)
                    {
                        int confirmedTri = nav.NavMesh.FindTriangle(
                            f,
                            hit,
                            nav.NavMeshDynamicData,
                            out FPVector3 verifiedHit,
                            uint.MaxValue,
                            false,
                            tri);
                        if (confirmedTri >= 0)
                        {
                            navPos = verifiedHit;
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        private static EntityRef ResolveLocalHero(Frame f)
        {
            try
            {
                var hero = f.GetPlayerHero(0);
                if (hero.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(hero, f))
                    return hero;
            }
            catch (Exception)
            {
            }
            return default;
        }

        private static EntityRef ResolveSpawnScopeEntity(Frame f, EntityRef hero)
        {
            if (hero.IsValid && EntityRefExtensions.Exists(hero, f))
            {
                EntityRef chunkScope = StreamingAPI.FindScopeEntityForChunkContainingEntity(f, hero);
                if (chunkScope.IsValid && EntityRefExtensions.Exists(chunkScope, f))
                    return chunkScope;
            }
            EntityRef rootScope = IntegrationAPI.GetRootIntegrationGroup(f);
            if (rootScope.IsValid && EntityRefExtensions.Exists(rootScope, f))
                return rootScope;
            return default;
        }

        // F-5: Block both active Crucible runs and the Crucible Atrium lobby (IsPlayerInsideCrucibleArea).
        private static unsafe bool SafeIsInCrucible(Frame f, EntityRef hero)
        {
            try
            {
                if (InfiniteDungeonAPI.IsCrucibleRunInProgress(f))
                    return true;
                if (hero.IsValid && _heroIdx > 0 && f.Has(hero, _heroIdx))
                {
                    var hc = (HeroComponent*)f.GetPointer(hero, _heroIdx);
                    if (hc != null && hc->CharacterReference.IsValid &&
                        InfiniteDungeonAPI.IsPlayerInsideCrucibleArea(f, hc->CharacterReference))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        // F-7: Include BossBattleState.Reseting (3) on start via BossBattleDirector.IsActiveOrResettingState.
        private static bool SafeIsInRealBossBattle(Frame f, bool includeResetting = false)
        {
            try
            {
                var battles = BossBattleAPI.GetAllBossBattles(f);
                if (battles == null) return false;
                for (int i = 0; i < battles.Count; ++i)
                {
                    var dir = battles[i];
                    if (dir == null) continue;
                    BossBattleState state = dir.GetBattleState(f);
                    if (includeResetting
                        ? BossBattleDirector.IsActiveOrResettingState(state)
                        : state == BossBattleState.Pending)
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        // F-1 / R10-MEDIUM-1: Detect Sacrament safe-zone via StreamingAPI.GetNodeContainingEntity (Chunk -> parent chain + Area fallback).
        // Explicit non-Sacrament chunk/ancestor overrides return false immediately instead of falling through to Area.
        private static bool SafeIsInSacrament(Frame f, EntityRef hero)
        {
            if (f == null || !hero.IsValid) return false;
            try
            {
                RuntimeStreamingNode chunk = StreamingAPI.GetNodeContainingEntity(f, hero, StreamingNodeKind.Chunk);
                int depth = 0;
                for (RuntimeStreamingNode n = chunk; n != null && depth < 8; ++depth, n = n.Parent)
                {
                    if (n.Region == GameplayBalanceRegions.Sacrament)
                        return true;
                    if (n.Region != GameplayBalanceRegions.AutoDetect && n.Region != GameplayBalanceRegions.Undefined)
                        return false;
                }

                RuntimeStreamingNode area = StreamingAPI.GetNodeContainingEntity(f, hero, StreamingNodeKind.Area);
                if (area != null && area.Region == GameplayBalanceRegions.Sacrament)
                    return true;
            }
            catch (Exception)
            {
            }
            return false;
        }

        // F-4 / R10-LOW-2: Detect active cinematics or non-cinematic NPC dialogue / interactable input lock (InputBlockingActionData).
        // Each guard runs in an isolated try/catch and resolves the hero's PlayerRef dynamically before falling back to slot 0.
        private static unsafe bool SafeIsHeroInputBlocked(Frame f, EntityRef hero)
        {
            if (f == null || !hero.IsValid) return false;

            try
            {
                if (CinematicsSystem.IsExecutingCinematic(f, hero))
                    return true;
            }
            catch (Exception)
            {
            }

            try
            {
                PlayerRef playerRef = (f.TryGetPlayerRef(hero, out PlayerRef pr) && pr.IsValid) ? pr : (PlayerRef)0;
                if (NanoCinematicSystem.IsExecutingCinematic(f, playerRef))
                    return true;
            }
            catch (Exception)
            {
            }

            try
            {
                if (_actionIdx > 0 && f.Has(hero, _actionIdx))
                {
                    byte* ac = (byte*)f.GetPointer(hero, _actionIdx);
                    if (ac != null)
                    {
                        long layer1Guid = *(long*)(ac + 0x38); // ActionComponent._Data_[1]
                        if (layer1Guid != 0L && WingedMotherAssets.FindAnyAsset<InputBlockingActionData>(f, layer1Guid) != null)
                            return true;
                    }
                }
            }
            catch (Exception)
            {
            }

            return false;
        }

        private static bool SafeIsTeleporting(Frame f, EntityRef hero)
        {
            try { return TeleportAPI.IsTeleportingOrAboutToTeleport(f, hero); }
            catch (Exception) { return false; }
        }

        private static unsafe float ComputeDistanceSq(Frame f, EntityRef hero, EntityRef boss, bool bossExists, bool heroExists)
        {
            if (!bossExists || !heroExists || _transformIdx <= 0) return 0f;
            if (!f.Has(hero, _transformIdx) || !f.Has(boss, _transformIdx)) return 0f;
            var htf = (TransformComponent*)f.GetPointer(hero, _transformIdx);
            var btf = (TransformComponent*)f.GetPointer(boss, _transformIdx);
            if (htf == null || btf == null) return 0f;

            double dx = (htf->RawPosition.X.RawValue - btf->RawPosition.X.RawValue) / 65536.0;
            double dy = (htf->RawPosition.Y.RawValue - btf->RawPosition.Y.RawValue) / 65536.0;
            double dz = (htf->RawPosition.Z.RawValue - btf->RawPosition.Z.RawValue) / 65536.0;
            return (float)(dx * dx + dy * dy + dz * dz);
        }

        // P21-B-MEDIUM-1: Synchronously abort any active boss PairedAction (PincerGrab) before destroying boss,
        // preventing PairedActionData.Update -> CalculateDesiredVictimRotation InvalidEntity race and 1-frame stale victim lock.
        private static unsafe void AbortActiveBossPairedAction(Frame f, EntityRef boss)
        {
            if (f == null || !boss.IsValid || !EntityRefExtensions.Exists(boss, f)) return;
            if (_actionIdx <= 0 || !f.Has(boss, _actionIdx)) return;

            try
            {
                byte* ac = (byte*)f.GetPointer(boss, _actionIdx);
                if (ac == null) return;
                long layer1Guid = *(long*)(ac + 0x38);
                if (layer1Guid == 0L) return;

                var dummy = WingedMotherAssets.FindAnyAsset<PairedActionDummyActionData>(f, layer1Guid);
                if (dummy == null) return;

                EntityRef director = dummy.GetDirector(f, boss);
                if (!director.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(director, f)) return;

                PairedActionComponent* pac = dummy.GetDirectorComponent(f, boss);
                EntityRef victim = pac != null ? pac->InstanceData.Victim : default;
                long pairedGuid = pac != null ? pac->Data.Id.Value : 0L;
                var pairedData = pairedGuid != 0L ? WingedMotherAssets.FindAnyAsset<PairedActionData>(f, pairedGuid) : null;

                pairedData?.PerformCleanup(f, director, false);

                bool clearedKnockdown = false;
                if (victim.IsValid && EntityRefExtensions.ExistsAndNotPendingDestruction(victim, f) &&
                    _movementKnockdownOffsetValid && _movementIdx > 0 && f.Has(victim, _movementIdx))
                {
                    byte* mvPtr = (byte*)f.GetPointer(victim, _movementIdx);
                    if (mvPtr != null && *(int*)(mvPtr + _movementKnockdownOffset) != 0)
                    {
                        *(int*)(mvPtr + _movementKnockdownOffset) = 0;
                        clearedKnockdown = true;
                    }
                }

                if (EntityRefExtensions.ExistsAndNotPendingDestruction(director, f))
                    EntityRefExtensions.Destroy(director, f);

                WingedMotherLog.Diag("CLEANUP",
                    "aborted active PairedAction director=" + director.Raw +
                    " action=" + pairedGuid +
                    " victim=" + victim.Raw +
                    " clearedKnockdown=" + clearedKnockdown);
            }
            catch (Exception ex)
            {
                WingedMotherLog.Warn("[simulation] AbortActiveBossPairedAction failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // P29-G-MEDIUM-1: Purge CorpseMarkerComponent entities referencing private 0xC00054313735xxxx NpcData GUIDs
        // so NRFWNecromancy Revive cannot raise broken/unswapped private Winged Mother Boss or Bat Parasite entities.
        private static unsafe void PurgePrivateCorpseMarkers(Frame f)
        {
            if (f == null || _corpseMarkerIdx <= 0 || f.InstanceDataStorage == null) return;
            try
            {
                var storage = f.InstanceDataStorage;
                _entityScanBuffer ??= new Il2CppSystem.Collections.Generic.List<EntityRef>();
                _entityScanBuffer.Clear();
                f.GetAllEntityRefs(_entityScanBuffer);

                int purged = 0;
                int total = _entityScanBuffer.Count;
                for (int i = 0; i < total; ++i)
                {
                    var e = _entityScanBuffer[i];
                    if (!e.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(e, f)) continue;
                    if (!f.Has(e, _corpseMarkerIdx)) continue;

                    var cm = (CorpseMarkerComponent*)f.GetPointer(e, _corpseMarkerIdx);
                    if (cm == null || cm->OriginalNpcData.m_index <= 0) continue;

                    var npc = storage.Get(cm->OriginalNpcData);
                    if (npc != null && WingedMotherCatalog.IsPrivateDynamicGuid(npc.Guid.Value))
                    {
                        cm->IsConsumed.Value = 1;
                        DestroyIfExists(f, e);
                        purged++;
                    }
                }

                if (purged > 0 && f.IsVerified)
                {
                    WingedMotherLog.Diag("CORPSE_MARKER_PURGE",
                        "encounter=" + StateMachine.EncounterId + " purged=" + purged);
                }
            }
            catch (Exception ex)
            {
                WingedMotherLog.Warn("[simulation] PurgePrivateCorpseMarkers failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // HIGH-1: Destroy Pawn's AiController & InteractionController before destroying the Pawn (matching NpcSpawnerData.DestroySpawnedEntity).
        private static unsafe bool DestroyIfExists(Frame f, EntityRef e)
        {
            if (!e.IsValid || !EntityRefExtensions.Exists(e, f)) return false;
            try
            {
                if (_pawnIdx > 0 && f.Has(e, _pawnIdx))
                {
                    var pawn = (PawnComponent*)f.GetPointer(e, _pawnIdx);
                    if (pawn != null)
                    {
                        EntityRef ctrl = pawn->ControllerRef;
                        EntityRef inter = pawn->InteractionControllerRef;
                        if (ctrl.IsValid && ctrl.Raw != e.Raw && EntityRefExtensions.ExistsAndNotPendingDestruction(ctrl, f))
                            EntityRefExtensions.Destroy(ctrl, f);
                        if (inter.IsValid && inter.Raw != e.Raw && inter.Raw != ctrl.Raw && EntityRefExtensions.ExistsAndNotPendingDestruction(inter, f))
                            EntityRefExtensions.Destroy(inter, f);
                    }
                }

                EntityRefExtensions.Destroy(e, f);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void PublishSnapshots(
            ulong bossRaw,
            float hpRatio,
            bool bossAlive,
            int encounterId,
            long actionGuid,
            int castId,
            float actionTimeSec,
            bool isPairedMiss)
        {
            lock (Sync)
            {
                _hudBossRaw = bossRaw;
                _hudHpRatio = hpRatio;
                _hudActive = bossAlive && bossRaw != 0UL;
                _hudEncounterId = encounterId;

                _actBossRaw = bossRaw;
                _actActionGuid = actionGuid;
                _actCastId = castId;
                _actTimeSec = actionTimeSec;
                _actBossAlive = bossAlive;
                _actEncounterId = encounterId;
                _actIsPairedMiss = isPairedMiss;
            }
        }

        private static void PublishClearedSnapshots()
        {
            lock (Sync)
            {
                _hudBossRaw = 0UL;
                _hudHpRatio = 0f;
                _hudActive = false;
                _hudEncounterId = 0;

                _actBossRaw = 0UL;
                _actActionGuid = 0L;
                _actCastId = -1;
                _actTimeSec = 0f;
                _actBossAlive = false;
                _actEncounterId = 0;
                _actIsPairedMiss = false;
            }
        }

        private static string FormatFp(FP value)
            => (value.RawValue / 65536.0).ToString("F2", CultureInfo.InvariantCulture);
    }
}
