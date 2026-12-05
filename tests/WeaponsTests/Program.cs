using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NRFWWeapons;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            ++_passed;
        }
        else
        {
            ++_failed;
            Console.WriteLine("FAIL: " + name);
        }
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
        ResolverRegression.Run(Check);
        // 1. Version & BuildGuard constants
        Check(WeaponsPolicy.Version == "0.1.1-t133.1", "version follows 0.1.1-t133.1 branch convention");
        Check(WeaponsPolicy.ExpectedBuildId == "22928553", "targets public build 22928553");
        Check(WeaponsPolicy.Weapons.Length == 6, "6 custom weapons defined (2 per restored class)");
        Check(WeaponsPolicy.Weapons.Count(w => w.Family == WeaponFamily.Nunchaku) == 2, "2 Nunchaku weapons");
        Check(WeaponsPolicy.Weapons.Count(w => w.Family == WeaponFamily.Crossbow) == 2, "2 Crossbow weapons");
        Check(WeaponsPolicy.Weapons.Count(w => w.Family == WeaponFamily.Katana) == 2, "2 Katana weapons");

        // 2. GUID uniqueness & zero collision with QDB (positive GUIDs) and Necromancy (T-015 / T-023)
        var allCustomGuids = new HashSet<long>();
        var necromancyGuids = new HashSet<long>(WeaponsPolicy.KnownNecromancyCustomGuids);
        for (int slot = 0; slot < 256; ++slot)
        {
            ulong b = 0x0000543031350000UL + (ulong)slot * 0x10UL;
            necromancyGuids.Add(unchecked((long)((b + 1UL) | 0xC000000000000000UL)));
            necromancyGuids.Add(unchecked((long)((b + 2UL) | 0xC000000000000000UL)));
            necromancyGuids.Add(unchecked((long)((b + 3UL) | 0x8000000000000000UL)));
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var slots = new HashSet<int>();
        foreach (var w in WeaponsPolicy.Weapons)
        {
            Check(keys.Add(w.Key), "unique weapon key: " + w.Key);
            Check(slots.Add(w.Slot), "unique weapon slot: " + w.Slot);
            Check(!string.IsNullOrWhiteSpace(w.NameZh) && !string.IsNullOrWhiteSpace(w.NameEn), "localized names present: " + w.Key);
            Check(!string.IsNullOrWhiteSpace(w.DescZh) && !string.IsNullOrWhiteSpace(w.DescEn), "localized descriptions present: " + w.Key);

            long[] guids = { w.ItemGuid, w.ItemDataGuid, w.ArmamentGuid, w.SelectionSeedId, w.CustomActionSelectionGuid };
            foreach (long g in guids)
            {
                Check(g < 0, "custom GUID uses DynamicExplicit high-bit subspace (disjoint from positive QDB GUIDs): " + w.Key);
                Check(allCustomGuids.Add(g), "custom GUID globally unique across all weapons: 0x" + g.ToString("X16"));
                Check(!necromancyGuids.Contains(g), "custom GUID disjoint from Necromancy T-015/T-023: 0x" + g.ToString("X16"));
            }

            // Template & native assets must be positive QDB GUIDs
            Check(w.TemplateWeaponGuid > 0 && w.TemplateArmamentGuid > 0 && w.BaseActionSelectionGuid > 0,
                "template/base GUIDs are positive QDB ids: " + w.Key);

            // Verify PooledPrefabRef 128-bit encoding matches hex32 Unity GUID
            var (d1, d2) = WeaponsPolicy.ParseUnityPrefabGuid(w.PrefabGuidHex);
            Check(d1 == w.PrefabGuidData1 && d2 == w.PrefabGuidData2,
                "PooledPrefabRef SerializableGuid matches hex32 for " + w.Key);
        }

        // Negative tests for ParseUnityPrefabGuid
        CheckThrows<ArgumentException>(() => WeaponsPolicy.ParseUnityPrefabGuid(""), "empty prefab GUID rejected");
        CheckThrows<ArgumentException>(() => WeaponsPolicy.ParseUnityPrefabGuid("1234"), "short prefab GUID rejected");
        CheckThrows<FormatException>(() => WeaponsPolicy.ParseUnityPrefabGuid("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz"), "non-hex prefab GUID rejected");

        // 3. Action catalog completeness & uniqueness across all 3 weapon classes
        Check(WeaponsPolicy.AllNunchakuActions.Length == 9, "9 native Nunchaku actions tracked");
        Check(WeaponsPolicy.AllCrossbowActions.Length == 4, "4 native Crossbow actions tracked");
        Check(WeaponsPolicy.AllKatanaActions.Length == 18, "18 native Katana actions tracked");

        var allNativeActions = WeaponsPolicy.AllNunchakuActions
            .Concat(WeaponsPolicy.AllCrossbowActions)
            .Concat(WeaponsPolicy.AllKatanaActions)
            .ToArray();
        Check(allNativeActions.All(g => g > 0), "all native weapon action GUIDs are positive");
        Check(allNativeActions.Distinct().Count() == allNativeActions.Length, "all 31 native weapon action GUIDs are unique");

        // Verify custom overrides reference real tracked actions and cover all 4 Crossbow actions, Nunchaku repaired combos & specials, & Katana ComboB
        var overrideActionSet = new HashSet<long>(
            WeaponsPolicy.Weapons.SelectMany(w => w.ActionOverrides).SelectMany(o => o.ActionGuids));
        foreach (long a in WeaponsPolicy.AllCrossbowActions)
            Check(overrideActionSet.Contains(a), "Crossbow action wired into weapon combos: " + a);
        foreach (long a in new[]
        {
            WeaponsPolicy.NunchuckAttackA1, WeaponsPolicy.NunchuckAttackB1,
            WeaponsPolicy.NunchuckRollAttackA, WeaponsPolicy.NunchuckDoubleStrike,
            WeaponsPolicy.NunchuckWhirlwind, WeaponsPolicy.NunchuckRoll
        })
        {
            Check(a > 0, "repaired Nunchaku action keeps native positive QDB GUID for ActionView binding: " + a);
            Check(overrideActionSet.Contains(a), "repaired Nunchaku action wired into combos: " + a);
        }
        Check(WeaponsPolicy.NunchakuColliderGuid < 0 && allCustomGuids.Add(WeaponsPolicy.NunchakuColliderGuid) &&
              !necromancyGuids.Contains(WeaponsPolicy.NunchakuColliderGuid),
            "Nunchaku custom collider GUID unique and disjoint");

        var ironwhip = WeaponsPolicy.Weapons.Single(w => w.Key == "nunchaku_ironwhip");
        Check(ironwhip.CloneActionSelection &&
              ironwhip.ActionOverrides.Any(o => o.ArmamentActionType == WeaponsPolicy.ActionTypeNormalCombos && o.ActionGuids.Length == 4) &&
              ironwhip.ActionOverrides.Any(o => o.ArmamentActionType == WeaponsPolicy.ActionTypeRunCombos) &&
              ironwhip.ActionOverrides.Any(o => o.ArmamentActionType == WeaponsPolicy.ActionTypeRollCombos),
            "nunchaku_ironwhip has full 4-hit NormalCombos plus Run/Roll combos");

        foreach (var tl in WeaponsPolicy.NunchakuActionTimelines)
        {
            Check(WeaponsPolicy.AllNunchakuActions.Contains(tl.BaseActionGuid), "timeline base action tracked: " + tl.PathSuffix);
            Check(tl.FrameCount > 0 && Math.Abs(tl.DurationSeconds - tl.FrameCount / 60.0) < 1e-6,
                "timeline duration matches 60fps FrameCount: " + tl.PathSuffix);
            Check(tl.ActiveStartSeconds > 0 && tl.ActiveStartSeconds < tl.RecoveryStartSeconds && tl.RecoveryStartSeconds <= tl.DurationSeconds,
                "timeline AttackSections monotonic within Duration: " + tl.PathSuffix);
            Check(tl.ColliderStartSeconds > 0 && tl.ColliderStartSeconds < tl.ColliderEndSeconds && tl.ColliderEndSeconds <= tl.DurationSeconds,
                "timeline WeaponColliders within Duration: " + tl.PathSuffix);
            Check(tl.QueueWindowStartSeconds > 0 && tl.QueueWindowStartSeconds < tl.NextAttackWindowStartSeconds &&
                  tl.NextAttackWindowStartSeconds <= tl.MovementInterruptStartSeconds && tl.MovementInterruptStartSeconds <= tl.DurationSeconds,
                "timeline combo/interrupt windows monotonic: " + tl.PathSuffix);
            var (startupF, activeF, recoveryF) = WeaponsPolicy.ComputeActionSegmentFrames(tl);
            Check(startupF >= 1 && activeF >= 1 && recoveryF >= 1 &&
                  startupF + activeF + recoveryF == tl.FrameCount &&
                  activeF == Math.Max(1, (int)Math.Round((tl.RecoveryStartSeconds - tl.ActiveStartSeconds) * 60.0)),
                $"timeline segments sum to FrameCount and Active matches RecoveryStart-ActiveStart: {tl.PathSuffix} ({startupF}+{activeF}+{recoveryF}={tl.FrameCount})");
            double allStart = WeaponsPolicy.ComputeInterruptibleByAllStartSeconds(tl);
            Check(allStart >= tl.MovementInterruptStartSeconds && allStart <= tl.DurationSeconds,
                "InterruptibleByAll stays >= InterruptibleByMovement and <= Duration: " + tl.PathSuffix);
        }

        foreach (long a in new[]
        {
            WeaponsPolicy.KatanaAttackA2Windup, WeaponsPolicy.KatanaAttackA2, WeaponsPolicy.KatanaAttackB2,
            WeaponsPolicy.KatanaAttackC2, WeaponsPolicy.KatanaAttackD2, WeaponsPolicy.KatanaAttackE2,
            WeaponsPolicy.KatanaRunAttackA1, WeaponsPolicy.KatanaRollAttackA1, WeaponsPolicy.KatanaAttackFromKnockdown
        })
            Check(overrideActionSet.Contains(a), "Katana ComboB/movement action wired: " + a);

        // Verify CloneActionSelection <-> ActionOverrides consistency
        foreach (var w in WeaponsPolicy.Weapons)
        {
            Check(w.CloneActionSelection == (w.ActionOverrides.Length > 0),
                "CloneActionSelection matches ActionOverrides presence for " + w.Key);
            foreach (var ov in w.ActionOverrides)
                Check(ov.ActionGuids != null && ov.ActionGuids.Length > 0, "override action list non-empty for " + w.Key);
        }

        // 4. WeaponClass / WeaponType / HandType correctness
        foreach (var w in WeaponsPolicy.Weapons.Where(x => x.Family == WeaponFamily.Nunchaku))
            Check(w.WeaponClass == 32 && w.WeaponType == 34 && w.HandType == 2, "Nunchaku class=32/type=34/hand=2: " + w.Key);
        foreach (var w in WeaponsPolicy.Weapons.Where(x => x.Family == WeaponFamily.Crossbow))
            Check(w.WeaponClass == 30 && w.WeaponType == 23 && w.HandType == 5, "Crossbow class=30/type=23/hand=5: " + w.Key);
        foreach (var w in WeaponsPolicy.Weapons.Where(x => x.Family == WeaponFamily.Katana))
            Check(w.WeaponClass == 34 && w.WeaponType == 37 && w.HandType == 2, "Katana class=34/type=37/hand=2: " + w.Key);

        // 5. Fillmore tables, activities, balance fallbacks
        Check(WeaponsPolicy.FillmoreStockTables.Length == 5, "5 root Fillmore stock tables");
        Check(WeaponsPolicy.FillmoreStockTables.Select(t => t.TableGuid).Distinct().Count() == 5, "Fillmore stock tables unique");
        Check(WeaponsPolicy.FillmoreRestockActivities.Length == 7, "7 Fillmore restock activities");
        Check(WeaponsPolicy.FillmoreRestockActivities.Select(a => a.ActivityGuid).Distinct().Count() == 7, "Fillmore activities unique");
        Check(WeaponsPolicy.BalanceTypeFallbacks.Length == 3, "3 BalanceConfigData WeaponType fallbacks");
        Check(WeaponsPolicy.Hooks.Length == 19, "19 audited Harmony hooks declared");

        // 6. Clamping & scaling (with negative/bad inputs)
        Check(WeaponsPolicy.ClampDamageScale(1.0f) == 1.0f, "damage scale normal");
        Check(WeaponsPolicy.ClampDamageScale(0.01f) == WeaponsPolicy.MinDamageScale, "damage scale low clamp");
        Check(WeaponsPolicy.ClampDamageScale(-5f) == WeaponsPolicy.MinDamageScale, "damage scale negative clamp");
        Check(WeaponsPolicy.ClampDamageScale(99f) == WeaponsPolicy.MaxDamageScale, "damage scale high clamp");
        Check(WeaponsPolicy.ClampDamageScale(float.NaN) == WeaponsPolicy.DefaultDamageScale, "damage scale NaN fallback");
        Check(WeaponsPolicy.ClampDamageScale(float.PositiveInfinity) == WeaponsPolicy.DefaultDamageScale, "damage scale +Inf fallback");
        Check(WeaponsPolicy.ClampDamageScale(float.NegativeInfinity) == WeaponsPolicy.DefaultDamageScale, "damage scale -Inf fallback");
        Check(WeaponsPolicy.ToFpRaw(1.0) == 65536L, "FP raw 1.0 == 65536");
        Check(WeaponsPolicy.ToFpRaw(double.NaN) == 65536L, "FP raw NaN fallback");
        Check(WeaponsPolicy.ToFpRaw(-10.0) == (long)Math.Round(0.1 * 65536.0), "FP raw negative clamp");
        Check(WeaponsPolicy.ToFpRaw(50.0) == (long)Math.Round(10.0 * 65536.0), "FP raw high clamp");

        // 7. Config filtering & negative tests
        Check(WeaponsPolicy.SelectEnabledWeapons(true, true, true, true, "").Length == 6, "all enabled -> 6");
        Check(WeaponsPolicy.SelectEnabledWeapons(false, true, true, true, "").Length == 0, "master disabled -> 0");
        Check(WeaponsPolicy.SelectEnabledWeapons(true, true, false, false, "").Length == 2, "nunchaku only -> 2");
        Check(WeaponsPolicy.SelectEnabledWeapons(true, false, true, false, "").Length == 2, "crossbow only -> 2");
        Check(WeaponsPolicy.SelectEnabledWeapons(true, false, false, true, "").Length == 2, "katana only -> 2");
        Check(WeaponsPolicy.SelectEnabledWeapons(true, true, true, true, "nunchaku_ironwhip, KATANA_SAKURA").Length == 2, "CSV allowlist case-insensitive");
        Check(WeaponsPolicy.SelectEnabledWeapons(true, false, true, true, "nunchaku_ironwhip").Length == 0, "family off overrides allowlist");
        Check(WeaponsPolicy.SelectEnabledWeapons(true, true, true, true, "nonexistent_weapon").Length == 0, "unknown CSV key selects none");

        // 8. Grant & character matching
        Check(WeaponsPolicy.IsTargetCharacter("TestHeroA", "testheroa"), "target character match case-insensitive");
        Check(!WeaponsPolicy.IsTargetCharacter("", "TestHeroA"), "empty target character never matches");
        Check(!WeaponsPolicy.IsTargetCharacter("TestHeroA", ""), "empty actual character never matches");
        string granted = WeaponsPolicy.AddGrant("", "TestHeroA", "nunchaku_ironwhip");
        Check(WeaponsPolicy.HasGrant(granted, "testheroa", "NUNCHAKU_IRONWHIP"), "HasGrant detects granted key");
        Check(!WeaponsPolicy.HasGrant(granted, "TestHeroA", "katana_sakura"), "HasGrant isolates different weapons");
        Check(WeaponsPolicy.AddGrant(granted, "TestHeroA", "nunchaku_ironwhip") == granted, "AddGrant is idempotent");
        string granted2 = WeaponsPolicy.AddGrant(granted, "TestHeroA", "katana_sakura");
        Check(WeaponsPolicy.HasGrant(granted2, "TestHeroA", "katana_sakura") && WeaponsPolicy.HasGrant(granted2, "TestHeroA", "nunchaku_ironwhip"),
            "AddGrant preserves prior grants");

        // 9. Crossbow rune compatibility & mis-tagged shield rune exclusion rules
        Check(WeaponsPolicy.ShouldAddCrossbowCompatibility(new[] { 20, 21 }), "Bow+Greatbow rune adds Crossbow");
        Check(WeaponsPolicy.ShouldAddCrossbowCompatibility(new[] { 21 }), "Greatbow rune adds Crossbow");
        Check(!WeaponsPolicy.ShouldAddCrossbowCompatibility(new[] { 20, 21, 30 }), "already containing Crossbow is skipped");
        Check(!WeaponsPolicy.ShouldAddCrossbowCompatibility(new[] { 14, 15, 32, 34 }), "melee-only rune is skipped");
        Check(!WeaponsPolicy.ShouldAddCrossbowCompatibility(Array.Empty<int>()), "empty class list is skipped");
        Check(!WeaponsPolicy.ShouldAddCrossbowCompatibility(null), "null class list is skipped");
        Check(WeaponsPolicy.KnownShieldRuneGuids.Count == 11, "11 QDB mis-tagged shield runes tracked");
        foreach (long shieldRune in WeaponsPolicy.KnownShieldRuneGuids)
        {
            Check(WeaponsPolicy.IsShieldMisTaggedRune(shieldRune), "shield rune recognized: " + shieldRune);
            Check(!WeaponsPolicy.ShouldAddCrossbowCompatibility(new[] { 20, 21 }, shieldRune),
                "shield rune excluded from Crossbow even with Bow/Greatbow flags: " + shieldRune);
        }

        // 10. Nunchaku view grip & whip angle bounds
        Check(WeaponsPolicy.ClampWhipAngle(10.0) == 10.0, "whip angle inside bounds preserved");
        Check(WeaponsPolicy.ClampWhipAngle(90.0) == WeaponsPolicy.NunchakuWhipMaxAngleDeg, "whip angle positive clamped");
        Check(WeaponsPolicy.ClampWhipAngle(-90.0) == -WeaponsPolicy.NunchakuWhipMaxAngleDeg, "whip angle negative clamped");
        Check(WeaponsPolicy.ClampWhipAngle(double.NaN) == 0.0, "whip angle NaN fallback 0");
        Check(WeaponsPolicy.ClampWhipAngle(double.PositiveInfinity) == 0.0, "whip angle Inf fallback 0");
        var nunchaku0 = WeaponsPolicy.Weapons.Single(w => w.Key == "nunchaku_ironwhip");
        Check(WeaponsPolicy.IsNunchakuItemGuid(nunchaku0.ItemGuid), "IsNunchakuItemGuid detects nunchaku_ironwhip");
        Check(!WeaponsPolicy.IsNunchakuItemGuid(WeaponsPolicy.Weapons.Single(w => w.Key == "katana_odachi").ItemGuid),
            "IsNunchakuItemGuid excludes non-nunchaku weapon");
        Check(WeaponsPolicy.IsNunchakuViewWeapon(WeaponsPolicy.OriginalIronwhipWeaponDataGuid, null),
            "IsNunchakuViewWeapon matches native ironwhipChains WeaponData GUID");
        Check(WeaponsPolicy.IsNunchakuViewWeapon(0L, "ironwhipChainsView(Clone)"),
            "IsNunchakuViewWeapon matches ironwhipChains prefab name fallback");
        Check(WeaponsPolicy.IsNunchakuViewWeapon(nunchaku0.ItemGuid, ""),
            "IsNunchakuViewWeapon matches custom nunchaku ItemGuid");
        Check(!WeaponsPolicy.IsNunchakuViewWeapon(WeaponsPolicy.TemplateChippedDaggersGuid, "chippedDaggersView(Clone)"),
            "IsNunchakuViewWeapon rejects non-nunchaku prefab");

        // 11. Embedded icon resource mapping (distinct icons for Nunchaku & Crossbow)
        var iconNames = new HashSet<string>();
        foreach (var w in WeaponsPolicy.Weapons)
        {
            string res = WeaponsPolicy.GetEmbeddedIconResourceName(w);
            if (w.Family == WeaponFamily.Nunchaku || w.Family == WeaponFamily.Crossbow)
                Check(!string.IsNullOrEmpty(res) && iconNames.Add(res),
                    "distinct embedded icon mapped for " + w.Key + ": " + res);
            else
                Check(res == null, "Katana preserves template curved-sword icon: " + w.Key);
        }
        Check(iconNames.Count == 4, "4 distinct embedded PNG icons declared for Nunchaku + Crossbow");

        // 12. Nunchaku native parity (elemental trait DropLevel, blunt DamageVisualType, Riposte finishers, native filter)
        Check(WeaponsPolicy.NunchucksArmamentFilterGuid > 0, "native nunchucks filter GUID positive");
        Check(WeaponsPolicy.RiposteFinisherConfigGuids.Length == 2 &&
              WeaponsPolicy.RiposteFinisherConfigGuids.All(g => g > 0) &&
              WeaponsPolicy.RiposteFinisherConfigGuids.Distinct().Count() == 2,
            "2 distinct positive Riposte finisher config GUIDs tracked");
        foreach (var w in WeaponsPolicy.Weapons)
        {
            if (w.Family == WeaponFamily.Nunchaku)
            {
                Check(w.DropLevel >= WeaponsPolicy.MinElementalTraitDropLevel && WeaponsPolicy.IsEligibleForElementalTraits(w),
                    $"Nunchaku {w.Key} DropLevel={w.DropLevel} >= {WeaponsPolicy.MinElementalTraitDropLevel} for elemental override traits");
                Check(WeaponsPolicy.ResolveDefaultDamageVisualType(w) == WeaponsPolicy.DamageVisualTypeCrushLight,
                    $"Nunchaku {w.Key} uses CrushLight damage visual type");
            }
            else
            {
                Check(WeaponsPolicy.ResolveDefaultDamageVisualType(w) == 0,
                    $"Non-nunchaku {w.Key} preserves template damage visual type");
            }
        }
        var lowDropCounterexample = WeaponsPolicy.Weapons.Single(w => w.Key == "nunchaku_ironwhip") with { DropLevel = 1 };
        Check(!WeaponsPolicy.IsEligibleForElementalTraits(lowDropCounterexample),
            "DropLevel=1 counterexample is rejected by elemental trait DropLevel gate");
        Check(!WeaponsPolicy.IsEligibleForElementalTraits(null), "null spec is rejected by elemental trait check");

        Check(WeaponsPolicy.ShouldAddNunchakuRiposteFinisher(new[] { 0, 1, 2, 4, 3, 5, 17, 14 }),
            "Riposte config containing DoubleDagger(17) without Nunchaku(32) adds Nunchaku");
        Check(!WeaponsPolicy.ShouldAddNunchakuRiposteFinisher(new[] { 0, 1, 17, 32 }),
            "Riposte config already containing Nunchaku(32) is idempotently skipped");
        Check(!WeaponsPolicy.ShouldAddNunchakuRiposteFinisher(new[] { 0, 1, 2 }),
            "Riposte config without DoubleDagger(17) is skipped");
        Check(!WeaponsPolicy.ShouldAddNunchakuRiposteFinisher(Array.Empty<int>()), "empty finisher list skipped");
        Check(!WeaponsPolicy.ShouldAddNunchakuRiposteFinisher(null), "null finisher list skipped");
        Check(WeaponsPolicy.OfficialWorldLutGuid > 0, "OfficialWorldLutGuid positive");
        Check(MathF.Abs(WeaponsPolicy.ComputeNunchakuEnchantmentLocalCenterY(0.48f) - 0.24f) < 1e-5f,
            "ComputeNunchakuEnchantmentLocalCenterY halves baton length");
        Check(MathF.Abs(WeaponsPolicy.ComputeNunchakuEnchantmentLocalCenterY(0.05f) - 0.24f) < 1e-5f &&
              MathF.Abs(WeaponsPolicy.ComputeNunchakuEnchantmentLocalCenterY(float.NaN) - 0.24f) < 1e-5f,
            "ComputeNunchakuEnchantmentLocalCenterY clamps tiny/NaN baton lengths");
        Check(MathF.Abs(WeaponsPolicy.ComputeNunchakuEnchantmentScaleY(0.48f, 0.20f) - 0.68f) < 1e-5f,
            "ComputeNunchakuEnchantmentScaleY adds positive vertical offset");
        Check(MathF.Abs(WeaponsPolicy.ComputeNunchakuEnchantmentScaleY(0.48f, -0.45f) - 0.10f) < 1e-5f &&
              MathF.Abs(WeaponsPolicy.ComputeNunchakuEnchantmentScaleY(float.NaN, float.NaN) - 0.48f) < 1e-5f,
            "ComputeNunchakuEnchantmentScaleY enforces floor and NaN fallback");

        // 13. T-123 soft-chain mesh splitter, vertex colors32 propagation, Verlet chain solver, and lifecycle/circuit breaker
        RunSoftChainTests();

        // 14. T-133 Nunchaku Blazing Twin-Throw rune (GUIDs, twin crossing boomerang kinematics, 11-part flying pose, dual-arm choreography, fire-ribbon mesh)
        RunDualThrowTests(allCustomGuids, necromancyGuids);

        // 13. BuildGuard negative tests (using temp fake Steam tree)
        CheckThrows<InvalidOperationException>(() => WeaponsBuildGuard.Verify("", null), "BuildGuard rejects empty mods path");
        string tempRoot = Path.Combine(Path.GetTempPath(), "nrfw-weapons-guard-" + Guid.NewGuid().ToString("N"));
        try
        {
            string modsDir = Path.Combine(tempRoot, "common", "NoRestForTheWicked", "Mods");
            Directory.CreateDirectory(modsDir);
            string acfPath = Path.Combine(tempRoot, "appmanifest_1371980.acf");
            File.WriteAllText(acfPath, "\"AppState\" { \"buildid\" \"99999999\" }");
            CheckThrows<InvalidOperationException>(() => WeaponsBuildGuard.Verify(modsDir, null), "BuildGuard rejects wrong buildid");

            File.WriteAllText(acfPath, "\"AppState\" { \"buildid\" \"22928553\" }");
            CheckThrows<InvalidOperationException>(() => WeaponsBuildGuard.Verify(modsDir, null), "BuildGuard rejects missing GameAssembly.dll");
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }

        Console.WriteLine($"WeaponsTests: passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void RunSoftChainTests()
    {
        var verts = new List<ChainVec3>();
        var norms = new List<ChainVec3>();
        var tangs = new List<ChainVec4>();
        var uvs = new List<ChainVec2>();
        var colors = new List<ChainColor32>();
        var tris = new List<int>();

        void AddConnectedBox(float minY, float maxY, byte rTag = 255)
        {
            int b = verts.Count;
            verts.Add(new ChainVec3(-0.02f, minY, -0.02f));
            verts.Add(new ChainVec3(0.02f, minY, -0.02f));
            verts.Add(new ChainVec3(0.02f, maxY, 0.02f));
            verts.Add(new ChainVec3(-0.02f, maxY, 0.02f));
            for (int k = 0; k < 4; ++k)
            {
                norms.Add(ChainVec3.Forward);
                tangs.Add(new ChainVec4(1f, 0f, 0f, 1f));
                uvs.Add(new ChainVec2(0.1f * k, 0.2f));
                colors.Add(new ChainColor32(rTag, (byte)(50 + k), 200, 255));
            }
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
        }

        // Gripped handle + small clevis pieces inside [-0.26, -0.215] (span < 0.05 -> grouped with grip)
        AddConnectedBox(-0.72f, -0.24f, 11);
        AddConnectedBox(-0.25f, -0.22f, 12);
        // 9 chain links inside [-0.26, +0.26] with span 0.071 > 0.05
        float[] linkCenters = { -0.218f, -0.169f, -0.113f, -0.058f, -0.006f, 0.044f, 0.100f, 0.155f, 0.210f };
        for (int li = 0; li < linkCenters.Length; ++li)
            AddConnectedBox(linkCenters[li] - 0.0355f, linkCenters[li] + 0.0355f, (byte)(20 + li));
        // Far handle + small clevis pieces inside [+0.215, +0.257]
        AddConnectedBox(0.22f, 0.25f, 99);
        AddConnectedBox(0.24f, 0.72f, 99);

        var split = NunchakuMeshSplitter.Split(verts.ToArray(), norms.ToArray(), tangs.ToArray(), uvs.ToArray(), tris.ToArray(), colors.ToArray());
        Check(split.Success, "synthetic nunchaku mesh splits cleanly");
        Check(split.LinkParts.Length == 9, "splitter extracts 9 chain link components");
        Check(split.TotalOutputTriangles == split.TotalInputTriangles && split.TotalOutputTriangles == 26,
            "splitter preserves all 26 input triangles");
        Check(split.GripPart.Colors.Length == split.GripPart.Vertices.Length && split.GripPart.Colors.All(c => (c.R == 11 || c.R == 12) && c.B == 200),
            "splitter preserves explicit vertex colors on grip handle");
        Check(split.FarHandlePart.Colors.Length == split.FarHandlePart.Vertices.Length && split.FarHandlePart.Colors.All(c => c.R == 99 && c.A == 255),
            "splitter preserves explicit vertex colors on far handle");
        for (int li = 0; li < split.LinkParts.Length; ++li)
            Check(split.LinkParts[li].Colors.Length == split.LinkParts[li].Vertices.Length && split.LinkParts[li].Colors.All(c => c.R == (byte)(20 + li)),
                $"link {li} preserves explicit vertex colors");

        var splitDefaultColor = NunchakuMeshSplitter.Split(verts.ToArray(), norms.ToArray(), tangs.ToArray(), uvs.ToArray(), tris.ToArray());
        Check(splitDefaultColor.Success &&
              splitDefaultColor.GripPart.Colors.All(c => c.R == 255 && c.G == 255 && c.B == 255 && c.A == 255) &&
              splitDefaultColor.FarHandlePart.Colors.All(c => c.R == 255 && c.G == 255 && c.B == 255 && c.A == 255) &&
              splitDefaultColor.LinkParts.All(lp => lp.Colors.All(c => c.R == 255 && c.A == 255)),
            "splitter fills white ChainColor32.White when source colors32 is absent");
        Check(Math.Abs(split.GripPart.PivotOffsetY) < 1e-6f, "grip pivot offset is 0");
        Check(Math.Abs(split.FarHandlePart.PivotOffsetY - NunchakuChainPolicy.FarHandleAnchorY) < 1e-6f,
            "far handle pivot offset matches FarHandleAnchorY");
        for (int i = 0; i < split.LinkParts.Length; ++i)
        {
            var lp = split.LinkParts[i];
            Check(lp.Normals.Length == lp.Vertices.Length && lp.Tangents.Length == lp.Vertices.Length && lp.UVs.Length == lp.Vertices.Length,
                $"link {i} preserves vertex attributes");
            if (i > 0)
                Check(lp.RestCenterY > split.LinkParts[i - 1].RestCenterY, $"link {i} sorted ascending by RestCenterY");
        }
        for (int i = 0; i < split.SegmentLengths.Length; ++i)
            Check(split.SegmentLengths[i] > 0.01f, $"segment {i} length positive");

        // Negative test: single-piece dagger without chain links must fail split cleanly
        var daggerVerts = new[]
        {
            new ChainVec3(0f, -0.3f, 0f),
            new ChainVec3(0.05f, 0.4f, 0f),
            new ChainVec3(-0.05f, 0.4f, 0f),
        };
        var daggerSplit = NunchakuMeshSplitter.Split(daggerVerts, null, null, null, new[] { 0, 1, 2 });
        Check(!daggerSplit.Success, "single-piece non-nunchaku mesh is rejected by splitter");

        // Solver test 1: idle droop under gravity
        var solver = new NunchakuChainSolver(split);
        var rigPos = new ChainVec3(0f, 1.5f, 0f);
        var rigRot = ChainQuat.Identity;
        solver.Reset(rigPos, rigRot);
        for (int f = 0; f < 120; ++f)
            solver.Step(rigPos, rigRot, 1f / 60f);

        Check(solver.FarHandleTipWorldPos.Y < solver.NodePos[0].Y, "idle nunchaku far handle droops below grip anchor");
        for (int i = 0; i < solver.NodePos.Length; ++i)
            Check(solver.NodePos[i].IsFinite, $"idle node {i} finite");

        ChainVec3 gripUp = rigRot.Rotate(ChainVec3.Up).Normalized;
        for (int i = 0; i < split.SegmentLengths.Length; ++i)
        {
            float segLen = ChainVec3.Distance(solver.NodePos[i], solver.NodePos[i + 1]);
            Check(MathF.Abs(segLen - split.SegmentLengths[i]) <= 1e-3f,
                $"idle segment {i} length preserved ({segLen:F4} vs {split.SegmentLengths[i]:F4})");

            ChainVec3 prevDir = i == 0 ? gripUp : (solver.NodePos[i] - solver.NodePos[i - 1]).Normalized;
            ChainVec3 dir = (solver.NodePos[i + 1] - solver.NodePos[i]).Normalized;
            float angleDeg = MathF.Acos(Math.Clamp(ChainVec3.Dot(prevDir, dir), -1f, 1f)) * (180f / MathF.PI);
            float limit = (i == 0 || i == split.LinkParts.Length)
                ? NunchakuChainPolicy.MaxClevisBendDeg
                : NunchakuChainPolicy.MaxLinkBendDeg;
            Check(angleDeg <= limit + 1e-2f, $"idle joint {i} angle clamped ({angleDeg:F2} <= {limit:F2})");
        }

        // Anti-clipping capsule verification (nodes 2..N-1 stay outside gripped handle capsule)
        var capA = rigPos + rigRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleStartY, 0f));
        var capB = rigPos + rigRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleEndY, 0f));
        var ab = capB - capA;
        float abSq = ab.LengthSquared;
        for (int i = 2; i < solver.NodePos.Length; ++i)
        {
            float t = Math.Clamp(ChainVec3.Dot(solver.NodePos[i] - capA, ab) / abSq, 0f, 1f);
            float dist = ChainVec3.Distance(solver.NodePos[i], capA + ab * t);
            Check(dist >= NunchakuChainPolicy.GripCapsuleRadius - 1e-3f,
                $"node {i} stays outside grip capsule ({dist:F4} >= {NunchakuChainPolicy.GripCapsuleRadius:F4})");
        }

        // Solver test 2: swing inertia & lag when moving rapidly in +X
        for (int f = 0; f < 10; ++f)
        {
            rigPos = new ChainVec3((f + 1) * 0.08f, 1.5f, 0f);
            solver.Step(rigPos, rigRot, 1f / 60f);
        }
        Check(solver.FarHandleTipWorldPos.X < rigPos.X, "moving +X causes far handle to lag behind (-X side)");
        for (int f = 0; f < 90; ++f)
            solver.Step(rigPos, rigRot, 1f / 60f);
        Check(solver.FarHandleTipWorldPos.IsFinite, "far handle remains finite after settling");

        // Solver test 3: skipped/invalid/hitch dt keeps anchor pinned, angles clamped, and capsule clear
        var dtSeq = new[] { 0f, -0.05f, float.NaN, 0.35f, 2.0f, 1f / 60f };
        for (int sIdx = 0; sIdx < dtSeq.Length; ++sIdx)
        {
            rigPos = rigPos + new ChainVec3(0.06f, 0.02f, -0.03f);
            rigRot = ChainQuat.Multiply(ChainQuat.FromAxisAngle(ChainVec3.Forward, 0.12f), rigRot).Normalized;
            solver.Step(rigPos, rigRot, dtSeq[sIdx]);

            ChainVec3 expectedAnchor = rigPos + rigRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripAnchorY, 0f));
            float anchorGap = ChainVec3.Distance(solver.NodePos[0], expectedAnchor);
            Check(anchorGap < 1e-4f, $"dt={dtSeq[sIdx]} keeps NodePos[0] pinned to grip anchor (gap={anchorGap:F6})");

            ChainVec3 stepGripUp = rigRot.Rotate(ChainVec3.Up).Normalized;
            ChainVec3 clevisDir = (solver.NodePos[1] - solver.NodePos[0]).Normalized;
            float clevisDeg = MathF.Acos(Math.Clamp(ChainVec3.Dot(stepGripUp, clevisDir), -1f, 1f)) * (180f / MathF.PI);
            Check(clevisDeg <= NunchakuChainPolicy.MaxClevisBendDeg + 1e-2f,
                $"dt={dtSeq[sIdx]} preserves clevis angle limit ({clevisDeg:F2}deg)");

            var sCapA = rigPos + rigRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleStartY, 0f));
            var sCapB = rigPos + rigRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleEndY, 0f));
            NunchakuChainSolver.ClosestPointsSegments(
                solver.NodePos[split.LinkParts.Length], solver.NodePos[split.LinkParts.Length + 1],
                sCapA, sCapB, out _, out _, out ChainVec3 sc1, out ChainVec3 sc2);
            float segClear = ChainVec3.Distance(sc1, sc2) - NunchakuChainPolicy.GripCapsuleRadius;
            Check(segClear >= -1e-4f, $"dt={dtSeq[sIdx]} keeps far-handle segment clear of grip capsule ({segClear:F5}m)");
        }

        // Solver test 4: teleport guard
        var teleportPos = new ChainVec3(100f, 10f, -50f);
        solver.Step(teleportPos, rigRot, 1f / 60f);
        Check(ChainVec3.Distance(solver.NodePos[0], teleportPos + rigRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripAnchorY, 0f))) < 1e-3f,
            "teleport snaps anchor cleanly without NaN");
        Check(solver.FarHandleTipWorldPos.IsFinite && ChainVec3.Distance(solver.FarHandleTipWorldPos, teleportPos) < 2.0f,
            "teleport snaps far handle cleanly without stretching");

        // Solver test 5: rapid 360-deg 3D swing + sudden halt has zero >90deg twist flips and <1e-4m tip consistency
        var swingSolver = new NunchakuChainSolver(split);
        var swingPos = new ChainVec3(0f, 1.5f, 0f);
        var swingRot = ChainQuat.Identity;
        swingSolver.Reset(swingPos, swingRot);
        var prevDirs = new ChainVec3[split.LinkParts.Length + 1];
        var prevRots = new ChainQuat[split.LinkParts.Length + 1];
        void CaptureFrame()
        {
            for (int i = 0; i < split.LinkParts.Length; ++i)
            {
                prevRots[i] = swingSolver.LinkWorldRot[i];
                prevDirs[i] = prevRots[i].Rotate(ChainVec3.Up).Normalized;
            }
            prevRots[split.LinkParts.Length] = swingSolver.FarHandleWorldRot;
            prevDirs[split.LinkParts.Length] = prevRots[split.LinkParts.Length].Rotate(ChainVec3.Up).Normalized;
        }
        CaptureFrame();
        float maxTwistJump = 0f;
        int flipsOver90 = 0;
        float minSwingCapClear = float.PositiveInfinity;
        float maxTipDrift = 0f;
        float farSegLen = split.SegmentLengths[split.LinkParts.Length];
        for (int f = 1; f <= 90; ++f)
        {
            if (f <= 45)
            {
                float angle = (f / 45f) * (2f * MathF.PI);
                swingPos = new ChainVec3(MathF.Cos(angle) * 0.6f, 1.5f + MathF.Sin(angle * 2f) * 0.25f, MathF.Sin(angle) * 0.6f);
                swingRot = ChainQuat.Multiply(
                    ChainQuat.FromAxisAngle(ChainVec3.Forward, MathF.Sin(angle) * 1.1f),
                    ChainQuat.FromAxisAngle(ChainVec3.Right, angle)).Normalized;
            }
            swingSolver.Step(swingPos, swingRot, 1f / 60f);

            for (int i = 0; i <= split.LinkParts.Length; ++i)
            {
                ChainQuat curRot = i < split.LinkParts.Length ? swingSolver.LinkWorldRot[i] : swingSolver.FarHandleWorldRot;
                ChainVec3 curDir = curRot.Rotate(ChainVec3.Up).Normalized;
                ChainQuat transported = ChainQuat.Multiply(ChainQuat.FromToRotation(prevDirs[i], curDir), prevRots[i]).Normalized;
                ChainVec3 refX = transported.Rotate(ChainVec3.Right);
                ChainVec3 curX = curRot.Rotate(ChainVec3.Right);
                float cosA = Math.Clamp(ChainVec3.Dot(refX, curX), -1f, 1f);
                float twistDeg = MathF.Acos(cosA) * (180f / MathF.PI);
                if (twistDeg > maxTwistJump) maxTwistJump = twistDeg;
                if (twistDeg > 90f) ++flipsOver90;
            }
            CaptureFrame();

            var swCapA = swingPos + swingRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleStartY, 0f));
            var swCapB = swingPos + swingRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleEndY, 0f));
            NunchakuChainSolver.ClosestPointsSegments(
                swingSolver.NodePos[split.LinkParts.Length], swingSolver.NodePos[split.LinkParts.Length + 1],
                swCapA, swCapB, out _, out _, out ChainVec3 fc1, out ChainVec3 fc2);
            float clear = ChainVec3.Distance(fc1, fc2) - NunchakuChainPolicy.GripCapsuleRadius;
            if (clear < minSwingCapClear) minSwingCapClear = clear;

            ChainVec3 expectedTip = swingSolver.FarHandleWorldPos + swingSolver.FarHandleWorldRot.Rotate(ChainVec3.Up) * farSegLen;
            float tipDrift = ChainVec3.Distance(expectedTip, swingSolver.FarHandleTipWorldPos);
            if (tipDrift > maxTipDrift) maxTipDrift = tipDrift;
        }
        Check(flipsOver90 == 0 && maxTwistJump < 30f, $"360-deg swing has zero >90deg twist flips (max={maxTwistJump:F2}deg, flips={flipsOver90})");
        Check(minSwingCapClear >= -1e-4f, $"360-deg swing keeps far-handle segment clear of grip capsule ({minSwingCapClear:F5}m)");
        Check(maxTipDrift < 1e-4f, $"FarHandleTipWorldPos aligns with FarHandleWorldRot.Rotate(Up)*len ({maxTipDrift:F6}m)");

        // Solver test 6: sheathing calms chain during fast sprint/dodge movement and resumes cleanly
        var sheathSolver = new NunchakuChainSolver(split);
        var shPos = new ChainVec3(0f, 1.5f, 0f);
        var shRot = ChainQuat.FromAxisAngle(ChainVec3.Forward, 0.4f);
        sheathSolver.Reset(shPos, shRot);
        for (int f = 0; f < 40; ++f)
        {
            shPos = new ChainVec3(f * 0.20f, 1.5f, 0f); // 12 m/s sprint/dodge speed
            sheathSolver.Step(shPos, shRot, 1f / 60f, scale: 1f, sheathed: true);
        }
        Check(sheathSolver.FarHandleTipWorldPos.Y < sheathSolver.NodePos[0].Y - 0.35f,
            $"sheathed sprint hangs calmly downward ({sheathSolver.FarHandleTipWorldPos.Y:F3} < {sheathSolver.NodePos[0].Y:F3})");
        Check(sheathSolver.FarHandleTipWorldPos.X > shPos.X - 0.35f,
            "sheathed sprint does not trail/whip wildly behind character");
        sheathSolver.Step(shPos, shRot, 1f / 60f, scale: 1f, sheathed: false);
        Check(sheathSolver.FarHandleTipWorldPos.IsFinite, "unsheathe transition remains finite");

        // Solver test 7: non-unit & mirrored rig.lossyScale compensation (LinksRoot + Solver scale)
        var scaleCases = new[]
        {
            (0.5f, 0.5f, 0.5f),
            (2.0f, 2.0f, 2.0f),
            (1.0f, 1.5f, 1.0f),
            (-1.0f, 1.0f, 1.0f),
        };
        foreach (var (sx, sy, sz) in scaleCases)
        {
            float wScale = NunchakuChainPolicy.ComputeUniformChainScale(sx, sy, sz);
            ChainVec3 compScale = NunchakuChainPolicy.ComputeCompensatingLocalScale(wScale, sx, sy, sz);
            Check(MathF.Abs(sx * compScale.X - wScale) < 1e-4f &&
                  MathF.Abs(sy * compScale.Y - wScale) < 1e-4f &&
                  MathF.Abs(sz * compScale.Z - wScale) < 1e-4f,
                $"compensating LinksRoot scale cancels ({sx},{sy},{sz}) to uniform +{wScale}");

            var scSolver = new NunchakuChainSolver(split);
            var scBasePos = new ChainVec3(1f, 2f, -1f);
            var scPos = scBasePos;
            var scRot = ChainQuat.FromAxisAngle(ChainVec3.Forward, 0.75f);
            scSolver.Reset(scPos, scRot, wScale);
            for (int f = 0; f < 30; ++f)
            {
                scPos = scBasePos + new ChainVec3(f * 0.03f, 0f, 0f);
                scSolver.Step(scPos, scRot, 1f / 60f, wScale, sheathed: false);
            }

            ChainVec3 gripAnchorWorld = scPos + scRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripAnchorY * sy, 0f));
            Check(ChainVec3.Distance(gripAnchorWorld, scSolver.NodePos[0]) < 1e-4f,
                $"scale ({sx},{sy},{sz}) keeps Grip anchor locked to NodePos[0]");

            // Simulate LinksRoot -> FarHandle transform chain with mirrored/non-unit rig.lossyScale
            ChainQuat invRig = ChainQuat.Inverse(scRot);
            ChainVec3 deltaWorld = scSolver.FarHandleWorldPos - scPos;
            ChainVec3 unrotated = invRig.Rotate(deltaWorld);
            ChainVec3 localPos = new(unrotated.X / wScale, unrotated.Y / wScale, unrotated.Z / wScale);
            ChainQuat localRot = ChainQuat.Multiply(invRig, scSolver.FarHandleWorldRot);
            ChainVec3 localTip = localPos + localRot.Rotate(new ChainVec3(0f, farSegLen, 0f));
            ChainVec3 linksRootScaled = new(localTip.X * compScale.X, localTip.Y * compScale.Y, localTip.Z * compScale.Z);
            ChainVec3 rigScaled = new(linksRootScaled.X * sx, linksRootScaled.Y * sy, linksRootScaled.Z * sz);
            ChainVec3 renderedFarTip = scPos + scRot.Rotate(rigScaled);
            float tipErr = ChainVec3.Distance(renderedFarTip, scSolver.FarHandleTipWorldPos);
            Check(tipErr < 1e-4f, $"scale ({sx},{sy},{sz}) rendered FarTip matches Solver.FarHandleTipWorldPos ({tipErr:F6}m)");
        }

        // Tracker lifecycle & fault circuit breaker
        var tracker = new NunchakuSoftChainTracker();
        Check(tracker.AttachRig(101, 201) && tracker.ActiveRigCount == 1 && tracker.CachedMeshCount == 1,
            "tracker records attached rig and cached mesh");
        Check(tracker.DetachRig(101) && tracker.ActiveRigCount == 0, "tracker detaches rig cleanly");
        tracker.RetireSession(clearMeshes: true);
        Check(tracker.CachedMeshCount == 0, "tracker clears mesh cache on session retire");
        tracker.AttachRig(102, 202);
        tracker.RecordFault();
        tracker.RecordFault();
        Check(!tracker.IsTripped, "breaker stays closed below MaxSoftChainFaults");
        tracker.RecordFault();
        Check(tracker.IsTripped && tracker.ActiveRigCount == 0 && !tracker.AttachRig(103, 202),
            "breaker trips at 3 faults, clears active rigs, and blocks re-attach");
    }

    private static void RunDualThrowTests(HashSet<long> allCustomGuids, HashSet<long> necromancyGuids)
    {
        // 14a. GUID uniqueness & disjointness across QDB, custom weapons, colliders, Necromancy, and Arsenal buckler
        const long arsenalBucklerProjGuid = unchecked((long)(0x0000543038370101UL | 0xC000000000000000UL));
        var t083ClonedActionGuids = new HashSet<long>
        {
            WeaponsPolicy.ClonedNunchuckAttackA1,
            WeaponsPolicy.ClonedNunchuckAttackB1,
            WeaponsPolicy.ClonedNunchuckRollAttackA,
            WeaponsPolicy.ClonedNunchuckDoubleStrike,
            WeaponsPolicy.ClonedNunchuckWhirlwind,
            WeaponsPolicy.ClonedNunchuckRoll,
        };

        Check(NunchakuDualThrowPolicy.AllManagedGuids.Length == 5, "5 managed custom GUIDs in NunchakuDualThrowPolicy");
        foreach (long g in NunchakuDualThrowPolicy.AllManagedGuids)
        {
            Check(g < 0, "dual-throw GUID uses negative high-bit DynamicExplicit subspace: 0x" + g.ToString("X16"));
            Check(allCustomGuids.Add(g), "dual-throw GUID disjoint from all custom weapons & colliders: 0x" + g.ToString("X16"));
            Check(!necromancyGuids.Contains(g), "dual-throw GUID disjoint from Necromancy: 0x" + g.ToString("X16"));
            Check(!t083ClonedActionGuids.Contains(g), "dual-throw GUID disjoint from T-083 action GUIDs: 0x" + g.ToString("X16"));
            Check(g != arsenalBucklerProjGuid, "dual-throw GUID disjoint from Arsenal buckler projectile GUID");
        }

        Check(NunchakuDualThrowPolicy.TemplateFireThrowRuneGuid > 0 &&
              NunchakuDualThrowPolicy.TemplateFireThrowActionGuid > 0 &&
              NunchakuDualThrowPolicy.BaseMartialBodyAnimGuid > 0 &&
              NunchakuDualThrowPolicy.ThrowAxeProjectileTemplateGuid > 0 &&
              NunchakuDualThrowPolicy.ThrowAxeViewDataGuid > 0 &&
              NunchakuDualThrowPolicy.TomeOfHealingGuid > 0,
            "all shipped template GUIDs in NunchakuDualThrowPolicy are positive QDB GUIDs");

        Check(NunchakuDualThrowPolicy.EleanorStockTables.Length == 4 &&
              NunchakuDualThrowPolicy.EleanorStockTables.All(t => t.TableGuid > 0) &&
              NunchakuDualThrowPolicy.EleanorStockTables.Select(t => t.TableGuid).Distinct().Count() == 4,
            "4 distinct positive Eleanor rune stock tables");
        Check(NunchakuDualThrowPolicy.EleanorRestockActivities.Length == 6 &&
              NunchakuDualThrowPolicy.EleanorRestockActivities.All(a => a.ActivityGuid > 0) &&
              NunchakuDualThrowPolicy.EleanorRestockActivities.Select(a => a.ActivityGuid).Distinct().Count() == 6,
            "6 distinct positive Eleanor restock activities");

        Check(NunchakuDualThrowPolicy.StartupFrames + NunchakuDualThrowPolicy.ActiveFrames + NunchakuDualThrowPolicy.RecoveryFrames ==
              NunchakuDualThrowPolicy.TotalFrames,
            "dual-throw Startup + Active + Recovery frames sum to TotalFrames (108)");
        Check(NunchakuDualThrowPolicy.WindupGuardStartFrame < NunchakuDualThrowPolicy.WindupGuardEndFrame &&
              NunchakuDualThrowPolicy.WindupGuardEndFrame < NunchakuDualThrowPolicy.RightReleaseFrame &&
              NunchakuDualThrowPolicy.RightReleaseFrame < NunchakuDualThrowPolicy.LeftReleaseFrame &&
              NunchakuDualThrowPolicy.LeftReleaseFrame < NunchakuDualThrowPolicy.QueueWindowFrame &&
              NunchakuDualThrowPolicy.QueueWindowFrame < NunchakuDualThrowPolicy.InterruptActionFrame &&
              NunchakuDualThrowPolicy.InterruptActionFrame < NunchakuDualThrowPolicy.InterruptMoveFrame &&
              NunchakuDualThrowPolicy.InterruptMoveFrame < NunchakuDualThrowPolicy.InterruptAllFrame &&
              NunchakuDualThrowPolicy.InterruptAllFrame < NunchakuDualThrowPolicy.TotalFrames,
            "dual-throw timeline frame milestones strictly monotonic");
        Check(NunchakuDualThrowPolicy.FocusCostRaw == 50L * 65536L, "dual-throw Focus cost is 50 Focus");

        Check(NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(NunchakuDualThrowPolicy.RightProjectileGuid) &&
              NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(NunchakuDualThrowPolicy.LeftProjectileGuid) &&
              !NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(NunchakuDualThrowPolicy.ThrowAxeProjectileTemplateGuid) &&
              !NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(0L),
            "IsDualThrowProjectileGuid matches only Right/Left dual-throw projectile GUIDs");
        Check(NunchakuDualThrowPolicy.GetProjectileSideSign(NunchakuDualThrowPolicy.RightProjectileGuid) == +1 &&
              NunchakuDualThrowPolicy.GetProjectileSideSign(NunchakuDualThrowPolicy.LeftProjectileGuid) == -1,
            "GetProjectileSideSign maps Right->+1 and Left->-1");

        // Registration & guard decision positive + negative cases
        Check(NunchakuDualThrowPolicy.DecideProjectileRegistration(false, false) == DualThrowRegistrationDecision.Fail &&
              NunchakuDualThrowPolicy.DecideProjectileRegistration(false, true) == DualThrowRegistrationDecision.Fail,
            "DecideProjectileRegistration fails closed when native EntityData export missing");
        Check(NunchakuDualThrowPolicy.DecideProjectileRegistration(true, false) == DualThrowRegistrationDecision.Add &&
              NunchakuDualThrowPolicy.DecideProjectileRegistration(true, true) == DualThrowRegistrationDecision.Reuse,
            "DecideProjectileRegistration selects Add vs Reuse accurately");
        Check(NunchakuDualThrowPolicy.IsValidStorageIndex(1, 5) && NunchakuDualThrowPolicy.IsValidStorageIndex(5, 5) &&
              !NunchakuDualThrowPolicy.IsValidStorageIndex(0, 5) && !NunchakuDualThrowPolicy.IsValidStorageIndex(6, 5) &&
              !NunchakuDualThrowPolicy.IsValidStorageIndex(1, 0),
            "IsValidStorageIndex enforces 1-based storage bounds");
        Check(!NunchakuDualThrowPolicy.NeedsProjectileFallback(true, true) &&
              NunchakuDualThrowPolicy.NeedsProjectileFallback(false, true) &&
              NunchakuDualThrowPolicy.NeedsProjectileFallback(true, false) &&
              NunchakuDualThrowPolicy.NeedsProjectileFallback(false, false),
            "NeedsProjectileFallback triggers on any storage or pointer mismatch");

        // 14b. Twin crossing boomerang kinematics: simultaneous 60Hz integration of BOTH nunchucks!
        NunchakuDualThrowPolicy.ComputeOwnerHandTarget(0, 0, 0, 0, 1, +1, out double rHandX, out double rHandY, out double rHandZ);
        NunchakuDualThrowPolicy.ComputeOwnerHandTarget(0, 0, 0, 0, 1, -1, out double lHandX, out double lHandY, out double lHandZ);
        Check(Math.Abs(rHandX - NunchakuDualThrowPolicy.HandSocketLateralOffset) < 1e-6 &&
              Math.Abs(lHandX + NunchakuDualThrowPolicy.HandSocketLateralOffset) < 1e-6 &&
              Math.Abs(rHandY - NunchakuDualThrowPolicy.HandSocketHeightOffset) < 1e-6 &&
              Math.Abs(rHandZ) < 1e-6 && Math.Abs(lHandZ) < 1e-6,
            "ComputeOwnerHandTarget places Right (+X) and Left (-X) sockets symmetrically around forward +Z");

        double rx = rHandX, ry = rHandY, rz = 0.30;
        double lx = lHandX, ly = lHandY, lz = 0.30;
        bool rRet = false, lRet = false;
        bool rCaught = false, lCaught = false;
        double rCatchTime = -1, lCatchTime = -1;
        double maxRightOutX = rx, minRightCrossX = rx;
        double minLeftOutX = lx, maxLeftCrossX = lx;
        double maxRightZ = rz, maxLeftZ = lz;
        double maxMirrorAsymmetry = 0.0;

        const double dt = 1.0 / 60.0;
        for (int step = 0; step < 120 && (!rCaught || !lCaught); ++step)
        {
            double t = step * dt;
            if (!rRet && t >= NunchakuDualThrowPolicy.OutboundTurnSeconds) rRet = true;
            if (!lRet && t >= NunchakuDualThrowPolicy.OutboundTurnSeconds) lRet = true;

            if (!rCaught)
            {
                NunchakuDualThrowPolicy.ComputeTwinBoomerangVelocity(
                    t, rRet, NunchakuDualThrowPolicy.OutboundTurnSeconds,
                    rx, ry, rz, rHandX, rHandY, rHandZ, 0.0, 1.0, +1, NunchakuDualThrowPolicy.CatchRadius,
                    out double rvx, out double rvy, out double rvz, out rCaught);
                if (rCaught) rCatchTime = t;
                else { rx += rvx * dt; ry += rvy * dt; rz += rvz * dt; }
                if (rx > maxRightOutX) maxRightOutX = rx;
                if (rx < minRightCrossX) minRightCrossX = rx;
                if (rz > maxRightZ) maxRightZ = rz;
            }
            if (!lCaught)
            {
                NunchakuDualThrowPolicy.ComputeTwinBoomerangVelocity(
                    t, lRet, NunchakuDualThrowPolicy.OutboundTurnSeconds,
                    lx, ly, lz, lHandX, lHandY, lHandZ, 0.0, 1.0, -1, NunchakuDualThrowPolicy.CatchRadius,
                    out double lvx, out double lvy, out double lvz, out lCaught);
                if (lCaught) lCatchTime = t;
                else { lx += lvx * dt; ly += lvy * dt; lz += lvz * dt; }
                if (lx < minLeftOutX) minLeftOutX = lx;
                if (lx > maxLeftCrossX) maxLeftCrossX = lx;
                if (lz > maxLeftZ) maxLeftZ = lz;
            }
            if (!rCaught && !lCaught)
            {
                double asym = Math.Abs(rx + lx) + Math.Abs(ry - ly) + Math.Abs(rz - lz);
                if (asym > maxMirrorAsymmetry) maxMirrorAsymmetry = asym;
            }
        }

        Check(rCaught && lCaught, $"both Right ({rCatchTime:F3}s) and Left ({lCatchTime:F3}s) blazing nunchucks return and catch cleanly");
        Check(rCatchTime > 0.70 && rCatchTime < NunchakuDualThrowPolicy.MaxFlightSeconds &&
              Math.Abs(rCatchTime - lCatchTime) < 1e-6,
            $"twin flight duration ({rCatchTime:F3}s) within [0.70s, {NunchakuDualThrowPolicy.MaxFlightSeconds:F2}s] and symmetric");
        Check(maxMirrorAsymmetry < 1e-6, $"Left/Right trajectories maintain exact mirror symmetry ({maxMirrorAsymmetry:E2})");
        Check(maxRightOutX > 0.65 && minLeftOutX < -0.65,
            $"both sticks sweep wide outward first (R maxX={maxRightOutX:F2}m, L minX={minLeftOutX:F2}m)");
        Check(minRightCrossX < -0.15 && maxLeftCrossX > 0.15,
            $"both sticks cross through centerline onto opposite flanks (R minX={minRightCrossX:F2}m, L maxX={maxLeftCrossX:F2}m)");
        Check(maxRightZ > 6.5 && maxRightZ < 10.5 && maxLeftZ > 6.5 && maxLeftZ < 10.5,
            $"forward reach hits mid-range sweet spot (maxZ={maxRightZ:F2}m)");

        // Moving & turning player homing test + early wall-bounce return test
        {
            double wx = 0.26, wy = 1.04, wz = 0.30;
            bool wCaught = false;
            double wallTurnSec = 0.18; // hits wall early at 0.18s!
            for (int step = 0; step < 105 && !wCaught; ++step)
            {
                double t = step * dt;
                bool wRet = t >= wallTurnSec;
                double ownerX = t * 4.5; // player strafing fast at 4.5 m/s!
                double angle = t * 1.2;
                NunchakuDualThrowPolicy.ComputeOwnerHandTarget(
                    ownerX, 0.0, -t * 1.5, Math.Sin(angle), Math.Cos(angle), +1,
                    out double hx, out double hy, out double hz);
                NunchakuDualThrowPolicy.ComputeTwinBoomerangVelocity(
                    t, wRet, wallTurnSec, wx, wy, wz, hx, hy, hz, 0.0, 1.0, +1, NunchakuDualThrowPolicy.CatchRadius,
                    out double vx, out double vy, out double vz, out wCaught);
                if (!wCaught) { wx += vx * dt; wy += vy * dt; wz += vz * dt; }
            }
            Check(wCaught, "wall-bounced nunchuck tracks moving/rotating owner and catches cleanly");
        }

        // Non-finite & degenerate input safety
        NunchakuDualThrowPolicy.ComputeTwinBoomerangVelocity(
            double.NaN, false, double.NaN, 0, 1, 2, 0, 1, 0, 0, 0, +1, double.NaN,
            out double nanVx, out double nanVy, out double nanVz, out bool nanCatch);
        Check(double.IsFinite(nanVx) && double.IsFinite(nanVy) && double.IsFinite(nanVz) && !nanCatch,
            "ComputeTwinBoomerangVelocity handles NaN time/turn/catchRadius and zero launchDir safely");

        // 14c. Airborne 11-part centrifugal flying nunchuck pose solver
        var poseR = new FlyingNunchuckPoseOutput(9);
        var poseL = new FlyingNunchuckPoseOutput(9);
        Check(MathF.Abs(NunchakuDualThrowPolicy.EvaluateApexTurnFlexFactor(0.45f, 0.45f) - 1f) < 1e-5f &&
              NunchakuDualThrowPolicy.EvaluateApexTurnFlexFactor(0.05f, 0.45f) == 0f &&
              NunchakuDualThrowPolicy.EvaluateApexTurnFlexFactor(float.NaN, 0.45f) == 0f,
            "EvaluateApexTurnFlexFactor peaks at apex and vanishes outside window / on NaN");

        NunchakuDualThrowPolicy.ComputeFlyingNunchuckPose(45f, +1, 0f, -0.245f, -0.723f, 0.245f, 0.48f, poseR);
        NunchakuDualThrowPolicy.ComputeFlyingNunchuckPose(45f, -1, 1f, -0.245f, -0.723f, 0.245f, 0.48f, poseL);
        Check(MathF.Abs(poseR.HalfSpreadAngleDeg - NunchakuDualThrowPolicy.StraightHalfSpreadDeg) < 1e-4f &&
              MathF.Abs(poseL.HalfSpreadAngleDeg - NunchakuDualThrowPolicy.ApexTurnHalfSpreadDeg) < 1e-4f,
            "flying nunchuck V-spread dynamically contracts from 75 deg (straight) to 52 deg (apex whip)");
        Check(poseR.GripLocalPos.IsFinite && poseR.FarLocalPos.IsFinite &&
              poseR.GripLocalRot.IsFinite && poseR.FarLocalRot.IsFinite &&
              poseR.LinkLocalPos.All(p => p.IsFinite) && poseR.LinkLocalRot.All(q => q.IsFinite),
            "all 11 flying nunchuck part transforms (Grip + 9 Links + FarHandle) are finite");
        Check(ChainVec3.Distance(poseR.TipALocalPos, poseR.TipBLocalPos) > 0.85f,
            $"centrifugal V-spread separates outer baton tips ({ChainVec3.Distance(poseR.TipALocalPos, poseR.TipBLocalPos):F3}m > 0.85m)");
        Check(ChainVec3.Distance(poseR.TipALocalPos, poseL.TipALocalPos) > 0.15f,
            "Right (+1) and Left (-1) flying nunchucks bank and spin in opposite directions");

        // 14d. C1 dual-arm + torso martial choreography continuity & phases
        Check(NunchakuDualThrowPolicy.EvaluateChoreography(-0.1f, 1.8f, false, false, -1f, -1f).BlendWeight == 0f &&
              NunchakuDualThrowPolicy.EvaluateChoreography(1.8f, 1.8f, false, false, -1f, -1f).BlendWeight == 0f &&
              NunchakuDualThrowPolicy.EvaluateChoreography(float.NaN, 1.8f, false, false, -1f, -1f).BlendWeight == 0f,
            "choreography returns zero weight outside [0, dur) and on NaN");

        var windupPose = NunchakuDualThrowPolicy.EvaluateChoreography(0.26f, 1.8f, false, false, -1f, -1f);
        var hurlPose = NunchakuDualThrowPolicy.EvaluateChoreography(0.45f, 1.8f, true, true, -1f, -1f);
        Check(windupPose.Spine3.PitchX < -2.0f && hurlPose.Spine3.PitchX > 4.0f,
            "torso coils backward during windup and snaps forward during twin release");
        Check(windupPose.RightUpperArm.YawY < -20f && hurlPose.RightUpperArm.YawY > 20f &&
              windupPose.LeftUpperArm.YawY > 20f && hurlPose.LeftUpperArm.YawY < -20f,
            "BOTH Left and Right arms cross inward across chest on windup and whip outward symmetrically on release");
        Check(windupPose.HandGlowIntensity > 0.5f && hurlPose.HandGlowIntensity == 0f,
            "in-hand ember glow lights up during windup and turns off while both sticks are airborne");
        Check(NunchakuDualThrowPolicy.EvaluateCatchRecoil(0.05f) > 0.25f &&
              NunchakuDualThrowPolicy.EvaluateCatchRecoil(-1f) == 0f &&
              NunchakuDualThrowPolicy.EvaluateCatchRecoil(0.30f) == 0f,
            "catch wrist recoil impulse peaks cleanly after catch and damps to zero");

        // Verify C1 smoothness across 1800 1ms steps (no snap jumps!)
        float maxStepDeltaDeg = 0f;
        var prevPose = NunchakuDualThrowPolicy.EvaluateChoreography(0f, 1.8f, false, false, -1f, -1f);
        static float MaxJointStep(EulerDelta a, EulerDelta b) =>
            MathF.Max(MathF.Abs(a.PitchX - b.PitchX), MathF.Max(MathF.Abs(a.YawY - b.YawY), MathF.Abs(a.RollZ - b.RollZ)));
        for (int ms = 1; ms < 1800; ++ms)
        {
            float sec = ms * 0.001f;
            var curPose = NunchakuDualThrowPolicy.EvaluateChoreography(sec, 1.8f, sec > 0.34f && sec < 1.15f, sec > 0.38f && sec < 1.18f, -1f, -1f);
            float stepMax = 0f;
            stepMax = MathF.Max(stepMax, MaxJointStep(prevPose.Spine3, curPose.Spine3));
            stepMax = MathF.Max(stepMax, MaxJointStep(prevPose.RightUpperArm, curPose.RightUpperArm));
            stepMax = MathF.Max(stepMax, MaxJointStep(prevPose.RightForearm, curPose.RightForearm));
            stepMax = MathF.Max(stepMax, MaxJointStep(prevPose.RightHand, curPose.RightHand));
            stepMax = MathF.Max(stepMax, MaxJointStep(prevPose.LeftUpperArm, curPose.LeftUpperArm));
            stepMax = MathF.Max(stepMax, MaxJointStep(prevPose.LeftForearm, curPose.LeftForearm));
            stepMax = MathF.Max(stepMax, MaxJointStep(prevPose.LeftHand, curPose.LeftHand));
            if (stepMax > maxStepDeltaDeg) maxStepDeltaDeg = stepMax;
            prevPose = curPose;
        }
        Check(maxStepDeltaDeg < 2.5f, $"choreography is C1 smooth across 1800 1ms samples (maxDelta={maxStepDeltaDeg:F3} deg/ms)");

        // 14e. Double-sided fire-ribbon ring buffer & mesh generator
        var ring = new FireRibbonTrailRing(16);
        var geo = new FireRibbonGeometryData();
        Span<RibbonSamplePoint> buf = stackalloc RibbonSamplePoint[16];
        ring.PushSample(new ChainVec3(float.NaN, 0f, 0f), ChainVec3.Up, 1.0f);
        Check(ring.Count == 0, "FireRibbonTrailRing ignores NaN sample positions");

        for (int i = 0; i < 12; ++i)
        {
            float ang = i * 0.35f;
            var pos = new ChainVec3(MathF.Cos(ang) * 0.55f, 1.1f, i * 0.32f + MathF.Sin(ang) * 0.55f);
            ring.PushSample(pos, ChainVec3.Up, 1.0f + i * 0.016f);
        }
        // Micro-step (< minDistance) updates newest point in place rather than adding a zero-length quad
        ring.PushSample(new ChainVec3(MathF.Cos(11 * 0.35f) * 0.55f + 0.005f, 1.1f, 11 * 0.32f + MathF.Sin(11 * 0.35f) * 0.55f),
            ChainVec3.Up, 1.0f + 11.5f * 0.016f);
        int activeN = ring.CopyActiveNewestFirst(buf, 1.0f + 11.5f * 0.016f, NunchakuDualThrowPolicy.DefaultRibbonLifetimeSec);
        Check(activeN == 12, $"FireRibbonTrailRing retains all 12 recent samples and merges micro-steps ({activeN})");

        NunchakuDualThrowPolicy.BuildFireRibbonGeometry(
            buf.Slice(0, activeN), new ChainVec3(0f, 1.1f, 1.5f),
            1.0f + 11 * 0.016f, NunchakuDualThrowPolicy.DefaultRibbonLifetimeSec,
            NunchakuDualThrowPolicy.DefaultRibbonHeadHalfWidth, NunchakuDualThrowPolicy.DefaultRibbonTailHalfWidth,
            geo);
        Check(geo.ActiveVertexCount == 2 * activeN && geo.ActiveIndexCount == 12 * (activeN - 1),
            $"double-sided fire ribbon emits {geo.ActiveVertexCount} verts and {geo.ActiveIndexCount} indices");
        Check(geo.Triangles.Take(geo.ActiveIndexCount).All(idx => idx >= 0 && idx < geo.ActiveVertexCount),
            "all fire-ribbon triangle indices are within active vertex bounds");
        Check(geo.Colors[0].A > 230 && geo.Colors[geo.ActiveVertexCount - 1].A == 0,
            $"fire-ribbon vertex alpha fades smoothly from head ({geo.Colors[0].A}) to tail ({geo.Colors[geo.ActiveVertexCount - 1].A})");
        float headWidth = ChainVec3.Distance(geo.Vertices[0], geo.Vertices[1]);
        float tailWidth = ChainVec3.Distance(geo.Vertices[geo.ActiveVertexCount - 2], geo.Vertices[geo.ActiveVertexCount - 1]);
        Check(headWidth > tailWidth * 4.0f, $"fire-ribbon tapers from head ({headWidth:F3}m) to tail ({tailWidth:F3}m)");

        // Expiry & <2 sample negative cases
        int expiredN = ring.CopyActiveNewestFirst(buf, 5.0f, NunchakuDualThrowPolicy.DefaultRibbonLifetimeSec);
        Check(expiredN == 0, "expired fire-ribbon samples are pruned cleanly");
        NunchakuDualThrowPolicy.BuildFireRibbonGeometry(
            ReadOnlySpan<RibbonSamplePoint>.Empty, ChainVec3.Zero, 5.0f, 0.24f, 0.13f, 0.02f, geo);
        Check(geo.ActiveVertexCount == 0 && geo.ActiveIndexCount == 0,
            "BuildFireRibbonGeometry clears active counts when < 2 samples remain");
    }
}
