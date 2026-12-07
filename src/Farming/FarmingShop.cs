using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace Farming
{
    public sealed partial class FarmingMod
    {
        // Adds Farm Hoe, Watering Can, and all 11 shipped native seeds to Grinnich's L1..L6 VendorTableData
        // restock tables. Always strips previously appended rows from this plugin first so re-entry is idempotent.
        private static void StockGrinnichTables(Frame f, FarmingSession session, bool addRows)
        {
            var managedIds = new HashSet<long>();
            foreach (var tool in FarmingPolicy.CustomTools) managedIds.Add(tool.ItemGuid);
            foreach (var seed in FarmingPolicy.Seeds) managedIds.Add(seed.SeedGuid);

            var entriesToAdd = new List<(long Guid, int Count)>();
            if (addRows)
            {
                foreach (var tool in FarmingPolicy.CustomTools)
                    if (session.Tools.ContainsKey(tool.ItemGuid))
                        entriesToAdd.Add((tool.ItemGuid, 1));
                foreach (var seed in FarmingPolicy.Seeds)
                    if (Asset<HeroItemData>(f, seed.SeedGuid) != null)
                        entriesToAdd.Add((seed.SeedGuid, seed.ShopStackCount));
            }

            ConditionCollection always;
            try { always = UnconditionalVendorConditions(f); }
            catch (Exception e) { Error("grinnich-conditions", e); return; }

            foreach (var (level, tableGuid) in FarmingPolicy.GrinnichStockTables)
            {
                try
                {
                    var table = Asset<VendorTableData>(f, tableGuid)
                        ?? throw new InvalidOperationException("Grinnich L" + level + " VendorTableData missing");
                    var kept = new List<VendorTableData.VendorTableItem>();
                    int removed = 0;
                    var existing = table.Items;
                    if (existing != null)
                    {
                        for (int i = 0; i < existing.Length; ++i)
                        {
                            var row = existing[i];
                            if (row?.Item != null && managedIds.Contains(row.Item.ItemData.Id.Value)) ++removed;
                            else kept.Add(row);
                        }
                    }

                    var next = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + entriesToAdd.Count);
                    for (int i = 0; i < kept.Count; ++i) next[i] = kept[i];
                    for (int i = 0; i < entriesToAdd.Count; ++i)
                    {
                        var (guid, count) = entriesToAdd[i];
                        next[kept.Count + i] = new VendorTableData.VendorTableItem
                        {
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = MakeGuid(guid) },
                                Level = 1,
                                Stack = new PersistentStackData { Count = count },
                                Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                    }
                    Nrfw.FrameWriteGate.PublishStock(table, next, kept.Count, Write);
                    Write("grinnich L" + level + " table=" + tableGuid + " shipped=" + kept.Count + " added=" + entriesToAdd.Count +
                          (removed > 0 ? " (replaced " + removed + ")" : ""));
                }
                catch (Exception e) { Error("grinnich-table-L" + level, e); }
            }
        }

        // Copies the empty unconditional ConditionCollection from Ilaria's L1 stock table
        // (avoids IL2CPP duplicate parameterless constructor ambiguity).
        private static ConditionCollection UnconditionalVendorConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, FarmingPolicy.IlariaLevel1StockTableGuid)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            return rows[0].Conditions;
        }

        // Immediately tops up Grinnich's already-stocked shelves (L1..L6) once the hero enters the world
        // so players do not need to wait for a daily vendor reset to buy tools or seeds.
        private static void TopUpGrinnichShelves(Frame f, FarmingSession session)
        {
            session.ShelvesToppedUp = true;
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null)
            {
                Write("grinnich shelves SKIP: RuntimeActivity storage missing");
                return;
            }

            var stockList = new List<(string Key, HeroItemData Data, long Guid, int Count)>();
            foreach (var tool in FarmingPolicy.CustomTools)
            {
                if (session.Tools.TryGetValue(tool.ItemGuid, out var st) && st.Asset != null)
                    stockList.Add((tool.Key, st.Asset, tool.ItemGuid, 1));
            }
            foreach (var seed in FarmingPolicy.Seeds)
            {
                var data = Asset<HeroItemData>(f, seed.SeedGuid);
                if (data != null)
                    stockList.Add((seed.Key, data, seed.SeedGuid, seed.ShopStackCount));
            }

            foreach (var (level, actGuid) in FarmingPolicy.GrinnichRestockActivities)
            {
                try
                {
                    if (!lookup.ContainsKey(actGuid)) continue;
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = actGuid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid) continue;
                    if (InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;

                    int had = 0, added = 0, failed = 0;
                    foreach (var (key, data, guid, count) in stockList)
                    {
                        try
                        {
                            var id = new AssetRefHeroItemData { Id = MakeGuid(guid) };
                            if (InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) { ++had; continue; }
                            var item = ItemsAPI.Create(f, data, count, ItemRarity.White, NewInventoryItemSource.Loot);
                            if (item.IsValid)
                                InventoryAPI.TransferCount(f, shelf, item, count, NewInventoryItemSource.Loot, true, false, false);
                            if (item.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) ++added;
                            else ++failed;
                        }
                        catch (Exception e)
                        {
                            ++failed;
                            Error("shelf-" + key, e);
                        }
                    }
                    Write("grinnich L" + level + " shelf=" + shelf.Raw + " had=" + had + " added=" + added + " failed=" + failed);
                }
                catch (Exception e) { Error("grinnich-shelf-L" + level, e); }
            }
        }

        // Optional one-time starter farming kit for a configured character (grant_character):
        // Farm Hoe + Watering Can + Potato/Pumpkin/Tomato seeds (5 each).
        private static void TryGrantStarterPack(Frame f, EntityRef hero, FarmingSession session)
        {
            string name = HeroName(f, hero);
            if (!FarmingPolicy.ShouldGrantStarterPack(_grantTarget, name, _grantedList))
            {
                if (!string.IsNullOrEmpty(name)) session.StarterGrantAttempted = true;
                return;
            }
            session.StarterGrantAttempted = true;

            int grantedItems = 0;
            foreach (var tool in FarmingPolicy.CustomTools)
            {
                if (!session.Tools.TryGetValue(tool.ItemGuid, out var st) || st.Asset == null) continue;
                try
                {
                    var id = new AssetRefHeroItemData { Id = MakeGuid(tool.ItemGuid) };
                    if (InventoryAPI.GetItemMatchingCount(f, hero, id, true) > 0) continue;
                    var item = ItemsAPI.Create(f, st.Asset, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                    if (item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false))
                        ++grantedItems;
                }
                catch (Exception e) { Error("grant-" + tool.Key, e); }
            }

            foreach (var seed in FarmingPolicy.Seeds)
            {
                if (!seed.InStarterPack) continue;
                try
                {
                    var data = Asset<HeroItemData>(f, seed.SeedGuid);
                    if (data == null) continue;
                    var item = ItemsAPI.Create(f, data, seed.ShopStackCount, ItemRarity.White, NewInventoryItemSource.Loot);
                    if (item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false))
                        ++grantedItems;
                }
                catch (Exception e) { Error("grant-seed-" + seed.Key, e); }
            }

            if (grantedItems > 0)
            {
                _grantedList = FarmingPolicy.AddGrantedCharacter(_grantedList, name);
                Interlocked.Exchange(ref _grantedDirty, 1);
                Write("starter farming pack granted: items=" + grantedItems);
            }
        }

        // One-click Hub starter kit grant in offline/solo sessions (no grant_character cfg edit required).
        private static void GrantStarterPackImmediate(Frame f, EntityRef hero, FarmingSession session)
        {
            int grantedItems = 0;
            foreach (var tool in FarmingPolicy.CustomTools)
            {
                if (!session.Tools.TryGetValue(tool.ItemGuid, out var st) || st.Asset == null) continue;
                try
                {
                    var id = new AssetRefHeroItemData { Id = MakeGuid(tool.ItemGuid) };
                    if (InventoryAPI.GetItemMatchingCount(f, hero, id, true) > 0) continue;
                    var item = ItemsAPI.Create(f, st.Asset, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                    if (item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false))
                        ++grantedItems;
                }
                catch (Exception e) { Error("hub-grant-" + tool.Key, e); }
            }

            foreach (var seed in FarmingPolicy.Seeds)
            {
                if (!seed.InStarterPack) continue;
                try
                {
                    var data = Asset<HeroItemData>(f, seed.SeedGuid);
                    if (data == null) continue;
                    var item = ItemsAPI.Create(f, data, seed.ShopStackCount, ItemRarity.White, NewInventoryItemSource.Loot);
                    if (item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false))
                        ++grantedItems;
                }
                catch (Exception e) { Error("hub-grant-seed-" + seed.Key, e); }
            }

            _lastHubFeedback = grantedItems > 0
                ? "已发放农耕体验包（共 " + grantedItems + " 组物品，请检查背包或脚下掉落袋）。"
                : "背包已有农具或发放被跳过，可在格林尼奇处补充购买。";
            Write("hub starter farming pack granted: items=" + grantedItems);
        }
    }
}
