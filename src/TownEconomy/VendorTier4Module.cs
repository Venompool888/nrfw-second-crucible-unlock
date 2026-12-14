using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        // Module A: Restore Sacrament 10-vendor Level 4 upgrades and Level 4-6 restock tables with empty-shelf guards.
        private static void ApplyVendorTier4All(Frame f)
        {
            int upgradedDirectors = 0, patchedControllers = 0, repairedGenerators = 0, guardedEmptyShelves = 0, skipped = 0;

            foreach (var spec in TownEconomyPolicy.VendorTier4Specs)
            {
                try
                {
                    var director = FindAsset<VendorUpgradeActivityDirectorStrategyData>(f, spec.UpgradeDirectorGuid);
                    if (director == null)
                    {
                        ++skipped;
                        Write("vendor-t4 SKIP " + spec.Key + ": UpgradeDirector missing (" + spec.UpgradeDirectorGuid + ")");
                        continue;
                    }

                    if (PatchVendorUpgradeDirector(f, director, spec))
                        ++upgradedDirectors;

                    if (!spec.HasShopRestock) continue;

                    if (spec.InteractionControllerGuid != 0 && PatchVendorInteractionController(f, spec))
                        ++patchedControllers;

                    // Repair L4, L5, L6 restock generators & stock tables safely.
                    for (int i = 0; i < spec.HighTierRestockGeneratorGuids.Length; ++i)
                    {
                        int tier = 4 + i;
                        long genGuid = spec.HighTierRestockGeneratorGuids[i];
                        long tableGuid = i < spec.HighTierStockTableGuids.Length ? spec.HighTierStockTableGuids[i] : 0L;
                        long prevTableGuid = i == 0 ? spec.Level3StockTableGuid : spec.HighTierStockTableGuids[i - 1];

                        bool tableSafe = RepairHighTierStockTable(f, spec, tier, tableGuid, prevTableGuid, out bool wasEmptyFallback);
                        if (wasEmptyFallback) ++guardedEmptyShelves;

                        if (tableSafe && RepairHighTierRestockGenerator(f, spec.Key, tier, genGuid))
                            ++repairedGenerators;
                    }
                }
                catch (Exception e)
                {
                    LogError("vendor-t4:" + spec.Key, e);
                }
            }

            _tier4AppliedCount = upgradedDirectors;
            Write("vendor-t4 summary: directors=" + upgradedDirectors + "/" + TownEconomyPolicy.VendorTier4Specs.Length
                + " controllers=" + patchedControllers
                + " generators=" + repairedGenerators
                + " empty_shelves_guarded=" + guardedEmptyShelves
                + " skipped=" + skipped);
        }

        private static void EnsureVendorDirectorTier4(Frame f, VendorUpgradeActivityDirectorStrategyData director)
        {
            long guid = director.Guid.Value;
            foreach (var spec in TownEconomyPolicy.VendorTier4Specs)
            {
                if (spec.UpgradeDirectorGuid == guid)
                {
                    PatchVendorUpgradeDirector(f, director, spec);
                    return;
                }
            }
        }

        private static bool PatchVendorUpgradeDirector(Frame f, VendorUpgradeActivityDirectorStrategyData director, VendorTier4Spec spec)
        {
            var oldLevels = director.UpgradeLevels;
            if (oldLevels == null || oldLevels.Length < TownEconomyPolicy.ExpectedVanillaUpgradeLevels)
            {
                Write("vendor-t4 SKIP " + spec.Key + ": unexpected UpgradeLevels length=" + (oldLevels?.Length ?? -1));
                return false;
            }
            if (oldLevels.Length >= TownEconomyPolicy.TargetUpgradeLevels)
            {
                // Already expanded (idempotent across reloads): keep CachedActivityIdx populated for the active Frame.
                if (oldLevels[3]?.UpgradeActivity.Id.Value == spec.Level4ActivityGuid)
                {
                    if (f != null || TownEconomyPolicy.NeedsCachedActivityIdxRepair(oldLevels.Length, director.CachedActivityIdx?.Length))
                        RefreshCachedActivityIdx(f, spec.Key, director, oldLevels);
                    return false;
                }
            }

            var l3 = oldLevels[2];
            var tasks = new QuantumTasks
            {
                WorldEvents = new Il2CppStructArray<AssetRefWorldEventData>(1),
                WorldEventStates = new Il2CppStructArray<long>(1),
                WorldEventsReset = l3?.UpgradeTasks?.WorldEventsReset ?? new Il2CppStructArray<AssetRefWorldEventData>(0),
                WorldEventResetStates = l3?.UpgradeTasks?.WorldEventResetStates ?? new Il2CppStructArray<long>(0),
            };
            tasks.WorldEvents[0] = new AssetRefWorldEventData { Id = new AssetGuid { Value = spec.ProjectProgressEventGuid } };
            tasks.WorldEventStates[0] = TownEconomyPolicy.Level4WorldEventState;
            if (l3?.UpgradeTasks != null)
            {
                tasks.TimeOfDayPreset = l3.UpgradeTasks.TimeOfDayPreset;
                tasks.Baked = l3.UpgradeTasks.Baked;
            }

            var l4 = new VendorUpgradeActivityDirectorStrategyData.UpgradeLevel
            {
                UpgradeActivity = new AssetRefActivityData { Id = new AssetGuid { Value = spec.Level4ActivityGuid } },
                UpgradeTasks = tasks,
            };

            var next = new Il2CppReferenceArray<VendorUpgradeActivityDirectorStrategyData.UpgradeLevel>(TownEconomyPolicy.TargetUpgradeLevels);
            for (int i = 0; i < TownEconomyPolicy.ExpectedVanillaUpgradeLevels; ++i)
                next[i] = oldLevels[i];
            next[3] = l4;

            // Assign CachedActivityIdx before UpgradeLevels so VendorUpgradeActivityDirector.Update never observes a shorter/null cache.
            var cached = BuildCachedActivityIdxArray(f, next, director.CachedActivityIdx);
            director.CachedActivityIdx = cached;
            director.UpgradeLevels = next;
            Write("vendor-t4 " + spec.Key + ": UpgradeLevels 3 -> 4 (act=" + spec.Level4ActivityGuid
                + ", state=" + TownEconomyPolicy.Level4WorldEventState
                + ", cachedIdx=[" + FormatCachedIdx(cached) + "])");
            return true;
        }

        private static void RefreshCachedActivityIdx(
            Frame f,
            string vendorKey,
            VendorUpgradeActivityDirectorStrategyData director,
            Il2CppReferenceArray<VendorUpgradeActivityDirectorStrategyData.UpgradeLevel> levels)
        {
            var prev = director.CachedActivityIdx;
            var cached = BuildCachedActivityIdxArray(f, levels, prev);
            bool changed = prev == null || prev.Length != cached.Length;
            if (!changed)
            {
                for (int i = 0; i < cached.Length; ++i)
                {
                    if (prev[i] != cached[i]) { changed = true; break; }
                }
            }
            director.CachedActivityIdx = cached;
            if (changed)
                Write("vendor-t4 " + vendorKey + ": refreshed CachedActivityIdx=[" + FormatCachedIdx(cached) + "]");
        }

        private static Il2CppStructArray<int> BuildCachedActivityIdxArray(
            Frame f,
            Il2CppReferenceArray<VendorUpgradeActivityDirectorStrategyData.UpgradeLevel> levels,
            Il2CppStructArray<int> existingCache)
        {
            int count = levels?.Length ?? 0;
            // Only reuse prior CachedActivityIdx when Frame is unavailable; when f != null, misses must become -1 rather than retaining stale cross-session indices.
            int[] existing = null;
            if (f == null && existingCache != null && existingCache.Length > 0)
            {
                existing = new int[existingCache.Length];
                for (int i = 0; i < existingCache.Length; ++i) existing[i] = existingCache[i];
            }

            int[] indices = TownEconomyPolicy.BuildCachedActivityIndices(
                count,
                existing,
                i => TryResolveActivityIdx(f, levels[i]));

            var result = new Il2CppStructArray<int>(indices.Length);
            for (int i = 0; i < indices.Length; ++i) result[i] = indices[i];
            return result;
        }

        private static int TryResolveActivityIdx(Frame f, VendorUpgradeActivityDirectorStrategyData.UpgradeLevel level)
        {
            if (f == null || level == null || level.Pointer == IntPtr.Zero) return -1;
            try
            {
                var actRef = level.UpgradeActivity;
                if (actRef.Id.Value == 0) return -1;
                return ActivityAPI.GetActivityIdx(f, actRef);
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static string FormatCachedIdx(Il2CppStructArray<int> cached)
        {
            if (cached == null || cached.Length == 0) return string.Empty;
            var parts = new string[cached.Length];
            for (int i = 0; i < cached.Length; ++i) parts[i] = cached[i].ToString();
            return string.Join(",", parts);
        }

        // Danos's main VendorRestockSetup only lists L1-L3 (L4-L6 sit on an unattached option). Append L4-L6 safely if missing.
        private static bool PatchVendorInteractionController(Frame f, VendorTier4Spec spec)
        {
            var ctrl = FindAsset<NpcVendorInteractionControllerData>(f, spec.InteractionControllerGuid);
            var options = ctrl?.InteractionData?.Options;
            if (options == null || options.Length == 0) return false;

            for (int i = 0; i < options.Length; ++i)
            {
                var setup = options[i]?.VendorRestockActivitySetup;
                if (setup == null || setup.VendorUpgradeActivity.Id.Value != spec.UpgradeBaseActivityGuid) continue;

                var existing = setup.VendorRestockLevelActivities;
                if (existing == null || existing.Length >= 4) return false;

                var list = new List<long>(existing.Length + spec.HighTierRestockActivityGuids.Length);
                for (int k = 0; k < existing.Length; ++k) list.Add(existing[k].Id.Value);
                for (int k = 0; k < spec.HighTierRestockActivityGuids.Length; ++k)
                {
                    long g = spec.HighTierRestockActivityGuids[k];
                    if (g != 0 && !list.Contains(g)) list.Add(g);
                }

                var updated = new Il2CppStructArray<AssetRefActivityData>(list.Count);
                for (int k = 0; k < list.Count; ++k)
                    updated[k] = new AssetRefActivityData { Id = new AssetGuid { Value = list[k] } };
                setup.VendorRestockLevelActivities = updated;
                Write("vendor-t4 " + spec.Key + ": controller VendorRestockLevelActivities " + existing.Length + " -> " + updated.Length);
                return true;
            }
            return false;
        }

        // Strip empty Groups=[] loot sources so no vendor ever crashes on an empty shelf, and chain previous tier table cleanly.
        private static bool RepairHighTierStockTable(
            Frame f,
            VendorTier4Spec spec,
            int tier,
            long tableGuid,
            long previousTierTableGuid,
            out bool wasEmptyFallback)
        {
            wasEmptyFallback = false;
            var table = FindAsset<RewardVendorTableData>(f, tableGuid);
            if (table == null) return false;

            var inspected = new List<(long Guid, int GroupCount)>();
            var sources = table.AdditionalLoot?.Sources;
            if (sources != null)
            {
                for (int i = 0; i < sources.Length; ++i)
                {
                    long sg = sources[i].Id.Value;
                    var lootSrc = FindAsset<LootSourceData>(f, sg);
                    int groups = lootSrc?.Groups?.Length ?? 0;
                    inspected.Add((sg, groups));
                }
            }

            long[] validSources = TownEconomyPolicy.FilterNonEmptyLootSources(inspected);
            int directItems = table.Items?.Length ?? 0;
            var decision = TownEconomyPolicy.EvaluateRestockTableSafety(validSources.Length, directItems, previousTierTableGuid);

            // Rewrite AdditionalLoot.Sources whenever empty sources were present.
            if (sources != null && validSources.Length != sources.Length)
            {
                var cleaned = new Il2CppStructArray<AssetRefLootSourceData>(validSources.Length);
                for (int i = 0; i < validSources.Length; ++i)
                    cleaned[i] = new AssetRefLootSourceData { Id = new AssetGuid { Value = validSources[i] } };
                table.AdditionalLoot.Sources = cleaned;
            }

            if (decision == VendorRestockDecision.SkipEmptyShelf)
            {
                Write("vendor-t4 " + spec.Key + " L" + tier + " SKIP empty shelf (0 valid loot sources, no fallback table)");
                return false;
            }

            if (decision == VendorRestockDecision.FallbackToPreviousTier)
            {
                wasEmptyFallback = true;
                EnsureAdditionalTableLink(table, previousTierTableGuid);
                Write("vendor-t4 " + spec.Key + " L" + tier + " GUARDED empty Groups=[] loot source -> chained fallback table=" + previousTierTableGuid);
                return true;
            }

            if (spec.ChainFromL3 && previousTierTableGuid != 0)
                EnsureAdditionalTableLink(table, previousTierTableGuid);

            return true;
        }

        private static void EnsureAdditionalTableLink(RewardVendorTableData table, long previousTierTableGuid)
        {
            if (previousTierTableGuid == 0) return;
            var old = table.AdditionalTables;
            if (old != null)
            {
                for (int i = 0; i < old.Length; ++i)
                    if (old[i].Id.Value == previousTierTableGuid) return;
            }
            int oldLen = old?.Length ?? 0;
            var next = new Il2CppStructArray<AssetRefRewardVendorTableData>(oldLen + 1);
            for (int i = 0; i < oldLen; ++i) next[i] = old[i];
            next[oldLen] = new AssetRefRewardVendorTableData { Id = new AssetGuid { Value = previousTierTableGuid } };
            table.AdditionalTables = next;
        }

        // L4-L6 RestockGenerators shipped with RewardsAt=TurnIn(1) and only TargetRealmTier=TierN.
        // Align them to L1-L3 (RewardsAt=ExplicitRequest(2), LootTierLevels covering Realm Tier 1..N -> TierN).
        private static bool RepairHighTierRestockGenerator(Frame f, string vendorKey, int tier, long generatorGuid)
        {
            var gen = FindAsset<ActivityRewardDistributionDirectorStrategyData>(f, generatorGuid);
            if (gen == null) return false;

            gen.RewardsAt = (ActivityRewardDistributionDirectorStrategyData.RewardPhase)TownEconomyPolicy.ExplicitRequestRewardPhase;

            var mappings = TownEconomyPolicy.BuildLootTierMappings(tier);
            var existing = gen.LootTierLevels;
            WorldEventCondition templateCondition = existing != null && existing.Length > 0 ? existing[0]?.TierCondition : null;

            var rebuilt = new Il2CppReferenceArray<ActivityRewardDistributionDirectorStrategyData.LootTierLevelDefinition>(mappings.Length);
            for (int i = 0; i < mappings.Length; ++i)
            {
                var (realmTier, lootTier) = mappings[i];
                rebuilt[i] = new ActivityRewardDistributionDirectorStrategyData.LootTierLevelDefinition
                {
                    TargetRealmTier = (TierType)realmTier,
                    TierCondition = templateCondition ?? new WorldEventCondition(),
                    LootTier = (TierType)lootTier,
                };
            }
            gen.LootTierLevels = rebuilt;
            if (tier == 4)
                Write("vendor-t4 " + vendorKey + " L4 generator=" + generatorGuid + " RewardsAt=ExplicitRequest tiers=1..4->T4");
            return true;
        }
    }
}
