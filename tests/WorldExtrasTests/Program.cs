using System;
using System.Collections.Generic;
using System.Linq;
using WorldExtras;

namespace WorldExtrasTests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool condition, string name)
        {
            if (condition)
            {
                _passed++;
            }
            else
            {
                _failed++;
                Console.Error.WriteLine("FAIL: " + name);
            }
        }

        private static int Main()
        {
            TestDefaultTierPlanValid();
            TestBitmaskValidationAndNegativeCases();
            TestTierPlanNegativeCases();
            TestBuildTargetTiersIdempotencyAndPreservation();
            TestBuildTargetExpPerLevelIdempotencyAndExtension();
            TestAdvanceLevelAndExp();
            TestMinimumLevelSyncForExistingSaves();
            TestCompendiumActivationGuard();
            Check(WorldExtrasPolicy.ShouldCopyRuneView(true, false), "Missing UtilityRune view gets a Rune template");
            Check(!WorldExtrasPolicy.ShouldCopyRuneView(true, true), "Existing UtilityRune view is never replaced");
            Check(!WorldExtrasPolicy.ShouldCopyRuneView(false, false), "Missing Rune template does not create an empty view");
            Check(WorldExtrasPolicy.CanWrite(true, true), "Verified offline is eligible");
            Check(!WorldExtrasPolicy.CanWrite(true, null), "Unknown game never authorizes a write");
            Check(!WorldExtrasPolicy.CanWrite(true, false), "Online never authorizes a write");
            Check(!WorldExtrasPolicy.CanWrite(false, true), "Predicted offline frame cannot write");
            Check(WorldExtrasPolicy.ShouldInspectItems(3, true), "Inspect Items even if already active");
            Check(!WorldExtrasPolicy.ShouldInspectItems(2, true) && !WorldExtrasPolicy.ShouldInspectItems(3, false), "No foreign view or absent controller");
            var budget = new FailureBudget();
            var lines = new List<string>();
            var error = new InvalidOperationException("injected");
            for (int i = 0; i < 7; i++) budget.Fail(lines.Add, "test", error);
            budget.Success();
            budget.Fail(lines.Add, "test", error);
            Check(!budget.Disabled && lines.Count == 1, "Success breaks streak without resetting diagnostic quota");
            for (int i = 0; i < 1800; i++) budget.Fail(lines.Add, "test", error);
            Check(budget.Disabled && lines.Count == 2 && lines[1].Contains("DISABLED failures=15 suppressed=14"), "Only consecutive faults trip, with exact summary");
            budget.Success();
            Check(budget.Disabled && !new FailureBudget().Disabled, "Disabled site latches until session replacement");
            TestHookContractsAndVersion();

            Console.WriteLine($"WorldExtrasTests: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestDefaultTierPlanValid()
        {
            string err = WorldExtrasPolicy.ValidateTierPlan(
                WorldExtrasPolicy.DefaultTiers,
                WorldExtrasPolicy.DefaultExpPerLevelRaw);
            Check(err == null, "Default tier plan validates cleanly: " + (err ?? "ok"));
            Check(WorldExtrasPolicy.DefaultTiers.Length == 4, "DefaultTiers covers Tiers 1-4");
            Check(
                WorldExtrasPolicy.DefaultTiers[0].AvailableAtWhisperLevel == 1 &&
                WorldExtrasPolicy.DefaultTiers[0].Features.SequenceEqual(new[] { WorldExtrasPolicy.FeatureFastTravelPoint }),
                "Tier 1 preserves vanilla FastTravelPoint(2)");

            int unionMask = 0;
            int totalCount = 0;
            foreach (WhisperTierSpec tier in WorldExtrasPolicy.DefaultTiers)
            {
                foreach (int flag in tier.Features)
                {
                    unionMask |= flag;
                    totalCount++;
                }
            }
            Check(unionMask == WorldExtrasPolicy.AllValidFeaturesMask, "DefaultTiers union covers all 6 WhisperFeatureUpgrades bits");
            Check(totalCount == 6, "DefaultTiers contains exactly 6 unique feature entries");
            Check(WorldExtrasPolicy.DefaultExpPerLevelRaw.Length == 6, "DefaultExpPerLevelRaw covers all 6 unlockable levels");
            Check(WorldExtrasPolicy.DefaultExpPerLevelRaw[0] == 32L * WorldExtrasPolicy.FpOne, "L1 XP preserves vanilla 32");
        }

        private static void TestBitmaskValidationAndNegativeCases()
        {
            foreach (int flag in new[] { 1, 2, 4, 8, 16, 32 })
            {
                Check(WorldExtrasPolicy.IsSingleValidFeatureBit(flag), "Single valid bit accepted: " + flag);
                Check(WorldExtrasPolicy.IsValidFeatureMask(flag), "Valid mask accepted: " + flag);
            }
            Check(WorldExtrasPolicy.IsValidFeatureMask(63), "Full mask 63 accepted");
            Check(!WorldExtrasPolicy.IsSingleValidFeatureBit(3), "Combined mask 3 rejected as single bit");
            Check(!WorldExtrasPolicy.IsSingleValidFeatureBit(0), "Zero rejected as single bit");
            Check(!WorldExtrasPolicy.IsSingleValidFeatureBit(-1), "Negative rejected as single bit");
            Check(!WorldExtrasPolicy.IsSingleValidFeatureBit(64), "Unknown bit 64 rejected as single bit");
            Check(!WorldExtrasPolicy.IsValidFeatureMask(0), "Zero mask rejected");
            Check(!WorldExtrasPolicy.IsValidFeatureMask(64), "Out-of-range mask 64 rejected");
            Check(!WorldExtrasPolicy.IsValidFeatureMask(65), "Mixed unknown bit mask 65 rejected");
            Check(WorldExtrasPolicy.CountValidFeatureBits(0) == 0, "Bit count of 0 is 0");
            Check(WorldExtrasPolicy.CountValidFeatureBits(2 | 1 | 16) == 3, "Bit count of 3 flags is 3");
            Check(WorldExtrasPolicy.CountValidFeatureBits(63 | 128) == 6, "Unknown bits ignored in CountValidFeatureBits");
            Check(WorldExtrasPolicy.FormatFeatureMask(0) == "None", "FormatFeatureMask(0) == None");
            Check(WorldExtrasPolicy.FormatFeatureMask(1 | 2).Contains("Heal(1)") && WorldExtrasPolicy.FormatFeatureMask(1 | 2).Contains("FastTravelPoint(2)"), "FormatFeatureMask names known bits");
        }

        private static void TestTierPlanNegativeCases()
        {
            // Null / empty tiers or XP
            Check(WorldExtrasPolicy.ValidateTierPlan(null, WorldExtrasPolicy.DefaultExpPerLevelRaw) != null, "Null tiers rejected");
            Check(WorldExtrasPolicy.ValidateTierPlan(Array.Empty<WhisperTierSpec>(), WorldExtrasPolicy.DefaultExpPerLevelRaw) != null, "Empty tiers rejected");
            Check(WorldExtrasPolicy.ValidateTierPlan(WorldExtrasPolicy.DefaultTiers, Array.Empty<long>()) != null, "Empty exp array rejected");

            // Empty tier features (e.g. vanilla unpatched L2=[])
            var withEmptyTier = new[]
            {
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureFastTravelPoint),
                new WhisperTierSpec(2),
            };
            Check(WorldExtrasPolicy.ValidateTierPlan(withEmptyTier, WorldExtrasPolicy.DefaultExpPerLevelRaw) != null, "Empty tier feature array rejected");

            // Duplicate feature across tiers
            var duplicateFlag = new[]
            {
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureFastTravelPoint),
                new WhisperTierSpec(2, WorldExtrasPolicy.FeatureHeal, WorldExtrasPolicy.FeatureFastTravelPoint),
            };
            Check(WorldExtrasPolicy.ValidateTierPlan(duplicateFlag, WorldExtrasPolicy.DefaultExpPerLevelRaw) != null, "Duplicate flag across tiers rejected");

            // Non-ascending levels
            var nonAscending = new[]
            {
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureFastTravelPoint),
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureHeal),
            };
            Check(WorldExtrasPolicy.ValidateTierPlan(nonAscending, WorldExtrasPolicy.DefaultExpPerLevelRaw) != null, "Duplicate level rejected");

            // Tier 1 missing vanilla FastTravelPoint
            var missingVanillaT1 = new[]
            {
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureHeal),
                new WhisperTierSpec(2, WorldExtrasPolicy.FeatureFastTravelPoint),
            };
            Check(WorldExtrasPolicy.ValidateTierPlan(missingVanillaT1, WorldExtrasPolicy.DefaultExpPerLevelRaw) != null, "Tier 1 missing FastTravelPoint rejected");

            // Unknown feature bit
            var unknownBit = new[]
            {
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureFastTravelPoint),
                new WhisperTierSpec(2, 64),
            };
            Check(WorldExtrasPolicy.ValidateTierPlan(unknownBit, WorldExtrasPolicy.DefaultExpPerLevelRaw) != null, "Unknown bit 64 in tier rejected");

            // ItemValueExpPerLevel shorter than total features (vanilla length 1 bug!)
            Check(
                WorldExtrasPolicy.ValidateTierPlan(WorldExtrasPolicy.DefaultTiers, new[] { 32L * WorldExtrasPolicy.FpOne }) != null,
                "Short exp array length 1 rejected");

            // ItemValueExpPerLevel length 4 for 6 features (would softlock L5/L6)
            Check(
                WorldExtrasPolicy.ValidateTierPlan(
                    WorldExtrasPolicy.DefaultTiers,
                    new[] { 32L * WorldExtrasPolicy.FpOne, 64L * WorldExtrasPolicy.FpOne, 96L * WorldExtrasPolicy.FpOne, 128L * WorldExtrasPolicy.FpOne }) != null,
                "Exp array shorter than total features (4 < 6) rejected");

            // Zero or negative XP threshold
            var badExp = (long[])WorldExtrasPolicy.DefaultExpPerLevelRaw.Clone();
            badExp[2] = 0;
            Check(WorldExtrasPolicy.ValidateTierPlan(WorldExtrasPolicy.DefaultTiers, badExp) != null, "Zero XP threshold rejected");
        }

        private static void TestBuildTargetTiersIdempotencyAndPreservation()
        {
            // Vanilla shipped state: L1=[2], L2=[], L3=[], L4=[]
            var vanilla = new[]
            {
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureFastTravelPoint),
                new WhisperTierSpec(2),
                new WhisperTierSpec(3),
                new WhisperTierSpec(4),
            };

            WhisperTierSpec[] first = WorldExtrasPolicy.BuildTargetTiers(vanilla);
            WhisperTierSpec[] second = WorldExtrasPolicy.BuildTargetTiers(first);

            Check(WorldExtrasPolicy.ValidateTierPlan(first, WorldExtrasPolicy.DefaultExpPerLevelRaw) == null, "BuildTargetTiers(vanilla) is valid");
            Check(first.Length == second.Length, "BuildTargetTiers is idempotent (same length)");
            for (int i = 0; i < first.Length; i++)
            {
                Check(
                    first[i].AvailableAtWhisperLevel == second[i].AvailableAtWhisperLevel &&
                    first[i].Features.SequenceEqual(second[i].Features),
                    $"BuildTargetTiers idempotent at tier index {i}");
            }

            // Null input still produces complete valid default plan
            WhisperTierSpec[] fromNull = WorldExtrasPolicy.BuildTargetTiers(null);
            Check(WorldExtrasPolicy.ValidateTierPlan(fromNull, WorldExtrasPolicy.DefaultExpPerLevelRaw) == null, "BuildTargetTiers(null) produces valid plan");

            // Existing custom tier placement is preserved without duplicating features
            var custom = new[]
            {
                new WhisperTierSpec(1, WorldExtrasPolicy.FeatureFastTravelPoint),
                new WhisperTierSpec(2, WorldExtrasPolicy.FeatureRepairGear),
                new WhisperTierSpec(3),
                new WhisperTierSpec(4),
            };
            WhisperTierSpec[] merged = WorldExtrasPolicy.BuildTargetTiers(custom);
            Check(WorldExtrasPolicy.ValidateTierPlan(merged, WorldExtrasPolicy.DefaultExpPerLevelRaw) == null, "Merged custom tiers valid with zero duplicates");
            Check(merged[1].Features.Contains(WorldExtrasPolicy.FeatureRepairGear), "Custom Tier 2 placement preserved");
            Check(!merged[2].Features.Contains(WorldExtrasPolicy.FeatureRepairGear), "RepairGear not duplicated into Tier 3");
        }

        private static void TestBuildTargetExpPerLevelIdempotencyAndExtension()
        {
            long[] vanillaExp = { 32L * WorldExtrasPolicy.FpOne };
            long[] first = WorldExtrasPolicy.BuildTargetExpPerLevel(vanillaExp, 6);
            long[] second = WorldExtrasPolicy.BuildTargetExpPerLevel(first, 6);

            Check(first.Length == 6, "Vanilla length-1 exp extended to 6");
            Check(first[0] == 32L * WorldExtrasPolicy.FpOne, "Vanilla L1 exp preserved");
            Check(first.SequenceEqual(second), "BuildTargetExpPerLevel is idempotent");

            // Custom L1 value preserved
            long[] customExp = { 40L * WorldExtrasPolicy.FpOne };
            long[] extendedCustom = WorldExtrasPolicy.BuildTargetExpPerLevel(customExp, 6);
            Check(extendedCustom[0] == 40L * WorldExtrasPolicy.FpOne, "Custom positive L1 exp preserved");
            Check(extendedCustom[1] == 64L * WorldExtrasPolicy.FpOne, "Missing L2 filled from defaults");

            // Zero/negative entry replaced safely
            long[] corruptExp = { 0L, -10L };
            long[] repaired = WorldExtrasPolicy.BuildTargetExpPerLevel(corruptExp, 6);
            Check(repaired.All(v => v > 0), "Non-positive entries repaired to positive thresholds");
        }

        private static void TestAdvanceLevelAndExp()
        {
            long[] exp = WorldExtrasPolicy.DefaultExpPerLevelRaw;
            long fp = WorldExtrasPolicy.FpOne;

            // Partial XP: stays at L0
            LevelExpState s1 = WorldExtrasPolicy.AdvanceLevelAndExp(0, 0, 20 * fp, exp);
            Check(s1.Level == 0 && s1.ExpRaw == 20 * fp, "Partial XP accumulates without leveling");

            // Exact threshold: L0 -> L1 with 0 remainder
            LevelExpState s2 = WorldExtrasPolicy.AdvanceLevelAndExp(0, 20 * fp, 12 * fp, exp);
            Check(s2.Level == 1 && s2.ExpRaw == 0, "Exact threshold advances L0->L1");

            // Overflow carry: L0 + 50 -> L1 with 18 remainder
            LevelExpState s3 = WorldExtrasPolicy.AdvanceLevelAndExp(0, 0, 50 * fp, exp);
            Check(s3.Level == 1 && s3.ExpRaw == 18 * fp, "Overflow XP carries into next level");

            // Multi-level jump: L0 + (32 + 64 + 10) -> L2 with 10 remainder
            LevelExpState s4 = WorldExtrasPolicy.AdvanceLevelAndExp(0, 0, 106 * fp, exp);
            Check(s4.Level == 2 && s4.ExpRaw == 10 * fp, "Multi-level jump advances L0->L2");

            // Cap clamping: huge XP clamps cleanly to Level=6, Exp=0
            LevelExpState s5 = WorldExtrasPolicy.AdvanceLevelAndExp(0, 0, 10000 * fp, exp);
            Check(s5.Level == 6 && s5.ExpRaw == 0, "Excess XP clamps to max level 6 with 0 exp");

            // Already at max level stays clamped
            LevelExpState s6 = WorldExtrasPolicy.AdvanceLevelAndExp(6, 5 * fp, 50 * fp, exp);
            Check(s6.Level == 6 && s6.ExpRaw == 0, "Already-max level stays at max with 0 exp");

            // Zero/negative added XP is no-op
            LevelExpState s7 = WorldExtrasPolicy.AdvanceLevelAndExp(2, 10 * fp, -5 * fp, exp);
            Check(s7.Level == 2 && s7.ExpRaw == 10 * fp, "Negative added XP does not corrupt state");

            // Empty exp table is safe no-op
            LevelExpState s8 = WorldExtrasPolicy.AdvanceLevelAndExp(1, 5 * fp, 100 * fp, Array.Empty<long>());
            Check(s8.Level == 1 && s8.ExpRaw == 5 * fp, "Empty exp table does not throw");
        }

        private static void TestMinimumLevelSyncForExistingSaves()
        {
            Check(
                WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures(0, false, 6) == 0,
                "Fresh non-primary whisper stays level 0");
            Check(
                WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures(WorldExtrasPolicy.FeatureFastTravelPoint, false, 6) == 1,
                "Vanilla L1 upgraded save syncs to level 1");
            Check(
                WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures(0, true, 6) == 1,
                "Primary whisper with implicit FastTravelPoint syncs to level 1");
            Check(
                WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures(
                    WorldExtrasPolicy.FeatureFastTravelPoint | WorldExtrasPolicy.FeatureHeal | WorldExtrasPolicy.FeatureRepairGear,
                    false,
                    6) == 3,
                "3 unlocked features sync to level 3");
            Check(
                WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures(WorldExtrasPolicy.AllValidFeaturesMask, true, 6) == 6,
                "All 6 features with primary flag does not double-count FastTravelPoint");
            Check(
                WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures(WorldExtrasPolicy.AllValidFeaturesMask, false, 4) == 4,
                "Result clamps to maxLevel");
        }

        private static void TestCompendiumActivationGuard()
        {
            Check(
                WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryItems, true, false),
                "Inactive Items(3) with non-null controller MUST activate");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryItems, true, true),
                "Already-active Items(3) does not need reactivation");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryItems, false, false),
                "Items(3) with NULL controller MUST NOT activate");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryCharacters, false, false),
                "Characters(1) with null controller MUST NOT activate");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryCharacters, true, false),
                "Characters(1) MUST NOT activate even if controller non-null");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryBestiary, false, false),
                "Bestiary(2) with null controller MUST NOT activate");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryBestiary, true, false),
                "Bestiary(2) MUST NOT activate");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryTutorials, true, false),
                "Tutorials(0) untouched");
            Check(
                !WorldExtrasPolicy.ShouldActivateCompendiumButton(WorldExtrasPolicy.CompendiumCategoryArchives, true, false),
                "Archives(4) untouched");
        }

        private static void TestHookContractsAndVersion()
        {
            Check(WorldExtrasPolicy.Version == "0.1.0-combo.20261203-1", "Round 2 version is 0.1.0-combo.20261203-1");
            Check(WorldExtrasPolicy.ExpectedSteamBuildId == "22928553", "Targets public build 22928553");
            Check(WorldExtrasPolicy.Hooks.Length == 8, "Exactly 8 declared Harmony hook contracts");
            var unique = new HashSet<string>(
                WorldExtrasPolicy.Hooks.Select(h => $"{h.Type}.{h.Method}({string.Join(",", h.Args)})"));
            Check(unique.Count == WorldExtrasPolicy.Hooks.Length, "All declared hooks have unique signatures");
        }
    }
}
