using System;
using System.Collections.Generic;
using CrucibleUnlock;

internal static class FourthTrialOpeningConfigTests
{
    private static int _checks;

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL (FourthTrialOpeningConfigTests): " + label);
        _checks++;
    }

    internal static void Run()
    {
        // 1. Default JSON serialization & round-trip parsing for excavation line.
        string excJson = FourthTrialOpeningConfigPolicy.SerializeDefaultJson(defaultToKeepers: false);
        var excCfg = FourthTrialOpeningConfigPolicy.ParseJson(excJson, defaultToKeepers: false, out string warn2);
        Check(warn2 == null && excCfg.Enabled && excCfg.Preset == "broken_vow" && !excCfg.IncludeBrokenVow,
            "excavation default JSON round-trips cleanly");

        // 2. Flexible Int64 parsing (hex, decimal string, number).
        string hexJson = @"{
            ""preset"": ""custom"",
            ""include_broken_vow"": false,
            ""donor_nugget_guid"": ""1895530167724632230"",
            ""members"": [
                {
                    ""npc_guid"": ""0xC000543137350001"",
                    ""fallback_npc_guid"": 1782536985815069009,
                    ""display_name_zh"": ""飞翼母虫"",
                    ""display_name_en"": ""The Winged Mother"",
                    ""health_multiplier"": 1.5
                }
            ]
        }";
        var hexCfg = FourthTrialOpeningConfigPolicy.ParseJson(hexJson, defaultToKeepers: false, out string warnHex);
        Check(warnHex == null && hexCfg.Members.Count == 1 &&
            hexCfg.Members[0].NpcGuid == unchecked((long)0xC000543137350001UL) &&
            hexCfg.Members[0].FallbackNpcGuid == 1782536985815069009L &&
            Math.Abs(hexCfg.Members[0].HealthMultiplier - 1.5) < 1e-6,
            "hex and decimal string Int64 GUIDs parse cleanly");
        Check(!FlexibleInt64JsonConverter.TryParseInt64("0x 123", out _),
            "hex parser rejects whitespace after 0x prefix");

        // 3. Malformed JSON & multiplier clamping.
        var badCfg = FourthTrialOpeningConfigPolicy.ParseJson("{broken", defaultToKeepers: false, out string warnBad);
        Check(warnBad != null && badCfg.Preset == "broken_vow", "malformed JSON falls back to excavation default with warning");

        string clampJson = @"{ ""preset"": ""custom"", ""members"": [ { ""npc_guid"": 123, ""health_multiplier"": 9999, ""damage_multiplier"": -5 } ] }";
        var clampCfg = FourthTrialOpeningConfigPolicy.ParseJson(clampJson, defaultToKeepers: false, out string warnClamp);
        Check(warnClamp == null &&
            Math.Abs(clampCfg.Members[0].HealthMultiplier - 100.0) < 1e-6 &&
            Math.Abs(clampCfg.Members[0].DamageMultiplier - 0.05) < 1e-6,
            "extreme multipliers clamp into [0.05, 100.0]");

        // 4. Online safety & Keepers fallback when Keepers unavailable on excavation.
        var onlinePlan = FourthTrialOpeningConfigPolicy.ResolvePlan(
            hexCfg, isOffline: false, keepersAvailable: false, null, out string onlineNote);
        Check(onlinePlan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow &&
            onlinePlan.PlaylistPath == FourthTrialPolicy.Path &&
            onlinePlan.TotalFloorCount == 2 &&
            !string.IsNullOrEmpty(onlineNote),
            "non-offline game forces classic Broken Vow route");

        var keepersFallback = FourthTrialOpeningConfigPolicy.ResolvePlan(
            new FourthTrialOpeningConfig { Enabled = true, Preset = "keepers" },
            isOffline: true, keepersAvailable: false, null, out string keepersNote);
        Check(keepersFallback.RouteKind == FourthTrialRouteKind.ClassicBrokenVow && !string.IsNullOrEmpty(keepersNote),
            "keepers preset falls back to classic Broken Vow when keepers runtime unavailable");

        string excavationDefaultJson = FourthTrialOpeningConfigPolicy.SerializeDefaultJson(defaultToKeepers: true);
        var excavationDefaultCfg = FourthTrialOpeningConfigPolicy.ParseJson(excavationDefaultJson, defaultToKeepers: true, out string warnExcDefault);
        Check(warnExcDefault == null &&
            excavationDefaultCfg.SchemaVersion == FourthTrialOpeningConfigPolicy.CurrentSchemaVersion &&
            excavationDefaultCfg.Enabled &&
            excavationDefaultCfg.Preset == "winged_mother" &&
            excavationDefaultCfg.IncludeBrokenVow,
            "excavation default JSON sets schema_version=2, preset=winged_mother, include_broken_vow=true");

        var excavationDefaultPlan = FourthTrialOpeningConfigPolicy.ResolvePlan(
            excavationDefaultCfg, isOffline: true, keepersAvailable: true, null, out _);
        Check(excavationDefaultPlan.RouteKind == FourthTrialRouteKind.CustomBossRoom &&
            excavationDefaultPlan.CustomEncounterSpec != null &&
            excavationDefaultPlan.CustomEncounterSpec.Members.Length == 1 &&
            excavationDefaultPlan.CustomEncounterSpec.Members[0].NpcGuid == FourthTrialOpeningConfigPolicy.WingedMotherPrivateNpcGuid &&
            excavationDefaultPlan.CustomEncounterSpec.Members[0].FallbackNpcGuid == FourthTrialOpeningConfigPolicy.WingedMotherShippedNpcGuid &&
            excavationDefaultPlan.CustomEncounterSpec.HudMode == BossRoomHudMode.CustomSingleBar &&
            excavationDefaultPlan.IncludeBrokenVow &&
            excavationDefaultPlan.TotalFloorCount == 3,
            "excavation default config resolves to Winged Mother + Broken Vow 3-floor route");

        var explicitKeepersCfg = new FourthTrialOpeningConfig { SchemaVersion = 2, Enabled = true, Preset = "keepers", IncludeBrokenVow = true };
        var keepersPlan = FourthTrialOpeningConfigPolicy.ResolvePlan(
            explicitKeepersCfg, isOffline: true, keepersAvailable: true, null, out _);
        Check(keepersPlan.RouteKind == FourthTrialRouteKind.KeepersCouncil &&
            keepersPlan.PlaylistPath == FourthKeepersPolicy.Path &&
            keepersPlan.OpeningNuggetGuids.Length == 1 &&
            keepersPlan.OpeningNuggetGuids[0] == FourthKeepersPolicy.BossRoomNuggetGuid &&
            keepersPlan.IncludeBrokenVow &&
            keepersPlan.TotalFloorCount == 3,
            "explicit keepers preset resolves to KeepersCouncil + Broken Vow when keepers runtime available");

        string untouchedLegacyV1Json = @"{
            ""schema_version"": 1,
            ""enabled"": true,
            ""preset"": ""keepers"",
            ""include_broken_vow"": true,
            ""encounter_id"": """",
            ""donor_floor_guid"": 402881206395237272,
            ""donor_nugget_guid"": 1895530167724632230,
            ""donor_spawner_npc_guid"": 92273670,
            ""donor_zone_guid"": -874381071,
            ""custom_nugget_guid"": 0,
            ""hud_mode"": ""auto"",
            ""force_is_boss"": true,
            ""defer_boss_traces_until_all_dead"": true,
            ""members"": []
        }";
        Check(FourthTrialOpeningConfigPolicy.IsUntouchedLegacyKeepersDefaultJson(untouchedLegacyV1Json),
            "untouched legacy v1 keepers default JSON triggers one-time migration");
        Check(!FourthTrialOpeningConfigPolicy.IsUntouchedLegacyKeepersDefaultJson(untouchedLegacyV1Json.Replace("\"schema_version\": 1", "\"schema_version\": 2")),
            "explicit v2 keepers choice is never overwritten by migration");
        Check(!FourthTrialOpeningConfigPolicy.IsUntouchedLegacyKeepersDefaultJson(untouchedLegacyV1Json.Replace("\"include_broken_vow\": true", "\"include_broken_vow\": false")),
            "customized v1 keepers JSON (include_broken_vow=false) is never overwritten");
        Check(!FourthTrialOpeningConfigPolicy.IsUntouchedLegacyKeepersDefaultJson(untouchedLegacyV1Json.Replace("\"preset\": \"keepers\"", "\"preset\": \"darak\"")),
            "customized v1 darak JSON is never overwritten");
        Check(!FourthTrialOpeningConfigPolicy.IsUntouchedLegacyKeepersDefaultJson(untouchedLegacyV1Json.Replace("\"members\": []", "\"members\": [ { \"npc_guid\": 123 } ]")),
            "customized v1 members JSON is never overwritten");
        Check(!FourthTrialOpeningConfigPolicy.IsUntouchedLegacyKeepersDefaultJson("{invalid"),
            "invalid JSON is never treated as untouched legacy v1 default");

        // 5. Native BossRush presets.
        foreach (var nativeCase in new[]
        {
            (Preset: "warrick", Nugget: FourthTrialOpeningConfigPolicy.WarrickNuggetGuid),
            (Preset: "bloated_warrick", Nugget: FourthTrialOpeningConfigPolicy.BloatedWarrickNuggetGuid),
            (Preset: "darak", Nugget: FourthTrialOpeningConfigPolicy.DarakNuggetGuid),
            (Preset: "plagued_darak", Nugget: FourthTrialOpeningConfigPolicy.PlaguedDarakNuggetGuid),
            (Preset: "riven_twins", Nugget: FourthTrialOpeningConfigPolicy.RivenTwinsNuggetGuid),
            (Preset: "echo_knight", Nugget: FourthTrialOpeningConfigPolicy.EchoKnightNuggetGuid),
        })
        {
            var np = FourthTrialOpeningConfigPolicy.ResolvePlan(
                new FourthTrialOpeningConfig { Enabled = true, Preset = nativeCase.Preset, IncludeBrokenVow = true },
                isOffline: true, keepersAvailable: false, null, out _);
            Check(np.RouteKind == FourthTrialRouteKind.NativeBossNugget &&
                np.OpeningNuggetGuids.Length == 1 &&
                np.OpeningNuggetGuids[0] == nativeCase.Nugget &&
                np.IncludeBrokenVow &&
                np.TotalFloorCount == 3,
                "native boss preset " + nativeCase.Preset + " resolves to expected nugget + Broken Vow");
        }

        // 6. Winged Mother built-in preset.
        var wmPlan = FourthTrialOpeningConfigPolicy.ResolvePlan(
            new FourthTrialOpeningConfig { Enabled = true, Preset = "winged_mother", IncludeBrokenVow = true },
            isOffline: true, keepersAvailable: false, null, out _);
        Check(wmPlan.RouteKind == FourthTrialRouteKind.CustomBossRoom &&
            wmPlan.CustomEncounterSpec != null &&
            wmPlan.CustomEncounterSpec.Members.Length == 1 &&
            wmPlan.CustomEncounterSpec.Members[0].NpcGuid == FourthTrialOpeningConfigPolicy.WingedMotherPrivateNpcGuid &&
            wmPlan.CustomEncounterSpec.Members[0].FallbackNpcGuid == FourthTrialOpeningConfigPolicy.WingedMotherShippedNpcGuid &&
            wmPlan.CustomEncounterSpec.HudMode == BossRoomHudMode.CustomSingleBar &&
            wmPlan.IncludeBrokenVow &&
            wmPlan.TotalFloorCount == 3,
            "winged_mother preset builds single-bar custom BossC encounter with private+fallback GUIDs");

        // 7. Custom multi-member encounter & max-4 truncation.
        var multiCfg = new FourthTrialOpeningConfig
        {
            Enabled = true,
            Preset = "custom",
            IncludeBrokenVow = false,
            Members = new List<FourthTrialMemberConfig>
            {
                new FourthTrialMemberConfig { NpcGuid = 111L, DisplayNameEn = "Boss 1" },
                new FourthTrialMemberConfig { NpcGuid = 222L, DisplayNameEn = "Boss 2" },
                new FourthTrialMemberConfig { NpcGuid = 333L, DisplayNameEn = "Boss 3" },
                new FourthTrialMemberConfig { NpcGuid = 444L, DisplayNameEn = "Boss 4" },
                new FourthTrialMemberConfig { NpcGuid = 555L, DisplayNameEn = "Boss 5" }
            }
        };
        var multiPlan = FourthTrialOpeningConfigPolicy.ResolvePlan(multiCfg, isOffline: true, keepersAvailable: false, null, out string truncNote);
        Check(multiPlan.RouteKind == FourthTrialRouteKind.CustomBossRoom &&
            multiPlan.CustomEncounterSpec.Members.Length == 4 &&
            multiPlan.CustomEncounterSpec.HudMode == BossRoomHudMode.CustomMultiBar &&
            BossRoomEncounterPolicy.ValidateSpec(multiPlan.CustomEncounterSpec, out _) &&
            !string.IsNullOrEmpty(truncNote),
            "custom >4 members truncates to 4 and selects CustomMultiBar");

        // 8. Stat scaling & localized display name resolution.
        var statMember = new BossRoomMemberPlacement
        {
            NpcGuid = 1,
            HealthMultiplier = 2.0,
            DamageMultiplier = 1.25,
            PoiseDamageBonus = 0.5,
            PoiseDefenseBonus = 1.0,
            BuildupThresholdMultiplier = 2.0,
            DisplayNameZh = "飞翼母虫",
            DisplayNameEn = "The Winged Mother"
        };
        Check(BossRoomEncounterPolicy.ScaleCustomStatRaw(statMember, 0, 1000L) == 2000L, "health multiplier scales x2");
        Check(BossRoomEncounterPolicy.ScaleCustomStatRaw(statMember, 11, 400L) == 500L, "damage multiplier scales x1.25");
        Check(BossRoomEncounterPolicy.ScaleCustomStatRaw(statMember, 12, 65536L) == 98304L, "poise damage adds +0.5");
        Check(BossRoomEncounterPolicy.ScaleCustomStatRaw(statMember, 55, 65536L) == 131072L, "poise defense adds +1.0");
        Check(BossRoomEncounterPolicy.ScaleCustomStatRaw(statMember, 50, 65536L) == 131072L, "buildup threshold scales x2");
        Check(BossRoomEncounterPolicy.ResolveMemberDisplayName(statMember, "蜘蛛蝙蝠", "en-US") == "飞翼母虫", "zh label selects DisplayNameZh");
        Check(BossRoomEncounterPolicy.ResolveMemberDisplayName(statMember, "Spider Bat", "en-US") == "The Winged Mother", "en label selects DisplayNameEn");

        // 9. FourthTrialBossApi preset registry & subscriber exception isolation.
        FourthTrialBossApi.ClearRegisteredPresetsForTest();
        try
        {
            FourthTrialBossApi.RegisterPreset("plugin_boss", () => new FourthTrialOpeningConfig
            {
                Preset = "plugin_boss",
                EncounterId = "plugin-boss-id",
                DonorFloorGuid = unchecked((long)0xC000000000000099UL),
                Members = new List<FourthTrialMemberConfig>
                {
                    new FourthTrialMemberConfig { NpcGuid = 77777L, UseCustomPosition = false, X = 10.0 }
                }
            });
            var extPlan = FourthTrialOpeningConfigPolicy.ResolvePlan(
                new FourthTrialOpeningConfig { Enabled = true, Preset = "plugin_boss", IncludeBrokenVow = false },
                isOffline: true, keepersAvailable: false, FourthTrialBossApi.TryCreateRegisteredPreset, out _);
            Check(extPlan.RouteKind == FourthTrialRouteKind.CustomBossRoom &&
                extPlan.CustomEncounterSpec.Id == "plugin-boss-id" &&
                extPlan.OpeningFloorGuid == unchecked((long)0xC000000000000099UL) &&
                !extPlan.CustomEncounterSpec.Members[0].UseCustomPosition &&
                extPlan.CustomEncounterSpec.Members[0].NpcGuid == 77777L,
                "external preset registry resolves self-named custom encounter, private floor GUID, and explicit UseCustomPosition=false");

            var collisionPlan = FourthTrialOpeningConfigPolicy.ResolvePlan(
                new FourthTrialOpeningConfig
                {
                    Enabled = true,
                    Preset = "custom",
                    IncludeBrokenVow = true,
                    DonorNuggetGuid = FourthTrialOpeningConfigPolicy.ExecutionerNuggetGuid,
                    Members = new List<FourthTrialMemberConfig> { new FourthTrialMemberConfig { NpcGuid = 77777L } }
                },
                isOffline: true, keepersAvailable: false, null, out string collisionNote);
            Check(!collisionPlan.IncludeBrokenVow && !string.IsNullOrEmpty(collisionNote),
                "Broken Vow donor nugget disables extra Broken Vow floor to avoid collision");

            int secondCalled = 0;
            EventHandler<FourthTrialEncounterEventArgs> throwing = (_, _) => throw new InvalidOperationException("boom");
            EventHandler<FourthTrialEncounterEventArgs> healthy = (_, _) => secondCalled++;
            FourthTrialBossApi.BossesSpawned += throwing;
            FourthTrialBossApi.BossesSpawned += healthy;
            try
            {
                FourthTrialBossApi.NotifyPrepared(null, extPlan.CustomEncounterSpec, new[] { 77777L });
                FourthTrialBossApi.NotifySpawned(null, extPlan.CustomEncounterSpec, 9001UL, new[] { 12345UL }, new[] { 77777L });
                Check(secondCalled == 1 && FourthTrialBossApi.IsCustomOpeningBossActive && FourthTrialBossApi.IsManagedBossEntity(12345UL),
                    "BossApi isolates throwing subscriber and tracks managed entities");
                FourthTrialBossApi.NotifyBattleCleared(null, extPlan.CustomEncounterSpec, 9001UL);
                Check(!FourthTrialBossApi.IsCustomOpeningBossActive,
                    "BossApi NotifyBattleCleared marks active battle ended");
                FourthTrialBossApi.NotifyReset();
                Check(!FourthTrialBossApi.IsCustomOpeningBossActive && !FourthTrialBossApi.IsManagedBossEntity(12345UL),
                    "BossApi NotifyReset clears active state");
            }
            finally
            {
                FourthTrialBossApi.BossesSpawned -= throwing;
                FourthTrialBossApi.BossesSpawned -= healthy;
            }
        }
        finally
        {
            FourthTrialBossApi.ClearRegisteredPresetsForTest();
        }

        Console.WriteLine("PASS: " + _checks + " Fourth Trial external config & Boss API checks.");
    }
}
