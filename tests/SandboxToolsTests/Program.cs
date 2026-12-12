using System;
using System.Collections.Generic;
using SandboxTools;

namespace SandboxToolsTests
{
    internal static class Program
    {
        private static int _checks;
        private static int _failures;

        private static void Check(bool condition, string description)
        {
            _checks++;
            if (!condition)
            {
                _failures++;
                Console.WriteLine("FAIL: " + description);
            }
            else
            {
                Console.WriteLine("PASS: " + description);
            }
        }

        private static int Main()
        {
            TestScenicCatalogAndBounds();
            TestTimeScaleClampingAndAutoReset();
            TestCheatRouterWhitelistAndLimits();
            TestPresetSpawningAndForwardMath();
            TestHotkeyParsingAndFocusEdgeStateMachine();
            TestSettingsNormalizationAndConflictGuard();
            TestBuildGuardValidation();
            TestHookPlanSafetyInvariants();
            TestCandidateRegistryAndIsolation();
            TestCandidatePreflightEnginePositiveAndNegative();
            TestCandidateSandboxStateMachineGatesAndLifecycle();

            Console.WriteLine($"SUMMARY: {_checks} checks, {_failures} failures.");
            return _failures == 0 ? 0 : 1;
        }

        private static void TestScenicCatalogAndBounds()
        {
            Check(SandboxToolsPolicy.ScenicSpots.Length >= 12, "scenic catalog contains safe return + Caylen + BuilderInterior + HillsCaveC + Phalen + 5 blockouts");

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenGuids = new HashSet<long>();
            int blockoutCount = 0;
            bool hasCaylen = false;
            bool hasPhalen = false;
            bool hasSafeReturn = false;
            bool hasBuilderInterior = false;
            bool hasHillsCaveC = false;

            foreach (ScenicSpotDefinition spot in SandboxToolsPolicy.ScenicSpots)
            {
                Check(seenIds.Add(spot.Id), "scenic spot id unique: " + spot.Id);
                if (spot.SpawnPointGuid > 0)
                    Check(seenGuids.Add(spot.SpawnPointGuid), "scenic spot SpawnPointGuid unique: " + spot.Id + "=" + spot.SpawnPointGuid);
                else
                    Check(spot.HasChunkBounds && spot.ChunkGuid > 0, "position-only scenic spot has verified ChunkGuid & bounds: " + spot.Id);
                Check(SandboxToolsPolicy.ValidateScenicSpot(spot, out string err), "scenic spot valid & in chunk bounds: " + spot.Id + " (" + err + ")");

                if (spot.Category == ScenicSpotCategory.Blockout) blockoutCount++;
                if (spot.Category == ScenicSpotCategory.SafeReturn) hasSafeReturn = true;
                if (spot.Id.StartsWith("caylen_", StringComparison.Ordinal)) hasCaylen = true;
                if (spot.Id == "phalen_church") hasPhalen = true;
                if (spot.Id == "sacrament_builder_interior") hasBuilderInterior = true;
                if (spot.Id == "hills_cave_c") hasHillsCaveC = true;
            }

            Check(blockoutCount == 5, "exactly 5 blockout interior/cave spots registered (actual=" + blockoutCount + ")");
            Check(hasCaylen, "Caylen Mountain Gate present");
            Check(hasPhalen, "Phalen Church present");
            Check(hasBuilderInterior, "sacrament_builder_interior present");
            Check(hasHillsCaveC, "hills_cave_c present");
            Check(hasSafeReturn, "Sacrament safe return point present");
            Check(SandboxToolsPolicy.GetSafeReturnSpot().SpawnPointGuid == SandboxToolsPolicy.SafeSacramentWhisperGuid,
                "default safe return spot is launcherSacramentMainWhisper");
            Check(SandboxToolsPolicy.TryFindSpot("phalen_church", out var phalen) && phalen.SpawnPointGuid == 3178293497964778988L,
                "TryFindSpot resolves phalen_church exact GUID");
            Check(!SandboxToolsPolicy.TryFindSpot("nonexistent_spot", out _), "negative: TryFindSpot rejects unknown id");

            // Negative counter-examples for ValidateScenicSpot
            var zeroGuidSpot = new ScenicSpotDefinition("bad_guid", "Bad", "bad", ScenicSpotCategory.Blockout, 0L, 123L, 10f, 10f, 10f, 0f);
            Check(!SandboxToolsPolicy.ValidateScenicSpot(zeroGuidSpot, out _), "negative: ValidateScenicSpot rejects zero SpawnPointGuid");

            var nanSpot = new ScenicSpotDefinition("bad_nan", "Bad", "bad", ScenicSpotCategory.Blockout, 123L, 456L, float.NaN, 10f, 10f, 0f);
            Check(!SandboxToolsPolicy.ValidateScenicSpot(nanSpot, out _), "negative: ValidateScenicSpot rejects NaN coordinates");

            var outOfBoundsSpot = new ScenicSpotDefinition(
                "bad_oob", "Bad", "bad", ScenicSpotCategory.Blockout, 123L, 456L,
                999f, 10f, 10f, 0f, hasChunkBounds: true,
                minX: 0f, minY: 0f, minZ: 0f, maxX: 100f, maxY: 100f, maxZ: 100f);
            Check(!SandboxToolsPolicy.ValidateScenicSpot(outOfBoundsSpot, out _), "negative: ValidateScenicSpot rejects position outside chunk bounds");

            var hugeCoordSpot = new ScenicSpotDefinition("bad_far", "Bad", "bad", ScenicSpotCategory.Unreleased, 123L, 0L, 99999f, 0f, 0f, 0f);
            Check(!SandboxToolsPolicy.ValidateScenicSpot(hugeCoordSpot, out _), "negative: ValidateScenicSpot rejects implausible coordinate");
        }

        private static void TestTimeScaleClampingAndAutoReset()
        {
            Check(MathF.Abs(SandboxToolsPolicy.ClampTimeScale(0.05f) - 0.05f) < 1e-5f, "ClampTimeScale accepts lower bound 0.05");
            Check(MathF.Abs(SandboxToolsPolicy.ClampTimeScale(2.0f) - 2.0f) < 1e-5f, "ClampTimeScale accepts upper bound 2.0");
            Check(MathF.Abs(SandboxToolsPolicy.ClampTimeScale(0.001f) - 0.05f) < 1e-5f, "ClampTimeScale clamps too-low value to 0.05");
            Check(MathF.Abs(SandboxToolsPolicy.ClampTimeScale(-3.0f) - 0.05f) < 1e-5f, "negative: ClampTimeScale clamps negative to 0.05");
            Check(MathF.Abs(SandboxToolsPolicy.ClampTimeScale(9.5f) - 2.0f) < 1e-5f, "ClampTimeScale clamps >2.0 to 2.0");
            Check(MathF.Abs(SandboxToolsPolicy.ClampTimeScale(float.NaN) - 1.0f) < 1e-5f, "negative: ClampTimeScale falls back NaN to 1.0");
            Check(MathF.Abs(SandboxToolsPolicy.ClampTimeScale(float.PositiveInfinity) - 1.0f) < 1e-5f, "negative: ClampTimeScale falls back +Inf to 1.0");

            var active = SandboxToolsPolicy.EvaluateTimeScale(0.25f, panelOpen: true, menuOpen: false, overlayBlocking: false, inCinematic: false);
            Check(!active.AutoReset && MathF.Abs(active.EffectiveScale - 0.25f) < 1e-5f, "EvaluateTimeScale keeps 0.25x while panel open & in gameplay");

            var panelClosed = SandboxToolsPolicy.EvaluateTimeScale(0.25f, panelOpen: false, menuOpen: false, overlayBlocking: false, inCinematic: false);
            Check(panelClosed.AutoReset && MathF.Abs(panelClosed.EffectiveScale - 1.0f) < 1e-5f && panelClosed.Reason == "panel-closed",
                "EvaluateTimeScale auto-resets to 1.0 when panel closes");

            var menuOpen = SandboxToolsPolicy.EvaluateTimeScale(0.25f, panelOpen: true, menuOpen: true, overlayBlocking: false, inCinematic: false);
            Check(menuOpen.AutoReset && MathF.Abs(menuOpen.EffectiveScale - 1.0f) < 1e-5f && menuOpen.Reason == "menu-open",
                "EvaluateTimeScale auto-resets to 1.0 when game menu opens");

            var overlay = SandboxToolsPolicy.EvaluateTimeScale(0.5f, panelOpen: true, menuOpen: false, overlayBlocking: true, inCinematic: false);
            Check(overlay.AutoReset && MathF.Abs(overlay.EffectiveScale - 1.0f) < 1e-5f && overlay.Reason == "overlay-blocking",
                "EvaluateTimeScale auto-resets to 1.0 on overlay blocking");

            var cine = SandboxToolsPolicy.EvaluateTimeScale(0.5f, panelOpen: true, menuOpen: false, overlayBlocking: false, inCinematic: true);
            Check(cine.AutoReset && MathF.Abs(cine.EffectiveScale - 1.0f) < 1e-5f && cine.Reason == "in-cinematic",
                "EvaluateTimeScale auto-resets to 1.0 during cinematic");
        }

        private static void TestCheatRouterWhitelistAndLimits()
        {
            var allowSpawn = SandboxToolsPolicy.EvaluateCheatRoute(
                pluginEnabled: true, spawnerEnabled: true, isOfflineSinglePlayer: true, isVerifiedFrame: true,
                cheatEnumValue: SandboxToolsPolicy.PlayerCheatSpawnEnemy, npcGuid: SandboxToolsPolicy.NpcDummyBaseGuid,
                currentActiveCount: 0, maxActiveCount: 16);
            Check(allowSpawn.Allowed && allowSpawn.Action == CheatRouteAction.SpawnEnemy,
                "cheat router allows SpawnEnemy in offline single-player verified frame");

            var allowDespawn = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, true, true, SandboxToolsPolicy.PlayerCheatDespawnEnemies, 0L, 5, 16);
            Check(allowDespawn.Allowed && allowDespawn.Action == CheatRouteAction.DespawnTracked,
                "cheat router allows DespawnEnemies for tracked sandbox entities");

            var allowDestroy = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, true, true, SandboxToolsPolicy.PlayerCheatDestroyEntity, 0L, 5, 16);
            Check(allowDestroy.Allowed && allowDestroy.Action == CheatRouteAction.DestroyTrackedEntity,
                "cheat router allows DestroyEntity restricted to tracked sandbox entities");

            // Negative counter-examples
            var blockMp = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, isOfflineSinglePlayer: false, true, SandboxToolsPolicy.PlayerCheatSpawnEnemy, SandboxToolsPolicy.NpcDummyBaseGuid, 0, 16);
            Check(!blockMp.Allowed && blockMp.Reason == "multiplayer-blocked",
                "negative: cheat router blocks SpawnEnemy in online/multiplayer session");

            var blockDisabled = SandboxToolsPolicy.EvaluateCheatRoute(
                true, spawnerEnabled: false, true, true, SandboxToolsPolicy.PlayerCheatSpawnEnemy, SandboxToolsPolicy.NpcDummyBaseGuid, 0, 16);
            Check(!blockDisabled.Allowed && blockDisabled.Reason == "spawner-disabled",
                "negative: cheat router blocks SpawnEnemy when enable_sandbox_spawner=false");

            var blockUnverified = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, true, isVerifiedFrame: false, SandboxToolsPolicy.PlayerCheatSpawnEnemy, SandboxToolsPolicy.NpcDummyBaseGuid, 0, 16);
            Check(!blockUnverified.Allowed && blockUnverified.Reason == "unverified-frame",
                "negative: cheat router skips SpawnEnemy on unverified predicted frame");

            var blockZeroGuid = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, true, true, SandboxToolsPolicy.PlayerCheatSpawnEnemy, npcGuid: 0L, 0, 16);
            Check(!blockZeroGuid.Allowed && blockZeroGuid.Reason == "invalid-npc-guid",
                "negative: cheat router rejects zero/negative NPC GUID");

            var blockCap = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, true, true, SandboxToolsPolicy.PlayerCheatSpawnEnemy, SandboxToolsPolicy.NpcDummyBaseGuid, currentActiveCount: 16, maxActiveCount: 16);
            Check(!blockCap.Allowed && blockCap.Reason == "active-spawn-cap-reached",
                "negative: cheat router blocks SpawnEnemy once active spawn cap is reached");

            var blockUnlistedCheat = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, true, true, cheatEnumValue: 9 /* AddGold */, npcGuid: 0L, 0, 16);
            Check(!blockUnlistedCheat.Allowed && blockUnlistedCheat.Reason == "cheat-not-whitelisted",
                "negative: cheat router rejects non-whitelisted PlayerCheat (e.g. AddGold=9)");

            var blockKillAll = SandboxToolsPolicy.EvaluateCheatRoute(
                true, true, true, true, cheatEnumValue: 1 /* KillAllEnemies */, npcGuid: 0L, 0, 16);
            Check(!blockKillAll.Allowed && blockKillAll.Reason == "cheat-not-whitelisted",
                "negative: cheat router rejects KillAllEnemies=1");
        }

        private static void TestPresetSpawningAndForwardMath()
        {
            Check(SandboxToolsPolicy.NpcPresets.Length == 3, "NPC presets contain npcDummyBase, npcDummyUnarmed, npcSanta");
            Check(SandboxToolsPolicy.NpcPresets[0].NpcGuid == 981614317746264357L, "npcDummyBase exact GUID matches");
            Check(SandboxToolsPolicy.NpcPresets[1].NpcGuid == 3919907443379130908L, "npcDummyUnarmed exact GUID matches");
            Check(SandboxToolsPolicy.NpcPresets[2].NpcGuid == 1319142097715390244L, "npcSanta exact GUID matches");

            Check(SandboxToolsPolicy.CanSpawnSandboxPreset(true, true, SandboxToolsPolicy.NpcDummyBaseGuid, 0, 16, out _),
                "CanSpawnSandboxPreset allows valid offline spawn");
            Check(!SandboxToolsPolicy.CanSpawnSandboxPreset(true, false, SandboxToolsPolicy.NpcDummyBaseGuid, 0, 16, out string mpReason) && mpReason == "multiplayer-blocked",
                "negative: CanSpawnSandboxPreset blocks multiplayer");
            Check(!SandboxToolsPolicy.CanSpawnSandboxPreset(true, true, SandboxToolsPolicy.NpcDummyBaseGuid, 16, 16, out string capReason) && capReason == "active-spawn-cap-reached",
                "negative: CanSpawnSandboxPreset blocks when at cap");

            var p0 = SandboxToolsPolicy.ComputeForwardSpawnPosition(10f, 2f, 20f, 0f, 1f, 3.0f, 0);
            Check(MathF.Abs(p0.X - 10f) < 1e-4f && MathF.Abs(p0.Z - 23f) < 1e-4f, "forward spawn places index 0 directly ahead");

            var p1 = SandboxToolsPolicy.ComputeForwardSpawnPosition(10f, 2f, 20f, 0f, 1f, 3.0f, 1);
            var p2 = SandboxToolsPolicy.ComputeForwardSpawnPosition(10f, 2f, 20f, 0f, 1f, 3.0f, 2);
            Check(p1.X > 10.5f && p2.X < 9.5f, "repeated spawns fan out left/right so dummies do not overlap");

            var pZeroFwd = SandboxToolsPolicy.ComputeForwardSpawnPosition(0f, 0f, 0f, 0f, 0f, float.NaN, 0);
            Check(float.IsFinite(pZeroFwd.X) && float.IsFinite(pZeroFwd.Z) && pZeroFwd.Z >= 1.5f,
                "negative: zero forward vector + NaN distance falls back to safe finite forward offset");
        }

        private static void TestHotkeyParsingAndFocusEdgeStateMachine()
        {
            Check(SandboxToolsPolicy.TryParseVirtualKey("F10", out string n10, out int vk10) && n10 == "F10" && vk10 == 0x79,
                "TryParseVirtualKey parses F10 -> 0x79");
            Check(SandboxToolsPolicy.TryParseVirtualKey("F11", out string n11, out int vk11) && n11 == "F11" && vk11 == 0x7A,
                "TryParseVirtualKey parses F11 -> 0x7A");
            Check(SandboxToolsPolicy.TryParseVirtualKey("0x7B", out string nHex, out int vkHex) && nHex == "0x7B" && vkHex == 0x7B,
                "TryParseVirtualKey parses hex VK 0x7B");
            Check(!SandboxToolsPolicy.TryParseVirtualKey("InvalidKeyName", out _, out _),
                "negative: TryParseVirtualKey rejects unknown key name");
            Check(!SandboxToolsPolicy.TryParseVirtualKey("0x01", out _, out _),
                "negative: TryParseVirtualKey rejects mouse button VK 0x01");
            Check(!SandboxToolsPolicy.TryParseVirtualKey("", out _, out _),
                "negative: TryParseVirtualKey rejects empty key");

            // Verify defaults do not conflict with F6 (0x75), F7 (0x76), F8 (0x77), F9 (0x78)
            Check(SandboxToolsPolicy.DefaultPanelVirtualKey != 0x75 &&
                  SandboxToolsPolicy.DefaultPanelVirtualKey != 0x76 &&
                  SandboxToolsPolicy.DefaultPanelVirtualKey != 0x77 &&
                  SandboxToolsPolicy.DefaultPanelVirtualKey != 0x78,
                "default panel key F10 does not conflict with F6/F7/F8/F9");
            Check(SandboxToolsPolicy.DefaultPhotoVirtualKey != 0x75 &&
                  SandboxToolsPolicy.DefaultPhotoVirtualKey != 0x76 &&
                  SandboxToolsPolicy.DefaultPhotoVirtualKey != 0x77 &&
                  SandboxToolsPolicy.DefaultPhotoVirtualKey != 0x78,
                "default photo key F11 does not conflict with F6/F7/F8/F9");

            var edge = new KeyEdgeDetector(250);
            Check(!edge.Update(true, isFocused: false, nowTickMs: 1000), "negative: key press ignored while window unfocused");
            Check(!edge.Update(true, isFocused: true, nowTickMs: 1100), "held key across focus return does not false-trigger");
            Check(!edge.Update(false, isFocused: true, nowTickMs: 1200), "key release does not trigger");
            Check(edge.Update(true, isFocused: true, nowTickMs: 1300), "clean focused rising edge triggers");
            Check(!edge.Update(true, isFocused: true, nowTickMs: 1350), "continued hold does not re-trigger");
            Check(!edge.Update(false, isFocused: true, nowTickMs: 1400), "release within cooldown");
            Check(!edge.Update(true, isFocused: true, nowTickMs: 1450), "negative: rising edge inside 250ms debounce blocked");
            Check(!edge.Update(false, isFocused: true, nowTickMs: 1500), "release before cooldown end");
            Check(edge.Update(true, isFocused: true, nowTickMs: 1600), "rising edge after 250ms cooldown succeeds");
        }

        private static void TestSettingsNormalizationAndConflictGuard()
        {
            var normal = SandboxToolsPolicy.NormalizeSettings(true, true, "F10", "F11", 16, 3.2f);
            Check(normal.SanitizedFieldCount == 0 && normal.PanelVirtualKey == 0x79 && normal.PhotoVirtualKey == 0x7A,
                "NormalizeSettings preserves valid defaults with 0 sanitizations");

            var collided = SandboxToolsPolicy.NormalizeSettings(true, true, "F10", "F10", 999, float.NaN);
            Check(collided.PanelVirtualKey != collided.PhotoVirtualKey,
                "negative: NormalizeSettings resolves identical panel/photo hotkey collision");
            Check(collided.MaxActiveSpawns == SandboxToolsPolicy.MaxActiveSpawnsLimit,
                "NormalizeSettings clamps oversized max_active_spawns to 64");
            Check(MathF.Abs(collided.SpawnForwardDistance - SandboxToolsPolicy.DefaultSpawnDistance) < 1e-4f,
                "NormalizeSettings replaces NaN spawn distance with default");
            Check(collided.SanitizedFieldCount >= 3, "NormalizeSettings counts sanitized invalid fields");
        }

        private static void TestBuildGuardValidation()
        {
            string acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"1371980\"\n\t\"buildid\"\t\t\"22928553\"\n}\n";
            Check(SandboxBuildGuardPolicy.ParseSteamBuildId(acf) == "22928553", "ParseSteamBuildId extracts 22928553");
            Check(SandboxBuildGuardPolicy.Validate("22928553", SandboxToolsPolicy.ExpectedGameAssemblySize, SandboxToolsPolicy.ExpectedMetadataSize, out _),
                "BuildGuard accepts exact public 22928553 buildid and file sizes");
            Check(!SandboxBuildGuardPolicy.Validate("99999999", SandboxToolsPolicy.ExpectedGameAssemblySize, SandboxToolsPolicy.ExpectedMetadataSize, out _),
                "negative: BuildGuard rejects wrong Steam buildid");
            Check(!SandboxBuildGuardPolicy.Validate("22928553", 12345L, SandboxToolsPolicy.ExpectedMetadataSize, out _),
                "negative: BuildGuard rejects wrong GameAssembly.dll size");
            Check(!SandboxBuildGuardPolicy.Validate("22928553", SandboxToolsPolicy.ExpectedGameAssemblySize, 12345L, out _),
                "negative: BuildGuard rejects wrong global-metadata.dat size");
        }

        private static void TestHookPlanSafetyInvariants()
        {
            bool patchesFoldedStub = false;
            bool patchesDispatcher = false;
            foreach (var h in SandboxToolsHookPlan.Hooks)
            {
                if (h.Method == "ExecuteCheatPlayerCommand") patchesFoldedStub = true;
                if (h.Type == "Il2CppQuantum.CommandProcessingSystem" && h.Method == "DispatchPlayerCommand") patchesDispatcher = true;
            }
            Check(!patchesFoldedStub, "safety invariant: hook plan NEVER directly patches 3-byte folded stub ExecuteCheatPlayerCommand (0x009D7000)");
            Check(patchesDispatcher, "hook plan prefixes live CommandProcessingSystem.DispatchPlayerCommand (0x06041CB0)");
        }

        private static void TestCandidateRegistryAndIsolation()
        {
            Check(CandidateRegistry.Candidates.Length == 4, "candidate registry registers exactly 4 Batch 1A/1B native humanoids");
            Check(CandidateRegistry.ValidateRegistry(CandidateRegistry.Candidates, out string regErr),
                "CandidateRegistry.ValidateRegistry passes (" + regErr + ")");

            Check(CandidateRegistry.TryGetByKey("bandit_axe_a", out var axe) && axe.NpcGuid == 4378622706775177073L,
                "TryGetByKey resolves bandit_axe_a exact GUID");
            Check(CandidateRegistry.TryGetByKey("bandit_spear_a", out var spear) && spear.Costume.ExpectedVariation == 1,
                "TryGetByKey resolves bandit_spear_a with variation=1");
            Check(CandidateRegistry.TryGetByKey("bandit_bow", out var bow) && bow.MainWeaponGuid == 22204043429783986L,
                "TryGetByKey resolves bandit_bow with enemyBowData");
            Check(CandidateRegistry.TryGetByNpcGuid(4272911250869278791L, out var katana) && katana.Key == "humanoid_katana_a",
                "TryGetByNpcGuid resolves humanoid_katana_a");
            Check(!CandidateRegistry.TryGetByKey("unknown_candidate", out _), "negative: TryGetByKey rejects unknown candidate");

            // Negative counter-examples for ValidateRegistry
            Check(!CandidateRegistry.ValidateRegistry(Array.Empty<CandidateSpec>(), out _),
                "negative: ValidateRegistry rejects empty candidate list");

            var dupKeyList = new[] { axe, axe };
            Check(!CandidateRegistry.ValidateRegistry(dupKeyList, out _),
                "negative: ValidateRegistry rejects duplicate candidate key");

            var strippedSpec = new CandidateSpec(
                "bad_stripped", "Bad", "bad", CandidateBatch.Batch1A, CandidateKind.Humanoid,
                CandidateRegistry.KnownStrippedGuids[0], CandidateRegistry.HumanoidDataEntityGuid, 1L, 2L, 0L, 0L, 1,
                new CandidateCostumeRequirement("humanoidEnemyViewBase", "humanoidAvatar", "x", -1));
            Check(!CandidateRegistry.ValidateRegistry(new[] { strippedSpec }, out _),
                "negative: ValidateRegistry rejects known stripped GUID");

            var humanoidNoWeapon = new CandidateSpec(
                "bad_no_weapon", "Bad", "bad", CandidateBatch.Batch1A, CandidateKind.Humanoid,
                111L, CandidateRegistry.HumanoidDataEntityGuid, 222L, 0L, 0L, 0L, 1,
                new CandidateCostumeRequirement("humanoidEnemyViewBase", "humanoidAvatar", "x", -1));
            Check(!CandidateRegistry.ValidateRegistry(new[] { humanoidNoWeapon }, out _),
                "negative: ValidateRegistry rejects Humanoid without MainWeaponGuid");
        }

        private sealed class FakeCandidateReader : ICandidateAssetReader
        {
            public HashSet<long> Stripped { get; } = new HashSet<long>();
            public Dictionary<long, PreflightNpcInfo> Npcs { get; } = new Dictionary<long, PreflightNpcInfo>();
            public Dictionary<long, PreflightEntityInfo> Entities { get; } = new Dictionary<long, PreflightEntityInfo>();
            public Dictionary<long, PreflightControllerInfo> Controllers { get; } = new Dictionary<long, PreflightControllerInfo>();
            public Dictionary<long, PreflightWeaponInfo> Weapons { get; } = new Dictionary<long, PreflightWeaponInfo>();
            public Dictionary<long, PreflightViewInfo> Views { get; } = new Dictionary<long, PreflightViewInfo>();
            public Dictionary<long, PreflightActionInfo> Actions { get; } = new Dictionary<long, PreflightActionInfo>();
            public HashSet<long> Projectiles { get; } = new HashSet<long>();
            public Dictionary<long, HashSet<long>> WeaponColliders { get; } = new Dictionary<long, HashSet<long>>();
            public Dictionary<long, PreflightDamageResolverInfo> DamageResolvers { get; } = new Dictionary<long, PreflightDamageResolverInfo>();

            public bool IsGuidStripped(long guid) => Stripped.Contains(guid);
            public PreflightNpcInfo ReadNpc(long npcGuid) => Npcs.TryGetValue(npcGuid, out var v) ? v : null;
            public PreflightEntityInfo ReadEntity(long entityGuid) => Entities.TryGetValue(entityGuid, out var v) ? v : null;
            public PreflightControllerInfo ReadController(long controllerGuid) => Controllers.TryGetValue(controllerGuid, out var v) ? v : null;
            public PreflightWeaponInfo ReadWeapon(long weaponGuid) => Weapons.TryGetValue(weaponGuid, out var v) ? v : null;
            public PreflightViewInfo ReadView(long viewGuid, long fallbackEntityViewGuid)
            {
                long k = viewGuid > 0 ? viewGuid : fallbackEntityViewGuid;
                return Views.TryGetValue(k, out var v) ? v : null;
            }
            public PreflightActionInfo ReadAction(long actionGuid) => Actions.TryGetValue(actionGuid, out var v) ? v : null;
            public bool ProjectileExists(long projectileGuid) => Projectiles.Contains(projectileGuid);
            public bool WeaponColliderDataExists(long weaponColliderDataGuid) => WeaponColliders.ContainsKey(weaponColliderDataGuid);
            public bool HasWeaponCollider(long weaponColliderDataGuid, long colliderIdGuid) =>
                WeaponColliders.TryGetValue(weaponColliderDataGuid, out var set) && set.Contains(colliderIdGuid);
            public PreflightDamageResolverInfo ReadDamageResolver(long damageResolverGuid) =>
                DamageResolvers.TryGetValue(damageResolverGuid, out var v) ? v : null;
        }

        private static FakeCandidateReader BuildHealthyBatch1Reader()
        {
            var r = new FakeCandidateReader();

            const long defaultViewGuid = 70001L;
            const long armoredViewGuid = 70002L;
            const long damageResolverGuid = 80001L;
            const long hitReactGuid = 81001L;
            const long deathReactGuid = 81002L;
            const long weaponColliderDataGuid = 82001L;
            const long colliderIdGuid = 82002L;
            const long bowProjectileGuid = 83001L;

            r.Entities[CandidateRegistry.HumanoidDataEntityGuid] = new PreflightEntityInfo
            {
                Guid = CandidateRegistry.HumanoidDataEntityGuid,
                Name = "humanoidData",
                IsHumanoid = true,
                ViewDataGuid = defaultViewGuid,
                DamageResolverGuid = damageResolverGuid,
                HasCollisionShape = true,
                DamageReceiverCount = 1,
            };

            r.DamageResolvers[damageResolverGuid] = new PreflightDamageResolverInfo
            {
                Guid = damageResolverGuid,
                DefaultHitReactionGuid = hitReactGuid,
                DeathHitReactionGuid = deathReactGuid,
            };
            r.Actions[hitReactGuid] = new PreflightActionInfo { Guid = hitReactGuid, Name = "defaultHit" };
            r.Actions[deathReactGuid] = new PreflightActionInfo { Guid = deathReactGuid, Name = "defaultDeath" };

            r.WeaponColliders[weaponColliderDataGuid] = new HashSet<long> { colliderIdGuid };
            r.Projectiles.Add(bowProjectileGuid);

            r.Views[defaultViewGuid] = new PreflightViewInfo
            {
                ViewGuid = defaultViewGuid,
                ViewName = "humanoidEnemyViewData",
                ExistsInSimulation = true,
                WrapperLoaded = true,
                PrefabResolved = true,
                PrefabName = "humanoidEnemyViewBase",
                AvatarName = "humanoidAvatar",
                CostumeSummary = "items=4,sets=0,var=-1",
                CostumeVariation = -1,
                CostumeWearableCount = 4,
                SubNodeNames = new[] { "humanoidAvatar" },
                ActiveSubNodeNames = new[] { "humanoidAvatar" },
            };
            r.Views[armoredViewGuid] = new PreflightViewInfo
            {
                ViewGuid = armoredViewGuid,
                ViewName = "humanoidEnemyArmoredViewData",
                ExistsInSimulation = true,
                WrapperLoaded = true,
                PrefabResolved = true,
                PrefabName = "humanoidEnemyViewBaseArmoredVariant",
                AvatarName = "humanoidAvatar",
                CostumeSummary = "items=4,sets=0,var=1",
                CostumeVariation = 1,
                CostumeWearableCount = 4,
                SubNodeNames = new[] { "humanoidAvatar" },
                ActiveSubNodeNames = new[] { "humanoidAvatar" },
            };

            long actionBase = 90000L;
            foreach (CandidateSpec spec in CandidateRegistry.Candidates)
            {
                long viewOverride = spec.Key == "bandit_spear_a" ? armoredViewGuid : defaultViewGuid;
                r.Npcs[spec.NpcGuid] = new PreflightNpcInfo
                {
                    Guid = spec.NpcGuid,
                    Name = spec.NpcAssetName,
                    IsHumanoid = true,
                    EntityGuid = spec.EntityGuid,
                    ControllerGuid = spec.ControllerGuid,
                    ViewDataOverrideGuid = viewOverride,
                    TeamGuid = 12345L,
                };

                long ctrlAction = ++actionBase;
                long weaponAction = ++actionBase;
                long followupAction = ++actionBase;

                r.Controllers[spec.ControllerGuid] = new PreflightControllerInfo
                {
                    Guid = spec.ControllerGuid,
                    Name = "ctrl_" + spec.Key,
                    IsHumanoid = true,
                    MainWeaponGuid = spec.MainWeaponGuid,
                    OffhandWeaponGuid = spec.OffhandWeaponGuid,
                    ActionGuids = new[] { ctrlAction },
                };

                r.Weapons[spec.MainWeaponGuid] = new PreflightWeaponInfo
                {
                    Guid = spec.MainWeaponGuid,
                    Name = "main_" + spec.Key,
                    WeaponColliderDataGuid = weaponColliderDataGuid,
                    ActionGuids = new[] { weaponAction },
                };
                if (spec.OffhandWeaponGuid > 0)
                {
                    r.Weapons[spec.OffhandWeaponGuid] = new PreflightWeaponInfo
                    {
                        Guid = spec.OffhandWeaponGuid,
                        Name = "off_" + spec.Key,
                        WeaponColliderDataGuid = weaponColliderDataGuid,
                        ActionGuids = Array.Empty<long>(),
                    };
                }

                r.Actions[ctrlAction] = new PreflightActionInfo { Guid = ctrlAction, Name = "idle_" + spec.Key };
                r.Actions[weaponAction] = new PreflightActionInfo
                {
                    Guid = weaponAction,
                    Name = "attack_" + spec.Key,
                    FollowupActionGuids = new[] { followupAction },
                    ProjectileGuids = spec.Key == "bandit_bow" ? new[] { bowProjectileGuid } : Array.Empty<long>(),
                    WeaponColliders = new[] { new PreflightColliderRef(colliderIdGuid, isOptional: false) },
                };
                r.Actions[followupAction] = new PreflightActionInfo
                {
                    Guid = followupAction,
                    Name = "combo_" + spec.Key,
                    WeaponColliders = new[] { new PreflightColliderRef(colliderIdGuid, isOptional: false) },
                };
            }
            return r;
        }

        private static void TestCandidatePreflightEnginePositiveAndNegative()
        {
            var healthy = BuildHealthyBatch1Reader();
            foreach (CandidateSpec spec in CandidateRegistry.Candidates)
            {
                PreflightResult res = CandidatePreflightEngine.Verify(spec, healthy);
                Check(res.Passed && res.FailedStage == PreflightStage.None && res.CheckedActions >= 3 && res.CheckedFollowups >= 1 && res.CheckedColliders >= 2,
                    "preflight passes full chain for " + spec.Key + " (actions=" + res.CheckedActions + ", colliders=" + res.CheckedColliders + ")");
                string logLine = CandidatePreflightFormatter.FormatStructuredLog("preflight", res);
                Check(logLine.Contains("key=" + spec.Key, StringComparison.Ordinal) &&
                      logLine.Contains("npc=" + spec.NpcAssetName + ":" + spec.NpcGuid, StringComparison.Ordinal) &&
                      logLine.Contains("view=", StringComparison.Ordinal) &&
                      logLine.Contains("avatar=humanoidAvatar", StringComparison.Ordinal) &&
                      logLine.Contains("costume=", StringComparison.Ordinal) &&
                      logLine.Contains("result=pass", StringComparison.Ordinal) &&
                      logLine.Contains("reason=ok", StringComparison.Ordinal),
                    "structured log emits required fields for " + spec.Key);
            }

            CandidateRegistry.TryGetByKey("bandit_bow", out var bow);
            Check(CandidatePreflightEngine.Verify(bow, healthy).CheckedProjectiles == 1,
                "bandit_bow preflight verifies projectile dependency");

            // Negative 1: Wrong root prefab
            var wrongRootReader = BuildHealthyBatch1Reader();
            CandidateRegistry.TryGetByKey("bandit_spear_a", out var spear);
            wrongRootReader.Views[70002L] = new PreflightViewInfo
            {
                ViewGuid = 70002L,
                ExistsInSimulation = true,
                WrapperLoaded = true,
                PrefabResolved = true,
                PrefabName = "humanoidEnemyViewBase", // expected humanoidEnemyViewBaseArmoredVariant
                AvatarName = "humanoidAvatar",
                CostumeSummary = "items=4,var=1",
                CostumeVariation = 1,
                CostumeWearableCount = 4,
            };
            var wrongRootRes = CandidatePreflightEngine.Verify(spear, wrongRootReader);
            Check(!wrongRootRes.Passed && wrongRootRes.FailedStage == PreflightStage.View && wrongRootRes.Reason.Contains("wrong-view-prefab-root"),
                "negative: preflight rejects wrong view prefab root on bandit_spear_a");

            // Negative 1b: Wrong Avatar child node on warm pool RootInstance
            var wrongAvatarReader = BuildHealthyBatch1Reader();
            wrongAvatarReader.Views[70002L] = new PreflightViewInfo
            {
                ViewGuid = 70002L,
                ExistsInSimulation = true,
                WrapperLoaded = true,
                PrefabResolved = true,
                PrefabName = "humanoidEnemyViewBaseArmoredVariant",
                AvatarName = "wrongAvatar",
                CostumeSummary = "items=4,var=1",
                CostumeVariation = 1,
                CostumeWearableCount = 4,
                ActiveSubNodeNames = new[] { "wrongAvatar" },
            };
            var wrongAvatarRes = CandidatePreflightEngine.Verify(spear, wrongAvatarReader);
            Check(!wrongAvatarRes.Passed && wrongAvatarRes.FailedStage == PreflightStage.View && wrongAvatarRes.Reason.Contains("wrong-avatar"),
                "negative: preflight rejects wrong avatar node name on warm pool RootInstance");

            // Negative 2: Wrong costume variation
            var wrongVarReader = BuildHealthyBatch1Reader();
            wrongVarReader.Views[70002L] = new PreflightViewInfo
            {
                ViewGuid = 70002L,
                ExistsInSimulation = true,
                WrapperLoaded = true,
                PrefabResolved = true,
                PrefabName = "humanoidEnemyViewBaseArmoredVariant",
                AvatarName = "humanoidAvatar",
                CostumeSummary = "items=4,var=-1",
                CostumeVariation = -1, // expected 1
                CostumeWearableCount = 4,
            };
            var wrongVarRes = CandidatePreflightEngine.Verify(spear, wrongVarReader);
            Check(!wrongVarRes.Passed && wrongVarRes.FailedStage == PreflightStage.View && wrongVarRes.Reason.Contains("wrong-costume-variation"),
                "negative: preflight rejects wrong costume variation on bandit_spear_a");

            // Negative 2b: Empty costume wearables on Humanoid
            var emptyCostumeReader = BuildHealthyBatch1Reader();
            emptyCostumeReader.Views[70002L] = new PreflightViewInfo
            {
                ViewGuid = 70002L,
                ExistsInSimulation = true,
                WrapperLoaded = true,
                PrefabResolved = true,
                PrefabName = "humanoidEnemyViewBaseArmoredVariant",
                AvatarName = "humanoidAvatar",
                CostumeSummary = "items=0,sets=0,var=1",
                CostumeVariation = 1,
                CostumeWearableCount = 0,
            };
            var emptyCostumeRes = CandidatePreflightEngine.Verify(spear, emptyCostumeReader);
            Check(!emptyCostumeRes.Passed && emptyCostumeRes.FailedStage == PreflightStage.View && emptyCostumeRes.Reason.Contains("humanoid-empty-costume-wearables"),
                "negative: preflight rejects empty costume wearables on Humanoid");

            // Negative 3: Missing follow-up action
            var missingFollowupReader = BuildHealthyBatch1Reader();
            CandidateRegistry.TryGetByKey("bandit_axe_a", out var axe);
            long axeWeaponAction = missingFollowupReader.Weapons[axe.MainWeaponGuid].ActionGuids[0];
            long axeFollowup = missingFollowupReader.Actions[axeWeaponAction].FollowupActionGuids[0];
            missingFollowupReader.Actions.Remove(axeFollowup);
            var missingFollowupRes = CandidatePreflightEngine.Verify(axe, missingFollowupReader);
            Check(!missingFollowupRes.Passed && missingFollowupRes.FailedStage == PreflightStage.Followups,
                "negative: preflight rejects missing follow-up action");

            // Negative 4: Missing projectile
            var missingProjReader = BuildHealthyBatch1Reader();
            missingProjReader.Projectiles.Clear();
            var missingProjRes = CandidatePreflightEngine.Verify(bow, missingProjReader);
            Check(!missingProjRes.Passed && missingProjRes.FailedStage == PreflightStage.Projectiles,
                "negative: preflight rejects missing projectile");

            // Negative 5: Missing non-optional weapon collider ID
            var missingColliderReader = BuildHealthyBatch1Reader();
            missingColliderReader.WeaponColliders[82001L].Clear();
            var missingColliderRes = CandidatePreflightEngine.Verify(axe, missingColliderReader);
            Check(!missingColliderRes.Passed && missingColliderRes.FailedStage == PreflightStage.Colliders,
                "negative: preflight rejects missing non-optional weapon collider ID");

            // Negative 6: Missing Hit/Death resolver reaction
            var missingHitReader = BuildHealthyBatch1Reader();
            missingHitReader.Actions.Remove(81001L);
            var missingHitRes = CandidatePreflightEngine.Verify(axe, missingHitReader);
            Check(!missingHitRes.Passed && missingHitRes.FailedStage == PreflightStage.HitDeath,
                "negative: preflight rejects missing default hit reaction");

            // Negative 7: Stripped spawn minion
            var strippedSpawnReader = BuildHealthyBatch1Reader();
            strippedSpawnReader.Actions[axeWeaponAction] = new PreflightActionInfo
            {
                Guid = axeWeaponAction,
                Name = "bad_spawn_minion",
                SpawnMinions = new[] { new PreflightSpawnMinionRef(64114430064722272L, 0L) },
            };
            var strippedSpawnRes = CandidatePreflightEngine.Verify(axe, strippedSpawnReader);
            Check(!strippedSpawnRes.Passed && strippedSpawnRes.FailedStage == PreflightStage.Spawns,
                "negative: preflight rejects stripped minion spawn reference");
        }

        private static void TestCandidateSandboxStateMachineGatesAndLifecycle()
        {
            var sm = new CandidateSandboxStateMachine();
            var gamePtr = new IntPtr(0x1000);
            var storagePtr = new IntPtr(0x2000);
            sm.ResetForNewSession(1L, gamePtr, storagePtr);

            var confirmedCtx = new CandidateSessionContext(
                isConfirmedReady: true,
                isOfflineSolo: true,
                isVerifiedFrame: true,
                playerConnectedCount: 1,
                sessionGeneration: 1L,
                gamePointer: gamePtr,
                storagePointer: storagePtr);

            // Negative 1: pending (not confirmed ready) must be rejected even if offline
            var pendingCtx = new CandidateSessionContext(false, true, true, 1, 1L, gamePtr, storagePtr);
            Check(!sm.TryBeginConsumeRequest(new CandidateSimRequest(1L, CandidateRequestKind.SoloSpawn, "bandit_axe_a", 1L), pendingCtx, out string rPending)
                && rPending == "excavation-mode-not-confirmed-ready",
                "negative: state machine rejects ExcavationMode pending session");

            // Negative 2: multiplayer rejected
            var mpCtx = new CandidateSessionContext(true, false, true, 2, 1L, gamePtr, storagePtr);
            Check(!sm.TryBeginConsumeRequest(new CandidateSimRequest(2L, CandidateRequestKind.SoloSpawn, "bandit_axe_a", 1L), mpCtx, out string rMp)
                && rMp == "non-offline-or-multiplayer-blocked",
                "negative: state machine rejects multiplayer/online session");

            // Negative 3: unverified frame rejected
            var unverifiedCtx = new CandidateSessionContext(true, true, false, 1, 1L, gamePtr, storagePtr);
            Check(!sm.TryBeginConsumeRequest(new CandidateSimRequest(3L, CandidateRequestKind.SoloSpawn, "bandit_axe_a", 1L), unverifiedCtx, out string rUnv)
                && rUnv == "unverified-frame-blocked",
                "negative: state machine rejects unverified frame");

            // Negative 4: cross-world stale generation & mismatched storage pointer rejected
            Check(!sm.TryBeginConsumeRequest(new CandidateSimRequest(4L, CandidateRequestKind.SoloSpawn, "bandit_axe_a", 99L), confirmedCtx, out string rGen)
                && rGen == "session-generation-mismatch",
                "negative: state machine rejects stale session generation");
            var wrongWorldCtx = new CandidateSessionContext(true, true, true, 1, 1L, gamePtr, new IntPtr(0x9999));
            Check(!sm.TryBeginConsumeRequest(new CandidateSimRequest(5L, CandidateRequestKind.SoloSpawn, "bandit_axe_a", 1L), wrongWorldCtx, out string rCross)
                && rCross == "cross-world-storage-pointer-mismatch",
                "negative: state machine rejects cross-world storage pointer mismatch");

            // Positive: single consumption + solo spawn + solo-1 cap + derivative tracking + isolated clear
            var req6 = new CandidateSimRequest(6L, CandidateRequestKind.SoloSpawn, "bandit_axe_a", 1L);
            Check(sm.TryBeginConsumeRequest(req6, confirmedCtx, out _), "confirmed-ready offline solo request succeeds once");
            Check(!sm.TryBeginConsumeRequest(req6, confirmedCtx, out string rDup) && rDup == "request-already-consumed",
                "negative: single-consumption rejects duplicate request ID");

            Check(sm.RecordSoloSpawned("bandit_axe_a", 1L, 50001UL), "RecordSoloSpawned tracks primary entity 50001");
            Check(sm.GetState("bandit_axe_a") == "solo_active", "candidate state becomes solo_active");

            // Negative: solo cap > 1 rejected while active
            Check(!sm.TryBeginConsumeRequest(new CandidateSimRequest(7L, CandidateRequestKind.SoloSpawn, "bandit_bow", 1L), confirmedCtx, out string rCap)
                && rCap == "solo-active-cap-reached",
                "negative: state machine enforces max 1 active solo candidate");

            // Track derivative & ensure isolated clear only returns tracked entities (never native 99999)
            Check(sm.RecordDerivativeEntity(50002UL), "RecordDerivativeEntity tracks derivative 50002");
            Check(sm.IsTrackedEntity(50001UL) && sm.IsTrackedEntity(50002UL) && !sm.IsTrackedEntity(99999UL),
                "IsTrackedEntity isolates tracked primary/derivatives from native entity 99999");

            ulong[] toClear = sm.TakeEntitiesToClear(out string clearedKey);
            Check(clearedKey == "bandit_axe_a" && toClear.Length == 2 && toClear[0] == 50002UL && toClear[1] == 50001UL,
                "TakeEntitiesToClear destroys derivative + primary only");
            Check(sm.GetState("bandit_axe_a") == "solo_cleared" && !sm.HasAnyActiveSolo,
                "negative: early TakeEntitiesToClear while alive marks solo_cleared (not solo_passed) and releases solo slot");

            // Next candidate can now spawn and complete via death prune
            Check(sm.TryBeginConsumeRequest(new CandidateSimRequest(8L, CandidateRequestKind.SoloSpawn, "bandit_bow", 1L), confirmedCtx, out _),
                "solo slot available for bandit_bow after clear");
            Check(sm.RecordSoloSpawned("bandit_bow", 1L, 60001UL), "RecordSoloSpawned tracks bandit_bow");
            Check(sm.PruneAndCheckSoloCompleted(id => id != 60001UL, id => id != 60001UL, out string completedKey) && completedKey == "bandit_bow",
                "PruneAndCheckSoloCompleted marks solo_passed when primary dies/despawns");
        }
    }
}
