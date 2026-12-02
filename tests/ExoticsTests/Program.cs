using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NRFWExotics;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool condition, string name)
    {
        if (condition) { ++_passed; }
        else { ++_failed; Console.WriteLine("FAIL: " + name); }
    }

    private static void CheckThrows<TException>(Action action, string name) where TException : Exception
    {
        try
        {
            action();
            ++_failed;
            Console.WriteLine("FAIL (expected " + typeof(TException).Name + "): " + name);
        }
        catch (TException)
        {
            ++_passed;
        }
        catch (Exception e)
        {
            ++_failed;
            Console.WriteLine("FAIL (unexpected " + e.GetType().Name + "): " + name);
        }
    }

    private static int Main()
    {
        TestVersionAndCounts();
        TestGuidUniquenessAndZeroConflict();
        TestStrippedAssetGuidsZeroIntersection();
        TestPipePrefabsAndCustomPipeSpecs();
        TestPrototypeSpellSpecsAndNegatives();
        TestVendorBucketingAndToggles();
        TestOrbCompatibilityAndTextOverrides();
        TestFixedPointBounds();
        TestHealAuraRuneCollisionGuard();
        TestJawGutterAndPlagueWhipRound2();
        TestActionReferenceRepair();

        Console.WriteLine(_failed == 0
            ? $"ALL PASS (ExoticsTests: {_passed}/{_passed})"
            : $"FAILED (ExoticsTests: {_passed} passed, {_failed} failed)");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestActionReferenceRepair()
    {
        const long tentacle = 3335164190140140999, spear = 3555732802435110832, dart = 4089414164339768698;
        var missing = new HashSet<long> { tentacle, spear };
        bool Exists(long guid) => !missing.Contains(guid);
        const long other = 3970910828868079020;
        Check(ExoticsPolicy.IceDartProjectileGuid == dart, "spear donor matches the shipped iceDart event");
        long[] mixed = { dart, tentacle, dart, spear, other };
        Check(mixed.Where(id => ExoticsPolicy.ResolveTarget(id, Exists) != 0).SequenceEqual(new[] { dart, dart, other }),
            "remove only missing spawn targets; preserve survivors and order");
        Check(ExoticsPolicy.ResolveTarget(spear, Exists, dart) == dart, "replace missing spear target with existing dart");
        Check(ExoticsPolicy.ResolveTarget(spear, Exists, tentacle) == 0, "reject a dangling replacement");
        Check(ExoticsPolicy.ResolveTarget(dart, Exists, tentacle) == dart, "do not overwrite an existing target");
        missing.Remove(tentacle);
        Check(ExoticsPolicy.ResolveTarget(tentacle, Exists) == tentacle, "restored target is not blacklisted by name or GUID");
        Check(ExoticsPolicy.ResolveTarget(0, Exists) == 0, "unset spawn target is not an asset");
    }

    private static void TestVersionAndCounts()
    {
        ResolverRegression.Run(Check);
        OwnedNameRegression.Run(Check);
        Check(!ExoticsPolicy.RepairAllowsSale(ExoticsPolicy.JawGutterItemGuid, false, true, true), "second unsafe hook action blocks sale");
        Check(!ExoticsPolicy.RepairAllowsSale(ExoticsPolicy.PlagueWhipItemGuid, true, true, false), "unpublished armament blocks whip only");
        Check(ExoticsPolicy.RepairAllowsSale(ExoticsPolicy.JawGutterItemGuid, true, false, false), "independent repaired hook allowed");
        Check(ExoticsPolicy.Version == "0.1.0-combo.20261203-1", "version == 0.1.0-combo.20261203-1");
        Check(ExoticsPolicy.ExpectedBuildId == "22928553", "target build == 22928553");
        Check(ExoticsPolicy.AllPipePrefabs.Length == 8, "all 8 shipped Pipe 3D prefabs cataloged");
        Check(ExoticsPolicy.CustomPipes.Length == 4, "4 distinct practical offhand Pipes defined");
        Check(ExoticsPolicy.PrototypeSpells.Length == 3, "3 prototype spells defined");
        Check(ExoticsPolicy.Vendors.Length == 3, "3 Sacrament vendors defined (Fillmore, Markos, Eleanor)");
        Check(ExoticsPolicy.BalanceTypeFallbacks.Length == 3, "3 BalanceConfigData WeaponType fallbacks (Orb/Whip/Pipe)");
        Check(ExoticsPolicy.Hooks.Length == 10, "10 audited Harmony hook targets declared");
        Check(ExoticsPolicy.GetAllShoppableItems().Count == 11, "11 total shoppable items (3 exotic weapons + 4 pipes + 1 snapTrap + 3 prototype spells)");
    }

    private static void TestGuidUniquenessAndZeroConflict()
    {
        // Collect all forbidden custom GUIDs from Necromancy (T-015 / T-023) and T-049 (NRFWWeapons)
        var otherModGuids = new HashSet<long>(ExoticsPolicy.KnownNecromancyCodexGuids);
        for (int slot = 0; slot < 256; ++slot)
        {
            ulong nBase = ExoticsPolicy.KnownNecromancyT015Base + (ulong)slot * 0x10UL;
            otherModGuids.Add(unchecked((long)((nBase + 1UL) | 0xC000000000000000UL)));
            otherModGuids.Add(unchecked((long)((nBase + 2UL) | 0xC000000000000000UL)));
            otherModGuids.Add(unchecked((long)((nBase + 3UL) | 0x8000000000000000UL)));

            ulong wBase = ExoticsPolicy.KnownT049WeaponsBase + (ulong)slot * 0x10UL;
            for (ulong off = 1; off <= 5; ++off)
            {
                otherModGuids.Add(unchecked((long)((wBase + off) | 0xC000000000000000UL)));
                otherModGuids.Add(unchecked((long)((wBase + off) | 0x8000000000000000UL)));
            }
        }

        // Verify custom T-059 GUIDs (4 Pipes + PlagueWhip runtime armament) are negative (DynamicExplicit), unique, and disjoint from Necromancy & T-049
        var allCustomGuids = new HashSet<long>();
        long[] plagueWhipRuntimeGuids =
        {
            ExoticsPolicy.PlagueWhipRuntimeArmamentGuid,
            ExoticsPolicy.PlagueWhipRuntimeSelectionSeedId,
            ExoticsPolicy.PlagueWhipRuntimeActionSelectionGuid,
        };
        foreach (long g in plagueWhipRuntimeGuids)
        {
            Check(g < 0, $"plagueWhip runtime GUID is DynamicExplicit negative: 0x{g:X16}");
            Check(allCustomGuids.Add(g), $"plagueWhip runtime GUID unique: 0x{g:X16}");
            Check(!otherModGuids.Contains(g), $"plagueWhip runtime GUID disjoint from Necromancy/T-049: 0x{g:X16}");
        }

        var pipeSlots = new HashSet<int>();
        var pipeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in ExoticsPolicy.CustomPipes)
        {
            Check(pipeSlots.Add(p.Slot), "unique pipe slot " + p.Slot);
            Check(p.Slot != ExoticsPolicy.PlagueWhipRuntimeSlot, "pipe slot disjoint from PlagueWhipRuntimeSlot");
            Check(pipeKeys.Add(p.Key), "unique pipe key " + p.Key);
            long[] pGuids = { p.ItemGuid, p.ItemDataGuid, p.ArmamentGuid, p.SelectionSeedId, p.CustomActionSelectionGuid };
            foreach (long g in pGuids)
            {
                Check(g < 0, $"pipe {p.Key} custom GUID is DynamicExplicit: 0x{g:X16}");
                Check(allCustomGuids.Add(g), $"pipe {p.Key} custom GUID globally unique: 0x{g:X16}");
                Check(!otherModGuids.Contains(g), $"pipe {p.Key} custom GUID disjoint from Necromancy/T-049: 0x{g:X16}");
            }
        }

        // Verify all shoppable item GUIDs & keys are unique
        var shopGuids = new HashSet<long>();
        var shopKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in ExoticsPolicy.GetAllShoppableItems())
        {
            Check(shopGuids.Add(item.ItemGuid), $"unique shoppable GUID {item.Key}={item.ItemGuid}");
            Check(shopKeys.Add(item.Key), $"unique shoppable key {item.Key}");
            Check(item.IsCustomGuid ? item.ItemGuid < 0 : item.ItemGuid > 0, $"GUID sign matches IsCustomGuid for {item.Key}");
        }

        // Verify all vendor tables & activities are unique positive QDB GUIDs
        var vendorGuids = new HashSet<long>();
        foreach (var v in ExoticsPolicy.Vendors)
        {
            foreach (var (lbl, t) in v.StockTables)
                Check(t > 0 && vendorGuids.Add(t), $"unique vendor stock table {v.Key}.{lbl}");
            foreach (var (lbl, a) in v.RestockActivities)
                Check(a > 0 && vendorGuids.Add(a), $"unique vendor restock activity {v.Key}.{lbl}");
        }
    }

    private static void TestStrippedAssetGuidsZeroIntersection()
    {
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "stripped_guids_22928553.json");
        Check(File.Exists(fixturePath), "StrippedAssetGuidsSet fixture present");
        if (!File.Exists(fixturePath)) return;

        var stripped = JsonSerializer.Deserialize<long[]>(File.ReadAllText(fixturePath))!.ToHashSet();
        Check(stripped.Count == 4475, "StrippedAssetGuidsSet has all 4475 public/22928553 GUIDs");

        // Negative control: known stripped item boleinPolearm (1058171437415247066) MUST be caught
        const long boleinPolearm = 1058171437415247066L;
        Check(stripped.Contains(boleinPolearm), "negative control: boleinPolearm caught in StrippedAssetGuidsSet");

        var allShippedQdbGuids = new List<(string Label, long Guid)>
        {
            ("balanceConfig", ExoticsPolicy.BalanceConfigGuid),
            ("ilariaL1Table", ExoticsPolicy.IlariaLevel1StockTable),
            ("releasedHealRune", ExoticsPolicy.ReleasedHealRuneGuid),
            ("jawGutter", ExoticsPolicy.JawGutterItemGuid),
            ("jawGutter.actions", ExoticsPolicy.JawGutterActionsGuid),
            ("jawGutter.armament", ExoticsPolicy.JawGutterArmamentGuid),
            ("jawGutter_skill1", ExoticsPolicy.JawGutterSkill1Guid),
            ("jawGutter_skill2", ExoticsPolicy.JawGutterSkill2Guid),
            ("frigidSkull", ExoticsPolicy.FrigidSkullItemGuid),
            ("frigidSkull.actions", ExoticsPolicy.FrigidSkullActionsGuid),
            ("frigidSkull.armament", ExoticsPolicy.FrigidSkullArmamentGuid),
            ("frostOrbSkillAirSpear", ExoticsPolicy.FrostOrbSkillAirSpearGuid),
            ("plagueWhip", ExoticsPolicy.PlagueWhipItemGuid),
            ("curvedSwords.actions", ExoticsPolicy.CurvedSwordsActionsGuid),
            ("wakizashis.actions", ExoticsPolicy.WakizashisActionsGuid),
            ("bloodRustedSword", ExoticsPolicy.BloodRustedSwordItemGuid),
            ("bloodRustedSword.armament", ExoticsPolicy.BloodRustedSwordArmamentGuid),
            ("plagueSweep", ExoticsPolicy.PlagueSweepActionGuid),
            ("plagueWhirl", ExoticsPolicy.PlagueWhirlActionGuid),
            ("plagueStrike", ExoticsPolicy.PlagueStrikeActionGuid),
            ("plagueThrow", ExoticsPolicy.PlagueThrowActionGuid),
            ("plagueRetch", ExoticsPolicy.PlagueRetchActionGuid),
            ("recoilStrike", ExoticsPolicy.RecoilStrikeActionGuid),
            ("clawCollider", ExoticsPolicy.ClawColliderDataGuid),
            ("lightShieldBlockData", ExoticsPolicy.LightShieldBlockDataGuid),
            ("iceDart.rune", ExoticsPolicy.IceDartRuneGuid),
            ("iceDart.action", ExoticsPolicy.IceDartActionGuid),
            ("iceDart.projectile", ExoticsPolicy.IceDartProjectileGuid),
            ("icebolt.rune", ExoticsPolicy.IceboltRuneGuid),
            ("smallShieldParry", ExoticsPolicy.SmallShieldParryActionGuid),
            ("oneHandSharedParry", ExoticsPolicy.OneHandSharedParryActionGuid),
            ("tomeOfHealing", ExoticsPolicy.TomeOfHealingItemGuid),
            ("tomeOfHealing.actions", ExoticsPolicy.TomeOfHealingActionsGuid),
            ("tomeOfHealing.armament", ExoticsPolicy.TomeOfHealingArmamentGuid),
            ("pipes.armamentFilter", ExoticsPolicy.PipesArmamentFilterGuid),
            ("pipeSmoke", ExoticsPolicy.PipeSmokeActionGuid),
            ("channel", ExoticsPolicy.ChannelActionGuid),
            ("focusHalo", ExoticsPolicy.FocusHaloActionGuid),
            ("healAura", ExoticsPolicy.HealAuraActionGuid),
            ("healAura.rune", ExoticsPolicy.HealAuraRuneGuid),
            ("heatEnchantment", ExoticsPolicy.HeatEnchantmentActionGuid),
            ("damageSurge", ExoticsPolicy.DamageSurgeActionGuid),
            ("blink", ExoticsPolicy.BlinkActionGuid),
            ("snapTrap", ExoticsPolicy.SnapTrapItemGuid),
            ("snapTrapBlueprint", ExoticsPolicy.SnapTrapBlueprintGuid),
            ("trapSnapActionData", ExoticsPolicy.TrapSnapActionGuid),
            ("placeTrap.action", ExoticsPolicy.PlaceTrapDonorActionGuid),
            ("placeTrap.qanim", ExoticsPolicy.PlaceTrapQanimGuid),
        };
        foreach (var g in ExoticsPolicy.HealAuraPlaceholderRuneGuids)
            allShippedQdbGuids.Add(("healAura.placeholder." + g, g));
        foreach (var s in ExoticsPolicy.PrototypeSpells)
        {
            allShippedQdbGuids.Add((s.Key + ".rune", s.RuneItemGuid));
            allShippedQdbGuids.Add((s.Key + ".action", s.ActionGuid));
        }
        foreach (var v in ExoticsPolicy.Vendors)
        {
            foreach (var (lbl, t) in v.StockTables) allShippedQdbGuids.Add(($"{v.Key}.table.{lbl}", t));
            foreach (var (lbl, a) in v.RestockActivities) allShippedQdbGuids.Add(($"{v.Key}.act.{lbl}", a));
        }

        // Verify all referenced QDB GUIDs are positive and unique
        var seenShipped = new HashSet<long>();
        foreach (var (label, guid) in allShippedQdbGuids)
        {
            Check(guid > 0, $"shipped QDB GUID positive: {label}");
            Check(seenShipped.Add(guid), $"shipped QDB GUID unique: {label}={guid}");
        }

        var hits = allShippedQdbGuids.Where(x => stripped.Contains(x.Guid)).ToList();
        Check(hits.Count == 0, $"0 intersection with StrippedAssetGuidsSet across {allShippedQdbGuids.Count} QDB GUIDs");
        foreach (var h in hits) Console.WriteLine($"  STRIPPED HIT: {h.Label} = {h.Guid}");
    }

    private static void TestPipePrefabsAndCustomPipeSpecs()
    {
        var prefabMap = new Dictionary<string, PipePrefabSpec>(StringComparer.Ordinal);
        var hexSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pf in ExoticsPolicy.AllPipePrefabs)
        {
            Check(prefabMap.TryAdd(pf.Key, pf), "unique pipe prefab key " + pf.Key);
            Check(hexSet.Add(pf.GuidHex), "unique pipe prefab hex " + pf.Key);
            var (d1, d2) = ExoticsPolicy.ParseUnityPrefabGuid(pf.GuidHex);
            Check(d1 == pf.Data1 && d2 == pf.Data2, $"SerializableGuid matches hex32 for pipe prefab {pf.Key}");
        }

        var (w1, w2) = ExoticsPolicy.ParseUnityPrefabGuid(ExoticsPolicy.PlagueWhipPrefabHex);
        Check(w1 == ExoticsPolicy.PlagueWhipPrefabData1 && w2 == ExoticsPolicy.PlagueWhipPrefabData2,
            "SerializableGuid matches hex32 for whipAView.prefab");

        // Negative tests for ParseUnityPrefabGuid
        CheckThrows<ArgumentException>(() => ExoticsPolicy.ParseUnityPrefabGuid(""), "empty prefab GUID rejected");
        CheckThrows<ArgumentException>(() => ExoticsPolicy.ParseUnityPrefabGuid("abcd"), "short prefab GUID rejected");
        CheckThrows<FormatException>(() => ExoticsPolicy.ParseUnityPrefabGuid("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz"), "non-hex prefab GUID rejected");

        // Verify 4 constructed Pipes use 4 distinct real prefabs + 4 distinct icon resource names and include smoke + parry + bilingual names
        var usedPrefabs = new HashSet<string>(StringComparer.Ordinal);
        var usedIcons = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pipe in ExoticsPolicy.CustomPipes)
        {
            Check(prefabMap.TryGetValue(pipe.PrefabKey, out var pf) && pf.GuidHex == pipe.PrefabGuidHex &&
                  pf.Data1 == pipe.PrefabGuidData1 && pf.Data2 == pipe.PrefabGuidData2,
                $"pipe {pipe.Key} binds cataloged prefab {pipe.PrefabKey}");
            Check(usedPrefabs.Add(pipe.PrefabKey), $"pipe {pipe.Key} uses unique 3D prefab");
            Check(!string.IsNullOrWhiteSpace(pipe.IconResourceName) && usedIcons.Add(pipe.IconResourceName),
                $"pipe {pipe.Key} binds unique embedded PNG icon");
            Check(pipe.SpecialActionGuids.Length >= 2, $"pipe {pipe.Key} has >= 2 specials");
            Check(pipe.SpecialActionGuids.Contains(ExoticsPolicy.PipeSmokeActionGuid), $"pipe {pipe.Key} includes native smoke action");
            Check(pipe.ParryActionGuid == ExoticsPolicy.SmallShieldParryActionGuid, $"pipe {pipe.Key} binds parry action");
            Check(!string.IsNullOrWhiteSpace(pipe.NameZh) && !string.IsNullOrWhiteSpace(pipe.NameEn), $"pipe {pipe.Key} bilingual names");
            Check(!string.IsNullOrWhiteSpace(pipe.DescZh) && !string.IsNullOrWhiteSpace(pipe.DescEn), $"pipe {pipe.Key} bilingual descriptions");
        }
        Check(!string.IsNullOrWhiteSpace(ExoticsPolicy.PlagueWhipIconResourceName) &&
              usedIcons.Add(ExoticsPolicy.PlagueWhipIconResourceName), "plagueWhip icon resource unique");
    }

    private static void TestPrototypeSpellSpecsAndNegatives()
    {
        foreach (var s in ExoticsPolicy.PrototypeSpells)
        {
            Check(ExoticsPolicy.ValidatePrototypeSpellSpec(s), $"valid prototype spell spec: {s.Key}");
            Check(!string.IsNullOrWhiteSpace(s.NameZh) && !string.IsNullOrWhiteSpace(s.NameEn), $"bilingual name: {s.Key}");
            Check(!string.IsNullOrWhiteSpace(s.DescZh) && !string.IsNullOrWhiteSpace(s.DescEn), $"bilingual desc: {s.Key}");
        }

        var delayed = ExoticsPolicy.PrototypeSpells.Single(s => s.Key == "proto_delayedDamageArea");
        Check(delayed.TargetActionArchetype == 1 && delayed.TargetChargeTimeSeconds == 2 && delayed.TargetChargeLevels == 4,
            "delayedDamageArea matches Fire Nova parameters (Arch=1, ChargeTime=2, ChargeLevels=4)");

        var wave = ExoticsPolicy.PrototypeSpells.Single(s => s.Key == "proto_waveBasedSpell");
        Check(wave.TargetActionArchetype == 1 && wave.TargetChargeTimeSeconds == 2 && wave.TargetChargeLevels == 4,
            "waveBasedSpell matches Fire Nova parameters (Arch=1, ChargeTime=2, ChargeLevels=4)");

        var dart = ExoticsPolicy.PrototypeSpells.Single(s => s.Key == "proto_shortRangeProjectileSpell");
        Check(dart.TargetActionType == 4 && dart.TargetActionArchetype == 13 && dart.TargetChargeTimeSeconds == 0,
            "shortRangeProjectileSpell matches Fire Dart parameters (ActionType=4, Arch=13)");

        // Negative tests: invalid prototype specs MUST fail ValidatePrototypeSpellSpec
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(null), "null spell spec rejected");
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(delayed with { TargetActionArchetype = 0 }), "ActionArchetype=0 rejected");
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(delayed with { TargetChargeTimeSeconds = 0 }), "Nova ChargeTime=0 rejected");
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(delayed with { TargetChargeLevels = 0 }), "Nova ChargeLevels=0 rejected");
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(delayed with { TargetFocusCost = 0 }), "FocusCost=0 rejected");
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(delayed with { TargetFocusCost = 999 }), "FocusCost=999 rejected");
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(dart with { TargetActionType = 12 }), "Dart wrong ActionType=12 rejected");
        Check(!ExoticsPolicy.ValidatePrototypeSpellSpec(dart with { TargetActionArchetype = 1 }), "Dart wrong ActionArchetype=1 rejected");
    }

    private static void TestVendorBucketingAndToggles()
    {
        var allOn = new ExoticsConfig();
        var fillmoreOffline = ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Fillmore, allOn, isOffline: true);
        var markosOffline = ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Markos, allOn, isOffline: true);
        var eleanorOffline = ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Eleanor, allOn, isOffline: true);

        Check(fillmoreOffline.Count == 7, "Fillmore offline stocks 7 items (3 exotic weapons + 4 pipes)");
        Check(markosOffline.Count == 1 && markosOffline[0].ItemGuid == ExoticsPolicy.SnapTrapItemGuid && markosOffline[0].StackCount == 5,
            "Markos stocks snapTrap in stack of 5");
        Check(eleanorOffline.Count == 3, "Eleanor stocks 3 prototype spells");

        // Multiplayer guard: custom-GUID pipes excluded from vendor tables; shipped true-GUID items remain
        var fillmoreMp = ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Fillmore, allOn, isOffline: false);
        Check(fillmoreMp.Count == 3 && fillmoreMp.All(i => !i.IsCustomGuid), "Fillmore multiplayer excludes custom-GUID pipes, keeps 3 shipped weapons");

        // Module toggles
        var noPipes = allOn with { EnableOffhandPipes = false };
        Check(ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Fillmore, noPipes, isOffline: true).Count == 3,
            "disabling EnableOffhandPipes leaves only 3 exotic weapons at Fillmore");
        var noWeapons = allOn with { EnableExoticWeapons = false };
        Check(ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Fillmore, noWeapons, isOffline: true).Count == 4,
            "disabling EnableExoticWeapons leaves only 4 pipes at Fillmore");
        var noTrap = allOn with { EnableSnapTrap = false };
        Check(ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Markos, noTrap, isOffline: true).Count == 0,
            "disabling EnableSnapTrap empties Markos bucket");
        var noSpells = allOn with { EnablePrototypeSpells = false };
        Check(ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Eleanor, noSpells, isOffline: true).Count == 0,
            "disabling EnablePrototypeSpells empties Eleanor bucket");
        var noShop = allOn with { EnableVendorStocking = false };
        Check(ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Fillmore, noShop, isOffline: true).Count == 0,
            "disabling EnableVendorStocking empties all vendors");

        // Partial readyPipeGuids filtering
        long onePipe = ExoticsPolicy.CustomPipes[0].ItemGuid;
        var partialFillmore = ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Fillmore, allOn, isOffline: true, new[] { onePipe });
        Check(partialFillmore.Count == 4, "Fillmore stocks only ready custom pipes + 3 shipped weapons");
    }

    private static void TestOrbCompatibilityAndTextOverrides()
    {
        Check(ExoticsPolicy.ShouldAddOrbCompatibility(new[] { 24, 25 }), "Staff/Wand rune accepts Orb(31) append");
        Check(!ExoticsPolicy.ShouldAddOrbCompatibility(new[] { 24, 25, 31 }), "rune already having Orb(31) skipped");
        Check(!ExoticsPolicy.ShouldAddOrbCompatibility(new[] { 1, 2 }), "melee-only rune rejected for Orb(31)");
        Check(!ExoticsPolicy.ShouldAddOrbCompatibility(Array.Empty<int>()), "empty class list rejected");

        var zhCfg = new ExoticsConfig(UseEnglishText: false);
        var enCfg = new ExoticsConfig(UseEnglishText: true);

        Check(ExoticsPolicy.TryGetTextOverride(ExoticsPolicy.CustomPipes[0].ItemGuid, zhCfg, out string pZh, out _, out bool pAlways) &&
              pZh == "窃智烟斗" && pAlways, "pipe Zh name resolves with AlwaysOverride=true");
        Check(ExoticsPolicy.TryGetTextOverride(ExoticsPolicy.CustomPipes[0].ItemGuid, enCfg, out string pEn, out _, out _) &&
              pEn == "Stolen Wisdom Pipe", "pipe En name resolves");
        Check(ExoticsPolicy.TryGetTextOverride(ExoticsPolicy.PrototypeSpells[0].RuneItemGuid, zhCfg, out string sZh, out _, out bool sAlways) &&
              sZh == "烈焰延迟爆裂" && sAlways, "prototype spell Zh name resolves with AlwaysOverride=true");
        Check(ExoticsPolicy.TryGetTextOverride(ExoticsPolicy.JawGutterItemGuid, zhCfg, out string jZh, out string jDescZh, out bool jAlways) &&
              jZh == "下颌钩" && jAlways && jDescZh.Contains("LB", StringComparison.Ordinal),
            "jawGutter Zh text explains LB tap/hold controls with AlwaysOverride=true");
        Check(!ExoticsPolicy.TryGetTextOverride(ExoticsPolicy.PrototypeSpells[0].RuneItemGuid, zhCfg with { EnablePrototypeSpells = false }, out _, out _, out _),
            "disabled prototype spells module suppresses text override");
        Check(!ExoticsPolicy.TryGetTextOverride(123456789L, zhCfg, out _, out _, out _), "unknown GUID returns false");
    }

    private static void TestFixedPointBounds()
    {
        Check(ExoticsPolicy.FocusAmountToFpRaw(75) == 75L << 16, "75 Focus FP raw == 75 << 16");
        Check(ExoticsPolicy.FocusAmountToFpRaw(35) == 35L << 16, "35 Focus FP raw == 35 << 16");
        Check(ExoticsPolicy.SecondsToFpRaw(2) == 2L << 16, "2 seconds FP raw == 131072");
        Check(ExoticsPolicy.SecondsToFpRaw(0) == 0L, "0 seconds FP raw == 0");

        CheckThrows<ArgumentOutOfRangeException>(() => ExoticsPolicy.FocusAmountToFpRaw(0), "Focus=0 throws");
        CheckThrows<ArgumentOutOfRangeException>(() => ExoticsPolicy.FocusAmountToFpRaw(-10), "Focus=-10 throws");
        CheckThrows<ArgumentOutOfRangeException>(() => ExoticsPolicy.FocusAmountToFpRaw(1000), "Focus=1000 throws");
        CheckThrows<ArgumentOutOfRangeException>(() => ExoticsPolicy.SecondsToFpRaw(-1), "Seconds=-1 throws");
        CheckThrows<ArgumentOutOfRangeException>(() => ExoticsPolicy.SecondsToFpRaw(60), "Seconds=60 throws");

        // Animation donor list copy guard: never overwrite non-empty target Segments/Actors.
        Check(ExoticsPolicy.ShouldCopyDonorList(0, 2), "copies donor list when target is empty and donor is non-empty");
        Check(!ExoticsPolicy.ShouldCopyDonorList(1, 2), "preserves non-empty target Segments/Actors");
        Check(!ExoticsPolicy.ShouldCopyDonorList(0, 0), "skips empty donor list");
    }

    private static void TestHealAuraRuneCollisionGuard()
    {
        Check(ExoticsPolicy.HealAuraPlaceholderRuneGuids.Length == 4, "4 known colliding HealAura placeholder runes registered");
        Check(!ExoticsPolicy.HealAuraPlaceholderRuneGuids.Contains(ExoticsPolicy.HealAuraRuneGuid),
            "released healAura rune excluded from placeholder strip list");

        foreach (long g in ExoticsPolicy.HealAuraPlaceholderRuneGuids)
        {
            Check(ExoticsPolicy.ShouldStripPlaceholderHealAuraAction(g, new[] { ExoticsPolicy.HealAuraActionGuid }),
                $"strips HealAura action from placeholder rune {g}");
            Check(!ExoticsPolicy.ShouldStripPlaceholderHealAuraAction(g, new[] { ExoticsPolicy.PipeSmokeActionGuid }),
                $"does not strip unrelated action on placeholder rune {g}");
            Check(!ExoticsPolicy.ShouldStripPlaceholderHealAuraAction(g, Array.Empty<long>()),
                $"skips already empty placeholder rune {g}");
        }

        Check(!ExoticsPolicy.ShouldStripPlaceholderHealAuraAction(ExoticsPolicy.HealAuraRuneGuid,
            new[] { ExoticsPolicy.HealAuraActionGuid }), "preserves HealAura action on released healAura rune");
    }

    private static void TestJawGutterAndPlagueWhipRound2()
    {
        Check(ExoticsPolicy.DamageSchoolPhysical == 9, "DamageSchoolPhysical == 9");
        Check(ExoticsPolicy.DamageVisualSlashLight == 2, "DamageVisualSlashLight == 2");
        Check(ExoticsPolicy.CoiledDawnArmamentGuid == 1839859190086992184L, "CoiledDawnArmamentGuid matches wakizashis QDB");
        Check(ExoticsPolicy.KatarAttackA1ActionGuid == 2784590112023155752L, "KatarAttackA1ActionGuid matches QDB");
        Check(ExoticsPolicy.KatarAttackD1ActionGuid == 3394767443495230959L, "KatarAttackD1ActionGuid matches QDB");
        Check(ExoticsPolicy.InputModifierOffhandAttack1 == 2048, "InputModifierOffhandAttack1 == 2048");

        Check(ExoticsPolicy.IsJawGutterViewObjectName("jawGutterView(Clone)"), "detects jawGutterView(Clone)");
        Check(ExoticsPolicy.IsJawGutterViewObjectName("jawGutterView"), "detects jawGutterView");
        Check(!ExoticsPolicy.IsJawGutterViewObjectName("whipAView(Clone)"), "ignores whipAView");
        Check(!ExoticsPolicy.IsJawGutterViewObjectName(null), "ignores null view name");

        Check(ExoticsPolicy.ShouldTriggerJawGutterTap(ExoticsPolicy.JawGutterArmamentGuid, gameplay: true, lbDown: false, elapsedHoldMs: 90, otherActionPressed: false),
            "triggers tap-LB on quick release with jawGutter equipped");
        Check(!ExoticsPolicy.ShouldTriggerJawGutterTap(ExoticsPolicy.JawGutterArmamentGuid, gameplay: true, lbDown: true, elapsedHoldMs: 90, otherActionPressed: false),
            "does not trigger while LB is still held");
        Check(!ExoticsPolicy.ShouldTriggerJawGutterTap(ExoticsPolicy.JawGutterArmamentGuid, gameplay: true, lbDown: false, elapsedHoldMs: ExoticsPolicy.JawGutterTapMaxHoldMs + 1, otherActionPressed: false),
            "does not trigger after long hold-LB block");
        Check(!ExoticsPolicy.ShouldTriggerJawGutterTap(ExoticsPolicy.JawGutterArmamentGuid, gameplay: true, lbDown: false, elapsedHoldMs: 90, otherActionPressed: true),
            "does not trigger if face/modifier action was pressed during LB hold");
        Check(!ExoticsPolicy.ShouldTriggerJawGutterTap(ExoticsPolicy.JawGutterArmamentGuid, gameplay: false, lbDown: false, elapsedHoldMs: 90, otherActionPressed: false),
            "does not trigger outside gameplay");
        Check(!ExoticsPolicy.ShouldTriggerJawGutterTap(ExoticsPolicy.BloodRustedSwordArmamentGuid, gameplay: true, lbDown: false, elapsedHoldMs: 90, otherActionPressed: false),
            "does not trigger for unrelated armaments");

        int routed = ExoticsPolicy.JawGutterTapModifiers(0x20000 | 0x04);
        Check((routed & ExoticsPolicy.InputModifierOffhandAttack1) == ExoticsPolicy.InputModifierOffhandAttack1,
            "JawGutterTapModifiers sets OffhandAttack1 bit");
        Check((routed & (0x20000 | 0x04)) == 0,
            "JawGutterTapModifiers clears conflicting modifier flags");
    }
}
