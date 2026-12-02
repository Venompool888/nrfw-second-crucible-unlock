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
        // restock tables. Preserve existing direct and inherited stock; own only newly appended rows.
        private static void StockGrinnichTables(Frame f, FarmingSession session, bool addRows)
        {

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
            if (Blocked("grinnich-conditions")) return;
            try { always = UnconditionalVendorConditions(f); }
            catch (Exception e) { Error("grinnich-conditions", e); return; }

            foreach (var (level, tableGuid) in FarmingPolicy.GrinnichStockTables)
            {
                if (session.CompleteTables.Contains(level) || Blocked("grinnich-table-L" + level)) continue;
                try
                {
                    var table = Asset<VendorTableData>(f, tableGuid)
                        ?? throw new InvalidOperationException("Grinnich L" + level + " VendorTableData missing");
                    var kept = new List<VendorTableData.VendorTableItem>();
                    var present = new HashSet<long>();
                    CollectInheritedItems(f, table, new HashSet<long> { tableGuid }, present);
                    var existing = table.Items;
                    if (existing != null)
                    {
                        for (int i = 0; i < existing.Length; ++i)
                        {
                            var row = existing[i];
                            kept.Add(row);
                            if (row?.Item != null) present.Add(row.Item.ItemData.Id.Value);
                        }
                    }

                    var missing = entriesToAdd.FindAll(entry => !present.Contains(entry.Guid));
                    var next = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + missing.Count);
                    for (int i = 0; i < kept.Count; ++i) next[i] = kept[i];
                    for (int i = 0; i < missing.Count; ++i)
                    {
                        var (guid, count) = missing[i];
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
                    if (missing.Count != 0)
                    {
                        Nrfw.FrameWriteGate.PublishStock(table, next, kept.Count, Write);
                        if (table.Items?.Pointer != next.Pointer) throw new InvalidOperationException("stock readback");
                    }
                    session.CompleteTables.Add(level);
                    Write("grinnich L" + level + " table=" + tableGuid + " kept=" + kept.Count + " added=" + missing.Count);
                }
                catch (Exception e) { Error("grinnich-table-L" + level, e); }
            }
            session.StockWritten = session.CompleteTables.Count == FarmingPolicy.GrinnichStockTables.Length;
        }

        private static void CollectInheritedItems(Frame f, VendorTableData table, HashSet<long> seen, HashSet<long> present)
        {
            var parents = table.TryCast<RewardVendorTableData>()?.AdditionalTables;
            if (parents == null) return;
            for (int i = 0; i < parents.Length; ++i)
            {
                long guid = parents[i].Id.Value;
                if (!seen.Add(guid)) continue;
                var parent = Asset<VendorTableData>(f, guid) ?? throw new InvalidOperationException("missing parent table " + guid);
                var rows = parent.Items;
                if (rows != null) for (int j = 0; j < rows.Length; ++j)
                    if (rows[j]?.Item != null) present.Add(rows[j].Item.ItemData.Id.Value);
                CollectInheritedItems(f, parent, seen, present);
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
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null) return;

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
                if (session.CompleteShelves.Contains(level) || Blocked("grinnich-shelf-L" + level)) continue;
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
                        if (session.ShelfItems.Contains((level, guid))) { ++had; continue; }
                        string site = "shelf-L" + level + "-" + key;
                        if (Blocked(site)) { ++failed; continue; }
                        try
                        {
                            var id = new AssetRefHeroItemData { Id = MakeGuid(guid) };
                            int needed = count - InventoryAPI.GetItemMatchingCount(f, shelf, id, false);
                            if (needed > 0)
                            {
                                if (!session.PendingShelfItems.TryGetValue((level, guid), out var item) || !f.Exists(item))
                                {
                                    item = ItemsAPI.Create(f, data, needed, ItemRarity.White, NewInventoryItemSource.Loot);
                                    if (!item.IsValid) { ++failed; continue; }
                                    session.PendingShelfItems[(level, guid)] = item;
                                }
                                InventoryAPI.TransferCount(f, shelf, item, needed, NewInventoryItemSource.Loot, true, false, false);
                                if (InventoryAPI.GetItemMatchingCount(f, shelf, id, false) < count) { ++failed; continue; }
                                ++added;
                            }
                            else ++had;
                            session.PendingShelfItems.Remove((level, guid));
                            session.ShelfItems.Add((level, guid));
                        }
                        catch (Exception e)
                        {
                            ++failed;
                            Error(site, e);
                        }
                    }
                    if (failed == 0 && had + added == session.Tools.Count + FarmingPolicy.Seeds.Length)
                    {
                        session.CompleteShelves.Add(level);
                        Write("grinnich L" + level + " shelf=" + shelf.Raw + " had=" + had + " added=" + added + " failed=0 complete=" + session.CompleteShelves.Count + "/6");
                    }
                }
                catch (Exception e) { Error("grinnich-shelf-L" + level, e); }
            }
            session.ShelvesToppedUp = session.CompleteShelves.Count == FarmingPolicy.GrinnichRestockActivities.Length;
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
            if (!GrantPack(f, hero, session, session.AutoGrant, out int grantedItems)) return;
            session.StarterGrantAttempted = true;
            _grantedList = FarmingPolicy.AddGrantedCharacter(_grantedList, name);
            Interlocked.Exchange(ref _grantedDirty, 1);
            Write("starter farming pack complete items=" + grantedItems);
        }

        // One-click Hub starter kit grant in offline/solo sessions (no grant_character cfg edit required).
        private static void GrantStarterPackImmediate(Frame f, EntityRef hero, FarmingSession session)
        {
            bool complete = GrantPack(f, hero, session, session.HubGrant, out int grantedItems);
            if (complete) session.HubGrant.Clear();
            _lastHubFeedback = complete ? "体验包已发放，请检查背包或脚下掉落袋。" : "体验包未完整发放，请查看日志。";
            Write("hub starter farming pack complete=" + complete + " items=" + grantedItems);
        }

        private static bool GrantPack(Frame f, EntityRef hero, FarmingSession session, HashSet<long> fulfilled, out int granted)
        {
            int added = 0;
            bool complete = true;
            foreach (var tool in FarmingPolicy.CustomTools)
            {
                session.Tools.TryGetValue(tool.ItemGuid, out var state);
                complete &= Give(tool.ItemGuid, state?.Asset, 1, true);
            }
            foreach (var seed in FarmingPolicy.Seeds)
                if (seed.InStarterPack) complete &= Give(seed.SeedGuid, Asset<HeroItemData>(f, seed.SeedGuid), seed.ShopStackCount, false);
            granted = added;
            return complete;

            bool Give(long guid, HeroItemData asset, int count, bool tool)
            {
                if (fulfilled.Contains(guid)) return true;
                string site = "grant-" + guid;
                if (asset == null || Blocked(site) || session.UncertainGrants.Contains(guid)) return false;
                try
                {
                    if (!tool || InventoryAPI.GetItemMatchingCount(f, hero, new AssetRefHeroItemData { Id = MakeGuid(guid) }, true) == 0)
                    {
                        var item = ItemsAPI.Create(f, asset, count, ItemRarity.White, NewInventoryItemSource.Loot);
                        if (!item.IsValid) return false;
                        // A thrown delivery can already have dropped a bag. Never mint it again on an ambiguous result.
                        session.UncertainGrants.Add(guid);
                        if (!InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false)) return false;
                        session.UncertainGrants.Remove(guid);
                        ++added;
                    }
                    fulfilled.Add(guid);
                    return true;
                }
                catch (Exception e) { Error(site, e); return false; }
            }
        }
    }
}
