using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // T-089: floor 1 of the fourth trial, the cut Keepers encounter hosted in the Crucible
    // boss room (infiniteDungeonBossC + darakBossFight).
    //
    // Spawning is delegated to BossRoomEncounterRuntime, which intercepts both
    // BossEnemySpawnerOverride.OnUpdateEntityInstance (05A04710) and NpcSpawnerData.TrySpawnEntityForSpawner
    // for darakBossFight's NPC spawner (NpcGuid 92273670), spawning ss1 into MainNpc and ss2 + gs into
    // MinionsList so native BossBattleDirector tracks all three until defeated, keeps the fog gate and
    // boss music up, and positions them in formation inside the circular boss room.
    // The coordinator (BossBattleType 110) is created by native CreateAiCoordinator once the player
    // crosses the fog gate (BossBattleState.Pending) and all three keepers stand alive in the Frame,
    // and is destroyed when nobody is left or phase 2 pair breaks, so the floor clears cleanly.
    //
    // Re-prove the spawner, actor, target and controller on the current frame.
    // Commit offline cooldowns, the surviving keeper and pending blink orders
    // only on verified frames. Never retain component pointers across ticks.
    internal static partial class FourthKeepersRuntime
    {
        private const string OwnerId = "NRFW.CrucibleUnlock.FourthKeepersRuntime";
        private const string CreateMethodField =
            "NativeMethodInfoPtr_CreateAiCoordinator_Public_Static_EntityRef_Frame_AiCoordinatorSettings_Span_1_EntityRef_Int32_EntityRef_0";
        // AiCoordinatorComponent (88 bytes): BossBattle +4, Phase +0xC, StaticData +0x18,
        // Agents[4] +0x20, Owner (the coordinator entity) +0x40.
        private const int OffsetBossBattle = 0x04, OffsetPhase = 0x0C, OffsetStaticData = 0x18, OffsetAgents = 0x20, OffsetOwner = 0x40;
        // HealthComponent: native "is alive" is (uint at +4) > 0 || (amount at +0x10) > 0.
        private const int OffsetHealthFlag = 0x04, OffsetHealthAmount = 0x10;
        // AiControllerComponent.IsDisabled (QBoolean @0x14), LastCombatActivityTimestamp (FP @0x78).
        private const int OffsetControllerIsDisabled = 0x14;
        private const int OffsetControllerCombatTimestamp = 0x78;
        private const int MaxLogs = 40; // per kind and per game
        private const int MaxDiagLogs = 240; // per game
        // A coordinator that cannot be created or guarded is not retried in the same game:
        // native CreateAiCoordinator logs an error per failed call, and a tick loop of those
        // would feed the game's exception watchdog.
        private const int MaxFaultsPerGame = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeCoordinatorSettings { public int BossBattle; public int SpecialType; public long Data; }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct NativeEntitySpan { public EntityRef* Pointer; public int Length; }

        private static PatchOwner _harmony;
        private static bool _ownsBossRoomEncounter;
        // Process scope: hooks installed.
        private static volatile bool _enabled;
        // Game scope: written only by PrepareGame (InitializeContentSystem.OnInit).
        private static volatile bool _routeActive;
        private static IntPtr _createMethod;
        private static int _healthIndex = -1, _pawnIndex = -1, _controllerIndex = -1;
        // Components are read only through ComponentTypeId index + Frame.GetPointer. Managed generic
        // instantiations over native component structs (TryGet<T>, EntityRefExtensions.Get<T>) are not
        // proven in play and a crash in the runtime cannot be caught (2026-12-03 playtest). Only types the
        // interop projects as real structs (ExplicitLayout: AiCoordinator, AiController, Action,
        // DamageResolver, Pawn, Transform) may be dereferenced as T*; Character/Health/spawner components
        // are Il2CppSystem.ValueType wrapper classes and are read as raw bytes or not at all.
        private static int _actionIndex = -1, _damageIndex = -1, _pairedActionIndex = -1;
        private static long _greatSwordNpcGuid, _swordShieldNpcGuid;
        // GC root for the coordinator assets this process created.
        private static readonly List<KeepersBossAiCoordinatorData> CreatedAssets = new List<KeepersBossAiCoordinatorData>();
        // Game scope fault counter (reset by PrepareGame). Stops further coordinator attempts.
        private static int _faults;
        private static int _councilLogs, _guardLogs, _errorLogs, _diagLogs;
        private static int _lastObservedPhase;
        private static long _lastDiagTimeRaw;
        private static ulong _soloKeeperRaw;

        internal static bool Installed => _enabled;
        internal static bool RouteActive => _enabled && _routeActive;
        internal static long GreatSwordNpcGuid => _greatSwordNpcGuid;
        internal static long SwordShieldNpcGuid => _swordShieldNpcGuid;

        internal static bool IsCouncilMemberAlive(Frame frame, EntityRef entity) =>
            _enabled && _routeActive && frame != null && IsAlive(frame, entity);

        internal static bool IsKeeperStandingBy(Frame frame, EntityRef keeper) =>
            _enabled && _routeActive && frame != null && IsAlive(frame, keeper) && IsKeeperDisabled(frame, keeper);

        internal static bool TryGetActiveCouncil(Frame frame, out EntityRef first, out EntityRef second, out EntityRef third)
        {
            first = default;
            second = default;
            third = default;
            if (!_enabled || !_routeActive || frame == null) return false;
            long spawnerRaw = BossRoomEncounterRuntime.ActiveSpawnerHint;
            if (spawnerRaw == 0) return false;
            return TryReadBossRoomCouncil(frame, new EntityRef { Raw = unchecked((ulong)spawnerRaw) },
                out first, out second, out third);
        }

        internal static bool TryReadPresentCouncil(Frame frame, out EntityRef m0, out EntityRef m1, out EntityRef m2, out EntityRef m3, out int count)
        {
            m0 = default; m1 = default; m2 = default; m3 = default; count = 0;
            if (!_enabled || !_routeActive || frame == null) return false;
            long spawnerRaw = BossRoomEncounterRuntime.ActiveSpawnerHint;
            if (spawnerRaw == 0) return false;
            return BossRoomEncounterRuntime.TryReadPresentSpawnerEntities(
                frame,
                new EntityRef { Raw = unchecked((ulong)spawnerRaw) },
                FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
                out m0, out m1, out m2, out m3, out count);
        }

        internal static bool CollectActiveFightingKeepers(Frame frame, out EntityRef a0, out EntityRef a1, out EntityRef a2, out int activeCount)
        {
            a0 = default; a1 = default; a2 = default; activeCount = 0;
            if (!TryReadPresentCouncil(frame, out var m0, out var m1, out var m2, out var m3, out int count))
                return false;

            CollectKeepersMatchingStandby(frame, m0, m1, m2, m3, count, includeStandby: false, ref a0, ref a1, ref a2, ref activeCount);
            if (activeCount == 0)
                CollectKeepersMatchingStandby(frame, m0, m1, m2, m3, count, includeStandby: true, ref a0, ref a1, ref a2, ref activeCount);

            return true;
        }

        private static void CollectKeepersMatchingStandby(Frame frame, EntityRef m0, EntityRef m1, EntityRef m2, EntityRef m3,
            int count, bool includeStandby, ref EntityRef a0, ref EntityRef a1, ref EntityRef a2, ref int activeCount)
        {
            for (int i = 0; i < count; ++i)
            {
                EntityRef candidate = i == 0 ? m0 : (i == 1 ? m1 : (i == 2 ? m2 : m3));
                if (!IsCouncilMemberAlive(frame, candidate) || IsKeeperStandingBy(frame, candidate) != includeStandby)
                    continue;
                if (activeCount == 0) a0 = candidate;
                else if (activeCount == 1) a1 = candidate;
                else if (activeCount == 2) a2 = candidate;
                if (activeCount < 3) activeCount++;
            }
        }

        internal static bool HasOtherLivingCouncilMember(Frame frame, EntityRef victim)
        {
            if (!_enabled || !_routeActive || frame == null || victim.Raw == 0) return false;
            if (!TryReadPresentCouncil(frame, out var m0, out var m1, out var m2, out var m3, out int count))
                return false;
            for (int i = 0; i < count; ++i)
            {
                EntityRef candidate = i == 0 ? m0 : (i == 1 ? m1 : (i == 2 ? m2 : m3));
                if (candidate.Raw != 0 && candidate.Raw != victim.Raw && IsCouncilMemberAlive(frame, candidate))
                    return true;
            }
            return false;
        }

        internal static unsafe void Install()
        {
            if (_harmony != null) throw new InvalidOperationException("Fourth-trial Keepers hooks are already installed.");
            var profiles = EnemyRestorationRuntime.Catalog?.Profiles
                ?? throw new InvalidOperationException("Restored enemy catalog is not loaded.");
            _greatSwordNpcGuid = NpcGuidOf(profiles, FourthKeepersPolicy.GreatSwordProfileKey);
            _swordShieldNpcGuid = NpcGuidOf(profiles, FourthKeepersPolicy.SwordShieldProfileKey);

            if (ActionComponent.ActionLayer != 1 || sizeof(EntityRef) != 8 || sizeof(AiCoordinatorComponent) != 0x58 || AiCoordinatorComponent.SIZE != 0x58 ||
                sizeof(NativeCoordinatorSettings) != 16 || sizeof(NativeEntitySpan) != 16 ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.BossBattle)).ToInt64() != OffsetBossBattle ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.Phase)).ToInt64() != OffsetPhase ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.StaticData)).ToInt64() != OffsetStaticData ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.Owner)).ToInt64() != OffsetOwner ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.RuntimeData)).ToInt64() != 0x48 ||
                Marshal.OffsetOf(typeof(AiCoordinatorRuntimeData), nameof(AiCoordinatorRuntimeData._Keepers)).ToInt64() != 0x08 ||
                Marshal.OffsetOf(typeof(RuntimeDataKeepers), nameof(RuntimeDataKeepers.CoordinatedDashTimestamp)).ToInt64() != 0 ||
                Marshal.OffsetOf(typeof(PawnComponent), nameof(PawnComponent.ControllerRef)).ToInt64() != 0 ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.ControlledEntityRef)).ToInt64() != 0x40 ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.AttackTargetRef)).ToInt64() != 0x30 ||
                Marshal.OffsetOf(typeof(ActionComponent), nameof(ActionComponent.ExclusiveLayerMask)).ToInt64() != 0 ||
                Marshal.OffsetOf(typeof(ActionComponent), nameof(ActionComponent.BlockActionExecution)).ToInt64() != 0x2c ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.OverrideDestination)).ToInt64() != 0xb8 ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.OverrideOrientation)).ToInt64() != 0x90 ||
                Marshal.OffsetOf(typeof(ActionComponent), nameof(ActionComponent.CurrentExecutionRequestId)).ToInt64() != 0x14 ||
                Marshal.OffsetOf(typeof(ActionComponent), nameof(ActionComponent.ActionCtx)).ToInt64() != 0x70 ||
                Marshal.OffsetOf(typeof(ActionRuntime), nameof(ActionRuntime.RootMotionScale)).ToInt64() != 0x1e8 ||
                Marshal.OffsetOf(typeof(ActionRuntime), nameof(ActionRuntime.StartPosition)).ToInt64() != 0x200 ||
                Marshal.OffsetOf(typeof(ActionRuntime), nameof(ActionRuntime.StateTimeCursor)).ToInt64() != 0x60 ||
                Marshal.OffsetOf(typeof(ActionRuntime), nameof(ActionRuntime.Time)).ToInt64() != 0x68 ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.IsDisabled)).ToInt64() != OffsetControllerIsDisabled ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.CombatActionAllowedTimestamp)).ToInt64() != 0x58 ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.LastCombatActivityTimestamp)).ToInt64() != OffsetControllerCombatTimestamp ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.AttackerLocked)).ToInt64() != 0x0c ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.WasVictimLocked)).ToInt64() != 0x24 ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.Time)).ToInt64() != 0x48 ||
                Marshal.OffsetOf(typeof(PairedActionComponent), nameof(PairedActionComponent.Data)).ToInt64() != 0x00 ||
                Marshal.OffsetOf(typeof(PairedActionComponent), nameof(PairedActionComponent.InstanceData)).ToInt64() != 0x08 ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.FailedLockVictim)).ToInt64() != 0x10 ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.ShouldLockVictim)).ToInt64() != 0x18 ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.VictimLocked)).ToInt64() != 0x1c ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.Attacker)).ToInt64() != 0x28 ||
                Marshal.OffsetOf(typeof(PairedActionInstanceData), nameof(PairedActionInstanceData.Victim)).ToInt64() != 0x38)
                throw new InvalidOperationException("Coordinator/controller/container/paired-action component layout differs from the verified build.");
            // HealthComponent is a boxed wrapper in the generated interop, so its
            // field offsets come from the native field table (offsets there include the 16-byte object header).
            IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
            IntPtr amountField = healthClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount");
            if (amountField == IntPtr.Zero || (long)IL2CPP.il2cpp_field_get_offset(amountField) - 2 * IntPtr.Size != OffsetHealthAmount)
                throw new InvalidOperationException("Health component layout differs from the verified build.");

            var field = typeof(AiCoordinatorSystem).GetField(CreateMethodField, BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null || field.FieldType != typeof(IntPtr))
                throw new InvalidOperationException("CreateAiCoordinator native method field is missing.");
            _createMethod = (IntPtr)field.GetValue(null);
            if (_createMethod == IntPtr.Zero) throw new InvalidOperationException("CreateAiCoordinator native method unavailable.");

            _healthIndex = -1; // resolved per game in PrepareGame, once the simulation's component table exists
            if (!WarrickCoordinatorLookup.Ready) throw new InvalidOperationException("Coordinator lookup is not initialized.");

            foreach (string method in new[] { nameof(GuardUpdateKeepers), nameof(HandlePhaseTwoWake),
                nameof(WakePair), nameof(WakeOne), nameof(SetActive), nameof(IsKeeperDisabled), nameof(ReportDiagnostics),
                nameof(DescribeKeeper), nameof(FindKeeperController), nameof(EnsureBlinkPatched), nameof(ReadBlinkShape),
                nameof(UpdateActiveGrabLock), nameof(TryMeasureTargetGeometry), nameof(TryGreatSwordGrab), nameof(TickSoloKeeper), nameof(ReportMove),
                nameof(ActionGuid), nameof(HasActionComponent), nameof(ComponentPointer), nameof(AcceptsAction),
                nameof(PrepareKeeperPairs), nameof(KeeperDriver), nameof(CanPlayVictim), nameof(ReadyForCoordinator), nameof(TryReadKeeperPair), nameof(ActionRequest),
                nameof(AllowRelay), nameof(CanPlaceRelay), nameof(UpdateBlink), nameof(TryBlinkLanding), nameof(TryGroundedPoint),
                nameof(TryReadBossRoomCouncil), nameof(TryReadPresentCouncil), nameof(CollectActiveFightingKeepers),
                nameof(CollectKeepersMatchingStandby), nameof(HasOtherLivingCouncilMember), nameof(HandleBeforeRuleUpdate), nameof(TryFormCouncil) })
                RuntimeHelpers.PrepareMethod(typeof(FourthKeepersRuntime)
                    .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static).MethodHandle);

            var owner = new PatchOwner(OwnerId);
            _ownsBossRoomEncounter = false;
            try
            {
                if (!BossRoomEncounterRuntime.Installed)
                {
                    BossRoomEncounterRuntime.Install(owner);
                    _ownsBossRoomEncounter = true;
                }
                TrialRepairLog.Patch(owner, typeof(AiCoordinatorSystem), "UpdateKeepers",
                    new[] { typeof(Frame), typeof(AiCoordinatorComponent).MakePointerType() },
                    typeof(FourthKeepersRuntime), prefix: nameof(BeforeUpdateKeepers), postfix: nameof(AfterUpdateKeepers));

                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonBossRushPlaylistRuleDirector), "UpdateActiveRun",
                    new[] { typeof(Frame) }, typeof(FourthKeepersRuntime), prefix: nameof(BeforeRuleUpdate));
                _harmony = owner;
                _routeActive = false;
                _enabled = true;
                TrialRepairLog.Write("[fourth-keepers] installed UpdateKeepers and BossRush rule hooks (ownsBossRoom=" +
                    _ownsBossRoomEncounter + "); chunk=" +
                    FourthKeepersPolicy.BossChunkGuid + "; nugget=" + FourthKeepersPolicy.BossRoomNuggetGuid +
                    "; keepers NPC gs=" + _greatSwordNpcGuid + " ss=" + _swordShieldNpcGuid);
            }
            catch
            {
                _enabled = false;
                if (_ownsBossRoomEncounter)
                {
                    BossRoomEncounterRuntime.StopWithoutNativeReads();
                    _ownsBossRoomEncounter = false;
                }
                owner.UnpatchSelf();
                throw;
            }
        }

        private static long NpcGuidOf(EnemyRestorationProfile[] profiles, string key)
        {
            foreach (var profile in profiles)
                if (profile != null && string.Equals(profile.Key, key, StringComparison.Ordinal)) return profile.NpcGuid;
            throw new InvalidOperationException("Restored enemy profile is missing: " + key);
        }

        internal static void ResetGame()
        {
            _routeActive = false;
            BeginViewSession();
            KeepersBossConfigRepair.ResetSimulationCache();
            Volatile.Write(ref _faults, 0);
            _councilLogs = 0; _guardLogs = 0; _errorLogs = 0; _diagLogs = 0;
            _lastObservedPhase = 0;
            _lastDiagTimeRaw = 0;
            ResetGrabState();
            _ss2Action = _gsAction = 0;
            _grabFaults = _grabLogs = _moveLogs = _grabWaitLogs = _blinkLogs = 0;
        }

        // InitializeContentSystem.OnInit (fresh Frame, before the first frame of the game).
        // Returns whether THIS game runs the two-combat-floor route. Any failure keeps the
        // classic one-floor route; the fourth trial itself stays available.
        internal static bool PrepareGame(Frame f)
        {
            ResetGame();
            BossRoomEncounterRuntime.ResetGame();
            if (!_enabled || f == null) return false;
            try
            {
                bool? offline = null;
                try { var game = f.Game; if (game != null) offline = game.IsOffline; }
                catch (Exception) { }
                bool restored = Nrfw.ExcavationModeGate.Check(TrialRepairLog.Write) && ThirdTrialRuntime.IsStorageReady(f);
                if (!FourthKeepersPolicy.UseKeepersRoute(true, offline, restored))
                {
                    TrialRepairLog.Write("[fourth-keepers] route=classic (Broken Vow only) for this game: offline=" +
                        (offline.HasValue ? offline.Value.ToString() : "?") + "; restoredEnemies=" + restored +
                        "; the Keepers floor runs in offline games only");
                    return false;
                }
                int healthIndex = ComponentTypeId.GetComponentIndex("HealthComponent");
                if (healthIndex <= 0) throw new InvalidOperationException("HealthComponent index unavailable.");
                Volatile.Write(ref _healthIndex, healthIndex);
                // The configured indices must exist before accepting the two-phase encounter.
                Volatile.Write(ref _pawnIndex, ComponentTypeId.GetComponentIndex("PawnComponent"));
                Volatile.Write(ref _controllerIndex, ComponentTypeId.GetComponentIndex("AiControllerComponent"));
                Volatile.Write(ref _actionIndex, ComponentTypeId.GetComponentIndex("ActionComponent"));
                Volatile.Write(ref _damageIndex, ComponentTypeId.GetComponentIndex("DamageResolverComponent"));
                Volatile.Write(ref _pairedActionIndex, ComponentTypeId.GetComponentIndex("PairedActionComponent"));
                if (_controllerIndex <= 0 || _actionIndex <= 0 || _pairedActionIndex <= 0 || _pawnIndex <= 0)
                    throw new InvalidOperationException("Keeper action or controller components unavailable.");
                RequireStatic<InfiniteDungeonFloorData>(f, FourthKeepersPolicy.BossFloorGuid);
                foreach (long nugget in FourthKeepersPolicy.EntryNuggetGuids) RequireStatic<NuggetData>(f, nugget);
                foreach (long action in FourthKeepersPolicy.RequiredActionGuids) RequireStatic<AssetObject>(f, action);
                if (!EnemyRestorationRuntime.TryGetRegisteredNpc(f, FourthKeepersPolicy.GreatSwordProfileKey, out var greatSword) ||
                    !EnemyRestorationRuntime.TryGetRegisteredNpc(f, FourthKeepersPolicy.SwordShieldProfileKey, out var swordShield) ||
                    greatSword.Id.Value != _greatSwordNpcGuid || swordShield.Id.Value != _swordShieldNpcGuid)
                    throw new InvalidOperationException("Restored keeper NPC assets are not ready in this Frame.");
                PrepareKeeperPairs(f);
                EnsureCoordinatorAsset(f);
                BossRoomEncounterRuntime.PrepareGame(f, new[] { FourthKeepersPolicy.KeepersBossRoomSpec });
                EnsureBlinkPatched(f);
                _routeActive = true;
                TrialRepairLog.Write("[fourth-keepers] route=keepers for this game: floor 1 Keepers council boss room (chunk " +
                    FourthKeepersPolicy.BossChunkGuid + ", nugget " + FourthKeepersPolicy.BossRoomNuggetGuid +
                    "), floor 2 Broken Vow; coordinator=" + FourthKeepersPolicy.CoordinatorGuid);
                return true;
            }
            catch (Exception error)
            {
                _routeActive = false;
                BossRoomEncounterRuntime.ResetGame();
                TrialRepairLog.Write("[fourth-keepers] route=classic (Broken Vow only) for this game; Keepers floor unavailable: " + error);
                return false;
            }
        }

        private static void RequireStatic<T>(Frame f, long guid) where T : AssetObject
        {
            if (f.FindAsset<AssetObject>(new AssetGuid { Value = guid })?.TryCast<T>() == null)
                throw new InvalidOperationException("Missing Keepers dependency " + typeof(T).Name + ":" + guid);
        }

        private static void EnsureCoordinatorAsset(Frame f)
        {
            var guid = new AssetGuid { Value = FourthKeepersPolicy.CoordinatorGuid };
            var existing = f.DynamicAssetDB.FindAsset(guid);
            if (existing != null)
            {
                // Do not adopt an asset registered by another expansion.
                if (!CreatedAssets.Exists(asset => asset.Pointer == existing.Pointer) ||
                    !MatchesCoordinator(existing.TryCast<KeepersBossAiCoordinatorData>()))
                    throw new InvalidOperationException("Keepers coordinator GUID collision.");
                return;
            }
            // The native constructor supplies the tuning defaults (arena radius 15, dash
            // cooldown 5..8, dash distance 8, grab offset 5, release window 3..4).
            var data = new KeepersBossAiCoordinatorData { Path = FourthKeepersPolicy.CoordinatorPath };
            data.KeeperSwordShield1 = new PureRefNpcInstanceData { Id = new PureId(FourthKeepersPolicy.SwordShield1PureId) };
            data.KeeperSwordShield2 = new PureRefNpcInstanceData { Id = new PureId(FourthKeepersPolicy.SwordShield2PureId) };
            data.KeeperGreatSword = new PureRefNpcInstanceData { Id = new PureId(FourthKeepersPolicy.GreatSwordPureId) };
            data.ArenaCenter = new FPVector3
            {
                X = FP.FromRaw(FourthKeepersPolicy.ArenaCenterXRaw),
                Y = FP.FromRaw(FourthKeepersPolicy.ArenaCenterYRaw),
                Z = FP.FromRaw(FourthKeepersPolicy.ArenaCenterZRaw)
            };
            data.KeepersBlink = new AssetRefActionData { Id = new AssetGuid { Value = FourthKeepersPolicy.KeepersBlinkGuid } };
            data.GreatSwordDash = new AssetRefActionData { Id = new AssetGuid { Value = FourthKeepersPolicy.GreatSwordDashGuid } };
            data.SwordShieldDash = new AssetRefActionData { Id = new AssetGuid { Value = FourthKeepersPolicy.SwordShieldDashGuid } };
            data.SwordShieldGrab = new AssetRefPairedActionData { Id = new AssetGuid { Value = FourthKeepersPolicy.SwordShieldGrabGuid } };
            data.ArenaRadius = FP.FromRaw(FourthKeepersPolicy.ArenaRadiusRaw);
            data.SwordShieldGrabOffsetZ = FP.FromRaw(FourthKeepersPolicy.RelayOffsetRaw);
            data.GreatSwordGrabReleaseWindow = new FPVector2(FP.FromRaw(FourthKeepersPolicy.ReleaseWindowMinRaw),
                FP.FromRaw(FourthKeepersPolicy.ReleaseWindowMaxRaw));
            if (!MatchesCoordinator(data)) throw new InvalidOperationException("Prepared Keepers coordinator mismatch.");
            // This asset type has never been a dynamic asset in the shipped game. Prove that it
            // survives the game's asset serializer BEFORE it enters the Frame.
            var serializer = f.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer,
                IAssetSerializerExtensions.AssetToByteArray(serializer, data));
            if (copies?.Length != 1 || copies[0]?.Pointer == data.Pointer ||
                !MatchesCoordinator(copies[0]?.TryCast<KeepersBossAiCoordinatorData>()))
                throw new InvalidOperationException("Keepers coordinator does not survive the asset serializer.");
            CreatedAssets.Add(data);
            f.AddAsset(data, guid);
            if (!MatchesCoordinator(f.DynamicAssetDB.FindAsset(guid)?.TryCast<KeepersBossAiCoordinatorData>()))
                throw new InvalidOperationException("Keepers coordinator readback failed.");
        }

        private static bool MatchesCoordinator(KeepersBossAiCoordinatorData data)
        {
            if (data == null) return false;
            var center = data.ArenaCenter;
            return (long)data.KeeperSwordShield1.Id == FourthKeepersPolicy.SwordShield1PureId &&
                (long)data.KeeperSwordShield2.Id == FourthKeepersPolicy.SwordShield2PureId &&
                (long)data.KeeperGreatSword.Id == FourthKeepersPolicy.GreatSwordPureId &&
                center.X.RawValue == FourthKeepersPolicy.ArenaCenterXRaw &&
                center.Y.RawValue == FourthKeepersPolicy.ArenaCenterYRaw &&
                center.Z.RawValue == FourthKeepersPolicy.ArenaCenterZRaw &&
                data.ArenaRadius.RawValue == FourthKeepersPolicy.ArenaRadiusRaw &&
                data.KeepersBlink.Id.Value == FourthKeepersPolicy.KeepersBlinkGuid &&
                data.GreatSwordDash.Id.Value == FourthKeepersPolicy.GreatSwordDashGuid &&
                data.SwordShieldDash.Id.Value == FourthKeepersPolicy.SwordShieldDashGuid &&
                data.SwordShieldGrab.Id.Value == FourthKeepersPolicy.SwordShieldGrabGuid &&
                data.SwordShieldGrabOffsetZ.RawValue == FourthKeepersPolicy.RelayOffsetRaw &&
                data.GreatSwordGrabReleaseWindow.X.RawValue == FourthKeepersPolicy.ReleaseWindowMinRaw &&
                data.GreatSwordGrabReleaseWindow.Y.RawValue == FourthKeepersPolicy.ReleaseWindowMaxRaw;
        }

        // BossRush rule update of an active run: form the council once the player crosses the fog gate
        // (BossBattleState.Pending) and all three keepers are alive in this Frame.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeRuleUpdate(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0) =>
            HandleBeforeRuleUpdate(__instance, __0);

        private static void HandleBeforeRuleUpdate(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0)
        {
            if (!_enabled || !_routeActive || __0 == null || __instance == null) return;
            long spawnerRaw = BossRoomEncounterRuntime.ActiveSpawnerHint;
            try
            {
                if (!__instance.IsDirectorActive(__0) ||
                    InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value != FourthTrialPolicy.PrivatePlaylistGuid) return;
                bool battleFound = BossBattleAPI.TryGetBossBattle(__0, FourthKeepersPolicy.BossRoomZoneGuid, out var director);
                int battleState = battleFound && director != null ? (int)director.GetBattleState(__0) : -1;
                if (!FourthKeepersPolicy.ShouldFormCouncilInBossRoom(battleFound, battleState))
                {
                    if (_soloKeeperRaw != 0 && __0.IsVerified) ResetGrabState();
                    return;
                }
                if (_soloKeeperRaw != 0 && __0.IsVerified && TickSoloKeeper(__0)) return;

                if (spawnerRaw == 0)
                {
                    BossRoomEncounterRuntime.ReportUnreplacedIfNeeded(__0, FourthKeepersPolicy.KeepersBossRoomSpec, false);
                    return;
                }

                var spawner = new EntityRef { Raw = unchecked((ulong)spawnerRaw) };
                if (Volatile.Read(ref _faults) >= MaxFaultsPerGame)
                {
                    if (TryReadBossRoomCouncil(__0, spawner, out _, out EntityRef s2, out EntityRef s3) &&
                        ((!HasCoordinator(__0, s2) && IsKeeperDisabled(__0, s2)) ||
                         (!HasCoordinator(__0, s3) && IsKeeperDisabled(__0, s3))))
                    {
                        WakePair(__0, s2, s3);
                    }
                    return;
                }

                TryFormCouncil(__0, spawner);
            }
            catch (Exception error)
            {
                if (__0.IsVerified) Interlocked.Increment(ref _faults);
                Report(ref _errorLogs, __0, "ERROR council formation; no coordinator this tick: " + error);
                if (spawnerRaw != 0)
                {
                    var spawner = new EntityRef { Raw = unchecked((ulong)spawnerRaw) };
                    if (TryReadBossRoomCouncil(__0, spawner, out _, out EntityRef s2, out EntityRef s3) &&
                        !HasCoordinator(__0, s2) && !HasCoordinator(__0, s3))
                    {
                        WakePair(__0, s2, s3);
                    }
                }
            }
        }

        // All three keepers present, alive and not yet coordinated: create the native coordinator.
        private static void TryFormCouncil(Frame frame, EntityRef spawner)
        {
            if (!TryReadBossRoomCouncil(frame, spawner, out EntityRef first, out EntityRef second, out EntityRef third)) return;
            if (first.Raw == second.Raw || first.Raw == third.Raw || second.Raw == third.Raw) return;
            if (!IsAlive(frame, first) || !IsAlive(frame, second) || !IsAlive(frame, third)) return;
            if (!AiUtils.IsAiControlled(frame, first) || !AiUtils.IsAiControlled(frame, second) || !AiUtils.IsAiControlled(frame, third)) return;
            if (HasCoordinator(frame, first) || HasCoordinator(frame, second) || HasCoordinator(frame, third)) return;
            EntityRef coordinator = CreateCoordinator(frame, first, second, third);
            if (coordinator.Raw == 0)
            {
                if (frame.IsVerified) Interlocked.Increment(ref _faults);
                WakePair(frame, second, third);
            }
            Report(ref _councilLogs, frame, (coordinator.Raw != 0 ? "COUNCIL FORMED" : "COUNCIL NOT FORMED (native create returned no entity)") +
                " ss1=" + first.Raw + " ss2=" + second.Raw + " gs=" + third.Raw + " coordinator=" + coordinator.Raw);
        }

        private static bool TryReadBossRoomCouncil(Frame frame, EntityRef spawner,
            out EntityRef first, out EntityRef second, out EntityRef third)
        {
            first = default; second = default; third = default;
            if (!BossRoomEncounterRuntime.TryReadReplacementGroup(frame, spawner, FourthKeepersPolicy.KeepersBossRoomSpec, out var members) ||
                members == null || members.Length < 3)
                return false;
            first = members[0];
            second = members[1];
            third = members[2];
            return true;
        }

        private static unsafe bool IsKeeperDisabled(Frame frame, EntityRef keeper)
        {
            if (!Exists(frame, keeper)) return false;
            byte* controller = FindKeeperController(frame, keeper);
            return controller != null && *(int*)(controller + OffsetControllerIsDisabled) != 0;
        }

        private static unsafe bool HasCoordinator(Frame frame, EntityRef agent) =>
            WarrickCoordinatorLookup.TryGetComponent(frame, agent, out AiCoordinatorComponent* _);

        private static unsafe EntityRef CreateCoordinator(Frame frame, EntityRef first, EntityRef second, EntityRef third)
        {
            EntityRef* agents = stackalloc EntityRef[3];
            agents[0] = first; agents[1] = second; agents[2] = third;
            var settings = new NativeCoordinatorSettings
            {
                BossBattle = FourthKeepersPolicy.BossBattleTypeKeepers, SpecialType = 0, Data = FourthKeepersPolicy.CoordinatorGuid
            };
            var span = new NativeEntitySpan { Pointer = agents, Length = 3 };
            int zoneGuid = FourthKeepersPolicy.CoordinatorZoneGuid;
            EntityRef owner = default;
            void** args = stackalloc void*[5];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = &settings;
            args[2] = &span;
            args[3] = &zoneGuid;
            args[4] = &owner;
            IntPtr exception = IntPtr.Zero;
            IntPtr boxed = IL2CPP.il2cpp_runtime_invoke(_createMethod, IntPtr.Zero, args, ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);
            if (boxed == IntPtr.Zero) return default;
            IntPtr value = IL2CPP.il2cpp_object_unbox(boxed);
            return value == IntPtr.Zero ? default : *(EntityRef*)value;
        }

        private static void DestroyCoordinator(Frame frame, EntityRef owner)
        {
            if (owner.Raw != 0 && EntityRefExtensions.ExistsAndNotPendingDestruction(owner, frame))
                EntityRefExtensions.Destroy(owner, frame);
        }

        private static bool Exists(Frame frame, EntityRef entity) =>
            entity.Raw != 0 && EntityRefExtensions.ExistsAndNotPendingDestruction(entity, frame);

        // Mirrors the native helper used by the coordinator and by the floor clear condition.
        private static unsafe bool IsAlive(Frame frame, EntityRef entity)
        {
            int healthIndex = Volatile.Read(ref _healthIndex);
            if (healthIndex <= 0 || !Exists(frame, entity) || !frame.Has(entity, healthIndex)) return false;
            byte* health = (byte*)frame.GetPointer(entity, healthIndex);
            return health != null && HealthIsAlive(health);
        }

        private static unsafe bool HealthIsAlive(byte* health) =>
            *(uint*)(health + OffsetHealthFlag) > 0 || *(long*)(health + OffsetHealthAmount) > 0;

        private static void SetActive(Frame frame, EntityRef keeper, bool active) =>
            BossBattleDirector.SetAvailableForFightStateOnEnemy(frame, keeper, active);

        private static unsafe void ReportDiagnostics(Frame frame, AiCoordinatorComponent* coordinator, EntityRef owner,
            int phase, EntityRef* agents)
        {
            try
            {
                if (!frame.IsVerified) return;
                bool enteredPhaseTwo = FourthKeepersPolicy.EnteredPhaseTwo(_lastObservedPhase, phase);
                _lastObservedPhase = phase;
                if (enteredPhaseTwo)
                    Report(ref _guardLogs, frame, $"PHASE 2: pair {agents[1].Raw}/{agents[2].Raw} active; coordinator={owner.Raw}");

                if (phase == 2)
                {
                    ReportMove(frame, agents[1], "ss2", ref _ss2Action);
                    ReportMove(frame, agents[2], "gs", ref _gsAction);
                }
                if (_diagLogs >= MaxDiagLogs) return;
                long nowRaw = frame.TimeSinceStart.RawValue;
                if (!FourthKeepersPolicy.IsDiagnosticDue(nowRaw, _lastDiagTimeRaw)) return;
                _lastDiagTimeRaw = nowRaw;
                _diagLogs++;
                TrialRepairLog.Write(FormattableString.Invariant(
                    $"[fourth-keepers] DIAG t={nowRaw / (double)FourthKeepersPolicy.SimulationSecondRaw:0.0} phase={phase} InactiveTime={coordinator->InactiveTime} ZoneGuid={coordinator->ZoneGuid}; ss1={DescribeKeeper(frame, agents[0])}; ss2={DescribeKeeper(frame, agents[1])} action={ActionGuid(frame, agents[1])}; gs={DescribeKeeper(frame, agents[2])} action={ActionGuid(frame, agents[2])}; frame={frame.Number}"));
            }
            catch (Exception) { }
        }

        private static unsafe string DescribeKeeper(Frame frame, EntityRef keeper)
        {
            string alive = "?", amount = "?", ignoreDamage = "?";
            string combatTimestamp = "?", xyz = "?", distance = "?";
            bool exists = false;
            try
            {
                exists = Exists(frame, keeper);
                if (!exists) alive = "false";
            }
            catch (Exception) { }
            if (exists)
            {
                try
                {
                    int healthIndex = Volatile.Read(ref _healthIndex);
                    if (healthIndex > 0 && frame.Has(keeper, healthIndex))
                    {
                        byte* health = (byte*)frame.GetPointer(keeper, healthIndex);
                        if (health != null)
                        {
                            alive = HealthIsAlive(health) ? "true" : "false";
                            amount = (*(long*)(health + OffsetHealthAmount)).ToString(CultureInfo.InvariantCulture);
                        }
                    }
                }
                catch (Exception) { }
                try
                {
                    var damage = (DamageResolverComponent*)ComponentPointer(frame, keeper, Volatile.Read(ref _damageIndex));
                    if (damage != null) ignoreDamage = (bool)damage->IgnoreDamage ? "true" : "false";
                }
                catch (Exception) { }

                try
                {
                    byte* controller = FindKeeperController(frame, keeper);
                    if (controller != null)
                        combatTimestamp = (*(long*)(controller + OffsetControllerCombatTimestamp) / (double)FourthKeepersPolicy.SimulationSecondRaw)
                            .ToString("0.0", CultureInfo.InvariantCulture);
                }
                catch (Exception) { }
                try
                {
                    if (frame.TryGet<TransformComponent>(keeper, out var transform))
                    {
                        const double scale = FourthKeepersPolicy.SimulationSecondRaw;
                        var position = transform.Position;
                        double x = position.X.RawValue / scale, y = position.Y.RawValue / scale, z = position.Z.RawValue / scale;
                        double dx = x - FourthKeepersPolicy.ArenaCenterXRaw / scale, dz = z - FourthKeepersPolicy.ArenaCenterZRaw / scale;
                        xyz = FormattableString.Invariant($"({x:0.0},{y:0.00},{z:0.0})");
                        distance = System.Math.Sqrt(dx * dx + dz * dz).ToString("0.0", CultureInfo.InvariantCulture);
                    }
                }
                catch (Exception) { }
            }
            return $"{keeper.Raw}[alive={alive} m_amount={amount} IgnoreDamage={ignoreDamage} combatTimestamp={combatTimestamp} xyz={xyz} distance={distance}]";
        }

        // Diagnostics only: verified frames, bounded per kind, never read by a decision.
        private static void Report(ref int counter, Frame frame, string text)
        {
            try
            {
                if (frame == null || !frame.IsVerified || Volatile.Read(ref counter) >= MaxLogs) return;
                if (Interlocked.Increment(ref counter) > MaxLogs) return;
                TrialRepairLog.Write("[fourth-keepers] " + text + "; frame=" + frame.Number);
            }
            catch (Exception) { }
        }

        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            _routeActive = false;
            ResetGrabState();
            if (_ownsBossRoomEncounter)
            {
                BossRoomEncounterRuntime.StopWithoutNativeReads();
                _ownsBossRoomEncounter = false;
            }
            KeepersBossConfigRepair.StopWithoutNativeReads();
        }
    }
}
