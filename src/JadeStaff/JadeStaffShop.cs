#nullable enable
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using Nrfw;

namespace NRFWJadeStaff
{
    internal static class JadeStaffShop
    {
        internal static void TickShopAndGrants(Frame f, JadeStaffRegistry.RegistrySession session)
        {
            if (session.WeaponItem == null || !FrameWriteGate.Allows(f)) return;

            if (!JadeStaffMod.IsOfflineFrame(f))
            {
                if (!session.CoopSkipLogged)
                {
                    session.CoopSkipLogged = true;
                    JadeStaffMod.Write("multiplayer detected: skipping Fillmore stocking and starter_grant");
                }
                return;
            }

            if (JadeStaffMod.StockFillmoreEnabled && !session.StockWritten)
            {
                StockFillmoreTables(f, addWeapon: true);
                session.StockWritten = true;
            }

            bool shelfPending = JadeStaffMod.StockFillmoreEnabled && session.WeaponViewReady && !session.ShelfChecked;
            bool grantPending = !string.IsNullOrWhiteSpace(JadeStaffMod.ConfiguredStarterGrant) &&
                                session.WeaponViewReady && !session.GrantChecked;
            if (!shelfPending && !grantPending) return;

            var hero = new EntityRef { Raw = JadeStaffMod.BoundHeroRaw };
            if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(f, hero).IsValid)
            {
                session.HeroFrames = 0;
                return;
            }
            if (session.HeroFrames < JadeStaffPolicy.GrantSettleFrames &&
                ++session.HeroFrames < JadeStaffPolicy.GrantSettleFrames)
                return;

            if (shelfPending) TopUpFillmoreShelves(f, session);
            if (grantPending) TryGrantStarterWeapon(f, hero, session);
        }

        internal static void SaveGrantsIfDirty() => JadeStaffMod.PersistGrantsIfDirty();

        private static void StockFillmoreTables(Frame f, bool addWeapon)
        {
            ConditionCollection always;
            try { always = UnconditionalStockConditions(f); }
            catch (Exception e) { JadeStaffMod.ReportError("fillmore-conditions", e); return; }

            foreach (var (label, tableGuid) in JadeStaffPolicy.FillmoreStockTables)
            {
                try
                {
                    var table = JadeStaffMod.ResolveAsset<VendorTableData>(f, tableGuid)
                        ?? throw new InvalidOperationException("Fillmore stock table missing: " + tableGuid);

                    var kept = new List<VendorTableData.VendorTableItem>();
                    var existing = table.Items;
                    if (existing != null)
                    {
                        for (int i = 0; i < existing.Length; ++i)
                        {
                            var row = existing[i];
                            if (row == null) continue;
                            if (row.Item != null && JadeStaffPolicy.IsManagedItemGuid(row.Item.ItemData.Id.Value))
                                continue;
                            kept.Add(row);
                        }
                    }

                    int addCount = addWeapon ? 1 : 0;
                    var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + addCount);
                    for (int i = 0; i < kept.Count; ++i) items[i] = kept[i];
                    if (addWeapon)
                    {
                        items[kept.Count] = new VendorTableData.VendorTableItem
                        {
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.WeaponItemGuid) },
                                Rarity = (ItemRarity)JadeStaffPolicy.GrantedWeaponRarity,
                                Level = 1,
                                Stack = new PersistentStackData { Count = 1 },
                                Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                    }

                    FrameWriteGate.PublishStock(table, items, kept.Count);
                    JadeStaffMod.Write("fillmore " + label + " table=" + tableGuid + " shipped=" + kept.Count + " jadeStaff=" + addCount);
                }
                catch (Exception e)
                {
                    JadeStaffMod.ReportError("fillmore-table-" + label, e);
                }
            }
        }

        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = JadeStaffMod.ResolveAsset<VendorTableData>(f, JadeStaffPolicy.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppReferenceArray<T>? a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) +
                       N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0)
                throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }

        private static void TopUpFillmoreShelves(Frame f, JadeStaffRegistry.RegistrySession session)
        {
            session.ShelfChecked = true;
            var weapon = session.WeaponItem;
            if (weapon == null) return;

            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (storage == null || lookup == null) return;

            var itemId = new AssetRefHeroItemData { Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.WeaponItemGuid) };
            foreach (var (label, activityGuid) in JadeStaffPolicy.FillmoreRestockActivities)
            {
                try
                {
                    if (!lookup.ContainsKey(activityGuid)) continue;
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = activityGuid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid || InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;

                    if (InventoryAPI.GetItemMatchingCount(f, shelf, itemId, false) > 0) continue;
                    var item = ItemsAPI.Create(f, weapon, 1, (ItemRarity)JadeStaffPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot);
                    if (item.IsValid)
                    {
                        JadeBonusRunes.InitStaticRuneSlotsOnWeaponEntity(f, item);
                        InventoryAPI.TransferCount(f, shelf, item, 1, NewInventoryItemSource.Loot, true, false, false);
                    }
                    bool added = item.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, itemId, false) > 0;
                    JadeStaffMod.Write("fillmore " + label + " shelf=" + shelf.Raw + " jadeStaffAdded=" + added + " rarity=Gold");
                }
                catch (Exception e)
                {
                    JadeStaffMod.ReportError("fillmore-shelf-" + label, e);
                }
            }
        }

        private static void TryGrantStarterWeapon(Frame f, EntityRef hero, JadeStaffRegistry.RegistrySession session)
        {
            session.GrantChecked = true;
            var weapon = session.WeaponItem;
            if (weapon == null) return;

            string actualName = HeroName(f, hero);
            if (string.IsNullOrWhiteSpace(actualName)) return;

            string configured = JadeStaffMod.ConfiguredStarterGrant;
            bool matchAll = string.Equals(configured, "*", StringComparison.Ordinal) ||
                            string.Equals(configured, "all", StringComparison.OrdinalIgnoreCase);
            if (!matchAll && !JadeStaffPolicy.IsTargetCharacter(configured, actualName))
                return;

            string granted = JadeStaffMod.GetGrantedCharacters();
            if (JadeStaffPolicy.HasGrant(granted, actualName, JadeStaffPolicy.WeaponGrantKey))
                return;

            try
            {
                var itemId = new AssetRefHeroItemData { Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.WeaponItemGuid) };
                var heroInv = InventoryAPI.GetInventoryEntity(f, hero);
                bool alreadyInBag = heroInv.IsValid && InventoryAPI.GetItemMatchingCount(f, heroInv, itemId, false) > 0;
                bool alreadyEquipped = false;
                var mainhand = EquipmentAPI.GetEquippedMainhand(f, hero);
                if (mainhand.IsValid)
                {
                    var equippedArm = ArmamentAPI.TryGetRuntimeArmament(f, mainhand);
                    alreadyEquipped = equippedArm != null && equippedArm.Id.Value == JadeStaffPolicy.ArmamentGuid;
                }

                if (alreadyInBag || alreadyEquipped)
                {
                    JadeStaffMod.RecordGrantCharacter(JadeStaffPolicy.AddGrant(granted, actualName, JadeStaffPolicy.WeaponGrantKey));
                    JadeStaffMod.Write("starter grant skipped (already owned bag=" + alreadyInBag + " equipped=" + alreadyEquipped + ")");
                    return;
                }

                var item = ItemsAPI.Create(f, weapon, 1, (ItemRarity)JadeStaffPolicy.GrantedWeaponRarity, NewInventoryItemSource.Loot);
                bool runesInit = item.IsValid && JadeBonusRunes.InitStaticRuneSlotsOnWeaponEntity(f, item);
                bool added = item.IsValid &&
                             InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false);
                JadeStaffMod.Write("starter grant jadeStaff entity=" + item.Raw + " added=" + added +
                                   " rarity=Gold staticRunesInit=" + runesInit);
                if (added)
                    JadeStaffMod.RecordGrantCharacter(JadeStaffPolicy.AddGrant(granted, actualName, JadeStaffPolicy.WeaponGrantKey));
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("starter-grant", e);
            }
        }

        private static string HeroName(Frame f, EntityRef hero)
        {
            try
            {
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference character))
                    return SavesAPIReferenceExtensions.GetName(character, f) ?? "";
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("hero-name", e);
            }
            return "";
        }
    }
}
