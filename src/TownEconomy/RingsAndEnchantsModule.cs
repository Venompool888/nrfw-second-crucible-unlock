using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        // Module B1: Enable 17 verified non-empty unreferenced unique/event enchantments in the random roll pool.
        private static void ApplyUnreferencedEnchantments(Frame f)
        {
            int applied = 0, skipped = 0;
            foreach (var spec in TownEconomyPolicy.UnreferencedEnchantSpecs)
            {
                try
                {
                    var ench = FindAsset<EnchantmentData>(f, spec.Guid);
                    if (ench == null)
                    {
                        ++skipped;
                        Write("enchants SKIP missing " + spec.Key + " (" + spec.Guid + ")");
                        continue;
                    }

                    // Double-check ModifierData exists before opening the enchantment into random pools.
                    long modGuid = ench.ModifierDataRef.Id.Value;
                    if (modGuid == 0 || FindAsset<AssetObject>(f, modGuid) == null)
                    {
                        ++skipped;
                        Write("enchants SKIP empty modifier " + spec.Key + " mod=" + modGuid);
                        continue;
                    }

                    long scaledRaw = TownEconomyPolicy.ScaleDropFrequencyRaw(spec.BaseDropFrequencyRaw, _enchantWeightScale);
                    var fp = ench.DropFrequency;
                    fp.RawValue = scaledRaw;
                    ench.DropFrequency = fp;
                    ench.Type = (EnchantmentType)spec.TargetType;
                    ench.ItemType = (EnchantableItemType)spec.TargetItemTypeMask;
                    ++applied;
                }
                catch (Exception e)
                {
                    ++skipped;
                    LogError("enchant:" + spec.Key, e);
                }
            }
            _enchantsAppliedCount = applied;
            Write("enchants summary: enabled=" + applied + "/" + TownEconomyPolicy.UnreferencedEnchantSpecs.Length + " skipped=" + skipped);
        }

        private static readonly RingDefinitions DefinedRings = new();

        // Module B2: Restore the 8 vanilla real-GUID high-tier rings/medallions with verified real QDB enchantments.
        private static void ApplyUnreleasedRingsDefinitions(Frame f)
        {
            int applied = 0, skipped = 0;
            DefinedRings.Clear();
            foreach (var spec in TownEconomyPolicy.UnreleasedRingSpecs)
            {
                try
                {
                    var ring = FindAsset<HeroItemData>(f, spec.Guid);
                    if (ring == null)
                    {
                        ++skipped;
                        Write("rings SKIP missing " + spec.Key + " (" + spec.Guid + ")");
                        continue;
                    }

                    var validEnchGuids = new List<long>(spec.EnchantmentGuids.Length);
                    foreach (long eg in spec.EnchantmentGuids)
                    {
                        var ench = FindAsset<EnchantmentData>(f, eg);
                        if (ench == null || ench.ModifierDataRef.Id.Value == 0)
                            continue;
                        if (eg == TownEconomyPolicy.ResurrectionEnchant)
                        {
                            if (ench.ModifierDataRef.Id.Value != TownEconomyPolicy.ResurrectionModifier ||
                                FindAsset<AssetObject>(f, TownEconomyPolicy.ResurrectionModifier) == null) continue;
                            ench.DropFrequency = default;
                            if (ench.DropFrequency.RawValue != 0) continue;
                            ench.Type = (EnchantmentType)3;
                            ench.ItemType = (EnchantableItemType)128;
                        }
                        if (!TownEconomyPolicy.IsEnchantmentCompatibleWithUniqueRarity(spec.UniqueRarity, (int)ench.Type))
                        {
                            Write("rings SKIP incompatible enchant " + eg + " on " + spec.Key
                                + " (rarity=" + spec.UniqueRarity + ", type=" + (int)ench.Type + ")");
                            continue;
                        }
                        int targetMask = TownEconomyPolicy.EnsureRingItemTypeMask((int)ench.ItemType);
                        if ((int)ench.ItemType != targetMask)
                            ench.ItemType = (EnchantableItemType)targetMask;
                        validEnchGuids.Add(eg);
                    }
                    if (validEnchGuids.Count == 0 || (spec.Key == "deathDefianceRing" &&
                        !TownEconomyPolicy.CompleteDeathDefiance(validEnchGuids)))
                    {
                        ++skipped;
                        Write("rings SKIP " + spec.Key + ": required enchantments unavailable");
                        continue;
                    }

                    ring.CanBeDropped = true;
                    ring.ThomasApproved = true;
                    int clampedDropLevel = TownEconomyPolicy.ClampSupportedDropLevel(ring.DropLevel);
                    if (clampedDropLevel != ring.DropLevel)
                        ring.DropLevel = clampedDropLevel;
                    if (ring.BaseItemValue < spec.MinBaseItemValue)
                        ring.BaseItemValue = spec.MinBaseItemValue;

                    var unique = ring.UniqueItemConfig;
                    if (unique == null)
                    {
                        ++skipped;
                        Write("rings SKIP " + spec.Key + ": UniqueItemConfig is null");
                        continue;
                    }
                    unique.IsUnique = true;
                    unique.UniqueRarity = (ItemRarity)spec.UniqueRarity;
                    var list = unique.UniqueEnchantments ?? new UniqueEnchantmentsList();
                    list.Clear();
                    foreach (long eg in validEnchGuids)
                    {
                        list.Add(new UniqueEnchantment
                        {
                            Enchantment = new AssetRefEnchantmentData { Id = new AssetGuid { Value = eg } },
                        });
                    }
                    unique.UniqueEnchantments = list;
                    ring.UniqueItemConfig = unique;
                    DefinedRings.Add(spec.Guid, validEnchGuids);
                    ++applied;
                }
                catch (Exception e)
                {
                    ++skipped;
                    LogError("ring:" + spec.Key, e);
                }
            }
            _ringsAppliedCount = applied;
            Write("rings definitions summary: restored=" + applied + "/" + TownEconomyPolicy.UnreleasedRingSpecs.Length + " skipped=" + skipped);
        }

        // Add all 8 restored rings ONLY to Eleanor's root non-inheriting stock table (L1), and strip any stale
        // ring rows from inherited tables (L2/L3/L4) so AdditionalTables inheritance never duplicates stock.
        private static void StockRingsInEleanorTables(Frame f)
        {
            var ringGuids = new List<long>(TownEconomyPolicy.UnreleasedRingSpecs.Length);
            foreach (var spec in TownEconomyPolicy.UnreleasedRingSpecs) ringGuids.Add(spec.Guid);
            var targetTables = new HashSet<long>(TownEconomyPolicy.ResolveRingInjectionStockTables(_enableVendorTier4));
            InjectItemsIntoVendorRootTables(f, "rings eleanor", TownEconomyPolicy.EleanorStockLevels, targetTables, ringGuids, ItemRarity.Gold, requireDefinedRing: true);
        }

        // Add the 3 unreferenced Home Alchemy Table blueprints (Apprentice/Adept/Grandmaster) to Markos root tables.
        private static void StockAlchemyTablesAtMarkos(Frame f)
        {
            var bpGuids = new List<long>(TownEconomyPolicy.AlchemyTableBlueprints.Length);
            foreach (var spec in TownEconomyPolicy.AlchemyTableBlueprints) bpGuids.Add(spec.BlueprintGuid);
            var targetTables = new HashSet<long>(TownEconomyPolicy.ResolveMarkosBlueprintInjectionTables(_enableVendorTier4));
            int ready = InjectItemsIntoVendorRootTables(f, "alchemy markos", TownEconomyPolicy.MarkosStockLevels, targetTables, bpGuids, ItemRarity.White, requireDefinedRing: false);
            _alchemyBlueprintsAppliedCount = ready;
            Write("alchemy blueprints summary: ready=" + ready + "/" + TownEconomyPolicy.AlchemyTableBlueprints.Length);
        }

        private static int InjectItemsIntoVendorRootTables(
            Frame f,
            string logPrefix,
            (int Level, long TableGuid, long RestockActivityGuid)[] levels,
            HashSet<long> targetTables,
            List<long> candidateGuids,
            ItemRarity rarity,
            bool requireDefinedRing)
        {
            ConditionCollection always;
            try { always = CopyUnconditionalStockConditions(f); }
            catch (Exception e) { LogError(logPrefix + "-conditions", e); return 0; }

            var managedSet = new HashSet<long>(candidateGuids);
            var readyGuids = new List<long>(candidateGuids.Count);
            foreach (long g in candidateGuids)
            {
                if (requireDefinedRing ? DefinedRings.TryGet(g, out _) : FindAsset<HeroItemData>(f, g) != null)
                    readyGuids.Add(g);
                else
                    Write(logPrefix + " SKIP missing item/definition guid=" + g);
            }
            if (readyGuids.Count == 0) return 0;

            foreach (var (level, tableGuid, _) in levels)
            {
                try
                {
                    var table = FindAsset<VendorTableData>(f, tableGuid);
                    if (table == null) continue;

                    bool injectHere = targetTables.Contains(tableGuid);
                    var kept = new List<VendorTableData.VendorTableItem>();
                    int removed = 0;
                    var existing = table.Items;
                    if (existing != null)
                    {
                        for (int i = 0; i < existing.Length; ++i)
                        {
                            var row = existing[i];
                            if (row?.Item != null && managedSet.Contains(row.Item.ItemData.Id.Value))
                                ++removed;
                            else if (row != null)
                                kept.Add(row);
                        }
                    }

                    if (!injectHere)
                    {
                        if (removed > 0)
                        {
                            var stripped = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count);
                            for (int i = 0; i < kept.Count; ++i) stripped[i] = kept[i];
                            table.Items = stripped;
                            Write(logPrefix + " L" + level + " inherited table=" + tableGuid + " stripped=" + removed + " duplicate rows");
                        }
                        continue;
                    }

                    var next = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + readyGuids.Count);
                    for (int i = 0; i < kept.Count; ++i) next[i] = kept[i];
                    for (int i = 0; i < readyGuids.Count; ++i)
                    {
                        next[kept.Count + i] = new VendorTableData.VendorTableItem
                        {
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = new AssetGuid { Value = readyGuids[i] } },
                                Rarity = rarity,
                                Level = 1,
                                Stack = new PersistentStackData { Count = 1 },
                                Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                    }
                    Nrfw.FrameWriteGate.PublishStock(table, next, kept.Count);
                    Write(logPrefix + " L" + level + " root table=" + tableGuid + " kept=" + kept.Count + " added=" + readyGuids.Count
                        + (removed > 0 ? " replaced=" + removed : ""));
                }
                catch (Exception e)
                {
                    LogError(logPrefix + "-L" + level, e);
                }
            }
            return readyGuids.Count;
        }

        // Solo-only first-frame top-up for Eleanor's already-stocked shelves so existing saves see the 8 rings immediately.
        private static void TopUpEleanorRingShelves(Frame f)
        {
            var items = new List<(string Key, long Guid, ItemRarity Rarity, long[] EnchantmentGuids)>(TownEconomyPolicy.UnreleasedRingSpecs.Length);
            foreach (var spec in TownEconomyPolicy.UnreleasedRingSpecs)
                items.Add((spec.Key, spec.Guid, ItemRarity.Gold, spec.EnchantmentGuids));
            TopUpVendorLiveShelves(f, "rings eleanor", TownEconomyPolicy.EleanorStockLevels, items, requireDefinedRing: true);
        }

        // Solo-only first-frame top-up for Markos's L1-L6 shelves so existing saves see all 3 Alchemy Table blueprints immediately.
        private static void TopUpMarkosAlchemyShelves(Frame f)
        {
            var items = new List<(string Key, long Guid, ItemRarity Rarity, long[] EnchantmentGuids)>(TownEconomyPolicy.AlchemyTableBlueprints.Length);
            foreach (var spec in TownEconomyPolicy.AlchemyTableBlueprints)
                items.Add((spec.Key, spec.BlueprintGuid, ItemRarity.White, null));
            TopUpVendorLiveShelves(f, "alchemy markos", TownEconomyPolicy.MarkosStockLevels, items, requireDefinedRing: false);
        }

        private static void TopUpVendorLiveShelves(
            Frame f,
            string logPrefix,
            (int Level, long TableGuid, long RestockActivityGuid)[] levels,
            IReadOnlyList<(string Key, long Guid, ItemRarity Rarity, long[] EnchantmentGuids)> items,
            bool requireDefinedRing)
        {
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null)
            {
                Write(logPrefix + " shelf top-up SKIP: RuntimeActivity storage missing");
                return;
            }

            foreach (var (level, _, restockActivityGuid) in levels)
            {
                try
                {
                    if (!lookup.ContainsKey(restockActivityGuid)) continue;
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = restockActivityGuid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid) continue;
                    if (InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;

                    int had = 0, added = 0, failed = 0;
                    foreach (var (key, guid, rarity, enchantGuids) in items)
                    {
                        try
                        {
                            long[] resolvedEnchants = enchantGuids;
                            if (requireDefinedRing)
                            {
                                if (!DefinedRings.TryGet(guid, out resolvedEnchants)) continue;
                            }
                            var itemData = FindAsset<HeroItemData>(f, guid);
                            if (itemData == null) { ++failed; continue; }

                            var itemRef = new AssetRefHeroItemData { Id = new AssetGuid { Value = guid } };
                            if (InventoryAPI.GetItemMatchingCount(f, shelf, itemRef, false) > 0)
                            {
                                ++had;
                                continue;
                            }

                            var entity = ItemsAPI.Create(f, itemData, 1, rarity, NewInventoryItemSource.Loot);
                            if (entity.IsValid)
                            {
                                // Fallback guard: ensure unique enchantments are populated even if Create skipped them.
                                if (resolvedEnchants != null && resolvedEnchants.Length > 0 && EnchantmentsAPI.GetEnchantmentCount(f, entity) == 0)
                                {
                                    foreach (long eg in resolvedEnchants)
                                        EnchantmentsAPI.AddEnchantment(f, entity, new AssetRefEnchantmentData { Id = new AssetGuid { Value = eg } });
                                }
                                InventoryAPI.TransferCount(f, shelf, entity, 1, NewInventoryItemSource.Loot, true, false, false);
                            }

                            if (entity.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, itemRef, false) > 0)
                                ++added;
                            else
                                ++failed;
                        }
                        catch (Exception e)
                        {
                            ++failed;
                            LogError(logPrefix + "-shelf:" + key, e);
                        }
                    }
                    Write(logPrefix + " L" + level + " live shelf=" + shelf.Raw + " had=" + had + " added=" + added + " failed=" + failed);
                }
                catch (Exception e)
                {
                    LogError(logPrefix + "-shelf-L" + level, e);
                }
            }
        }

        private static ConditionCollection CopyUnconditionalStockConditions(Frame f)
        {
            var rows = FindAsset<VendorTableData>(f, TownEconomyPolicy.IlariaLevel1StockTableGuid)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 stock table template row missing");
            var c = rows[0].Conditions;
            if (c == null) throw new InvalidOperationException("Ilaria L1 template Conditions null");
            static int Count<T>(Il2CppReferenceArray<T> arr) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => arr?.Length ?? 0;
            int used = Count(c.WorldEvents) + Count(c.Quests) + Count(c.QuestSteps) + Count(c.Activities)
                + Count(c.Boons) + Count(c.HasItems) + Count(c.HasModifiers) + Count(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0)
                throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }
    }
}
