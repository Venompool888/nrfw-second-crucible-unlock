using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TownEconomy;

internal static class Program
{
    private static int _passed;

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        ++_passed;
    }

    private static int Main()
    {
        TestStrippedGuidsAndCatalogIntegrity();
        TestRingCatalogAndNegativeCases();
        TestUnreferencedEnchantmentsAndScaling();
        TestVendorTier4AndEmptyShelfGuards();
        TestLocalAvoidanceClamping();
        TestSoloSessionGuard();
        RuneIconTests.RunAll(Assert);

        Console.WriteLine("PASS: TownEconomyTests (" + _passed + " assertions passed)");
        return 0;
    }

    private static void TestStrippedGuidsAndCatalogIntegrity()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "stripped_guids_22928553.json");
        Assert(File.Exists(path), "stripped_guids_22928553.json must exist in test output directory");
        long[] strippedArr = JsonSerializer.Deserialize<long[]>(File.ReadAllText(path)) ?? Array.Empty<long>();
        var stripped = new HashSet<long>(strippedArr);
        Assert(stripped.Count == 4475, "expected 4475 stripped GUIDs for build 22928553, got " + stripped.Count);

        // Negative proof: known stripped GUID (boleinPolearm) must be flagged as stripped.
        const long KnownStrippedGuid = 1058171437415247066L;
        Assert(stripped.Contains(KnownStrippedGuid), "negative control: boleinPolearm must be inside stripped set");

        // All catalog GUIDs across Modules A & B must be positive and absent from the 4,475 stripped set.
        long[] catalogGuids = TownEconomyPolicy.AllReferencedCatalogGuids();
        Assert(catalogGuids.Length >= 120, "expected >= 120 unique catalog GUIDs, got " + catalogGuids.Length);
        foreach (long g in catalogGuids)
        {
            Assert(g > 0, "catalog GUID must be positive: " + g);
            Assert(!stripped.Contains(g), "catalog GUID must NOT be in StrippedAssetGuidsSet: " + g);
        }

        // Negative proof: helper check rejects a synthetic stripped GUID or duplicate GUID.
        Assert(!ValidateUniqueAndUnstripped(new[] { 123L, KnownStrippedGuid }, stripped),
            "negative case: stripped GUID must fail validation");
        Assert(!ValidateUniqueAndUnstripped(new[] { 123L, 123L }, stripped),
            "negative case: duplicate GUID must fail validation");
        Assert(ValidateUniqueAndUnstripped(TownEconomyPolicy.UnreleasedRingSpecs.Select(r => r.Guid).ToArray(), stripped),
            "all 8 ring GUIDs must be unique and unstripped");
        Assert(ValidateUniqueAndUnstripped(TownEconomyPolicy.UnreferencedEnchantSpecs.Select(e => e.Guid).ToArray(), stripped),
            "all 16 unreferenced enchantment GUIDs must be unique and unstripped");
    }

    private static bool ValidateUniqueAndUnstripped(long[] guids, HashSet<long> stripped)
    {
        var seen = new HashSet<long>();
        foreach (long g in guids)
        {
            if (g <= 0 || stripped.Contains(g) || !seen.Add(g)) return false;
        }
        return true;
    }

    private static void TestRingCatalogAndNegativeCases()
    {
        var rings = TownEconomyPolicy.UnreleasedRingSpecs;
        Assert(rings.Single(r => r.Key == "deathDefianceRing").EnchantmentGuids.SequenceEqual(new[] { 1661531910291572730L, 2109608512654201310L }), "death defiance restores rebirth and healing");
        Assert(TownEconomyPolicy.Version == "0.1.3-t182.1", "ticket version");
        Assert(TownEconomyPolicy.ClampSupportedDropLevel(0) == 0 &&
               TownEconomyPolicy.ClampSupportedDropLevel(1) == 1 &&
               TownEconomyPolicy.ClampSupportedDropLevel(11) == 11 &&
               TownEconomyPolicy.ClampSupportedDropLevel(21) == 21, "supported DropLevel values unchanged");
        Assert(TownEconomyPolicy.ClampSupportedDropLevel(37) == 21 &&
               TownEconomyPolicy.ClampSupportedDropLevel(49) == 21 &&
               TownEconomyPolicy.ClampSupportedDropLevel(61) == 21 &&
               TownEconomyPolicy.ClampSupportedDropLevel(75) == 21, "high DropLevel values clamped to 21");
        Assert(!TownEconomyPolicy.CompleteDeathDefiance(new() { 1661531910291572730L }) &&
            !TownEconomyPolicy.CompleteDeathDefiance(new() { 2109608512654201310L }) &&
            TownEconomyPolicy.CompleteDeathDefiance(new() { 1661531910291572730L, 2109608512654201310L }), "neither half of death-defiance may stock alone");
        var session = new RingDefinitions();
        var accepted = new List<long> { 7 };
        session.Add(1, accepted);
        accepted.Add(8);
        Assert(session.TryGet(1, out var row) && row.SequenceEqual(new long[] { 7 }) && !session.TryGet(2, out _), "only successfully defined rings and copied validated enchantments can stock");
        session.Clear();
        Assert(!session.TryGet(1, out _), "second world cannot stock a first-world ring");
        Assert(rings.Length == 8, "expected exactly 8 unreleased high-tier rings/medallions");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var guids = new HashSet<long>();

        // Known empty-shell enchantment (resurrectUponDeathChance) must NEVER appear on any ring.
        const long EmptyShellEnchantGuid = 1373463934150670150L;
        var unrefGuids = new HashSet<long>(TownEconomyPolicy.UnreferencedEnchantSpecs.Select(e => e.Guid));

        foreach (var r in rings)
        {
            Assert(keys.Add(r.Key), "duplicate ring key: " + r.Key);
            Assert(guids.Add(r.Guid), "duplicate ring GUID: " + r.Guid);
            Assert(r.UniqueRarity == 3, r.Key + " must be Gold (3) rarity");
            Assert(r.MinBaseItemValue >= 450, r.Key + " MinBaseItemValue must be >= 450");
            Assert(r.EnchantmentGuids.Length is >= 2 and <= 3, r.Key + " must have 2..3 enchantments");
            var ringEnchs = new HashSet<long>();
            foreach (long eg in r.EnchantmentGuids)
            {
                Assert(eg > 0, r.Key + " enchantment GUID must be positive");
                Assert(ringEnchs.Add(eg), r.Key + " has duplicate enchantment GUID " + eg);
                Assert(eg != EmptyShellEnchantGuid, r.Key + " must not reference empty-shell resurrectUponDeathChance");
                Assert(!unrefGuids.Contains(eg), r.Key + " enchantment " + eg + " must not collide with B1 UnreferencedEnchantSpecs");
            }
        }

        // Rarity/Type compatibility and Ring bitmask helper tests (positive + negative cases).
        Assert(TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(3, 3), "Gold accepts Golden(3)");
        Assert(!TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(3, 1), "Gold rejects Purple(1)");
        Assert(!TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(3, 0), "Gold rejects Blue(0)");
        Assert(TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(2, 1), "Purple accepts Purple(1)");
        Assert(TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(2, 2), "Purple accepts PurpleTradeoff(2)");
        Assert(!TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(2, 3), "Purple rejects Golden(3)");
        Assert(TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(1, 0), "Blue accepts Blue(0)");
        Assert(!TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(1, 1), "Blue rejects Purple(1)");
        Assert(!TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(0, 0), "White(0) has no valid unique enchantments");
        Assert(TownEconomyPolicy.EnsureRingItemTypeMask(0) == 128, "0 | Ring(128) == 128");
        Assert(TownEconomyPolicy.EnsureRingItemTypeMask(2) == 130, "Weapon(2) | Ring(128) == 130");
        Assert(TownEconomyPolicy.EnsureRingItemTypeMask(128) == 128, "Ring(128) | Ring(128) == 128");

        // Verify Eleanor stock tables cover L1..L4 with unique GUIDs, and static ring injection ONLY targets root L1
        // (never L2/L3/L4 inherited tables via AdditionalTables, preventing duplicate ring rows).
        Assert(TownEconomyPolicy.EleanorStockLevels.Length == 4, "EleanorStockLevels must cover L1..L4");
        Assert(TownEconomyPolicy.EleanorStockLevels.Select(x => x.TableGuid).Distinct().Count() == 4, "Eleanor stock table GUIDs must be distinct");
        Assert(TownEconomyPolicy.EleanorStockLevels.Select(x => x.RestockActivityGuid).Distinct().Count() == 4, "Eleanor restock activity GUIDs must be distinct");
        long[] injectTables = TownEconomyPolicy.ResolveRingInjectionStockTables(true);
        Assert(injectTables.SequenceEqual(new[] { TownEconomyPolicy.EleanorRootStockTableGuid }),
            "ring injection must target only Eleanor's root L1 table");
        foreach (long inherited in TownEconomyPolicy.EleanorInheritedStockTableGuids)
            Assert(!injectTables.Contains(inherited), "ring injection must NOT target inherited stock table " + inherited);
    }

    private static void TestUnreferencedEnchantmentsAndScaling()
    {
        var enchs = TownEconomyPolicy.UnreferencedEnchantSpecs;
        Assert(enchs.Length == 16, "expected 16 verified unreferenced enchantments, got " + enchs.Length);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var guids = new HashSet<long>();
        var mods = new HashSet<long>();

        // Known empty-shell stealth/dodge enchantments AND vanilla-referenced runStaminaCostRemoved (bleedersDelight) must NOT be included.
        const long BleedersDelightEnchantGuid = 4126704300374748556L;
        var emptyShells = new HashSet<long> { 1820951831923616568L, 700540898540210113L, 4229819790529041772L };

        foreach (var e in enchs)
        {
            Assert(keys.Add(e.Key), "duplicate enchantment key: " + e.Key);
            Assert(guids.Add(e.Guid), "duplicate enchantment GUID: " + e.Guid);
            Assert(mods.Add(e.ModifierGuid), "duplicate modifier GUID: " + e.ModifierGuid);
            Assert(e.Guid != BleedersDelightEnchantGuid, "runStaminaCostRemoved is used by vanilla bleedersDelight and must not be remapped");
            Assert(!emptyShells.Contains(e.Guid), "empty-shell enchantment must not be enabled: " + e.Key);
            Assert(e.TargetType is 0 or 1, e.Key + " must map into Blue(0) or Purple(1) rollable pool");
            Assert(e.TargetItemTypeMask > 0 && e.TargetItemTypeMask != 128, e.Key + " must target a rollable gear slot (not Ring-only 128)");
            Assert(e.BaseDropFrequencyRaw > 0, e.Key + " must have positive base weight");
        }

        // Weight scaling positive & negative/boundary cases.
        Assert(TownEconomyPolicy.ClampEnchantWeightScale(float.NaN) == 1.0f, "NaN scale defaults to 1.0");
        Assert(TownEconomyPolicy.ClampEnchantWeightScale(float.PositiveInfinity) == 1.0f, "+Inf scale defaults to 1.0");
        Assert(TownEconomyPolicy.ClampEnchantWeightScale(-2f) == 0.05f, "negative scale clamps to 0.05");
        Assert(TownEconomyPolicy.ClampEnchantWeightScale(99f) == 5.0f, "oversized scale clamps to 5.0");
        Assert(TownEconomyPolicy.ScaleDropFrequencyRaw(0L, 1.0f) == 0L, "zero base weight stays zero");
        Assert(TownEconomyPolicy.ScaleDropFrequencyRaw(-100L, 2.0f) == 0L, "negative base weight returns zero");
        Assert(TownEconomyPolicy.ScaleDropFrequencyRaw(26214L, 1.0f) == 26214L, "1.0x preserves base raw weight");
        Assert(TownEconomyPolicy.ScaleDropFrequencyRaw(26214L, 100f) <= 655360L, "scaled weight caps at FP 10.0");
        Assert(TownEconomyPolicy.ScaleDropFrequencyRaw(100L, 0.01f) >= 655L, "positive base weight floors at FP 0.01");
    }

    private static void TestVendorTier4AndEmptyShelfGuards()
    {
        var vendors = TownEconomyPolicy.VendorTier4Specs;
        Assert(vendors.Length == 10, "expected 10 Sacrament upgradable vendors");
        Assert(vendors.All(v => !string.Equals(v.Key, "willem", StringComparison.OrdinalIgnoreCase)),
            "unplaced Willem must not be in VendorTier4Specs");
        Assert(vendors.Select(v => v.UpgradeDirectorGuid).Distinct().Count() == 10, "vendor UpgradeDirector GUIDs must be unique");
        Assert(vendors.Select(v => v.Level4ActivityGuid).Distinct().Count() == 10, "vendor Level4Activity GUIDs must be unique");
        Assert(vendors.Select(v => v.ProjectProgressEventGuid).Distinct().Count() == 10, "vendor ProjectProgress WorldEvent GUIDs must be unique");

        var mira = vendors.Single(v => v.Key == "miraAndMeri");
        Assert(!mira.HasNonEmptyL4Loot, "miraAndMeri must be marked HasNonEmptyL4Loot=false (QDB Groups=[])");
        Assert(mira.Level3StockTableGuid > 0, "miraAndMeri must carry L3 fallback stock table GUID");

        var caroline = vendors.Single(v => v.Key == "caroline");
        Assert(!caroline.HasShopRestock, "caroline has no shop restock tables");

        var danos = vendors.Single(v => v.Key == "danos");
        Assert(danos.InteractionControllerGuid > 0 && danos.HighTierRestockActivityGuids.Length == 3,
            "danos must carry InteractionController and L4-L6 restock activities");

        // Empty-shelf filter tests (positive + negative cases).
        long[] filtered = TownEconomyPolicy.FilterNonEmptyLootSources(new[]
        {
            (100L, 2),
            (200L, 0),   // empty Groups=[]
            (300L, -1),  // invalid negative
            (0L, 5),     // invalid GUID
            (100L, 2),   // duplicate
            (400L, 1),
        });
        Assert(filtered.SequenceEqual(new[] { 100L, 400L }), "FilterNonEmptyLootSources must strip empty/invalid/duplicate entries");
        Assert(TownEconomyPolicy.FilterNonEmptyLootSources(Array.Empty<(long, int)>()).Length == 0, "empty input returns empty");
        Assert(TownEconomyPolicy.FilterNonEmptyLootSources(null).Length == 0, "null input returns empty");

        // Restock safety decision tests.
        Assert(TownEconomyPolicy.EvaluateRestockTableSafety(1, 0, 999L) == VendorRestockDecision.UseNativeLoot,
            "non-empty loot source uses native loot");
        Assert(TownEconomyPolicy.EvaluateRestockTableSafety(0, 2, 0L) == VendorRestockDecision.UseNativeLoot,
            "direct static items without loot sources use native loot");
        Assert(TownEconomyPolicy.EvaluateRestockTableSafety(0, 0, mira.Level3StockTableGuid) == VendorRestockDecision.FallbackToPreviousTier,
            "empty loot source with valid L3 fallback must use FallbackToPreviousTier");
        Assert(TownEconomyPolicy.EvaluateRestockTableSafety(0, 0, 0L) == VendorRestockDecision.SkipEmptyShelf,
            "negative case: empty loot source without fallback must SkipEmptyShelf");

        // LootTierLevels expansion tests.
        var t4 = TownEconomyPolicy.BuildLootTierMappings(4);
        Assert(t4.Length == 4 && t4[0] == (1, 4) && t4[3] == (4, 4), "L4 must map Realm Tiers 1..4 to Tier 4");
        var tLow = TownEconomyPolicy.BuildLootTierMappings(-3);
        Assert(tLow.Length == 1 && tLow[0] == (1, 1), "negative tier clamps to 1");
        var tHigh = TownEconomyPolicy.BuildLootTierMappings(99);
        Assert(tHigh.Length == 6 && tHigh[5] == (6, 6), "oversized tier clamps to 6");

        // CachedActivityIdx rebuild and repair guards (Update reads CachedActivityIdx[i] unconditionally and skips only -1).
        Assert(TownEconomyPolicy.NeedsCachedActivityIdxRepair(4, null), "null CachedActivityIdx needs repair");
        Assert(TownEconomyPolicy.NeedsCachedActivityIdxRepair(4, 3), "shorter CachedActivityIdx needs repair");
        Assert(!TownEconomyPolicy.NeedsCachedActivityIdxRepair(4, 4), "matching CachedActivityIdx length is healthy");
        Assert(!TownEconomyPolicy.NeedsCachedActivityIdxRepair(0, null), "empty UpgradeLevels needs no repair");

        int[] resolvedAll = TownEconomyPolicy.BuildCachedActivityIndices(
            4,
            new[] { 5, 6, 7 },
            i => i == 0 ? 0 : (10 + i * 11));
        Assert(resolvedAll.SequenceEqual(new[] { 0, 21, 32, 43 }),
            "all 4 indices resolved including 0 as a valid activity index");

        int[] partialFallback = TownEconomyPolicy.BuildCachedActivityIndices(
            4,
            new[] { 5, 6, 7 },
            _ => -1);
        Assert(partialFallback.SequenceEqual(new[] { 5, 6, 7, -1 }),
            "unresolved slots preserve valid existing cache and fall back to -1 for new L4 slot");

        int[] overrideStale = TownEconomyPolicy.BuildCachedActivityIndices(
            4,
            new[] { 5, 6, 7 },
            i => 10 + i);
        Assert(overrideStale.SequenceEqual(new[] { 10, 11, 12, 13 }),
            "newly resolved indices override stale existing cache");

        int[] nullCacheUnresolved = TownEconomyPolicy.BuildCachedActivityIndices(4, null, null);
        Assert(nullCacheUnresolved.SequenceEqual(new[] { -1, -1, -1, -1 }),
            "null existing cache and missing resolver still produce non-null length-4 array of -1");

        int[] emptyTarget = TownEconomyPolicy.BuildCachedActivityIndices(0, new[] { 1, 2 }, i => i);
        Assert(emptyTarget != null && emptyTarget.Length == 0,
            "zero targetLength returns non-null empty array");
    }

    private static void TestLocalAvoidanceClamping()
    {
        Assert(!TownEconomyPolicy.DefaultAvoidanceEnabled, "ORCA local avoidance must default to false");

        Assert(TownEconomyPolicy.ClampMaxAgents(-10) == 4, "MaxAgents floor is 4");
        Assert(TownEconomyPolicy.ClampMaxAgents(512) == 128, "MaxAgents ceiling is 128");
        Assert(TownEconomyPolicy.ClampMaxAgents(48) == 48, "MaxAgents keeps in-range value");

        Assert(TownEconomyPolicy.ClampMaxObstacles(0) == 4, "MaxObstacles floor is 4");
        Assert(TownEconomyPolicy.ClampMaxObstacles(999) == 128, "MaxObstacles ceiling is 128");

        Assert(TownEconomyPolicy.ClampUpdateInterval(0) == 1, "UpdateInterval floor is 1");
        Assert(TownEconomyPolicy.ClampUpdateInterval(25) == 10, "UpdateInterval ceiling is 10");

        Assert(TownEconomyPolicy.ClampTimeHorizon(float.NaN) == 0.5f, "NaN TimeHorizon falls back to 0.5");
        Assert(TownEconomyPolicy.ClampTimeHorizon(float.NegativeInfinity) == 0.5f, "-Inf TimeHorizon falls back to 0.5");
        Assert(TownEconomyPolicy.ClampTimeHorizon(-1f) == 0.1f, "TimeHorizon floor is 0.1");
        Assert(TownEconomyPolicy.ClampTimeHorizon(10f) == 3.0f, "TimeHorizon ceiling is 3.0");

        Assert(TownEconomyPolicy.ClampBoundRadiusScale(float.NaN) == 1.0f, "NaN BoundRadiusScale falls back to 1.0");
        Assert(TownEconomyPolicy.ClampBoundRadiusScale(0.1f) == 0.5f, "BoundRadiusScale floor is 0.5");
        Assert(TownEconomyPolicy.ClampBoundRadiusScale(9.0f) == 2.0f, "BoundRadiusScale ceiling is 2.0");

        Assert(TownEconomyPolicy.FloatToFpRaw(0.5f) == 32768L, "0.5s converts to raw FP 32768");
        Assert(TownEconomyPolicy.FloatToFpRaw(1.0f) == 65536L, "1.0 converts to raw FP 65536");
        Assert(TownEconomyPolicy.FloatToFpRaw(float.NaN) == 0L, "NaN converts safely to 0");

        var sanitized = TownEconomyPolicy.SanitizeAvoidance(true, 999, -5, 0, float.PositiveInfinity, 5f);
        Assert(sanitized.Enabled && sanitized.MaxAgents == 128 && sanitized.MaxObstacles == 4
            && sanitized.UpdateInterval == 1 && sanitized.TimeHorizon == 0.5f && sanitized.BoundRadiusScale == 2.0f,
            "SanitizeAvoidance must clamp every out-of-range field");
    }

    private static void TestSoloSessionGuard()
    {
        Assert(TownEconomyPolicy.AllowsSoloSessionMutation(true, false), "offline session allowed");
        Assert(!TownEconomyPolicy.AllowsSoloSessionMutation(false, false), "online session blocked by default");
        Assert(!TownEconomyPolicy.AllowsSoloSessionMutation(null, false), "undecided session blocked by default");
        Assert(TownEconomyPolicy.AllowsSoloSessionMutation(false, true), "explicit override allows online session");
    }
}
