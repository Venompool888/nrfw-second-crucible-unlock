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
            public ulong CoordinatorOwnerRaw;
            public ulong MutantEntityRaw;
            public ulong HeadEntityRaw;
            public bool IsPlagueSystem;
            public bool HeadBoundToCoordinator;
            public bool HeadWoken;
            public bool MissingTreeWarned;
            public bool MissingControllerWarned;
            public bool SubordinateKilled;
            public volatile bool MutantEnraged;
            public volatile bool HeadEnraged;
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
        private const int OffsetActionData = 0x30;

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
        private static int _lastLoggedHudCount = -1;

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
            }
        }

        private static void ResolveComponentIndices(bool logFailure)
        {
            try
            {
                Volatile.Write(ref _healthIndex, ComponentTypeId.GetComponentIndex("HealthComponent"));
                Volatile.Write(ref _pawnIndex, ComponentTypeId.GetComponentIndex("PawnComponent"));
                Volatile.Write(ref _controllerIndex, ComponentTypeId.GetComponentIndex("AiControllerComponent"));
                Volatile.Write(ref _actionIndex, ComponentTypeId.GetComponentIndex("ActionComponent"));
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
                Volatile.Read(ref _actionIndex) > 0)
            {
                return;
            }
            ResolveComponentIndices(logFailure: true);
        }

        internal static bool IsConfirmedOffline(Frame frame)
        {
            var game = frame?.Game;
            var storage = frame?.InstanceDataStorage;
            return game != null && storage != null &&
                   Nrfw.ExcavationModeGate.IsConfirmedOfflineSession(game.Pointer, storage.Pointer, game.IsOffline);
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
                Marshal.OffsetOf<ActionComponent>("_Data_").ToInt64() != OffsetActionData)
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
                if (!IsConfirmedOffline(frame)) return;
                EnsureComponentIndices();

                // Proactively register all 4 private assets into FrameVerified.DynamicAssetDB + InstanceDataStorageSystem
                // as soon as ExcavationMode confirms the offline session (well before entering the Darak arena).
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

                long staticGuid = coordinator->StaticData.Id.Value;
                if (!DarakDualBossPolicy.IsDarakCoordinatorGuid(staticGuid)) return;

                int phase = coordinator->Phase;
                EntityRef owner = coordinator->Owner;
                if (owner.Raw == 0) return;

                if (phase < 2)
                {
                    if (EncountersByCoordinator.TryGetValue(owner.Raw, out var stale))
                        RemoveEncounter(stale);
                    if (!PendingHeadsByParent.IsEmpty)
                        PruneDeadPendingHeads(frame);
                    return;
                }

                if (!IsConfirmedOffline(frame)) return;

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
                        CoordinatorOwnerRaw = owner.Raw,
                        MutantEntityRaw = mutant.Raw,
                        HeadEntityRaw = headRaw,
                        IsPlagueSystem = DarakDualBossPolicy.IsPlagueSystemCoordinator(staticGuid),
                    };

                    EncountersByCoordinator[owner.Raw] = encounter;
                    if (DarakDualBossPolicy.ShouldIndexEncounterByZone(encounter.ZoneGuid))
                        EncountersByZone[encounter.ZoneGuid] = encounter;
                    if (mutant.Raw != 0) EncountersByMutant[mutant.Raw] = encounter;
                    EncountersByHead[headRaw] = encounter;

                    DarakDualBossLog.Milestone("[encounter] ACTIVE scope=" + scope + "; zone=" + encounter.ZoneGuid +
                        "; coordinator=" + owner.Raw + "; mutant=" + mutant.Raw + "; head=" + headRaw +
                        "; frame=" + frame.Number + "; isVerified=" + frame.IsVerified);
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
                        EncountersByHead[newHeadRaw] = encounter;
                        encounter.HeadBoundToCoordinator = false;
                        encounter.HeadWoken = false;
                        encounter.MissingTreeWarned = false;
                        encounter.MissingControllerWarned = false;
                        encounter.SubordinateKilled = false;
                        encounter.MutantEnraged = false;
                        encounter.HeadEnraged = false;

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
                    RemoveEncounter(encounter);
                    return;
                }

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
            DarakDualBossLog.Warn("[runtime] skipped Darak coordinator " + staticGuid +
                ": ExcavationModeGate offline session not confirmed (frame=" + frame.Number +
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

            if (headCtrl->AttackTargetRef.Raw == 0)
            {
                var mutantCtrl = TryResolveAiController(frame, mutant);
                if (mutantCtrl != null && mutantCtrl->AttackTargetRef.Raw != 0)
                    headCtrl->SetAttackTarget(frame, mutantCtrl->AttackTargetRef);
            }

            if (!encounter.HeadWoken)
            {
                encounter.HeadWoken = true;
                DarakDualBossLog.Milestone("[wake] head awake head=" + head.Raw +
                    "; ctrl=0x" + headCtrl->Data.Id.Value.ToString("X16") +
                    "; treeIdx=" + headCtrl->TreeRef.m_index +
                    "; target=" + headCtrl->AttackTargetRef.Raw +
                    "; frame=" + frame.Number);
            }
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
                {
                    RemoveEncounter(enc);
                    return;
                }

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
            if (EncountersByCoordinator.IsEmpty && EncountersByZone.IsEmpty) return;
            if (!IsConfirmedOffline(frame)) return;

            try
            {
                var strategy = view.m_currentViewStrategy;
                if (strategy == null) return;

                EntityRef activeCoordinatorRef = strategy.AiCoordinatorRef;
                int activeZoneId = strategy.BossBattleZoneId;

                DualBossEncounter enc = null;
                if (activeCoordinatorRef.Raw != 0)
                    EncountersByCoordinator.TryGetValue(activeCoordinatorRef.Raw, out enc);
                if (enc == null && DarakDualBossPolicy.ShouldIndexEncounterByZone(activeZoneId))
                    EncountersByZone.TryGetValue(activeZoneId, out enc);
                if (enc == null)
                    return;

                var mutant = new EntityRef { Raw = enc.MutantEntityRaw };
                var head = new EntityRef { Raw = enc.HeadEntityRaw };
                bool mutantAlive = IsAlive(frame, mutant);
                bool headAlive = IsAlive(frame, head);
                if (!mutantAlive && !headAlive)
                {
                    RemoveEncounter(enc);
                    return;
                }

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
                    multi.Initialize(view, activeZoneId, activeCoordinatorRef);
                    multi.UpdateHud(dt);
                    DarakDualBossLog.Milestone("[hud] switched strategy -> MultipleHealthBarsForMultipleBossesStrategy zone=" +
                        activeZoneId + " coord=" + activeCoordinatorRef.Raw);
                }

                var groups = view.ViewElementGroups;
                if (groups == null || groups.Count == 0) return;

                // World Plague Outbreak (AiCoordinatorRef != 0) takes native Path A, which passes unfiltered
                // Agents.Count (including dead corpses) to SetElementsCount instead of alive count. Trim any
                // ghost extra bar immediately once one boss dies so no frozen duplicate bar remains on screen.
                int aliveCount = DarakDualBossPolicy.ComputeAliveBossCount(mutantAlive, headAlive);
                if (activeCoordinatorRef.Raw != 0 && groups.Count > aliveCount)
                {
                    var extraGroup = groups[aliveCount];
                    bool extraActive = extraGroup != null && extraGroup.gameObject != null && extraGroup.gameObject.activeSelf;
                    if (DarakDualBossPolicy.ShouldTrimBossHudElements(true, groups.Count, aliveCount, extraActive))
                    {
                        view.SetElementsCount(aliveCount);
                        groups = view.ViewElementGroups;
                        if (groups == null || groups.Count == 0) return;
                    }
                }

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
            if (enc.HeadEntityRaw != 0) EncountersByHead.TryRemove(enc.HeadEntityRaw, out _);
        }

        private static void PruneStaleEncounters(Frame frame)
        {
            foreach (var kv in EncountersByCoordinator)
            {
                var enc = kv.Value;
                if (enc == null)
                {
                    EncountersByCoordinator.TryRemove(kv.Key, out _);
                    continue;
                }
                bool mutantAlive = IsAlive(frame, new EntityRef { Raw = enc.MutantEntityRaw });
                bool headAlive = IsAlive(frame, new EntityRef { Raw = enc.HeadEntityRaw });
                if (!mutantAlive && !headAlive)
                    RemoveEncounter(enc);
            }

            foreach (var kv in EncountersByHead)
            {
                if (!Exists(frame, new EntityRef { Raw = kv.Key }))
                    EncountersByHead.TryRemove(kv.Key, out _);
            }

            foreach (var kv in EncountersByMutant)
            {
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
                DarakDualBossLog.Error("[runtime] ERROR (" + count + "/" + MaxSimErrorStrikes + ") " + stage + ": " + error.GetType().Name + ": " + error.Message);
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
                DarakDualBossLog.Error("[view] ERROR (" + count + "/" + MaxViewErrorStrikes + ") " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (count >= MaxViewErrorStrikes && Interlocked.Exchange(ref _viewDisabledLogged, 1) == 0)
            {
                _viewHooksEnabled = false;
                DarakDualBossLog.Error("[view] disabled HUD/overhead hooks after " + MaxViewErrorStrikes + " errors; reloads cleanly on next session");
            }
        }
    }
}
