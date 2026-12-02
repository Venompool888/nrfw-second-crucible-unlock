using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using MelonLoader;

namespace NRFWWeapons
{
    public sealed partial class WeaponsMod
    {
        // Fillmore's restock tables are shared static assets: first strip any entries from an earlier session,
        // then append only weapons that succeeded simulation registration (offline only; multiplayer keeps tables clean).
        private static bool StockFillmoreTables(Frame f, WeaponSession session, bool addRows)
        {
            long[] ready = addRows
                ? _activeSpecs.Where(s => session.Weapons.ContainsKey(s.ItemGuid)).Select(s => s.ItemGuid).ToArray()
                : Array.Empty<long>();

            ConditionCollection always;
            try { always = UnconditionalStockConditions(f); }
            catch (Exception e) { ReportError("fillmore-conditions", e); return false; }

            foreach (var (label, tableGuid) in WeaponsPolicy.FillmoreStockTables)
            {
                try
                {
                    if (session.Tables.Contains(tableGuid)) continue;
                    var table = Asset<VendorTableData>(f, tableGuid)
                        ?? throw new InvalidOperationException("Fillmore stock table missing: " + tableGuid);
                    var kept = new List<VendorTableData.VendorTableItem>();
                    int removed = 0;
                    var existing = table.Items;
                    if (existing != null)
                    {
                        for (int k = 0; k < existing.Length; ++k)
                        {
                            var row = existing[k];
                            if (row?.Item != null && AllManagedItemGuids.Contains(row.Item.ItemData.Id.Value))
                                ++removed;
                            else
                                kept.Add(row);
                        }
                    }

                    var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + ready.Length);
                    for (int k = 0; k < kept.Count; ++k) items[k] = kept[k];
                    for (int k = 0; k < ready.Length; ++k)
                    {
                        items[kept.Count + k] = new VendorTableData.VendorTableItem
                        {
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = MakeGuid(ready[k]) },
                                Level = 1,
                                Stack = new PersistentStackData { Count = 1 },
                                Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                    }

                    Nrfw.FrameWriteGate.PublishStock(table, items, kept.Count, Write);
                    var back = table.Items;
                    if (back == null || back.Length != kept.Count + ready.Length ||
                        (ready.Length > 0 && back[back.Length - 1].Item.ItemData.Id.Value != ready[ready.Length - 1]))
                        throw new InvalidOperationException("Fillmore Items readback failed");

                    session.Tables.Add(tableGuid);
                    Write("fillmore " + label + " table=" + tableGuid + " shipped=" + kept.Count + " weapons=" + ready.Length +
                          (removed > 0 ? " (replaced " + removed + ")" : ""));
                }
                catch (Exception e)
                {
                    ReportError("fillmore-table-" + label, e);
                }
            }
            return session.Tables.Count == WeaponsPolicy.FillmoreStockTables.Length;
        }

        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, WeaponsPolicy.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) + N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0)
                throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }

        private static void TickShopAndGrants(Frame f)
        {
            var session = SessionFor(f);
            if (session == null || session.Weapons.Count == 0) return;

            if (session.ShopDone || session.Cooldown-- > 0) return;
            if (!Nrfw.FrameWriteGate.Allows(f)) return;
            if (!IsOfflineFrame(f))
            {
                if (!session.CoopSkipLogged)
                {
                    session.CoopSkipLogged = true;
                    Write("multiplayer detected: skipping local Fillmore shelf top-up and grant_character");
                }
                return;
            }

            if (_stockFillmore && !session.StockWritten) session.StockWritten = StockFillmoreTables(f, session, true);
            bool shelfPending = _stockFillmore && session.Weapons.Values.Any(w => w.ViewReady && !w.ShelfChecked);
            bool grantPending = !string.IsNullOrWhiteSpace(_grantCharacter) &&
                session.Weapons.Values.Any(w => w.ViewReady && !w.GrantChecked);
            if (!shelfPending && !grantPending)
            {
                session.ShopDone = (!_stockFillmore || session.StockWritten && session.Weapons.Values.All(w => w.ShelfChecked)) &&
                    (string.IsNullOrWhiteSpace(_grantCharacter) || session.Weapons.Values.All(w => w.GrantChecked));
                session.Cooldown = 59;
                return;
            }

            var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref session.HeroRaw)) };
            if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(f, hero).IsValid)
            {
                session.HeroFrames = 0;
                return;
            }
            if (session.HeroFrames < WeaponsPolicy.GrantSettleFrames && ++session.HeroFrames < WeaponsPolicy.GrantSettleFrames)
                return;

            session.Cooldown = 59;
            if (shelfPending) TopUpFillmoreShelves(f, session);
            if (grantPending) TryGrantStarterPack(f, hero, session);
        }

        private static void TopUpFillmoreShelves(Frame f, WeaponSession session)
        {
            foreach (var reg in session.Weapons.Values)
            {
                if (!reg.ViewReady || reg.ShelfChecked) continue;
                bool complete = true;
                foreach (var (_, activity) in WeaponsPolicy.FillmoreRestockActivities)
                    complete &= session.Delivery.Fill(f, activity, reg.Spec.ItemGuid, 1,
                        n => ItemsAPI.Create(f, reg.Item, n, (ItemRarity)WeaponsPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot), null, Write, ReportError);
                reg.ShelfChecked = complete;
            }
        }

        private static void TryGrantStarterPack(Frame f, EntityRef hero, WeaponSession session)
        {
            var pending = session.Weapons.Values.Where(w => w.ViewReady && !w.GrantChecked).OrderBy(w => w.Spec.Slot).ToArray();

            string actualName = HeroName(f, hero);
            if (!WeaponsPolicy.IsTargetCharacter(_grantCharacter, actualName)) return;

            int granted = 0;
            foreach (var reg in pending)
            {
                if (WeaponsPolicy.HasGrant(_grantedWeapons, actualName, reg.Spec.Key)) { reg.GrantChecked = true; continue; }
                try
                {
                    var inventory = InventoryAPI.GetInventoryEntity(f, hero);
                    var id = new AssetRefHeroItemData { Id = MakeGuid(reg.Spec.ItemGuid) };
                    bool added = InventoryAPI.GetItemMatchingCount(f, inventory, id, false) > 0;
                    if (!added)
                    {
                        if (!reg.PendingGrant.IsValid) reg.PendingGrant = ItemsAPI.Create(f, reg.Item, 1, (ItemRarity)WeaponsPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot);
                        added = reg.PendingGrant.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, reg.PendingGrant, NewInventoryItemSource.Loot, false);
                    }
                    if (WeaponsPolicy.LogGrantResult(added, ref reg.GrantFailureSamples))
                        Write("grant starter " + reg.Spec.Key + " confirmed=" + added + " failureSamples=" + reg.GrantFailureSamples +
                            "/" + WeaponsPolicy.GrantFailureSampleLimit + " pending=" + reg.PendingGrant.IsValid);
                    if (added)
                    {
                        reg.GrantChecked = true;
                        reg.PendingGrant = default;
                        _grantedWeapons = WeaponsPolicy.AddGrant(_grantedWeapons, actualName, reg.Spec.Key);
                        Interlocked.Exchange(ref _grantDirty, 1);
                        ++granted;
                    }
                }
                catch (Exception e)
                {
                    ReportError("grant-" + reg.Spec.Key, e);
                }
            }
            if (granted > 0) Write("starter pack granted count=" + granted);
        }

        private static void SaveGrantsIfDirty()
        {
            if (Interlocked.Exchange(ref _grantDirty, 0) == 0 || _grantedEntry == null) return;
            try
            {
                _grantedEntry.Value = _grantedWeapons;
                MelonPreferences.Save();
                Write("granted_weapons saved");
            }
            catch (Exception e)
            {
                ReportError("grant-save", e);
            }
        }
    }
}
