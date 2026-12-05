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
        private static void StockFillmoreTables(Frame f, WeaponSession session, bool addRows)
        {
            long[] ready = addRows
                ? _activeSpecs.Where(s => session.Weapons.ContainsKey(s.ItemGuid)).Select(s => s.ItemGuid).ToArray()
                : Array.Empty<long>();

            ConditionCollection always;
            try { always = UnconditionalStockConditions(f); }
            catch (Exception e) { ReportError("fillmore-conditions", e); return; }

            foreach (var (label, tableGuid) in WeaponsPolicy.FillmoreStockTables)
            {
                try
                {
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

                    Nrfw.FrameWriteGate.PublishStock(table, items, kept.Count);
                    var back = table.Items;
                    if (back == null || back.Length != kept.Count + ready.Length ||
                        (ready.Length > 0 && back[back.Length - 1].Item.ItemData.Id.Value != ready[ready.Length - 1]))
                        throw new InvalidOperationException("Fillmore Items readback failed");

                    Write("fillmore " + label + " table=" + tableGuid + " shipped=" + kept.Count + " weapons=" + ready.Length +
                          (removed > 0 ? " (replaced " + removed + ")" : ""));
                }
                catch (Exception e)
                {
                    ReportError("fillmore-table-" + label, e);
                }
            }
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
            if (session == null || (session.Weapons.Count == 0 && session.DualThrowRune == null)) return;

            if (!Nrfw.FrameWriteGate.Allows(f)) return;
            if (!IsOfflineFrame(f))
            {
                if (!session.CoopSkipLogged)
                {
                    session.CoopSkipLogged = true;
                    Write("multiplayer detected: skipping local Fillmore/Eleanor shelf top-up and grant_character");
                }
                return;
            }

            if (_stockFillmore && !session.StockWritten) { StockFillmoreTables(f, session, true); session.StockWritten = true; }
            if (_stockEleanorRunes && !session.EleanorStockWritten) { StockEleanorRuneTables(f, session, true); session.EleanorStockWritten = true; }
            bool shelfPending = _stockFillmore && session.Weapons.Values.Any(w => w.ViewReady && !w.ShelfChecked);
            bool eleanorShelfPending = _stockEleanorRunes && session.DualThrowRune is { ViewReady: true, ShelfChecked: false };
            bool grantPending = !string.IsNullOrWhiteSpace(_grantCharacter) &&
                (session.Weapons.Values.Any(w => w.ViewReady && !w.GrantChecked) ||
                 session.DualThrowRune is { ViewReady: true, GrantChecked: false });
            if (!shelfPending && !eleanorShelfPending && !grantPending) return;

            var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
            if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(f, hero).IsValid)
            {
                session.HeroFrames = 0;
                return;
            }
            if (session.HeroFrames < WeaponsPolicy.GrantSettleFrames && ++session.HeroFrames < WeaponsPolicy.GrantSettleFrames)
                return;

            if (shelfPending) TopUpFillmoreShelves(f, session);
            if (eleanorShelfPending) TopUpEleanorShelves(f, session);
            if (grantPending) TryGrantStarterPack(f, hero, session);
        }

        private static void TopUpFillmoreShelves(Frame f, WeaponSession session)
        {
            var weapons = session.Weapons.Values.Where(w => w.ViewReady && !w.ShelfChecked).OrderBy(w => w.Spec.Slot).ToArray();
            foreach (var w in weapons) w.ShelfChecked = true;

            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null)
            {
                Write("fillmore shelves SKIP: RuntimeActivity storage missing");
                return;
            }

            foreach (var (label, activityGuid) in WeaponsPolicy.FillmoreRestockActivities)
            {
                try
                {
                    if (!lookup.ContainsKey(activityGuid)) continue;
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = activityGuid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid) continue;
                    if (InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;

                    int had = 0, added = 0, failed = 0;
                    foreach (var reg in weapons)
                    {
                        try
                        {
                            var id = new AssetRefHeroItemData { Id = MakeGuid(reg.Spec.ItemGuid) };
                            if (InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) { ++had; continue; }
                            var item = ItemsAPI.Create(f, reg.Item, 1, (ItemRarity)WeaponsPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot);
                            if (item.IsValid)
                                InventoryAPI.TransferCount(f, shelf, item, 1, NewInventoryItemSource.Loot, true, false, false);
                            if (item.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) { ++added; continue; }
                            ++failed;
                            Write("fillmore " + label + " shelf NOT ADDED " + reg.Spec.Key + " item=" + item.Raw);
                        }
                        catch (Exception e)
                        {
                            ++failed;
                            Write("fillmore " + label + " shelf FAILED " + reg.Spec.Key + ": " + e.GetType().Name + ": " + e.Message);
                        }
                    }
                    Write("fillmore " + label + " shelf=" + shelf.Raw + " had=" + had + " added=" + added + " failed=" + failed);
                }
                catch (Exception e)
                {
                    ReportError("fillmore-shelf-" + label, e);
                }
            }
        }

        private static void StockEleanorRuneTables(Frame f, WeaponSession session, bool addRows)
        {
            bool runeReady = addRows && session?.DualThrowRune != null;
            long runeGuid = NunchakuDualThrowPolicy.RuneItemGuid;

            ConditionCollection always;
            try { always = UnconditionalStockConditions(f); }
            catch (Exception e) { ReportError("eleanor-conditions", e); return; }

            foreach (var (label, tableGuid) in NunchakuDualThrowPolicy.EleanorStockTables)
            {
                try
                {
                    var table = Asset<VendorTableData>(f, tableGuid)
                        ?? throw new InvalidOperationException("Eleanor stock table missing: " + tableGuid);
                    var kept = new List<VendorTableData.VendorTableItem>();
                    int removed = 0;
                    var existing = table.Items;
                    if (existing != null)
                    {
                        for (int k = 0; k < existing.Length; ++k)
                        {
                            var row = existing[k];
                            if (row?.Item != null && row.Item.ItemData.Id.Value == runeGuid)
                                ++removed;
                            else
                                kept.Add(row);
                        }
                    }

                    int extra = runeReady ? 1 : 0;
                    var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + extra);
                    for (int k = 0; k < kept.Count; ++k) items[k] = kept[k];
                    if (runeReady)
                    {
                        items[kept.Count] = new VendorTableData.VendorTableItem
                        {
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = MakeGuid(runeGuid) },
                                Level = 1,
                                Stack = new PersistentStackData { Count = 1 },
                                Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                    }

                    Nrfw.FrameWriteGate.PublishStock(table, items, kept.Count);
                    var back = table.Items;
                    if (back == null || back.Length != kept.Count + extra ||
                        (runeReady && back[back.Length - 1].Item.ItemData.Id.Value != runeGuid))
                        throw new InvalidOperationException("Eleanor Items readback failed");

                    Write("eleanor " + label + " table=" + tableGuid + " shipped=" + kept.Count + " runes=" + extra +
                          (removed > 0 ? " (replaced " + removed + ")" : ""));
                }
                catch (Exception e)
                {
                    ReportError("eleanor-table-" + label, e);
                }
            }
        }

        private static void TopUpEleanorShelves(Frame f, WeaponSession session)
        {
            var rune = session?.DualThrowRune;
            if (rune == null || !rune.ViewReady || rune.ShelfChecked) return;
            rune.ShelfChecked = true;

            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null)
            {
                Write("eleanor shelves SKIP: RuntimeActivity storage missing");
                return;
            }

            var id = new AssetRefHeroItemData { Id = MakeGuid(NunchakuDualThrowPolicy.RuneItemGuid) };
            foreach (var (label, activityGuid) in NunchakuDualThrowPolicy.EleanorRestockActivities)
            {
                try
                {
                    if (!lookup.ContainsKey(activityGuid)) continue;
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = activityGuid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid) continue;
                    if (InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;

                    if (InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0)
                    {
                        Write("eleanor " + label + " shelf=" + shelf.Raw + " had=1 added=0");
                        continue;
                    }

                    var item = ItemsAPI.Create(f, rune.Item, 1, (ItemRarity)WeaponsPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot);
                    if (item.IsValid)
                        InventoryAPI.TransferCount(f, shelf, item, 1, NewInventoryItemSource.Loot, true, false, false);
                    bool ok = item.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0;
                    Write("eleanor " + label + " shelf=" + shelf.Raw + " had=0 added=" + (ok ? 1 : 0) + (ok ? "" : " NOT ADDED"));
                }
                catch (Exception e)
                {
                    ReportError("eleanor-shelf-" + label, e);
                }
            }
        }

        private static void TryGrantStarterPack(Frame f, EntityRef hero, WeaponSession session)
        {
            var pending = session.Weapons.Values.Where(w => w.ViewReady && !w.GrantChecked).OrderBy(w => w.Spec.Slot).ToArray();
            foreach (var w in pending) w.GrantChecked = true;
            var pendingRune = session.DualThrowRune is { ViewReady: true, GrantChecked: false } ? session.DualThrowRune : null;
            if (pendingRune != null) pendingRune.GrantChecked = true;

            string actualName = HeroName(f, hero);
            if (!WeaponsPolicy.IsTargetCharacter(_grantCharacter, actualName)) return;

            int granted = 0;
            foreach (var reg in pending)
            {
                if (WeaponsPolicy.HasGrant(_grantedWeapons, actualName, reg.Spec.Key)) continue;
                try
                {
                    var item = ItemsAPI.Create(f, reg.Item, 1, (ItemRarity)WeaponsPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot);
                    bool added = item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false);
                    Write("grant starter " + reg.Spec.Key + " entity=" + item.Raw + " added=" + added);
                    if (added)
                    {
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

            if (pendingRune != null && !WeaponsPolicy.HasGrant(_grantedWeapons, actualName, NunchakuDualThrowPolicy.RuneKey))
            {
                try
                {
                    var runeItem = ItemsAPI.Create(f, pendingRune.Item, 1, (ItemRarity)WeaponsPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot);
                    bool added = runeItem.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, runeItem, NewInventoryItemSource.Loot, false);
                    Write("grant starter rune " + NunchakuDualThrowPolicy.RuneKey + " entity=" + runeItem.Raw + " added=" + added);
                    if (added)
                    {
                        _grantedWeapons = WeaponsPolicy.AddGrant(_grantedWeapons, actualName, NunchakuDualThrowPolicy.RuneKey);
                        Interlocked.Exchange(ref _grantDirty, 1);
                        ++granted;
                    }
                }
                catch (Exception e)
                {
                    ReportError("grant-" + NunchakuDualThrowPolicy.RuneKey, e);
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
