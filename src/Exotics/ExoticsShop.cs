using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace NRFWExotics
{
    public sealed partial class ExoticsMod
    {
        // Dual-layer vendor stocking:
        // 1) Root restock tables (L1/L4/L5/L6; L2 & L3 inherit L1 via AdditionalTables with 0 duplicates).
        //    Custom-GUID Pipes are injected only in offline sessions to prevent multiplayer simulation divergence.
        // 2) Offline-only live shelf top-up once the hero is bound and settled for 90 verified frames.
        private static void StockAllVendorTables(Frame f, ExoticsSession session, bool isOffline)
        {
            ConditionCollection always;
            try { always = UnconditionalStockConditions(f); }
            catch (Exception e) { ReportError("vendor-conditions", e); return; }

            var allManaged = ExoticsPolicy.GetAllManagedShopGuids();
            var readyPipes = session.Pipes.Keys.ToHashSet();

            foreach (var vendor in ExoticsPolicy.Vendors)
            {
                // T-074: an item whose shipped action selection could not be patched is left vanilla and is not stocked.
                var entries = ExoticsPolicy.GetVendorItems(vendor.Bucket, _config, isOffline, readyPipes)
                    .Where(e => !SelectionBlockedItems.Contains(e.ItemGuid)).ToList();
                foreach (var (label, tableGuid) in vendor.StockTables)
                {
                    try
                    {
                        var table = Asset<VendorTableData>(f, tableGuid)
                            ?? throw new InvalidOperationException("VendorTableData missing: " + tableGuid);
                        var kept = new List<VendorTableData.VendorTableItem>();
                        int removed = 0;
                        var existing = table.Items;
                        if (existing != null)
                        {
                            for (int i = 0; i < existing.Length; ++i)
                            {
                                var row = existing[i];
                                if (row?.Item != null && allManaged.Contains(row.Item.ItemData.Id.Value)) ++removed;
                                else kept.Add(row);
                            }
                        }

                        var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + entries.Count);
                        for (int i = 0; i < kept.Count; ++i) items[i] = kept[i];
                        for (int i = 0; i < entries.Count; ++i)
                        {
                            var entry = entries[i];
                            items[kept.Count + i] = new VendorTableData.VendorTableItem
                            {
                                Item = new PersistentItemInstance
                                {
                                    ItemData = ItemRef(entry.ItemGuid),
                                    Level = 1,
                                    Stack = new PersistentStackData { Count = entry.StackCount },
                                    Durability = new PersistentDurabilityData { Durability = 100 },
                                },
                                Conditions = always,
                            };
                        }

                        Nrfw.FrameWriteGate.PublishStock(table, items, kept.Count, Write);
                        Write("vendor-table " + vendor.Key + " " + label + " table=" + tableGuid +
                              " kept=" + kept.Count + " added=" + entries.Count +
                              (removed > 0 ? " replaced=" + removed : ""));
                    }
                    catch (Exception e)
                    {
                        ReportError("vendor-table-" + vendor.Key + "-" + label, e);
                    }
                }
            }
        }

        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, ExoticsPolicy.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) + N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0)
                throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }

        private static void TickVendorShelves(Frame f)
        {
            if (!_config.EnableVendorStocking) return;
            var session = SessionFor(f);
            if (session == null) return;

            if (!Nrfw.FrameWriteGate.Allows(f)) return;
            if (!session.StockWritten) { StockAllVendorTables(f, session, true); session.StockWritten = true; }
            bool needShippedShelves = !session.ShelvesDone;
            bool needPipeShelves = !session.PipeShelvesDone && session.Pipes.Count > 0 &&
                session.Pipes.Values.All(p => p.ViewReady);
            if (!needShippedShelves && !needPipeShelves) return;

            if (!IsOfflineFrame(f))
            {
                if (!session.CoopSkipLogged)
                {
                    session.CoopSkipLogged = true;
                    Write("multiplayer detected: skipping offline live shelf top-up");
                }
                return;
            }

            var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
            if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(f, hero).IsValid)
            {
                session.HeroFrames = 0;
                return;
            }
            if (session.HeroFrames < ExoticsPolicy.ShelfSettleFrames && ++session.HeroFrames < ExoticsPolicy.ShelfSettleFrames)
                return;

            if (needShippedShelves)
            {
                session.ShelvesDone = true;
                TopUpLiveShelves(f, session, customPipesOnly: false);
            }
            if (needPipeShelves)
            {
                session.PipeShelvesDone = true;
                TopUpLiveShelves(f, session, customPipesOnly: true);
            }
        }

        private static void TopUpLiveShelves(Frame f, ExoticsSession session, bool customPipesOnly)
        {
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null)
            {
                Write("live shelves SKIP: RuntimeActivity storage missing");
                return;
            }

            var readyPipes = session.Pipes.Values.Where(p => p.ViewReady).Select(p => p.Spec.ItemGuid).ToHashSet();

            foreach (var vendor in ExoticsPolicy.Vendors)
            {
                var entries = ExoticsPolicy.GetVendorItems(vendor.Bucket, _config, isOffline: true, readyPipes)
                    .Where(e => e.IsCustomGuid == customPipesOnly && !SelectionBlockedItems.Contains(e.ItemGuid))
                    .ToList();
                if (entries.Count == 0) continue;

                foreach (var (label, activityGuid) in vendor.RestockActivities)
                {
                    try
                    {
                        if (!lookup.ContainsKey(activityGuid)) continue;
                        var activity = storage.Resolve(new RuntimeActivityId { InternalId = activityGuid }).Get(f);
                        var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                        if (!shelf.IsValid) continue;
                        if (InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;

                        int had = 0, added = 0, failed = 0;
                        foreach (var entry in entries)
                        {
                            try
                            {
                                var id = ItemRef(entry.ItemGuid);
                                if (InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) { ++had; continue; }
                                HeroItemData itemData = entry.IsCustomGuid && session.Pipes.TryGetValue(entry.ItemGuid, out var reg)
                                    ? reg.Item
                                    : Asset<HeroItemData>(f, entry.ItemGuid);
                                if (itemData == null) { ++failed; continue; }

                                var created = ItemsAPI.Create(f, itemData, entry.StackCount, ItemRarity.White, NewInventoryItemSource.Loot);
                                if (created.IsValid)
                                    InventoryAPI.TransferCount(f, shelf, created, entry.StackCount, NewInventoryItemSource.Loot, true, false, false);
                                if (created.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) ++added;
                                else ++failed;
                            }
                            catch (Exception e)
                            {
                                ++failed;
                                ReportError("shelf-" + vendor.Key + "-" + entry.Key, e);
                            }
                        }
                        Write("live-shelf " + vendor.Key + " " + label + (customPipesOnly ? "[pipes]" : "[shipped]") +
                              " shelf=" + shelf.Raw + " had=" + had + " added=" + added + " failed=" + failed);
                    }
                    catch (Exception e)
                    {
                        ReportError("live-shelf-" + vendor.Key + "-" + label, e);
                    }
                }
            }
        }
    }
}
