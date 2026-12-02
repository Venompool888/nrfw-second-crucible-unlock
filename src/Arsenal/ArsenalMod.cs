using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using UnityEngine;
using UnityObject = UnityEngine.Object;

[assembly: MelonInfo(typeof(Arsenal.ArsenalMod), Arsenal.ArsenalCatalog.PluginName, Arsenal.ArsenalCatalog.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Arsenal
{
    // T-047: Unlocks shipped-but-unreleased runes, shield runes, equipment, armor sets, bombs,
    // Lv41 clear gems, and the bleed build system for public build 22928553.
    // All distributed items use their shipped QDB AssetGuids (safe to uninstall without corrupting saves).
    public sealed partial class ArsenalMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private static volatile bool _enabled;
        private static ArsenalConfig _config = new();
        private static long _heroRaw;
        private static int _errorCount, _compatLogs, _runeScreenLogs, _runeScreenErrors;
        private static int _itemCompIdx = -1;
        private static int _weaponCompIdx = -1;

        private static readonly HashSet<IntPtr> PatchedPrefixStorages = new();
        private static readonly HashSet<IntPtr> PatchedPostfixStorages = new();
        private static volatile ArsenalSession _session;

        // Main-menu deferred hooks: installed on the first OnUpdate frame (after all plugins'
        // OnLateInitializeMelon JIT preflights finish, before any world simulation exists).
        private static volatile bool _worldSimSeen;
        private static bool _menuHooksInstalled, _menuHookSkipLogged;
        private static HarmonyLib.Harmony _simHarmony, _menuHarmony;

        // Main-thread caches for item order map and localized ItemNameMsg wrappers.
        private static IntPtr _orderMapPtr;
        private static bool _orderMapFailed;
        private static IntPtr _nameMsgCtxPtr;
        private static readonly Dictionary<long, LocalizedMessage> PatchedNameMsgs = new();
        private static bool _nameMsgFailed, _nameMsgWaitLogged;
        private static ulong _runeScreenWeaponRaw;
        private static int _runeScreenWeaponShieldType;

        private sealed class ArsenalSession
        {
            internal IntPtr Storage;
            internal int HeroFrames;
            internal bool ShelvesDone;
            internal bool CoopSkipLogged;
        }

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWArsenal.log");
            var category = MelonPreferences.CreateCategory("NRFWArsenal", "NRFW Arsenal");
            bool enableShieldRunes = category.CreateEntry("enable_shield_runes", true,
                description: "Enable 11 shield-exclusive runes on matching shields (blocks bows) and stock them at Eleanor.").Value;
            ArsenalBucklerRepair.BoomerangEnabled = category.CreateEntry("enable_buckler_boomerang", true,
                description: "Light-shield throw launches the spinning boomerang projectile (T-087). False: the throw plays as animation only.").Value;
            bool shieldRunesAnyShield = category.CreateEntry("shield_runes_any_shield", false,
                description: "False: match Light/Medium/Great shield tier strictly. True: allow any shield rune on any shield.").Value;
            bool enablePlugRunes = category.CreateEntry("enable_plug_and_play_runes", true,
                description: "Enable 9 unreleased plug-and-play runes (fixes arrow compatibility and frostBlade/curse Focus cost).").Value;
            bool enableWeaponsAndQuivers = category.CreateEntry("enable_weapons_and_quivers", true,
                description: "Enable 4 elemental quivers, 7 high-tier shields, 4 gauntlets, 1 greataxe, 6 bows, and 3 offhand lights at Fillmore.").Value;
            bool enableArmor = category.CreateEntry("enable_armor", true,
                description: "Enable 6 complete 4-piece unreleased armor sets (24 pieces) and 2 loose headpieces at Mira & Meri.").Value;
            bool enableClearGems = category.CreateEntry("enable_clear_gems", true,
                description: "Enable 7 Lv41 clear gems with real enchantments at Eleanor.").Value;
            bool enableBleedSystem = category.CreateEntry("enable_bleed_system", true,
                description: "Enable Chipped/Mottled Spikes at Eleanor and unlock bleed enchantments into the enchantment roll pool.").Value;
            bool enableBombs = category.CreateEntry("enable_bombs", true,
                description: "Enable Blood Bomb and Poison Bomb at Markos.").Value;
            bool enableVendorStocking = category.CreateEntry("enable_vendor_stocking", true,
                description: "Inject enabled items into Sacrament vendor restock tables and top up existing live shelves.").Value;
            string language = category.CreateEntry("text_language", "zh",
                description: "Override text language for unnamed/placeholder runes: zh or en.").Value;
            bool useEnglish = string.Equals(language?.Trim(), "en", StringComparison.OrdinalIgnoreCase);

            _config = new ArsenalConfig(
                EnableShieldRunes: enableShieldRunes,
                ShieldRunesAnyShield: shieldRunesAnyShield,
                EnablePlugAndPlayRunes: enablePlugRunes,
                EnableWeaponsAndQuivers: enableWeaponsAndQuivers,
                EnableArmor: enableArmor,
                EnableClearGems: enableClearGems,
                EnableBleedSystem: enableBleedSystem,
                EnableBombs: enableBombs,
                EnableVendorStocking: enableVendorStocking,
                UseEnglishText: useEnglish);

            try
            {
                ArsenalBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _enabled = false;
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            _simHarmony = new HarmonyLib.Harmony("NRFW.Arsenal.Sim");
            try
            {
                PatchPrefix(_simHarmony, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) }, nameof(BeforeContentInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) }, nameof(AfterContentInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(EndOfFrameSystem), "Update", new[] { typeof(Frame) }, nameof(AfterEndOfFrame), typeof(void));
                PatchPostfix(_simHarmony, typeof(RunesAPI.Weapon), "IsRuneCompatible",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(RuneData) }, nameof(AfterCompatibleByEntity), typeof(bool));
                PatchPostfix(_simHarmony, typeof(RunesAPI.Weapon), "IsRuneCompatible",
                    new[] { typeof(Frame), typeof(WeaponComponent).MakePointerType(), typeof(HeroRuneData) }, nameof(AfterCompatibleByComponent), typeof(bool));
                if (_config.EnableShieldRunes)
                    ArsenalBucklerRepair.InstallHooks(_simHarmony, Write);
                _enabled = true;
                Write("installed " + ArsenalCatalog.Version + "; modules: shieldRunes=" + _config.EnableShieldRunes +
                      "(anyShield=" + _config.ShieldRunesAnyShield + ") plugRunes=" + _config.EnablePlugAndPlayRunes +
                      " weaponsQuivers=" + _config.EnableWeaponsAndQuivers + " armor=" + _config.EnableArmor +
                      " clearGems=" + _config.EnableClearGems + " bleed=" + _config.EnableBleedSystem +
                      " bombs=" + _config.EnableBombs + " shop=" + _config.EnableVendorStocking + " lang=" + (useEnglish ? "en" : "zh"));
            }
            catch (Exception e)
            {
                try { _simHarmony.UnpatchSelf(); } catch { }
                _enabled = false;
                Write("DISABLED sim hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            ArsenalBucklerRepair.ResetRuntimeState();
            Flush();
        }

        public override void OnUpdate()
        {
            if (!_enabled) return;
            CaptureHero();
            TryInstallMenuHooks();
            EnsureItemOrderMap();
            EnsureNameMessages();
            Flush();
        }

        // ---- Deferred main-menu UI/text hooks -----------------------------------------------

        private static void TryInstallMenuHooks()
        {
            if (_menuHooksInstalled) return;
            if (_worldSimSeen)
            {
                if (!_menuHookSkipLogged)
                {
                    _menuHookSkipLogged = true;
                    Write("late menu hooks SKIPPED: world simulation started before first main-menu frame; ItemNameMsg patching still runs on main thread");
                }
                return;
            }

            _menuHooksInstalled = true;
            _menuHarmony = new HarmonyLib.Harmony("NRFW.Arsenal.Menu");
            int ok = 0;
            try
            {
                PatchPostfix(_menuHarmony, typeof(HeroItemDataAsset), "GetName", Type.EmptyTypes, nameof(AfterItemGetName), typeof(string));
                PatchPostfix(_menuHarmony, typeof(HeroItemDataAsset), "GetDescription", Type.EmptyTypes, nameof(AfterItemGetDescription), typeof(string));
                ok += 2;
                Write("menu text hooks installed (deferred)");
            }
            catch (Exception e) { Write("menu text hooks FAILED " + e.GetType().Name + ": " + e.Message); }

            if (_config.EnableShieldRunes)
            {
                try
                {
                    PatchPostfix(_menuHarmony, typeof(RuneScreen.__c__DisplayClass160_0), "_OnAsyncRequestsAreCompleted_b__0",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterRuneScreenFilter), typeof(bool));
                    ++ok;
                    Write("rune screen shield filter hook installed (deferred)");
                }
                catch (Exception e) { Write("rune screen shield filter hook FAILED " + e.GetType().Name + ": " + e.Message); }
            }
            Write("deferred menu hooks active=" + ok);
        }

        // ---- Simulation content init (Prefix: before ExportRandomAssets; Postfix: tables & RuneData) ----

        private static void BeforeContentInit(Frame __0)
        {
            _worldSimSeen = true;
            if (!_enabled || __0 == null) return;
            try
            {
                var storage = __0.InstanceDataStorage;
                if (storage == null || !PatchedPrefixStorages.Add(storage.Pointer)) return;

                if (_config.EnableShieldRunes) PatchShieldRuneTemplates(__0);
                if (_config.EnablePlugAndPlayRunes) PatchPlugAndPlayRuneTemplates(__0);
                PatchEquipmentAndConsumableTemplates(__0);
                if (_config.EnableBleedSystem) PatchBleedEnchantments(__0);
            }
            catch (Exception e) { Error("content-init-prefix", e); }
        }

        private static void AfterContentInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            // T-087 Round 3: register the buckler projectile clone in the native EntityData slot (or remove
            // the throw's ProjectileEvent) on EVERY OnInit, before the per-storage gate and with its own
            // error isolation, so nothing below can skip it.
            if (_config.EnableShieldRunes) ArsenalBucklerRepair.EnsureSimulationReady(__0);
            try
            {
                var storage = __0.InstanceDataStorage;
                if (storage == null || !PatchedPostfixStorages.Add(storage.Pointer)) return;

                if (_config.EnableShieldRunes) SyncShieldRuneData(__0);
                if (_config.EnablePlugAndPlayRunes) SyncPlugAndPlayRuneData(__0);
                if (_config.EnableVendorStocking) StockAllVendorTables(__0);

                _session = new ArsenalSession { Storage = storage.Pointer };
                Write("session initialized storage=" + storage.Pointer);
            }
            catch (Exception e) { Error("content-init-postfix", e); }
        }

        private static void PatchShieldRuneTemplates(Frame f)
        {
            int ok = 0;
            var emptyClasses = new Il2CppStructArray<WeaponClass>(0);
            foreach (var spec in ArsenalCatalog.ShieldRunes)
            {
                var rune = Asset<HeroRuneData>(f, spec.ItemGuid);
                if (rune == null) { Write("WARN missing shield rune HeroRuneData: " + spec.Key + " " + spec.ItemGuid); continue; }
                rune.ThomasApproved = true;
                rune.CanBeDropped = true;
                rune.CanBeSold = true;
                // Clear shipped Bow/Greatbow [20,21] classes so bows never accept shield runes anywhere.
                rune.CompatibleClasses = emptyClasses;
                ++ok;
            }
            Write("shield-runes prefix patched=" + ok + "/" + ArsenalCatalog.ShieldRunes.Length);
            ArsenalActionRepair.PatchGreatshieldActionTimelines(f);
            ArsenalBucklerRepair.RepairBucklerAndThrowRunes(f);
        }

        private static void SyncShieldRuneData(Frame f)
        {
            int synced = 0;
            var emptyClasses = new Il2CppStructArray<WeaponClass>(0);
            foreach (var spec in ArsenalCatalog.ShieldRunes)
            {
                var runeRef = RunesAPI.GetRune(f, ItemRef(spec.ItemGuid));
                if (runeRef.IsDefault) continue;
                var runeData = runeRef.Get(f);
                if (runeData == null) continue;
                runeData.CompatibleClasses = emptyClasses;
                ++synced;
            }
            Write("shield-runes RuneData synced=" + synced + "/" + ArsenalCatalog.ShieldRunes.Length);
        }

        private static void PatchPlugAndPlayRuneTemplates(Frame f)
        {
            int ok = 0, costFixed = 0, classFixed = 0;
            foreach (var spec in ArsenalCatalog.PlugAndPlayRunes)
            {
                var rune = Asset<HeroRuneData>(f, spec.ItemGuid);
                if (rune == null) { Write("WARN missing plug-and-play rune: " + spec.Key + " " + spec.ItemGuid); continue; }
                rune.ThomasApproved = true;
                rune.CanBeDropped = true;
                rune.CanBeSold = true;
                if (spec.CompatibleClassesOverride != null)
                {
                    var arr = new Il2CppStructArray<WeaponClass>(spec.CompatibleClassesOverride.Length);
                    for (int i = 0; i < spec.CompatibleClassesOverride.Length; ++i)
                        arr[i] = (WeaponClass)spec.CompatibleClassesOverride[i];
                    rune.CompatibleClasses = arr;
                    ++classFixed;
                }
                if (spec.FocusCostOverride > 0 && PatchActionFocusCost(f, spec.ActionGuid, spec.FocusCostOverride, spec.Key))
                    ++costFixed;
                ++ok;
            }
            Write("plug-and-play runes prefix patched=" + ok + "/" + ArsenalCatalog.PlugAndPlayRunes.Length +
                  " classFixed=" + classFixed + " costFixed=" + costFixed);
        }

        private static void SyncPlugAndPlayRuneData(Frame f)
        {
            int synced = 0;
            foreach (var spec in ArsenalCatalog.PlugAndPlayRunes)
            {
                if (spec.CompatibleClassesOverride == null) continue;
                var runeRef = RunesAPI.GetRune(f, ItemRef(spec.ItemGuid));
                if (runeRef.IsDefault) continue;
                var runeData = runeRef.Get(f);
                if (runeData == null) continue;
                var arr = new Il2CppStructArray<WeaponClass>(spec.CompatibleClassesOverride.Length);
                for (int i = 0; i < spec.CompatibleClassesOverride.Length; ++i)
                    arr[i] = (WeaponClass)spec.CompatibleClassesOverride[i];
                runeData.CompatibleClasses = arr;
                ++synced;
            }
            Write("plug-and-play RuneData class overrides synced=" + synced);
        }

        // frostBlade (1102237979709974304) and curse (2463194052022102660) shipped with Cost.Costs=[] and their Focus cost
        // inside AdditionalCost. Move AdditionalCost into Cost with the desired Focus amount and clear AdditionalCost.
        private static bool PatchActionFocusCost(Frame f, long actionGuid, int focusAmount, string label)
        {
            var action = Asset<ActionData>(f, actionGuid);
            if (action == null) { Write("WARN missing ActionData for focus cost fix: " + label + " " + actionGuid); return false; }
            var currentCost = action.Cost;
            if (currentCost?.Costs != null && currentCost.Costs.Length > 0)
            {
                Write("focus-cost " + label + " already has Cost.Costs=" + currentCost.Costs.Length + " (kept)");
                return false;
            }
            var source = action.AdditionalCost;
            var helpers = source?.Costs;
            if (helpers == null || helpers.Length == 0 || helpers[0]?.Entries == null || helpers[0].Entries.Count == 0)
            {
                Write("WARN focus-cost " + label + " AdditionalCost empty; cannot move without template");
                return false;
            }
            var helper = helpers[0];
            helper.Resource = Il2Cpp.ResourceType.Focus;
            var entry = helper.Entries[0];
            entry.Mode = CostMode.Flat;
            entry.Amount = new FP { RawValue = (long)focusAmount << 16 };
            helper.Entries[0] = entry;
            action.Cost = source;
            action.AdditionalCost = new MultiHeroActionCostHelper { Costs = new Il2CppReferenceArray<HeroActionCostHelper>(0) };
            Write("focus-cost " + label + " action=" + actionGuid + " moved AdditionalCost -> Cost Focus=" + focusAmount);
            return true;
        }

        private static void PatchEquipmentAndConsumableTemplates(Frame f)
        {
            int enabledCount = 0, patched = 0;
            foreach (var item in ArsenalCatalog.EquipmentAndConsumables)
            {
                if (!ArsenalPolicy.IsModuleEnabled(item.Module, _config)) continue;
                ++enabledCount;
                var data = Asset<HeroItemData>(f, item.ItemGuid);
                if (data == null) { Write("WARN missing HeroItemData: " + item.Key + " " + item.ItemGuid); continue; }
                data.ThomasApproved = true;
                data.CanBeDropped = true;
                data.CanBeSold = true;
                ++patched;
            }
            Write("equipment/consumables prefix patched=" + patched + "/" + enabledCount);
        }

        private static void PatchBleedEnchantments(Frame f)
        {
            int ok = 0;
            foreach (var spec in ArsenalCatalog.BleedEnchantments)
            {
                var ench = Asset<EnchantmentData>(f, spec.EnchantmentGuid);
                if (ench == null) { Write("WARN missing EnchantmentData: " + spec.Key + " " + spec.EnchantmentGuid); continue; }
                ench.ItemType = (EnchantableItemType)spec.TargetItemTypeMask;
                ench.DropLevel = spec.DropLevel;
                ench.DropFrequency = new FP { RawValue = 1L << 16 };
                ++ok;
            }
            Write("bleed enchantments unlocked=" + ok + "/" + ArsenalCatalog.BleedEnchantments.Length);
        }

        // ---- Dual-layer Sacrament vendor stocking -------------------------------------------

        private static void StockAllVendorTables(Frame f)
        {
            ConditionCollection always;
            try { always = UnconditionalStockConditions(f); }
            catch (Exception e) { Error("vendor-template", e); return; }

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
                                    Stack = new PersistentStackData { Count = entry.Count },
                                    Durability = new PersistentDurabilityData { Durability = 100 },
                                },
                                Conditions = always,
                            };
                        }
                        table.Items = items;
                        Write("vendor-table " + vendor.Key + " L" + level + " table=" + tableGuid +
                              " kept=" + kept.Count + " added=" + entries.Count +
                              (removed > 0 ? " replaced=" + removed : ""));
                    }
                    catch (Exception e) { Error("vendor-table-" + vendor.Key + "-L" + level, e); }
                }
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

        private static void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || !_config.EnableVendorStocking || __0 == null || !__0.IsVerified) return;
            var session = _session;
            if (session == null || session.ShelvesDone || __0.InstanceDataStorage?.Pointer != session.Storage) return;

            try
            {
                bool offline = true;
                try { offline = __0.Game == null || __0.Game.IsOffline; } catch { }
                if (!offline)
                {
                    if (!session.CoopSkipLogged)
                    {
                        session.CoopSkipLogged = true;
                        Write("live shelf top-up skipped in multiplayer (restock tables remain active)");
                    }
                    return;
                }

                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
                if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(__0, hero).IsValid) { session.HeroFrames = 0; return; }
                if (++session.HeroFrames < ArsenalPolicy.ShelfSettleFrames) return;

                session.ShelvesDone = true;
                StockLiveVendorShelves(__0);
            }
            catch (Exception e) { Error("end-of-frame", e); }
        }

        private static void StockLiveVendorShelves(Frame f)
        {
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null) { Write("live shelves SKIP: RuntimeActivity storage missing"); return; }

            foreach (var vendor in ArsenalCatalog.Vendors)
            {
                var entries = ArsenalPolicy.GetVendorItems(vendor.Bucket, _config);
                if (entries.Count == 0) continue;
                foreach (var (level, activityGuid) in vendor.RestockActivities)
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
                                var itemData = Asset<HeroItemData>(f, entry.ItemGuid);
                                if (itemData == null) { ++failed; continue; }
                                var created = ItemsAPI.Create(f, itemData, entry.Count, ItemRarity.White, NewInventoryItemSource.Loot);
                                if (created.IsValid)
                                    InventoryAPI.TransferCount(f, shelf, created, entry.Count, NewInventoryItemSource.Loot, true, false, false);
                                if (created.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) ++added;
                                else ++failed;
                            }
                            catch (Exception e)
                            {
                                ++failed;
                                Error("shelf-" + vendor.Key + "-" + entry.Key, e);
                            }
                        }
                        Write("live-shelf " + vendor.Key + " L" + level + " shelf=" + shelf.Raw +
                              " had=" + had + " added=" + added + " failed=" + failed);
                    }
                    catch (Exception e) { Error("live-shelf-" + vendor.Key + "-L" + level, e); }
                }
            }
        }

        // ---- Non-generic IL2CPP-safe component pointer lookup -------------------------------

        private static int ResolveCompIdx(ref int cached, string name)
        {
            if (cached > 0) return cached;
            int idx = ComponentTypeId.GetComponentIndex(name);
            if (idx > 0) cached = idx;
            return idx;
        }

        private static unsafe T* TryGetCompPtr<T>(Frame f, EntityRef entity, ref int cachedIdx, string name) where T : unmanaged
        {
            if (f == null || !entity.IsValid) return null;
            int idx = ResolveCompIdx(ref cachedIdx, name);
            if (idx <= 0 || !f.Has(entity, idx)) return null;
            return (T*)f.GetPointer(entity, idx);
        }

        // ---- Shield Rune Compatibility (RunesAPI.Weapon.IsRuneCompatible + RuneScreen filter) ----

        private static unsafe int ResolveShieldTypeFromEntity(Frame f, EntityRef weaponEntity)
        {
            var itemComp = TryGetCompPtr<ItemComponent>(f, weaponEntity, ref _itemCompIdx, "ItemComponent");
            if (itemComp == null) return ArsenalCatalog.ShieldTypeNone;
            var data = Asset<HeroItemData>(f, itemComp->Data.Id.Value);
            return data == null ? ArsenalCatalog.ShieldTypeNone : (int)data.ItemType.ShieldType;
        }

        private static unsafe int ResolveShieldTypeFromComponent(Frame f, WeaponComponent* wc)
        {
            if (f == null || wc == null || wc->ArmamentIdx.IsDefault) return ArsenalCatalog.ShieldTypeNone;
            var armament = wc->ArmamentIdx.Get(f);
            var weapons = armament?.Weapons;
            if (weapons == null || weapons.Count == 0) return ArsenalCatalog.ShieldTypeNone;
            var data = Asset<HeroItemData>(f, weapons[0].Id.Value);
            return data == null ? ArsenalCatalog.ShieldTypeNone : (int)data.ItemType.ShieldType;
        }

        private static unsafe void AfterCompatibleByEntity(Frame __0, EntityRef __1, RuneData __2, ref bool __result)
        {
            if (!_enabled || !_config.EnableShieldRunes || __0 == null || __2 == null) return;
            try
            {
                long runeGuid = __2.Guid.Value;
                if (!ArsenalPolicy.IsShieldRune(runeGuid)) return;
                var wc = TryGetCompPtr<WeaponComponent>(__0, __1, ref _weaponCompIdx, "WeaponComponent");
                int weaponClass = wc != null
                    ? (int)wc->Class
                    : ArsenalCatalog.WeaponClassNone;
                int shieldType = ResolveShieldTypeFromEntity(__0, __1);
                if (ArsenalPolicy.TryEvaluateRuneCompatibility(runeGuid, weaponClass, shieldType,
                        _config.EnableShieldRunes, _config.ShieldRunesAnyShield, out bool compatible))
                {
                    __result = compatible;
                    if (compatible && Interlocked.Increment(ref _compatLogs) <= 16)
                        Write("shield-rune ALLOW entity=" + __1.Raw + " shieldType=" + shieldType + " rune=" + runeGuid);
                }
            }
            catch (Exception e) { Error("compat-entity", e); }
        }

        private static unsafe void AfterCompatibleByComponent(Frame __0, WeaponComponent* __1, HeroRuneData __2, ref bool __result)
        {
            if (!_enabled || !_config.EnableShieldRunes || __0 == null || __1 == null || __2 == null) return;
            try
            {
                long runeGuid = __2.Guid.Value;
                if (!ArsenalPolicy.IsShieldRune(runeGuid)) return;
                int weaponClass = (int)__1->Class;
                int shieldType = weaponClass == ArsenalCatalog.WeaponClassNone
                    ? ResolveShieldTypeFromComponent(__0, __1)
                    : ArsenalCatalog.ShieldTypeNone;
                if (ArsenalPolicy.TryEvaluateRuneCompatibility(runeGuid, weaponClass, shieldType,
                        _config.EnableShieldRunes, _config.ShieldRunesAnyShield, out bool compatible))
                {
                    __result = compatible;
                    if (compatible && Interlocked.Increment(ref _compatLogs) <= 16)
                        Write("shield-rune ALLOW component shieldType=" + shieldType + " rune=" + runeGuid);
                }
            }
            catch (Exception e) { Error("compat-component", e); }
        }

        private static long ResolveItemGuidSafe(Frame f, EntityRef item)
        {
            if (!item.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(item, f)) return 0;
            var attachments = ItemsAPI.GetAttachments(f, item);
            return attachments == null ? 0 : attachments.OldItemId.Id.Value;
        }

        private static void AfterRuneScreenFilter(RuneScreen.__c__DisplayClass160_0 __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_enabled || !_config.EnableShieldRunes || __instance == null || __0 == null) return;
            try
            {
                var screen = __instance.__4__this;
                if (screen == null || screen.InspectingUtility) return;
                var slot = screen.SelectedWeapon;
                if (slot == null) return;
                var weapon = slot.Item.Entity;
                if (!weapon.IsValid) return;

                long runeGuid = ResolveItemGuidSafe(__0, __1);
                if (runeGuid == 0 || !ArsenalPolicy.IsShieldRune(runeGuid)) return;

                if (weapon.Raw != _runeScreenWeaponRaw)
                {
                    _runeScreenWeaponShieldType = ResolveShieldTypeFromEntity(__0, weapon);
                    _runeScreenWeaponRaw = weapon.Raw;
                }
                int shieldType = _runeScreenWeaponShieldType;
                if (!ArsenalPolicy.IsShieldRuneCompatible(runeGuid, shieldType, _config.ShieldRunesAnyShield))
                {
                    __result = false;
                    return;
                }
                var runeRef = RunesAPI.GetRune(__0, ItemRef(runeGuid));
                if (runeRef.IsDefault || RunesAPI.Weapon.TryFindRune(__0, weapon, runeRef, out _))
                {
                    __result = false;
                    return;
                }
                __result = true;
                if (Interlocked.Increment(ref _runeScreenLogs) <= 16)
                    Write("rune-screen ALLOW shield rune=" + runeGuid + " on shieldType=" + shieldType);
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref _runeScreenErrors) <= 5)
                    Write("rune-screen filter ERROR " + e.GetType().Name + ": " + e.Message);
            }
        }

        // ---- Main-thread UI helpers: sorting map + localized ItemNameMsg & GetName/GetDescription ----

        private static void EnsureItemOrderMap()
        {
            if (_orderMapFailed) return;
            try
            {
                var map = InventoryHelper.s_hierarchicalItemTypeMap;
                if (map == null || map.Pointer == _orderMapPtr) return;
                int fallbackOrder = map.TryGetValue(ItemRef(ArsenalCatalog.ReleasedHealRuneGuid), out int order) ? order : map.Count;
                int added = 0;
                foreach (var entry in ArsenalPolicy.GetAllShoppableItems())
                {
                    var key = ItemRef(entry.ItemGuid);
                    if (map.ContainsKey(key)) continue;
                    map[key] = fallbackOrder;
                    ++added;
                }
                _orderMapPtr = map.Pointer;
                if (added > 0) Write("item-order map backfilled=" + added + " entries (total=" + map.Count + ")");
            }
            catch (Exception e)
            {
                _orderMapFailed = true;
                Write("item-order map FAILED " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void EnsureNameMessages()
        {
            if (_nameMsgFailed) return;
            var targets = ArsenalPolicy.GetAllNameMsgTargets(_config);
            if (targets.Count == 0) return;

            var ctx = Il2CppMoon.Forsaken.Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
            if (ctx == null || ctx.m_loadedWrappers == null) return;
            if (ctx.Pointer != _nameMsgCtxPtr)
            {
                _nameMsgCtxPtr = ctx.Pointer;
                PatchedNameMsgs.Clear();
                _nameMsgWaitLogged = false;
            }
            if (PatchedNameMsgs.Count >= targets.Count) return;

            try
            {
                if (!ctx.TryFindWrapperImpl(Guid(ArsenalCatalog.LocalizedMsgTemplateItemGuid), out var tplBase, true) ||
                    tplBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg == null)
                {
                    if (!_nameMsgWaitLogged)
                    {
                        _nameMsgWaitLogged = true;
                        Write("name-msg waiting for LocalizedMessage template wrapper");
                    }
                    return;
                }
                var template = tplBase.TryCast<HeroItemDataAsset>().ItemNameMsg;
                int updated = 0;
                foreach (var (itemGuid, key, nameZh, nameEn) in targets)
                {
                    if (PatchedNameMsgs.ContainsKey(itemGuid)) continue;
                    if (!ctx.TryFindWrapperImpl(Guid(itemGuid), out var wrapperBase, true)) continue;
                    var wrapper = wrapperBase?.TryCast<HeroItemDataAsset>();
                    if (wrapper == null) continue;

                    var msg = UnityObject.Instantiate(template);
                    if (msg == null) throw new InvalidOperationException("LocalizedMessage clone failed");
                    msg.hideFlags = HideFlags.DontSave;
                    msg.Id = "nrfw.arsenal." + key + ".Name";
                    string zh = _config.UseEnglishText ? nameEn : nameZh;
                    msg.English = nameEn;
                    msg.SimplifiedChinese = zh;
                    msg.TraditionalChinese = zh;
                    msg.French = nameEn; msg.Italian = nameEn; msg.German = nameEn; msg.Spanish = nameEn;
                    msg.BrazilianPortuguese = nameEn; msg.Korean = nameEn; msg.Russian = nameEn;
                    msg.Japanese = nameEn; msg.Polish = nameEn;
                    wrapper.ItemNameMsg = msg;
                    wrapper.name = zh;
                    PatchedNameMsgs[itemGuid] = msg;
                    ++updated;
                }
                if (updated > 0)
                    Write("name-msg patched=" + updated + " (total=" + PatchedNameMsgs.Count + "/" + targets.Count + ")");
            }
            catch (Exception e)
            {
                _nameMsgFailed = true;
                Write("name-msg FAILED " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void AfterItemGetName(HeroItemDataAsset __instance, ref string __result)
        {
            if (!_enabled || __instance == null) return;
            try
            {
                if (ArsenalPolicy.TryGetTextOverride(__instance.AssetGuid.Value, _config.UseEnglishText, _config, out string name, out _) &&
                    !string.IsNullOrEmpty(name))
                    __result = name;
            }
            catch (Exception e) { Error("GetName", e); }
        }

        private static void AfterItemGetDescription(HeroItemDataAsset __instance, ref string __result)
        {
            if (!_enabled || __instance == null) return;
            try
            {
                if (ArsenalPolicy.TryGetTextOverride(__instance.AssetGuid.Value, _config.UseEnglishText, _config, out _, out string desc) &&
                    !string.IsNullOrEmpty(desc))
                    __result = desc;
            }
            catch (Exception e) { Error("GetDescription", e); }
        }

        // ---- Infrastructure helpers ---------------------------------------------------------

        private static void CaptureHero()
        {
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                long previous = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)previous) != raw && raw != 0) Write("hero bound=" + raw);
            }
            catch (Exception e) { Error("hero", e); }
        }

        private static AssetGuid Guid(long value) => new AssetGuid { Value = value };
        private static AssetRefHeroItemData ItemRef(long value) => new AssetRefHeroItemData { Id = Guid(value) };
        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(Guid(guid))?.TryCast<T>();

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns)
        {
            var method = FindMethod(type, name, args, returns);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(ArsenalMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns)
        {
            var method = FindMethod(type, name, args, returns);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(ArsenalMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static MethodInfo FindMethod(Type type, string name, Type[] args, Type returns)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static void Error(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _errorCount) <= 20)
                Write("ERROR[" + stage + "] " + e.GetType().Name + ": " + e.Message);
        }

        internal static void WriteLog(string line) => Write(line);
        private static void Write(string line) =>
            PendingLogs.Enqueue("[" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] " + line);

        private static void Flush()
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                var batch = new List<string>();
                while (PendingLogs.TryDequeue(out string line)) batch.Add(line);
                if (batch.Count > 0) File.AppendAllLines(_logPath, batch);
            }
            catch { }
        }
    }
}
