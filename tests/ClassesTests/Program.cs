using System;
using System.Collections.Generic;
using System.Linq;
using Classes;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Assert(bool condition, string description)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine("PASS: " + description);
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL: " + description);
        }
    }

    public static int Main()
    {
        TestCatalogClassesAndTraits();
        TestBalanceClampsAndCounterExamples();
        TestPointsAndRespec();
        TestJsonPersistenceAndSanitization();
        TestHotkeyEdgeDetectionAndFocusGate();
        TestBuildGateAndOfflineLock();
        TestAnonymousProfileKey();
        Assert(ClassesPolicy.Version == "0.1.0-combo.20261203-1", "T-104 version");
        var idA = new ClassesPolicy.SaveSlot(7, 3);
        Assert(idA.Key != new ClassesPolicy.SaveSlot(7, 4).Key && idA.Key != new ClassesPolicy.SaveSlot(8, 3).Key, "same display name: both halves of save id distinguish slots");
        Assert(idA.Key == new ClassesPolicy.SaveSlot(7, 3).Key && idA.Key.StartsWith("save_"), "rename and legacy name slots do not change save identity");
        Assert(default(ClassesPolicy.SaveSlot).Key == null, "unknown save id has no writable key");
        Assert(ClassesPolicy.CanBind(true,true,1) && !ClassesPolicy.CanBind(false,true,1) && !ClassesPolicy.CanBind(true,null,1) && !ClassesPolicy.CanBind(true,false,1) && !ClassesPolicy.CanBind(true,true,2), "only verified offline single player can bind");
        var seen = new object();
        Assert(ClassesPolicy.CanEdit(true,seen,seen,false,false) && !ClassesPolicy.CanEdit(true,seen,new object(),false,false) && !ClassesPolicy.CanEdit(false,seen,seen,false,false), "confirmed current snapshot only");
        Assert(!ClassesPolicy.CanEdit(true,seen,seen,true,false) && !ClassesPolicy.CanEdit(true,seen,seen,false,true), "failed save or stats circuit cannot authorize edit");
        Assert(ClassesPolicy.ValidStatsSize(2840) && !ClassesPolicy.ValidStatsSize(16), "native inline-buffer contract, not proxy size");
        var budget = new ClassesPolicy.FailureBudget();
        Assert(budget.Failure(0).Stack && budget.Failure(1) == default, "first failure stack only, next suppressed");
        budget.Success();
        Assert(budget.Failure(10000) == (false, 2, false), "timed suppressed summary across intermittent successes");
        for (int i = 0; i < 3; ++i) budget.Failure(10001+i);
        Assert(!budget.Disabled && budget.Failure(10005) == (false,4,true) && budget.Failure(10006) == default, "fifth consecutive failure trips once");
        var focus = new ComboKeyState();
        focus.Update(false, false, false, false, false);
        Assert(!focus.Update(true, true, true, false, false), "held F6 on refocus must not acquire cursor");

        Console.WriteLine($"ClassesTests summary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestCatalogClassesAndTraits()
    {
        Assert(ClassesCatalog.All.Length == 20, "catalog defines exactly 20 curated classes");

        var enumIds = new HashSet<int>();
        var enumNames = new HashSet<string>(StringComparer.Ordinal);
        var traitIds = new HashSet<string>(StringComparer.Ordinal);
        int totalTraits = 0;

        // Deprecated/invalid official enum IDs must never appear in the curated 20.
        var forbiddenIds = new HashSet<int> { 0, 26, 32, 41 };

        foreach (var cls in ClassesCatalog.All)
        {
            Assert(cls.EnumId > 0 && cls.EnumId <= 41 && !forbiddenIds.Contains(cls.EnumId),
                $"class {cls.EnumName} enum ID {cls.EnumId} is valid and non-deprecated");
            Assert(enumIds.Add(cls.EnumId), $"class enum ID {cls.EnumId} is unique");
            Assert(enumNames.Add(cls.EnumName), $"class enum name {cls.EnumName} is unique");
            Assert(!string.IsNullOrWhiteSpace(cls.NameEn) && !string.IsNullOrWhiteSpace(cls.NameZh) && !string.IsNullOrWhiteSpace(cls.RoleZh),
                $"class {cls.EnumName} has EN/ZH names and role description");
            Assert(ClassesPolicy.StatClamps.ContainsKey(cls.InnateEffect.StatType),
                $"class {cls.EnumName} innate stat {cls.InnateEffect.StatType} is registered in balance clamps");
            Assert(cls.Traits != null && cls.Traits.Length == ClassesPolicy.TraitSlotCount,
                $"class {cls.EnumName} has exactly 3 trait slots");

            int maxSum = 0;
            for (int slot = 0; slot < cls.Traits.Length; ++slot)
            {
                var t = cls.Traits[slot];
                totalTraits++;
                Assert(traitIds.Add(t.Id), $"trait id {t.Id} is globally unique");
                Assert(t.SlotIndex == slot && t.MaxRank == ClassesPolicy.TraitSlotMaxRanks[slot],
                    $"trait {t.Id} slot {slot} max rank matches {ClassesPolicy.TraitSlotMaxRanks[slot]}");
                Assert(!string.IsNullOrWhiteSpace(t.NameEn) && !string.IsNullOrWhiteSpace(t.NameZh) && !string.IsNullOrWhiteSpace(t.SummaryZh),
                    $"trait {t.Id} has EN/ZH names and summary");
                Assert(t.Effects != null && t.Effects.Length > 0, $"trait {t.Id} has at least one stat effect");
                foreach (var eff in t.Effects)
                {
                    Assert(ClassesPolicy.StatClamps.TryGetValue(eff.StatType, out var clamp) &&
                           eff.ModificationType == clamp.DefaultModType,
                        $"trait {t.Id} stat {eff.StatType} uses verified ModificationType {eff.ModificationType}");
                }
                maxSum += t.MaxRank;
            }
            Assert(maxSum == ClassesPolicy.MaxTotalPoints, $"class {cls.EnumName} trait max ranks sum to {ClassesPolicy.MaxTotalPoints}");
        }

        Assert(totalTraits == 60, "catalog defines exactly 60 traits across 20 classes");
        Assert(!ClassesCatalog.TryGetClass(0, out _), "counter-example: class ID 0 (None) is rejected");
        Assert(!ClassesCatalog.TryGetClass(999, out _), "counter-example: unknown class ID 999 is rejected");
    }

    private static void TestBalanceClampsAndCounterExamples()
    {
        // Every class at max level (30) and max ranks (4,3,3) produces non-empty clamped effects strictly within bounds.
        foreach (var cls in ClassesCatalog.All)
        {
            var snap = ClassesPolicy.ResolveBuild(cls.EnumId, new[] { 4, 3, 3 }, heroLevel: 30);
            Assert(snap.HasActiveEffects && snap.AvailablePoints == 10,
                $"max-level build for {cls.EnumName} resolves active clamped effects");
            foreach (var eff in snap.Effects)
            {
                var clamp = ClassesPolicy.StatClamps[eff.StatType];
                Assert(eff.Value >= clamp.Min - 1e-9 && eff.Value <= clamp.Max + 1e-9 && eff.FpRaw != 0,
                    $"effect stat {eff.StatType} for {cls.EnumName} stays within [{clamp.Min}, {clamp.Max}]");
            }
        }

        // Counter-examples: extreme/malicious/NaN values must be clamped or zeroed.
        Assert(Math.Abs(ClassesPolicy.ClampStatValue(ClassesPolicy.StatMaxHealth, 99.0) - 0.30) < 1e-9,
            "counter-example: +9900% MaxHealth clamps to +30%");
        Assert(Math.Abs(ClassesPolicy.ClampStatValue(ClassesPolicy.StatLifesteal, 5.0) - 0.10) < 1e-9,
            "counter-example: +500% Lifesteal clamps to +10%");
        Assert(Math.Abs(ClassesPolicy.ClampStatValue(ClassesPolicy.StatDamageTaken, -0.95) - (-0.15)) < 1e-9,
            "counter-example: -95% DamageTaken clamps to -15%");
        Assert(Math.Abs(ClassesPolicy.ClampStatValue(ClassesPolicy.StatMaxHealth, -0.50)) < 1e-9,
            "counter-example: negative MaxHealth clamps to 0");
        Assert(ClassesPolicy.ClampStatValue(ClassesPolicy.StatMaxHealth, double.NaN) == 0.0 &&
               ClassesPolicy.ClampStatValue(ClassesPolicy.StatMaxHealth, double.PositiveInfinity) == 0.0,
            "counter-example: NaN/Infinity clamp to 0");
        Assert(ClassesPolicy.ClampStatValue(9999, 0.5) == 0.0,
            "counter-example: unregistered stat type clamps to 0");
        Assert(ClassesPolicy.ToFpRaw(1.0) == 65536L && ClassesPolicy.ToFpRaw(0.1) == 6554L && ClassesPolicy.ToFpRaw(double.NaN) == 0L,
            "FP raw conversion matches Q16.16 fixed point");
    }

    private static void TestPointsAndRespec()
    {
        Assert(ClassesPolicy.AvailablePointsForLevel(-3) == 0, "counter-example: negative level yields 0 points");
        Assert(ClassesPolicy.AvailablePointsForLevel(0) == 0, "level 0 yields 0 points");
        Assert(ClassesPolicy.AvailablePointsForLevel(1) == 0, "level 1 yields 0 points");
        Assert(ClassesPolicy.AvailablePointsForLevel(2) == 0, "level 2 yields 0 points");
        Assert(ClassesPolicy.AvailablePointsForLevel(3) == 1, "level 3 yields 1 point");
        Assert(ClassesPolicy.AvailablePointsForLevel(6) == 2, "level 6 yields 2 points");
        Assert(ClassesPolicy.AvailablePointsForLevel(15) == 5, "level 15 yields 5 points");
        Assert(ClassesPolicy.AvailablePointsForLevel(30) == 10, "level 30 yields max 10 points");
        Assert(ClassesPolicy.AvailablePointsForLevel(99) == 10, "level 99 stays capped at 10 points");

        // Invest, over-budget rejection, refund, and respec.
        int[] ranks = ClassesPolicy.RespecRanks();
        Assert(ClassesPolicy.TryAdjustTraitRank(ranks, 0, +1, availablePoints: 2, out ranks) && ranks.SequenceEqual(new[] { 1, 0, 0 }),
            "invest +1 into slot 0 succeeds");
        Assert(ClassesPolicy.TryAdjustTraitRank(ranks, 1, +1, availablePoints: 2, out ranks) && ranks.SequenceEqual(new[] { 1, 1, 0 }),
            "invest +1 into slot 1 succeeds");
        Assert(!ClassesPolicy.TryAdjustTraitRank(ranks, 2, +1, availablePoints: 2, out _),
            "counter-example: exceeding 2-point budget is rejected");
        Assert(!ClassesPolicy.TryAdjustTraitRank(ranks, 2, -1, availablePoints: 2, out _),
            "counter-example: decrementing slot at rank 0 is rejected");
        Assert(!ClassesPolicy.TryAdjustTraitRank(ranks, 5, +1, availablePoints: 10, out _),
            "counter-example: invalid slot index 5 is rejected");
        Assert(!ClassesPolicy.TryAdjustTraitRank(new[] { 4, 0, 0 }, 0, +1, availablePoints: 10, out _),
            "counter-example: exceeding slot 0 max rank 4 is rejected");
        Assert(ClassesPolicy.TryAdjustTraitRank(ranks, 0, -1, availablePoints: 2, out ranks) && ranks.SequenceEqual(new[] { 0, 1, 0 }),
            "refund -1 from slot 0 succeeds");

        int[] respec = ClassesPolicy.RespecRanks();
        Assert(ClassesPolicy.SpentPoints(respec) == 0 && respec.SequenceEqual(new[] { 0, 0, 0 }),
            "respec returns all spent points to zero");

        // Level-1 hero still receives innate class passive even with 0 trait points.
        var lv1 = ClassesPolicy.ResolveBuild(35, new[] { 4, 3, 3 }, heroLevel: 1);
        Assert(lv1.HasActiveEffects && ClassesPolicy.SpentPoints(lv1.TraitRanks) == 0,
            "level-1 hero gets innate mastery and trait ranks clamped to 0 points");
    }

    private static void TestJsonPersistenceAndSanitization()
    {
        var store = new ProfileStore();
        var charA = ClassesPolicy.GetOrCreateProfile(store, "slot_CHARA00000000001");
        var charB = ClassesPolicy.GetOrCreateProfile(store, "slot_CHARB00000000002");

        ClassesPolicy.SwitchClass(charA, 35, heroLevel: 30); // Necromancer
        charA.TraitRanks = new[] { 3, 2, 1 };
        ClassesPolicy.SwitchClass(charA, 12, heroLevel: 30); // Paladin (saves Necro build)
        charA.TraitRanks = new[] { 4, 3, 0 };

        ClassesPolicy.SwitchClass(charB, 28, heroLevel: 15); // Marksman (5 pts)
        charB.TraitRanks = new[] { 2, 2, 1 };

        string json = ClassesPolicy.SerializeStore(store);
        var loaded = ClassesPolicy.DeserializeStore(json, out bool recovered);
        Assert(!recovered && loaded.Profiles.Count == 2, "JSON round-trip preserves both isolated character slots");

        var loadedA = ClassesPolicy.GetOrCreateProfile(loaded, "slot_CHARA00000000001");
        var loadedB = ClassesPolicy.GetOrCreateProfile(loaded, "slot_CHARB00000000002");
        Assert(loadedA.SelectedClassId == 12 && loadedA.TraitRanks.SequenceEqual(new[] { 4, 3, 0 }),
            "slot A active Paladin build survives round-trip");
        Assert(loadedB.SelectedClassId == 28 && loadedB.TraitRanks.SequenceEqual(new[] { 2, 2, 1 }),
            "slot B active Marksman build survives round-trip independently");

        // Switching slot A back to Necromancer restores its saved build.
        ClassesPolicy.SwitchClass(loadedA, 35, heroLevel: 30);
        Assert(loadedA.SelectedClassId == 35 && loadedA.TraitRanks.SequenceEqual(new[] { 3, 2, 1 }),
            "switching back restores saved per-class trait build");

        // Counter-example: corrupted JSON recovers safely without throwing.
        var badStore = ClassesPolicy.DeserializeStore("{not valid json!!!", out bool badRecovered);
        Assert(badRecovered && badStore.Profiles.Count == 0,
            "counter-example: corrupted JSON recovers cleanly to empty store");

        // Counter-example: tampered JSON with unknown class ID & oversized ranks is sanitized.
        string tampered = "{\"schema_version\":1,\"profiles\":{\"slot_X\":{\"selected_class_id\":999,\"trait_ranks\":[99,99,99]},\"slot_Y\":{\"selected_class_id\":35,\"trait_ranks\":[99,99,99]}}}";
        var sanitized = ClassesPolicy.DeserializeStore(tampered, out bool tamperedErr);
        Assert(!tamperedErr && sanitized.Profiles["slot_X"].SelectedClassId == 0 &&
               sanitized.Profiles["slot_X"].TraitRanks.SequenceEqual(new[] { 0, 0, 0 }),
            "counter-example: unknown class ID in JSON resets cleanly to 0");
        Assert(sanitized.Profiles["slot_Y"].TraitRanks.SequenceEqual(new[] { 4, 3, 3 }) &&
               ClassesPolicy.SpentPoints(sanitized.Profiles["slot_Y"].TraitRanks) == 10,
            "counter-example: oversized ranks in JSON clamp to 4/3/3 (10 total)");
    }

    private static void TestHotkeyEdgeDetectionAndFocusGate()
    {
        var key = new ComboKeyState();

        // Unfocused window never triggers.
        Assert(!key.Update(windowFocused: false, ctrlDown: true, triggerKeyDown: true, altDown: false, shiftDown: false),
            "counter-example: Ctrl+F6 ignored when game window is unfocused");
        // Plain F6 without Ctrl never triggers.
        Assert(!key.Update(windowFocused: true, ctrlDown: false, triggerKeyDown: true, altDown: false, shiftDown: false),
            "counter-example: plain F6 without Ctrl does not trigger");
        // Ctrl+Shift+F6 or Ctrl+Alt+F6 never triggers.
        Assert(!key.Update(windowFocused: true, ctrlDown: true, triggerKeyDown: true, altDown: false, shiftDown: true),
            "counter-example: Ctrl+Shift+F6 does not trigger");
        Assert(!key.Update(windowFocused: true, ctrlDown: true, triggerKeyDown: true, altDown: true, shiftDown: false),
            "counter-example: Ctrl+Alt+F6 does not trigger");

        // Rising edge when focused + Ctrl + F6 fires exactly once.
        Assert(key.Update(windowFocused: true, ctrlDown: true, triggerKeyDown: true, altDown: false, shiftDown: false),
            "focused Ctrl+F6 fires on rising edge");
        Assert(!key.Update(windowFocused: true, ctrlDown: true, triggerKeyDown: true, altDown: false, shiftDown: false),
            "counter-example: held Ctrl+F6 does not repeat-fire");

        // Release and press again fires once more.
        Assert(!key.Update(windowFocused: true, ctrlDown: true, triggerKeyDown: false, altDown: false, shiftDown: false),
            "releasing F6 resets latch");
        Assert(key.Update(windowFocused: true, ctrlDown: true, triggerKeyDown: true, altDown: false, shiftDown: false),
            "second press of Ctrl+F6 fires again");

        // Focus loss resets latch cleanly.
        Assert(!key.Update(windowFocused: false, ctrlDown: true, triggerKeyDown: true, altDown: false, shiftDown: false),
            "focus loss suppresses and resets latch");
    }

    private static void TestBuildGateAndOfflineLock()
    {
        Assert(PublicBuildGate.TryParseSteamBuildId("\"AppState\" { \"buildid\" \"22928553\" }", out string bid) && bid == "22928553",
            "build gate parses public buildid 22928553");
        Assert(PublicBuildGate.IsSupportedBuild("22928553", PublicBuildGate.ExpectedGameAssemblySize, PublicBuildGate.ExpectedGlobalMetadataSize),
            "build gate accepts matching public 22928553 build and file sizes");
        Assert(!PublicBuildGate.IsSupportedBuild("99999999", PublicBuildGate.ExpectedGameAssemblySize, PublicBuildGate.ExpectedGlobalMetadataSize),
            "counter-example: build gate rejects wrong buildid");
        Assert(!PublicBuildGate.IsSupportedBuild("22928553", 12345L, PublicBuildGate.ExpectedGlobalMetadataSize),
            "counter-example: build gate rejects mismatched GameAssembly size");

        Assert(ClassesPolicy.ShouldApplySimulation(true), "offline lock allows offline single-player sessions");
        Assert(!ClassesPolicy.ShouldApplySimulation(false), "counter-example: offline lock blocks online co-op sessions");
        Assert(!ClassesPolicy.ShouldApplySimulation(null), "counter-example: offline lock blocks undecided sessions");
    }

    private static void TestAnonymousProfileKey()
    {
        string k1 = ClassesPolicy.ComputeProfileKey("TestHeroA");
        string k2 = ClassesPolicy.ComputeProfileKey("testheroa");
        string k3 = ClassesPolicy.ComputeProfileKey("TestHeroB");
        Assert(k1 == k2 && k1.StartsWith("slot_", StringComparison.Ordinal) && !k1.Contains("TestHero", StringComparison.OrdinalIgnoreCase),
            "profile key is deterministic, case-insensitive, and strips raw character name");
        Assert(k1 != k3, "distinct characters map to distinct profile slots");
        Assert(ClassesPolicy.ComputeProfileKey("  ") == ClassesPolicy.DefaultProfileKey,
            "blank character name falls back cleanly to default slot");
    }
}
