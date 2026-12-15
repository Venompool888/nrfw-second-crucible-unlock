using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Math = System.Math;

namespace DarakDualBoss
{
    /// <summary>
    /// Runtime Phase-2 Darak severed-head dual-boss driver:
    ///   - Proactively warms up private DynamicAssetDB / InstanceDataStorageSystem assets on verified EndOfFrameSystem ticks.
    ///   - Tracks npcDarakMutantHead spawns from SpawningAPI.SpawnMinion with Harmony Finalizers &amp; nesting-safe stacks.
    ///   - Recovers from Quantum predicted-frame rollback desyncs on HeadEntityRaw without false mutant enrage.
    ///   - Binds head into AiCoordinatorComponent.Agents[2] (true dual-boss) or kills subordinate head when mutant dies.
    ///   - Wakes AiControllerComponent and syncs AttackTargetRef once darakMutantHeadSpawnActionData finishes.
    ///   - Scales head stats &amp; survivor enrage via StatsComponent.GetStat, sets IsBoss + finisher immunity.
    ///   - Drives dual Boss health bars in TrueDualBoss mode (trimming ghost 2nd bar in World Plague Outbreak)
    ///     while preserving native overhead health bar in subordinate mode.
    /// </summary>
    internal static unsafe class DarakDualBossRuntime
    {
        private sealed class DualBossEncounter
        {
            public int ZoneGuid;
            public int SpawnFrame;
            public int BothDeadFrame = -1;
            public ulong CoordinatorOwnerRaw;
            public ulong MutantEntityRaw;
            public ulong HeadEntityRaw;
            public ulong LastKnownTargetRaw;
            public bool IsPlagueSystem;
            public bool HeadBoundToCoordinator;
            public bool HeadWoken;
            public bool MissingTreeWarned;
            public bool MissingControllerWarned;
            public bool SubordinateKilled;
            public volatile bool MutantEnraged;
            public volatile bool HeadEnraged;
            public int LastObservedCastId;
            public long LastObservedActionGuid;
            public bool RangedSpitLatched;
            public int LastSpitCastId;
            public int LastLeapEruptionCastId;
            public int LastSpeedBoostedCastId;
            public int LastMutantSpeedBoostedCastId;
            public int LeapLandingCount;
            public int LastTentacleAmbushFrame = -10000;
            public bool EnrageBurstTriggered;
            public bool HasPrevTargetPos;
            public int PrevTargetFrame;
            public double PrevTargetX;
            public double PrevTargetZ;
            public double TargetVelX;
            public double TargetVelZ;
            public bool HasSpawnPos;
            public long SpawnPosXRaw;
            public long SpawnPosYRaw;
            public long SpawnPosZRaw;
        }

        private readonly struct DarakUpdateScopeFrame
        {
            public readonly bool Active;
            public readonly bool IsPlague;
            public readonly ulong Darak1Raw;

            public DarakUpdateScopeFrame(bool active, bool isPlague, ulong darak1Raw)
            {
                Active = active;
                IsPlague = isPlague;
                Darak1Raw = darak1Raw;
            }
        }

        private readonly struct SpawnHeadScopeFrame
        {
            public readonly bool IsHead;
            public readonly ulong ParentRaw;

            public SpawnHeadScopeFrame(bool isHead, ulong parentRaw)
            {
                IsHead = isHead;
                ParentRaw = parentRaw;
            }
        }

        private const int OffsetHealthFlag = 0x04;
        private const int OffsetHealthAmount = 0x10;
        private const int OffsetCoordinatorAgents = 0x20;
        private const int OffsetControllerIsDisabled = 0x14;
        private const int OffsetControllerIsPerceptionDisabled = 0x18;
        private const int OffsetControllerTreeRef = 0x20;
        private const int OffsetControllerData = 0x28;
        private const int OffsetControllerAttackTarget = 0x30;
        private const int OffsetControllerCombatActionAllowed = 0x58;
        private const int OffsetActionRequestId = 0x14;
        private const int OffsetActionData = 0x30;
        private const int OffsetActionCtx = 0x70;
        private const int OffsetActionRuntimeSpeedScalar = 0x50;
        private const int OffsetActionRuntimeTime = 0x68;
        private const int OffsetTransformPosition = 0x08;
        private const int OffsetCharCtrlCollidersMask = 0x00;
        private const int OffsetCharCtrlFlags = 0x0C;
        private const int OffsetCharCtrlData = 0x20;
        private const int OffsetCharCtrlRadius = 0x40;
        private const int OffsetPhysicsLayer = 0x00;
        private const int OffsetPhysicsColliderType = 0x04;

        private const int MaxSimErrorStrikes = 10;
        private const int MaxViewErrorStrikes = 10;
        private const long ErrorStrikeCooldownMs = 1000L;
        private const long ThrottledWarnCooldownMs = 10000L;
        private const int VerifiedPruneIntervalTicks = 60;

        private static readonly ConcurrentDictionary<ulong, ulong> PendingHeadsByParent = new();
        private static readonly ConcurrentDictionary<ulong, DualBossEncounter> EncountersByCoordinator = new();
        private static readonly ConcurrentDictionary<int, DualBossEncounter> EncountersByZone = new();
        private static readonly ConcurrentDictionary<ulong, DualBossEncounter> EncountersByHead = new();
        private static readonly ConcurrentDictionary<ulong, DualBossEncounter> EncountersByMutant = new();

        private static DarakDualBossConfig _config;
        private static volatile bool _simHooksInstalled;
        private static volatile bool _viewHooksInstalled;
        private static volatile bool _enabled;
        private static volatile bool _viewHooksEnabled;
        private static int _simErrors;
        private static int _viewErrors;
        private static long _lastSimErrorTick;
        private static long _lastViewErrorTick;
        private static int _simDisabledLogged;
        private static int _viewDisabledLogged;
        private static long _lastOfflineSkipLogTick;
        private static long _lastCrucibleCheckWarnTick;
        private static int _languageFallbackWarnLogged;
        private static int _lastPruneFrameNumber = -1;
        private static int _healthIndex = -1;
        private static int _pawnIndex = -1;
        private static int _controllerIndex = -1;
        private static int _actionIndex = -1;
        private static int _transformIndex = -1;
        private static int _physicsIndex = -1;
        private static int _charCtrlIndex = -1;
        private static int _lastLoggedHudCount = -1;
        private static int _lastLoggedHudStateKey = -1;
        private static long _ownedMultiStrategyPtr;
        private static int _hudResetPending;

        [ThreadStatic] private static Stack<DarakUpdateScopeFrame> _updateScopeStack;
        [ThreadStatic] private static Stack<SpawnHeadScopeFrame> _spawnScopeStack;
        [ThreadStatic] private static int _inEnabledDarakUpdateDepth;
        [ThreadStatic] private static bool _activeUpdateIsPlague;
        [ThreadStatic] private static ulong _activeUpdateDarak1Raw;
        [ThreadStatic] private static int _spawningHeadDepth;
        [ThreadStatic] private static ulong _spawningHeadParentRaw;

        internal static void InstallSimulationHooks(HarmonyLib.Harmony owner, DarakDualBossConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _simHooksInstalled = false;
            ResetSession();

            VerifyLayouts();
            PrepareHandlers();

            DarakDualBossLog.Patch(
                owner,
                typeof(EndOfFrameSystem),
                "Update",
                new[] { typeof(Frame) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterEndOfFrame),
                expectedReturnType: typeof(void));

            DarakDualBossLog.Patch(
                owner,
                typeof(SpawningAPI),
                "SpawnMinion",
                new[] { typeof(Frame), typeof(EntityRef), typeof(AssetRefNpcData), typeof(bool) },
                typeof(DarakDualBossRuntime),
                prefix: nameof(BeforeSpawnMinion),
                postfix: nameof(AfterSpawnMinion),
                finalizer: nameof(FinalizeSpawnMinion),
                expectedReturnType: typeof(EntityRef));

            DarakDualBossLog.Patch(
                owner,
                typeof(AiCoordinatorSystem),
                "UpdateDarakMutant",
                new[] { typeof(Frame), typeof(AiCoordinatorComponent).MakePointerType() },
                typeof(DarakDualBossRuntime),
                prefix: nameof(BeforeUpdateDarakMutant),
                postfix: nameof(AfterUpdateDarakMutant),
                finalizer: nameof(FinalizeUpdateDarakMutant),
                expectedReturnType: typeof(void));

            DarakDualBossLog.Patch(
                owner,
                typeof(StatsComponent),
                "GetStat",
                new[] { typeof(Frame), typeof(EntityRef), typeof(StatType), typeof(StatModification) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterGetStat),
                expectedReturnType: typeof(FP));

            DarakDualBossLog.Patch(
                owner,
                typeof(NpcAPI),
                "IsBoss",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterIsBoss),
                expectedReturnType: typeof(bool));

            DarakDualBossLog.Patch(
                owner,
                typeof(FinisherPairedActionData),
                "CharacterAllowsFinisher",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterCharacterAllowsFinisher),
                expectedReturnType: typeof(bool));

            DarakDualBossLog.Patch(
                owner,
                typeof(FinisherPairedActionData),
                "RequiresStaggerForBackstab",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterRequiresStaggerForBackstab),
                expectedReturnType: typeof(bool));

            DarakDualBossLog.Patch(
                owner,
                typeof(BossBattleAPI),
                "GetValidBossesInZone",
                new[] { typeof(Frame), typeof(int), typeof(Il2CppSystem.Collections.Generic.List<EntityRef>) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterGetValidBossesInZone),
                expectedReturnType: typeof(void));

            DarakDualBossLog.Patch(
                owner,
                typeof(InfiniteDungeonDirector),
                "GetAmountForEnemy",
                new[] { typeof(Frame), typeof(EntityRef), typeof(ViewSidePickupIntegerContentsType), typeof(InfiniteDungeonBalanceData) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterGetAmountForEnemy),
                expectedReturnType: typeof(FP),
                postfixPriority: HarmonyLib.Priority.Last);

            _simHooksInstalled = true;
            _enabled = true;
            DarakDualBossLog.Write("[runtime] installed 9 dual-boss simulation hooks (including EndOfFrame warmup & Harmony finalizers)");
        }

        internal static void InstallViewHooks(HarmonyLib.Harmony owner)
        {
            DarakDualBossLog.Patch(
                owner,
                typeof(NpcEntityData),
                "ShouldShowHealthBar",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterOverheadHealth),
                expectedReturnType: typeof(bool));

            DarakDualBossLog.Patch(
                owner,
                typeof(GenericNpcEntityData),
                "ShouldShowHealthBar",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterOverheadHealth),
                expectedReturnType: typeof(bool));

            DarakDualBossLog.Patch(
                owner,
                typeof(BossStatsView),
                "UpdateHud",
                new[] { typeof(Frame), typeof(float), typeof(EntityRef) },
                typeof(DarakDualBossRuntime),
                postfix: nameof(AfterUpdateHud),
                expectedReturnType: typeof(void));

            _viewHooksInstalled = true;
            _viewHooksEnabled = true;
            DarakDualBossLog.Write("[runtime] installed 3 deferred view & HUD hooks");
        }

        internal static void Disable()
        {
            _simHooksInstalled = false;
            _viewHooksInstalled = false;
            _enabled = false;
            _viewHooksEnabled = false;
        }

        internal static void ResetSession(Frame frame = null)
        {
            _updateScopeStack?.Clear();
            _spawnScopeStack?.Clear();
            _inEnabledDarakUpdateDepth = 0;
            _activeUpdateIsPlague = false;
            _activeUpdateDarak1Raw = 0;
            _spawningHeadDepth = 0;
            _spawningHeadParentRaw = 0;

            PendingHeadsByParent.Clear();
            EncountersByCoordinator.Clear();
            EncountersByZone.Clear();
            EncountersByHead.Clear();
            EncountersByMutant.Clear();

            Volatile.Write(ref _simErrors, 0);
            Volatile.Write(ref _viewErrors, 0);
            Volatile.Write(ref _lastSimErrorTick, 0L);
            Volatile.Write(ref _lastViewErrorTick, 0L);
            Volatile.Write(ref _simDisabledLogged, 0);
            Volatile.Write(ref _viewDisabledLogged, 0);
            Volatile.Write(ref _lastOfflineSkipLogTick, 0L);
            Volatile.Write(ref _lastCrucibleCheckWarnTick, 0L);
            Volatile.Write(ref _languageFallbackWarnLogged, 0);
            Volatile.Write(ref _lastPruneFrameNumber, -1);
            Volatile.Write(ref _lastLoggedHudCount, -1);
            Volatile.Write(ref _lastLoggedHudStateKey, -1);
            Volatile.Write(ref _ownedMultiStrategyPtr, 0L);
            Volatile.Write(ref _hudResetPending, 0);

            if (_simHooksInstalled) _enabled = true;
            if (_viewHooksInstalled) _viewHooksEnabled = true;

            if (frame != null)
            {
                ResolveComponentIndices(logFailure: true);
            }
            else
            {
                Volatile.Write(ref _healthIndex, -1);
                Volatile.Write(ref _pawnIndex, -1);
                Volatile.Write(ref _controllerIndex, -1);
                Volatile.Write(ref _actionIndex, -1);
                Volatile.Write(ref _transformIndex, -1);
                Volatile.Write(ref _physicsIndex, -1);
                Volatile.Write(ref _charCtrlIndex, -1);
            }

            DarakHeadAudio.ResetSession();
        }

        private static void ResolveComponentIndices(bool logFailure)
        {
            try
            {
                Volatile.Write(ref _healthIndex, ComponentTypeId.GetComponentIndex("HealthComponent"));
                Volatile.Write(ref _pawnIndex, ComponentTypeId.GetComponentIndex("PawnComponent"));
                Volatile.Write(ref _controllerIndex, ComponentTypeId.GetComponentIndex("AiControllerComponent"));
                Volatile.Write(ref _actionIndex, ComponentTypeId.GetComponentIndex("ActionComponent"));
                Volatile.Write(ref _transformIndex, ComponentTypeId.GetComponentIndex("TransformComponent"));
                Volatile.Write(ref _physicsIndex, ComponentTypeId.GetComponentIndex("PhysicsComponent"));
                Volatile.Write(ref _charCtrlIndex, ComponentTypeId.GetComponentIndex("CharacterControllerComponent"));
            }
            catch (Exception e)
            {
                if (logFailure)
                    DarakDualBossLog.Error("[runtime] component index resolution failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void EnsureComponentIndices()
        {
            if (Volatile.Read(ref _healthIndex) > 0 &&
                Volatile.Read(ref _pawnIndex) > 0 &&
                Volatile.Read(ref _controllerIndex) > 0 &&
                Volatile.Read(ref _actionIndex) > 0 &&
                Volatile.Read(ref _transformIndex) > 0 &&
                Volatile.Read(ref _physicsIndex) > 0 &&
                Volatile.Read(ref _charCtrlIndex) > 0)
            {
                return;
            }
            ResolveComponentIndices(logFailure: true);
        }

        internal static bool IsKnownHeadEntity(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            if (EncountersByHead.ContainsKey(entityRaw)) return true;
            foreach (var kv in PendingHeadsByParent)
                if (kv.Value == entityRaw) return true;
            return false;
        }

        internal static bool IsConfirmedOffline(Frame frame)
        {
            var game = frame?.Game;
            var storage = frame?.InstanceDataStorage;
            return game != null &&
                   game.Pointer != IntPtr.Zero &&
                   storage != null &&
                   storage.Pointer != IntPtr.Zero &&
                   DarakDualBossPolicy.AllowsSession(game.IsOffline);
        }

        private static void VerifyLayouts()
        {
            if (sizeof(EntityRef) != 8 ||
                sizeof(AssetRefCommonActionData) != 8 ||
                sizeof(AiCoordinatorComponent) != DarakDualBossPolicy.CoordinatorSize ||
                AiCoordinatorComponent.SIZE != DarakDualBossPolicy.CoordinatorSize ||
                Marshal.OffsetOf<AiCoordinatorComponent>("_Agents_").ToInt64() != OffsetCoordinatorAgents ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.IsDisabled)).ToInt64() != OffsetControllerIsDisabled ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.IsPerceptionDisabled)).ToInt64() != OffsetControllerIsPerceptionDisabled ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.TreeRef)).ToInt64() != OffsetControllerTreeRef ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.Data)).ToInt64() != OffsetControllerData ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.AttackTargetRef)).ToInt64() != OffsetControllerAttackTarget ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.CombatActionAllowedTimestamp)).ToInt64() != OffsetControllerCombatActionAllowed ||
                Marshal.OffsetOf<ActionComponent>(nameof(ActionComponent.CurrentExecutionRequestId)).ToInt64() != OffsetActionRequestId ||
                Marshal.OffsetOf<ActionComponent>("_Data_").ToInt64() != OffsetActionData ||
                Marshal.OffsetOf<ActionComponent>(nameof(ActionComponent.ActionCtx)).ToInt64() != OffsetActionCtx ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.SpeedScalar)).ToInt64() != OffsetActionRuntimeSpeedScalar ||
                Marshal.OffsetOf<ActionRuntime>(nameof(ActionRuntime.Time)).ToInt64() != OffsetActionRuntimeTime ||
                Marshal.OffsetOf<TransformComponent>(nameof(TransformComponent.RawPosition)).ToInt64() != OffsetTransformPosition ||
                Marshal.OffsetOf<CharacterControllerComponent>(nameof(CharacterControllerComponent.CollidersMask)).ToInt64() != OffsetCharCtrlCollidersMask ||
                Marshal.OffsetOf<CharacterControllerComponent>(nameof(CharacterControllerComponent.Flags)).ToInt64() != OffsetCharCtrlFlags ||
                Marshal.OffsetOf<CharacterControllerComponent>(nameof(CharacterControllerComponent.Data)).ToInt64() != OffsetCharCtrlData ||
                Marshal.OffsetOf<CharacterControllerComponent>(nameof(CharacterControllerComponent.Radius)).ToInt64() != OffsetCharCtrlRadius ||
                Marshal.OffsetOf<PhysicsComponent>(nameof(PhysicsComponent.Layer)).ToInt64() != OffsetPhysicsLayer ||
                Marshal.OffsetOf<PhysicsComponent>(nameof(PhysicsComponent.ColliderType)).ToInt64() != OffsetPhysicsColliderType)
            {
                throw new InvalidOperationException("Quantum component layout differs from verified build 22928553.");
            }

            IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
            IntPtr flagField = healthClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_infiniteEnabled");
            if (flagField == IntPtr.Zero || (long)IL2CPP.il2cpp_field_get_offset(flagField) - 2 * IntPtr.Size != OffsetHealthFlag)
                throw new InvalidOperationException("HealthComponent m_infiniteEnabled offset differs from verified build 22928553.");

            IntPtr amountField = healthClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount");
            if (amountField == IntPtr.Zero || (long)IL2CPP.il2cpp_field_get_offset(amountField) - 2 * IntPtr.Size != OffsetHealthAmount)
                throw new InvalidOperationException("HealthComponent m_amount offset differs from verified build 22928553.");
        }

        private static void PrepareHandlers()
        {
            foreach (string name in new[]
            {
                nameof(HandleEndOfFrame),
                nameof(HandleBeforeSpawnMinion),
                nameof(HandleSpawnMinion),
                nameof(HandleFinalizeSpawnMinion),
                nameof(HandleBeforeUpdateDarakMutant),
                nameof(HandleUpdateDarakMutant),
                nameof(HandleFinalizeUpdateDarakMutant),
                nameof(HandleGetStat),
                nameof(HandleIsBoss),
                nameof(HandleCharacterAllowsFinisher),
                nameof(HandleRequiresStaggerForBackstab),
                nameof(HandleOverheadHealth),
                nameof(HandleValidBossesInZone),
                nameof(HandleGetAmountForEnemy),
                nameof(HandleUpdateHud),
            })
            {
                RuntimeHelpers.PrepareMethod(typeof(DarakDualBossRuntime)
                    .GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).MethodHandle);
            }
        }

        // ---- Harmony trampolines ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterEndOfFrame(Frame __0) =>
            HandleEndOfFrame(__0);

        private static void HandleEndOfFrame(Frame frame)
        {
            if (!_enabled || frame == null || !frame.IsVerified || _config == null || !_config.Enabled.Value) return;
            try
            {
                if (!IsConfirmedOffline(frame))
                {
                    DarakHeadAiSetup.TryCleanLeapPoisonPuddleIfInjected(frame);
                    return;
                }
                EnsureComponentIndices();

                // Proactively register all 7 private assets into FrameVerified.DynamicAssetDB + InstanceDataStorageSystem
                // as soon as an offline session is confirmed (Frame.Game.IsOffline == true, well before entering the Darak arena).
                if (!DarakHeadAiSetup.IsReadyForFrame(frame))
                    DarakHeadAiSetup.EnsureReady(frame);

                if (!EncountersByCoordinator.IsEmpty ||
                    !EncountersByHead.IsEmpty ||
                    !EncountersByMutant.IsEmpty ||
                    !EncountersByZone.IsEmpty ||
                    !PendingHeadsByParent.IsEmpty)
                {
                    int frameNum = frame.Number;
                    int lastPrune = Volatile.Read(ref _lastPruneFrameNumber);
                    if (lastPrune < 0 || frameNum < lastPrune || frameNum - lastPrune >= VerifiedPruneIntervalTicks)
                    {
                        Volatile.Write(ref _lastPruneFrameNumber, frameNum);
                        PruneStaleEncounters(frame);
                    }
                }
            }
            catch (Exception e) { SimError("end-of-frame", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeSpawnMinion(Frame __0, EntityRef __1, ref AssetRefNpcData __2, ref bool __3) =>
            HandleBeforeSpawnMinion(__0, __1, ref __2, ref __3);

        private static void HandleBeforeSpawnMinion(Frame frame, EntityRef parentNpc, ref AssetRefNpcData npcDataRef, ref bool isMainBossProxy)
        {
            var stack = _spawnScopeStack ??= new Stack<SpawnHeadScopeFrame>(4);
            bool isHead = _enabled &&
                          _inEnabledDarakUpdateDepth > 0 &&
                          frame != null &&
                          parentNpc.Raw != 0 &&
                          npcDataRef.Id.Value == DarakDualBossPolicy.NpcDarakMutantHeadGuid &&
                          IsConfirmedOffline(frame) &&
                          DarakHeadAiSetup.IsReadyForFrame(frame);

            if (isHead)
            {
                npcDataRef = new AssetRefNpcData { Id = new AssetGuid { Value = DarakDualBossPolicy.PrivateHeadNpcGuid } };
                if (DarakDualBossPolicy.ShouldMarkHeadAsMainBossProxy(_config != null && _config.TrueDualBoss.Value))
                    isMainBossProxy = true;
                stack.Push(new SpawnHeadScopeFrame(isHead: true, parentRaw: parentNpc.Raw));
                _spawningHeadDepth++;
                _spawningHeadParentRaw = parentNpc.Raw;
            }
            else
            {
                stack.Push(new SpawnHeadScopeFrame(isHead: false, parentRaw: 0));
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterSpawnMinion(Frame __0, EntityRef __1, AssetRefNpcData __2, bool __3, EntityRef __result) =>
            HandleSpawnMinion(__0, __1, __2, __3, __result);

        private static void HandleSpawnMinion(Frame frame, EntityRef parentNpc, AssetRefNpcData npcDataRef, bool isMainBossProxy, EntityRef spawned)
        {
            var stack = _spawnScopeStack;
            if (stack == null || stack.Count == 0 || !stack.Peek().IsHead) return;

            if (!_enabled || frame == null || _config == null || !_config.Enabled.Value) return;
            long spawnedNpcGuid = npcDataRef.Id.Value;
            if (spawnedNpcGuid != DarakDualBossPolicy.PrivateHeadNpcGuid &&
                spawnedNpcGuid != DarakDualBossPolicy.NpcDarakMutantHeadGuid)
                return;
            if (parentNpc.Raw == 0 || spawned.Raw == 0) return;
            if (!IsConfirmedOffline(frame)) return;

            try
            {
                PendingHeadsByParent[parentNpc.Raw] = spawned.Raw;
                DarakDualBossLog.Milestone("[spawn] tracked private Darak head entity=" + spawned.Raw +
                    " npcGuid=0x" + spawnedNpcGuid.ToString("X16") +
                    " isMainBossProxy=" + isMainBossProxy +
                    " from parent=" + parentNpc.Raw +
                    " frame=" + frame.Number +
                    " isVerified=" + frame.IsVerified);
            }
            catch (Exception e) { SimError("spawn-minion", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception FinalizeSpawnMinion(Exception __exception)
        {
            HandleFinalizeSpawnMinion();
            return __exception;
        }

        private static void HandleFinalizeSpawnMinion()
        {
            var stack = _spawnScopeStack;
            if (stack == null || stack.Count == 0) return;

            var popped = stack.Pop();
            if (!popped.IsHead) return;

            if (_spawningHeadDepth > 0)
                _spawningHeadDepth--;

            ulong outerParent = 0;
            if (_spawningHeadDepth > 0)
            {
                foreach (var entry in stack)
                {
                    if (entry.IsHead)
                    {
                        outerParent = entry.ParentRaw;
                        break;
                    }
                }
            }
            _spawningHeadParentRaw = outerParent;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeUpdateDarakMutant(Frame __0, AiCoordinatorComponent* __1) =>
            HandleBeforeUpdateDarakMutant(__0, __1);

        private static void HandleBeforeUpdateDarakMutant(Frame frame, AiCoordinatorComponent* coordinator)
        {
            var stack = _updateScopeStack ??= new Stack<DarakUpdateScopeFrame>(4);
            bool active = false;
            bool isPlague = false;
            ulong darak1Raw = 0;

            if (_enabled && frame != null && coordinator != null && _config != null && _config.Enabled.Value)
            {
                try
                {
                    long staticGuid = coordinator->StaticData.Id.Value;
                    if (DarakDualBossPolicy.IsDarakCoordinatorGuid(staticGuid))
                    {
                        if (!IsConfirmedOffline(frame))
                        {
                            LogThrottledOfflineSkip(frame, staticGuid);
                        }
                        else
                        {
                            EnsureComponentIndices();
                            bool isCrucible = TryIsCrucibleRunInProgress(frame);
                            var scope = DarakDualBossPolicy.ClassifyEncounter(staticGuid, coordinator->ZoneGuid, isCrucible);
                            if (_config.IsScopeEnabled(scope) && DarakHeadAiSetup.EnsureReady(frame))
                            {
                                EntityRef* agents = (EntityRef*)((byte*)coordinator + OffsetCoordinatorAgents);
                                active = true;
                                isPlague = DarakDualBossPolicy.IsPlagueSystemCoordinator(staticGuid);
                                darak1Raw = agents[0].Raw;
                            }
                        }
                    }
                }
                catch (Exception e) { SimError("before-update-darak", e); }
            }

            stack.Push(new DarakUpdateScopeFrame(active, isPlague, darak1Raw));
            if (active)
            {
                _inEnabledDarakUpdateDepth++;
                _activeUpdateIsPlague = isPlague;
                _activeUpdateDarak1Raw = darak1Raw;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateDarakMutant(Frame __0, AiCoordinatorComponent* __1) =>
            HandleUpdateDarakMutant(__0, __1);

        private static void HandleUpdateDarakMutant(Frame frame, AiCoordinatorComponent* coordinator)
        {
            ulong darak1Raw = _activeUpdateDarak1Raw;
            var stack = _updateScopeStack;
            if (stack != null && stack.Count > 0)
                darak1Raw = stack.Peek().Darak1Raw;

            try
            {
                if (!_enabled || frame == null || coordinator == null || _config == null || !_config.Enabled.Value) return;
                if (!DarakHeadAiSetup.IsReadyForFrame(frame)) return;
                if (!IsConfirmedOffline(frame)) return;

                long staticGuid = coordinator->StaticData.Id.Value;
                if (!DarakDualBossPolicy.IsDarakCoordinatorGuid(staticGuid)) return;

                int phase = coordinator->Phase;
                EntityRef owner = coordinator->Owner;
                if (owner.Raw == 0) return;

                if (phase < 2)
                {
                    if (DarakDualBossPolicy.ShouldRemoveEncounterBeforePhase2(frame.IsVerified) &&
                        EncountersByCoordinator.TryGetValue(owner.Raw, out var stale))
                    {
                        Volatile.Write(ref _hudResetPending, 1);
                        RemoveEncounter(stale);
                    }
                    if (!PendingHeadsByParent.IsEmpty)
                        PruneDeadPendingHeads(frame);
                    return;
                }

                bool isCrucible = TryIsCrucibleRunInProgress(frame);
                var scope = DarakDualBossPolicy.ClassifyEncounter(staticGuid, coordinator->ZoneGuid, isCrucible);
                if (!_config.IsScopeEnabled(scope)) return;

                EntityRef* agents = (EntityRef*)((byte*)coordinator + OffsetCoordinatorAgents);
                EntityRef mutant = agents[DarakDualBossPolicy.MutantAgentIndex];

                if (!EncountersByCoordinator.TryGetValue(owner.Raw, out var encounter))
                {
                    if (!TryClaimHeadForEncounter(frame, darak1Raw, agents[0].Raw, mutant, out ulong headRaw))
                        return;

                    encounter = new DualBossEncounter
                    {
                        ZoneGuid = coordinator->ZoneGuid,
                        SpawnFrame = frame.Number,
                        CoordinatorOwnerRaw = owner.Raw,
                        MutantEntityRaw = mutant.Raw,
                        HeadEntityRaw = headRaw,
                        IsPlagueSystem = DarakDualBossPolicy.IsPlagueSystemCoordinator(staticGuid),
                    };
                    RecordSpawnPosition(frame, encounter, new EntityRef { Raw = headRaw }, mutant);

                    EncountersByCoordinator[owner.Raw] = encounter;
                    if (DarakDualBossPolicy.ShouldIndexEncounterByZone(encounter.ZoneGuid))
                        EncountersByZone[encounter.ZoneGuid] = encounter;
                    if (mutant.Raw != 0) EncountersByMutant[mutant.Raw] = encounter;
                    EncountersByHead[headRaw] = encounter;
                    Volatile.Write(ref _hudResetPending, 0);

                    DarakDualBossLog.Milestone("[encounter] ACTIVE scope=" + scope + "; zone=" + encounter.ZoneGuid +
                        "; coordinator=" + owner.Raw + "; mutant=" + mutant.Raw + "; head=" + headRaw +
                        "; spawnFrame=" + encounter.SpawnFrame + "; isVerified=" + frame.IsVerified);
                }
                else
                {
                    if (mutant.Raw != 0 && encounter.MutantEntityRaw != mutant.Raw)
                    {
                        EncountersByMutant.TryRemove(encounter.MutantEntityRaw, out _);
                        encounter.MutantEntityRaw = mutant.Raw;
                        EncountersByMutant[mutant.Raw] = encounter;
                    }

                    // Rollback/resync recovery: if predicted-frame head no longer exists OR a fresh verified head
                    // arrived in PendingHeadsByParent for this coordinator's Darak parent, re-claim and re-bind it.
                    bool trackedHeadExists = Exists(frame, new EntityRef { Raw = encounter.HeadEntityRaw });
                    if (TryClaimReplacementHead(frame, encounter, darak1Raw, agents[0].Raw, mutant, trackedHeadExists, out ulong newHeadRaw))
                    {
                        ulong oldHeadRaw = encounter.HeadEntityRaw;
                        if (oldHeadRaw != 0) EncountersByHead.TryRemove(oldHeadRaw, out _);
                        encounter.HeadEntityRaw = newHeadRaw;
                        encounter.SpawnFrame = frame.Number;
                        encounter.BothDeadFrame = -1;
                        EncountersByHead[newHeadRaw] = encounter;
                        encounter.HeadBoundToCoordinator = false;
                        encounter.HeadWoken = false;
                        encounter.MissingTreeWarned = false;
                        encounter.MissingControllerWarned = false;
                        encounter.SubordinateKilled = false;
                        encounter.MutantEnraged = false;
                        encounter.HeadEnraged = false;
                        encounter.LastObservedCastId = 0;
                        encounter.LastObservedActionGuid = 0L;
                        encounter.RangedSpitLatched = false;
                        encounter.LastSpitCastId = 0;
                        encounter.LastLeapEruptionCastId = 0;
                        encounter.LastSpeedBoostedCastId = 0;
                        encounter.LastMutantSpeedBoostedCastId = 0;
                        encounter.LeapLandingCount = 0;
                        encounter.LastTentacleAmbushFrame = -10000;
                        encounter.EnrageBurstTriggered = false;
                        encounter.HasPrevTargetPos = false;
                        encounter.TargetVelX = 0.0;
                        encounter.TargetVelZ = 0.0;
                        encounter.HasSpawnPos = false;
                        RecordSpawnPosition(frame, encounter, new EntityRef { Raw = newHeadRaw }, mutant);

                        if (agents[DarakDualBossPolicy.HeadAgentIndex].Raw == oldHeadRaw && !trackedHeadExists)
                            agents[DarakDualBossPolicy.HeadAgentIndex] = default;

                        DarakDualBossLog.Milestone("[encounter] re-claimed head after rollback/resync: old=" + oldHeadRaw +
                            " -> new=" + newHeadRaw + "; frame=" + frame.Number + "; isVerified=" + frame.IsVerified);
                    }
                }

                EntityRef mutantEntity = new EntityRef { Raw = encounter.MutantEntityRaw };
                EntityRef headEntity = new EntityRef { Raw = encounter.HeadEntityRaw };

                bool mutantAlive = IsAlive(frame, mutantEntity);
                bool headAlive = IsAlive(frame, headEntity);

                if (!mutantAlive && !headAlive)
                {
                    if (frame.IsVerified && encounter.BothDeadFrame < 0)
                        encounter.BothDeadFrame = frame.Number;

                    bool headExists = Exists(frame, headEntity);
                    long deadActionGuid = 0L;
                    float deadActionTimeSec = 0f;
                    // Keep publishing ActionComponent while corpse plays darakMutantHeadDeathReactionData so
                    // EvtDeathScreech (0ms) and EvtDeathHeadDrop (650ms) both fire before encounter teardown.
                    if (headExists)
                        PumpHeadCombatAndAudio(frame, encounter, mutantEntity, headEntity, mutantAlive: false, headAlive: false, out deadActionGuid, out deadActionTimeSec);

                    bool holdForDeathAudio = DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(
                        headExists,
                        deadActionGuid,
                        deadActionTimeSec,
                        frame.Number,
                        encounter.BothDeadFrame);

                    if (!holdForDeathAudio &&
                        DarakDualBossPolicy.ShouldRemoveEncounter(frame.IsVerified, frame.Number, encounter.SpawnFrame, mutantAlive, headAlive))
                    {
                        RemoveEncounter(encounter);
                    }
                    return;
                }

                if (encounter.BothDeadFrame >= 0)
                    encounter.BothDeadFrame = -1;

                bool trueDualBoss = _config.TrueDualBoss.Value;
                EntityRef slot2 = agents[DarakDualBossPolicy.HeadAgentIndex];
                bool slot2EmptyOrStale = slot2.Raw == 0 || !Exists(frame, slot2);
                if (DarakDualBossPolicy.ShouldBindHeadToCoordinator(
                    trueDualBoss,
                    phase,
                    headAlive,
                    slot2EmptyOrStale))
                {
                    agents[DarakDualBossPolicy.HeadAgentIndex] = headEntity;
                    if (!encounter.HeadBoundToCoordinator)
                    {
                        encounter.HeadBoundToCoordinator = true;
                        DarakDualBossLog.Milestone("[encounter] bound head=" + headEntity.Raw + " into Agents[2] (TrueDualBoss=true)");
                    }
                }

                if (headAlive)
                    TryWakeAndSyncHead(frame, encounter, mutantEntity, headEntity);

                if (DarakDualBossPolicy.ShouldKillSubordinateHead(trueDualBoss, phase, mutantAlive, headAlive) &&
                    !encounter.SubordinateKilled)
                {
                    encounter.SubordinateKilled = true;
                    DamageAPI.Kill(frame, headEntity, default, default, PoiseLevel.None, true, DamageFlags.None, DamageVisualType.None);
                    DarakDualBossLog.Write("[encounter] mutant defeated in subordinate mode; killed head=" + headEntity.Raw);
                }

                DarakDualBossPolicy.ComputeEnrageState(
                    trueDualBoss,
                    _config.EnableSurvivorEnrage.Value,
                    mutantAlive,
                    headAlive,
                    out bool mutantEnraged,
                    out bool headEnraged);

                if (mutantEnraged && !encounter.MutantEnraged)
                {
                    encounter.MutantEnraged = true;
                    DarakDualBossLog.Milestone("[encounter] mutant enraged after head fell: entity=" + mutantEntity.Raw);
                }
                else if (!mutantEnraged && encounter.MutantEnraged)
                {
                    encounter.MutantEnraged = false;
                }

                if (headEnraged && !encounter.HeadEnraged)
                {
                    encounter.HeadEnraged = true;
                    DarakDualBossLog.Milestone("[encounter] head enraged after mutant fell: entity=" + headEntity.Raw);
                }
                else if (!headEnraged && encounter.HeadEnraged)
                {
                    encounter.HeadEnraged = false;
                }

                if (frame.IsVerified && encounter.HeadEnraged && headAlive && !encounter.EnrageBurstTriggered)
                {
                    encounter.EnrageBurstTriggered = true;
                    DarakHeadAudio.EnqueueOneShots(headEntity.Raw, DarakHeadAudioCatalog.EnrageOneShotEvents);
                    if (_config.EnableExpandedKit.Value)
                        TryTriggerEnrageShockwave(frame, headEntity);
                }

                if (frame.IsVerified && encounter.MutantEnraged && mutantAlive && _config.EnableExpandedKit.Value)
                    PumpMutantEnrageSpeed(frame, encounter, mutantEntity);

                if (Exists(frame, headEntity))
                    PumpHeadCombatAndAudio(frame, encounter, mutantEntity, headEntity, mutantAlive, headAlive, out _, out _);
            }
            catch (Exception e) { SimError("update-darak", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception FinalizeUpdateDarakMutant(Exception __exception)
        {
            HandleFinalizeUpdateDarakMutant();
            return __exception;
        }

        private static void HandleFinalizeUpdateDarakMutant()
        {
            var stack = _updateScopeStack;
            if (stack == null || stack.Count == 0) return;

            var popped = stack.Pop();
            if (!popped.Active) return;

            if (_inEnabledDarakUpdateDepth > 0)
                _inEnabledDarakUpdateDepth--;

            bool outerIsPlague = false;
            ulong outerDarak1 = 0;
            if (_inEnabledDarakUpdateDepth > 0)
            {
                foreach (var entry in stack)
                {
                    if (entry.Active)
                    {
                        outerIsPlague = entry.IsPlague;
                        outerDarak1 = entry.Darak1Raw;
                        break;
                    }
                }
            }
            _activeUpdateIsPlague = outerIsPlague;
            _activeUpdateDarak1Raw = outerDarak1;
        }

        private static bool TryClaimHeadForEncounter(Frame frame, ulong darak1Raw, ulong agent0Raw, EntityRef mutant, out ulong headRaw)
        {
            headRaw = 0;
            if (darak1Raw != 0 && PendingHeadsByParent.TryRemove(darak1Raw, out headRaw) && Exists(frame, new EntityRef { Raw = headRaw }))
                return true;
            if (agent0Raw != 0 && agent0Raw != darak1Raw && PendingHeadsByParent.TryRemove(agent0Raw, out headRaw) && Exists(frame, new EntityRef { Raw = headRaw }))
                return true;
            return TryClaimAnyPendingHead(frame, mutant, out headRaw);
        }

        private static bool TryClaimReplacementHead(
            Frame frame,
            DualBossEncounter encounter,
            ulong darak1Raw,
            ulong agent0Raw,
            EntityRef mutant,
            bool trackedHeadExists,
            out ulong newHeadRaw)
        {
            newHeadRaw = 0;
            if (PendingHeadsByParent.IsEmpty) return false;

            if (darak1Raw != 0 && PendingHeadsByParent.TryRemove(darak1Raw, out ulong cand) &&
                cand != 0 && cand != encounter.HeadEntityRaw && Exists(frame, new EntityRef { Raw = cand }))
            {
                newHeadRaw = cand;
                return true;
            }

            if (agent0Raw != 0 && agent0Raw != darak1Raw && PendingHeadsByParent.TryRemove(agent0Raw, out cand) &&
                cand != 0 && cand != encounter.HeadEntityRaw && Exists(frame, new EntityRef { Raw = cand }))
            {
                newHeadRaw = cand;
                return true;
            }

            if (!trackedHeadExists && TryClaimAnyPendingHead(frame, mutant, out cand) &&
                cand != 0 && cand != encounter.HeadEntityRaw)
            {
                newHeadRaw = cand;
                return true;
            }

            return false;
        }

        private static bool TryClaimAnyPendingHead(Frame frame, EntityRef mutant, out ulong headRaw)
        {
            headRaw = 0;
            foreach (var kv in PendingHeadsByParent)
            {
                var cand = new EntityRef { Raw = kv.Value };
                if (IsAlive(frame, cand) && !EncountersByHead.ContainsKey(kv.Value))
                {
                    if (PendingHeadsByParent.TryRemove(kv.Key, out headRaw))
                        return true;
                }
            }
            return false;
        }

        private static bool TryIsCrucibleRunInProgress(Frame frame)
        {
            try
            {
                return InfiniteDungeonAPI.IsCrucibleRunInProgress(frame);
            }
            catch (Exception e)
            {
                long now = Environment.TickCount64;
                long prev = Volatile.Read(ref _lastCrucibleCheckWarnTick);
                if (prev == 0L || now - prev >= ThrottledWarnCooldownMs)
                {
                    if (Interlocked.CompareExchange(ref _lastCrucibleCheckWarnTick, now, prev) == prev)
                        DarakDualBossLog.Warn("[runtime] InfiniteDungeonAPI.IsCrucibleRunInProgress failed (defaulting false): " +
                            e.GetType().Name + ": " + e.Message);
                }
                return false;
            }
        }

        private static void LogThrottledOfflineSkip(Frame frame, long staticGuid)
        {
            long now = Environment.TickCount64;
            long prev = Volatile.Read(ref _lastOfflineSkipLogTick);
            if (prev != 0L && now - prev < ThrottledWarnCooldownMs) return;
            if (Interlocked.CompareExchange(ref _lastOfflineSkipLogTick, now, prev) != prev) return;
            DarakDualBossLog.Write("[runtime] skipped Darak coordinator " + staticGuid +
                ": session is not offline (Frame.Game.IsOffline != true; frame=" + frame.Number +
                ", isVerified=" + frame.IsVerified + ")");
        }

        // Resolves AiControllerComponent via PawnComponent->ControllerRef (avoiding AiUtils.TryGetAiControllerComponentFromPawn
        // whose Il2CppInterop out-pointer wrapper emits UIntPtr..ctor(IntPtr) missing in .NET 6.0.36).
        private static AiControllerComponent* TryResolveAiController(Frame frame, EntityRef npc)
        {
            int ctrlIndex = Volatile.Read(ref _controllerIndex);
            if (frame == null || ctrlIndex <= 0 || !Exists(frame, npc)) return null;

            int pawnIndex = Volatile.Read(ref _pawnIndex);
            if (pawnIndex > 0 && frame.Has(npc, pawnIndex))
            {
                var pawn = (PawnComponent*)frame.GetPointer(npc, pawnIndex);
                if (pawn != null)
                {
                    EntityRef ctrl = pawn->ControllerRef;
                    if (Exists(frame, ctrl) && frame.Has(ctrl, ctrlIndex))
                        return (AiControllerComponent*)frame.GetPointer(ctrl, ctrlIndex);
                }
            }

            return frame.Has(npc, ctrlIndex) ? (AiControllerComponent*)frame.GetPointer(npc, ctrlIndex) : null;
        }

        private static void TryWakeAndSyncHead(Frame frame, DualBossEncounter encounter, EntityRef mutant, EntityRef head)
        {
            int actionIndex = Volatile.Read(ref _actionIndex);
            if (actionIndex > 0 && frame.Has(head, actionIndex))
            {
                var actionCmp = (ActionComponent*)frame.GetPointer(head, actionIndex);
                if (actionCmp != null)
                {
                    var layers = (AssetRefCommonActionData*)((byte*)actionCmp + OffsetActionData);
                    if (layers[0].Id.Value == DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid ||
                        layers[1].Id.Value == DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid)
                        return; // Wait until transformationDarakMutantHead spawn action finishes cleanly.
                }
            }

            // Rollback-safe deferred combat-physics promotion: keep vanilla spawn physics (ColliderType=None,
            // darakMutantHeadCharCtrlData CollidersMask=0x00400800) during the 296-frame throw flight, then promote
            // to combat Cylinder (r=0.75m, h=1.60m, Layer=Character) + darakMutantCharCtrlData once flight ends.
            EnsureHeadCombatPhysicsPromoted(frame, head, out bool promotedNow, out long broadRadiusRaw, out int collidersMask, out int colliderType);

            var headCtrl = TryResolveAiController(frame, head);
            if (headCtrl == null)
            {
                if (!encounter.MissingControllerWarned)
                {
                    encounter.MissingControllerWarned = true;
                    DarakDualBossLog.Warn("[wake] head AiControllerComponent unavailable; head=" + head.Raw +
                        " pawnIdx=" + Volatile.Read(ref _pawnIndex) +
                        " ctrlIdx=" + Volatile.Read(ref _controllerIndex));
                }
                return;
            }

            if (headCtrl->TreeRef.m_index == 0 && !encounter.MissingTreeWarned)
            {
                encounter.MissingTreeWarned = true;
                DarakDualBossLog.Warn("[wake] head AiController has empty TreeRef (index=0); head=" + head.Raw +
                    " data=0x" + headCtrl->Data.Id.Value.ToString("X16"));
            }

            if (headCtrl->Data.Id.Value == 0)
                headCtrl->Data = new AssetRefAiControllerData { Id = new AssetGuid { Value = DarakDualBossPolicy.SyntheticHeadControllerGuid } };

            if ((bool)headCtrl->IsDisabled)
                headCtrl->IsDisabled = false;
            if ((bool)headCtrl->IsPerceptionDisabled)
                headCtrl->IsPerceptionDisabled = false;

            if (headCtrl->AttackTargetRef.Raw != 0 && IsAlive(frame, headCtrl->AttackTargetRef))
            {
                encounter.LastKnownTargetRaw = headCtrl->AttackTargetRef.Raw;
            }
            else
            {
                EntityRef desiredTarget = default;
                var mutantCtrl = TryResolveAiController(frame, mutant);
                if (mutantCtrl != null && mutantCtrl->AttackTargetRef.Raw != 0 && IsAlive(frame, mutantCtrl->AttackTargetRef))
                {
                    desiredTarget = mutantCtrl->AttackTargetRef;
                    encounter.LastKnownTargetRaw = desiredTarget.Raw;
                }
                else if (encounter.LastKnownTargetRaw != 0)
                {
                    var cachedTarget = new EntityRef { Raw = encounter.LastKnownTargetRaw };
                    if (IsAlive(frame, cachedTarget))
                        desiredTarget = cachedTarget;
                }

                if (desiredTarget.Raw != 0)
                    headCtrl->SetAttackTarget(frame, desiredTarget);
            }

            // Remove any artificial post-wake, enraged, or long-range pursuit combat delay gate so the head attacks/chases promptly.
            double chaseDist = 0.0;
            if (headCtrl->AttackTargetRef.Raw != 0 &&
                TryGetEntityPosition(frame, head, out FPVector3 headPos) &&
                TryGetEntityPosition(frame, headCtrl->AttackTargetRef, out FPVector3 tgtPos))
            {
                chaseDist = ComputeHorizontalDistanceMeters(headPos, tgtPos);
            }
            if (DarakDualBossPolicy.ShouldClearCombatActionDelayGate(encounter.HeadWoken, encounter.HeadEnraged, chaseDist))
            {
                long nowRaw = frame.TimeSinceStart.RawValue;
                long* allowedPtr = (long*)((byte*)headCtrl + OffsetControllerCombatActionAllowed);
                if (*allowedPtr > nowRaw)
                    *allowedPtr = nowRaw;
            }

            if (!encounter.HeadWoken)
            {
                encounter.HeadWoken = true;
                double distFromSpawn = -1.0;
                double distFromMutant = -1.0;
                if (TryGetEntityPosition(frame, head, out FPVector3 wakePos))
                {
                    if (encounter.HasSpawnPos)
                    {
                        var spawnPos = new FPVector3
                        {
                            X = FP.FromRaw(encounter.SpawnPosXRaw),
                            Y = FP.FromRaw(encounter.SpawnPosYRaw),
                            Z = FP.FromRaw(encounter.SpawnPosZRaw),
                        };
                        distFromSpawn = ComputeHorizontalDistanceMeters(spawnPos, wakePos);
                    }
                    if (TryGetEntityPosition(frame, mutant, out FPVector3 mutantPos))
                        distFromMutant = ComputeHorizontalDistanceMeters(mutantPos, wakePos);
                }
                double ccRadiusMeters = broadRadiusRaw / (double)DarakDualBossPolicy.FpOne;
                DarakDualBossLog.Milestone("[wake] head awake head=" + head.Raw +
                    "; ctrl=0x" + headCtrl->Data.Id.Value.ToString("X16") +
                    "; treeIdx=" + headCtrl->TreeRef.m_index +
                    "; target=" + headCtrl->AttackTargetRef.Raw +
                    "; distFromSpawn=" + distFromSpawn.ToString("F2", CultureInfo.InvariantCulture) + "m" +
                    "; distFromMutant=" + distFromMutant.ToString("F2", CultureInfo.InvariantCulture) + "m" +
                    "; ccRadius=" + ccRadiusMeters.ToString("F3", CultureInfo.InvariantCulture) + "m" +
                    "; collidersMask=0x" + ((uint)collidersMask).ToString("X8") +
                    "; colliderType=" + colliderType +
                    "; promotedNow=" + promotedNow +
                    "; frame=" + frame.Number);
            }
        }

        private static void RecordSpawnPosition(Frame frame, DualBossEncounter encounter, EntityRef head, EntityRef mutant)
        {
            if (TryGetEntityPosition(frame, head, out FPVector3 pos) ||
                TryGetEntityPosition(frame, mutant, out pos))
            {
                encounter.HasSpawnPos = true;
                encounter.SpawnPosXRaw = pos.X.RawValue;
                encounter.SpawnPosYRaw = pos.Y.RawValue;
                encounter.SpawnPosZRaw = pos.Z.RawValue;
            }
        }

        private static void EnsureHeadCombatPhysicsPromoted(
            Frame frame,
            EntityRef head,
            out bool promotedNow,
            out long broadRadiusRaw,
            out int collidersMask,
            out int colliderType)
        {
            promotedNow = false;
            broadRadiusRaw = 0L;
            collidersMask = 0;
            colliderType = -1;

            int physIdx = Volatile.Read(ref _physicsIndex);
            int ccIdx = Volatile.Read(ref _charCtrlIndex);
            if (frame == null || physIdx <= 0 || ccIdx <= 0) return;
            if (!frame.Has(head, physIdx) || !frame.Has(head, ccIdx)) return;

            var physCmp = (PhysicsComponent*)frame.GetPointer(head, physIdx);
            var ccCmp = (CharacterControllerComponent*)frame.GetPointer(head, ccIdx);
            if (physCmp == null || ccCmp == null) return;

            colliderType = (int)physCmp->ColliderType;
            broadRadiusRaw = ccCmp->Radius.RawValue;
            collidersMask = ccCmp->CollidersMask;

            if (!DarakDualBossPolicy.NeedsCombatPhysicsPromotion(colliderType, ccCmp->Data.Id.Value))
                return;

            var combatShape = new PhysicsShapeConfig
            {
                ColliderType = PhysicsColliderType.Cylinder,
                Center = default,
                Radius = FP.FromRaw(DarakDualBossPolicy.HeadColliderRadiusRaw),
                CylinderHeight = FP.FromRaw(DarakDualBossPolicy.HeadColliderHeightRaw),
                PlaceBottomOnGround = true,
                HandleDeepPenetration = false,
            };

            FP scale = EntityHelper.GetEntityScale(head, frame);
            if (scale.RawValue <= 0L)
                scale = FP._1;

            // PhysicsComponent.Init updates PhysicsFlagsComponent.Flags (Enabled=1, IsValid=1) natively without
            // calling ICF-folded PhysicsFlagsComponent.set_Enabled.
            physCmp->Init(
                frame,
                ref combatShape,
                DarakDualBossPolicy.PhysicsLayerCharacter,
                scale,
                isTrigger: false,
                isArticulated: false);

            var ccData = frame.Context?.ResourceManager?
                .GetAsset(new AssetGuid { Value = DarakDualBossPolicy.DarakMutantCharCtrlDataGuid })?
                .TryCast<CharacterControllerData>();
            if (ccData != null)
            {
                ccCmp->Data = new AssetRefCharacterControllerData
                {
                    Id = new AssetGuid { Value = DarakDualBossPolicy.DarakMutantCharCtrlDataGuid },
                };
                ccCmp->Radius = physCmp->GetBroadRadius2D(frame);
                ccCmp->InitCachedValues(ccData);
            }
            else
            {
                DarakDualBossLog.Warn("[wake] missing CharacterControllerData asset " +
                    DarakDualBossPolicy.DarakMutantCharCtrlDataGuid + "; head=" + head.Raw);
            }

            GC.KeepAlive(combatShape);
            colliderType = (int)physCmp->ColliderType;
            broadRadiusRaw = ccCmp->Radius.RawValue;
            collidersMask = ccCmp->CollidersMask;
            promotedNow = true;
        }

        private static void PumpMutantEnrageSpeed(Frame frame, DualBossEncounter encounter, EntityRef mutant)
        {
            int actionIndex = Volatile.Read(ref _actionIndex);
            if (actionIndex <= 0 || !frame.Has(mutant, actionIndex)) return;
            var actionCmp = (ActionComponent*)frame.GetPointer(mutant, actionIndex);
            if (actionCmp == null) return;
            var layers = (AssetRefCommonActionData*)((byte*)actionCmp + OffsetActionData);
            if (layers[1].Id.Value == 0L) return;
            var reqIds = (int*)((byte*)actionCmp + OffsetActionRequestId);
            int castId = reqIds[1];
            if (castId == 0 || castId == encounter.LastMutantSpeedBoostedCastId) return;

            *(long*)((byte*)actionCmp + OffsetActionCtx + OffsetActionRuntimeSpeedScalar) =
                DarakDualBossPolicy.ResolveMutantActionSpeedScalarRaw(enraged: true);
            encounter.LastMutantSpeedBoostedCastId = castId;
        }

        private static void PumpHeadCombatAndAudio(
            Frame frame,
            DualBossEncounter encounter,
            EntityRef mutant,
            EntityRef head,
            bool mutantAlive,
            bool headAlive,
            out long actionGuid,
            out float actionTimeSec)
        {
            actionGuid = 0L;
            actionTimeSec = 0f;
            int actionIndex = Volatile.Read(ref _actionIndex);
            if (actionIndex <= 0 || !frame.Has(head, actionIndex)) return;

            var actionCmp = (ActionComponent*)frame.GetPointer(head, actionIndex);
            if (actionCmp == null) return;

            var layers = (AssetRefCommonActionData*)((byte*)actionCmp + OffsetActionData);
            var reqIds = (int*)((byte*)actionCmp + OffsetActionRequestId);

            int castId;
            if (layers[1].Id.Value != 0L)
            {
                actionGuid = layers[1].Id.Value;
                castId = reqIds[1];
            }
            else
            {
                actionGuid = layers[0].Id.Value;
                castId = reqIds[0];
            }

            long timeRaw = *(long*)((byte*)actionCmp + OffsetActionCtx + OffsetActionRuntimeTime);
            actionTimeSec = timeRaw / (float)DarakDualBossPolicy.FpOne;

            EntityRef targetEntity = ResolveAttackTarget(frame, encounter, mutant, head);
            bool haveHeadPos = TryGetEntityPosition(frame, head, out FPVector3 headPos);
            FPVector3 targetPos = default;
            bool haveTargetPos = targetEntity.Raw != 0 && TryGetEntityPosition(frame, targetEntity, out targetPos);
            double targetDist = haveHeadPos && haveTargetPos ? ComputeHorizontalDistanceMeters(headPos, targetPos) : 0.0;

            // Track deterministic target planar velocity on verified frames for predictive spit & tentacle ambush lead.
            if (frame.IsVerified && haveTargetPos)
            {
                double tx = targetPos.X.RawValue / (double)DarakDualBossPolicy.FpOne;
                double tz = targetPos.Z.RawValue / (double)DarakDualBossPolicy.FpOne;
                int curFrame = frame.Number;
                if (encounter.HasPrevTargetPos)
                {
                    int df = curFrame - encounter.PrevTargetFrame;
                    if (df >= 1 && df <= 15)
                    {
                        double dtSec = df / 60.0;
                        encounter.TargetVelX = (tx - encounter.PrevTargetX) / dtSec;
                        encounter.TargetVelZ = (tz - encounter.PrevTargetZ) / dtSec;
                    }
                    else if (df > 15 || df < 0)
                    {
                        encounter.TargetVelX = 0.0;
                        encounter.TargetVelZ = 0.0;
                    }
                }
                encounter.PrevTargetX = tx;
                encounter.PrevTargetZ = tz;
                encounter.PrevTargetFrame = curFrame;
                encounter.HasPrevTargetPos = true;
            }

            bool expandedKit = _config != null && _config.EnableExpandedKit.Value;
            bool isNewCast = actionGuid != encounter.LastObservedActionGuid || castId != encounter.LastObservedCastId;
            if (isNewCast)
            {
                encounter.LastObservedActionGuid = actionGuid;
                encounter.LastObservedCastId = castId;
                encounter.RangedSpitLatched = expandedKit &&
                    actionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid &&
                    haveHeadPos && haveTargetPos &&
                    DarakDualBossPolicy.ShouldLatchRangedSpitAtCastStart(targetDist);
            }

            int nextLeapNumber = encounter.LeapLandingCount + (castId == encounter.LastLeapEruptionCastId ? 0 : 1);
            bool useEruptionLeapAudio = expandedKit &&
                actionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
                DarakDualBossPolicy.ShouldTriggerLeapEruption(nextLeapNumber, encounter.HeadEnraged);

            DarakHeadAudio.PublishSimState(
                head.Raw,
                actionGuid,
                castId,
                actionTimeSec,
                headAlive,
                encounter.RangedSpitLatched,
                useEruptionLeapAudio);

            if (!frame.IsVerified || !headAlive || !expandedKit) return;

            // 1. Dynamic action tempo: 1.28x when HeadEnraged (mutant fell), or 1.12x blind-spot pincer leap
            //    when the player has their back/side turned toward the head while engaging Darak Mutant body.
            if (castId != encounter.LastSpeedBoostedCastId &&
                (actionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid ||
                 actionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid))
            {
                bool pincerLeap = false;
                if (!encounter.HeadEnraged &&
                    mutantAlive &&
                    actionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
                    haveHeadPos &&
                    haveTargetPos &&
                    TryGetEntityForward(frame, targetEntity, out FPVector3 targetFwd))
                {
                    pincerLeap = DarakDualBossPolicy.IsTargetBlindSpotPincer(
                        targetFwd.X.RawValue / (double)DarakDualBossPolicy.FpOne,
                        targetFwd.Z.RawValue / (double)DarakDualBossPolicy.FpOne,
                        targetPos.X.RawValue / (double)DarakDualBossPolicy.FpOne,
                        targetPos.Z.RawValue / (double)DarakDualBossPolicy.FpOne,
                        headPos.X.RawValue / (double)DarakDualBossPolicy.FpOne,
                        headPos.Z.RawValue / (double)DarakDualBossPolicy.FpOne);
                }

                long speedRaw = DarakDualBossPolicy.ResolveHeadActionSpeedScalarRaw(encounter.HeadEnraged, pincerLeap);
                if (speedRaw != DarakDualBossPolicy.FpOne)
                    *(long*)((byte*)actionCmp + OffsetActionCtx + OffsetActionRuntimeSpeedScalar) = speedRaw;
                encounter.LastSpeedBoostedCastId = castId;
            }

            // 2. Predictive Plague Spit Volley: handSwipe at range (or roll-catch >= 4.0m) -> 3 orbs (-16/0/+16 deg),
            //    upgraded to 5 orbs (-28/-14/0/+14/+28 deg) when enraged.
            if (actionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid &&
                actionTimeSec >= DarakDualBossPolicy.RangedSpitReleaseTimeSec &&
                castId != encounter.LastSpitCastId &&
                haveHeadPos &&
                DarakDualBossPolicy.ShouldFireRangedSpitVolley(encounter.RangedSpitLatched, haveTargetPos ? targetDist : 0.0))
            {
                encounter.LastSpitCastId = castId;
                TryFireSludgeSpitVolley(frame, encounter, head, targetEntity, headPos, haveTargetPos, targetPos, targetDist, encounter.HeadEnraged);
            }

            // 3. Plague Leap Eruption Slam + Predictive Tentacle Ground-Spike Ambush at landing (t >= 1.05s).
            if (actionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
                actionTimeSec >= DarakDualBossPolicy.LeapEruptionTriggerTimeSec &&
                castId != encounter.LastLeapEruptionCastId &&
                haveHeadPos)
            {
                encounter.LastLeapEruptionCastId = castId;
                encounter.LeapLandingCount++;
                TryTriggerLeapEruptionAndAmbush(frame, encounter, head, headPos, targetEntity, haveTargetPos, targetPos, targetDist);
            }
        }

        private static void TryTriggerEnrageShockwave(Frame frame, EntityRef head)
        {
            if (!TryGetEntityPosition(frame, head, out FPVector3 headPos)) return;
            var ringData = DarakHeadAiSetup.ResolveHeadEruptionRingData(frame);
            if (ringData == null) return;

            // Pass an explicit empty Il2CppSystem.Nullable<long>() (NEVER C# default/null, which throws NRE in Il2CppInterop unbox).
            EntityRef spawned = InstantiationAPI.Create(
                frame,
                head,
                ringData,
                headPos,
                FP._0,
                new Il2CppSystem.Nullable<long>(),
                false,
                PredictedSpawnId.New(frame, PredictedSpawnSource.SpawnFromAction));
            if (spawned.Raw != 0)
                ringData.OnPlace(frame, spawned, head, default);

            DarakHeadAudio.EnqueueOneShots(head.Raw, DarakHeadAudioCatalog.EruptionRingOneShotEvents);
            DarakDualBossLog.Milestone("[enrage] head survivor enrage shockwave spawned head=" + head.Raw + " entity=" + spawned.Raw + " frame=" + frame.Number);
        }

        private static void TryFireSludgeSpitVolley(
            Frame frame,
            DualBossEncounter encounter,
            EntityRef head,
            EntityRef target,
            FPVector3 headPos,
            bool haveTargetPos,
            FPVector3 targetPos,
            double targetDist,
            bool enraged)
        {
            var orbData = DarakHeadAiSetup.ResolveHeadSludgeOrbData(frame);
            if (orbData == null) return;

            if (!encounter.RangedSpitLatched)
                DarakHeadAudio.EnqueueOneShot(head.Raw, DarakHeadAudioCatalog.EvtSpitPump);

            double headX = headPos.X.RawValue / (double)DarakDualBossPolicy.FpOne;
            double headY = headPos.Y.RawValue / (double)DarakDualBossPolicy.FpOne;
            double headZ = headPos.Z.RawValue / (double)DarakDualBossPolicy.FpOne;

            double aimDx = 0.0;
            double aimDz = 1.0;
            double aimPitchY = 0.02;

            if (haveTargetPos)
            {
                double tx = targetPos.X.RawValue / (double)DarakDualBossPolicy.FpOne;
                double ty = targetPos.Y.RawValue / (double)DarakDualBossPolicy.FpOne;
                double tz = targetPos.Z.RawValue / (double)DarakDualBossPolicy.FpOne;

                double leadSec = DarakDualBossPolicy.ComputeSpitLeadTimeSec(targetDist);
                DarakDualBossPolicy.ComputePredictiveLeadPoint(
                    tx,
                    tz,
                    encounter.TargetVelX,
                    encounter.TargetVelZ,
                    leadSec,
                    DarakDualBossPolicy.MaxSpitLeadOffsetMeters,
                    out double leadX,
                    out double leadZ);

                double dx = leadX - headX;
                double dz = leadZ - headZ;
                double horiz = Math.Sqrt(dx * dx + dz * dz);
                if (horiz > 0.05)
                {
                    aimDx = dx / horiz;
                    aimDz = dz / horiz;
                    aimPitchY = Math.Clamp((ty - headY) / horiz + 0.04, -0.25, 0.25);
                }
            }
            else if (TryGetEntityForward(frame, head, out FPVector3 fwd))
            {
                double fx = fwd.X.RawValue / (double)DarakDualBossPolicy.FpOne;
                double fz = fwd.Z.RawValue / (double)DarakDualBossPolicy.FpOne;
                double horiz = Math.Sqrt(fx * fx + fz * fz);
                if (horiz > 0.05)
                {
                    aimDx = fx / horiz;
                    aimDz = fz / horiz;
                }
            }

            double baseYaw = Math.Atan2(aimDx, aimDz);
            double[] fanAngles = DarakDualBossPolicy.GetSpitFanAnglesDeg(enraged);

            for (int i = 0; i < fanAngles.Length; ++i)
            {
                double yaw = baseYaw + fanAngles[i] * (Math.PI / 180.0);
                double dx = Math.Sin(yaw);
                double dz = Math.Cos(yaw);
                double dy = aimPitchY;
                double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len < 1e-6) len = 1.0;
                dx /= len;
                dy /= len;
                dz /= len;

                var spawnPos = new FPVector3
                {
                    X = FP.FromRaw((long)Math.Round((headX + dx * DarakDualBossPolicy.RangedSpitSpawnForwardMeters) * DarakDualBossPolicy.FpOne)),
                    Y = FP.FromRaw((long)Math.Round((headY + DarakDualBossPolicy.RangedSpitSpawnHeightMeters) * DarakDualBossPolicy.FpOne)),
                    Z = FP.FromRaw((long)Math.Round((headZ + dz * DarakDualBossPolicy.RangedSpitSpawnForwardMeters) * DarakDualBossPolicy.FpOne)),
                };
                var dir = new FPVector3
                {
                    X = FP.FromRaw((long)Math.Round(dx * DarakDualBossPolicy.FpOne)),
                    Y = FP.FromRaw((long)Math.Round(dy * DarakDualBossPolicy.FpOne)),
                    Z = FP.FromRaw((long)Math.Round(dz * DarakDualBossPolicy.FpOne)),
                };

                var spawnParams = new SpawnProjectileParameters
                {
                    Owner = head,
                    ProjectileData = orbData,
                    Weapon = default,
                    WorldPosition = spawnPos,
                    Direction = dir,
                    TargetRef = target,
                    BalanceData = new RuntimeDamageBalanceData { KickbackMulti = FP._1 },
                    EnforceFocusGain = false,
                };
                var projRef = ProjectileUtils.Spawn(
                    frame,
                    spawnParams,
                    PredictedSpawnId.New(frame, PredictedSpawnSource.Projectile));

                if (projRef.Raw != 0)
                {
                    var releaseParams = new ReleaseProjectileParameters
                    {
                        Projectile = projRef,
                        WorldStartPosition = spawnPos,
                        InstigatorRef = head,
                        TargetGroup = DamageTargetGroup.Enemies,
                        Direction = dir,
                        TargetRef = target,
                        ForceLinearMode = true,
                        DisableHoming = true,
                    };
                    ProjectileUtils.Release(frame, releaseParams);
                }
            }
        }

        private static void TryTriggerLeapEruptionAndAmbush(
            Frame frame,
            DualBossEncounter encounter,
            EntityRef head,
            FPVector3 headPos,
            EntityRef target,
            bool haveTargetPos,
            FPVector3 targetPos,
            double targetDist)
        {
            if (DarakDualBossPolicy.ShouldTriggerLeapEruption(encounter.LeapLandingCount, encounter.HeadEnraged))
            {
                var ringData = DarakHeadAiSetup.ResolveHeadEruptionRingData(frame);
                if (ringData != null)
                {
                    EntityRef spawned = InstantiationAPI.Create(
                        frame,
                        head,
                        ringData,
                        headPos,
                        FP._0,
                        new Il2CppSystem.Nullable<long>(),
                        false,
                        PredictedSpawnId.New(frame, PredictedSpawnSource.SpawnFromAction));
                    if (spawned.Raw != 0)
                        ringData.OnPlace(frame, spawned, head, default);

                    // LeapEruptionCues already posts EvtEruptionExplode (2630136485u) at 1.080s;
                    // enqueue EvtEruptionImpact (505169536u) without double-posting EvtEruptionExplode.
                    DarakHeadAudio.EnqueueOneShot(head.Raw, DarakHeadAudioCatalog.EvtEruptionImpact);
                }
            }

            int framesSinceAmbush = frame.Number - encounter.LastTentacleAmbushFrame;
            if (target.Raw != 0 &&
                haveTargetPos &&
                DarakDualBossPolicy.ShouldSpawnTentacleAmbushOnLeap(
                    encounter.HeadEnraged,
                    encounter.LeapLandingCount,
                    targetDist,
                    framesSinceAmbush))
            {
                var popupData = DarakHeadAiSetup.ResolveTentaclePopupData(frame);
                if (popupData != null)
                {
                    double tx = targetPos.X.RawValue / (double)DarakDualBossPolicy.FpOne;
                    double tz = targetPos.Z.RawValue / (double)DarakDualBossPolicy.FpOne;
                    DarakDualBossPolicy.ComputePredictiveLeadPoint(
                        tx,
                        tz,
                        encounter.TargetVelX,
                        encounter.TargetVelZ,
                        DarakDualBossPolicy.TentacleAmbushLeadTimeSec,
                        DarakDualBossPolicy.MaxTentacleLeadOffsetMeters,
                        out double spikeX,
                        out double spikeZ);
                    var spikePos = new FPVector3
                    {
                        X = FP.FromRaw((long)Math.Round(spikeX * DarakDualBossPolicy.FpOne)),
                        Y = targetPos.Y,
                        Z = FP.FromRaw((long)Math.Round(spikeZ * DarakDualBossPolicy.FpOne)),
                    };

                    EntityRef spawned = InstantiationAPI.Create(
                        frame,
                        head,
                        popupData,
                        spikePos,
                        FP._0,
                        new Il2CppSystem.Nullable<long>(),
                        false,
                        PredictedSpawnId.New(frame, PredictedSpawnSource.SpawnFromAction));
                    if (spawned.Raw != 0)
                    {
                        InvokeEntityOnPlace(frame, popupData, spawned, head);
                        encounter.LastTentacleAmbushFrame = frame.Number;
                    }
                }
            }
        }

        private static void InvokeEntityOnPlace(Frame frame, EntityData entityData, EntityRef spawned, EntityRef owner)
        {
            if (spawned.Raw == 0 || entityData == null) return;
            var continuous = entityData.TryCast<ContinuousAreaDamageData>();
            if (continuous != null)
            {
                continuous.OnPlace(frame, spawned, owner, default);
                return;
            }
            var timelineCollider = entityData.TryCast<TimelineColliderData>();
            if (timelineCollider != null)
            {
                timelineCollider.OnPlace(frame, spawned, owner, default);
                return;
            }
            var trap = entityData.TryCast<TrapData>();
            if (trap != null)
            {
                trap.OnPlace(frame, spawned, owner, default);
                return;
            }
            var placeable = entityData.TryCast<IEntityPlaceable>();
            if (placeable != null)
                placeable.OnPlace(frame, spawned, owner, default);
        }

        private static EntityRef ResolveAttackTarget(Frame frame, DualBossEncounter encounter, EntityRef mutant, EntityRef head)
        {
            var headCtrl = TryResolveAiController(frame, head);
            if (headCtrl != null && headCtrl->AttackTargetRef.Raw != 0 && Exists(frame, headCtrl->AttackTargetRef))
                return headCtrl->AttackTargetRef;

            var mutantCtrl = TryResolveAiController(frame, mutant);
            if (mutantCtrl != null && mutantCtrl->AttackTargetRef.Raw != 0 && Exists(frame, mutantCtrl->AttackTargetRef))
                return mutantCtrl->AttackTargetRef;

            if (encounter != null && encounter.LastKnownTargetRaw != 0)
            {
                var cached = new EntityRef { Raw = encounter.LastKnownTargetRaw };
                if (Exists(frame, cached))
                    return cached;
            }

            return default;
        }

        private static bool TryGetEntityPosition(Frame frame, EntityRef entity, out FPVector3 pos)
        {
            pos = default;
            int txIdx = Volatile.Read(ref _transformIndex);
            if (txIdx <= 0 || !Exists(frame, entity) || !frame.Has(entity, txIdx)) return false;
            var tx = (TransformComponent*)frame.GetPointer(entity, txIdx);
            if (tx == null) return false;
            pos = tx->RawPosition;
            return true;
        }

        private static bool TryGetEntityForward(Frame frame, EntityRef entity, out FPVector3 fwd)
        {
            fwd = default;
            int txIdx = Volatile.Read(ref _transformIndex);
            if (txIdx <= 0 || !Exists(frame, entity) || !frame.Has(entity, txIdx)) return false;
            var tx = (TransformComponent*)frame.GetPointer(entity, txIdx);
            if (tx == null) return false;
            fwd = tx->Forward;
            return true;
        }

        private static double ComputeHorizontalDistanceMeters(FPVector3 a, FPVector3 b)
        {
            double dx = (a.X.RawValue - b.X.RawValue) / (double)DarakDualBossPolicy.FpOne;
            double dz = (a.Z.RawValue - b.Z.RawValue) / (double)DarakDualBossPolicy.FpOne;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetStat(Frame __0, EntityRef __1, StatType __2, ref FP __result) =>
            HandleGetStat(__0, __1, __2, ref __result);

        private static void HandleGetStat(Frame frame, EntityRef entity, StatType statType, ref FP result)
        {
            if (!_enabled || frame == null || entity.Raw == 0) return;
            bool spawningHead = _spawningHeadDepth > 0 && entity.Raw != _spawningHeadParentRaw;
            if (!spawningHead && EncountersByHead.IsEmpty && EncountersByMutant.IsEmpty) return;

            try
            {
                int stat = (int)statType;
                if (spawningHead)
                {
                    if (stat != DarakDualBossPolicy.StatMaxHealth &&
                        stat != DarakDualBossPolicy.StatDamage &&
                        stat != DarakDualBossPolicy.StatPoiseDamage &&
                        stat != DarakDualBossPolicy.StatBuildupThresholdCoefficient &&
                        stat != DarakDualBossPolicy.StatPoiseDefense)
                        return;

                    if (!IsConfirmedOffline(frame)) return;
                    result.RawValue = DarakDualBossPolicy.ScaleHeadStatRaw(
                        stat,
                        result.RawValue,
                        _config.HeadHpMultiplier.Value,
                        _config.HeadDamageMultiplier.Value,
                        enraged: false,
                        _activeUpdateIsPlague);
                    return;
                }

                if (EncountersByHead.TryGetValue(entity.Raw, out var headEnc))
                {
                    if (stat != DarakDualBossPolicy.StatMaxHealth &&
                        stat != DarakDualBossPolicy.StatDamage &&
                        stat != DarakDualBossPolicy.StatPoiseDamage &&
                        stat != DarakDualBossPolicy.StatBuildupThresholdCoefficient &&
                        stat != DarakDualBossPolicy.StatPoiseDefense)
                        return;

                    if (!IsConfirmedOffline(frame)) return;
                    result.RawValue = DarakDualBossPolicy.ScaleHeadStatRaw(
                        stat,
                        result.RawValue,
                        _config.HeadHpMultiplier.Value,
                        _config.HeadDamageMultiplier.Value,
                        headEnc.HeadEnraged,
                        headEnc.IsPlagueSystem);
                }
                else if (stat == DarakDualBossPolicy.StatDamage &&
                         EncountersByMutant.TryGetValue(entity.Raw, out var mutantEnc) &&
                         mutantEnc.MutantEnraged)
                {
                    if (!IsConfirmedOffline(frame)) return;
                    result.RawValue = DarakDualBossPolicy.ScaleMutantEnrageStatRaw(stat, result.RawValue, true);
                }
            }
            catch (Exception e) { SimError("get-stat", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterIsBoss(Frame __0, EntityRef __1, ref bool __result) =>
            HandleIsBoss(__0, __1, ref __result);

        private static void HandleIsBoss(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || result || frame == null || entity.Raw == 0 || EncountersByHead.IsEmpty) return;
            try
            {
                if (EncountersByHead.ContainsKey(entity.Raw) && IsConfirmedOffline(frame))
                    result = true;
            }
            catch (Exception e) { SimError("is-boss", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterCharacterAllowsFinisher(Frame __0, EntityRef __1, ref bool __result) =>
            HandleCharacterAllowsFinisher(__0, __1, ref __result);

        private static void HandleCharacterAllowsFinisher(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || !result || frame == null || entity.Raw == 0 || EncountersByHead.IsEmpty) return;
            try
            {
                if (EncountersByHead.ContainsKey(entity.Raw) && IsConfirmedOffline(frame))
                    result = false;
            }
            catch (Exception e) { SimError("finisher", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterRequiresStaggerForBackstab(Frame __0, EntityRef __1, ref bool __result) =>
            HandleRequiresStaggerForBackstab(__0, __1, ref __result);

        private static void HandleRequiresStaggerForBackstab(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || result || frame == null || entity.Raw == 0 || EncountersByHead.IsEmpty) return;
            try
            {
                if (EncountersByHead.ContainsKey(entity.Raw) && IsConfirmedOffline(frame))
                    result = true;
            }
            catch (Exception e) { SimError("backstab-stagger", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterOverheadHealth(Frame __0, EntityRef __1, ref bool __result) =>
            HandleOverheadHealth(__0, __1, ref __result);

        private static void HandleOverheadHealth(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || !result || !_viewHooksEnabled || frame == null || entity.Raw == 0) return;
            if (_config == null ||
                !DarakDualBossPolicy.ShouldUseDualBossHud(_config.TrueDualBoss.Value, _config.EnableDualBossHud.Value) ||
                EncountersByHead.IsEmpty)
                return;
            if (!IsConfirmedOffline(frame)) return;
            try
            {
                if (EncountersByHead.ContainsKey(entity.Raw))
                    result = false;
            }
            catch (Exception e) { ViewError("overhead-health", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetValidBossesInZone(Frame __0, int __1, Il2CppSystem.Collections.Generic.List<EntityRef> __2) =>
            HandleValidBossesInZone(__0, __1, __2);

        private static void HandleValidBossesInZone(Frame frame, int zone, Il2CppSystem.Collections.Generic.List<EntityRef> validBosses)
        {
            if (!_enabled || frame == null || validBosses == null || _config == null) return;
            if (!DarakDualBossPolicy.ShouldUseDualBossHud(_config.TrueDualBoss.Value, _config.EnableDualBossHud.Value)) return;
            if (!DarakDualBossPolicy.ShouldIndexEncounterByZone(zone)) return;
            if (!EncountersByZone.TryGetValue(zone, out var enc)) return;
            if (!IsConfirmedOffline(frame)) return;

            try
            {
                var mutant = new EntityRef { Raw = enc.MutantEntityRaw };
                var head = new EntityRef { Raw = enc.HeadEntityRaw };
                bool mutantAlive = IsAlive(frame, mutant);
                bool headAlive = IsAlive(frame, head);
                if (!mutantAlive && !headAlive)
                    return;

                validBosses.Clear();
                if (mutantAlive) validBosses.Add(mutant);
                if (headAlive) validBosses.Add(head);

                int count = validBosses.Count;
                if (count != Volatile.Read(ref _lastLoggedHudCount))
                {
                    Volatile.Write(ref _lastLoggedHudCount, count);
                    DarakDualBossLog.Write("[hud] validBosses zone=" + zone + " count=" + count +
                        " mutant=" + (mutantAlive ? mutant.Raw : 0) +
                        " head=" + (headAlive ? head.Raw : 0));
                }
            }
            catch (Exception e) { SimError("valid-bosses", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetAmountForEnemy(Frame __0, EntityRef __1, ViewSidePickupIntegerContentsType __2, ref FP __result) =>
            HandleGetAmountForEnemy(__0, __1, __2, ref __result);

        private static void HandleGetAmountForEnemy(Frame frame, EntityRef entity, ViewSidePickupIntegerContentsType contentsType, ref FP result)
        {
            if (!_enabled || frame == null || entity.Raw == 0 || EncountersByHead.IsEmpty) return;
            if (contentsType != ViewSidePickupIntegerContentsType.CrucibleTrace) return;
            try
            {
                // Suppress Crucible Trace drop on severed head so Crucible Floor 4 / Boss Rush does not double-award 600 traces.
                if (EncountersByHead.ContainsKey(entity.Raw) && IsConfirmedOffline(frame))
                    result = default;
            }
            catch (Exception e) { SimError("crucible-traces", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateHud(BossStatsView __instance, Frame __0, float __1) =>
            HandleUpdateHud(__instance, __0, __1);

        private static void HandleUpdateHud(BossStatsView view, Frame frame, float dt)
        {
            if (!_enabled || !_viewHooksEnabled || view == null || frame == null) return;
            if (_config == null ||
                !DarakDualBossPolicy.ShouldUseDualBossHud(_config.TrueDualBoss.Value, _config.EnableDualBossHud.Value))
                return;
            bool noActiveEncounters = EncountersByCoordinator.IsEmpty && EncountersByZone.IsEmpty;
            bool resetPending = Volatile.Read(ref _hudResetPending) != 0;
            if (noActiveEncounters && !resetPending) return;
            if (!IsConfirmedOffline(frame)) return;

            try
            {
                var strategy = view.m_currentViewStrategy;
                if (strategy == null) return;

                EntityRef activeCoordinatorRef = strategy.AiCoordinatorRef;
                int activeZoneId = strategy.BossBattleZoneId;
                if (activeZoneId == 0)
                    activeZoneId = view.m_bossBattleZoneId;

                DualBossEncounter enc = null;
                if (activeCoordinatorRef.Raw != 0)
                    EncountersByCoordinator.TryGetValue(activeCoordinatorRef.Raw, out enc);
                if (enc == null && DarakDualBossPolicy.ShouldIndexEncounterByZone(activeZoneId))
                    EncountersByZone.TryGetValue(activeZoneId, out enc);

                // Encounter reset back to Phase 1: restore SingleBossHealthBarStrategy if BossStatsView
                // retained our Phase-2 MultipleHealthBarsForMultipleBossesStrategy instance.
                bool isOwnedMulti = strategy.Pointer != IntPtr.Zero &&
                    strategy.Pointer.ToInt64() == Volatile.Read(ref _ownedMultiStrategyPtr);
                if (DarakDualBossPolicy.ShouldRestoreSingleBossHudOnReset(enc != null, isOwnedMulti, resetPending))
                {
                    Volatile.Write(ref _hudResetPending, 0);
                    Volatile.Write(ref _ownedMultiStrategyPtr, 0L);
                    Volatile.Write(ref _lastLoggedHudStateKey, -1);
                    var single = new SingleBossHealthBarStrategy();
                    view.ReleaseViewStrategy();
                    view.m_currentViewStrategy = single;
                    single.Initialize(view, activeZoneId, activeCoordinatorRef);
                    single.UpdateHud(dt);
                    DarakDualBossLog.Milestone("[hud] restored SingleBossHealthBarStrategy after encounter reset zone=" +
                        activeZoneId + " coord=" + activeCoordinatorRef.Raw);
                    return;
                }
                if (noActiveEncounters && resetPending && !isOwnedMulti)
                {
                    // Native OnPlayerExitBossBattleDirector already replaced our strategy; clear reset flag to restore fast-path.
                    Volatile.Write(ref _hudResetPending, 0);
                    Volatile.Write(ref _ownedMultiStrategyPtr, 0L);
                    return;
                }

                if (enc == null)
                    return;

                var mutant = new EntityRef { Raw = enc.MutantEntityRaw };
                var head = new EntityRef { Raw = enc.HeadEntityRaw };
                bool mutantAlive = IsAlive(frame, mutant);
                bool headAlive = IsAlive(frame, head);
                if (!mutantAlive && !headAlive)
                    return;

                int initZoneId = activeZoneId != 0 ? activeZoneId : enc.ZoneGuid;
                EntityRef initCoordRef = activeCoordinatorRef.Raw != 0
                    ? activeCoordinatorRef
                    : (initZoneId == 0 ? new EntityRef { Raw = enc.CoordinatorOwnerRaw } : default);

                var multi = strategy.TryCast<MultipleHealthBarsForMultipleBossesStrategy>();
                if (multi == null)
                {
                    multi = new MultipleHealthBarsForMultipleBossesStrategy
                    {
                        CountAliveOnly = true,
                        IgnoreDisabled = false,
                    };
                    view.ReleaseViewStrategy();
                    view.m_currentViewStrategy = multi;
                    multi.Initialize(view, initZoneId, initCoordRef);
                    multi.UpdateHud(dt);
                    Volatile.Write(ref _ownedMultiStrategyPtr, multi.Pointer.ToInt64());
                    DarakDualBossLog.Milestone("[hud] switched strategy -> MultipleHealthBarsForMultipleBossesStrategy zone=" +
                        initZoneId + " coord=" + initCoordRef.Raw);
                }

                var groups = view.ViewElementGroups;
                if (groups == null || groups.Count == 0) return;

                int aliveCount = DarakDualBossPolicy.ComputeAliveBossCount(mutantAlive, headAlive);

                // Ensure 2nd boss bar exists and is active when both bosses are alive (guards against
                // Phase-2 first-frame initialization when only 1 boss had initialized HealthComponent).
                bool secondGroupActive = groups.Count >= 2 &&
                    groups[1] != null &&
                    groups[1].gameObject != null &&
                    groups[1].gameObject.activeSelf;
                if (DarakDualBossPolicy.ShouldExpandBossHudElements(groups.Count, aliveCount, secondGroupActive))
                {
                    view.SetElementsCount(aliveCount);
                    multi.UpdateHud(dt);
                    groups = view.ViewElementGroups;
                    if (groups == null || groups.Count == 0) return;
                }

                // Trim any lingering extra bar immediately when one boss falls (World Plague Outbreak Path A
                // passes unfiltered Agents.Count including dead corpses; also guards Crucible/Sewer shrinkage).
                if (groups.Count > aliveCount)
                {
                    var extraGroup = groups[aliveCount];
                    bool extraActive = extraGroup != null && extraGroup.gameObject != null && extraGroup.gameObject.activeSelf;
                    if (DarakDualBossPolicy.ShouldTrimBossHudElements(groups.Count, aliveCount, extraActive))
                    {
                        view.SetElementsCount(aliveCount);
                        groups = view.ViewElementGroups;
                        if (groups == null || groups.Count == 0) return;
                    }
                }

                if (aliveCount >= 1 && groups[0] != null && groups[0].gameObject != null && !groups[0].gameObject.activeSelf)
                    groups[0].gameObject.SetActive(true);

                int headGroupIndex = mutantAlive ? 1 : 0;
                if (headAlive && headGroupIndex < groups.Count)
                {
                    var group = groups[headGroupIndex];
                    if (group != null)
                    {
                        var go = group.gameObject;
                        if (go != null && !go.activeSelf) go.SetActive(true);
                        var label = group.BossName;
                        if (label != null)
                        {
                            string expected = ResolveLocalizedHeadBossName();
                            if (!string.Equals(label.text, expected, StringComparison.Ordinal))
                                label.text = expected;
                        }
                    }
                }

                int stateKey = (aliveCount << 8) | ((Math.Min(groups.Count, 15) & 0xF) << 4) | (headGroupIndex & 0xF);
                if (stateKey != Volatile.Read(ref _lastLoggedHudStateKey))
                {
                    Volatile.Write(ref _lastLoggedHudStateKey, stateKey);
                    DarakDualBossLog.Write("[hud] state zone=" + initZoneId +
                        " coord=" + initCoordRef.Raw +
                        " alive=" + aliveCount +
                        " groups=" + groups.Count +
                        " mutantAlive=" + mutantAlive +
                        " headAlive=" + headAlive +
                        " headSlot=" + headGroupIndex);
                }
            }
            catch (Exception e) { ViewError("update-hud", e); }
        }

        private static string ResolveLocalizedHeadBossName()
        {
            // Match MaterialFromLanguage.Localize via non-generic SettingsData.Account.Language
            // (avoiding broken private generic PlayerSettingOptions<Language>.GetIntValue()).
            try
            {
                var account = Il2CppMoon.Forsaken.Core.SettingsData?.Account;
                if (account != null)
                {
                    Il2CppMoon.Forsaken.Language activeLang = account.Language;
                    if (activeLang == Il2CppMoon.Forsaken.Language.TraditionalChinese)
                        return DarakDualBossPolicy.SeveredHeadBossNameZhHant;
                    if (activeLang == Il2CppMoon.Forsaken.Language.SimplifiedChinese)
                        return DarakDualBossPolicy.SeveredHeadBossNameZhHans;
                    int rawLang = (int)activeLang;
                    if (rawLang >= DarakDualBossPolicy.GameLanguageEnglish && rawLang <= DarakDualBossPolicy.GameLanguagePolish)
                        return DarakDualBossPolicy.SeveredHeadBossNameEn;

                    string steamResolved = DarakDualBossPolicy.ResolveSeveredHeadBossNameForSteamLanguage(account.LastKnownSteamLanguage);
                    if (steamResolved != null)
                        return steamResolved;
                }
            }
            catch (Exception e)
            {
                if (Interlocked.Exchange(ref _languageFallbackWarnLogged, 1) == 0)
                    DarakDualBossLog.Warn("[hud] SettingsData.Account.Language read failed; using system fallback: " +
                        e.GetType().Name + ": " + e.Message);
            }

            try
            {
                var lang = UnityEngine.Application.systemLanguage;
                if (lang == UnityEngine.SystemLanguage.ChineseTraditional)
                    return DarakDualBossPolicy.SeveredHeadBossNameZhHant;
                if (lang == UnityEngine.SystemLanguage.Chinese || lang == UnityEngine.SystemLanguage.ChineseSimplified)
                    return DarakDualBossPolicy.SeveredHeadBossNameZhHans;
                return DarakDualBossPolicy.SeveredHeadBossNameEn;
            }
            catch (Exception)
            {
                return DarakDualBossPolicy.ResolveSeveredHeadBossName(CultureInfo.CurrentUICulture?.Name);
            }
        }

        private static void RemoveEncounter(DualBossEncounter enc)
        {
            if (enc == null) return;
            EncountersByCoordinator.TryRemove(enc.CoordinatorOwnerRaw, out _);
            if (DarakDualBossPolicy.ShouldIndexEncounterByZone(enc.ZoneGuid))
                EncountersByZone.TryRemove(enc.ZoneGuid, out _);
            if (enc.MutantEntityRaw != 0) EncountersByMutant.TryRemove(enc.MutantEntityRaw, out _);
            if (enc.HeadEntityRaw != 0)
            {
                EncountersByHead.TryRemove(enc.HeadEntityRaw, out _);
                DarakHeadAudio.NotifyEncounterEnded(enc.HeadEntityRaw);
            }
        }

        private static void PruneStaleEncounters(Frame frame)
        {
            if (frame == null || !frame.IsVerified) return;

            foreach (var kv in EncountersByCoordinator)
            {
                var enc = kv.Value;
                if (enc == null)
                {
                    EncountersByCoordinator.TryRemove(kv.Key, out _);
                    continue;
                }
                var headEntity = new EntityRef { Raw = enc.HeadEntityRaw };
                bool mutantAlive = IsAlive(frame, new EntityRef { Raw = enc.MutantEntityRaw });
                bool headAlive = IsAlive(frame, headEntity);
                if (!mutantAlive && !headAlive)
                {
                    if (enc.BothDeadFrame < 0)
                        enc.BothDeadFrame = frame.Number;

                    bool headExists = Exists(frame, headEntity);
                    long actionGuid = 0L;
                    float actionTimeSec = 0f;
                    if (headExists)
                        TryReadHeadActionState(frame, headEntity, out actionGuid, out actionTimeSec);

                    if (!DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists, actionGuid, actionTimeSec, frame.Number, enc.BothDeadFrame) &&
                        DarakDualBossPolicy.ShouldRemoveEncounter(frame.IsVerified, frame.Number, enc.SpawnFrame, mutantAlive, headAlive))
                    {
                        RemoveEncounter(enc);
                    }
                }
            }

            foreach (var kv in EncountersByHead)
            {
                var enc = kv.Value;
                if (enc != null && frame.Number < enc.SpawnFrame + DarakDualBossPolicy.EncounterRemovalGraceFrames)
                    continue;
                if (!Exists(frame, new EntityRef { Raw = kv.Key }))
                    EncountersByHead.TryRemove(kv.Key, out _);
            }

            foreach (var kv in EncountersByMutant)
            {
                var enc = kv.Value;
                if (enc != null && frame.Number < enc.SpawnFrame + DarakDualBossPolicy.EncounterRemovalGraceFrames)
                    continue;
                if (!Exists(frame, new EntityRef { Raw = kv.Key }))
                    EncountersByMutant.TryRemove(kv.Key, out _);
            }

            if (!PendingHeadsByParent.IsEmpty)
                PruneDeadPendingHeads(frame);
        }

        private static void PruneDeadPendingHeads(Frame frame)
        {
            foreach (var kv in PendingHeadsByParent)
            {
                var parent = new EntityRef { Raw = kv.Key };
                var head = new EntityRef { Raw = kv.Value };
                if (!Exists(frame, parent) || !Exists(frame, head))
                    PendingHeadsByParent.TryRemove(kv.Key, out _);
            }
        }

        private static bool TryReadHeadActionState(Frame frame, EntityRef head, out long actionGuid, out float actionTimeSec)
        {
            actionGuid = 0L;
            actionTimeSec = 0f;
            int actionIndex = Volatile.Read(ref _actionIndex);
            if (actionIndex <= 0 || !frame.Has(head, actionIndex)) return false;
            var actionCmp = (ActionComponent*)frame.GetPointer(head, actionIndex);
            if (actionCmp == null) return false;
            var layers = (AssetRefCommonActionData*)((byte*)actionCmp + OffsetActionData);
            actionGuid = layers[1].Id.Value != 0L ? layers[1].Id.Value : layers[0].Id.Value;
            long timeRaw = *(long*)((byte*)actionCmp + OffsetActionCtx + OffsetActionRuntimeTime);
            actionTimeSec = timeRaw / (float)DarakDualBossPolicy.FpOne;
            return true;
        }

        private static bool Exists(Frame frame, EntityRef entity)
            => entity.Raw != 0 && EntityRefExtensions.ExistsAndNotPendingDestruction(entity, frame);

        private static bool IsAlive(Frame frame, EntityRef entity)
        {
            int healthIndex = Volatile.Read(ref _healthIndex);
            if (healthIndex <= 0 || !Exists(frame, entity) || !frame.Has(entity, healthIndex)) return false;
            byte* health = (byte*)frame.GetPointer(entity, healthIndex);
            return health != null && (*(uint*)(health + OffsetHealthFlag) > 0 || *(long*)(health + OffsetHealthAmount) > 0);
        }

        private static void SimError(string stage, Exception error)
        {
            long now = Environment.TickCount64;
            long prev = Volatile.Read(ref _lastSimErrorTick);
            if (prev != 0L && now - prev < ErrorStrikeCooldownMs)
                return;
            if (Interlocked.CompareExchange(ref _lastSimErrorTick, now, prev) != prev)
                return;

            int count = Interlocked.Increment(ref _simErrors);
            if (count <= MaxSimErrorStrikes)
                DarakDualBossLog.Error("[runtime] ERROR (" + count + "/" + MaxSimErrorStrikes + ") " + stage + ": " +
                    error.GetType().Name + ": " + error.Message + FormatTopStackFrame(error));
            if (count >= MaxSimErrorStrikes && Interlocked.Exchange(ref _simDisabledLogged, 1) == 0)
            {
                _enabled = false;
                DarakDualBossLog.Error("[runtime] disabled simulation hooks after " + MaxSimErrorStrikes + " errors; reloads cleanly on next session");
            }
        }

        private static void ViewError(string stage, Exception error)
        {
            long now = Environment.TickCount64;
            long prev = Volatile.Read(ref _lastViewErrorTick);
            if (prev != 0L && now - prev < ErrorStrikeCooldownMs)
                return;
            if (Interlocked.CompareExchange(ref _lastViewErrorTick, now, prev) != prev)
                return;

            int count = Interlocked.Increment(ref _viewErrors);
            if (count <= MaxViewErrorStrikes)
                DarakDualBossLog.Error("[view] ERROR (" + count + "/" + MaxViewErrorStrikes + ") " + stage + ": " +
                    error.GetType().Name + ": " + error.Message + FormatTopStackFrame(error));
            if (count >= MaxViewErrorStrikes && Interlocked.Exchange(ref _viewDisabledLogged, 1) == 0)
            {
                _viewHooksEnabled = false;
                DarakDualBossLog.Error("[view] disabled HUD/overhead hooks after " + MaxViewErrorStrikes + " errors; reloads cleanly on next session");
            }
        }

        private static string FormatTopStackFrame(Exception error)
        {
            string st = error?.StackTrace;
            if (string.IsNullOrEmpty(st)) return "";
            int nl = st.IndexOf('\n');
            string first = (nl >= 0 ? st.Substring(0, nl) : st).Trim();
            return first.Length > 0 ? " @ " + first : "";
        }
    }
}
