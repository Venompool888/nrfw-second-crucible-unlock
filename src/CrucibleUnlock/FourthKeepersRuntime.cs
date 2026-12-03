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
    // Spawning intercepts NpcSpawnerData.TrySpawnEntityForSpawner for darakBossFight's NPC spawner
    // (NpcGuid 92273670), spawning ss1 into MainNpc and ss2 + gs into MinionsList so native
    // BossBattleDirector tracks all three until defeated, keeps the fog gate and boss music up,
    // and positions them in formation inside the circular boss room.
    // The coordinator (BossBattleType 110) is created by native CreateAiCoordinator once the player
    // crosses the fog gate (BossBattleState.Pending) and all three keepers stand alive in the Frame,
    // and is destroyed when nobody is left or phase 2 pair breaks, so the floor clears cleanly.
    //
    // Spawn and council guards prove entity state from the current Frame. Only the offline
    // phase-two grab keeps its entry/cooldown clocks and failure count between ticks. The boss
    // spawner hint kept between callbacks says where to look and is re-proved from the Frame on
    // every use. The Keepers route runs in offline games only.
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
        // NpcContainer (24 bytes): EntityInstanceRef at +8.
        private const int ExpectedNpcContainerSize = 0x18, ExpectedNpcContainerEntityOffset = 8;
        // QListInternal header: Count @0, Capacity @4, Stride @8, Items @0xC.
        private const int OffsetQListStride = 8, OffsetQListItems = 12;
        // AiControllerComponent.LastCombatActivityTimestamp (FP). The native per-tick pass of a
        // zone-less coordinator heals every agent while any agent's non-zero timestamp is old.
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
        // Process scope: hooks installed.
        private static volatile bool _enabled;
        // Game scope: written only by PrepareGame (InitializeContentSystem.OnInit).
        private static volatile bool _routeActive;
        private static IntPtr _createMethod;
        private static int _offsetNpcSpawnerNpcGuid = -1, _offsetNpcSpawnerState = -1,
            _offsetNpcSpawnerMainNpcEntity = -1, _offsetNpcSpawnerMinionsList = -1, _offsetNpcSpawnerSpawningTime = -1;
        private static int _healthIndex = -1, _pawnIndex = -1, _controllerIndex = -1,
            _npcSpawnerIndex = -1, _transformIndex = -1;
        // Components are read only through ComponentTypeId index + Frame.GetPointer. Managed generic
        // instantiations over native component structs (TryGet<T>, EntityRefExtensions.Get<T>) are not
        // proven in play and a crash in the runtime cannot be caught (2026-12-03 playtest). Only types the
        // interop projects as real structs (ExplicitLayout: AiCoordinator, AiController, Action,
        // DamageResolver, Pawn, Transform) may be dereferenced as T*; Character/Health/spawner components
        // are Il2CppSystem.ValueType wrapper classes and are read as raw bytes or not at all.
        private static int _actionIndex = -1, _damageIndex = -1;
        private static long _greatSwordNpcGuid, _swordShieldNpcGuid;
        // GC root for the coordinator assets this process created.
        private static readonly List<KeepersBossAiCoordinatorData> CreatedAssets = new List<KeepersBossAiCoordinatorData>();
        // Hint only: raw NpcSpawner entity hosting the trio in darakBossFight, re-proved from Frame every use.
        private static long _bossSpawnerHint;
        // Game scope fault counter (reset by PrepareGame). Stops further coordinator attempts.
        private static int _faults;
        private static int _spawnLogs, _councilLogs, _guardLogs, _errorLogs, _diagLogs, _hudLogs;
        private static int _lastObservedPhase;
        private static long _lastDiagTimeRaw;

        internal static bool Installed => _enabled;
        internal static bool RouteActive => _enabled && _routeActive;

        internal static unsafe void Install()
        {
            if (_harmony != null) throw new InvalidOperationException("Fourth-trial Keepers hooks are already installed.");
            var profiles = EnemyRestorationRuntime.Catalog?.Profiles
                ?? throw new InvalidOperationException("Restored enemy catalog is not loaded.");
            _greatSwordNpcGuid = NpcGuidOf(profiles, FourthKeepersPolicy.GreatSwordProfileKey);
            _swordShieldNpcGuid = NpcGuidOf(profiles, FourthKeepersPolicy.SwordShieldProfileKey);

            if (sizeof(EntityRef) != 8 || sizeof(AiCoordinatorComponent) != 0x58 || AiCoordinatorComponent.SIZE != 0x58 ||
                sizeof(NpcContainer) != ExpectedNpcContainerSize || NpcContainer.SIZE != ExpectedNpcContainerSize ||
                Marshal.OffsetOf<NpcContainer>(nameof(NpcContainer.EntityInstanceRef)).ToInt64() != ExpectedNpcContainerEntityOffset ||
                sizeof(TransformComponent) <= 0 ||
                sizeof(NativeCoordinatorSettings) != 16 || sizeof(NativeEntitySpan) != 16 ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.BossBattle)).ToInt64() != OffsetBossBattle ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.Phase)).ToInt64() != OffsetPhase ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.StaticData)).ToInt64() != OffsetStaticData ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.Owner)).ToInt64() != OffsetOwner ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.LastCombatActivityTimestamp)).ToInt64() != OffsetControllerCombatTimestamp)
                throw new InvalidOperationException("Coordinator/controller/container component layout differs from the verified build.");
            // HealthComponent and NpcSpawnerComponent are boxed wrappers in the generated interop, so their
            // field offsets come from the native field table (offsets there include the 16-byte object header).
            IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
            IntPtr amountField = healthClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount");
            if (amountField == IntPtr.Zero || (long)IL2CPP.il2cpp_field_get_offset(amountField) - 2 * IntPtr.Size != OffsetHealthAmount)
                throw new InvalidOperationException("Health component layout differs from the verified build.");

            IntPtr spawnerClass = Il2CppClassPointerStore<NpcSpawnerComponent>.NativeClassPtr;
            _offsetNpcSpawnerNpcGuid = ResolveNativeFieldOffset(spawnerClass, "NpcGuid");
            _offsetNpcSpawnerState = ResolveNativeFieldOffset(spawnerClass, "State");
            _offsetNpcSpawnerMainNpcEntity = ResolveNativeFieldOffset(spawnerClass, "MainNpc") + ExpectedNpcContainerEntityOffset;
            _offsetNpcSpawnerMinionsList = ResolveNativeFieldOffset(spawnerClass, "MinionsList");
            _offsetNpcSpawnerSpawningTime = ResolveNativeFieldOffset(spawnerClass, "SpawningTime");

            var field = typeof(AiCoordinatorSystem).GetField(CreateMethodField, BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null || field.FieldType != typeof(IntPtr))
                throw new InvalidOperationException("CreateAiCoordinator native method field is missing.");
            _createMethod = (IntPtr)field.GetValue(null);
            if (_createMethod == IntPtr.Zero) throw new InvalidOperationException("CreateAiCoordinator native method unavailable.");

            _healthIndex = -1; // resolved per game in PrepareGame, once the simulation's component table exists
            _npcSpawnerIndex = -1;
            _transformIndex = -1;
            if (!WarrickCoordinatorLookup.Ready) throw new InvalidOperationException("Coordinator lookup is not initialized.");

            foreach (string method in new[] { nameof(GuardUpdateKeepers), nameof(HandlePhaseTwoWake),
                nameof(WakePair), nameof(WakeOne), nameof(SetActive), nameof(ReportDiagnostics),
                nameof(DescribeKeeper), nameof(FindKeeperController), nameof(EnsureBlinkPatched), nameof(ReadBlinkShape),
                nameof(TryGreatSwordGrab), nameof(ReportMove), nameof(ActionGuid), nameof(HasActionComponent), nameof(ComponentPointer),
                nameof(HandleBeforeTrySpawn), nameof(HandleAfterBossHud), nameof(PositionKeeper), nameof(TryReadBossRoomCouncil),
                nameof(HandleBeforeRuleUpdate) })
                RuntimeHelpers.PrepareMethod(typeof(FourthKeepersRuntime)
                    .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static).MethodHandle);

            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(NpcSpawnerData), "TrySpawnEntityForSpawner",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(NpcSpawnerData.SpawnFlags), typeof(EntityRef).MakeByRefType() },
                    typeof(FourthKeepersRuntime), prefix: nameof(BeforeTrySpawn), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(AiCoordinatorSystem), "UpdateKeepers",
                    new[] { typeof(Frame), typeof(AiCoordinatorComponent).MakePointerType() },
                    typeof(FourthKeepersRuntime), prefix: nameof(BeforeUpdateKeepers), postfix: nameof(AfterUpdateKeepers));

                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonBossRushPlaylistRuleDirector), "UpdateActiveRun",
                    new[] { typeof(Frame) }, typeof(FourthKeepersRuntime), prefix: nameof(BeforeRuleUpdate));
                TrialRepairLog.Patch(owner, typeof(BossStatsView), "UpdateHud",
                    new[] { typeof(Frame), typeof(float), typeof(EntityRef) },
                    typeof(FourthKeepersRuntime), postfix: nameof(AfterBossHud));
                _harmony = owner;
                _routeActive = false;
                _enabled = true;
                TrialRepairLog.Write("[fourth-keepers] installed boss-room TrySpawn, UpdateKeepers, BossRush rule and HUD suppression hooks; chunk=" +
                    FourthKeepersPolicy.BossChunkGuid + "; nugget=" + FourthKeepersPolicy.BossRoomNuggetGuid +
                    "; keepers NPC gs=" + _greatSwordNpcGuid + " ss=" + _swordShieldNpcGuid);
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        private static int ResolveNativeFieldOffset(IntPtr nativeClass, string fieldName)
        {
            IntPtr fieldPtr = nativeClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(nativeClass, fieldName);
            if (fieldPtr == IntPtr.Zero)
                throw new InvalidOperationException("Missing native field on NpcSpawnerComponent: " + fieldName);
            int offset = (int)((long)IL2CPP.il2cpp_field_get_offset(fieldPtr) - 2 * IntPtr.Size);
            if (offset < 0)
                throw new InvalidOperationException("Unexpected native field offset on NpcSpawnerComponent." + fieldName + ": " + offset);
            return offset;
        }

        private static long NpcGuidOf(EnemyRestorationProfile[] profiles, string key)
        {
            foreach (var profile in profiles)
                if (profile != null && string.Equals(profile.Key, key, StringComparison.Ordinal)) return profile.NpcGuid;
            throw new InvalidOperationException("Restored enemy profile is missing: " + key);
        }

        // InitializeContentSystem.OnInit (fresh Frame, before the first frame of the game).
        // Returns whether THIS game runs the two-combat-floor route. Any failure keeps the
        // classic one-floor route; the fourth trial itself stays available.
        internal static bool PrepareGame(Frame f)
        {
            _routeActive = false;
            Volatile.Write(ref _bossSpawnerHint, 0L);
            Volatile.Write(ref _faults, 0);
            _spawnLogs = 0; _councilLogs = 0; _guardLogs = 0; _errorLogs = 0; _diagLogs = 0; _hudLogs = 0;
            _lastObservedPhase = 0;
            _lastDiagTimeRaw = 0;
            _phaseTwoStart = _lastGrab = -1;
            _ss2Action = _gsAction = 0;
            _grabFaults = _grabLogs = _moveLogs = 0;
            if (!_enabled || f == null) return false;
            try
            {
                bool? offline = null;
                try { var game = f.Game; if (game != null) offline = game.IsOffline; }
                catch (Exception) { }
                bool restored = ThirdTrialRuntime.Enabled;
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
                int spawnerIndex = ComponentTypeId.GetComponentIndex("NpcSpawnerComponent");
                if (spawnerIndex <= 0) throw new InvalidOperationException("NpcSpawnerComponent index unavailable.");
                Volatile.Write(ref _npcSpawnerIndex, spawnerIndex);
                int transformIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
                if (transformIndex <= 0) throw new InvalidOperationException("TransformComponent index unavailable.");
                Volatile.Write(ref _transformIndex, transformIndex);
                // Optional (used only to reset a combat timestamp): missing indices just skip that step.
                Volatile.Write(ref _pawnIndex, ComponentTypeId.GetComponentIndex("PawnComponent"));
                Volatile.Write(ref _controllerIndex, ComponentTypeId.GetComponentIndex("AiControllerComponent"));
                Volatile.Write(ref _actionIndex, ComponentTypeId.GetComponentIndex("ActionComponent"));
                Volatile.Write(ref _damageIndex, ComponentTypeId.GetComponentIndex("DamageResolverComponent"));
                RequireStatic<InfiniteDungeonFloorData>(f, FourthKeepersPolicy.BossFloorGuid);
                foreach (long nugget in FourthKeepersPolicy.EntryNuggetGuids) RequireStatic<NuggetData>(f, nugget);
                foreach (long action in FourthKeepersPolicy.RequiredActionGuids) RequireStatic<AssetObject>(f, action);
                if (!ThirdTrialRuntime.TryGetNpc(f, FourthKeepersPolicy.GreatSwordProfileKey, out var greatSword) ||
                    !ThirdTrialRuntime.TryGetNpc(f, FourthKeepersPolicy.SwordShieldProfileKey, out var swordShield) ||
                    greatSword.Id.Value != _greatSwordNpcGuid || swordShield.Id.Value != _swordShieldNpcGuid)
                    throw new InvalidOperationException("Restored keeper NPC assets are not ready in this Frame.");
                EnsureCoordinatorAsset(f);
                try { EnsureBlinkPatched(f); }
                catch (Exception error)
                {
                    _grabFaults = 3;
                    TrialRepairLog.Write("[fourth-keepers] BLINK PATCH unavailable: " + error.Message);
                }
                _routeActive = true;
                TrialRepairLog.Write("[fourth-keepers] route=keepers for this game: floor 1 Keepers council boss room (chunk " +
                    FourthKeepersPolicy.BossChunkGuid + ", nugget " + FourthKeepersPolicy.BossRoomNuggetGuid +
                    "), floor 2 Broken Vow; coordinator=" + FourthKeepersPolicy.CoordinatorGuid);
                return true;
            }
            catch (Exception error)
            {
                _routeActive = false;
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
                // Equal content is ours, whatever object holds it.
                if (!MatchesCoordinator(existing.TryCast<KeepersBossAiCoordinatorData>()))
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
            data.GreatSwordGrabReleaseWindow = new FPVector2(FP.FromRaw(FourthKeepersPolicy.ReleaseWindowMinRaw),
                FP.FromRaw(FourthKeepersPolicy.ReleaseWindowMaxRaw));
            if (!MatchesCoordinator(data)) throw new InvalidOperationException("Prepared Keepers coordinator mismatch.");
            // This asset type has never been a dynamic asset in the shipped game. Prove that it
            // survives the game's asset serializer BEFORE it enters the Frame.
            if (!MatchesCoordinator(TrialFrameContent.RoundTrip(f, data)?.TryCast<KeepersBossAiCoordinatorData>()))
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
                data.GreatSwordGrabReleaseWindow.X.RawValue == FourthKeepersPolicy.ReleaseWindowMinRaw &&
                data.GreatSwordGrabReleaseWindow.Y.RawValue == FourthKeepersPolicy.ReleaseWindowMaxRaw;
        }

        // ---- native boss-room spawner: replace darakBossFight's spawner with the 3-keeper council ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeTrySpawn(NpcSpawnerData __instance, Frame __0, EntityRef __1,
            NpcSpawnerData.SpawnFlags __2, ref EntityRef __3, ref bool __result) =>
            HandleBeforeTrySpawn(__instance, __0, __1, __2, ref __3, ref __result);

        private static unsafe bool HandleBeforeTrySpawn(NpcSpawnerData spawnerData, Frame frame, EntityRef spawner,
            NpcSpawnerData.SpawnFlags flags, ref EntityRef spawnedEntity, ref bool result)
        {
            if (!_enabled || !_routeActive || spawnerData == null || frame == null || spawner.Raw == 0) return true;
            try
            {
                long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
                if (source != FourthTrialPolicy.PrivatePlaylistGuid) return true;
                int spawnerIndex = Volatile.Read(ref _npcSpawnerIndex);
                if (spawnerIndex <= 0 || !frame.Has(spawner, spawnerIndex)) return true;
                byte* spawnerPtr = (byte*)frame.GetPointer(spawner, spawnerIndex);
                if (spawnerPtr == null) return true;
                var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, spawner);
                long spawnerNpcGuid = instance != null ? instance.Guid : *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid);
                AssetRefNpcData gsNpc = default;
                bool ready = ThirdTrialRuntime.TryGetNpc(frame, FourthKeepersPolicy.SwordShieldProfileKey, out var ssNpc) &&
                    ThirdTrialRuntime.TryGetNpc(frame, FourthKeepersPolicy.GreatSwordProfileKey, out gsNpc);
                if (FourthKeepersPolicy.DecideBossRoomSpawn(true, source, spawnerNpcGuid, ready) == FourthKeeperSpawnDecision.Pass)
                {
                    if (spawnerNpcGuid == FourthKeepersPolicy.BossRoomSpawnerNpcGuid && !ready)
                        Report(ref _errorLogs, frame, "SPAWN boss-room keepers not ready; native boss kept at spawner=" + spawner.Raw);
                    else if (spawnerNpcGuid != 0 && spawnerNpcGuid != FourthKeepersPolicy.BossRoomSpawnerNpcGuid)
                        Report(ref _spawnLogs, frame, $"SPAWN pass spawner={spawner.Raw} instanceGuid={spawnerNpcGuid}");
                    return true;
                }

                if (instance != null && !NpcSpawnerData.DoesMeetSpawnConditions(frame, instance, flags)) return true;

                NpcSpawnerData.DestroyAllMinions(frame, spawner);
                *(EntityRef*)(spawnerPtr + _offsetNpcSpawnerMainNpcEntity) = default;
                *(int*)(spawnerPtr + _offsetNpcSpawnerState) = 1;
                *(long*)(spawnerPtr + _offsetNpcSpawnerSpawningTime) = 0;

                var difficulty = spawnerData.GetDifficulty(frame, spawner);
                EntityRef ss1 = SpawningAPI.SpawnEntity(frame, spawner, ssNpc, difficulty, false);
                EntityRef ss2 = SpawningAPI.SpawnEntity(frame, spawner, ssNpc, difficulty, true);
                EntityRef gs = SpawningAPI.SpawnEntity(frame, spawner, gsNpc, difficulty, true);
                if (ss1.Raw == 0 || ss2.Raw == 0 || gs.Raw == 0)
                {
                    NpcSpawnerData.DestroyAllSpawnedEntities(frame, spawner);
                    *(int*)(spawnerPtr + _offsetNpcSpawnerState) = 0;
                    Report(ref _errorLogs, frame, $"ERROR boss-room trio spawn incomplete ss1={ss1.Raw} ss2={ss2.Raw} gs={gs.Raw}; native fallback");
                    return true;
                }

                PositionKeeper(frame, ss1, FourthKeepersPolicy.SwordShield1XRaw, FourthKeepersPolicy.FormationYRaw,
                    FourthKeepersPolicy.SwordShield1ZRaw, FourthKeepersPolicy.BossRoomFacingRaw);
                PositionKeeper(frame, ss2, FourthKeepersPolicy.SwordShield2XRaw, FourthKeepersPolicy.FormationYRaw,
                    FourthKeepersPolicy.SwordShield2ZRaw, FourthKeepersPolicy.BossRoomFacingRaw);
                PositionKeeper(frame, gs, FourthKeepersPolicy.GreatSwordXRaw, FourthKeepersPolicy.FormationYRaw,
                    FourthKeepersPolicy.GreatSwordZRaw, FourthKeepersPolicy.BossRoomFacingRaw);

                foreach (var keeper in new[] { ss1, ss2, gs })
                {
                    try { frame.Signals.OnNpcSpawned(keeper); } catch (Exception) { }
                    try { frame.Events.NpcSpawned(keeper); } catch (Exception) { }
                    BossBattleDirector.SetAvailableForFightStateOnEnemy(frame, keeper, false);
                }

                *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid) = spawnerNpcGuid;
                Volatile.Write(ref _bossSpawnerHint, unchecked((long)spawner.Raw));
                Report(ref _spawnLogs, frame, $"SPAWNED BOSS ROOM COUNCIL spawner={spawner.Raw} npcGuid={spawnerNpcGuid} ss1={ss1.Raw} ss2={ss2.Raw} gs={gs.Raw}");
                spawnedEntity = ss1;
                result = true;
                return false;
            }
            catch (Exception error)
            {
                Report(ref _errorLogs, frame, "ERROR boss-room try-spawn; native spawn kept: " + error);
                return true;
            }
        }

        private static unsafe void PositionKeeper(Frame frame, EntityRef keeper, long xRaw, long yRaw, long zRaw, long facingRaw)
        {
            int transformIndex = Volatile.Read(ref _transformIndex);
            if (transformIndex <= 0 || !Exists(frame, keeper) || !frame.Has(keeper, transformIndex)) return;
            var desired = new FPVector3 { X = FP.FromRaw(xRaw), Y = FP.FromRaw(yRaw), Z = FP.FromRaw(zRaw) };
            FPVector3 snapped = desired;
            try { snapped = SpawningAPI.SnapPositionToGround(frame, desired); }
            catch (Exception) { }
            var transform = (TransformComponent*)frame.GetPointer(keeper, transformIndex);
            if (transform == null) return;
            transform->Position = snapped;
            transform->Rotation = FP.FromRaw(facingRaw);
        }

        // BossRush rule update of an active run: form the council once the player crosses the fog gate
        // (BossBattleState.Pending) and all three keepers are alive in this Frame.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeRuleUpdate(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0) =>
            HandleBeforeRuleUpdate(__instance, __0);

        private static void HandleBeforeRuleUpdate(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0)
        {
            if (!_enabled || !_routeActive || __0 == null || __instance == null) return;
            if (Volatile.Read(ref _faults) >= MaxFaultsPerGame) return;
            long spawnerRaw = Volatile.Read(ref _bossSpawnerHint);
            if (spawnerRaw == 0) return;
            try
            {
                if (!__instance.IsDirectorActive(__0) ||
                    InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value != FourthTrialPolicy.PrivatePlaylistGuid) return;
                bool battleFound = BossBattleAPI.TryGetBossBattle(__0, FourthKeepersPolicy.BossRoomZoneGuid, out var director);
                int battleState = battleFound && director != null ? (int)director.GetBattleState(__0) : -1;
                if (!FourthKeepersPolicy.ShouldFormCouncilInBossRoom(battleFound, battleState)) return;
                TryFormCouncil(__0, new EntityRef { Raw = unchecked((ulong)spawnerRaw) });
            }
            catch (Exception error)
            {
                Interlocked.Increment(ref _faults);
                Report(ref _errorLogs, __0, "ERROR council formation; no coordinator this tick: " + error);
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
            if (coordinator.Raw == 0) Interlocked.Increment(ref _faults);
            Report(ref _councilLogs, frame, (coordinator.Raw != 0 ? "COUNCIL FORMED" : "COUNCIL NOT FORMED (native create returned no entity)") +
                " ss1=" + first.Raw + " ss2=" + second.Raw + " gs=" + third.Raw + " coordinator=" + coordinator.Raw);
        }

        // Proves from the Frame that this entity is the live NpcSpawner holding Darak's slot
        // (NpcGuid 92273670) and reads [MainNpc, MinionsList[0], MinionsList[1]].
        private static unsafe bool TryReadBossRoomCouncil(Frame frame, EntityRef spawner,
            out EntityRef first, out EntityRef second, out EntityRef third)
        {
            first = default; second = default; third = default;
            int spawnerIndex = Volatile.Read(ref _npcSpawnerIndex);
            if (spawnerIndex <= 0 || !Exists(frame, spawner) || !frame.Has(spawner, spawnerIndex)) return false;
            byte* spawnerPtr = (byte*)frame.GetPointer(spawner, spawnerIndex);
            if (spawnerPtr == null) return false;
            var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, spawner);
            long spawnerNpcGuid = instance != null ? instance.Guid : *(long*)(spawnerPtr + _offsetNpcSpawnerNpcGuid);
            if (spawnerNpcGuid != FourthKeepersPolicy.BossRoomSpawnerNpcGuid)
                return false;
            first = *(EntityRef*)(spawnerPtr + _offsetNpcSpawnerMainNpcEntity);
            if (first.Raw == 0) return false;
            int listOffset = *(int*)(spawnerPtr + _offsetNpcSpawnerMinionsList);
            if (listOffset <= 0) return false;
            byte* heap = (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = 0 });
            if (heap == null || (byte*)(IntPtr)frame.ResolveList(new Ptr { Offset = listOffset }) - heap != listOffset)
                return false;
            byte* header = heap + listOffset;
            int count = *(int*)header;
            int stride = *(int*)(header + OffsetQListStride);
            int itemsOffset = *(int*)(header + OffsetQListItems);
            if (count < 2 || stride != ExpectedNpcContainerSize || itemsOffset <= 0) return false;
            second = *(EntityRef*)(heap + itemsOffset + ExpectedNpcContainerEntityOffset);
            third = *(EntityRef*)(heap + itemsOffset + stride + ExpectedNpcContainerEntityOffset);
            return second.Raw != 0 && third.Raw != 0;
        }

        private static unsafe bool HasCoordinator(Frame frame, EntityRef agent) =>
            WarrickCoordinatorLookup.TryGetComponent(frame, agent, out AiCoordinatorComponent* _);

        // Suppress Darak's single-boss bottom HUD bar during the Floor 1 Keepers council fight only
        // (view-thread hook; does not touch simulation state).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterBossHud(BossStatsView __instance, Frame __0) =>
            HandleAfterBossHud(__instance, __0);

        private static void HandleAfterBossHud(BossStatsView view, Frame frame)
        {
            if (!_enabled || !_routeActive || view == null || frame == null) return;
            try
            {
                var strategy = view.m_currentViewStrategy;
                if (strategy == null) return;
                int zone = strategy.BossBattleZoneId;
                long sourcePlaylist = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
                if (!FourthKeepersPolicy.ShouldSuppressBossHud(true, sourcePlaylist, zone)) return;
                if (strategy.TryCast<NoBossHealthBarStrategy>() != null) return;
                var coordinator = strategy.AiCoordinatorRef;
                var replacement = new NoBossHealthBarStrategy();
                view.ReleaseViewStrategy();
                view.m_currentViewStrategy = replacement;
                replacement.Initialize(view, zone, coordinator);
                if (Volatile.Read(ref _hudLogs) < MaxLogs && Interlocked.Increment(ref _hudLogs) <= MaxLogs)
                    TrialRepairLog.Write("[fourth-keepers] HUD_STRATEGY -> NoBoss; zone=" + zone);
            }
            catch (Exception) { }
        }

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

        // ---- coordinator guard: one call of native UpdateKeepers ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeUpdateKeepers(Frame __0, AiCoordinatorComponent* __1, out int __state)
        {
            __state = -1;
            if (!_enabled || __0 == null || __1 == null) return true;
            if (*(long*)((byte*)__1 + OffsetStaticData) != FourthKeepersPolicy.CoordinatorGuid) return true; // not ours
            __state = *(int*)((byte*)__1 + OffsetPhase);
            __1->ZoneGuid = FourthKeepersPolicy.TargetingZoneGuid; // native target selection reads it
            return GuardUpdateKeepers(__0, __1);
        }

        // Back to the private zone before UpdateBossBattle re-reads it: no zone-0 culling, targeting or
        // inactivity pass for this coordinator (see FourthKeepersPolicy.CoordinatorZoneGuid).
        // When native UpdateKeepers just woke the pair (phase 1 -> 2), also re-enable their fight state
        // through BossBattleDirector.SetAvailableForFightStateOnEnemy so child DamageReceiver colliders
        // disabled during phase-1 unculling are turned back on.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe void AfterUpdateKeepers(Frame __0, AiCoordinatorComponent* __1, int __state)
        {
            if (!_enabled || __1 == null) return;
            if (*(long*)((byte*)__1 + OffsetStaticData) != FourthKeepersPolicy.CoordinatorGuid) return;
            __1->ZoneGuid = FourthKeepersPolicy.CoordinatorZoneGuid;
            if (__0 != null && FourthKeepersPolicy.ShouldEnablePairFightState(__state, *(int*)((byte*)__1 + OffsetPhase)))
                HandlePhaseTwoWake(__0, __1);
        }

        private static unsafe void HandlePhaseTwoWake(Frame frame, AiCoordinatorComponent* coordinator)
        {
            try
            {
                byte* component = (byte*)coordinator;
                EntityRef owner = *(EntityRef*)(component + OffsetOwner);
                EntityRef* agents = (EntityRef*)(component + OffsetAgents);
                WakePair(frame, agents[1], agents[2]);
                Report(ref _guardLogs, frame, "PHASE 2 FIGHT-STATE ENABLED: ss2=" + agents[1].Raw +
                    " gs=" + agents[2].Raw + "; coordinator=" + owner.Raw);
            }
            catch (Exception error)
            {
                Report(ref _errorLogs, frame, "ERROR phase-2 wake: " + error.Message);
            }
        }


        private static unsafe bool GuardUpdateKeepers(Frame frame, AiCoordinatorComponent* coordinator)
        {
            byte* component = (byte*)coordinator;
            EntityRef owner = *(EntityRef*)(component + OffsetOwner);
            int phase = *(int*)(component + OffsetPhase);
            EntityRef* agents = (EntityRef*)(component + OffsetAgents);
            EntityRef first = agents[0], second = agents[1], third = agents[2];
            try
            {
                // Destruction is only queued: a coordinator this guard already removed can be
                // visited again before the engine frees it. Nothing more to do with it.
                if (!Exists(frame, owner)) return false;
                bool firstAlive = Probe(frame, first, out bool firstBroken);
                bool secondAlive = Probe(frame, second, out bool secondBroken);
                bool thirdAlive = Probe(frame, third, out bool thirdBroken);
                var action = FourthKeepersPolicy.DecideGuard(phase, firstAlive, secondAlive, thirdAlive,
                    firstBroken || secondBroken || thirdBroken);
                switch (action)
                {
                    case FourthKeepersGuardAction.RunNative:
                        if (phase == 2) TryGreatSwordGrab(frame, third);
                        else _phaseTwoStart = -1;
                        ReportDiagnostics(frame, coordinator, owner, phase, agents);
                        return true;
                    case FourthKeepersGuardAction.EnterPhaseOne:
                        // Native phase 0 = sort by instance id, switch the pair off, phase 1, signal.
                        // The agents were created in native order, so the sort is not needed. Ensure ss1
                        // has active fight-state before switching ss2 and gs off.
                        SetActive(frame, first, true);
                        SetActive(frame, second, false);
                        SetActive(frame, third, false);
                        *(int*)(component + OffsetPhase) = 1;
                        try { frame.Signals.OnAiCoordinatorPhaseChanged(owner, 1); }
                        catch (Exception signalError) { Report(ref _errorLogs, frame, "phase signal failed (ignored): " + signalError.Message); }
                        Report(ref _guardLogs, frame, "PHASE 1: sword-shield keeper " + first.Raw + " fights alone; pair " +
                            second.Raw + "/" + third.Raw + " waits; coordinator=" + owner.Raw);
                        return false;
                    default:
                        // A keeper with health but no controller is not a state the fight can recover
                        // from: no second coordinator in this game.
                        if (firstBroken || secondBroken || thirdBroken) Volatile.Write(ref _faults, MaxFaultsPerGame);
                        if (FourthKeepersPolicy.ShouldWakePairOnDestroy(phase)) WakePair(frame, second, third);
                        ReleaseAgents(agents);
                        DestroyCoordinator(frame, owner);
                        Report(ref _guardLogs, frame, "COORDINATOR DESTROYED phase=" + phase + "; alive=" + firstAlive + "/" +
                            secondAlive + "/" + thirdAlive + "; coordinator=" + owner.Raw);
                        return false;
                }
            }
            catch (Exception error)
            {
                // Never let native code run on a coordinator this guard could not validate:
                // its unchecked agent reads throw every tick. Wake whoever may have been switched
                // off and remove the coordinator instead.
                Volatile.Write(ref _faults, MaxFaultsPerGame);
                if (FourthKeepersPolicy.ShouldWakePairOnDestroy(phase)) WakePair(frame, second, third);
                ReleaseAgents(agents);
                try { DestroyCoordinator(frame, owner); } catch (Exception) { }
                Report(ref _errorLogs, frame, "ERROR guard phase=" + phase + "; coordinator=" + owner.Raw + " destroyed: " + error);
                return false;
            }
        }

        // The engine's per-tick agent pass still runs once on a coordinator queued for destruction.
        // With no agents listed it has nothing to read.
        private static unsafe void ReleaseAgents(EntityRef* agents)
        {
            for (int i = 0; i < 4; ++i) agents[i] = default;
        }

        // A keeper about to be switched off must not carry an old combat timestamp: its AI no
        // longer refreshes it, and the engine would read that as "the fight went idle" and heal
        // all three keepers every tick. Best effort; a keeper that never fought already has 0.
        private static unsafe byte* FindKeeperController(Frame frame, EntityRef keeper)
        {
            int pawnIndex = Volatile.Read(ref _pawnIndex), controllerIndex = Volatile.Read(ref _controllerIndex);
            if (controllerIndex <= 0) return null;
            EntityRef host = keeper;
            if (pawnIndex > 0 && frame.Has(keeper, pawnIndex))
            {
                var pawn = (PawnComponent*)frame.GetPointer(keeper, pawnIndex);
                if (pawn != null && Exists(frame, pawn->ControllerRef)) host = pawn->ControllerRef;
            }
            return frame.Has(host, controllerIndex) ? (byte*)frame.GetPointer(host, controllerIndex) : null;
        }

        // alive: exists, AI controlled, health left. broken: health left but no AI controller.
        private static bool Probe(Frame frame, EntityRef entity, out bool broken)
        {
            broken = false;
            if (!IsAlive(frame, entity)) return false;
            if (AiUtils.IsAiControlled(frame, entity)) return true;
            broken = true;
            return false;
        }

        // Best effort, one keeper at a time: native SetActive writes the AI flag first, so even a
        // call that then throws has switched the AI back on.
        private static void WakePair(Frame frame, EntityRef second, EntityRef third)
        {
            WakeOne(frame, second);
            WakeOne(frame, third);
        }

        private static void WakeOne(Frame frame, EntityRef keeper)
        {
            try
            {
                if (Exists(frame, keeper) && AiUtils.IsAiControlled(frame, keeper)) SetActive(frame, keeper, true);
            }
            catch (Exception) { }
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
            string combatTimestamp = "?", xz = "?", distance = "?";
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
                        double x = position.X.RawValue / scale, z = position.Z.RawValue / scale;
                        double dx = x - FourthKeepersPolicy.ArenaCenterXRaw / scale, dz = z - FourthKeepersPolicy.ArenaCenterZRaw / scale;
                        xz = FormattableString.Invariant($"({x:0.0},{z:0.0})");
                        distance = System.Math.Sqrt(dx * dx + dz * dz).ToString("0.0", CultureInfo.InvariantCulture);
                    }
                }
                catch (Exception) { }
            }
            return $"{keeper.Raw}[alive={alive} m_amount={amount} IgnoreDamage={ignoreDamage} combatTimestamp={combatTimestamp} xz={xz} distance={distance}]";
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
        }
    }
}
