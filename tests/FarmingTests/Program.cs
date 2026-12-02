using System;
using System.Collections.Generic;
using System.Linq;
using Farming;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool condition, string message)
    {
        if (condition)
        {
            ++_passed;
        }
        else
        {
            ++_failed;
            Console.WriteLine("FAIL: " + message);
        }
    }

    private static int Main()
    {
        Check(FarmingMod.Main() == 0, "isolated farming runtime scenarios");
        Check(FarmingPolicy.Version == "0.1.0-combo.20261203-1", "ticket version");
        Check(FarmingPolicy.Hooks.Length == 6 && FarmingPolicy.RuntimeCalls.Length == 16 && FarmingPolicy.LayoutFields.Length == 23, "audited hook, runtime call and field contracts");
        TestSeedAndCropCatalog();
        TestStrippedExclusion();
        TestToolMappingsAndPrefabGuids();
        TestGrowthMultiplierClamping();
        TestGridAndSpawnGeometry();
        TestHotkeyParsingAndEdgeDetector();
        TestSpawnSafetyGate();
        TestStarterGrantState();
        TestGrinnichShopTables();

        Console.WriteLine($"FarmingTests: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestSeedAndCropCatalog()
    {
        Check(FarmingPolicy.Version == "0.1.0-combo.20261203-1", "T-101 receipt version");
        Check(FarmingPolicy.Seeds.Length == 11, "exact 11 native seeds defined");
        Check(FarmingPolicy.Crops.Length == 3, "exact 3 native crops defined");

        var seedGuids = new HashSet<long>();
        var seedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in FarmingPolicy.Seeds)
        {
            Check(s.SeedGuid > 0, $"seed {s.Key} has positive native GUID");
            Check(seedGuids.Add(s.SeedGuid), $"seed GUID unique: {s.SeedGuid}");
            Check(seedKeys.Add(s.Key), $"seed key unique: {s.Key}");
            Check(FarmingPolicy.IsKnownCropGuid(s.CropGuid), $"seed {s.Key} references known crop {s.CropGuid}");
            Check(!string.IsNullOrWhiteSpace(s.NameEn) && !string.IsNullOrWhiteSpace(s.NameZh), $"seed {s.Key} has EN and ZH names");
            Check(s.ShopStackCount >= 1, $"seed {s.Key} shop stack positive");
        }

        var cropGuids = new HashSet<long>();
        foreach (var c in FarmingPolicy.Crops)
        {
            Check(c.CropGuid > 0, $"crop {c.Key} has positive native GUID");
            Check(cropGuids.Add(c.CropGuid), $"crop GUID unique: {c.CropGuid}");
            Check(FarmingPolicy.IsKnownSeedGuid(c.SeedGuid), $"crop {c.Key} SeedGuid {c.SeedGuid} is in Seeds");
            Check(c.HarvestedItemGuid > 0 && c.HarvestActionGuid > 0, $"crop {c.Key} harvest item/action non-zero");
            Check(c.HarvestQuantity >= 1, $"crop {c.Key} harvest quantity positive");
        }

        // Starter pack must contain potato, pumpkin, tomato.
        var starterKeys = FarmingPolicy.Seeds.Where(s => s.InStarterPack).Select(s => s.Key).OrderBy(k => k).ToArray();
        Check(starterKeys.SequenceEqual(new[] { "potato", "pumpkin", "tomato" }), "starter pack seeds are potato/pumpkin/tomato");

        // Tomato is repeatable (DestroyedWhenHarvested=false, qty=3); potato/pumpkin are single harvest.
        var tomato = FarmingPolicy.Crops.Single(c => c.Key == "tomato");
        Check(!tomato.DestroyedWhenHarvested && tomato.HarvestQuantity == 3, "tomato repeatable harvest x3");

        // Negative checks.
        Check(!FarmingPolicy.IsKnownSeedGuid(0), "negative: 0 is not a known seed");
        Check(!FarmingPolicy.IsKnownSeedGuid(FarmingPolicy.FarmHoeItemGuid), "negative: custom hoe is not a native seed");
        Check(!FarmingPolicy.IsKnownCropGuid(999999999L), "negative: bogus GUID is not a known crop");
    }

    private static void TestStrippedExclusion()
    {
        var stripped = new HashSet<long>(FarmingPolicy.KnownStrippedGuids);
        Check(stripped.Count > 0, "reference stripped GUID list non-empty");

        var allFarmingGuids = new HashSet<long>();
        foreach (var s in FarmingPolicy.Seeds)
        {
            Check(!stripped.Contains(s.SeedGuid), $"seed {s.Key} not stripped");
            Check(allFarmingGuids.Add(s.SeedGuid), $"global unique seed {s.Key}");
        }
        foreach (var c in FarmingPolicy.Crops)
        {
            Check(!stripped.Contains(c.CropGuid), $"crop {c.Key} not stripped");
            Check(allFarmingGuids.Add(c.CropGuid), $"global unique crop {c.Key}");
        }
        foreach (var t in FarmingPolicy.CustomTools)
        {
            Check(!stripped.Contains(t.ItemGuid), $"tool {t.Key} not stripped");
            Check(allFarmingGuids.Add(t.ItemGuid), $"global unique tool item {t.Key}");
            Check(allFarmingGuids.Add(t.ItemDataGuid), $"global unique tool ItemData {t.Key}");
        }
        foreach (long core in new[]
        {
            FarmingPolicy.FarmableGroundDataGuid,
            FarmingPolicy.FarmingPlayerControllerPluginGuid,
            FarmingPolicy.HoeToolUseActionGuid,
            FarmingPolicy.WateringCanToolUseActionGuid,
            FarmingPolicy.RefillWateringCanActionGuid,
            FarmingPolicy.RefillWateringCanFromWellActionGuid,
            FarmingPolicy.GenericPlantSeedActionGuid,
            FarmingPolicy.CopperShovelTemplateGuid,
        })
        {
            Check(!stripped.Contains(core), $"core GUID {core} not stripped");
            Check(allFarmingGuids.Add(core), $"global unique core GUID {core}");
        }

        // Negative proof: a stripped GUID fails the check if tested against the stripped set.
        Check(stripped.Contains(1058171437415247066L), "negative control: known stripped boleinPolearm is detected");
    }

    private static void TestToolMappingsAndPrefabGuids()
    {
        Check(FarmingPolicy.CustomTools.Length == 2, "two custom tools: hoe and watering can");

        var hoe = FarmingPolicy.FindCustomTool(FarmingPolicy.FarmHoeItemGuid);
        Check(hoe != null && hoe.Key == "farm_hoe", "hoe lookup by ItemGuid");
        Check(hoe != null && !hoe.IsWateringCan && hoe.ToolType == 6 && hoe.FarmToolType == 0 &&
              hoe.UseActionGuid == FarmingPolicy.HoeToolUseActionGuid, "hoe maps to ToolType.Hoe(6), FarmToolType.Hoe(0) and hoeToolUseActionData");

        var can = FarmingPolicy.FindCustomTool(FarmingPolicy.WateringCanItemGuid);
        Check(can != null && can.Key == "watering_can", "watering can lookup by ItemGuid");
        Check(can != null && can.IsWateringCan && can.ToolType == 5 && can.FarmToolType == 1 &&
              can.UseActionGuid == FarmingPolicy.WateringCanToolUseActionGuid, "watering can maps to ToolType.WateringCan(5), FarmToolType.WateringCan(1) and wateringCanToolUseData");

        Check(FarmingPolicy.FindCustomTool(FarmingPolicy.CopperShovelTemplateGuid) == null, "negative: shipped shovel is not a custom tool");
        Check(!FarmingPolicy.IsCustomToolGuid(FarmingPolicy.Seeds[0].SeedGuid), "negative: seed is not a custom tool");

        // Verify exact byte-layout conversion against shipped copperShovel from public 22928553.
        Check(FarmingPolicy.TryParsePooledPrefabGuid("597e86055659e4341908bc819690998c", out ulong sd1, out ulong sd2) &&
              sd1 == 16443863081190065669UL && sd2 == 10131287812842719257UL,
            "PooledPrefabGuid parser matches shipped copperShovel m_data1/m_data2 byte-for-byte");

        Check(FarmingPolicy.TryParsePooledPrefabGuid(FarmingPolicy.OakHoePrefabGuidHex, out ulong hd1, out ulong hd2) &&
              (hd1 != 0 || hd2 != 0), "oakHoeView prefab GUID parses cleanly");
        Check(FarmingPolicy.TryParsePooledPrefabGuid(FarmingPolicy.CopperWateringCanPrefabGuidHex, out ulong wd1, out ulong wd2) &&
              (wd1 != 0 || wd2 != 0) && (wd1 != hd1 || wd2 != hd2), "copperWateringCanView prefab GUID parses distinctly");

        // Negative prefab GUID inputs.
        Check(!FarmingPolicy.TryParsePooledPrefabGuid("", out _, out _), "negative: empty prefab hex fails");
        Check(!FarmingPolicy.TryParsePooledPrefabGuid("not-a-guid", out _, out _), "negative: invalid prefab hex fails");
        Check(!FarmingPolicy.TryParsePooledPrefabGuid("00000000000000000000000000000000", out _, out _), "negative: all-zero prefab hex fails");
    }

    private static void TestGrowthMultiplierClamping()
    {
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(12.0f) - 12.0f) < 1e-5f, "normal growth multiplier preserved");
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(0.1f) - 0.1f) < 1e-5f, "min growth multiplier 0.1 preserved");
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(100.0f) - 100.0f) < 1e-5f, "max growth multiplier 100 preserved");

        // Negative / out-of-range inputs clamped.
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(0f) - 0.1f) < 1e-5f, "zero clamped to 0.1");
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(-5f) - 0.1f) < 1e-5f, "negative clamped to 0.1");
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(999f) - 100.0f) < 1e-5f, "huge clamped to 100");
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(float.NaN) - FarmingPolicy.DefaultGrowthMultiplier) < 1e-5f, "NaN falls back to default");
        Check(Math.Abs(FarmingPolicy.ClampGrowthMultiplier(float.PositiveInfinity) - FarmingPolicy.DefaultGrowthMultiplier) < 1e-5f, "Infinity falls back to default");

        Check(FarmingPolicy.GrowthMultiplierToFpRaw(1.0f) == 65536L, "1.0x -> FP raw 65536");
        Check(FarmingPolicy.GrowthMultiplierToFpRaw(12.0f) == 12L * 65536L, "12.0x -> FP raw 786432");
    }

    private static void TestGridAndSpawnGeometry()
    {
        Check(FarmingPolicy.ClampGridDimension(0) == 1, "grid dim 0 clamped to 1");
        Check(FarmingPolicy.ClampGridDimension(-3) == 1, "grid dim negative clamped to 1");
        Check(FarmingPolicy.ClampGridDimension(99) == 6, "grid dim 99 clamped to 6");
        Check(FarmingPolicy.ClampGridDimension(4) == 4, "grid dim 4 preserved");

        Check(Math.Abs(FarmingPolicy.ClampSpawnDistance(0.1f) - 1.0f) < 1e-5f, "spawn dist min clamp");
        Check(Math.Abs(FarmingPolicy.ClampSpawnDistance(20f) - 5.0f) < 1e-5f, "spawn dist max clamp");
        Check(Math.Abs(FarmingPolicy.ClampSpawnDistance(float.NaN) - FarmingPolicy.DefaultSpawnDistance) < 1e-5f, "spawn dist NaN fallback");

        var one = FarmingPolicy.BuildTileOffsets(1, 1);
        Check(one.Length == 1 && Math.Abs(one[0].X) < 1e-9 && Math.Abs(one[0].Z) < 1e-9, "1x1 tile centered at origin");

        var grid = FarmingPolicy.BuildTileOffsets(3, 3, 1.25);
        Check(grid.Length == 9, "3x3 grid yields 9 tiles");
        Check(Math.Abs(grid[4].X) < 1e-9 && Math.Abs(grid[4].Z) < 1e-9, "3x3 center tile at (0,0)");
        Check(Math.Abs(grid[0].X + 1.25) < 1e-9 && Math.Abs(grid[0].Z + 1.25) < 1e-9, "3x3 corner 0 at (-1.25,-1.25)");
        Check(Math.Abs(grid[8].X - 1.25) < 1e-9 && Math.Abs(grid[8].Z - 1.25) < 1e-9, "3x3 corner 8 at (+1.25,+1.25)");

        // Clamping oversized grid prevents runaway allocations.
        var clamped = FarmingPolicy.BuildTileOffsets(50, 50, -2.0);
        Check(clamped.Length == 36, "oversized grid clamped to 6x6 = 36 tiles with safe default patchSize");
    }

    private static void TestHotkeyParsingAndEdgeDetector()
    {
        Check(FarmingPolicy.ParseHotkeyVk("F9") == 0x78, "F9 -> 0x78");
        Check(FarmingPolicy.ParseHotkeyVk("f1") == 0x70, "f1 -> 0x70");
        Check(FarmingPolicy.ParseHotkeyVk("F12") == 0x7B, "F12 -> 0x7B");
        Check(FarmingPolicy.ParseHotkeyVk("0x77") == 0x77, "hex 0x77 -> 0x77");
        Check(FarmingPolicy.ParseHotkeyVk("120") == 120, "decimal 120 -> 0x78");
        Check(FarmingPolicy.ParseHotkeyVk("F99") == FarmingPolicy.DefaultHotkeyVk, "negative: F99 falls back to F9");
        Check(FarmingPolicy.ParseHotkeyVk("invalid") == FarmingPolicy.DefaultHotkeyVk, "negative: garbage falls back to F9");
        Check(FarmingPolicy.ParseHotkeyVk("") == FarmingPolicy.DefaultHotkeyVk, "negative: empty falls back to F9");

        var edge = new HotkeyEdgeDetector(cooldownSeconds: 0.75);
        // Unfocused press never triggers.
        Check(!edge.Update(windowFocused: false, keyDown: true, nowSeconds: 1.0), "unfocused press rejected");
        // Focused rising edge triggers once.
        Check(edge.Update(windowFocused: true, keyDown: true, nowSeconds: 1.1), "focused rising edge triggers");
        // Holding key does NOT re-trigger.
        Check(!edge.Update(windowFocused: true, keyDown: true, nowSeconds: 2.0), "held key does not re-trigger");
        // Release then quick press inside cooldown is rejected.
        Check(!edge.Update(windowFocused: true, keyDown: false, nowSeconds: 1.3), "key release returns false");
        Check(!edge.Update(windowFocused: true, keyDown: true, nowSeconds: 1.5), "press within cooldown rejected");
        // Release and press after cooldown triggers.
        Check(!edge.Update(windowFocused: true, keyDown: false, nowSeconds: 1.6), "second release returns false");
        Check(edge.Update(windowFocused: true, keyDown: true, nowSeconds: 2.0), "press after cooldown triggers");
        // Focus loss resets state cleanly.
        Check(!edge.Update(windowFocused: false, keyDown: true, nowSeconds: 3.0), "focus loss returns false");
        Check(edge.Update(windowFocused: true, keyDown: true, nowSeconds: 3.1), "fresh focused press after focus loss triggers");
    }

    private static void TestSpawnSafetyGate()
    {
        Check(!FarmingPolicy.CanSpawnPlotNow(true, true, null, false, true), "unknown trial blocks spawn");
        Check(!FarmingPolicy.CanSpawnPlotNow(true, true, false, null, true), "unknown combat blocks spawn");
        Check(FarmingPolicy.CanSpawnPlotNow(true, true, false, false, true), "offline peaceful hero allowed");
        Check(!FarmingPolicy.CanSpawnPlotNow(true, false, false, false, true), "online blocked when singleplayerOnly=true");
        Check(!FarmingPolicy.CanSpawnPlotNow(true, null, false, false, true), "undecided session blocked when singleplayerOnly=true");
        Check(FarmingPolicy.CanSpawnPlotNow(false, false, false, false, true), "online allowed only when singleplayerOnly=false");
        Check(!FarmingPolicy.CanSpawnPlotNow(true, true, true, false, true), "Crucible area blocked");
        Check(!FarmingPolicy.CanSpawnPlotNow(true, true, false, true, true), "in-combat blocked");
        Check(!FarmingPolicy.CanSpawnPlotNow(true, true, false, false, false), "missing hero blocked");
    }

    private static void TestStarterGrantState()
    {
        Check(FarmingPolicy.ShouldGrantStarterPack("HeroA", "heroa", ""), "case-insensitive grant match");
        Check(!FarmingPolicy.ShouldGrantStarterPack("HeroA", "HeroB", ""), "wrong character rejected");
        Check(!FarmingPolicy.ShouldGrantStarterPack("", "HeroA", ""), "empty target rejected");
        Check(!FarmingPolicy.ShouldGrantStarterPack("HeroA", "HeroA", "HeroB, HeroA"), "already granted rejected");

        string updated = FarmingPolicy.AddGrantedCharacter("HeroB", "HeroA");
        Check(updated == "HeroB,HeroA", "AddGrantedCharacter appends");
        Check(FarmingPolicy.AddGrantedCharacter(updated, "heroa") == "HeroB,HeroA", "AddGrantedCharacter is idempotent");
    }

    private static void TestGrinnichShopTables()
    {
        Check(FarmingPolicy.GrinnichStockTables.Length == 6, "Grinnich has 6 stock tables L1..L6");
        Check(FarmingPolicy.GrinnichRestockActivities.Length == 6, "Grinnich has 6 restock activities L1..L6");
        Check(FarmingPolicy.GrinnichStockTables.Select(x => x.TableGuid).Distinct().Count() == 6, "Grinnich stock table GUIDs unique");
        Check(FarmingPolicy.GrinnichRestockActivities.Select(x => x.ActivityGuid).Distinct().Count() == 6, "Grinnich activity GUIDs unique");
    }
}
