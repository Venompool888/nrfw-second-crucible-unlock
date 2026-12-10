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
        TestBucklerCatalogSpecs();
        TestBucklerStorageRegistrationPolicy();
        TestDropLevelClamping();
        TestAll11ShieldRunePolishSpecs();
        TestSmoothBoomerangTrajectory();
        TestCaptainAmericaRicochetPolicy();
        TestShieldFeedbackTracker();
        TestRuneIconsCatalog();
        TestPlagueWhipPolicyAndPhysics();
        TestOnlinePeerGatePolicy();
        TestNativeDetourCoordinator();
        TestBucklerViewWrapperPolicy();
        TestStockItemRarityPolicy();
        Console.WriteLine(_failures == 0 ? "ALL PASS (ArsenalTests)" : $"FAILED: {_failures} assertion(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestCatalogCountsAndGuidUniqueness()
    {
        Check(ArsenalCatalog.PluginName == "NRFW Arsenal", "plugin name matches NRFW Arsenal");
        Check(ArsenalCatalog.AllShieldWeaponStaticGuids.Length == 35 &&
              ArsenalCatalog.AllShieldWeaponStaticGuids.Distinct().Count() == 35 &&
              ArsenalCatalog.AllShieldWeaponStaticGuids.Contains(3948978609797778990L) &&
              ArsenalCatalog.AllShieldWeaponStaticGuids.Contains(4122807307564987065L),
            "all 35 shield WeaponStaticData GUIDs declared (including Maiden's Voyage & Glacial Greatshield)");
        Check(ArsenalCatalog.TargetBuildId == "22928553", "target build matches public/22928553");
        Check(ArsenalCatalog.ShieldRunes.Length == 11, "11 shield runes defined");
        Check(ArsenalCatalog.PlugAndPlayRunes.Length == 9, "9 plug-and-play runes defined");
        Check(ArsenalCatalog.BleedEnchantments.Length == 3, "3 bleed enchantments defined");
        Check(ArsenalCatalog.Vendors.Length == 4, "4 Sacrament vendors defined");

        var allShoppable = ArsenalPolicy.GetAllShoppableItems();
        Check(allShoppable.Count == 83, "83 total shoppable items (82 Arsenal + Plague Whip)");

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
        allGuids.Add(("weaponColliderImpact2m", ArsenalCatalog.WeaponColliderImpact2mGuid));
        allGuids.Add(("seismicCrushCascade", ArsenalCatalog.SeismicCrushCascadeGuid));
        foreach (var p in ArsenalShieldPolishCatalog.All)
        {
            allGuids.Add((p.Key + ".polishAction", p.ActionGuid));
            allGuids.Add((p.Key + ".polishAnim", p.AnimationGuid));
        }
        foreach (var r in ArsenalCatalog.PlugAndPlayRunes) allGuids.Add((r.Key + ".action", r.ActionGuid));
        foreach (var e in ArsenalCatalog.BleedEnchantments) allGuids.Add((e.Key, e.EnchantmentGuid));
        allGuids.Add(("bleedInfusion", ArsenalCatalog.BleedInfusionModifierGuid));
        allGuids.Add(("plagueWhipItem", ArsenalCatalog.PlagueWhipItemGuid));
        Check(stripped.Contains(ArsenalCatalog.PlagueWhipOriginalPrefabWeaponDataGuid),
            "PlagueWhip prefab-baked WeaponData GUID is confirmed stripped (runtime view remaps to PlagueWhipItemGuid)");
        allGuids.Add(("plagueSweep", ArsenalCatalog.PlagueSweepActionGuid));
        allGuids.Add(("plagueWhirl", ArsenalCatalog.PlagueWhirlActionGuid));
        allGuids.Add(("plagueStrike", ArsenalCatalog.PlagueStrikeActionGuid));
        allGuids.Add(("wakizashisActions", ArsenalCatalog.WakizashisActionsGuid));
        allGuids.Add(("coiledDawnCollider", ArsenalCatalog.CoiledDawnColliderDataGuid));
        allGuids.Add(("bladeColliderId", ArsenalCatalog.WeaponColliderBladeIdGuid));
        allGuids.Add(("balanceConfig", ArsenalCatalog.BalanceConfigGuid));
        foreach (long g in ArsenalCatalog.WhipExtraPlagueRuneGuids) allGuids.Add(("whipPlagueRune", g));
        foreach (long g in ArsenalCatalog.RiposteFinisherConfigGuids) allGuids.Add(("riposteFinisher", g));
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
        Check(fillmore.Count == 26, $"Fillmore gets 26 items (4 quivers + 7 shields + 4 gauntlets + 1 greataxe + 6 bows + 3 lights + Plague Whip), actual={fillmore.Count}");
        Check(mira.Count == 26, $"Mira & Meri gets 26 items (6x4 armor sets + 2 loose), actual={mira.Count}");
        Check(markos.Count == 2, $"Markos gets 2 items (blood/poison bomb), actual={markos.Count}");
        Check(markos.All(x => x.Count == 5), "Bombs stock in stacks of 5");

        // Zero cross-vendor overlaps
        var seen = new HashSet<long>();
        foreach (var entry in eleanor.Concat(fillmore).Concat(mira).Concat(markos))
            Check(seen.Add(entry.ItemGuid), $"no cross-vendor overlap for {entry.Key}");
        Check(seen.Count == 83, "83 distinct items across all 4 vendors");

        // Negative toggle tests: disabling each module removes ONLY that module's items
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnableShieldRunes = false }).Count == 18,
            "disabling ShieldRunes drops Eleanor 29 -> 18");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnablePlugAndPlayRunes = false }).Count == 20,
            "disabling PlugAndPlayRunes drops Eleanor 29 -> 20");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnableClearGems = false }).Count == 22,
            "disabling ClearGems drops Eleanor 29 -> 22");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Eleanor, allOn with { EnableBleedSystem = false }).Count == 27,
            "disabling BleedSystem drops Eleanor 29 -> 27");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Fillmore, allOn with { EnableWeaponsAndQuivers = false }).Count == 1,
            "disabling WeaponsAndQuivers leaves only Plague Whip at Fillmore");
        Check(ArsenalPolicy.GetVendorItems(VendorBucket.Fillmore, allOn with { EnableWeaponsAndQuivers = false, EnablePlagueWhip = false }).Count == 0,
            "disabling WeaponsAndQuivers and PlagueWhip empties Fillmore additions");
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
        Check(ArsenalPolicy.GetAllNameMsgTargets(cfg).Count == 16,
            "16 ItemNameMsg override targets (11 shield runes + 4 unnamed plug-and-play runes + Plague Whip)");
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
        Check(ArsenalPolicy.Hooks.Length == 26, "26 Harmony hook contracts declared (base + Plague Whip + Photon peer gate)");
        Check(ArsenalPolicy.Hooks.Count(h => h.Method == "CreateSystems") == 1, "session boundary declared");
        Check(ArsenalPolicy.Hooks.Count(h => h.Method == "IsRuneCompatible") == 2, "both RunesAPI.Weapon.IsRuneCompatible overloads declared");
        Check(ArsenalPolicy.Hooks.Count(h => h.Type.StartsWith("Il2CppPhoton.", StringComparison.Ordinal) || h.Type.StartsWith("Il2Cppframeworks.", StringComparison.Ordinal)) == 12,
            "12 Photon/SessionHandlerOnline capability gate hooks declared");
        Check(ArsenalBucklerCatalog.BucklerHooks.Length == 14, "14 buckler/boomerang Harmony hook contracts declared");
    }

    private static void TestBucklerCatalogSpecs()
    {
        Check(ArsenalBucklerCatalog.ShieldActionFixes.Length == 3, "3 shield action timeline/collider fixes defined");
        Check(ArsenalBucklerCatalog.BucklerThrowProjectileGuid < 0, "custom buckler throw ProjectileData GUID uses negative dynamic namespace");
        Check(ArsenalBucklerCatalog.FrameToRawFP(60) == ArsenalBucklerCatalog.RawFpOne, "60 frames == 1.0s FP");
        Check(ArsenalBucklerCatalog.SecondsToRawFP(1.5) == 98304L, "1.5s == 98304 raw FP");

        Check(ArsenalBucklerCatalog.BoomerangOutboundSpeed > 0.0 &&
              ArsenalBucklerCatalog.BoomerangOutboundStartSpeed > ArsenalBucklerCatalog.BoomerangOutboundEndSpeed &&
              ArsenalBucklerCatalog.BoomerangOutboundEndSpeed > 0.0 &&
              ArsenalBucklerCatalog.BoomerangReturnSpeed > ArsenalBucklerCatalog.BoomerangReturnStartSpeed &&
              ArsenalBucklerCatalog.BoomerangLateralArcSpeed > 0.0,
            "boomerang speed curves ordered > 0");
        Check(ArsenalBucklerCatalog.BoomerangTurnStartSeconds > 0.0 &&
              ArsenalBucklerCatalog.BoomerangTurnStartSeconds < ArsenalBucklerCatalog.BoomerangOutboundSeconds &&
              ArsenalBucklerCatalog.BoomerangOutboundSeconds < ArsenalBucklerCatalog.BoomerangTurnEndSeconds &&
              ArsenalBucklerCatalog.BoomerangTurnEndSeconds < ArsenalBucklerCatalog.BoomerangMaxSeconds &&
              ArsenalBucklerCatalog.BoomerangMaxSeconds < ArsenalBucklerCatalog.BoomerangLifetimeSeconds,
            "boomerang timing bounds turnStart < outbound < turnEnd < max < lifetime");

        var expected = new Dictionary<string, (long ActionGuid, long AnimGuid, int TotalFrames, bool HasProj, int ColliderCount, long[] ColliderGuids)>
        {
            ["shield_throw"] = (1509863855119400446L, 3125558718138188711L, 86, true, 0, Array.Empty<long>()),
            ["shield_shieldSmash"] = (2391823368467527496L, 3170606150051423253L, 148, false, 1, new[] { 382900681479956968L }),
            ["shield_shieldThrow"] = (1926435650713038136L, 770339442684570008L, 344, false, 4, new[] { 382900681479956968L, 382900681479956968L, 382900681479956968L, 382900681479956968L }),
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
            for (int ci = 0; ci < s.ColliderWindows.Length; ++ci)
            {
                var w = s.ColliderWindows[ci];
                Check(w.ColliderGuid == exp.ColliderGuids[ci], $"shipped shield collider[{ci}] GUID for {s.Key}");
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

    private static void TestDropLevelClamping()
    {
        Check(ArsenalPolicy.ClampSupportedDropLevel(0) == 0, "DropLevel 0 preserved");
        Check(ArsenalPolicy.ClampSupportedDropLevel(1) == 1, "DropLevel 1 preserved");
        Check(ArsenalPolicy.ClampSupportedDropLevel(11) == 11, "DropLevel 11 preserved");
        Check(ArsenalPolicy.ClampSupportedDropLevel(21) == 21, "DropLevel 21 preserved");
        Check(ArsenalPolicy.ClampSupportedDropLevel(25) == 21, "DropLevel 25 clamped to 21");
        Check(ArsenalPolicy.ClampSupportedDropLevel(31) == 21, "DropLevel 31 clamped to 21");
        Check(ArsenalPolicy.ClampSupportedDropLevel(41) == 21, "DropLevel 41 clamped to 21");
        Check(ArsenalPolicy.ClampSupportedDropLevel(61) == 21, "DropLevel 61 clamped to 21");
        Check(ArsenalPolicy.ClampSupportedDropLevel(75) == 21, "DropLevel 75 clamped to 21");
    }

    private static void TestAll11ShieldRunePolishSpecs()
    {
        var all = ArsenalShieldPolishCatalog.All;
        Check(all.Length == 11 && ArsenalShieldPolishCatalog.ByActionGuid.Count == 11, "all 11 shield runes have unique polish specs");

        var expectedActions = ArsenalCatalog.ShieldRunes.ToDictionary(r => r.Key, r => r.ActionGuid);
        foreach (var s in all)
        {
            Check(expectedActions.TryGetValue(s.Key, out long expAction) && s.ActionGuid == expAction,
                $"polish {s.Key} matches ShieldRunes ActionGuid");
            Check(s.AnimationGuid > 0, $"polish {s.Key} has positive AnimationGuid");
            Check(s.BoneId == ArsenalCatalog.CharacterBoneLeftHandShieldSocket,
                $"polish {s.Key} binds LeftHandShieldSocket (1006), not 1000/1003");
            Check(s.StartupFrames > 0 && s.ActiveFrames > 0 && s.RecoveryFrames > 0 &&
                  s.StartupFrames + s.ActiveFrames + s.RecoveryFrames == s.TotalFrames,
                $"polish {s.Key} segments sum to TotalFrames={s.TotalFrames}");
            Check(s.ActiveStartFrame == s.StartupFrames &&
                  s.RecoveryStartFrame == s.StartupFrames + s.ActiveFrames &&
                  s.InterruptActionFrame >= s.RecoveryStartFrame &&
                  s.InterruptMoveFrame >= s.InterruptActionFrame &&
                  s.InterruptAllFrame >= s.InterruptMoveFrame &&
                  s.InterruptAllFrame < s.TotalFrames &&
                  s.QueueingStartFrame >= s.ActiveStartFrame &&
                  s.QueueingStartFrame < s.TotalFrames,
                $"polish {s.Key} section & interrupt ordering valid");
            Check(s.DamageSchool == ArsenalShieldPolishCatalog.DamageSchoolPhysical,
                $"polish {s.Key} fixes DamageSchool to Physical (9), removing Plague (7)");
            Check(s.VisualType == ArsenalShieldPolishCatalog.DamageVisualCrushLight ||
                  s.VisualType == ArsenalShieldPolishCatalog.DamageVisualCrushHeavy,
                $"polish {s.Key} uses CrushLight/CrushHeavy visual (not Plague 13 / SlashLight 2)");
            Check(s.FocusCostRebalance is 25 or 50 or 75 or 100,
                $"polish {s.Key} rebalance Focus cost tiered ({s.FocusCostRebalance})");

            int prevEnd = 0;
            for (int i = 0; i < s.Colliders.Length; ++i)
            {
                var c = s.Colliders[i];
                Check(c.ColliderGuid == ArsenalCatalog.WeaponColliderImpactGuid,
                    $"polish {s.Key} collider[{i}] uses player-shield WeaponColliderImpactGuid (not enemy-only Impact2m)");
                Check(c.SubDamageId == i && c.StartFrame >= s.ActiveStartFrame && c.EndFrame <= s.RecoveryStartFrame &&
                      c.StartFrame < c.EndFrame && c.StartFrame >= prevEnd,
                    $"polish {s.Key} collider[{i}] [{c.StartFrame},{c.EndFrame}] SubDamageId={c.SubDamageId} ordered");
                Check(c.DamageCompoundingMod >= -0.70 && c.DamageCompoundingMod <= 0.60 && c.BasePoiseOffset > 0 && c.KickbackMulti > 0,
                    $"polish {s.Key} collider[{i}] balanced strike multipliers");
                prevEnd = c.EndFrame;
            }
            if (s.Colliders.Length > 0)
            {
                double totalMult = s.Colliders.Sum(c => 1.0 + c.DamageCompoundingMod);
                Check(totalMult <= 2.50, $"polish {s.Key} total melee damage multiplier {totalMult:F2}x <= 2.50x");
            }

            foreach (var ts in s.TimeScales)
            {
                Check(ts.StartFrame >= 0 && ts.EndFrame <= s.TotalFrames && ts.StartFrame < ts.EndFrame && ts.BaseLine > 0.5 && ts.BaseLine <= 2.0,
                    $"polish {s.Key} TimeScale [{ts.StartFrame}..{ts.EndFrame}] x{ts.BaseLine} valid");
            }

            var curveKeys = ArsenalShieldPolishCatalog.BuildSteeringCurveKeys(s.SteeringWindows, s.TotalFrames);
            Check(curveKeys.Count >= 2 && curveKeys[0].Frame == 0 && curveKeys[^1].Frame == s.TotalFrames,
                $"polish {s.Key} steering curve spans [0..{s.TotalFrames}] ({curveKeys.Count} keys)");
            Check(curveKeys.All(k => k.Value >= 0.0 && k.Value <= 1.0),
                $"polish {s.Key} steering curve values in [0, 1]");

            foreach (var ex in s.ExtraSections)
                Check(ex.StartFrame >= 0 && ex.EndFrame <= s.TotalFrames && ex.StartFrame < ex.EndFrame,
                    $"polish {s.Key} extra section {ex.SectionId} [{ex.StartFrame}..{ex.EndFrame}] valid");

            if (s.Shockwave != null)
                Check(s.Shockwave.SpawnFrame >= s.ActiveStartFrame && s.Shockwave.UnspawnFrame > s.Shockwave.SpawnFrame &&
                      s.Shockwave.UnspawnFrame <= s.TotalFrames && s.Shockwave.ForwardOffsetMeters >= 0.0,
                    $"polish {s.Key} shockwave [{s.Shockwave.SpawnFrame}..{s.Shockwave.UnspawnFrame}] valid");

            int prevCue = -1;
            Check(s.ViewCues.Length >= 1 && s.ViewCues.Length < 31, $"polish {s.Key} has >= 1 ViewCue");
            foreach (var vc in s.ViewCues)
            {
                Check(vc.Frame > prevCue && vc.Frame < s.TotalFrames && vc.ShakeStrength == 0.0f && vc.PlayImpactAudio,
                    $"polish {s.Key} view cue f{vc.Frame} audio-only (zero shake leak)");
                prevCue = vc.Frame;
            }
            if (s.Colliders.Length > 0)
            {
                Check(s.ViewCues.Length == s.Colliders.Length, $"polish {s.Key} ViewCue count matches Colliders count");
                for (int ci = 0; ci < s.Colliders.Length; ++ci)
                    Check(s.ViewCues[ci].Frame >= s.Colliders[ci].StartFrame && s.ViewCues[ci].Frame <= s.Colliders[ci].EndFrame,
                        $"polish {s.Key} ViewCue[{ci}] f{s.ViewCues[ci].Frame} inside collider[{ci}] [{s.Colliders[ci].StartFrame}..{s.Colliders[ci].EndFrame}]");
            }
            if (s.Shockwave != null && s.Colliders.Length > 0)
            {
                bool nearAnyCollider = s.Colliders.Any(c => s.Shockwave.SpawnFrame >= c.StartFrame - 1 && s.Shockwave.SpawnFrame <= c.EndFrame);
                Check(nearAnyCollider, $"polish {s.Key} shockwave f{s.Shockwave.SpawnFrame} inside impact collider window");
            }
        }

        // Targeted mechanism & trim checks
        var charge = ArsenalShieldPolishCatalog.ByActionGuid[1104661929174562390L];
        Check(charge.TotalFrames == 220 && charge.HasBlock &&
              charge.BlockingItemSize == ArsenalShieldPolishCatalog.BlockingItemSizeMedium &&
              charge.Colliders.All(c => c.KnockDown),
            "shield_charge trimmed to 220f with Medium HasBlock and KnockDown on both hits");
        var dash = ArsenalShieldPolishCatalog.ByActionGuid[492988636708932084L];
        Check(dash.Colliders[^1].KnockDown && dash.Colliders[^1].BasePoiseOffset >= 10.0,
            "shield_specialDash finisher knocks down with strong poise damage");
        var rush = ArsenalShieldPolishCatalog.ByActionGuid[2419142986628841105L];
        Check(rush.HasBlock && rush.BlockingItemSize == ArsenalShieldPolishCatalog.BlockingItemSizeGreat && rush.PowerArmour >= 1.0,
            "shield_shieldRush has Great HasBlock + PowerArmour");
        var dodge = ArsenalShieldPolishCatalog.ByActionGuid[2437118604898205902L];
        Check(dodge.ExtraSections.Any(e => e.SectionId == ArsenalShieldPolishCatalog.SectionInvincibility) &&
              dodge.ExtraSections.Any(e => e.SectionId == ArsenalShieldPolishCatalog.SectionDodging) &&
              dodge.SteeringWindows.Length == 2,
            "shield_specialDodge has Invincibility + Dodging backstep + counter-lunge steering");
        var slam = ArsenalShieldPolishCatalog.ByActionGuid[3773702639468295871L];
        Check(slam.Shockwave != null && slam.ExtraSections.Any(e => e.SectionId == ArsenalShieldPolishCatalog.SectionInAir),
            "shield_specialSlam has InAir leap sections and seismic shockwave");
        var threeHit = ArsenalShieldPolishCatalog.ByActionGuid[275304906962451527L];
        Check(threeHit.Colliders.Length == 3 && threeHit.TimeScales.Length >= 3 && threeHit.SteeringWindows.Length == 3 &&
              threeHit.Shockwave != null && threeHit.Shockwave.SpawnFrame == 89 && threeHit.ViewCues.Length == 3,
            "shield_specialMultiHitThreeHit has 3-hit steering, hold compression, f89 ground-slam shockwave & 3 view cues");
        var medThrow = ArsenalShieldPolishCatalog.ByActionGuid[1926435650713038136L];
        Check(medThrow.Colliders.Length == 4 && medThrow.ViewCues.Length == 4,
            "shield_shieldThrow covers close swipe + outbound flight + return flight + catch whirl (4 colliders & 4 view cues)");
        var lightThrow = ArsenalShieldPolishCatalog.ByActionGuid[1509863855119400446L];
        Check(lightThrow.TimeScales.Length == 3 &&
              lightThrow.TimeScales[0].BaseLine < 1.0 &&
              lightThrow.TimeScales[1].BaseLine > 1.3,
            "shield_throw has 3 TimeScaleRegions: slow back-turn coil (<1.0x) into fast whip-snap release (>1.3x)");

        // Assert zero PlayerCameraShake / OnStartPlayback references in ArsenalShieldFeedback.cs code lines
        string feedbackPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../src/Arsenal/ArsenalShieldFeedback.cs"));
        if (File.Exists(feedbackPath))
        {
            string fbCode = string.Join("\n", File.ReadAllLines(feedbackPath).Where(l => !l.TrimStart().StartsWith("//")));
            Check(!fbCode.Contains("PlayerCameraShake") && !fbCode.Contains("OnStartPlayback") && !fbCode.Contains("CameraControlAPI"),
                "ArsenalShieldFeedback.cs has zero PlayerCameraShake/OnStartPlayback rumble-leak calls");
        }

        // Verify TimeScale evaluation & pitch-neutral audio seek calculations across all 11 runes
        foreach (var p in all)
        {
            double fullRealSec = ArsenalShieldPolishCatalog.ComputeScaledRealSeconds(p.TimeScales, 0, p.TotalFrames);
            double fullRawSec = p.TotalFrames / (double)ArsenalCatalog.ActionFrameRate;
            Check(fullRealSec > 0.2 && fullRealSec <= fullRawSec + 0.001,
                $"polish {p.Key} scaled duration {fullRealSec:F3}s <= raw {fullRawSec:F3}s");
            if (p.Colliders.Length > 0)
            {
                int seekMs = ArsenalShieldPolishCatalog.ComputePitchNeutralAudioSeekMs(p.TimeScales, 0, p.Colliders[0].StartFrame);
                Check(seekMs >= 0 && seekMs <= 160,
                    $"polish {p.Key} pre-impact audio drift kept tight ({seekMs}ms <= 160ms, pitch-neutral)");
            }
        }

        var cfgDefaults = new ArsenalConfig();
        Check(cfgDefaults.EnableBucklerRicochet && cfgDefaults.EnableShieldRuneRebalance && cfgDefaults.EnableShieldShockwave && cfgDefaults.EnableShieldViewFeedback,
            "T-131 config toggles (including enable_buckler_ricochet) default true");
    }

    private static void TestSmoothBoomerangTrajectory()
    {
        // High-speed outbound launch (42 m/s) with combined distance & time decay toward 16 m/s.
        ArsenalBucklerPolicy.ComputeBoomerangVelocity(0.0, false, 0.42, 0, 1, 0, 0, 1, 0, 0, 1, 1.35,
            out double vx0, out _, out double vz0, out bool catch0);
        ArsenalBucklerPolicy.ComputeBoomerangVelocity(0.18, false, 0.42, 0, 1, 4.5, 0, 1, 0, 0, 1, 1.35,
            out double vx1, out _, out double vz1, out bool catch1);
        ArsenalBucklerPolicy.ComputeBoomerangVelocity(0.28, false, 0.42, 0, 1, 9.0, 0, 1, 0, 0, 1, 1.35,
            out _, out _, out double vz2, out bool catch2);
        Check(!catch0 && !catch1 && !catch2 && Math.Abs(vx0) < 1e-6 &&
              vz0 >= 40.0 && vz1 > 15.0 && vz1 < vz0 && vz2 < vz1,
            $"boomerang outbound launches fast and decays by distance (t=0 vz={vz0:F2} -> d=4.5 vz={vz1:F2} -> d=9.0 vz={vz2:F2})");

        // Negative control at apex U-turn (t=0.42): velocity MUST curve laterally, NOT collinear 180-deg snap!
        ArsenalBucklerPolicy.ComputeBoomerangVelocity(0.42, true, 0.42, 0, 1, 5.5, 0, 1, 0, 0, 1, 1.35,
            out double vxApex, out _, out double vzApex, out bool catchApex);
        Check(!catchApex && Math.Abs(vxApex) > 5.0,
            $"negative control: apex U-turn curves laterally (vx={vxApex:F2}, vz={vzApex:F2}), not abrupt 180 snap");

        // Homing return acceleration & catch termination
        ArsenalBucklerPolicy.ComputeBoomerangVelocity(0.75, true, 0.42, 1.0, 1, 4.0, 0, 1, 0, 0, 1, 1.35,
            out double vxRet, out _, out double vzRet, out bool catchFar);
        double retSpeed = Math.Sqrt(vxRet * vxRet + vzRet * vzRet);
        Check(!catchFar && vzRet < 0 && retSpeed > 25.0,
            $"boomerang return accelerates crisply toward owner (speed={retSpeed:F2}, vz={vzRet:F2})");

        ArsenalBucklerPolicy.ComputeBoomerangVelocity(0.95, true, 0.42, 0.4, 1, 0.8, 0, 1, 0, 0, 1, 1.35,
            out _, out _, out _, out bool catchNear);
        Check(catchNear, "boomerang catches cleanly inside 1.35m catch radius");

        double spd0 = ArsenalBucklerPolicy.ComputeRicochetSpeed(1, 3.0);
        double spdFar = ArsenalBucklerPolicy.ComputeRicochetSpeed(5, 10.0);
        Check(spd0 >= 34.0 && spdFar >= ArsenalBucklerCatalog.RicochetMinSpeed && spd0 > spdFar,
            $"ricochet speed starts brisk ({spd0:F2} m/s) and respects fast floor ({spdFar:F2} >= {ArsenalBucklerCatalog.RicochetMinSpeed:F1})");
    }

    private static void TestCaptainAmericaRicochetPolicy()
    {
        var candidates = new List<RicochetCandidate>
        {
            new(201, 0, 1, 5),   // directly ahead
            new(202, 4, 1, 5),   // right of A
            new(203, 4, 1, 9),   // deeper right
            new(204, 0, 1, -6),  // behind hero (should NOT be selected for initial forward snap)
            new(205, 0, 1, 25),  // beyond 16m maxOwnerRadius
        };

        bool gotFwd = ArsenalBucklerPolicy.SelectInitialForwardTarget(
            0, 1, 0.5, 0, 1, 0, 0, candidates,
            ArsenalBucklerCatalog.RicochetOutboundAssistRadius,
            ArsenalBucklerCatalog.RicochetMaxOwnerRadius,
            ArsenalBucklerCatalog.RicochetOutboundAssistMinDot, out var first);
        Check(gotFwd && first.EntityRaw == 201, "initial forward cone selects enemy ahead (201), ignores behind/distant");

        // Multi-enemy spread: visits unhit enemies 202 and 203 before ever repeating 201
        var hitSet = new HashSet<ulong> { 201 };
        bool gotSecond = ArsenalBucklerPolicy.SelectNextRicochetTarget(
            0, 1, 5, 0, 0, 201, hitSet, candidates,
            ArsenalBucklerCatalog.RicochetSearchRadius,
            ArsenalBucklerCatalog.RicochetMaxOwnerRadius, out var second);
        Check(gotSecond && second.EntityRaw == 202, "first ricochet picks nearest fresh enemy (202)");

        hitSet.Add(202);
        bool gotThird = ArsenalBucklerPolicy.SelectNextRicochetTarget(
            4, 1, 5, 0, 0, 202, hitSet, candidates,
            ArsenalBucklerCatalog.RicochetSearchRadius,
            ArsenalBucklerCatalog.RicochetMaxOwnerRadius, out var third);
        Check(gotThird && third.EntityRaw == 203, "second ricochet picks remaining fresh enemy (203), never out-of-range 205");

        // Two-enemy ping-pong once all nearby targets have been tagged once
        var twoOnly = new List<RicochetCandidate> { new(201, 0, 1, 5), new(202, 4, 1, 5) };
        var bothHit = new HashSet<ulong> { 201, 202 };
        bool pingPong = ArsenalBucklerPolicy.SelectNextRicochetTarget(
            4, 1, 5, 0, 0, 202, bothHit, twoOnly, 10.0, 16.0, out var backToA);
        Check(pingPong && backToA.EntityRaw == 201, "two enemies already tagged -> ping-pongs back from B to A");

        // Single-enemy -> no secondary bounce target, returns false so boomerang comes back
        var singleOnly = new List<RicochetCandidate> { new(201, 0, 1, 5) };
        bool noneLeft = ArsenalBucklerPolicy.SelectNextRicochetTarget(
            0, 1, 5, 0, 0, 201, singleOnly.Select(c => c.EntityRaw).ToHashSet(), singleOnly, 10.0, 16.0, out _);
        Check(!noneLeft, "single enemy -> no secondary ricochet target (returns cleanly to hand)");

        // Negative control: approaching BEFORE crossing center (dot > 0) MUST NEVER redirect early,
        // even inside coreRadius! Must only trigger after horizontal crossing (dot <= 0).
        bool early = ArsenalBucklerPolicy.HasPassedThroughTarget(0, 1, 4.9, 0, 0, 23.0, 0, 1, 5, 0.01, true, 0.45, 1.25, 0.05, out _);
        bool approaching = ArsenalBucklerPolicy.HasPassedThroughTarget(0, 1, 4.5, 0, 0, 23.0, 0, 1, 5, 0.08, true, 0.45, 1.25, 0.05, out _);
        bool closeBeforeCrossing = ArsenalBucklerPolicy.HasPassedThroughTarget(0, 1, 4.85, 0, 0, 23.0, 0, 1, 5, 0.08, true, 0.45, 1.25, 0.05, out _);
        bool passed = ArsenalBucklerPolicy.HasPassedThroughTarget(0, 1, 5.35, 0, 0, 23.0, 0, 1, 5, 0.08, true, 0.45, 1.25, 0.05, out _);
        Check(!early && !approaching && !closeBeforeCrossing && passed,
            "negative control: pass-through NEVER reverses while approaching (dot>0); triggers strictly after crossing center");

        // Dynamic ricochet damage & poise curve tests
        ArsenalBucklerPolicy.ComputeDynamicRicochetStrike(1, 3.0, 0.12, 26.0, out double modFastClose, out double poiseFastClose);
        ArsenalBucklerPolicy.ComputeDynamicRicochetStrike(1, 9.5, 0.55, 22.0, out double modSlowFar, out double poiseSlowFar);
        ArsenalBucklerPolicy.ComputeDynamicRicochetStrike(4, 3.0, 0.12, 26.0, out double modLate, out _);
        double scaleFast = 1.0 + modFastClose;
        double scaleSlow = 1.0 + modSlowFar;
        double scaleLate = 1.0 + modLate;
        Check(scaleFast > scaleSlow && scaleFast > scaleLate &&
              scaleFast <= ArsenalBucklerCatalog.RicochetMaxScale && scaleFast >= ArsenalBucklerCatalog.RicochetMinScale,
            $"dynamic ricochet damage scales cleanly (fastClose={scaleFast:F3} > slowFar={scaleSlow:F3}, lateDecay={scaleLate:F3})");
        Check(poiseFastClose >= 6.0 && poiseFastClose <= 22.0 && poiseFastClose > poiseSlowFar,
            $"dynamic ricochet poise visibly builds stagger (fastClose={poiseFastClose:F2} > slowFar={poiseSlowFar:F2})");

        TestHpAwareRicochetAlgorithm();
    }

    private static void TestHpAwareRicochetAlgorithm()
    {
        const double heroMaxHp = 150.0;
        Check(ArsenalBucklerCatalog.RicochetMaxBounces == 7 &&
              ArsenalBucklerCatalog.RicochetMaxHitsPerEntity == 3,
            "default max ricochet bounces upgraded to 7 and maxHitsPerEntity defaults to 3");

        // 1. Boss / Giant Elite (sizeRatio = 6.0): Fire-Throw-tier (~0.85x..1.05x) instead of severe suppression
        ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(0, 0, 0, 900.0, 900.0, heroMaxHp, 1, false, 2.0, out double bossFullMod, out _);
        ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(1, 0, 1, 270.0, 900.0, heroMaxHp, 1, false, 3.0, out double bossLowMod, out _);
        double bossFullScale = 1.0 + bossFullMod;
        double bossLowScale = 1.0 + bossLowMod;
        Check(bossFullScale >= 0.70 && bossFullScale <= 1.05 && bossLowScale < bossFullScale,
            $"boss scale benchmarked cleanly without over-nerf (full={bossFullScale:F3}, b1={bossLowScale:F3})");

        // 2. Single regular mob opener (2.0m close range ~1.20x Fire-Throw tier) + distance falloff (2m > 6m > 10m)
        ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(0, 0, 0, 200.0, 200.0, heroMaxHp, 1, false, 2.0, out double closeMod, out _);
        ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(0, 0, 0, 200.0, 200.0, heroMaxHp, 1, false, 6.0, out double midMod, out _);
        ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(0, 0, 0, 200.0, 200.0, heroMaxHp, 1, false, 10.0, out double farMod, out _);
        double sClose = 1.0 + closeMod, sMid = 1.0 + midMod, sFar = 1.0 + farMod;
        Check(sClose >= 1.15 && sClose <= 1.35 && sClose > sMid && sMid > sFar && sFar >= 0.55,
            $"Fire-Throw opener & distance falloff cleanly calibrated (2m={sClose:F3} > 6m={sMid:F3} > 10m={sFar:F3})");

        // 3. Monotonic per-bounce decay across bounces 0..7
        double[] bounceScales = new double[8];
        for (int b = 0; b < 8; ++b)
        {
            ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(b, 0, 0, 200.0, 200.0, heroMaxHp, 4, false, 3.0, out double bMod, out _);
            bounceScales[b] = 1.0 + bMod;
        }
        bool monotonic = true;
        for (int b = 1; b < 8; ++b)
            if (bounceScales[b] >= bounceScales[b - 1]) monotonic = false;
        Check(monotonic && bounceScales[7] >= ArsenalBucklerCatalog.RicochetMinScale,
            $"per-bounce decay decreases cleanly 0..7 ({bounceScales[0]:F2} -> {bounceScales[3]:F2} -> {bounceScales[7]:F2})");

        // 4. Full 4-regular-mob pack simulation with 7 max bounces (A, B, C, D at 320 HP each, base hit = 200)
        var hp = new Dictionary<ulong, double> { [1] = 320.0, [2] = 320.0, [3] = 320.0, [4] = 320.0 };
        var hits = new Dictionary<ulong, int> { [1] = 0, [2] = 0, [3] = 0, [4] = 0 };
        var order = new Dictionary<ulong, int>();
        var pos = new Dictionary<ulong, (double X, double Z)>
        {
            [1] = (0.0, 4.0),
            [2] = (3.5, 4.5),
            [3] = (-2.5, 6.5),
            [4] = (1.5, 8.0),
        };
        int uniqueCount = 0;
        ulong curTarget = 1;
        double curX = 0.0, curZ = 4.0;
        double hopDist = 4.0;

        for (int step = 0; step <= ArsenalBucklerCatalog.RicochetMaxBounces; ++step)
        {
            if (!order.ContainsKey(curTarget)) order[curTarget] = uniqueCount++;
            int hc = hits[curTarget];
            ArsenalBucklerPolicy.ComputeHpAwareRicochetStrike(
                step, order[curTarget], hc, hp[curTarget], 320.0, heroMaxHp, 4, false, hopDist, out double mod, out _);
            hp[curTarget] = System.Math.Max(0.0, hp[curTarget] - 200.0 * (1.0 + mod));
            hits[curTarget] = hc + 1;

            if (step == ArsenalBucklerCatalog.RicochetMaxBounces) break;

            var cands = pos
                .Where(kv => hp[kv.Key] > 0.0)
                .Select(kv => new RicochetCandidate(kv.Key, kv.Value.X, 0.78, kv.Value.Z, hp[kv.Key], 320.0))
                .ToList();
            bool hasNext = ArsenalBucklerPolicy.SelectNextRicochetTarget(
                curX, 0.78, curZ, 0.0, 0.0, curTarget, null, cands,
                ArsenalBucklerCatalog.RicochetSearchRadius,
                ArsenalBucklerCatalog.RicochetMaxOwnerRadius,
                out var next, hits, ArsenalBucklerCatalog.RicochetMaxHitsPerEntity, heroMaxHp);
            if (!hasNext) break;
            hopDist = System.Math.Sqrt((next.X - curX) * (next.X - curX) + (next.Z - curZ) * (next.Z - curZ));
            curTarget = next.EntityRaw;
            curX = next.X;
            curZ = next.Z;
        }

        int killed = hp.Values.Count(v => v <= 0.0);
        Check(hits.Values.Sum() == 8 && killed >= 1 &&
              hits.Values.All(h => h >= 1 && h <= ArsenalBucklerCatalog.RicochetMaxHitsPerEntity),
            $"7-bounce 4-mob chain lands 8 hits (per-mob=[{string.Join(",", hits.Values)}], {killed}/4 finished cleanly)");
    }

    private static void TestShieldFeedbackTracker()
    {
        var tracker = new ShieldFeedbackTracker();
        var cues = new List<int>();
        long threeHitGuid = 275304906962451527L;
        long nonShieldGuid = 2760015982029307480L; // doubleCrush
        IntPtr viewA = new IntPtr(0x1001);
        IntPtr viewB = new IntPtr(0x1002);

        // Non-shield action fires 0 cues
        tracker.Advance(viewA, nonShieldGuid, 1.0f, cues);
        Check(cues.Count == 0, "non-shield action fires 0 shield feedback cues");

        // Three-hit triggers f46 (0.767s), f89 (1.483s), f138 (2.30s) once each (unscaled mode)
        tracker.Advance(viewA, threeHitGuid, 0.50f, cues);
        Check(cues.Count == 0, "before first hit cue f46 -> 0 cues");
        tracker.Advance(viewA, threeHitGuid, 0.78f, cues);
        Check(cues.Count == 1 && cues[0] == 0, "crosses hit 1 cue f46");
        tracker.Advance(viewA, threeHitGuid, 0.90f, cues);
        Check(cues.Count == 0, "hit 1 cue does not double-fire");
        tracker.Advance(viewA, threeHitGuid, 1.50f, cues);
        Check(cues.Count == 1 && cues[0] == 1, "crosses hit 2 cue f89");
        tracker.Advance(viewA, threeHitGuid, 2.35f, cues);
        Check(cues.Count == 1 && cues[0] == 2, "crosses hit 3 finisher cue f138");

        // Rewind/replay on same view resets fired mask
        tracker.Advance(viewA, threeHitGuid, 0.10f, cues);
        Check(cues.Count == 0, "rewind clears fired mask without firing");
        tracker.Advance(viewA, threeHitGuid, 0.78f, cues);
        Check(cues.Count == 1 && cues[0] == 0, "replayed hit 1 fires again cleanly");

        // View pointer switch resets cleanly
        tracker.Advance(viewB, threeHitGuid, 0.78f, cues);
        Check(cues.Count == 1 && cues[0] == 0, "new ActionView instance fires hit 1 cleanly");

        // Verify Quantum timeline-second retiming compensates local TimeScaleRegions without double-scaling
        var threeHitSpec = ArsenalShieldPolishCatalog.ByActionGuid[threeHitGuid];
        ArsenalShieldPolishCatalog.ComputeTimelineAudioRetiming(threeHitSpec, out var swings, out float voiceSec, out float muteSec);
        bool strictlyIncreasingAndBeforeCues = swings.Length == 3 &&
            swings[0] < swings[1] && swings[1] < swings[2] &&
            swings[0] < threeHitSpec.ViewCues[0].Frame / 60.0f &&
            swings[1] < threeHitSpec.ViewCues[1].Frame / 60.0f &&
            swings[2] < threeHitSpec.ViewCues[2].Frame / 60.0f;
        double f89Lead = (threeHitSpec.ViewCues[1].Frame / 60.0) - swings[1];
        double expectedScale = ArsenalShieldPolishCatalog.EvaluateTimeScaleAtFrame(threeHitSpec.TimeScales, threeHitSpec.ViewCues[1].Frame - 4.0);
        Check(strictlyIncreasingAndBeforeCues && voiceSec > 0.0f && voiceSec <= swings[0] &&
              muteSec >= threeHitSpec.TotalFrames / 60.0f + 3.0f &&
              f89Lead >= 0.12 * expectedScale - 0.002,
            $"ComputeTimelineAudioRetiming aligns 3 swings + voice shout in Quantum frame/60s (f89Lead={f89Lead:F3}s, localScale={expectedScale:F2})");
    }

    private static void TestRuneIconsCatalog()
    {
        Check(ArsenalRuneIconCatalog.AllSpecs.Length == 15, "15 embedded rune icon overrides declared (11 shield + 4 two-handed plug)");
        Check(ArsenalRuneIconCatalog.AllRuneIconCatalogGuids().Count == 15, "15 unique RuneGuids in ArsenalRuneIconCatalog");
        Check(ArsenalRuneIconCatalog.AllRuneActionIconGuids().Count == 15, "15 unique ActionGuids in ArsenalRuneIconCatalog");
        Check(ArsenalRuneIconCatalog.IsOverrideComplete(15, 15) && !ArsenalRuneIconCatalog.IsOverrideComplete(14, 15),
            "IsOverrideComplete requires all 15 item and 15 action icons");

        // Prototype spell runes from Exotics are explicitly excluded from public port.
        var excludedPrototypeSpells = new HashSet<long>
        {
            88081414186259789L,
            3901641949830016107L,
            4398407026854132831L,
        };
        foreach (var spec in ArsenalRuneIconCatalog.AllSpecs)
        {
            Check(spec.ResourceName.StartsWith(ArsenalRuneIconCatalog.ResourcePrefix, StringComparison.Ordinal) &&
                  spec.ResourceName.EndsWith(".png", StringComparison.Ordinal),
                $"rune icon resource name formatted for {spec.Key}");
            Check(!excludedPrototypeSpells.Contains(spec.RuneGuid), $"prototype spell excluded: {spec.Key}");
        }
    }

    private static void TestPlagueWhipPolicyAndPhysics()
    {
        Check(PlagueWhipPolicy.IsPlagueWhipView(ArsenalCatalog.PlagueWhipItemGuid, "other"), "matches PlagueWhip ItemGuid view");
        Check(PlagueWhipPolicy.IsPlagueWhipView(ArsenalCatalog.PlagueWhipOriginalPrefabWeaponDataGuid, "other"), "matches PlagueWhip prefab WeaponData view");
        Check(PlagueWhipPolicy.IsPlagueWhipView(0, "hero_whipAView(Clone)"), "matches whipAView prefab clone name");
        Check(!PlagueWhipPolicy.IsPlagueWhipView(0, "swordView"), "rejects unrelated weapon view");

        Check(PlagueWhipPolicy.ShouldAddWhipRuneCompatibility(new[] { 1, 2 }) &&
              !PlagueWhipPolicy.ShouldAddWhipRuneCompatibility(new[] { 1, ArsenalCatalog.WeaponClassWhip }),
            "whip plague rune compat adds WeaponClassWhip once");
        Check(PlagueWhipPolicy.ShouldAddWhipRiposteFinisher(new[] { ArsenalCatalog.WeaponClassStraightSword }) &&
              !PlagueWhipPolicy.ShouldAddWhipRiposteFinisher(new[] { ArsenalCatalog.WeaponClassStraightSword, ArsenalCatalog.WeaponClassWhip }),
            "whip riposte finisher requires StraightSword donor and avoids duplicates");

        float closeMult = PlagueWhipPolicy.ComputePlagueWhipTipMultiplier(0.0f);
        float farMult = PlagueWhipPolicy.ComputePlagueWhipTipMultiplier(5.0f);
        Check(Math.Abs(closeMult - ArsenalCatalog.PlagueWhipTipMinMult) < 1e-4f &&
              Math.Abs(farMult - ArsenalCatalog.PlagueWhipTipMaxMult) < 1e-4f &&
              farMult > 1.5f,
            $"Plague Whip tip multiplier spans {closeMult:F2}x..{farMult:F2}x");
        Check(PlagueWhipPolicy.ShouldApplyWhipTipBonus(0, true, ArsenalCatalog.PlagueWhipItemGuid, true, false) &&
              !PlagueWhipPolicy.ShouldApplyWhipTipBonus(ArsenalCatalog.DamageFlagBackstab, true, ArsenalCatalog.PlagueWhipItemGuid, true, false) &&
              !PlagueWhipPolicy.ShouldApplyWhipTipBonus(0, true, 12345L, true, false),
            "tip bonus applies only to non-backstab melee hits on PlagueWhip");

        Check(Math.Abs(PlagueWhipPhysicsPolicy.ComputeUniformWhipScale(2f, 2f, 2f) - 2f) < 1e-4f, "ComputeUniformWhipScale preserves uniform scale");
        var restPos = new WhipVec3[PlagueWhipPhysicsPolicy.ExpectedBoneCount];
        var restRot = new WhipQuat[PlagueWhipPhysicsPolicy.ExpectedBoneCount];
        var segLens = new float[PlagueWhipPhysicsPolicy.CordBoneCount];
        for (int i = 0; i < PlagueWhipPhysicsPolicy.CordBoneCount; ++i)
        {
            restPos[i] = new WhipVec3(0f, 0.12f + i * 0.1f, 0f);
            restRot[i] = WhipQuat.Identity;
            segLens[i] = 0.1f;
        }
        restPos[PlagueWhipPhysicsPolicy.HandleBoneIndex] = WhipVec3.Zero;
        restRot[PlagueWhipPhysicsPolicy.HandleBoneIndex] = WhipQuat.Identity;
        var spec = new WhipRigSpec
        {
            RestPositions = restPos,
            RestRotations = restRot,
            SegmentLengths = segLens,
            TotalCordLength = 3.1f,
        };
        var solver = new WhipPhysicsSolver(spec);
        for (int i = 0; i < 60; ++i)
            solver.Step(new WhipVec3(0f, 1.5f, 0f), WhipQuat.Identity, 1f / 60f, 1f, false);
        Check(solver.BoneWorldPos.Length == PlagueWhipPhysicsPolicy.ExpectedBoneCount &&
              solver.TipWorldPos.IsFinite &&
              solver.BoneWorldPos[0].IsFinite,
            "WhipPhysicsSolver simulates 32-bone finite chain without NaN");
    }

    private static void TestOnlinePeerGatePolicy()
    {
        var baseCfg = new ArsenalConfig();
        string sig = ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(baseCfg);
        Check(sig.StartsWith("v1:", StringComparison.Ordinal) && sig.Length > 10, "simulation signature formatted cleanly");

        // Presentation-only flags MUST NOT change simulation signature (peers stay in sync regardless of UI language/icons/physics toggles).
        var presDiff = baseCfg with
        {
            UseEnglishText = !baseCfg.UseEnglishText,
            EnableRuneIcons = !baseCfg.EnableRuneIcons,
            EnableShieldViewFeedback = !baseCfg.EnableShieldViewFeedback,
            EnablePlagueWhipSoftPhysics = !baseCfg.EnablePlagueWhipSoftPhysics,
            EnablePlagueWhipInnatePlagueVfx = !baseCfg.EnablePlagueWhipInnatePlagueVfx,
            EnablePlagueWhipTelemetry = !baseCfg.EnablePlagueWhipTelemetry,
        };
        Check(ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(presDiff) == sig,
            "presentation-only flags leave simulation signature invariant");

        // Every simulation-affecting flag MUST alter simulation signature.
        var simVariants = new[]
        {
            baseCfg with { EnableShieldRunes = false },
            baseCfg with { EnableBucklerBoomerang = false },
            baseCfg with { EnableBucklerRicochet = false },
            baseCfg with { ShieldRunesAnyShield = true },
            baseCfg with { EnableShieldRuneRebalance = false },
            baseCfg with { EnableShieldShockwave = false },
            baseCfg with { EnablePlugAndPlayRunes = false },
            baseCfg with { EnableWeaponsAndQuivers = false },
            baseCfg with { EnableArmor = false },
            baseCfg with { EnableClearGems = false },
            baseCfg with { EnableBleedSystem = false },
            baseCfg with { EnableBombs = false },
            baseCfg with { EnableVendorStocking = false },
            baseCfg with { EnablePlagueWhip = false },
            baseCfg with { EnablePlagueWhipTipBonus = false },
        };
        foreach (var variant in simVariants)
        {
            Check(ArsenalOnlinePeerGatePolicy.ComputeSimulationSignature(variant) != sig,
                "simulation flag toggle changes capability signature");
        }

        // Gate evaluation matrix
        Check(ArsenalOnlinePeerGatePolicy.Evaluate(isOffline: true, gateEnabled: true, roomPresent: false, peers: null, sig).Allowed,
            "offline always allowed even with default allowOnlineCoop=false");

        var publicV1SoloBlocked = ArsenalOnlinePeerGatePolicy.Evaluate(
            isOffline: false, gateEnabled: true, roomPresent: true,
            peers: new[] { new OnlinePeerInfo(1, true, false, sig) }, sig);
        Check(!publicV1SoloBlocked.Allowed && publicV1SoloBlocked.Reason == "OnlineDisabledInPublicV1",
            "default allowOnlineCoop=false disables online rooms even when solo");

        var publicV1AllMatchedBlocked = ArsenalOnlinePeerGatePolicy.Evaluate(
            isOffline: false, gateEnabled: true, roomPresent: true,
            peers: new[] { new OnlinePeerInfo(1, true, false, sig), new OnlinePeerInfo(2, false, false, sig) }, sig);
        Check(!publicV1AllMatchedBlocked.Allowed && publicV1AllMatchedBlocked.Reason == "OnlineDisabledInPublicV1",
            "default allowOnlineCoop=false disables online rooms even when all peers match");

        var gateBypassBlocked = ArsenalOnlinePeerGatePolicy.Evaluate(
            isOffline: false, gateEnabled: false, roomPresent: true,
            peers: new[] { new OnlinePeerInfo(1, true, false, sig), new OnlinePeerInfo(2, false, false, null) }, sig,
            allowOnlineCoop: true);
        Check(!gateBypassBlocked.Allowed && gateBypassBlocked.Reason == "OnlinePeerGateRequired",
            "online_peer_gate=false cannot bypass unmodded peers even with allowOnlineCoop=true");

        Check(!ArsenalOnlinePeerGatePolicy.Evaluate(isOffline: false, gateEnabled: true, roomPresent: false, peers: null, sig, allowOnlineCoop: true).Allowed,
            "online room missing fails closed");
        Check(ArsenalOnlinePeerGatePolicy.Evaluate(false, true, true, new[] { new OnlinePeerInfo(1, true, false, sig) }, sig, allowOnlineCoop: true).Allowed,
            "solo online room allowed when allowOnlineCoop=true");
        Check(ArsenalOnlinePeerGatePolicy.Evaluate(false, true, true, new[]
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(2, false, false, sig),
        }, sig, allowOnlineCoop: true).Allowed, "all active peers matched -> allowed when allowOnlineCoop=true");

        var missingVerdict = ArsenalOnlinePeerGatePolicy.Evaluate(false, true, true, new[]
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(2, false, false, null),
        }, sig, allowOnlineCoop: true);
        Check(!missingVerdict.Allowed && missingVerdict.MissingActors.SequenceEqual(new[] { 2 }),
            "unmodded peer blocks entire room and reports missing actor");

        var mismatchVerdict = ArsenalOnlinePeerGatePolicy.Evaluate(false, true, true, new[]
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(3, false, false, "v1:DEAD0000BEEF0000"),
        }, sig, allowOnlineCoop: true);
        Check(!mismatchVerdict.Allowed && mismatchVerdict.MismatchActors.SequenceEqual(new[] { 3 }),
            "config/version mismatch peer blocks room and reports mismatch actor");

        Check(ArsenalOnlinePeerGatePolicy.Evaluate(false, true, true, new[]
        {
            new OnlinePeerInfo(1, true, false, sig),
            new OnlinePeerInfo(2, false, true, null),
        }, sig, allowOnlineCoop: true).Allowed, "inactive unmodded player ignored while inactive");
    }

    private static void TestNativeDetourCoordinator()
    {
        var target = new IntPtr(0x771122);
        var h1 = new IntPtr(0x1111);
        var h2 = new IntPtr(0x2222);
        bool attached = false, detached = false;
        var acq1 = Nrfw.NativeDetourCoordinator.Acquire(target, h1, _ => false, _ =>
        {
            attached = true;
            return (new IntPtr(0x9999), () => { detached = true; });
        });
        var acq2 = Nrfw.NativeDetourCoordinator.Acquire(target, h2, _ => true, _ => throw new InvalidOperationException("should reuse"));
        Check(attached && acq1.Kind == Nrfw.NativeDetourCoordinator.AcquireKind.InstalledPrimary &&
              acq2.Kind == Nrfw.NativeDetourCoordinator.AcquireKind.JoinedExisting,
            "NativeDetourCoordinator shares single detour across Necromancy and PlagueWhip");
        Nrfw.NativeDetourCoordinator.Release(target, h1);
        Check(!detached, "detour stays attached while second consumer active");
        Nrfw.NativeDetourCoordinator.Release(target, h2);
        Check(detached, "detour detaches cleanly once last consumer releases");
    }

    private static void TestBucklerViewWrapperPolicy()
    {
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(false, true, true, true, false, false, false, false, false) == BucklerViewWrapperAction.Idle,
            "inactive view stays Idle when no active buckler wrapper exists");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(false, true, true, true, false, false, true, false, false) == BucklerViewWrapperAction.Retire,
            "inactive view retires existing buckler wrapper");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, false, true, true, false, false, true, false, false) == BucklerViewWrapperAction.Retire,
            "disabled boomerang retires existing buckler wrapper");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, false, false, false, false, false, false, false) == BucklerViewWrapperAction.Idle,
            "missing ready ticket keeps wrapper Idle");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, true, false, true, true, true, false, false) == BucklerViewWrapperAction.Retire,
            "live storage mismatch retires active buckler wrapper");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, true, true, false, false, false, false, false) == BucklerViewWrapperAction.Insert,
            "ready storage/clone triggers Insert when idle");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, true, true, true, true, true, false, false) == BucklerViewWrapperAction.Keep,
            "matching ctx and clone pointer keeps wrapper");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, true, true, false, true, true, false, false) == BucklerViewWrapperAction.Retire,
            "clone pointer change across session retires stale wrapper before re-insert");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, true, true, true, false, true, false, false) == BucklerViewWrapperAction.Retire,
            "AssetCtx pointer change retires stale wrapper");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, true, true, false, false, false, true, false) == BucklerViewWrapperAction.Idle,
            "pending drain defers Insert");
        Check(ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(true, true, true, true, false, false, false, false, true) == BucklerViewWrapperAction.Idle,
            "failed-for-ctx suppresses repeated Insert retries");
    }

    private static void TestStockItemRarityPolicy()
    {
        Check(ArsenalPolicy.ResolveStockItemRarity(isUnique: false, uniqueRarity: 1, defaultRarity: 0) == 0,
            "non-unique item uses default White rarity (0)");
        Check(ArsenalPolicy.ResolveStockItemRarity(isUnique: true, uniqueRarity: 0, defaultRarity: 0) == 0,
            "unique White item keeps White rarity (0)");
        Check(ArsenalPolicy.ResolveStockItemRarity(isUnique: true, uniqueRarity: 1, defaultRarity: 0) == 1,
            "unique Blue item (e.g. Clear Gem / Bleed Spike) uses UniqueRarity Blue (1)");
        Check(ArsenalPolicy.ResolveStockItemRarity(isUnique: true, uniqueRarity: 2, defaultRarity: 0) == 2,
            "unique Purple item uses UniqueRarity Purple (2)");
        Check(ArsenalPolicy.ResolveStockItemRarity(isUnique: true, uniqueRarity: 3, defaultRarity: 0) == 3,
            "unique Gold item uses UniqueRarity Gold (3)");
    }
}
