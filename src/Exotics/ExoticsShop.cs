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
        private static bool CanSell(ExoticsSession session, long guid) => !SelectionBlockedItems.Contains(guid) &&
            ExoticsPolicy.RepairAllowsSale(guid, session.ArmamentsChecked && session.JawReady, session.ArmamentsChecked && session.SpearReady, session.PlagueWhipArmamentReady);

        private static bool StockAllVendorTables(Frame f, ExoticsSession session)
        {
            var always = UnconditionalStockConditions(f);
            var managed = ExoticsPolicy.GetAllManagedShopGuids();
            var pipes = session.Pipes.Keys.ToHashSet();
            bool complete = true;
            foreach (var vendor in ExoticsPolicy.Vendors)
            {
                var entries = ExoticsPolicy.GetVendorItems(vendor.Bucket, _config, true, pipes).Where(e => CanSell(session, e.ItemGuid)).ToArray();
                foreach (var (label, tableGuid) in vendor.StockTables)
                {
                    if (session.Tables.Contains(tableGuid)) continue;
                    try
                    {
                        var table = Asset<VendorTableData>(f, tableGuid);
                        if (table == null) { complete = false; continue; }
                        var kept = new List<VendorTableData.VendorTableItem>();
                        if (table.Items is { } existing)
                            for (int i = 0; i < existing.Length; i++)
                            {
                                var row = existing[i];
                                if (row?.Item == null || !managed.Contains(row.Item.ItemData.Id.Value)) kept.Add(row);
                            }
                        int start = kept.Count;
                        foreach (var entry in entries)
                            kept.Add(new VendorTableData.VendorTableItem
                            {
                                Item = new PersistentItemInstance { ItemData = ItemRef(entry.ItemGuid), Level = 1,
                                    Stack = new PersistentStackData { Count = entry.StackCount }, Durability = new PersistentDurabilityData { Durability = 100 } },
                                Conditions = always,
                            });
                        var next = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.ToArray());
                        Nrfw.FrameWriteGate.PublishStock(table, next, start, Write);
                        if (table.Items?.Pointer != next.Pointer) throw new InvalidOperationException("stock readback failed");
                        session.Tables.Add(tableGuid);
                        Write($"vendor-table {vendor.Key} {label} table={tableGuid} kept={start} added={entries.Length}");
                    }
                    catch (Exception e) { complete = false; ReportError("vendor-table-" + tableGuid, e); }
                }
            }
            return complete;
        }

        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, ExoticsPolicy.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) + N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0) throw new InvalidOperationException("Ilaria L1 template row is conditional");
            return c;
        }

        private static void TickVendorShelves(Frame f)
        {
            if (!_config.EnableVendorStocking) return;
            var session = SessionFor(f);
            if (session == null || session.ShelvesDone && session.StockWritten || session.Cooldown-- > 0) return;
            if (!Nrfw.FrameWriteGate.Allows(f)) return;
            if (!session.StockWritten) session.StockWritten = StockAllVendorTables(f, session);
            var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref session.HeroRaw)) };
            if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(f, hero).IsValid) { session.HeroFrames = 0; return; }
            if (++session.HeroFrames < ExoticsPolicy.ShelfSettleFrames) return;
            session.Cooldown = 59;
            var ready = session.Pipes.Values.Where(p => p.ViewReady).Select(p => p.Spec.ItemGuid).ToHashSet();
            bool complete = ready.Count == session.Pipes.Count;
            foreach (var vendor in ExoticsPolicy.Vendors)
                foreach (var entry in ExoticsPolicy.GetVendorItems(vendor.Bucket, _config, true, ready))
                {
                    if (!CanSell(session, entry.ItemGuid)) continue;
                    foreach (var (_, activity) in vendor.RestockActivities)
                        complete &= session.Delivery.Fill(f, activity, entry.ItemGuid, entry.StackCount, n =>
                        {
                            HeroItemData data = entry.IsCustomGuid ? session.Pipes[entry.ItemGuid].Item : Asset<HeroItemData>(f, entry.ItemGuid);
                            return data == null ? default : ItemsAPI.Create(f, data, n, ItemRarity.White, NewInventoryItemSource.Loot);
                        }, null, Write, ReportError);
                }
            session.ShelvesDone = complete;
        }
    }
}
