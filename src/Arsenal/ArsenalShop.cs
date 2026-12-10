using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace Arsenal
{
    public sealed partial class ArsenalMod
    {
        // ---- Dual-layer Sacrament vendor stocking -------------------------------------------

        private static void StockAllVendorTables(Frame f)
        {
            var always = UnconditionalStockConditions(f);
            bool complete = true;

            var allManaged = ArsenalPolicy.GetAllManagedShopGuids();
            foreach (var vendor in ArsenalCatalog.Vendors)
            {
                var entries = ArsenalPolicy.GetVendorItems(vendor.Bucket, _config);
                foreach (var (level, tableGuid) in vendor.StockTables)
                {
                    try
                    {
                        var table = Asset<VendorTableData>(f, tableGuid)
                            ?? throw new InvalidOperationException("VendorTableData missing: " + tableGuid);
                        ArsenalQdbSnapshot.CaptureVendorTable(table);
                        var kept = new List<VendorTableData.VendorTableItem>();
                        int removed = 0;
                        var old = table.Items;
                        if (old != null)
                        {
                            for (int i = 0; i < old.Length; ++i)
                            {
                                var row = old[i];
                                if (row?.Item != null && allManaged.Contains(row.Item.ItemData.Id.Value)) ++removed;
                                else kept.Add(row);
                            }
                        }
                        var inherited = new HashSet<long>();
                        CollectInheritedItems(f, table, new HashSet<long> { tableGuid }, inherited);
                        var direct = new List<VendorStockEntry>();
                        foreach (var entry in entries) if (!inherited.Contains(entry.ItemGuid)) direct.Add(entry);
                        var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + direct.Count);
                        for (int i = 0; i < kept.Count; ++i) items[i] = kept[i];
                        for (int i = 0; i < direct.Count; ++i)
                        {
                            var entry = direct[i];
                            var itemData = Asset<HeroItemData>(f, entry.ItemGuid);
                            items[kept.Count + i] = new VendorTableData.VendorTableItem
                            {
                                Item = new PersistentItemInstance
                                {
                                    ItemData = ItemRef(entry.ItemGuid),
                                    Rarity = ResolveStockItemRarity(itemData),
                                    Level = 1,
                                    Stack = new PersistentStackData { Count = entry.Count },
                                    Durability = new PersistentDurabilityData { Durability = 100 },
                                },
                                Conditions = always,
                            };
                        }
                        table.Items = items;
                        Write("vendor-table " + vendor.Key + " L" + level + " table=" + tableGuid +
                              " kept=" + kept.Count + " added=" + direct.Count + " inherited=" + (entries.Count - direct.Count) +
                              (removed > 0 ? " replaced=" + removed : ""));
                    }
                    catch (Exception e) { complete = false; Error("vendor-table-" + vendor.Key + "-L" + level, e); }
                }
            }
            if (!complete) throw new InvalidOperationException("vendor table pass incomplete");
        }

        private static void CollectInheritedItems(Frame f, VendorTableData table, HashSet<long> visited, HashSet<long> items)
        {
            var links = table.TryCast<RewardVendorTableData>()?.AdditionalTables;
            for (int i = 0; i < (links?.Length ?? 0); ++i)
            {
                long id = links[i].Id.Value;
                if (!visited.Add(id)) continue;
                var parent = Asset<VendorTableData>(f, id);
                if (parent == null) continue;
                var rows = parent.Items;
                for (int j = 0; j < (rows?.Length ?? 0); ++j)
                    if (rows[j]?.Item != null) items.Add(rows[j].Item.ItemData.Id.Value);
                CollectInheritedItems(f, parent, visited, items);
            }
        }

        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, ArsenalCatalog.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) + N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0)
                throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }

        private static bool StockLiveVendorShelves(Frame f, ArsenalSession session)
        {
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null) return false;
            bool complete = true;

            foreach (var vendor in ArsenalCatalog.Vendors)
            {
                var entries = ArsenalPolicy.GetVendorItems(vendor.Bucket, _config);
                if (entries.Count == 0) continue;
                foreach (var (level, activityGuid) in vendor.RestockActivities)
                {
                    try
                    {
                        if (session.StockedActivities.Contains(activityGuid)) continue;
                        if (!lookup.ContainsKey(activityGuid)) { complete = false; continue; }
                        var activity = storage.Resolve(new RuntimeActivityId { InternalId = activityGuid }).Get(f);
                        var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                        if (!shelf.IsValid || InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) { complete = false; continue; }

                        int had = 0, added = 0, failed = 0;
                        foreach (var entry in entries)
                        {
                            try
                            {
                                var key = (activityGuid, entry.ItemGuid);
                                if (session.StockedItems.Contains(key)) continue;
                                var id = ItemRef(entry.ItemGuid);
                                int deficit = entry.Count - InventoryAPI.GetItemMatchingCount(f, shelf, id, false);
                                if (deficit <= 0) { ++had; session.PendingTransfers.Remove(key); session.StockedItems.Add(key); continue; }
                                if (!session.PendingTransfers.TryGetValue(key, out var created) ||
                                    !EntityRefExtensions.ExistsAndNotPendingDestruction(created, f))
                                {
                                    var itemData = Asset<HeroItemData>(f, entry.ItemGuid);
                                    if (itemData == null) { ++failed; continue; }
                                    created = ItemsAPI.Create(f, itemData, deficit, ResolveStockItemRarity(itemData), NewInventoryItemSource.Loot);
                                    if (created.IsValid) session.PendingTransfers[key] = created;
                                }
                                if (created.IsValid)
                                    InventoryAPI.TransferCount(f, shelf, created, deficit, NewInventoryItemSource.Loot, true, false, false);
                                if (created.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, id, false) >= entry.Count) { ++added; session.PendingTransfers.Remove(key); session.StockedItems.Add(key); }
                                else ++failed;
                            }
                            catch (Exception e)
                            {
                                ++failed;
                                Error("shelf-" + vendor.Key + "-" + entry.Key, e);
                            }
                        }
                        if (failed == 0) session.StockedActivities.Add(activityGuid);
                        else complete = false;
                        var result = (shelf.Raw, had, added, failed);
                        if (session.ShelfResults.TryGetValue(activityGuid, out var previous) && previous == result) continue;
                        session.ShelfResults[activityGuid] = result;
                        Write("live-shelf " + vendor.Key + " L" + level + " shelf=" + shelf.Raw +
                              " had=" + had + " added=" + added + " failed=" + failed);
                    }
                    catch (Exception e) { complete = false; Error("live-shelf-" + vendor.Key + "-L" + level, e); }
                }
            }
            return complete;
        }

        private static ItemRarity ResolveStockItemRarity(HeroItemData itemData)
        {
            var unique = itemData?.UniqueItemConfig;
            return (ItemRarity)ArsenalPolicy.ResolveStockItemRarity(
                unique != null && unique.IsUnique,
                unique != null ? (int)unique.UniqueRarity : (int)ItemRarity.White,
                (int)ItemRarity.White);
        }

    }
}
