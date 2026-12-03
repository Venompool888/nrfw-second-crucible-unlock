using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // T-089: floor 1 of the fourth trial, the cut Keepers encounter.
    //
    // Spawning stays native: the arena's own spawn points fire as usual and only the NPC
    // reference of three of them is replaced (same technique as the third trial); every
    // other spawn point of that arena is left empty.
    // The coordinator (BossBattleType 110) is created by native CreateAiCoordinator once the
    // three keepers stand alive in the Frame (checked on the BossRush rule update, because a
    // keeper is not necessarily complete in the tick it spawns), and destroyed when nobody is
    // left, because native code never destroys it and the floor's clear condition waits for it
    // to be gone.
    //
    // Spawn and council guards prove entity state from the current Frame. Only the offline
    // phase-two grab keeps its entry/cooldown clocks and failure count between ticks. The spawner hint
    // kept between callbacks (which NPC spawner entity last served each slot) says
    // where to look and is re-proved from the Frame on every use. A missing hint can only mean
    // "no coordinator", never a wrong one. The Keepers route runs in offline games only.
    internal static partial class FourthKeepersRuntime
    {
        private const string OwnerId = "NRFW.CrucibleUnlock.FourthKeepersRuntime";
        // AiCoordinatorSystem.<UpdateKeepers>g__SetActive|23_10(Frame, EntityRef, bool), build 22928553.
        private const int SetActiveToken = 0x06002735;
        private const string CreateMethodField =
            "NativeMethodInfoPtr_CreateAiCoordinator_Public_Static_EntityRef_Frame_AiCoordinatorSettings_Span_1_EntityRef_Int32_EntityRef_0";
        // AiCoordinatorComponent (88 bytes): BossBattle +4, Phase +0xC, StaticData +0x18,
        // Agents[4] +0x20, Owner (the coordinator entity) +0x40.
        private const int OffsetBossBattle = 0x04, OffsetPhase = 0x0C, OffsetStaticData = 0x18, OffsetAgents = 0x20, OffsetOwner = 0x40;
        // HealthComponent: native "is alive" is (uint at +4) > 0 || (amount at +0x10) > 0.
        private const int OffsetHealthFlag = 0x04, OffsetHealthAmount = 0x10;
        // DynamicNpcSpawnerComponent (80 bytes): MainNpc, the spawned entity, at +0x40
        // (native GetSpawnedEntityInstanceRef returns exactly this field).
        private const int OffsetSpawnerMainNpc = 0x40;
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
        private static IntPtr _createMethod, _setActiveMethod;
        private static int _healthIndex = -1, _pawnIndex = -1, _controllerIndex = -1;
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
        // Hint only, see the class comment: NPC spawner entity (raw) last seen per agent index.
        private static readonly long[] SlotSpawnerHints = new long[3];
        // Game scope fault counter (reset by PrepareGame). Stops further coordinator attempts.
        private static int _faults;
        private static int _spawnLogs, _councilLogs, _guardLogs, _errorLogs, _diagLogs;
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
                sizeof(NativeCoordinatorSettings) != 16 || sizeof(NativeEntitySpan) != 16 ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.BossBattle)).ToInt64() != OffsetBossBattle ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.Phase)).ToInt64() != OffsetPhase ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.StaticData)).ToInt64() != OffsetStaticData ||
                Marshal.OffsetOf<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.Owner)).ToInt64() != OffsetOwner ||
                Marshal.OffsetOf<AiControllerComponent>(nameof(AiControllerComponent.LastCombatActivityTimestamp)).ToInt64() != OffsetControllerCombatTimestamp)
                throw new InvalidOperationException("Coordinator/controller component layout differs from the verified build.");
            // HealthComponent is a boxed wrapper in the generated interop, so its layout comes
            // from the native field table (offsets there include the 16-byte object header).
            IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
            IntPtr amountField = healthClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(healthClass, "m_amount");
            if (amountField == IntPtr.Zero || (long)IL2CPP.il2cpp_field_get_offset(amountField) - 2 * IntPtr.Size != OffsetHealthAmount)
                throw new InvalidOperationException("Health component layout differs from the verified build.");

            var field = typeof(AiCoordinatorSystem).GetField(CreateMethodField, BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null || field.FieldType != typeof(IntPtr))
                throw new InvalidOperationException("CreateAiCoordinator native method field is missing.");
            _createMethod = (IntPtr)field.GetValue(null);
            if (_createMethod == IntPtr.Zero) throw new InvalidOperationException("CreateAiCoordinator native method unavailable.");

            IntPtr klass = Il2CppClassPointerStore<AiCoordinatorSystem>.NativeClassPtr;
            if (klass == IntPtr.Zero) throw new InvalidOperationException("AiCoordinatorSystem native class unavailable.");
            IntPtr setActive = IL2CPP.GetIl2CppMethodByToken(klass, SetActiveToken);
            string setActiveName = setActive == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(setActive));
            if (setActiveName == null || setActiveName.IndexOf("g__SetActive", StringComparison.Ordinal) < 0 ||
                IL2CPP.il2cpp_method_get_param_count(setActive) != 3)
                throw new InvalidOperationException("Keepers SetActive native method differs from the verified build: " + (setActiveName ?? "null"));
            _setActiveMethod = setActive;

            _healthIndex = -1; // resolved per game in PrepareGame, once the simulation's component table exists
            if (!WarrickCoordinatorLookup.Ready) throw new InvalidOperationException("Coordinator lookup is not initialized.");

            foreach (string method in new[] { nameof(GuardUpdateKeepers), nameof(ReportDiagnostics),
                nameof(DescribeKeeper), nameof(FindKeeperController), nameof(EnsureBlinkPatched), nameof(ReadBlinkShape),
                nameof(TryGreatSwordGrab), nameof(ReportMove), nameof(ActionGuid), nameof(HasActionComponent), nameof(ComponentPointer), nameof(HandleBeforeSpawn),
                nameof(HandleAfterSpawn), nameof(HandleBeforeRuleUpdate) })
                RuntimeHelpers.PrepareMethod(typeof(FourthKeepersRuntime)
                    .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static).MethodHandle);

            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(DynamicNpcSpawnerData), "Spawn",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AssetRefNpcData), typeof(FPVector3),
                        typeof(FP), typeof(EnemyDifficulty), typeof(long), typeof(string) },
                    typeof(FourthKeepersRuntime), prefix: nameof(BeforeSpawn), postfix: nameof(AfterSpawn), returnType: typeof(EntityRef));
                TrialRepairLog.Patch(owner, typeof(AiCoordinatorSystem), "UpdateKeepers",
                    new[] { typeof(Frame), typeof(AiCoordinatorComponent).MakePointerType() },
                    typeof(FourthKeepersRuntime), prefix: nameof(BeforeUpdateKeepers));
                TrialRepairLog.Patch(owner, typeof(AiCoordinatorSystem), "UpdateInactivity",
                    new[] { typeof(Frame), typeof(AiCoordinatorComponent).MakePointerType(),
                        typeof(Il2CppSystem.Span<AiCoordinatorSystem.AgentInfo>) },
                    typeof(FourthKeepersRuntime), prefix: nameof(BeforeUpdateInactivity));
                TrialRepairLog.Patch(owner, typeof(InfiniteDungeonBossRushPlaylistRuleDirector), "UpdateActiveRun",
                    new[] { typeof(Frame) }, typeof(FourthKeepersRuntime), prefix: nameof(BeforeRuleUpdate));
                _harmony = owner;
                _routeActive = false;
                _enabled = true;
                TrialRepairLog.Write("[fourth-keepers] installed native Spawn, UpdateKeepers, UpdateInactivity and BossRush rule hooks; arena=" +
                    FourthKeepersPolicy.ArenaChunkGuid + "; keepers NPC gs=" + _greatSwordNpcGuid + " ss=" + _swordShieldNpcGuid);
            }
            catch
            {
                _enabled = false;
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

        // InitializeContentSystem.OnInit (fresh Frame, before the first frame of the game).
        // Returns whether THIS game runs the two-combat-floor route. Any failure keeps the
        // classic one-floor route; the fourth trial itself stays available.
        internal static bool PrepareGame(Frame f)
        {
            _routeActive = false;
            for (int i = 0; i < SlotSpawnerHints.Length; ++i) Volatile.Write(ref SlotSpawnerHints[i], 0L);
            Volatile.Write(ref _faults, 0);
            _spawnLogs = 0; _councilLogs = 0; _guardLogs = 0; _errorLogs = 0; _diagLogs = 0;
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
                // Optional (used only to reset a combat timestamp): missing indices just skip that step.
                Volatile.Write(ref _pawnIndex, ComponentTypeId.GetComponentIndex("PawnComponent"));
                Volatile.Write(ref _controllerIndex, ComponentTypeId.GetComponentIndex("AiControllerComponent"));
                Volatile.Write(ref _actionIndex, ComponentTypeId.GetComponentIndex("ActionComponent"));
                Volatile.Write(ref _damageIndex, ComponentTypeId.GetComponentIndex("DamageResolverComponent"));
                RequireStatic<InfiniteDungeonFloorData>(f, FourthKeepersPolicy.ArenaFloorGuid);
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
                TrialRepairLog.Write("[fourth-keepers] route=keepers for this game: floor 1 Keepers council (arena " +
                    FourthKeepersPolicy.ArenaChunkGuid + "), floor 2 Broken Vow; coordinator=" + FourthKeepersPolicy.CoordinatorGuid);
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

        // ---- native spawn point: replace three, leave the rest of the arena empty ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool BeforeSpawn(Frame __0, EntityRef __1, ref AssetRefNpcData __2, ref EntityRef __result) =>
            HandleBeforeSpawn(__0, __1, ref __2, ref __result);

        private static bool HandleBeforeSpawn(Frame __0, EntityRef __1, ref AssetRefNpcData __2, ref EntityRef __result)
        {
            if (!_enabled || !_routeActive || __0 == null) return true;
            try
            {
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (source != FourthTrialPolicy.PrivatePlaylistGuid) return true;
                if (!TryReadSpawnerGuid(__0, __1, out long spawnerGuid)) return true;
                var slot = FourthKeepersPolicy.SlotFor(spawnerGuid);
                AssetRefNpcData replacement = default;
                bool ready = slot != FourthKeeperSlot.None &&
                    ThirdTrialRuntime.TryGetNpc(__0, FourthKeepersPolicy.ProfileKeyFor(slot), out replacement);
                switch (FourthKeepersPolicy.DecideSpawn(true, source, spawnerGuid, ready))
                {
                    case FourthKeeperSpawnDecision.Replace:
                        __2 = replacement;
                        Report(ref _spawnLogs, __0, "SPAWN slot=" + slot + "; spawner=" + spawnerGuid + "; NPC=" + replacement.Id.Value);
                        return true;
                    case FourthKeeperSpawnDecision.Block:
                        __result = default;
                        return false;
                    default:
                        if (slot != FourthKeeperSlot.None)
                            Report(ref _errorLogs, __0, "SPAWN slot=" + slot + " keeper not ready; native enemy kept at spawner=" + spawnerGuid);
                        return true;
                }
            }
            catch (Exception error)
            {
                // Fail open: an arena with native enemies still clears; an empty one would not.
                Report(ref _errorLogs, __0, "ERROR spawn-prefix; native spawn kept: " + error);
                return true;
            }
        }

        // Remembers which NPC spawner entity served a keeper slot. A hint only: TryFormCouncil
        // proves it from the Frame before every use.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterSpawn(Frame __0, EntityRef __1, AssetRefNpcData __2, ref EntityRef __result) =>
            HandleAfterSpawn(__0, __1, __2, __result);

        private static void HandleAfterSpawn(Frame __0, EntityRef __1, AssetRefNpcData __2, EntityRef __result)
        {
            if (!_enabled || !_routeActive || __0 == null) return;
            long npc = __2.Id.Value;
            if (npc != _greatSwordNpcGuid && npc != _swordShieldNpcGuid) return;
            try
            {
                if (__result.Raw == 0 || InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value != FourthTrialPolicy.PrivatePlaylistGuid)
                    return;
                if (!TryReadSpawnerGuid(__0, __1, out long spawnerGuid)) return;
                int index = FourthKeepersPolicy.AgentIndexFor(FourthKeepersPolicy.SlotFor(spawnerGuid));
                if (index < 0) return;
                Volatile.Write(ref SlotSpawnerHints[index], unchecked((long)__1.Raw));
                Report(ref _spawnLogs, __0, "SPAWNED agent=" + index + "; spawner=" + spawnerGuid + "; entity=" + __result.Raw);
            }
            catch (Exception error)
            {
                Report(ref _errorLogs, __0, "ERROR spawn-postfix; slot hint not recorded: " + error);
            }
        }

        // BossRush rule update of an active run: form the council as soon as all three keepers
        // are alive in this Frame. Cheap when there is nothing to do.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeRuleUpdate(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0) =>
            HandleBeforeRuleUpdate(__instance, __0);

        private static void HandleBeforeRuleUpdate(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0)
        {
            if (!_enabled || !_routeActive || __0 == null || __instance == null) return;
            if (Volatile.Read(ref _faults) >= MaxFaultsPerGame) return;
            if (Volatile.Read(ref SlotSpawnerHints[0]) == 0 || Volatile.Read(ref SlotSpawnerHints[1]) == 0 ||
                Volatile.Read(ref SlotSpawnerHints[2]) == 0) return;
            try
            {
                if (!__instance.IsDirectorActive(__0) ||
                    InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value != FourthTrialPolicy.PrivatePlaylistGuid) return;
                TryFormCouncil(__0);
            }
            catch (Exception error)
            {
                Interlocked.Increment(ref _faults);
                Report(ref _errorLogs, __0, "ERROR council formation; no coordinator this tick: " + error);
            }
        }

        // The source spawn point of a freshly created NPC spawner entity (see ThirdTrialSpawning).
        private static bool TryReadSpawnerGuid(Frame frame, EntityRef npcSpawner, out long spawnerGuid)
        {
            spawnerGuid = 0;
            if (npcSpawner.Raw == 0 || !frame.Has<DynamicNpcSpawnerComponent>(npcSpawner) || !frame.Has<IdentityComponent>(npcSpawner))
                return false;
            ThirdTrialSpawning.VerifyComponentLayout();
            EntityRef origin = ThirdTrialSpawning.ReadIdentityScope(frame, npcSpawner);
            if (origin.Raw == 0 || origin.Raw == npcSpawner.Raw || !frame.Has<DynamicSpawnerComponent>(origin)) return false;
            var data = ThirdTrialSpawning.ReadSourceSpawnerRef(frame, origin).Get(frame);
            if (data == null) return false;
            spawnerGuid = data.Guid;
            return spawnerGuid != 0;
        }

        // All three keepers present, alive and not yet coordinated: create the native coordinator.
        private static void TryFormCouncil(Frame frame)
        {
            EntityRef first = default, second = default, third = default;
            for (int index = 0; index < 3; ++index)
            {
                var spawner = new EntityRef { Raw = unchecked((ulong)Volatile.Read(ref SlotSpawnerHints[index])) };
                if (!TryProveSlotSpawner(frame, spawner, index)) return;
                EntityRef npc = ReadMainNpc(frame, spawner);
                if (npc.Raw == 0 || !IsAlive(frame, npc) || !AiUtils.IsAiControlled(frame, npc)) return;
                // One lookup is enough to leave early on every tick of a running fight.
                if (HasCoordinator(frame, npc)) return;
                if (index == 0) first = npc; else if (index == 1) second = npc; else third = npc;
            }
            if (first.Raw == second.Raw || first.Raw == third.Raw || second.Raw == third.Raw) return;
            EntityRef coordinator = CreateCoordinator(frame, first, second, third);
            if (coordinator.Raw == 0) Interlocked.Increment(ref _faults);
            Report(ref _councilLogs, frame, (coordinator.Raw != 0 ? "COUNCIL FORMED" : "COUNCIL NOT FORMED (native create returned no entity)") +
                " ss1=" + first.Raw + " ss2=" + second.Raw + " gs=" + third.Raw + " coordinator=" + coordinator.Raw);
        }

        // Frame proof that this entity is the live NPC spawner of the given agent slot and holds
        // the restored keeper for it.
        private static bool TryProveSlotSpawner(Frame frame, EntityRef spawner, int agentIndex)
        {
            if (!Exists(frame, spawner) || !TryReadSpawnerGuid(frame, spawner, out long spawnerGuid)) return false;
            var slot = FourthKeepersPolicy.SlotFor(spawnerGuid);
            if (FourthKeepersPolicy.AgentIndexFor(slot) != agentIndex) return false;
            long expected = slot == FourthKeeperSlot.GreatSword ? _greatSwordNpcGuid : _swordShieldNpcGuid;
            return ThirdTrialSpawning.ReadStoredNpcRef(frame, spawner).Id.Value == expected;
        }

        private static unsafe EntityRef ReadMainNpc(Frame frame, EntityRef spawner)
        {
            var pointer = EntityRefExtensions.Get<DynamicNpcSpawnerComponent>(spawner, frame);
            return pointer == null ? default : *(EntityRef*)((byte*)pointer + OffsetSpawnerMainNpc);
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

        // ---- coordinator guard: one call of native UpdateKeepers ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeUpdateKeepers(Frame __0, AiCoordinatorComponent* __1)
        {
            if (!_enabled || __0 == null || __1 == null) return true;
            if (*(long*)((byte*)__1 + OffsetStaticData) != FourthKeepersPolicy.CoordinatorGuid) return true; // not ours
            return GuardUpdateKeepers(__0, __1);
        }

        // Native UpdateInactivity heals every live agent of a zone-0 coordinator while one of them has a
        // stale combat timestamp. Skip it for this plugin's coordinator only (offline Keepers route).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe bool BeforeUpdateInactivity(Frame __0, AiCoordinatorComponent* __1)
        {
            if (!_enabled || __0 == null || __1 == null) return true;
            return *(long*)((byte*)__1 + OffsetStaticData) != FourthKeepersPolicy.CoordinatorGuid;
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
                        // The agents were created in native order, so the sort is not needed.
                        ClearCombatTimestamp(frame, second);
                        ClearCombatTimestamp(frame, third);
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
        private static unsafe void ClearCombatTimestamp(Frame frame, EntityRef keeper)
        {
            try
            {
                byte* controller = FindKeeperController(frame, keeper);
                if (controller != null) *(long*)(controller + OffsetControllerCombatTimestamp) = 0L;
            }
            catch (Exception) { }
        }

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

        private static unsafe void SetActive(Frame frame, EntityRef keeper, bool active)
        {
            byte flag = active ? (byte)1 : (byte)0;
            void** args = stackalloc void*[3];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = &keeper;
            args[2] = &flag;
            IntPtr exception = IntPtr.Zero;
            IL2CPP.il2cpp_runtime_invoke(_setActiveMethod, IntPtr.Zero, args, ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);
        }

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
                        distance = Math.Sqrt(dx * dx + dz * dz).ToString("0.0", CultureInfo.InvariantCulture);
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
