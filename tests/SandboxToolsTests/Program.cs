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
            Check(SandboxToolsPolicy.Version == "0.1.0-combo.20261203-1", "preflight ticket version");
            Check(!Preflight.Policy.RuntimeTarget(true, false), "resolvable asset without storage cannot spawn");
            Check(!Preflight.Policy.RuntimeTarget(false, true), "orphaned storage entry cannot spawn");
            Check(Preflight.Policy.RuntimeTarget(true, true), "resolved and registered target can spawn");
            Check(Preflight.Policy.TargetFailure(0, true, "OverrideProjectile", (_, _) => throw new Exception()) == null,
                "zero override is not a missing projectile and never calls the resolver");
            Check(Preflight.Policy.TargetFailure(1517195206467649175, false, "SpawnEntity", (id, shot) =>
                id == 1517195206467649175 && !shot ? "storage missing" : null) == "SpawnEntity target=1517195206467649175 storage missing",
                "missing public staff prototype preserves field and GUID");
            Check(Preflight.Policy.TargetFailure(7, true, "ProjectileData", (_, _) => throw new InvalidOperationException()) ==
                "ProjectileData target=7 preflight read failed: InvalidOperationException", "read failure refuses and preserves target");
            Check(SandboxToolsPolicy.Version == "0.1.0-combo.20261203-1", "T-101 receipt version");
            TestScenicCatalogAndBounds();
            TestTimeScaleClampingAndAutoReset();
            Check(SandboxToolsPolicy.ToolVisible(false, true, 30, 0), "standalone visibility");
            Check(SandboxToolsPolicy.ToolVisible(true, false, 30, 29), "embedded draw heartbeat");
            Check(!SandboxToolsPolicy.ToolVisible(true, true, 30, 28), "registration and stale standalone window do not imply visible page");
            var actor = new Nrfw.ActorStamp(3, 11);
            Check(actor.Allows(actor, true, true), "live actor accepts verified offline request");
            Check(!actor.Allows(new(4, 11), true, true) && !actor.Allows(new(3, 12), true, true), "reject reused hero or changed role");
            Check(!actor.Allows(actor, false, true) && !actor.Allows(actor, true, false), "reject predicted or online");
            TestCheatRouterWhitelistAndLimits();
            TestPresetSpawningAndForwardMath();
            TestHotkeyParsingAndFocusEdgeStateMachine();
            TestSettingsNormalizationAndConflictGuard();
            TestBuildGuardValidation();
            TestHookPlanSafetyInvariants();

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
    }
}
