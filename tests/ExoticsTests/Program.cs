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
        TestActionReferenceRepair();
        TestPlagueWhipRestorationPolicy();
        TestPlagueWhipPhysicsSolver();
        TestJawGutterRestorationPolicy();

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
        Check(ExoticsPolicy.Version == "0.1.2-t082.6", "version == 0.1.2-t082.6");
        Check(ExoticsPolicy.ExpectedBuildId == "22928553", "target build == 22928553");
        Check(ExoticsPolicy.AllPipePrefabs.Length == 8, "all 8 shipped Pipe 3D prefabs cataloged");
        Check(ExoticsPolicy.CustomPipes.Length == 4, "4 distinct practical offhand Pipes defined");
        Check(ExoticsPolicy.PrototypeSpells.Length == 3, "3 prototype spells defined");
        Check(ExoticsPolicy.Vendors.Length == 3, "3 Sacrament vendors defined (Fillmore, Markos, Eleanor)");
        Check(ExoticsPolicy.BalanceTypeFallbacks.Length == 3, "3 BalanceConfigData WeaponType fallbacks (Orb/Whip/Pipe)");
        Check(ExoticsPolicy.Hooks.Length == 16, "16 audited Harmony hook targets declared");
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
            ExoticsPolicy.PlagueWhipRuntimeColliderGuid,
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
            ("coiledDawn.armament", ExoticsPolicy.CoiledDawnArmamentGuid),
            ("coiledDawn.collider", ExoticsPolicy.CoiledDawnColliderDataGuid),
            ("weaponColliderBlade", ExoticsPolicy.WeaponColliderBladeIdGuid),
            ("plagueSweep", ExoticsPolicy.PlagueSweepActionGuid),
            ("plagueWhirl", ExoticsPolicy.PlagueWhirlActionGuid),
            ("plagueStrike", ExoticsPolicy.PlagueStrikeActionGuid),
            ("plagueThrow", ExoticsPolicy.PlagueThrowActionGuid),
            ("plagueRetch", ExoticsPolicy.PlagueRetchActionGuid),
            ("iceDart.rune", ExoticsPolicy.IceDartRuneGuid),
            ("iceDart.action", ExoticsPolicy.IceDartActionGuid),
            ("iceDart.projectile", ExoticsPolicy.IceDartProjectileGuid),
            ("icebolt.rune", ExoticsPolicy.IceboltRuneGuid),
            ("smallShieldParry", ExoticsPolicy.SmallShieldParryActionGuid),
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
        foreach (long g in ExoticsPolicy.WhipExtraPlagueRuneGuids)
            allShippedQdbGuids.Add(($"whipExtraPlagueRune.{g}", g));
        foreach (long g in ExoticsPolicy.RiposteFinisherConfigGuids)
            allShippedQdbGuids.Add(($"riposteFinisher.{g}", g));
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
        Check(ExoticsPolicy.TryGetTextOverride(ExoticsPolicy.JawGutterItemGuid, zhCfg, out string jZh, out _, out bool jAlways) &&
              jZh == "下颌钩" && !jAlways, "shipped jawGutter fallback text has AlwaysOverride=false");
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

    private static void TestPlagueWhipRestorationPolicy()
    {
        // Elemental trait DropLevel gate, innate plague VFX, and tip-bonus policies
        Check(ExoticsPolicy.PlagueWhipMinDropLevel >= 4, "PlagueWhipMinDropLevel >= 4 unlocks elemental override traits (counterexample: DropLevel=1)");
        Check(ExoticsPolicy.DamageSchoolPlague == 7, "PlagueWhip uses DamageSchool.Plague (7)");
        Check(ExoticsPolicy.DamageSchoolPhysical == 9, "Physical school id preserved (9)");
        Check(ExoticsPolicy.DamageVisualSlashLight == 2, "PlagueWhip uses DamageVisualType.SlashLight (2)");
        Check(ExoticsPolicy.MovesetKatana == 6, "PlagueWhip uses MovesetLabel.Katana (6)");

        Check(ExoticsPolicy.ShouldApplyInnatePlagueVisual(0), "innate plague VFX applies to DamageSchool.None(0)");
        Check(ExoticsPolicy.ShouldApplyInnatePlagueVisual(ExoticsPolicy.DamageSchoolPhysical), "innate plague VFX applies to DamageSchool.Physical(9)");
        Check(!ExoticsPolicy.ShouldApplyInnatePlagueVisual(4), "innate plague VFX yields to Heat(4) enchant/oil");
        Check(!ExoticsPolicy.ShouldApplyInnatePlagueVisual(ExoticsPolicy.DamageSchoolCold), "innate plague VFX yields to Cold(5) enchant/oil");
        Check(!ExoticsPolicy.ShouldApplyInnatePlagueVisual(6), "innate plague VFX yields to Electric(6) enchant/oil");
        Check(!ExoticsPolicy.ShouldApplyInnatePlagueVisual(ExoticsPolicy.DamageSchoolPlague), "innate plague VFX skips redundant Plague(7) override");

        // Whip-tip sweet-spot multiplier (0.90x close -> 1.55x near distal tip)
        Check(MathF.Abs(ExoticsPolicy.ComputePlagueWhipTipMultiplier(0.40f) - ExoticsPolicy.PlagueWhipTipMinMult) < 1e-4f, "tip mult clamps at min below 0.90m");
        Check(MathF.Abs(ExoticsPolicy.ComputePlagueWhipTipMultiplier(0.90f) - 0.90f) < 1e-4f, "tip mult == 0.90x at 0.90m");
        Check(MathF.Abs(ExoticsPolicy.ComputePlagueWhipTipMultiplier(1.60f) - 1.225f) < 1e-4f, "tip mult == 1.225x at 1.60m midpoint");
        Check(MathF.Abs(ExoticsPolicy.ComputePlagueWhipTipMultiplier(2.30f) - 1.55f) < 1e-4f, "tip mult == 1.55x at 2.30m");
        Check(MathF.Abs(ExoticsPolicy.ComputePlagueWhipTipMultiplier(3.50f) - ExoticsPolicy.PlagueWhipTipMaxMult) < 1e-4f, "tip mult clamps at 1.55x above 2.30m");
        Check(MathF.Abs(ExoticsPolicy.ComputePlagueWhipTipMultiplier(float.NaN) - 1.0f) < 1e-4f, "tip mult returns 1.0x on NaN");
        Check(MathF.Abs(ExoticsPolicy.ComputePlagueWhipTipMultiplier(-0.5f) - 1.0f) < 1e-4f, "tip mult returns 1.0x on negative dist");

        Check(ExoticsPolicy.ScaleFpDamageRaw(100L << 16, 1.55f) == (155L << 16), "scales 100.0 FP damage by 1.55x");
        Check(ExoticsPolicy.ScaleFpDamageRaw(100L << 16, 0.90f) == (90L << 16), "scales 100.0 FP damage by 0.90x");
        Check(ExoticsPolicy.ScaleFpDamageRaw(0L, 1.55f) == 0L, "leaves zero damage unchanged");
        Check(ExoticsPolicy.ScaleFpDamageRaw(-(10L << 16), 1.55f) == -(10L << 16), "leaves non-positive damage unchanged");
        Check(ExoticsPolicy.ScaleFpDamageRaw(1L << 16, 0.50f) >= (1L << 16), "clamps positive scaled damage to >= 1.0 FP");

        Check(ExoticsPolicy.ShouldApplyWhipTipBonus(2, true, ExoticsPolicy.PlagueWhipItemGuid, true, false), "applies tip bonus to valid melee Plague Whip hit");
        Check(!ExoticsPolicy.ShouldApplyWhipTipBonus(2, false, ExoticsPolicy.PlagueWhipItemGuid, true, false), "skips hit missing Weapon proxy");
        Check(!ExoticsPolicy.ShouldApplyWhipTipBonus(2, true, ExoticsPolicy.BloodRustedSwordItemGuid, true, false), "skips non-whip melee weapon");
        Check(!ExoticsPolicy.ShouldApplyWhipTipBonus(2, true, ExoticsPolicy.PlagueWhipItemGuid, false, false), "skips hit missing Hero proxy");
        Check(!ExoticsPolicy.ShouldApplyWhipTipBonus(2, true, ExoticsPolicy.PlagueWhipItemGuid, true, true), "skips Projectile/Cascade DoT hit");
        Check(!ExoticsPolicy.ShouldApplyWhipTipBonus(ExoticsPolicy.DamageFlagContinuous, true, ExoticsPolicy.PlagueWhipItemGuid, true, false), "skips Continuous DoT flag");
        Check(!ExoticsPolicy.ShouldApplyWhipTipBonus(ExoticsPolicy.DamageFlagRangedAction, true, ExoticsPolicy.PlagueWhipItemGuid, true, false), "skips RangedAction flag");
        Check(!ExoticsPolicy.ShouldApplyWhipTipBonus(ExoticsPolicy.DamageFlagBackstab, true, ExoticsPolicy.PlagueWhipItemGuid, true, false), "skips Backstab flag");

        // View matching + negative counterexample
        Check(ExoticsPolicy.IsPlagueWhipView(ExoticsPolicy.PlagueWhipItemGuid, "other"), "matches PlagueWhipItemGuid");
        Check(ExoticsPolicy.IsPlagueWhipView(ExoticsPolicy.PlagueWhipOriginalPrefabWeaponDataGuid, "other"), "matches shipped whipAView WeaponData GUID");
        Check(ExoticsPolicy.IsPlagueWhipView(123456L, "whipAView(Clone)"), "matches whipAView(Clone) object name");
        Check(!ExoticsPolicy.IsPlagueWhipView(ExoticsPolicy.JawGutterItemGuid, "jawGutterView(Clone)"), "rejects unrelated jawGutter view");

        // Blade collider scaling vs plunge preservation
        Check(ExoticsPolicy.ShouldScaleWhipBladeCollider(ExoticsPolicy.WeaponColliderBladeIdGuid), "scales weaponColliderBlade");
        Check(!ExoticsPolicy.ShouldScaleWhipBladeCollider(225468939059587698L), "preserves weaponColliderPlunge unscaled");
        Check(ExoticsPolicy.PlagueWhipBladeExtentY >= 1.0 && ExoticsPolicy.PlagueWhipBladeOffsetY >= 1.0, "whip blade collider covers > 2m reach");

        // Rune compatibility & riposte finisher guards (positive + idempotent negative)
        Check(ExoticsPolicy.ShouldAddWhipRuneCompatibility(new[] { 7, 6, 2, 25 }), "adds Whip(33) to 1H plague rune missing 33");
        Check(!ExoticsPolicy.ShouldAddWhipRuneCompatibility(new[] { 7, 6, 33 }), "skips rune already compatible with Whip(33)");
        Check(!ExoticsPolicy.ShouldAddWhipRuneCompatibility(Array.Empty<int>()), "skips empty rune CompatibleClasses");

        Check(ExoticsPolicy.ShouldAddWhipRiposteFinisher(new[] { 0, 1, 2, 17, 14 }), "adds Whip(33) to riposte config containing StraightSword(1)");
        Check(!ExoticsPolicy.ShouldAddWhipRiposteFinisher(new[] { 0, 1, 33 }), "skips riposte config already containing Whip(33)");
        Check(!ExoticsPolicy.ShouldAddWhipRiposteFinisher(new[] { 14, 17 }), "skips riposte config missing StraightSword(1) donor");

        // Text override checks (AlwaysOverride=true for updated Plague Whip description)
        var zhCfg = new ExoticsConfig(UseEnglishText: false);
        Check(ExoticsPolicy.TryGetTextOverride(ExoticsPolicy.PlagueWhipItemGuid, zhCfg, out string wZh, out string wDesc, out bool wAlways) &&
              wZh == "瘟疫之鞭" && wDesc.Contains("32") && wAlways, "plagueWhip Zh text override reflects 32-bone whip");
        Check(ExoticsPolicy.ComputeWhipEnchantmentLocalCenterY(1.2f) > 0.5f, "enchantment center Y scales with distal length");
        Check(ExoticsPolicy.ComputeWhipEnchantmentScaleY(1.2f, 0.2f) >= 1.3f, "enchantment scale Y scales with distal length");
    }

    private static WhipMat4[] BuildSyntheticWhipBindPoses()
    {
        var bps = new WhipMat4[PlagueWhipPhysicsPolicy.ExpectedBoneCount];
        for (int i = 0; i < PlagueWhipPhysicsPolicy.CordBoneCount; ++i)
        {
            float py = 0.1585f + i * 0.09925f;
            bps[i] = new WhipMat4(
                1f, 0f, 0f, 0f,
                0f, 1f, 0f, -py,
                0f, 0f, 1f, 0f,
                0f, 0f, 0f, 1f);
        }
        // Handle bone 31 rotated by -90 deg in XY (X=(0,-1,0), Y=(1,0,0), Z=(0,0,1)) at origin
        bps[PlagueWhipPhysicsPolicy.HandleBoneIndex] = new WhipMat4(
            0f, -1f, 0f, 0f,
            1f, 0f, 0f, 0f,
            0f, 0f, 1f, 0f,
            0f, 0f, 0f, 1f);
        return bps;
    }

    private static void TestPlagueWhipPhysicsSolver()
    {
        var validBps = BuildSyntheticWhipBindPoses();
        Check(PlagueWhipPhysicsPolicy.TryParseBindPoseBones(validBps, out WhipRigSpec spec, out string parseErr) &&
              spec != null && parseErr == null, "parses 32-bone whipA_MDL bindPoses");
        Check(spec.RestPositions.Length == 32 && spec.SegmentLengths.Length == 31, "WhipRigSpec has 32 bones and 31 segments");
        Check(spec.TotalCordLength > 2.9f && spec.TotalCordLength < 3.4f, "total cord length matches ~3.1m whipA_MDL");

        // Negative counterexamples for bindPose parser
        Check(!PlagueWhipPhysicsPolicy.TryParseBindPoseBones(validBps.Take(16).ToArray(), out _, out _),
            "rejects bindPose array with != 32 bones");
        var badMono = (WhipMat4[])validBps.Clone();
        badMono[5] = badMono[2];
        Check(!PlagueWhipPhysicsPolicy.TryParseBindPoseBones(badMono, out _, out _),
            "rejects non-monotonic cord bone Y");

        // Idle gravity drape & ground floor clamp (must NOT remain a vertical 3.25m stick above hand)
        var solver = new WhipPhysicsSolver(spec);
        var rigPos = new WhipVec3(0f, 1.2f, 0f);
        var rigRot = WhipQuat.Identity;
        solver.Reset(rigPos, rigRot, 1f, isSheathed: false);
        for (int f = 0; f < 90; ++f)
            solver.Step(rigPos, rigRot, 1f / 60f, 1f, isSheathed: false);

        float minFloor = rigPos.Y + spec.RestPositions[0].Y - PlagueWhipPhysicsPolicy.GroundDropOffset - 0.02f;
        bool allAboveFloor = true;
        for (int i = 0; i < solver.NodePos.Length; ++i)
        {
            if (solver.NodePos[i].Y < minFloor) allAboveFloor = false;
        }
        Check(allAboveFloor, "idle whip respects ground floor clearance without sinking underground");
        Check(solver.TipWorldPos.Y < rigPos.Y + 0.8f, "idle whip drapes downward instead of staying a 3.25m vertical pole");
        Check(WhipVec3.Distance(solver.BoneWorldPos[31], rigPos) < 0.05f, "handle bone 31 stays locked in hand");

        // High-speed swing lash unfurling + trailing lag
        for (int f = 0; f < 25; ++f)
        {
            float angle = f * 0.14f;
            var swingPos = new WhipVec3(MathF.Sin(angle) * 0.8f, 1.2f, MathF.Cos(angle) * 0.8f);
            var swingRot = WhipQuat.FromAxisAngle(WhipVec3.Up, angle) * WhipQuat.FromAxisAngle(WhipVec3.Right, 1.1f);
            solver.Step(swingPos, swingRot, 1f / 60f, 1f, isSheathed: false);
        }
        bool allFiniteSwing = solver.TipWorldPos.IsFinite && solver.BoneWorldRot[30].IsFinite;
        Check(allFiniteSwing, "high-speed swing remains finite across all 32 bones");
        float maxSegErr = 0f;
        for (int i = 0; i < spec.SegmentLengths.Length; ++i)
            maxSegErr = MathF.Max(maxSegErr, MathF.Abs(WhipVec3.Distance(solver.NodePos[i], solver.NodePos[i + 1]) - spec.SegmentLengths[i]));
        Check(maxSegErr < 0.02f, $"all 31 segment distance constraints hold under swing (maxErr={maxSegErr:F4})");

        // 360-degree spin: time-coherent parallel transport prevents single-frame twist flips
        solver.Reset(rigPos, WhipQuat.FromAxisAngle(WhipVec3.Forward, 0.8f), 1f, isSheathed: false);
        for (int f = 0; f < 10; ++f)
            solver.Step(rigPos, WhipQuat.FromAxisAngle(WhipVec3.Forward, 0.8f), 1f / 60f, 1f, isSheathed: false);
        float maxTwistJump = 0f;
        int twistFlipsOver45 = 0;
        var prevBoneRots = new WhipQuat[PlagueWhipPhysicsPolicy.CordBoneCount];
        var prevBoneDirs = new WhipVec3[PlagueWhipPhysicsPolicy.CordBoneCount];
        for (int i = 0; i < PlagueWhipPhysicsPolicy.CordBoneCount; ++i)
        {
            prevBoneRots[i] = solver.BoneWorldRot[i];
            prevBoneDirs[i] = prevBoneRots[i].Rotate(WhipVec3.Up).Normalized;
        }
        for (int f = 0; f < 45; ++f)
        {
            float a = f * (MathF.PI * 2f / 45f);
            var spinRot = WhipQuat.FromAxisAngle(WhipVec3.Up, a) * WhipQuat.FromAxisAngle(WhipVec3.Forward, 0.8f);
            solver.Step(rigPos, spinRot, 1f / 60f, 1f, isSheathed: false);
            for (int i = 0; i < PlagueWhipPhysicsPolicy.CordBoneCount; ++i)
            {
                WhipQuat curRot = solver.BoneWorldRot[i];
                WhipVec3 curDir = curRot.Rotate(WhipVec3.Up).Normalized;
                WhipQuat transported = (WhipQuat.FromToRotation(prevBoneDirs[i], curDir) * prevBoneRots[i]).Normalized;
                float cosTwist = Math.Clamp(WhipVec3.Dot(transported.Rotate(WhipVec3.Right), curRot.Rotate(WhipVec3.Right)), -1f, 1f);
                float twistDeg = MathF.Acos(cosTwist) * (180f / MathF.PI);
                if (twistDeg > maxTwistJump) maxTwistJump = twistDeg;
                if (twistDeg > 45f) ++twistFlipsOver45;
                prevBoneRots[i] = curRot;
                prevBoneDirs[i] = curDir;
            }
        }
        Check(twistFlipsOver45 == 0 && maxTwistJump <= 15f,
            $"360-deg spin parallel transport has zero twist flips (maxTwist={maxTwistJump:F2}deg, flips={twistFlipsOver45})");
        WhipVec3 expectedTip = solver.BoneWorldPos[30] + solver.BoneWorldRot[30].Rotate(WhipVec3.Up) * spec.SegmentLengths[30];
        Check(WhipVec3.Distance(expectedTip, solver.TipWorldPos) < 1e-3f,
            "TipWorldPos aligns with Bone30 + Bone30Rot*Up*segLen30");

        // Sheathed compact coil
        solver.Reset(rigPos, rigRot, 1f, isSheathed: true);
        for (int f = 0; f < 30; ++f)
            solver.Step(rigPos, rigRot, 1f / 60f, 1f, isSheathed: true);
        float maxSheathDist = 0f;
        for (int i = 0; i < solver.NodePos.Length; ++i)
            maxSheathDist = MathF.Max(maxSheathDist, WhipVec3.Distance(solver.NodePos[i], rigPos));
        Check(maxSheathDist < 0.70f, $"sheathed whip coils compactly near handle (maxDist={maxSheathDist:F2}m)");

        // Walk 1 step then stop: heavier weighted whip settles cleanly without bouncing endlessly
        solver.Reset(rigPos, rigRot, 1f, isSheathed: false);
        for (int f = 0; f < 45; ++f)
            solver.Step(rigPos, rigRot, 1f / 60f, 1f, isSheathed: false);
        for (int f = 0; f < 20; ++f)
        {
            float s = (f + 1) / 20f;
            var walkPos = new WhipVec3(rigPos.X + 0.65f * s, rigPos.Y, rigPos.Z + 0.45f * s);
            solver.Step(walkPos, rigRot, 1f / 60f, 1f, isSheathed: false);
        }
        var stopPos = new WhipVec3(rigPos.X + 0.65f, rigPos.Y, rigPos.Z + 0.45f);
        for (int f = 0; f < 45; ++f)
            solver.Step(stopPos, rigRot, 1f / 60f, 1f, isSheathed: false);
        WhipVec3 tipBefore = solver.TipWorldPos;
        solver.Step(stopPos, rigRot, 1f / 60f, 1f, isSheathed: false);
        float settleStepDelta = WhipVec3.Distance(tipBefore, solver.TipWorldPos);
        Check(settleStepDelta < 0.005f, $"weighted whip settles rapidly after stopping (stepDelta={settleStepDelta:F5}m)");

        // NaN / zero dt / teleport / mirror scale compensation
        solver.Step(new WhipVec3(float.NaN, 0f, 0f), rigRot, float.NaN, 1f, isSheathed: false);
        solver.Step(rigPos, rigRot, 0f, 1f, isSheathed: false);
        solver.Step(new WhipVec3(500f, 2f, 500f), rigRot, 1f / 60f, 1f, isSheathed: false);
        Check(solver.TipWorldPos.IsFinite && WhipVec3.Distance(solver.TipWorldPos, new WhipVec3(500f, 2f, 500f)) < 4f,
            "recovers cleanly from NaN, zero dt, and teleport");

        float uScale = PlagueWhipPhysicsPolicy.ComputeUniformWhipScale(-1.2f, 1.2f, 1.2f);
        WhipVec3 comp = PlagueWhipPhysicsPolicy.ComputeCompensatingLocalScale(uScale, -1.2f, 1.2f, 1.2f);
        Check(MathF.Abs(uScale - 1.2f) < 1e-4f && MathF.Abs(comp.X + 1f) < 1e-4f && MathF.Abs(comp.Y - 1f) < 1e-4f,
            "mirror negative lossyScale compensated cleanly");

        // Action-state classification & attack-only lashDrive unit checks
        Check(PlagueWhipPhysicsPolicy.ClassifyActionState(true, true, 5f, 10f, 10f) == WhipActionState.Sheathed, "sheathed overrides all motion states");
        Check(PlagueWhipPhysicsPolicy.ClassifyActionState(false, true, 0f, 0f, 0f) == WhipActionState.Attacking, "active attack flag enters Attacking");
        Check(PlagueWhipPhysicsPolicy.ClassifyActionState(false, false, 3.5f, 1.5f, 2.5f) == WhipActionState.Walking, "3.5m/s hero walk with normal arm swing classifies as Walking");
        Check(PlagueWhipPhysicsPolicy.ClassifyActionState(false, false, 5.2f, 2.0f, 3.0f) == WhipActionState.Running, "5.2m/s hero sprint classifies as Running");
        Check(PlagueWhipPhysicsPolicy.ClassifyActionState(false, false, 0.1f, 0.2f, 0.2f) == WhipActionState.Idle, "stationary hero classifies as Idle");
        Check(PlagueWhipPhysicsPolicy.ClassifyActionState(false, false, 3.0f, 6.5f, 9.5f) == WhipActionState.Attacking, "high relHandSpeed+angSpeed fallback classifies as Attacking");
        Check(PlagueWhipPhysicsPolicy.ComputeAttackLashDrive(WhipActionState.Idle, 8f, 10f) == 0f, "Idle yields 0 lashDrive");
        Check(PlagueWhipPhysicsPolicy.ComputeAttackLashDrive(WhipActionState.Walking, 8f, 10f) == 0f, "Walking yields 0 lashDrive");
        Check(PlagueWhipPhysicsPolicy.ComputeAttackLashDrive(WhipActionState.Running, 8f, 10f) == 0f, "Running yields 0 lashDrive");
        Check(PlagueWhipPhysicsPolicy.ComputeAttackLashDrive(WhipActionState.Attacking, 5f, 6f) > 0.25f, "Attacking yields active lashDrive > 0.25");

        // Walking with strong 2.5Hz arm-swing vertical & angular bobbing: grounded floor + zero walking lashDrive stops crazy tail jumping
        var walkSolver = new WhipPhysicsSolver(spec);
        var startHero = new WhipVec3(0f, 0f, 0f);
        var initCtx = new WhipMotionContext(startHero, true, PlagueWhipPhysicsPolicy.FloorYOffsetFromFeet, true, false);
        walkSolver.Reset(new WhipVec3(0.25f, 1.15f, 0f), WhipQuat.Identity, 1f, false, initCtx);

        float maxWalkTipRelYAfterUnfurl = 0f;
        float maxSteadyWalkRelY = 0f;
        float maxSteadyWalkVertStep = 0f;
        float prevTipY = walkSolver.TipWorldPos.Y;
        for (int f = 0; f < 120; ++f)
        {
            float tSec = (f + 1) / 60f;
            float stride = MathF.Sin(tSec * MathF.PI * 2f * 2.5f);
            var hPos = new WhipVec3(tSec * 3.5f, 0f, 0f);
            var handPos = new WhipVec3(hPos.X + 0.25f + 0.18f * stride, 1.15f + 0.16f * stride, 0.08f * MathF.Cos(tSec * MathF.PI * 5f));
            var handRot = WhipQuat.FromAxisAngle(WhipVec3.Right, 0.49f * stride) * WhipQuat.FromAxisAngle(WhipVec3.Forward, 0.20f * stride);
            var walkCtx = new WhipMotionContext(hPos, true, hPos.Y + PlagueWhipPhysicsPolicy.FloorYOffsetFromFeet, true, false);
            walkSolver.Step(handPos, handRot, 1f / 60f, 1f, false, walkCtx);

            float dy = MathF.Abs(walkSolver.TipWorldPos.Y - prevTipY);
            if (f >= 30 && walkSolver.LastTelemetry.TipRelY > maxWalkTipRelYAfterUnfurl)
                maxWalkTipRelYAfterUnfurl = walkSolver.LastTelemetry.TipRelY;
            if (f >= 60)
            {
                if (walkSolver.LastTelemetry.TipRelY > maxSteadyWalkRelY)
                    maxSteadyWalkRelY = walkSolver.LastTelemetry.TipRelY;
                if (dy > maxSteadyWalkVertStep)
                    maxSteadyWalkVertStep = dy;
            }
            prevTipY = walkSolver.TipWorldPos.Y;
        }
        Check(walkSolver.CurrentState == WhipActionState.Walking, $"walk sim detects Walking (actual={walkSolver.CurrentState})");
        Check(walkSolver.LastTelemetry.LashDrive == 0f, "walk sim keeps lashDrive == 0");
        Check(maxWalkTipRelYAfterUnfurl < 0.35f && maxSteadyWalkRelY < 0.05f && maxSteadyWalkVertStep < 0.01f && walkSolver.WalkBounceCount == 0,
            $"walking whip tail stays calm without crazy jumping (unfurlRelY={maxWalkTipRelYAfterUnfurl:F3}m, steadyRelY={maxSteadyWalkRelY:F3}m, steadyVertStep={maxSteadyWalkVertStep:F4}m, bounces={walkSolver.WalkBounceCount})");

        // Attacking state engages lashDrive > 0.25
        var atkCtx = new WhipMotionContext(new WhipVec3(7.5f, 0f, 0f), true, PlagueWhipPhysicsPolicy.FloorYOffsetFromFeet, true, true);
        walkSolver.Step(new WhipVec3(7.9f, 1.35f, 0.6f), WhipQuat.FromAxisAngle(WhipVec3.Right, 1.2f), 1f / 60f, 1f, false, atkCtx);
        Check(walkSolver.CurrentState == WhipActionState.Attacking && walkSolver.LastTelemetry.LashDrive >= 0.25f,
            $"attack engages Attacking state & lashDrive (state={walkSolver.CurrentState}, lash={walkSolver.LastTelemetry.LashDrive:F2})");
    }

    private static void TestJawGutterRestorationPolicy()
    {
        // Regression test (fail-before-fix): stripped tentacle spawn GUID 3335164190140140999 MUST remap to shipped 3D tentaclePopupEntityData (1999764700697118155).
        Check(JawGutterPolicy.ResolveReplacementSpawnEntityGuid(3335164190140140999L) == 1999764700697118155L,
            "missing tentacle spawn GUID remaps to tentaclePopupEntityData (1999764700697118155)");
        Check(JawGutterPolicy.ResolveReplacementSpawnEntityGuid(0L) == 1999764700697118155L,
            "empty tentacle spawn GUID remaps to tentaclePopupEntityData");
        Check(JawGutterPolicy.ResolveReplacementSpawnEntityGuid(1999764700697118155L) == 1999764700697118155L,
            "valid tentacle spawn GUID passes through unchanged");

        // Dynamic action GUIDs stay within ExoticsPolicy subspace and disjoint from PlagueWhip & Pipes.
        Check(JawGutterPolicy.HookshotActionGuid != JawGutterPolicy.ReflectActionGuid,
            "Hookshot and Reflect dynamic action GUIDs are distinct");
        Check(JawGutterPolicy.HookshotActionGuid != ExoticsPolicy.PlagueWhipRuntimeActionSelectionGuid &&
              JawGutterPolicy.HookshotActionGuid != ExoticsPolicy.PlagueWhipRuntimeArmamentGuid &&
              JawGutterPolicy.ReflectActionGuid != ExoticsPolicy.PlagueWhipRuntimeActionSelectionGuid &&
              JawGutterPolicy.ReflectActionGuid != ExoticsPolicy.PlagueWhipRuntimeArmamentGuid,
            "JawGutter dynamic action GUIDs do not collide with PlagueWhip");

        // Pull mode classification by EnemyType (Normal/Elite/Critters pull to hero; Giant/Boss/PlotEnemy grapple hero to target).
        Check(JawGutterPolicy.ClassifyHookshotPullMode(JawGutterPolicy.EnemyTypeNormal) == HookshotPullMode.PullTargetToHero,
            "Normal enemy uses PullTargetToHero");
        Check(JawGutterPolicy.ClassifyHookshotPullMode(JawGutterPolicy.EnemyTypeElite) == HookshotPullMode.PullTargetToHero,
            "Elite enemy uses PullTargetToHero");
        Check(JawGutterPolicy.ClassifyHookshotPullMode(JawGutterPolicy.EnemyTypeCritters) == HookshotPullMode.PullTargetToHero,
            "Critters use PullTargetToHero");
        Check(JawGutterPolicy.ClassifyHookshotPullMode(JawGutterPolicy.EnemyTypeBoss) == HookshotPullMode.GrappleHeroToTarget,
            "Boss uses GrappleHeroToTarget");
        Check(JawGutterPolicy.ClassifyHookshotPullMode(JawGutterPolicy.EnemyTypeGiant) == HookshotPullMode.GrappleHeroToTarget,
            "Giant uses GrappleHeroToTarget");
        Check(JawGutterPolicy.ClassifyHookshotPullMode(JawGutterPolicy.EnemyTypePlotEnemy) == HookshotPullMode.GrappleHeroToTarget,
            "PlotEnemy uses GrappleHeroToTarget");

        // Forward cone targeting filters out behind/far/too-close targets and prefers aligned hostiles.
        var candidates = new[]
        {
            new HookshotCandidate(10UL, 0.0, 0.0, -5.0, JawGutterPolicy.EnemyTypeNormal),  // behind
            new HookshotCandidate(11UL, 0.0, 0.0, 0.8, JawGutterPolicy.EnemyTypeNormal),   // too close
            new HookshotCandidate(12UL, 0.0, 0.0, 15.0, JawGutterPolicy.EnemyTypeNormal),  // out of range
            new HookshotCandidate(13UL, 4.0, 0.0, 5.0, JawGutterPolicy.EnemyTypeNormal),   // outside cone
            new HookshotCandidate(14UL, 0.4, 0.0, 7.5, JawGutterPolicy.EnemyTypeBoss),     // aligned in range
        };
        Check(JawGutterPolicy.SelectHookshotTarget(0, 0, 0, 0, 1, candidates, out var chosen) && chosen.EntityRaw == 14UL,
            "cone targeting selects aligned forward candidate within range");

        // Pull destination clamps safely short of collision overlap.
        JawGutterPolicy.ComputePullDestination(0, 0, 0, 10, HookshotPullMode.PullTargetToHero, out double pullX, out double pullZ);
        Check(Math.Abs(pullX) < 1e-4 && Math.Abs(pullZ - JawGutterPolicy.EnemyStopDistanceMeters) < 1e-4,
            "PullTargetToHero stops target at EnemyStopDistanceMeters in front of hero");
        JawGutterPolicy.ComputePullDestination(0, 0, 0, 10, HookshotPullMode.GrappleHeroToTarget, out double grapX, out double grapZ);
        Check(Math.Abs(grapX) < 1e-4 && Math.Abs(grapZ - (10.0 - JawGutterPolicy.BossStopDistanceMeters)) < 1e-4,
            "GrappleHeroToTarget stops hero at BossStopDistanceMeters in front of boss");

        // Hookshot phase evaluation covers Outbound -> LatchedPull / MissRetract -> Idle.
        JawGutterPolicy.EvaluateHookshotProgress(0.10, true, out var ph1, out _);
        JawGutterPolicy.EvaluateHookshotProgress(0.40, true, out var ph2, out _);
        JawGutterPolicy.EvaluateHookshotProgress(0.40, false, out var ph3, out _);
        JawGutterPolicy.EvaluateHookshotProgress(0.95, true, out var ph4, out _);
        Check(ph1 == HookshotPhase.Outbound && ph2 == HookshotPhase.LatchedPull &&
              ph3 == HookshotPhase.MissRetract && ph4 == HookshotPhase.Idle,
            "EvaluateHookshotProgress transitions cleanly across all phases");

        // Projectile reflection redirects toward original instigator and accelerates by ReflectedSpeedMultiplier.
        JawGutterPolicy.ComputeReflectedVelocity(
            0, 0, -10,
            0, 1, 0,
            true, 0, 0, 8,
            JawGutterPolicy.ReflectedSpeedMultiplier,
            out double rvx, out double rvy, out double rvz);
        double outSpeed = Math.Sqrt(rvx * rvx + rvy * rvy + rvz * rvz);
        Check(rvz > 10.0 && Math.Abs(outSpeed - 12.5) < 0.05,
            "reflected projectile reverses toward instigator at scaled speed");

        // Config toggles control special skill list cleanly.
        var fullCfg = new ExoticsConfig();
        Check(JawGutterPolicy.BuildEnabledJawGutterSpecials(fullCfg).Length == 3,
            "default config enables all 3 JawGutter active specials");
        var hookOnlyCfg = new ExoticsConfig { EnableJawGutterTentacle = false, EnableJawGutterReflect = false };
        var hookOnly = JawGutterPolicy.BuildEnabledJawGutterSpecials(hookOnlyCfg);
        Check(hookOnly.Length == 1 && hookOnly[0] == JawGutterPolicy.HookshotActionGuid,
            "config toggles selectively keep only enabled specials");

        // All 3 JawGutter active skills carry non-zero Focus costs converted cleanly to 16.16 FP.
        Check(JawGutterPolicy.FocusCostHookshot == 20 && ExoticsPolicy.FocusAmountToFpRaw(JawGutterPolicy.FocusCostHookshot) == 20L * 65536L &&
              JawGutterPolicy.FocusCostTentacle == 35 && ExoticsPolicy.FocusAmountToFpRaw(JawGutterPolicy.FocusCostTentacle) == 35L * 65536L &&
              JawGutterPolicy.FocusCostReflect == 25 && ExoticsPolicy.FocusAmountToFpRaw(JawGutterPolicy.FocusCostReflect) == 25L * 65536L,
            "all 3 JawGutter skills declare positive Focus costs (20/35/25)");

        // Disabling EnableJawGutterRestoration while keeping EnableExoticWeapons excludes jawGutter from Fillmore vendor items.
        var noJgCfg = new ExoticsConfig { EnableExoticWeapons = true, EnableJawGutterRestoration = false };
        var fillmoreItems = ExoticsPolicy.GetVendorItems(ExoticVendorBucket.Fillmore, noJgCfg, isOffline: true);
        bool hasJg = false, hasSkull = false, hasWhip = false;
        for (int i = 0; i < fillmoreItems.Count; ++i)
        {
            long guid = fillmoreItems[i].ItemGuid;
            if (guid == ExoticsPolicy.JawGutterItemGuid) hasJg = true;
            else if (guid == ExoticsPolicy.FrigidSkullItemGuid) hasSkull = true;
            else if (guid == ExoticsPolicy.PlagueWhipItemGuid) hasWhip = true;
        }
        Check(!hasJg && hasSkull && hasWhip,
            "EnableJawGutterRestoration=false excludes jawGutter from Fillmore vendor items while keeping other exotics");
    }
}
