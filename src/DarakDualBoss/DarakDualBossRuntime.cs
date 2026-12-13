using System;
using System.Collections.Concurrent;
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
    ///   - Tracks npcDarakMutantHead spawns from SpawningAPI.SpawnMinion.
    ///   - Binds head into AiCoordinatorComponent.Agents[2] (true dual-boss) or kills subordinate head when mutant dies.
    ///   - Wakes AiControllerComponent and syncs AttackTargetRef once darakMutantHeadSpawnActionData finishes.
    ///   - Scales head stats & survivor enrage via StatsComponent.GetStat, sets IsBoss + finisher immunity.
    ///   - Hides head overhead bar and drives dual Boss health bars in BossStatsView + BossBattleAPI.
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
            public bool SubordinateKilled;
            public volatile bool MutantEnraged;
            public volatile bool HeadEnraged;
        }

        private const int OffsetHealthFlag = 0x04;
        private const int OffsetHealthAmount = 0x10;
        private const int OffsetControllerIsDisabled = 0x14;
        private const int OffsetControllerIsPerceptionDisabled = 0x18;
        private const int OffsetControllerTreeRef = 0x20;
        private const int OffsetControllerData = 0x28;
        private const int OffsetControllerAttackTarget = 0x30;
        private const int OffsetActionData = 0x30;

        private static readonly ConcurrentDictionary<ulong, ulong> PendingHeadsByParent = new();
        private static readonly ConcurrentDictionary<ulong, DualBossEncounter> EncountersByCoordinator = new();
        private static readonly ConcurrentDictionary<int, DualBossEncounter> EncountersByZone = new();
        private static readonly ConcurrentDictionary<ulong, DualBossEncounter> EncountersByHead = new();
        private static readonly ConcurrentDictionary<ulong, DualBossEncounter> EncountersByMutant = new();

        private static DarakDualBossConfig _config;
        private static volatile bool _enabled;
        private static volatile bool _viewHooksEnabled;
        private static int _simErrors;
        private static int _viewErrors;
        private static int _healthIndex = -1;
        private static int _pawnIndex = -1;
        private static int _controllerIndex = -1;
        private static int _actionIndex = -1;
        private static int _lastLoggedHudCount = -1;

        [ThreadStatic] private static bool _inEnabledDarakUpdate;
        [ThreadStatic] private static bool _activeUpdateIsPlague;
        [ThreadStatic] private static ulong _activeUpdateDarak1Raw;
        [ThreadStatic] private static bool _spawningEnabledHead;

        internal static void InstallSimulationHooks(HarmonyLib.Harmony owner, DarakDualBossConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _simErrors = 0;
            _viewErrors = 0;
            _lastLoggedHudCount = -1;

            VerifyLayouts();
            PrepareHandlers();

            DarakDualBossLog.Patch(
                owner,
                typeof(SpawningAPI),
                "SpawnMinion",
                new[] { typeof(Frame), typeof(EntityRef), typeof(AssetRefNpcData), typeof(bool) },
                typeof(DarakDualBossRuntime),
                prefix: nameof(BeforeSpawnMinion),
                postfix: nameof(AfterSpawnMinion),
                expectedReturnType: typeof(EntityRef));

            DarakDualBossLog.Patch(
                owner,
                typeof(AiCoordinatorSystem),
                "UpdateDarakMutant",
                new[] { typeof(Frame), typeof(AiCoordinatorComponent).MakePointerType() },
                typeof(DarakDualBossRuntime),
                prefix: nameof(BeforeUpdateDarakMutant),
                postfix: nameof(AfterUpdateDarakMutant),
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

            _enabled = true;
            DarakDualBossLog.Write("[runtime] installed 8 dual-boss simulation hooks");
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

            _viewHooksEnabled = true;
            DarakDualBossLog.Write("[runtime] installed 3 deferred view & HUD hooks");
        }

        internal static void ResetSession(Frame frame = null)
        {
            _inEnabledDarakUpdate = false;
            _activeUpdateIsPlague = false;
            _activeUpdateDarak1Raw = 0;
            _spawningEnabledHead = false;
            PendingHeadsByParent.Clear();
            EncountersByCoordinator.Clear();
            EncountersByZone.Clear();
            EncountersByHead.Clear();
            EncountersByMutant.Clear();
            Volatile.Write(ref _lastLoggedHudCount, -1);

            if (frame != null)
            {
                try
                {
                    Volatile.Write(ref _healthIndex, ComponentTypeId.GetComponentIndex("HealthComponent"));
                    Volatile.Write(ref _pawnIndex, ComponentTypeId.GetComponentIndex("PawnComponent"));
                    Volatile.Write(ref _controllerIndex, ComponentTypeId.GetComponentIndex("AiControllerComponent"));
                    Volatile.Write(ref _actionIndex, ComponentTypeId.GetComponentIndex("ActionComponent"));
                }
                catch (Exception)
                {
                }
            }
            else
            {
                Volatile.Write(ref _healthIndex, -1);
                Volatile.Write(ref _pawnIndex, -1);
                Volatile.Write(ref _controllerIndex, -1);
                Volatile.Write(ref _actionIndex, -1);
            }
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
            IntPtr amountField = healthClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount");
            if (amountField == IntPtr.Zero || (long)IL2CPP.il2cpp_field_get_offset(amountField) - 2 * IntPtr.Size != OffsetHealthAmount)
                throw new InvalidOperationException("HealthComponent m_amount offset differs from verified build 22928553.");
        }

        private static void PrepareHandlers()
        {
            foreach (string name in new[]
            {
                nameof(HandleBeforeSpawnMinion),
                nameof(HandleSpawnMinion),
                nameof(HandleBeforeUpdateDarakMutant),
                nameof(HandleUpdateDarakMutant),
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
        private static void BeforeSpawnMinion(Frame __0, EntityRef __1, ref AssetRefNpcData __2, ref bool __3) =>
            HandleBeforeSpawnMinion(__0, __1, ref __2, ref __3);

        private static void HandleBeforeSpawnMinion(Frame frame, EntityRef parentNpc, ref AssetRefNpcData npcDataRef, ref bool isMainBossProxy)
        {
            _spawningEnabledHead = false;
            if (!_enabled || !_inEnabledDarakUpdate || !DarakHeadAiSetup.ReadyForCurrentGame) return;
            if (frame == null || parentNpc.Raw == 0) return;
            if (npcDataRef.Id.Value != DarakDualBossPolicy.NpcDarakMutantHeadGuid) return;

            npcDataRef = new AssetRefNpcData { Id = new AssetGuid { Value = DarakDualBossPolicy.PrivateHeadNpcGuid } };
            if (DarakDualBossPolicy.ShouldMarkHeadAsMainBossProxy(_config != null && _config.TrueDualBoss.Value))
                isMainBossProxy = true;
            _spawningEnabledHead = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterSpawnMinion(Frame __0, EntityRef __1, AssetRefNpcData __2, bool __3, EntityRef __result) =>
            HandleSpawnMinion(__0, __1, __2, __3, __result);

        private static void HandleSpawnMinion(Frame frame, EntityRef parentNpc, AssetRefNpcData npcDataRef, bool isMainBossProxy, EntityRef spawned)
        {
            bool wasEnabledHead = _spawningEnabledHead;
            _spawningEnabledHead = false;

            if (!wasEnabledHead || !_enabled || frame == null || _config == null || !_config.Enabled.Value) return;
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
                    " from parent=" + parentNpc.Raw + " frame=" + frame.Number);
            }
            catch (Exception e) { SimError("spawn-minion", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeUpdateDarakMutant(Frame __0, AiCoordinatorComponent* __1) =>
            HandleBeforeUpdateDarakMutant(__0, __1);

        private static void HandleBeforeUpdateDarakMutant(Frame frame, AiCoordinatorComponent* coordinator)
        {
            _inEnabledDarakUpdate = false;
            _activeUpdateIsPlague = false;
            _activeUpdateDarak1Raw = 0;

            if (!_enabled || frame == null || coordinator == null || _config == null || !_config.Enabled.Value) return;

            try
            {
                long staticGuid = coordinator->StaticData.Id.Value;
                if (!DarakDualBossPolicy.IsDarakCoordinatorGuid(staticGuid)) return;
                if (!IsConfirmedOffline(frame)) return;

                bool isCrucible = false;
                try { isCrucible = InfiniteDungeonAPI.IsCrucibleRunInProgress(frame); } catch (Exception) { }
                var scope = DarakDualBossPolicy.ClassifyEncounter(staticGuid, coordinator->ZoneGuid, isCrucible);
                if (!_config.IsScopeEnabled(scope)) return;

                if (!DarakHeadAiSetup.EnsureReady(frame)) return;

                EntityRef* agents = (EntityRef*)((byte*)coordinator + 0x20);
                _inEnabledDarakUpdate = true;
                _activeUpdateIsPlague = DarakDualBossPolicy.IsPlagueSystemCoordinator(staticGuid);
                _activeUpdateDarak1Raw = agents[0].Raw;
            }
            catch (Exception e) { SimError("before-update-darak", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateDarakMutant(Frame __0, AiCoordinatorComponent* __1) =>
            HandleUpdateDarakMutant(__0, __1);

        private static void HandleUpdateDarakMutant(Frame frame, AiCoordinatorComponent* coordinator)
        {
            ulong darak1Raw = _activeUpdateDarak1Raw;
            try
            {
                if (!_enabled || frame == null || coordinator == null || _config == null || !_config.Enabled.Value) return;
                if (!DarakHeadAiSetup.ReadyForCurrentGame) return;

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

                bool isCrucible = false;
                try { isCrucible = InfiniteDungeonAPI.IsCrucibleRunInProgress(frame); } catch (Exception) { }
                var scope = DarakDualBossPolicy.ClassifyEncounter(staticGuid, coordinator->ZoneGuid, isCrucible);
                if (!_config.IsScopeEnabled(scope)) return;

                EntityRef* agents = (EntityRef*)((byte*)coordinator + 0x20);
                EntityRef mutant = agents[DarakDualBossPolicy.MutantAgentIndex];

                if (!EncountersByCoordinator.TryGetValue(owner.Raw, out var encounter))
                {
                    ulong headRaw = 0;
                    bool claimed = darak1Raw != 0 && PendingHeadsByParent.TryRemove(darak1Raw, out headRaw);
                    if (!claimed)
                        claimed = agents[0].Raw != 0 && PendingHeadsByParent.TryRemove(agents[0].Raw, out headRaw);
                    if (!claimed && !TryClaimAnyPendingHead(frame, mutant, out headRaw))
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
                        "; coordinator=" + owner.Raw + "; mutant=" + mutant.Raw + "; head=" + headRaw);
                }
                else
                {
                    if (mutant.Raw != 0 && encounter.MutantEntityRaw != mutant.Raw)
                    {
                        EncountersByMutant.TryRemove(encounter.MutantEntityRaw, out _);
                        encounter.MutantEntityRaw = mutant.Raw;
                        EncountersByMutant[mutant.Raw] = encounter;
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
                if (DarakDualBossPolicy.ShouldBindHeadToCoordinator(
                    trueDualBoss,
                    phase,
                    headAlive,
                    agents[DarakDualBossPolicy.HeadAgentIndex].Raw == 0))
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
                if (headEnraged && !encounter.HeadEnraged)
                {
                    encounter.HeadEnraged = true;
                    DarakDualBossLog.Milestone("[encounter] head enraged after mutant fell: entity=" + headEntity.Raw);
                }
            }
            catch (Exception e) { SimError("update-darak", e); }
            finally
            {
                _inEnabledDarakUpdate = false;
                _activeUpdateIsPlague = false;
                _activeUpdateDarak1Raw = 0;
                _spawningEnabledHead = false;
            }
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
            if (headCtrl == null) return;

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
            bool spawningHead = _spawningEnabledHead;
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
            if (_config == null || !_config.EnableDualBossHud.Value || EncountersByHead.IsEmpty) return;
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
            if (!_enabled || frame == null || validBosses == null || _config == null || !_config.EnableDualBossHud.Value) return;
            if (!DarakDualBossPolicy.ShouldIndexEncounterByZone(zone)) return;
            if (!EncountersByZone.TryGetValue(zone, out var enc)) return;
            if (!IsConfirmedOffline(frame)) return;

            try
            {
                var mutant = new EntityRef { Raw = enc.MutantEntityRaw };
                var head = new EntityRef { Raw = enc.HeadEntityRaw };
                bool mutantAlive = IsAlive(frame, mutant);
                bool headAlive = IsAlive(frame, head);
                if (!mutantAlive && !headAlive) return;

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
            if (_config == null || !_config.EnableDualBossHud.Value) return;
            if (EncountersByCoordinator.IsEmpty && EncountersByZone.IsEmpty) return;
            if (!IsConfirmedOffline(frame)) return;

            try
            {
                var strategy = view.m_currentViewStrategy;
                if (strategy == null) return;

                DualBossEncounter enc = null;
                if (strategy.AiCoordinatorRef.Raw != 0)
                    EncountersByCoordinator.TryGetValue(strategy.AiCoordinatorRef.Raw, out enc);
                if (enc == null && DarakDualBossPolicy.ShouldIndexEncounterByZone(strategy.BossBattleZoneId))
                    EncountersByZone.TryGetValue(strategy.BossBattleZoneId, out enc);
                if (enc == null)
                    return;

                var mutant = new EntityRef { Raw = enc.MutantEntityRaw };
                var head = new EntityRef { Raw = enc.HeadEntityRaw };
                bool mutantAlive = IsAlive(frame, mutant);
                bool headAlive = IsAlive(frame, head);
                if (!mutantAlive && !headAlive) return;

                var multi = strategy.TryCast<MultipleHealthBarsForMultipleBossesStrategy>();
                if (multi == null)
                {
                    int zoneId = strategy.BossBattleZoneId;
                    var coordinatorRef = strategy.AiCoordinatorRef;
                    multi = new MultipleHealthBarsForMultipleBossesStrategy
                    {
                        CountAliveOnly = true,
                        IgnoreDisabled = false,
                    };
                    view.ReleaseViewStrategy();
                    view.m_currentViewStrategy = multi;
                    multi.Initialize(view, zoneId, coordinatorRef);
                    multi.UpdateHud(dt);
                    DarakDualBossLog.Milestone("[hud] switched strategy -> MultipleHealthBarsForMultipleBossesStrategy zone=" +
                        zoneId + " coord=" + coordinatorRef.Raw);
                }

                var groups = view.ViewElementGroups;
                if (groups == null || groups.Count == 0) return;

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
            // Match MaterialFromLanguage's active TMP_FontAsset by querying the game's UI language first.
            try
            {
                var settings = Il2CppMoon.Forsaken.Core.SettingsData;
                var langSetting = settings != null ? settings.Language : null;
                if (langSetting != null)
                    return DarakDualBossPolicy.ResolveSeveredHeadBossNameForLanguage(langSetting.GetIntValue());
            }
            catch (Exception)
            {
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
            if (Interlocked.Increment(ref _simErrors) <= 3)
                DarakDualBossLog.Error("[runtime] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (Volatile.Read(ref _simErrors) >= 3)
            {
                _enabled = false;
                DarakDualBossLog.Error("[runtime] disabled simulation hooks after 3 errors; restart required");
            }
        }

        private static void ViewError(string stage, Exception error)
        {
            if (Interlocked.Increment(ref _viewErrors) <= 10)
                DarakDualBossLog.Error("[view] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (Volatile.Read(ref _viewErrors) >= 10)
            {
                _viewHooksEnabled = false;
                DarakDualBossLog.Error("[view] disabled HUD/overhead hooks after 10 errors");
            }
        }
    }
}
