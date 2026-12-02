using System;
using System.Collections.Generic;
using System.Linq;

namespace WorldExtras
{
    public sealed class WhisperTierSpec
    {
        public int AvailableAtWhisperLevel { get; }
        public int[] Features { get; }

        public WhisperTierSpec(int availableAtWhisperLevel, params int[] features)
        {
            AvailableAtWhisperLevel = availableAtWhisperLevel;
            Features = features ?? Array.Empty<int>();
        }
    }

    public sealed class HookSpec
    {
        public string Type { get; }
        public string Method { get; }
        public string Return { get; }
        public string[] Args { get; }
        public bool Static { get; }

        public HookSpec(string type, string method, string ret, bool isStatic, params string[] args)
        {
            Type = type;
            Method = method;
            Return = ret;
            Static = isStatic;
            Args = args ?? Array.Empty<string>();
        }
    }

    // Per hook and per session. Never let a failing diagnostic change the hook result.
    internal sealed class FailureBudget
    {
        private int streak, failures, suppressed;
        private long nextSummary;
        public bool Disabled => System.Threading.Volatile.Read(ref streak) >= 8;
        public void Success() { lock (this) if (!Disabled) streak = 0; }
        public void Fail(Action<string> log, string site, Exception error)
        {
            lock (this)
            {
                if (Disabled) return;
                ++streak;
                ++failures;
                try
                {
                    if (failures == 1) log?.Invoke(site + " ERROR " + error);
                    else ++suppressed;
                    if (Disabled || (failures > 1 && Environment.TickCount64 >= nextSummary))
                    {
                        log?.Invoke(site + (Disabled ? " DISABLED" : " ERROR") + " failures=" + failures + " suppressed=" + suppressed);
                        suppressed = 0;
                    }
                }
                catch { /* The diagnostic sink is not part of the transaction. */ }
                if (failures == 1 || suppressed == 0) nextSummary = Environment.TickCount64 + 15000;
            }
        }
    }

    public readonly struct LevelExpState
    {
        public int Level { get; }
        public long ExpRaw { get; }

        public LevelExpState(int level, long expRaw)
        {
            Level = level;
            ExpRaw = expRaw;
        }
    }

    /// <summary>
    /// Pure managed policy shared by NRFWWorldExtras, WorldExtrasTests, and WorldExtrasHookAudit.
    /// Zero Unity or Il2CppInterop dependencies.
    /// </summary>
    public static class WorldExtrasPolicy
    {
        public const string Version = "0.1.0-combo.20261203-1";

        public static bool CanWrite(bool verified, bool? offline) => verified && offline == true;
        public static bool ShouldInspectItems(int category, bool controller) => category == CompendiumCategoryItems && controller;
        public const string ExpectedSteamBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;

        // Quantum FP raw scale (16 fractional bits: 1.0 == 65536).
        public const long FpOne = 1L << 16;

        // Il2CppQuantum.WhisperFeatureUpgrades enum values (public build 22928553).
        public const int FeatureHeal = 1;
        public const int FeatureFastTravelPoint = 2;
        public const int FeatureFocusHeal = 4;
        public const int FeatureStaminaBuff = 8;
        public const int FeatureRepairGear = 16;
        public const int FeatureDamageBuff = 32;
        public const int AllValidFeaturesMask =
            FeatureHeal | FeatureFastTravelPoint | FeatureFocusHeal |
            FeatureStaminaBuff | FeatureRepairGear | FeatureDamageBuff;

        // Il2CppMoon.Forsaken.CompendiumCategory enum values (public build 22928553).
        public const int CompendiumCategoryTutorials = 0;
        public const int CompendiumCategoryCharacters = 1;
        public const int CompendiumCategoryBestiary = 2;
        public const int CompendiumCategoryItems = 3;

        public static bool ShouldCopyRuneView(bool hasRune, bool hasUtilityRune) => hasRune && !hasUtilityRune;
        public const int CompendiumCategoryArchives = 4;

        // Default Tier 1-4 restoration plan: preserves vanilla Tier 1 [FastTravelPoint(2)]
        // and distributes the remaining 5 shipped WhisperFeatureUpgrades across Tiers 2-4.
        public static readonly WhisperTierSpec[] DefaultTiers =
        {
            new WhisperTierSpec(1, FeatureFastTravelPoint),
            new WhisperTierSpec(2, FeatureHeal, FeatureFocusHeal),
            new WhisperTierSpec(3, FeatureRepairGear, FeatureStaminaBuff),
            new WhisperTierSpec(4, FeatureDamageBuff),
        };

        // 6 XP thresholds matching all 6 unlockable features so CheckMaxUpgradeCompletion,
        // CanAddMorePrimingItems, GetTotalMissingXp, WhisperLevelSimulator, and
        // WhisperUpgradeScreenEffectLine.UpdateUI all stay in bounds and finish cleanly
        // when every feature has been unlocked. Tier 1 preserves vanilla 32 XP.
        public static readonly long[] DefaultExpPerLevelRaw =
        {
            32L * FpOne,
            64L * FpOne,
            96L * FpOne,
            128L * FpOne,
            160L * FpOne,
            192L * FpOne,
        };

        // Exact Harmony hook targets verified by WorldExtrasHookAudit against vendor/generated.
        public static readonly HookSpec[] Hooks =
        {
            new HookSpec("Il2CppQuantum.MoonQuantumGame", "OnGameStart", "Void", false, "Il2CppPhoton.Deterministic.DeterministicFrame"),
            new HookSpec("Il2CppQuantum.InitializeContentSystem", "OnInit", "Void", false, "Il2CppQuantum.Frame"),
            new HookSpec("Il2CppQuantum.MoonQuantumGame", "OnDestroy", "Void", false),
            new HookSpec(
                "Il2CppQuantum.CerimWhisperData",
                "LoadPersistentData",
                "Void",
                false,
                "Il2CppQuantum.Frame",
                "Il2CppQuantum.IContentIntegrationContext",
                "Il2CppQuantum.EntityRef",
                "Il2CppQuantum.BaseEcsPersistentData"),
            new HookSpec(
                "Il2CppQuantum.CerimWhisperAPI",
                "AddContributedItem",
                "Void",
                true,
                "Il2CppQuantum.Frame",
                "Il2CppQuantum.EntityRef",
                "Il2CppQuantum.CerimWhisperInstanceData*",
                "Il2CppQuantum.WhisperUpgradeContributedItem"),
            new HookSpec(
                "Il2CppMoon.Forsaken.WhisperUpgradeScreen",
                "OnEnable",
                "Void",
                false),
            new HookSpec(
                "Il2CppMoon.Forsaken.CompendiumCategoriesContainer",
                "Initialize",
                "Void",
                false,
                "Il2CppMoon.Forsaken.PlayerUIContext"),
            new HookSpec(
                "Il2CppMoon.Forsaken.CompendiumScreen",
                "Show",
                "Void",
                false),
        };

        public static bool IsSingleValidFeatureBit(int feature)
        {
            return feature > 0 && (feature & (feature - 1)) == 0 && (feature & ~AllValidFeaturesMask) == 0;
        }

        public static bool IsValidFeatureMask(int mask)
        {
            return mask > 0 && (mask & ~AllValidFeaturesMask) == 0;
        }

        public static int CountValidFeatureBits(int mask)
        {
            int clean = mask & AllValidFeaturesMask;
            int count = 0;
            while (clean != 0)
            {
                clean &= clean - 1;
                count++;
            }
            return count;
        }

        public static string FormatFeatureMask(int mask)
        {
            if (mask == 0) return "None";
            var names = new List<string>(6);
            if ((mask & FeatureHeal) != 0) names.Add("Heal(1)");
            if ((mask & FeatureFastTravelPoint) != 0) names.Add("FastTravelPoint(2)");
            if ((mask & FeatureFocusHeal) != 0) names.Add("FocusHeal(4)");
            if ((mask & FeatureStaminaBuff) != 0) names.Add("StaminaBuff(8)");
            if ((mask & FeatureRepairGear) != 0) names.Add("RepairGear(16)");
            if ((mask & FeatureDamageBuff) != 0) names.Add("DamageBuff(32)");
            int unknown = mask & ~AllValidFeaturesMask;
            if (unknown != 0) names.Add("Unknown(" + unknown + ")");
            return string.Join("|", names);
        }

        /// <summary>
        /// Validates a complete Whisper Tier + XP progression plan. Returns null if valid, or a diagnostic error string.
        /// </summary>
        public static string ValidateTierPlan(IReadOnlyList<WhisperTierSpec> tiers, IReadOnlyList<long> expPerLevelRaw)
        {
            if (tiers == null || tiers.Count == 0) return "FeatureTiers must not be null or empty.";
            if (expPerLevelRaw == null || expPerLevelRaw.Count == 0) return "ItemValueExpPerLevel must not be null or empty.";

            int prevLevel = 0;
            int maxLevel = 0;
            int seenMask = 0;
            int totalFeatures = 0;
            bool tier1HasFastTravel = false;

            for (int i = 0; i < tiers.Count; i++)
            {
                WhisperTierSpec tier = tiers[i];
                if (tier == null) return $"Tier[{i}] is null.";
                if (tier.AvailableAtWhisperLevel <= prevLevel)
                    return $"Tier[{i}] level {tier.AvailableAtWhisperLevel} is not strictly ascending (previous={prevLevel}).";
                prevLevel = tier.AvailableAtWhisperLevel;
                if (tier.AvailableAtWhisperLevel > maxLevel) maxLevel = tier.AvailableAtWhisperLevel;

                if (tier.Features == null || tier.Features.Length == 0)
                    return $"Tier {tier.AvailableAtWhisperLevel} has no features.";

                for (int j = 0; j < tier.Features.Length; j++)
                {
                    int flag = tier.Features[j];
                    if (!IsSingleValidFeatureBit(flag))
                        return $"Tier {tier.AvailableAtWhisperLevel} contains invalid feature value {flag}.";
                    if ((seenMask & flag) != 0)
                        return $"Feature {flag} appears more than once across FeatureTiers.";
                    seenMask |= flag;
                    totalFeatures++;
                    if (tier.AvailableAtWhisperLevel == 1 && flag == FeatureFastTravelPoint)
                        tier1HasFastTravel = true;
                }
            }

            if (!tier1HasFastTravel)
                return "Tier 1 must preserve vanilla FastTravelPoint(2).";

            if (expPerLevelRaw.Count < maxLevel)
                return $"ItemValueExpPerLevel length {expPerLevelRaw.Count} is shorter than max tier level {maxLevel}.";

            if (expPerLevelRaw.Count < totalFeatures)
                return $"ItemValueExpPerLevel length {expPerLevelRaw.Count} is shorter than total unlockable features {totalFeatures}.";

            for (int i = 0; i < expPerLevelRaw.Count; i++)
            {
                if (expPerLevelRaw[i] <= 0)
                    return $"ItemValueExpPerLevel[{i}] must be positive (got {expPerLevelRaw[i]}).";
            }

            return null;
        }

        /// <summary>
        /// Builds the target FeatureTiers idempotently: preserves any already-populated valid features
        /// in existing tiers (such as vanilla Tier 1 FastTravelPoint) and fills empty tiers 2-4 without duplicating flags.
        /// </summary>
        public static WhisperTierSpec[] BuildTargetTiers(IReadOnlyList<WhisperTierSpec> existingTiers)
        {
            var byLevel = new SortedDictionary<int, List<int>>();
            int assignedMask = 0;

            if (existingTiers != null)
            {
                for (int i = 0; i < existingTiers.Count; i++)
                {
                    WhisperTierSpec tier = existingTiers[i];
                    if (tier == null || tier.AvailableAtWhisperLevel <= 0) continue;
                    if (!byLevel.TryGetValue(tier.AvailableAtWhisperLevel, out List<int> list))
                    {
                        list = new List<int>();
                        byLevel[tier.AvailableAtWhisperLevel] = list;
                    }
                    if (tier.Features == null) continue;
                    for (int j = 0; j < tier.Features.Length; j++)
                    {
                        int flag = tier.Features[j];
                        if (IsSingleValidFeatureBit(flag) && (assignedMask & flag) == 0)
                        {
                            list.Add(flag);
                            assignedMask |= flag;
                        }
                    }
                }
            }

            for (int i = 0; i < DefaultTiers.Length; i++)
            {
                WhisperTierSpec spec = DefaultTiers[i];
                if (!byLevel.TryGetValue(spec.AvailableAtWhisperLevel, out List<int> list))
                {
                    list = new List<int>();
                    byLevel[spec.AvailableAtWhisperLevel] = list;
                }
                for (int j = 0; j < spec.Features.Length; j++)
                {
                    int flag = spec.Features[j];
                    if ((assignedMask & flag) == 0)
                    {
                        list.Add(flag);
                        assignedMask |= flag;
                    }
                }
            }

            var result = new List<WhisperTierSpec>(byLevel.Count);
            foreach (KeyValuePair<int, List<int>> kv in byLevel)
            {
                if (kv.Value.Count > 0)
                    result.Add(new WhisperTierSpec(kv.Key, kv.Value.ToArray()));
            }
            return result.ToArray();
        }

        /// <summary>
        /// Builds the target ItemValueExpPerLevel array idempotently: preserves existing positive entries
        /// (such as vanilla L1 = 32 FP) and fills remaining slots up to requiredLevels.
        /// </summary>
        public static long[] BuildTargetExpPerLevel(IReadOnlyList<long> existingExpRaw, int requiredLevels)
        {
            int targetLength = Math.Max(requiredLevels, DefaultExpPerLevelRaw.Length);
            if (existingExpRaw != null && existingExpRaw.Count > targetLength)
                targetLength = existingExpRaw.Count;

            var result = new long[targetLength];
            for (int i = 0; i < targetLength; i++)
            {
                if (existingExpRaw != null && i < existingExpRaw.Count && existingExpRaw[i] > 0)
                {
                    result[i] = existingExpRaw[i];
                }
                else if (i < DefaultExpPerLevelRaw.Length)
                {
                    result[i] = DefaultExpPerLevelRaw[i];
                }
                else
                {
                    long prev = i > 0 ? result[i - 1] : 32L * FpOne;
                    result[i] = prev + (32L * FpOne);
                }
            }
            return result;
        }

        /// <summary>
        /// Deterministic fixed-point XP and level advancement matching WhisperLevelSimulator.GetSimulatedLevel.
        /// Fixes vanilla CerimWhisperAPI.AddContributedItem failing to write back Level.
        /// </summary>
        public static LevelExpState AdvanceLevelAndExp(
            int currentLevel,
            long currentExpRaw,
            long addedExpRaw,
            IReadOnlyList<long> expPerLevelRaw)
        {
            int level = currentLevel < 0 ? 0 : currentLevel;
            long exp = currentExpRaw < 0 ? 0 : currentExpRaw;

            if (expPerLevelRaw == null || expPerLevelRaw.Count == 0)
                return new LevelExpState(level, exp);

            int maxLevel = expPerLevelRaw.Count;
            if (level >= maxLevel)
                return new LevelExpState(maxLevel, 0L);

            if (addedExpRaw <= 0)
                return new LevelExpState(level, exp);

            long sum;
            try { sum = checked(exp + addedExpRaw); }
            catch (OverflowException) { sum = long.MaxValue; }

            while (level < maxLevel)
            {
                long needed = expPerLevelRaw[level];
                if (needed <= 0) break;
                if (sum < needed) break;
                sum -= needed;
                level++;
            }

            if (level >= maxLevel)
                return new LevelExpState(maxLevel, 0L);

            return new LevelExpState(level, sum);
        }

        /// <summary>
        /// Computes the minimum consistent Whisper Level for an existing save whose UnlockedFeatures
        /// already has features unlocked (e.g., vanilla L1 saves where Level stayed 0 due to the engine bug).
        /// </summary>
        public static int ComputeMinimumLevelForUnlockedFeatures(int unlockedMask, bool isPrimaryWhisper, int maxLevel)
        {
            if (maxLevel <= 0) return 0;
            int effectiveMask = unlockedMask & AllValidFeaturesMask;
            if (isPrimaryWhisper) effectiveMask |= FeatureFastTravelPoint;
            int unlockedCount = CountValidFeatureBits(effectiveMask);
            return unlockedCount > maxLevel ? maxLevel : unlockedCount;
        }

        /// <summary>
        /// Strict guard for Item Compendium activation: ONLY activates CategoryButton Items (category=3)
        /// that has a non-null CollectionController and is currently inactive.
        /// Never activates Characters (1) or Bestiary (2) or any button with a null controller.
        /// </summary>
        public static bool ShouldActivateCompendiumButton(int category, bool hasController, bool alreadyActive)
        {
            return category == CompendiumCategoryItems && hasController && !alreadyActive;
        }
    }
}
