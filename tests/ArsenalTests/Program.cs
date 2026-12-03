extern alias harness;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Arsenal;

internal static class Program
{
    private static int _failures;

    private static void Check(bool condition, string message)
    {
        if (condition) Console.WriteLine("PASS: " + message);
        else { Console.WriteLine("FAIL: " + message); _failures++; }
    }

    private static int Main()
    {
        Check(harness::Program.Main() == 0, "production callback scenarios passed");
        TestCatalogCountsAndGuidUniqueness();
        TestStrippedAssetGuidsZeroIntersection();
        TestShieldRuneCompatibility();
        TestVendorBucketingAndModuleToggles();
        TestTextOverrides();
        TestGreatshieldActionTimelines();
        TestHookContracts();
        TestUpgradeCostLevelClamp();
        TestBucklerCatalogSpecs();
        TestBucklerStorageRegistrationPolicy();
        Console.WriteLine(_failures == 0 ? "ALL PASS (ArsenalTests)" : $"FAILED: {_failures} assertion(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestCatalogCountsAndGuidUniqueness()
    {
        Check(ArsenalCatalog.Version == "0.1.0-t126.1", "plugin version matches 0.1.0-t126.1");
        Check(ArsenalCatalog.TargetBuildId == "22928553", "target build matches public/22928553");
        Check(ArsenalCatalog.ShieldRunes.Length == 11, "11 shield runes defined");
        Check(ArsenalCatalog.PlugAndPlayRunes.Length == 9, "9 plug-and-play runes defined");
        Check(ArsenalCatalog.BleedEnchantments.Length == 3, "3 bleed enchantments defined");
        Check(ArsenalCatalog.Vendors.Length == 4, "4 Sacrament vendors defined");

        var allShoppable = ArsenalPolicy.GetAllShoppableItems();
        Check(allShoppable.Count == 82, "82 total shoppable items (11+9+4+7+4+1+6+3+26+2+7+2)");

        // Unique shoppable item GUIDs
        var itemGuids = new HashSet<long>();
        foreach (var item in allShoppable)
            Check(item.ItemGuid > 0 && itemGuids.Add(item.ItemGuid), $"unique positive item GUID {item.Key}={item.ItemGuid}");

        // Unique keys across all shoppable items
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in allShoppable)
            Check(keys.Add(item.Key), $"unique item key {item.Key}");

        // Unique action GUIDs across all 20 runes (no collision with item GUIDs)
        var actionGuids = new HashSet<long>();
        foreach (var r in ArsenalCatalog.ShieldRunes)
            Check(r.ActionGuid > 0 && actionGuids.Add(r.ActionGuid) && !itemGuids.Contains(r.ActionGuid), $"unique shield action GUID {r.Key}");
        foreach (var r in ArsenalCatalog.PlugAndPlayRunes)
            Check(r.ActionGuid > 0 && actionGuids.Add(r.ActionGuid) && !itemGuids.Contains(r.ActionGuid), $"unique plug-and-play action GUID {r.Key}");

        // Unique vendor stock table & restock activity GUIDs across all 4 vendors
        var vendorGuids = new HashSet<long>();
        foreach (var v in ArsenalCatalog.Vendors)
        {
            Check(v.StockTables.Length == 4, $"{v.Key} has 4 independent stock tables (L1/L4/L5/L6)");
            Check(v.RestockActivities.Length == 6, $"{v.Key} has 6 restock activities (L1-L6)");
            foreach (var (_, t) in v.StockTables) Check(vendorGuids.Add(t), $"unique stock table GUID {v.Key}:{t}");
            foreach (var (_, a) in v.RestockActivities) Check(vendorGuids.Add(a), $"unique restock activity GUID {v.Key}:{a}");
        }

        // Verify shield rune counts by tier: 4 Great, 5 Medium, 2 Light
        Check(ArsenalCatalog.ShieldRunes.Count(r => r.RequiredShieldType == ArsenalCatalog.ShieldTypeGreat) == 4, "4 Great Shield runes");
        Check(ArsenalCatalog.ShieldRunes.Count(r => r.RequiredShieldType == ArsenalCatalog.ShieldTypeMedium) == 5, "5 Medium Shield runes");
        Check(ArsenalCatalog.ShieldRunes.Count(r => r.RequiredShieldType == ArsenalCatalog.ShieldTypeLight) == 2, "2 Light Shield runes");

        // Verify arrow compatibility fix and frostBlade/curse Focus cost fix
        var arrow = ArsenalCatalog.PlugAndPlayRunes.Single(r => r.Key == "rune_arrow");
        Check(arrow.CompatibleClassesOverride != null && arrow.CompatibleClassesOverride.SequenceEqual(new[] { 20, 21 }), "arrow patched to Bow/Greatbow [20, 21]");
        var frostBlade = ArsenalCatalog.PlugAndPlayRunes.Single(r => r.Key == "rune_frostBlade");
        Check(frostBlade.FocusCostOverride == 50, "frostBlade Focus cost override is 50");
        var curse = ArsenalCatalog.PlugAndPlayRunes.Single(r => r.Key == "rune_curse");
        Check(curse.FocusCostOverride == 25, "curse Focus cost override is 25");
    }

    private static void TestStrippedAssetGuidsZeroIntersection()
    {
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "stripped_guids_22928553.json");
        Check(File.Exists(fixturePath), "StrippedAssetGuidsSet fixture present");
        if (!File.Exists(fixturePath)) return;

        var stripped = JsonSerializer.Deserialize<long[]>(File.ReadAllText(fixturePath))!.ToHashSet();
        Check(stripped.Count == 4475, "StrippedAssetGuidsSet has all 4475 public/22928553 GUIDs");

        // Negative control: known stripped item boleinPolearm (1058171437415247066) MUST be in stripped set
        const long boleinPolearm = 1058171437415247066L;
        Check(stripped.Contains(boleinPolearm), "negative control: boleinPolearm is detected in StrippedAssetGuidsSet");

        // Zero intersection with every managed item, action, enchantment, and vendor GUID
        var allGuids = new List<(string Label, long Guid)>();
        foreach (var item in ArsenalPolicy.GetAllShoppableItems()) allGuids.Add((item.Key, item.ItemGuid));
        foreach (var r in ArsenalCatalog.ShieldRunes) allGuids.Add((r.Key + ".action", r.ActionGuid));
        foreach (var g in ArsenalCatalog.GreatshieldActionTimelines) allGuids.Add((g.Key + ".anim", g.AnimationGuid));
        allGuids.Add(("weaponColliderImpact", ArsenalCatalog.WeaponColliderImpactGuid));
        foreach (var r in ArsenalCatalog.PlugAndPlayRunes) allGuids.Add((r.Key + ".action", r.ActionGuid));
        foreach (var e in ArsenalCatalog.BleedEnchantments) allGuids.Add((e.Key, e.EnchantmentGuid));
        allGuids.Add(("bleedInfusion", ArsenalCatalog.BleedInfusionModifierGuid));
        foreach (var v in ArsenalCatalog.Vendors)
        {
            foreach (var (lvl, t) in v.StockTables) allGuids.Add(($"{v.Key}.tableL{lvl}", t));
            foreach (var (lvl, a) in v.RestockActivities) allGuids.Add(($"{v.Key}.actL{lvl}", a));
        }

        var hits = allGuids.Where(x => stripped.Contains(x.Guid)).ToList();
        Check(hits.Count == 0, $"0 intersection with StrippedAssetGuidsSet across {allGuids.Count} catalog GUIDs");
        foreach (var h in hits) Console.WriteLine($"  STRIPPED COLLISION: {h.Label} = {h.Guid}");
    }

    private static void TestShieldRuneCompatibility()
    {
        long greatRune = 4573976572552600279L; // pushBack (Great)
        long medRune = 181307658755416007L;    // charge (Medium)
        long lightRune = 756428970821212210L;  // shieldSmash (Light)
        long nonShieldRune = 704992378633742206L; // tremorSlam

        // Positive cases: exact tier matching (allowAnyShield = false)
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(greatRune, 0, ArsenalCatalog.ShieldTypeGreat, true, false, out bool ok) && ok,
            "Great shield accepts Great shield rune");
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(medRune, 0, ArsenalCatalog.ShieldTypeMedium, true, false, out ok) && ok,
            "Medium shield accepts Medium shield rune");
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(lightRune, 0, ArsenalCatalog.ShieldTypeLight, true, false, out ok) && ok,
            "Light shield accepts Light shield rune");

        // Negative cases: cross-tier mismatch when allowAnyShield = false
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(greatRune, 0, ArsenalCatalog.ShieldTypeLight, true, false, out ok) && !ok,
            "Light shield rejects Great shield rune in strict mode");
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(medRune, 0, ArsenalCatalog.ShieldTypeGreat, true, false, out ok) && !ok,
            "Great shield rejects Medium shield rune in strict mode");
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(lightRune, 0, ArsenalCatalog.ShieldTypeMedium, true, false, out ok) && !ok,
            "Medium shield rejects Light shield rune in strict mode");

        // Positive cross-tier when allowAnyShield = true
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(greatRune, 0, ArsenalCatalog.ShieldTypeLight, true, true, out ok) && ok,
            "Light shield accepts Great shield rune when allowAnyShield=true");
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(lightRune, 0, ArsenalCatalog.ShieldTypeGreat, true, true, out ok) && ok,
            "Great shield accepts Light shield rune when allowAnyShield=true");

        // Negative cases: bows, greatbows, swords, classless non-shields (lantern/tome) MUST ALWAYS BE REJECTED even if allowAnyShield=true
        foreach (var rune in ArsenalCatalog.ShieldRunes)
        {
            Check(ArsenalPolicy.TryEvaluateRuneCompatibility(rune.ItemGuid, ArsenalCatalog.WeaponClassBow, 0, true, true, out ok) && !ok,
                $"Bow rejects shield rune {rune.Key}");
            Check(ArsenalPolicy.TryEvaluateRuneCompatibility(rune.ItemGuid, ArsenalCatalog.WeaponClassGreatbow, 0, true, true, out ok) && !ok,
                $"Greatbow rejects shield rune {rune.Key}");
            Check(ArsenalPolicy.TryEvaluateRuneCompatibility(rune.ItemGuid, 1, 0, true, true, out ok) && !ok,
                $"StraightSword rejects shield rune {rune.Key}");
            Check(ArsenalPolicy.TryEvaluateRuneCompatibility(rune.ItemGuid, 0, 0, true, true, out ok) && !ok,
                $"Classless non-shield (tome/lantern) rejects shield rune {rune.Key}");
        }

        // Negative case: bow carrying bogus shieldType still rejected because weaponClass != None
        Check(ArsenalPolicy.TryEvaluateRuneCompatibility(greatRune, ArsenalCatalog.WeaponClassBow, ArsenalCatalog.ShieldTypeGreat, true, true, out ok) && !ok,
            "Weapon with non-zero WeaponClass rejects shield rune even if shieldType non-zero");

        // Pass-through for non-shield runes and disabled feature toggle
        Check(!ArsenalPolicy.TryEvaluateRuneCompatibility(nonShieldRune, 0, ArsenalCatalog.ShieldTypeGreat, true, true, out _),
            "Non-shield rune does not trigger shield compatibility override");
        Check(!ArsenalPolicy.TryEvaluateRuneCompatibility(greatRune, 0, ArsenalCatalog.ShieldTypeGreat, false, true, out _),
            "Disabled enable_shield_runes does not override compatibility");
    }

    private static void TestVendorBucketingAndModuleToggles()
    {
        var allOn = new ArsenalConfig();
        var eleanor = ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn);
        var fillmore = ArsenalPolicy.GetVendorItems(VendorBucket.Fillmore, allOn);
        var mira = ArsenalPolicy.GetVendorItems(VendorBucket.MiraAndMeri, allOn);
        var markos = ArsenalPolicy.GetVendorItems(VendorBucket.Markos, allOn);

        Check(eleanor.Count == 29, $"Eleanor gets 29 items (11 shield + 9 plug runes + 7 clear gems + 2 spikes), actual={eleanor.Count}");
        Check(fillmore.Count == 25, $"Fillmore gets 25 items (4 quivers + 7 shields + 4 gauntlets + 1 greataxe + 6 bows + 3 lights), actual={fillmore.Count}");
        Check(mira.Count == 26, $"Mira & Meri gets 26 items (6x4 armor sets + 2 loose), actual={mira.Count}");
        Check(markos.Count == 2, $"Markos gets 2 items (blood/poison bomb), actual={markos.Count}");
        Check(markos.All(x => x.Count == 5), "Bombs stock in stacks of 5");

        // Zero cross-vendor overlaps
        var seen = new HashSet<long>();
        foreach (var entry in eleanor.Concat(fillmore).Concat(mira).Concat(markos))
            Check(seen.Add(entry.ItemGuid), $"no cross-vendor overlap for {entry.Key}");
        Check(seen.Count == 82, "82 distinct items across all 4 vendors");

        // Negative toggle tests: disabling each module removes ONLY that module's items
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnableShieldRunes = false }).Count == 18,
            "disabling ShieldRunes drops Eleanor 29 -> 18");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnablePlugAndPlayRunes = false }).Count == 20,
            "disabling PlugAndPlayRunes drops Eleanor 29 -> 20");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnableClearGems = false }).Count == 22,
            "disabling ClearGems drops Eleanor 29 -> 22");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnableBleedSystem = false }).Count == 27,
            "disabling BleedSystem drops Eleanor 29 -> 27");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Fillmore, allOn with { EnableWeaponsAndQuivers = false }).Count == 0,
            "disabling WeaponsAndQuivers empties Fillmore additions");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.MiraAndMeri, allOn with { EnableArmor = false }).Count == 0,
            "disabling Armor empties Mira & Meri additions");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Markos, allOn with { EnableBombs = false }).Count == 0,
            "disabling Bombs empties Markos additions");

        // Global vendor stocking switch off -> all 4 vendors empty
        var shopOff = allOn with { EnableVendorStocking = false };
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, shopOff).Count == 0 &&
              ArsenalPolicy.GetVendorItems(VendorBucket.Fillmore, shopOff).Count == 0 &&
              ArsenalPolicy.GetVendorItems(VendorBucket.MiraAndMeri, shopOff).Count == 0 &&
              ArsenalPolicy.GetVendorItems(VendorBucket.Markos, shopOff).Count == 0,
            "EnableVendorStocking=false disables all vendor injections");
    }

    private static void TestTextOverrides()
    {
        var cfg = new ArsenalConfig();
        var zhNames = new HashSet<string>(StringComparer.Ordinal);
        var enNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var s in ArsenalCatalog.ShieldRunes)
        {
            Check(ArsenalPolicy.TryGetTextOverride(s.ItemGuid, false, cfg, out string zh, out string dzh) &&
                  !string.IsNullOrWhiteSpace(zh) && !string.IsNullOrWhiteSpace(dzh) && zh != "天坠箭",
                $"shield rune {s.Key} has non-placeholder zh name ({zh})");
            Check(ArsenalPolicy.TryGetTextOverride(s.ItemGuid, true, cfg, out string en, out string den) &&
                  !string.IsNullOrWhiteSpace(en) && !string.IsNullOrWhiteSpace(den) && en != "Skyfall Shot",
                $"shield rune {s.Key} has non-placeholder en name ({en})");
            Check(zhNames.Add(zh), $"unique zh name for {s.Key}");
            Check(enNames.Add(en), $"unique en name for {s.Key}");
        }

        // 4 unnamed plug-and-play runes get overrides; named ones (like tremorSlam) keep shipped text
        foreach (long g in new[] { 2521376681474687373L, 3876313629377318510L, 959019902052665792L, 4341968543321769936L })
        {
            Check(ArsenalPolicy.TryGetTextOverride(g, false, cfg, out string zh, out _) && !string.IsNullOrWhiteSpace(zh),
                $"unnamed rune {g} has zh override ({zh})");
            Check(ArsenalPolicy.TryGetTextOverride(g, true, cfg, out string en, out _) && !string.IsNullOrWhiteSpace(en),
                $"unnamed rune {g} has en override ({en})");
        }
        Check(!ArsenalPolicy.TryGetTextOverride(704992378633742206L, false, cfg, out _, out _),
            "tremorSlam keeps shipped localization (no override)");
        Check(ArsenalPolicy.GetAllNameMsgTargets(cfg).Count == 15,
            "15 ItemNameMsg override targets (11 shield runes + 4 unnamed plug-and-play runes)");
    }

    private static void TestGreatshieldActionTimelines()
    {
        var greatRunes = ArsenalCatalog.ShieldRunes
            .Where(r => r.RequiredShieldType == ArsenalCatalog.ShieldTypeGreat)
            .ToArray();
        var specs = ArsenalCatalog.GreatshieldActionTimelines;
        Check(specs.Length == 4 && specs.Length == greatRunes.Length, "4 Greatshield timeline repair specs");

        var expectedActionGuids = greatRunes.Select(r => r.ActionGuid).ToHashSet();
        var seenAnimGuids = new HashSet<long>();
        var expectedTotalFrames = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["shield_pushBack"] = 191,
            ["shield_shieldRush"] = 190,
            ["shield_specialMultiHit"] = 141,
            ["shield_specialMultiHitThreeHit"] = 208,
        };

        foreach (var s in specs)
        {
            Check(expectedActionGuids.Contains(s.ActionGuid), $"{s.Key} matches a Greatshield rune ActionGuid");
            Check(s.AnimationGuid > 0 && seenAnimGuids.Add(s.AnimationGuid), $"{s.Key} has unique positive AnimationGuid");
            Check(expectedTotalFrames.TryGetValue(s.Key, out int expFrames) && s.TotalFrames == expFrames,
                $"{s.Key} TotalFrames == {expFrames}");
            Check(s.StartupFrames > 0 && s.ActiveFrames > 0 && s.RecoveryFrames > 0,
                $"{s.Key} has positive Startup/Active/Recovery frame counts");
            Check(s.StartupFrames + s.ActiveFrames + s.RecoveryFrames == s.TotalFrames,
                $"{s.Key} segments sum cleanly to TotalFrames ({s.TotalFrames})");
            Check(s.ActiveStartFrame == s.StartupFrames &&
                  s.RecoveryStartFrame == s.StartupFrames + s.ActiveFrames,
                $"{s.Key} AttackSections align with Startup/Active/Recovery boundaries");
            Check(s.InterruptActionFrame >= s.RecoveryStartFrame &&
                  s.InterruptAllFrame >= s.InterruptActionFrame &&
                  s.InterruptAllFrame < s.TotalFrames,
                $"{s.Key} interrupt windows never fire before RecoveryStartFrame");
            Check(s.QueueingStartFrame >= s.ActiveStartFrame && s.QueueingStartFrame < s.RecoveryStartFrame,
                $"{s.Key} queueing starts inside Active window");

            long rawDur = ArsenalPolicy.FrameToRawFP(s.TotalFrames);
            Check(rawDur > 109226L, $"{s.Key} Duration raw FP ({rawDur}) exceeds 100-frame 1.667s stub");
            Check(s.ColliderWindows != null && s.ColliderWindows.Length >= 2,
                $"{s.Key} defines {s.ColliderWindows?.Length ?? 0} multi-segment hit collider window(s)");

            int prevEnd = 0;
            for (int i = 0; i < s.ColliderWindows!.Length; ++i)
            {
                var w = s.ColliderWindows[i];
                Check(w.SubDamageId == i &&
                      w.StartFrame >= s.ActiveStartFrame &&
                      w.EndFrame <= s.RecoveryStartFrame &&
                      w.StartFrame < w.EndFrame &&
                      w.StartFrame >= prevEnd,
                    $"{s.Key} collider[{i}] window [{w.StartFrame},{w.EndFrame}] SubDamageId={w.SubDamageId} valid");
                prevEnd = w.EndFrame;
            }
        }

        // Buckler and Medium shield actions remain untouched
        var repairedActions = specs.Select(s => s.ActionGuid).ToHashSet();
        foreach (var nonGreat in ArsenalCatalog.ShieldRunes.Where(r => r.RequiredShieldType != ArsenalCatalog.ShieldTypeGreat))
            Check(!repairedActions.Contains(nonGreat.ActionGuid), $"non-Greatshield rune {nonGreat.Key} untouched");

        Check(ArsenalPolicy.FrameToRawFP(0) == 0 &&
              ArsenalPolicy.FrameToRawFP(1) == 1092L &&
              ArsenalPolicy.FrameToRawFP(60) == 65536L,
            "FrameToRawFP produces exact deterministic Quantum FP raw values");
    }

    private static void TestHookContracts()
    {
        Check(ArsenalPolicy.Hooks.Length == 9, "9 Harmony hook contracts declared");
        Check(ArsenalPolicy.Hooks.Count(h => h.Method == "CreateSystems") == 1, "session boundary declared");
        Check(ArsenalPolicy.Hooks.Count(h => h.Method == "IsRuneCompatible") == 2, "both RunesAPI.Weapon.IsRuneCompatible overloads declared");
        Check(ArsenalPolicy.Hooks.Count(h => h.Method == "GetUpgradeIngredientsItemValue") == 1, "EconomyAPI.GetUpgradeIngredientsItemValue guard declared");
        Check(ArsenalBucklerCatalog.BucklerHooks.Length == 13, "13 buckler/boomerang Harmony hook contracts declared (12 + GetProjectileData guard)");
    }

    private static void TestUpgradeCostLevelClamp()
    {
        Check(ArsenalPolicy.ClampUpgradeCostLevel(30, 16) == 16, "level 30 clamped to 16-entry template");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(17, 16) == 16, "level 17 clamped to 16-entry template");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(16, 16) == 16, "level 16 preserved within 16-entry template");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(5, 16) == 5, "level 5 preserved within 16-entry template");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(1, 16) == 1, "level 1 preserved");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(0, 16) == 0, "level 0 preserved");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(-2, 16) == -2, "negative level preserved");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(29, 0) == 1, "empty template clamps positive level to 1");
        Check(ArsenalPolicy.ClampUpgradeCostLevel(29, -1) == 1, "negative template entry count clamps positive level to 1");
    }

    private static void TestBucklerCatalogSpecs()
    {
        Check(ArsenalBucklerCatalog.ShieldActionFixes.Length == 3, "3 shield action timeline/collider fixes defined");
        Check(ArsenalBucklerCatalog.BucklerThrowProjectileGuid < 0, "custom buckler throw ProjectileData GUID uses negative dynamic namespace");
        Check(ArsenalBucklerCatalog.FrameToRawFP(60) == ArsenalBucklerCatalog.RawFpOne, "60 frames == 1.0s FP");
        Check(ArsenalBucklerCatalog.SecondsToRawFP(1.5) == 98304L, "1.5s == 98304 raw FP");

        Check(ArsenalBucklerCatalog.BoomerangOutboundSpeed > 0.0 &&
              ArsenalBucklerCatalog.BoomerangReturnSpeed >= ArsenalBucklerCatalog.BoomerangOutboundSpeed,
            "boomerang return speed >= outbound speed > 0");
        Check(ArsenalBucklerCatalog.BoomerangOutboundSeconds > 0.0 &&
              ArsenalBucklerCatalog.BoomerangOutboundSeconds < ArsenalBucklerCatalog.BoomerangMaxSeconds &&
              ArsenalBucklerCatalog.BoomerangMaxSeconds < ArsenalBucklerCatalog.BoomerangLifetimeSeconds,
            "boomerang timing bounds outbound < max < lifetime");

        var expected = new Dictionary<string, (long ActionGuid, long AnimGuid, int TotalFrames, bool HasProj, int ColliderCount, long ColliderGuid)>
        {
            ["shield_throw"] = (1509863855119400446L, 3125558718138188711L, 86, true, 0, 0L),
            ["shield_shieldSmash"] = (2391823368467527496L, 3170606150051423253L, 148, false, 1, 382900681479956968L),
            ["shield_shieldThrow"] = (1926435650713038136L, 770339442684570008L, 344, false, 2, 2839166351341991137L),
        };

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in ArsenalBucklerCatalog.ShieldActionFixes)
        {
            Check(seenKeys.Add(s.Key), $"unique ShieldActionFixSpec key {s.Key}");
            Check(expected.TryGetValue(s.Key, out var exp), $"expected shield action fix {s.Key}");
            Check(s.ActionGuid == exp.ActionGuid && s.AnimationGuid == exp.AnimGuid, $"action/anim GUIDs match QDB for {s.Key}");
            Check(s.TotalFrames == exp.TotalFrames, $"total frames == {exp.TotalFrames} for {s.Key}");
            Check(s.StartupFrames + s.ActiveFrames + s.RecoveryFrames == s.TotalFrames, $"segment frame sum == TotalFrames for {s.Key}");
            Check(s.ActiveStartFrame == s.StartupFrames &&
                  s.RecoveryStartFrame == s.StartupFrames + s.ActiveFrames &&
                  s.InterruptActionFrame >= s.RecoveryStartFrame &&
                  s.InterruptAllFrame >= s.InterruptActionFrame &&
                  s.InterruptAllFrame < s.TotalFrames &&
                  s.QueueingStartFrame >= s.ActiveStartFrame &&
                  s.QueueingStartFrame < s.TotalFrames,
                $"action timing/interrupt frames ordered inside timeline for {s.Key}");
            Check(s.BoneId == ArsenalBucklerCatalog.CharacterBoneLeftHandShieldSocket, $"shield collider bound to LeftHandShieldSocket (1006) for {s.Key}");
            Check(s.AddBoomerangProjectile == exp.HasProj, $"boomerang projectile flag for {s.Key}");
            if (exp.HasProj)
                Check(s.ProjectileReleaseFrame > 0 && s.ProjectileReleaseFrame < s.TotalFrames, $"projectile release frame inside action for {s.Key}");
            Check(s.ColliderWindows.Length == exp.ColliderCount, $"collider window count == {exp.ColliderCount} for {s.Key}");
            foreach (var w in s.ColliderWindows)
            {
                Check(w.ColliderGuid == exp.ColliderGuid, $"shipped shield collider GUID for {s.Key}");
                Check(w.StartFrame >= s.ActiveStartFrame && w.EndFrame > w.StartFrame && w.EndFrame <= s.RecoveryStartFrame + 1,
                    $"collider window [{w.StartFrame}..{w.EndFrame}] valid for {s.Key}");
            }
        }
        Check(seenKeys.Count == expected.Count, "all 3 expected shield action fixes checked");
    }

    // T-087 Round 3 (excavation crash 2026-12-02 22:23): the clone was only in DynamicAssetDB, native
    // InstantiationAPI.Create resolved it through InstanceDataStorageSystem and threw every tick.
    private static void TestBucklerStorageRegistrationPolicy()
    {
        Check(ArsenalBucklerCatalog.ThrowAxeViewDataGuid == 972739289946953892L, "throwAxe view data GUID (clone keeps the shipped view)");

        // Registration decision: never register before the native static export ran; never Add twice (native insert throws).
        Check(ArsenalBucklerPolicy.DecideRegistration(false, false) == BucklerRegistrationAction.Fail, "no static export -> Fail (fail closed)");
        Check(ArsenalBucklerPolicy.DecideRegistration(false, true) == BucklerRegistrationAction.Fail, "no static export even if clone present -> Fail");
        Check(ArsenalBucklerPolicy.DecideRegistration(true, false) == BucklerRegistrationAction.Add, "exported, clone missing -> Add");
        Check(ArsenalBucklerPolicy.DecideRegistration(true, true) == BucklerRegistrationAction.Reuse, "exported, clone present -> Reuse (no duplicate Add)");

        // 1-based EntityDataRef indices.
        Check(!ArsenalBucklerPolicy.IsValidStorageIndex(0, 5), "index 0 is the default ref, invalid");
        Check(ArsenalBucklerPolicy.IsValidStorageIndex(1, 5) && ArsenalBucklerPolicy.IsValidStorageIndex(5, 5), "indices 1..Count valid");
        Check(!ArsenalBucklerPolicy.IsValidStorageIndex(6, 5) && !ArsenalBucklerPolicy.IsValidStorageIndex(1, 0), "index past Count or empty list invalid");

        // GetProjectileData guard: only substitute when the clone is not usable.
        Check(!ArsenalBucklerPolicy.NeedsFallback(true, true), "registered clone -> keep native result");
        Check(ArsenalBucklerPolicy.NeedsFallback(false, true), "unregistered storage -> fallback to shipped template");
        Check(ArsenalBucklerPolicy.NeedsFallback(true, false), "null native result -> fallback");
        Check(ArsenalBucklerPolicy.ReadinessLabel(true) == "SIM READY" && ArsenalBucklerPolicy.ReadinessLabel(false) == "DEGRADED",
            "log labels the maintainer checks after a playtest");

        // The guard hook must be declared with the exact native signature.
        Check(ArsenalBucklerCatalog.BucklerHooks.Any(h => h.Type == "Il2CppQuantum.ActionData" && h.Method == "GetProjectileData" &&
                                                          h.Return == "Il2CppQuantum.ProjectileData" && h.Args.Length == 3 &&
                                                          h.Args[2] == "Il2CppQuantum.ActionProjectileEvent"),
            "GetProjectileData guard hook contract declared");
    }
}
