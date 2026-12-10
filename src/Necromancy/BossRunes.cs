using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Playmode;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private const long RaiseMinionActionGuid = NecromancyPolicy.RaiseMinionAction;
        private static BossRuneRule[] _bossRules = Array.Empty<BossRuneRule>();
        private static HashSet<long> _bossActions = new();
        private static HashSet<long> _bossItemGuids = new();
        private static readonly List<(VendorTableData Table, List<VendorTableData.VendorTableItem> Added)> BossShopStock = new();
        private static readonly HashSet<IntPtr> BossStorages = new();
        private static volatile BossSession _bossSession;
        private static bool _bossEnabled, _bossEnglish, _bossAnyWeapon, _bossShop;
        private static MelonPreferences_Entry<string> _bossGrantedEntry;
        private static volatile string _bossGranted;
        private static int _bossGrantDirty, _bossErrors;
        private static string _bossIconDirectory;
        private static string _bossTomeCharacter = "";
        private static HarmonyLib.Harmony _bossHarmony;
        private static bool _bossTextHooked;
        private static int _dupRaiseActionViewLogs;

        // Late hooks (Boss names, Codex parry, rune screen) are installed once, from the main thread, while the game
        // sits in the main menu: after other mods' startup JIT work (view classes patched at launch crashed 0.18.0/0.18.1)
        // and before any world simulation exists. Installing a native detour briefly freezes the other threads and
        // moves any that stand in a hook trampoline. 0.22.0-t025.2 installed these when the Codex view became ready,
        // about 1 s into world loading, while the simulation thread was inside CrucibleUnlock's StatsComponent.GetStat
        // trampoline for every spawned NPC; it was moved back to GetStat+5 under the 5-byte patch and died with an
        // illegal instruction (0xC000001D, twice, same address). So: never during a world, at most one attempt.
        private static readonly Stopwatch _menuHookClock = new();
        private static volatile bool _worldSimSeen;
        private static bool _menuHookSkipLogged;

        // Simulation thread, when a world creates its systems. Hooks not installed by then stay off for this run.
        private static void MarkWorldSimulationStarted() => _worldSimSeen = true;

        // Main thread, every OnUpdate.
        private static void TryInstallMenuHooks()
        {
            if (_bossTextHooked || _bossHarmony == null) return;
            if (_worldSimSeen)
            {
                if (!_menuHookSkipLogged)
                {
                    _menuHookSkipLogged = true;
                    Write("late hooks SKIPPED: a world started before the main-menu install window (" +
                        BossRunePolicy.MenuHookDelaySeconds + " s after start); Boss names, Codex parry and the rune-screen unlock stay off until the game restarts");
                }
                return;
            }
            if (!_menuHookClock.IsRunning) { _menuHookClock.Start(); return; }
            if (_menuHookClock.Elapsed.TotalSeconds < BossRunePolicy.MenuHookDelaySeconds) return;
            Write("late hooks installing at main menu (no world simulation)");
            EnsureBossTextHooks();
        }

        // One attempt; each group fails on its own.
        private static void EnsureBossTextHooks()
        {
            if (_bossTextHooked || _bossHarmony == null) return;
            _bossTextHooked = true;
            try
            {
                Patch(_bossHarmony, typeof(HeroItemDataAsset), "GetName", Type.EmptyTypes, nameof(AfterBossName), typeof(string));
                Patch(_bossHarmony, typeof(HeroItemDataAsset), "GetDescription", Type.EmptyTypes, nameof(AfterBossDescription), typeof(string));
                Write("boss-runes text hooks installed (deferred)");
            }
            catch (Exception e) { Write("boss-runes text hooks FAILED " + e.GetType().Name + ": " + e.Message); }
            try
            {
                PatchPrefix(_bossHarmony, typeof(ParryActionView), "OnStartView", Type.EmptyTypes, nameof(BeforeCodexParryStart), typeof(void));
                Write("codex parry hook installed (deferred)");
            }
            catch (Exception e) { Write("codex parry hook FAILED " + e.GetType().Name + ": " + e.Message); }
            try
            {
                PatchPrefix(_bossHarmony, typeof(Il2CppMoon.Forsaken.EntityView), "RegisterActionView", new[] { typeof(ActionView) }, nameof(BeforeEntityRegisterActionView), typeof(void));
                Write("codex duplicate raiseMinion EntityView guard installed (deferred)");
            }
            catch (Exception e) { Write("codex duplicate raiseMinion EntityView guard FAILED " + e.GetType().Name + ": " + e.Message); }
            try
            {
                PatchPrefix(_bossHarmony, typeof(HeroItemView), "RegisterActionView", new[] { typeof(ActionView) }, nameof(BeforeHeroItemRegisterActionView), typeof(void));
                Write("codex duplicate raiseMinion HeroItemView guard installed (deferred)");
            }
            catch (Exception e) { Write("codex duplicate raiseMinion HeroItemView guard FAILED " + e.GetType().Name + ": " + e.Message); }
            InstallRuneScreenHooks();
        }

        private static bool BeforeEntityRegisterActionView(Il2CppMoon.Forsaken.EntityView __instance, ActionView __0)
        {
            try
            {
                if (!_enabled || !_bossEnabled || __instance == null || __0 == null) return true;
                long guid = __0.QuantumAsset?.AssetGuid.Value ?? 0;
                if (!NecromancyPolicy.IsDuplicateRaiseMinionAction(guid)) return true;
                var map = __instance.m_actionViewMap;
                if (map != null && map.TryGetValue(BossGuid(guid), out var existing) && existing != null && existing.Pointer != IntPtr.Zero)
                {
                    if (Interlocked.Increment(ref _dupRaiseActionViewLogs) <= 5)
                        Write("codex skipped duplicate EntityView.RegisterActionView for raiseMinion");
                    return false;
                }
            }
            catch (Exception e) { BossError("entity register actionView", e); }
            return true;
        }

        private static bool BeforeHeroItemRegisterActionView(HeroItemView __instance, ActionView __0)
        {
            try
            {
                if (!_enabled || !_bossEnabled || __instance == null || __0 == null) return true;
                var asset = __0.QuantumAsset;
                if (asset == null || !NecromancyPolicy.IsDuplicateRaiseMinionAction(asset.AssetGuid.Value)) return true;
                if (__instance.HasActionView(asset))
                {
                    if (Interlocked.Increment(ref _dupRaiseActionViewLogs) <= 5)
                        Write("codex skipped duplicate HeroItemView.RegisterActionView for raiseMinion");
                    return false;
                }
            }
            catch (Exception e) { BossError("heroItem register actionView", e); }
            return true;
        }

        // ---- Eleanor's rune screen (T-025 round 2) --------------------------------------------
        // Native RuneScreen, public 22928553:
        //  - IsInspectingUniqueWeapon is true for any Gold weapon and then locks the whole screen (socket, extract
        //    and destroy). The Codex and the granted Tome of Healing are Gold, so nothing could be done to them.
        //  - the rune list filter compares WeaponComponent.Class with RuneData.CompatibleClasses inline (it never
        //    calls RunesAPI.Weapon.IsRuneCompatible). Tome and Codex are Class=None, so no rune ever passed.
        // The simulation's rune commands check slots only (unlocked, empty, not static, no duplicate), not class
        // or rarity, so both gates are lifted here for these two items alone. Shields are Class=None too and stay out.
        private static int _runeScreenLogs, _runeScreenErrors;
        private static ulong _runeScreenWeaponRaw;
        private static long _runeScreenWeaponItem;

        // Its own Harmony instance: the unique-weapon bypass without the list filter would unlock a screen that
        // still shows no runes, so a failure removes both.
        private static void InstallRuneScreenHooks()
        {
            var harmony = new HarmonyLib.Harmony("NRFW.Necromancy.RuneScreen");
            try
            {
                PatchPrefix(harmony, typeof(RuneScreen), "IsInspectingUniqueWeapon", new[] { typeof(Frame), typeof(bool) },
                    nameof(BeforeRuneScreenUniqueCheck), typeof(bool));
                Patch(harmony, typeof(RuneScreen.__c__DisplayClass160_0), "_OnAsyncRequestsAreCompleted_b__0",
                    new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterRuneScreenRuneFilter), typeof(bool));
                Write("tome-runes rune screen hooks installed (deferred)");
            }
            catch (Exception e)
            {
                try { harmony.UnpatchSelf(); } catch { }
                Write("tome-runes rune screen hooks FAILED (both removed) " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Own small budget: these run for every frame / every bag item while the screen is open and must not
        // use up the shared Boss rune error log.
        private static void RuneScreenError(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _runeScreenErrors) <= 5) Write("tome-runes rune screen " + stage + " ERROR " + e.GetType().Name + ": " + e.Message);
        }

        // HeroItemData GUID of an item entity; ItemsAPI.GetAttachments is a plain native call (no managed generic).
        // Same liveness test the native screen uses before it reads the item.
        private static long ItemDataGuid(Frame f, EntityRef item)
        {
            if (!item.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(item, f)) return 0;
            var attachments = ItemsAPI.GetAttachments(f, item);
            return attachments == null ? 0 : attachments.OldItemId.Id.Value;
        }

        // Tome of Healing / Codex GUID when one of them is the selected weapon, else 0. The item GUID is kept per
        // weapon entity (an EntityRef carries its version), so a bag refresh asks the simulation once.
        private static long RuneScreenTome(RuneScreen screen, Frame f, out EntityRef weapon)
        {
            weapon = default;
            if (screen == null || screen.InspectingUtility) return 0;
            var slot = screen.SelectedWeapon;
            if (slot == null) return 0;
            weapon = slot.Item.Entity;   // ItemRef: one EntityRef, read by the native filter at slot+0x100
            if (!weapon.IsValid) return 0;
            if (weapon.Raw != _runeScreenWeaponRaw)
            {
                _runeScreenWeaponItem = ItemDataGuid(f, weapon);
                _runeScreenWeaponRaw = weapon.Raw;
            }
            return NecromancyPolicy.IsNecromancyTome(_runeScreenWeaponItem) ? _runeScreenWeaponItem : 0;
        }

        private static bool BeforeRuneScreenUniqueCheck(RuneScreen __instance, Frame __0, ref bool __result)
        {
            try
            {
                if (!_enabled || !_bossEnabled || __0 == null || RuneScreenTome(__instance, __0, out _) == 0) return true;
                __result = false;
                return false;
            }
            catch (Exception e) { RuneScreenError("unique check", e); return true; }
        }

        private static void AfterRuneScreenRuneFilter(RuneScreen.__c__DisplayClass160_0 __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (__result || !_enabled || !_bossEnabled || __instance == null || __0 == null) return;
            try
            {
                long tome = RuneScreenTome(__instance.__4__this, __0, out var weapon);
                if (tome == 0) return;   // any other weapon: two field reads, nothing asked of the simulation
                long rune = ItemDataGuid(__0, __1);
                if (rune == 0 || (!IsReadyBossItem(__0, rune) && !NecromancyPolicy.IsNecromancyRune(rune))) return;
                var runeRef = RunesAPI.GetRune(__0, new AssetRefHeroItemData { Id = BossGuid(rune) });
                if (runeRef.IsDefault || RunesAPI.Weapon.TryFindRune(__0, weapon, runeRef, out _)) return;
                __result = true;
                if (Interlocked.Increment(ref _runeScreenLogs) <= 10)
                    Write("tome-runes rune screen ALLOW rune=" + BossId(rune) + " into " + (tome == NecromancyPolicy.CodexItemGuid ? "codex" : "tome"));
            }
            catch (Exception e) { RuneScreenError("filter", e); }
        }

        private sealed class BossSession
        {
            internal IntPtr Storage, Manager;
            internal readonly Dictionary<long, BossRune> Runes = new();
            internal BossCodexState Codex;
            internal ChestCodex ChestCodex;
            internal readonly Dictionary<(ulong Entity, long Action), EntityRef> Spawns = new();
            internal readonly Dictionary<ulong, ActiveEntrance> Entrances = new();
            internal readonly List<(EntityRef Hero, long Action, long Start, EntranceRun Run)> PlayerCuts = new();
            internal int HeroFrames;
            internal bool ReadLogged, ViewContextWaitLogged, TomeAttempted, EntranceFailed, EntranceImmunityFailed, EntranceAiPauseFailed, EntrancePlayerFailed;
            internal bool EntranceTimelineFailureLogged;
        }

        private sealed class BossRune
        {
            internal BossRuneRule Rule;
            internal HeroRuneData Item;
            internal RaiseMinionActionData Action;
            internal volatile bool ViewReady;
            internal bool ShelfChecked;
            internal int ExecuteLogs, CountLogs, SpawnLogs;
        }

        private static AssetGuid BossGuid(long guid) => new AssetGuid { Value = guid };
        private static string BossId(long guid) => "0x" + guid.ToString("X16");
        private static string BossLabel(BossRuneRule rule) => "boss-rune " + rule.Key + " I=" + BossId(rule.ItemGuid);
        private static void BossError(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _bossErrors) <= 10) Write("boss-runes " + stage + " ERROR " + e.GetType().Name + ": " + e.Message);
        }

        private static void InstallBossRunes(MelonPreferences_Category category)
        {
            var harmony = new HarmonyLib.Harmony("NRFW.Necromancy.BossRunes");
            try
            {
                _bossGrantedEntry = category.CreateEntry("granted_boss_runes", "",
                    description: "One-time Codex/tome grants, comma-separated character:@codex-chest (fourth trial chest), character:@codex or character:@tome (older builds also recorded loose rune keys; those are ignored now). Remove a pair to allow another grant.");
                _bossGranted = _bossGrantedEntry.Value;
                string language = category.CreateEntry("text_language", "zh", description: "Boss rune text: zh or en.").Value;
                _bossEnglish = string.Equals(language?.Trim(), "en", StringComparison.OrdinalIgnoreCase);
                bool enabled = category.CreateEntry("boss_runes_enabled", true, description: "Register custom Boss runes (sold by Eleanor; never put in the bag directly).").Value;
                _bossEntranceEnabled = category.CreateEntry("boss_entrance_enabled", true, description: "Play configured Boss summon entrances.").Value;
                _bossAnyWeapon = category.CreateEntry("boss_runes_any_weapon", true,
                    description: "Boss runes fit every weapon class (not shields, lanterns or torches). Off: staff/wand only, like the shipped raise-minion rune.").Value;
                _bossShop = category.CreateEntry("boss_runes_in_shop", true,
                    description: "Eleanor sells one of each Boss rune: added to her restock tables and topped up on her existing shelves when you enter the world. Unsold stock is saved in the world; keep the rune enabled while any is in her shop.").Value;
                _bossTomeCharacter = (category.CreateEntry("boss_tome_character", "",
                    description: "Only with codex_auto_grant on: character (case-insensitive) that once gets a new White Necromancy Codex in the bag (or, without the Codex, a White Tome of Healing with every Boss rune socketed). Recorded in granted_boss_runes as character:@codex / character:@tome.").Value ?? "").Trim();
                _codexChest = category.CreateEntry("codex_in_fourth_trial_chest", BossRunePolicy.CodexChestDefault,
                    description: "The fourth trial's final reward chest (after the Broken Vow) holds a White Necromancy Codex with Warrick and the Echo Knight socketed, once per character. Recorded in granted_boss_runes as character:@codex-chest when it is taken out of the chest.").Value;
                _codexAutoGrant = category.CreateEntry("codex_auto_grant", BossRunePolicy.CodexAutoGrantDefault,
                    description: "Older behaviour: put the Codex straight into boss_tome_character's bag on entering the world. Off since the Codex comes from the fourth trial chest.").Value;
                string directory = MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
                _bossIconDirectory = Path.Combine(directory, BossRunePolicy.IconDirectory);
                if (!enabled) return;
                _bossRules = LoadBossRules(Path.Combine(directory, BossRunePolicy.FileName)).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
                _bossActions = new HashSet<long>(_bossRules.Where(r => r.Enabled).Select(r => r.ActionGuid));
                _bossItemGuids = new HashSet<long>(_bossRules.Select(r => r.ItemGuid));
                // Simulation-only hooks at startup. Unity view classes (EntityView, HeroItemDataAsset, the
                // resource manager) are NOT patched here: CrucibleUnlock JIT-compiles its view helpers before
                // its own EntityView detours, and an earlier detour from this plugin made that compile crash
                // the game at launch (0.18.0/0.18.1). Text hooks are installed later, once views are ready.
                PatchPrefix(harmony, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) }, nameof(BeforeBossContentInit), typeof(void), HarmonyLib.Priority.Last);
                Patch(harmony, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) }, nameof(AfterBossContentInit), priority: HarmonyLib.Priority.Last);
                PatchPrefix(harmony, typeof(RaiseMinionActionData), "CountActiveMinions", new[] { typeof(Frame), typeof(EntityRef) },
                    nameof(BeforeBossCount), typeof(int));
                PatchPrefix(harmony, typeof(PlayerSerialization), "LoadHeroFromPlayerSerializedData",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(CharacterContents) }, nameof(BeforeBossHeroLoad), typeof(bool));
                // T-030: simulation-only, so it is installed here with the others. On its own: a failure leaves
                // the chest without the Codex and everything else working.
                if (_codexChest)
                    try
                    {
                        Patch(harmony, typeof(LinkedContainerData), "Interact", new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                            nameof(AfterContainerInteract), typeof(ActionData));
                        Write("boss-runes codex chest hook installed (fourth trial final reward chest)");
                    }
                    catch (Exception e) { _codexChest = false; Write("boss-runes codex chest hook FAILED " + e.GetType().Name + ": " + e.Message); }
                _bossHarmony = harmony;
                _bossEnabled = true;
                Write("boss-runes hooks installed; enabled rules=" + _bossActions.Count);
#if !BOSS_RUNE_PNG
                Write("boss-runes PNG disabled: UnityEngine.ImageConversionModule reference missing");
#endif
            }
            catch (Exception e)
            {
                harmony.UnpatchSelf();
                Write("boss-runes install FAILED " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static BossRuneRule[] LoadBossRules(string path)
        {
            try
            {
                if (!File.Exists(path)) { File.WriteAllText(path, BossRunePolicy.DefaultJson); Write("boss-runes wrote " + BossRunePolicy.FileName); }
                var rules = BossRunePolicy.Parse(File.ReadAllText(path), out var errors, out bool fallback);
                foreach (string error in errors)
                    Write("boss-runes " + (fallback ? "file INVALID; using defaults: " :
                        error.Contains(" entrance: ", StringComparison.Ordinal) ? "entrance REJECTED " : "rule REJECTED ") + error);
                if (fallback) return rules;
                rules = BossRunePolicy.WithMissingDefaults(rules, out var added);
                if (added.Length > 0) Write("boss-runes added " + added.Length + " default rune(s) missing from the file: " + string.Join(",", added));
                return rules;
            }
            catch (Exception e)
            {
                Write("boss-runes file INVALID; using defaults: " + e.GetType().Name + ": " + e.Message);
                return BossRunePolicy.Parse(BossRunePolicy.DefaultJson, out _, out _);
            }
        }

        // T-163: Eleanor's static VendorTableData outlives Frame. Dynamic 0xC000... Boss rune rows appended in
        // Session 1 must be stripped before Session 2's InitializeContentSystem.OnInit -> ValidateAssets runs
        // (when Session 2's DynamicAssetDB does not contain those GUIDs yet). Only our own rows are removed so
        // shipped rows and other plugins sharing Eleanor's tables are preserved.
        private static void RetireBossShopStock()
        {
            for (int i = BossShopStock.Count - 1; i >= 0; --i)
            {
                try
                {
                    var (table, added) = BossShopStock[i];
                    var items = table?.Items;
                    if (items != null)
                    {
                        var keep = new List<VendorTableData.VendorTableItem>(items.Length);
                        for (int j = 0; j < items.Length; ++j)
                        {
                            var row = items[j];
                            if (row == null || !added.Exists(owned => owned.Pointer == row.Pointer)) keep.Add(row);
                        }
                        if (keep.Count != items.Length)
                        {
                            var shrunk = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<VendorTableData.VendorTableItem>(keep.Count);
                            for (int j = 0; j < keep.Count; ++j) shrunk[j] = keep[j];
                            table.Items = shrunk;
                        }
                    }
                    BossShopStock.RemoveAt(i);
                }
                catch (Exception e) { Write("boss-runes stock retire pending: " + e.GetType().Name + ": " + e.Message); }
            }
        }

        private static void StripEleanorBossRows(Frame f)
        {
            if (f?.Context?.ResourceManager == null || _bossItemGuids.Count == 0) return;
            foreach (var (level, guid) in BossRunePolicy.EleanorStockTables)
            {
                try
                {
                    var table = Asset<VendorTableData>(f, guid);
                    var old = table?.Items;
                    if (old == null || old.Length == 0) continue;
                    var kept = new List<VendorTableData.VendorTableItem>(old.Length);
                    int removed = 0;
                    for (int k = 0; k < old.Length; ++k)
                    {
                        var row = old[k];
                        if (row?.Item != null && _bossItemGuids.Contains(row.Item.ItemData.Id.Value)) ++removed;
                        else kept.Add(row);
                    }
                    if (removed == 0) continue;
                    var shrunk = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count);
                    for (int k = 0; k < kept.Count; ++k) shrunk[k] = kept[k];
                    table.Items = shrunk;
                    Write("boss-runes eleanor L" + level + " pre-init stripped " + removed + " stale boss row(s) before ValidateAssets");
                }
                catch (Exception e) { Write("boss-runes eleanor L" + level + " pre-init strip ERROR " + e.GetType().Name + ": " + e.Message); }
            }
        }

        private static void BeforeBossContentInit(Frame __0)
        {
            try
            {
                RetireBossShopStock();
                if (__0 != null) StripEleanorBossRows(__0);
            }
            catch (Exception e) { Write("boss-runes pre-init strip ERROR " + e.GetType().Name + ": " + e.Message); }
        }

        private static void AfterBossContentInit(Frame __0)
        {
            try
            {
                if (!_enabled || !_bossEnabled || __0 == null) return;
                var storage = __0.InstanceDataStorage ?? throw new InvalidOperationException("InstanceDataStorage missing");
                var manager = __0.Context.ResourceManager ?? throw new InvalidOperationException("frame ResourceManager missing");
                if (!BossStorages.Add(storage.Pointer)) return;
                var session = new BossSession { Storage = storage.Pointer, Manager = manager.Pointer };
                foreach (var rule in _bossRules)
                {
                    if (!rule.Enabled) continue;
                    try { session.Runes.Add(rule.ItemGuid, RegisterBossRune(__0, storage, rule)); }
                    catch (Exception e) { Write(BossLabel(rule) + " SIM NOT READY: " + e.GetType().Name + ": " + e.Message); }
                }
                try { RegisterBossCodex(__0, storage, session); }
                catch (Exception e) { Write("codex SIM NOT READY: " + e.GetType().Name + ": " + e.Message); }
                _bossSession = session;
                if (_bossShop) StockEleanor(__0, session, CoopShopRows(__0));
            }
            catch (Exception e) { BossError("content init", e); }
        }

        // T-025: Eleanor's restock tables are shared static assets, so every session first strips the
        // entries this plugin added before and then appends only the runes registered in this session:
        // a table row whose rune has no ItemAttachments would throw when the shop restocks. The rows
        // take effect on her next restock (daily), not on stock she already holds.
        private static void StockEleanor(Frame f, BossSession session, bool addRows)
        {
            var mine = _bossItemGuids.Count > 0 ? _bossItemGuids : new HashSet<long>(_bossRules.Select(r => r.ItemGuid));
            // T-032: without rows this only strips what an earlier session of this process added.
            long[] ready = addRows ? _bossRules.Where(r => session.Runes.ContainsKey(r.ItemGuid)).Select(r => r.ItemGuid).ToArray() : Array.Empty<long>();
            ConditionCollection always;
            try { always = UnconditionalStockConditions(f); }
            catch (Exception e) { BossError("eleanor template", e); return; }
            foreach (var (level, guid) in BossRunePolicy.EleanorStockTables)
            {
                try
                {
                    var table = Asset<VendorTableData>(f, guid) ?? throw new InvalidOperationException("stock table missing");
                    var kept = new List<VendorTableData.VendorTableItem>();
                    int removed = 0;
                    var old = table.Items;
                    if (old != null)
                        for (int k = 0; k < old.Length; ++k)
                        {
                            var row = old[k];
                            if (row?.Item != null && mine.Contains(row.Item.ItemData.Id.Value)) ++removed;
                            else kept.Add(row);
                        }
                    var added = new List<VendorTableData.VendorTableItem>(ready.Length);
                    var items = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + ready.Length);
                    for (int k = 0; k < kept.Count; ++k) items[k] = kept[k];
                    for (int k = 0; k < ready.Length; ++k)
                    {
                        var row = new VendorTableData.VendorTableItem
                        {
                            // Same shape as the shipped rune rows in Ilaria's level-1 table.
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = BossGuid(ready[k]) }, Level = 1,
                                Stack = new PersistentStackData { Count = 1 }, Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                        items[kept.Count + k] = row;
                        added.Add(row);
                    }
                    table.Items = items;
                    if (added.Count > 0) BossShopStock.Add((table, added));
                    var back = table.Items;
                    if (back == null || back.Length != kept.Count + ready.Length ||
                        (ready.Length > 0 && back[back.Length - 1].Item.ItemData.Id.Value != ready[ready.Length - 1]))
                        throw new InvalidOperationException("Items readback failed");
                    Write("boss-runes eleanor L" + level + " table=" + guid + " shipped=" + kept.Count + " boss=" + ready.Length +
                          (removed > 0 ? " (replaced " + removed + " from an earlier session)" : ""));
                }
                catch (Exception e) { BossError("eleanor L" + level, e); }
            }
        }

        // The interop exposes two identical parameterless ConditionCollection constructors (allocation
        // and the native .ctor), so copy the empty set from a shipped unconditional rune row instead.
        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, BossRunePolicy.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null) throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) + N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0) throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }

        private static BossRune RegisterBossRune(Frame f, InstanceDataStorageSystem storage, BossRuneRule rule)
        {
            string label = BossLabel(rule);
            var i = BossGuid(rule.ItemGuid);
            var a = BossGuid(rule.ActionGuid);
            var l = BossGuid(rule.ItemDataGuid);
            var npc = f.FindAsset<AssetObject>(BossGuid(rule.Npc))?.TryCast<NpcData>();
            if (npc == null || npc.Guid.Value != rule.Npc) throw new InvalidOperationException("not a loadable NpcData: " + rule.Npc);
            Write(label + " NPC resolved=" + rule.Npc);

            if (f.DynamicAssetDB.FindAsset(a) != null || f.DynamicAssetDB.FindAsset(i) != null)
                throw new InvalidOperationException("dynamic asset GUID collision A=" + BossId(a.Value));
            if (storage.m_storageRuneData.m_lookup.ContainsKey(i.Value)) throw new InvalidOperationException("RuneData GUID collision");
            if (storage.m_storageItemData.m_lookup.ContainsKey(l.Value)) throw new InvalidOperationException("ItemData GUID collision L=" + BossId(l.Value));
            if (storage.m_storageCommodityData.m_lookup.ContainsKey(i.Value)) throw new InvalidOperationException("CommodityData GUID collision");
            if (storage.m_storageItemAttachments.m_lookup.ContainsKey(i.Value)) throw new InvalidOperationException("ItemAttachments GUID collision");

            var originalGuid = BossGuid(NecromancyPolicy.RaiseMinionRune);
            var original = storage.Resolve(new ItemAttachmentsId { InternalId = originalGuid.Value }).Get(f);
            if (original == null || original.Guid.Value != originalGuid.Value || original.OldItemId.Id.Value != originalGuid.Value ||
                original.RuneData.IsDefault || original.ItemData.IsDefault || original.CommodityData.IsDefault ||
                !original.UpgradesData.IsDefault || !original.WeaponData.IsDefault || !original.EquipmentData.IsDefault ||
                !original.ArmorData.IsDefault || !original.CraftableData.IsDefault || original.ItemData.Get(f)?.OldItemData.Id.Value != originalGuid.Value)
                throw new InvalidOperationException("shipped raiseMinion attachment shape mismatch");
            var originalRune = original.RuneData.Get(f);
            var originalCommodity = original.CommodityData.Get(f);
            if (!MatchesBossRune(originalRune, originalGuid.Value, RaiseMinionActionGuid) || originalCommodity?.Guid.Value != originalGuid.Value)
                throw new InvalidOperationException("shipped raiseMinion RuneData/CommodityData mismatch");
            Write(label + " template attachments verified; commodity stack=" + originalCommodity.MaxItemsInStack);

            string path = "NRFW/Necromancy/BossRunes/" + rule.Key;
            var action = CloneBossAsset(f, Asset<RaiseMinionActionData>(f, RaiseMinionActionGuid), path + "/Action");
            var item = CloneBossAsset(f, Asset<HeroRuneData>(f, originalGuid.Value), path + "/Item");
            var actions = item.Actions;
            if (actions == null || actions.Length == 0 || actions[0].Id.Value != RaiseMinionActionGuid)
                throw new InvalidOperationException("shipped raiseMinion Actions[0] mismatch");
            actions[0] = new AssetRefActionData { Id = a };
            item.Actions = actions;
            action.MinionNpcData = new AssetRefNpcData { Id = BossGuid(rule.Npc) };
            action.UseCorpseNpcType = false;
            action.MaxActiveMinions = rule.MaxActive;
            var hp = action.HealthMultiplierBoss; hp.RawValue = rule.HealthRaw; action.HealthMultiplierBoss = hp;
            hp = action.HealthMultiplierGiant; hp.RawValue = rule.HealthRaw; action.HealthMultiplierGiant = hp;
            hp = action.HealthMultiplierElite; hp.RawValue = rule.HealthRaw; action.HealthMultiplierElite = hp;
            hp = action.HealthMultiplierNormal; hp.RawValue = rule.HealthRaw; action.HealthMultiplierNormal = hp;
            if (_bossAnyWeapon)
            {
                // Both arrays: Eleanor's rune screen reads RuneData's, the HeroRuneData overload of
                // IsRuneCompatible reads the item's. Shields are Class=None and stay out.
                var classes = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<WeaponClass>(BossRunePolicy.AnyWeaponClasses.Length);
                for (int c = 0; c < classes.Length; ++c) classes[c] = (WeaponClass)BossRunePolicy.AnyWeaponClasses[c];
                item.CompatibleClasses = classes;
            }
            var oldItem = new AssetRefHeroItemData { Id = i };
            var rune = new RuneData
            {
                Guid = i, Path = path + "/Rune", OldData = new AssetRefHeroRuneData { Id = i },
                Actions = actions, CompatibleClasses = item.CompatibleClasses, IsUtility = item.IsUtility,
            };
            if (_bossAnyWeapon && (rune.CompatibleClasses == null || rune.CompatibleClasses.Length != BossRunePolicy.AnyWeaponClasses.Length))
                throw new InvalidOperationException("any-weapon CompatibleClasses readback failed");
            var itemData = new ItemData { Guid = l, OldItemData = oldItem };
            var commodity = CloneCommodityData(i, originalCommodity);
            var attachments = new ItemAttachments { Guid = i, OldItemId = oldItem };

            f.AddAsset(action, a);
            if (f.DynamicAssetDB.FindAsset(a)?.Pointer != action.Pointer || action.Guid.Value != a.Value ||
                action.UseCorpseNpcType || action.MinionNpcData.Id.Value != rule.Npc || action.MaxActiveMinions != rule.MaxActive ||
                action.HealthMultiplierBoss.RawValue != rule.HealthRaw || action.HealthMultiplierNormal.RawValue != rule.HealthRaw)
                throw new InvalidOperationException("Action AddAsset readback failed");
            Write(label + " AddAsset action verified A=" + BossId(a.Value) + " health x" + rule.HealthScale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            f.AddAsset(item, i);
            if (f.DynamicAssetDB.FindAsset(i)?.Pointer != item.Pointer || item.Guid.Value != i.Value || item.Actions[0].Id.Value != a.Value)
                throw new InvalidOperationException("HeroRuneData AddAsset readback failed");
            Write(label + " AddAsset item verified");

            attachments.RuneData = storage.Add(rune);
            if (storage.Resolve(new RuneDataId { InternalId = i.Value }).Get(f)?.Pointer != rune.Pointer ||
                attachments.RuneData.Get(f)?.Pointer != rune.Pointer) throw new InvalidOperationException("RuneData Add readback failed");
            Write(label + " Add RuneData verified index=" + attachments.RuneData.m_index);
            attachments.ItemData = storage.Add(itemData);
            var itemRead = storage.Resolve(new ItemDataId { InternalId = l.Value }).Get(f);
            if (itemRead?.Pointer != itemData.Pointer || itemRead.Guid.Value != l.Value || itemRead.OldItemData.Id.Value != i.Value ||
                attachments.ItemData.Get(f)?.Pointer != itemData.Pointer) throw new InvalidOperationException("ItemData Add readback failed");
            Write(label + " Add ItemData verified L=" + BossId(l.Value));
            attachments.CommodityData = storage.Add(commodity);
            var commodityRead = storage.Resolve(new CommodityDataId { InternalId = i.Value }).Get(f);
            if (commodityRead?.Pointer != commodity.Pointer || commodityRead.Guid.Value != i.Value ||
                attachments.CommodityData.Get(f)?.Pointer != commodity.Pointer) throw new InvalidOperationException("CommodityData Add readback failed");
            Write(label + " Add CommodityData verified");
            var attached = storage.Add(attachments).Get(f);
            if (attached?.Pointer != attachments.Pointer || attached.Guid.Value != i.Value || attached.OldItemId.Id.Value != i.Value ||
                storage.Resolve(new ItemAttachmentsId { InternalId = i.Value }).Get(f)?.Pointer != attachments.Pointer)
                throw new InvalidOperationException("ItemAttachments Add readback failed");
            Write(label + " Add ItemAttachments verified");
            var runeRef = RunesAPI.GetRune(f, oldItem);
            if (runeRef.IsDefault || runeRef.m_index != attachments.RuneData.m_index || !MatchesBossRune(runeRef.Get(f), i.Value, a.Value))
                throw new InvalidOperationException("GetRune readback failed: expected I/I/A");
            Write(label + " SIM READY GetRune index=" + runeRef.m_index + " Guid/OldData/Actions[0] match I/I/A");
            return new BossRune { Rule = rule, Item = item, Action = action };
        }

        private static T CloneBossAsset<T>(Frame f, T original, string path) where T : AssetObject
        {
            if (original == null) throw new InvalidOperationException("template missing: " + typeof(T).Name);
            var serializer = f.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer, IAssetSerializerExtensions.AssetToByteArray(serializer, original));
            var copy = copies?.Length == 1 ? copies[0]?.TryCast<T>() : null;
            if (copy == null || copy.Pointer == original.Pointer) throw new InvalidOperationException("deep clone failed: " + typeof(T).Name);
            copy.Path = path;
            copy.Guid = default;
            return copy;
        }

        private static bool MatchesBossRune(RuneData rune, long i, long a) => rune != null && rune.Guid.Value == i &&
            rune.OldData.Id.Value == i && rune.Actions?.Length > 0 && rune.Actions[0].Id.Value == a;

        private static bool IsPrivateBossAction(long guid) => _bossEnabled && _bossActions.Contains(guid);
        private static BossSession BossSessionFor(Frame f)
        {
            var session = _bossSession;
            return session != null && f?.InstanceDataStorage?.Pointer == session.Storage ? session : null;
        }
        private static bool IsReadyBossItem(Frame f, long guid) => _bossEnabled && BossSessionFor(f)?.Runes.ContainsKey(guid) == true;
        private static BossRune BossAction(BossSession session, long action) => session != null &&
            session.Runes.TryGetValue(action - 1, out var rune) && rune.Rule.ActionGuid == action ? rune : null;

        private static RuneDataRef ReadBossRune(Frame f, BossRune rune)
        {
            var i = BossGuid(rune.Rule.ItemGuid);
            var a = BossGuid(rune.Rule.ActionGuid);
            if (f.DynamicAssetDB.FindAsset(i)?.Pointer != rune.Item.Pointer || f.DynamicAssetDB.FindAsset(a)?.Pointer != rune.Action.Pointer)
                throw new InvalidOperationException("frame asset identity changed");
            var r = RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = i });
            if (r.IsDefault || !MatchesBossRune(r.Get(f), i.Value, a.Value))
                throw new InvalidOperationException("GetRune readback failed in current frame");
            return r;
        }

        private static void BeforeBossHeroLoad(Frame __0)
        {
            try
            {
                if (!_enabled || !_bossEnabled) return;
                var session = BossSessionFor(__0);
                if (session?.ReadLogged == true) return;
                if (session != null) session.ReadLogged = true;
                else if (Interlocked.Increment(ref _bossReadWithoutSession) > 1) return;
                var states = new List<string>();
                foreach (var rule in _bossRules)
                {
                    string state = rule.Enabled ? "not-ready" : "disabled";
                    if (session?.Runes.TryGetValue(rule.ItemGuid, out var rune) == true)
                    {
                        try { ReadBossRune(__0, rune); state = rune.ViewReady ? "sim+view-ready" : "sim-ready"; }
                        catch (Exception e) { state += " (" + e.Message + ")"; }
                    }
                    states.Add(rule.Key + "=" + BossId(rule.ItemGuid) + ":" + state);
                }
                string codexState = "not-ready";
                if (session?.Codex != null)
                {
                    codexState = session.Codex.ViewReady ? "sim+view-ready" : "sim-ready";
                    try { codexState += " " + ReadBossCodex(__0, session.Codex); }
                    catch (Exception e) { codexState += " (" + e.Message + ")"; }
                }
                states.Add("codex=" + BossId(NecromancyPolicy.CodexItemGuid) + ":" + codexState);
                Write("boss-runes READ frame=" + __0?.Pointer + " storage=" + __0?.InstanceDataStorage?.Pointer + "; " + string.Join(", ", states));
            }
            catch (Exception e) { BossError("READ", e); }
        }

        private static int _bossReadWithoutSession;

        private static unsafe bool BeforeBossCount(Frame __0, EntityRef __1, RaiseMinionActionData __instance, ref int __result)
        {
            try
            {
                if (!_enabled || !_bossEnabled || __instance == null || __0 == null) return true;
                var session = BossSessionFor(__0);
                if (session == null || session.Runes.Count == 0) return true;
                long guid = __instance.Guid.Value;
                var rune = BossAction(session, guid);
                // T-032: a late joiner's frame resolves the action from the snapshot's dynamic asset DB, a different object with
                // the same GUID. Falling back to the native count on that peer only would fork; safe mode goes by the GUID.
                if (rune == null || (rune.Action.Pointer != __instance.Pointer &&
                    CoopSyncPolicy.Allows(CoopFeature.AssetPointerIdentity, CoopSafe(__0)))) return true;
                int directSameAction = 0, totalAlive = 0;
                foreach (var pair in __0.GetComponentIterator<RaisedMinionComponent>())
                {
                    var entity = pair.Entity;
                    if (!entity.IsValid) continue;
                    var minion = EntityRefExtensions.Get<RaisedMinionComponent>(entity, __0);
                    if (minion == null || minion->Owner.Raw != __1.Raw) continue;
                    // AiUtils.ExistsAlive (RVA 0x05BA8FE0) = ExistsAndNotPendingDestruction + TryGet<HealthComponent> +
                    // (infinite || amount > 0): the same liveness test as the native CountActiveMinions. 0.18.2 called
                    // Has<PendingDestructionComponent>/Has/Get<HealthComponent> from managed code instead; one of those
                    // generic instantiations is not callable through interop (NullReferenceException on a dying boss),
                    // the original then counted every minion and the Echo Knight could not be re-summoned.
                    if (!AiUtils.ExistsAlive(__0, entity)) continue;
                    ++totalAlive;
                    if (minion->RaiseActionGuid.Value == guid && !IsSpawnedChildMinion(__0, entity, __1))
                        ++directSameAction;
                }
                int count = NecromancyPolicy.EffectiveBossCount(directSameAction, totalAlive, rune.Rule.MaxActive);
                __result = count;
                if (count >= rune.Rule.MaxActive && __0.IsVerified && Interlocked.Increment(ref rune.CountLogs) <= 3)
                    Write(BossLabel(rune.Rule) + " CountActiveMinions BLOCK count/max=" + directSameAction + "/" + rune.Rule.MaxActive +
                          " total=" + totalAlive + "/" + NecromancyPolicy.GlobalSummonCap);
                return false;
            }
            catch (Exception e) { BossError("CountActiveMinions", e); return true; }
        }

        private static void LogBossExecute(Frame f, EntityRef caster, RaiseMinionActionData action, bool result)
        {
            if (!_bossEnabled || f == null || !f.IsVerified || action == null || !IsPrivateBossAction(action.Guid.Value)) return;
            var rune = BossAction(BossSessionFor(f), action.Guid.Value);
            if (rune != null && Interlocked.Increment(ref rune.ExecuteLogs) <= 6)
                Write(BossLabel(rune.Rule) + " Execute A=" + BossId(rune.Rule.ActionGuid) + " caster=" + caster.Raw + " -> " + result);
        }

        private static void TrackBossSpawn(EntityRef entity, AssetGuid action)
        {
            if (!IsPrivateBossAction(action.Value)) return;
            var session = _bossSession;
            var rune = BossAction(session, action.Value);
            if (rune != null && (CanStartEntrance(session, rune.Rule.Entrance) || (rune.SpawnLogs < 3 && session.Spawns.Count < 64)))
                session.Spawns[(entity.Raw, action.Value)] = entity;
        }

        private static unsafe void LogBossSpawns(Frame f, BossSession session)
        {
            if (session.Spawns.Count == 0) return;
            // Executing an entrance action can raise another spawn event; handle it on the next frame.
            var spawns = session.Spawns.ToArray();
            session.Spawns.Clear();
            foreach (var spawn in spawns)
            {
                var rune = BossAction(session, spawn.Key.Action);
                if (rune == null || !EntityRefExtensions.Has<RaisedMinionComponent>(spawn.Value, f)) continue;
                var minion = EntityRefExtensions.Get<RaisedMinionComponent>(spawn.Value, f);
                if (minion == null || minion->RaiseActionGuid.Value != spawn.Key.Action) continue;
                var owner = minion->Owner;
                if (rune.SpawnLogs < 3)
                {
                    ++rune.SpawnLogs;
                    Write(BossLabel(rune.Rule) + " RaisedMinionSpawned A=" + BossId(spawn.Key.Action) + " npc=" + MinionNpcGuid(f, spawn.Value));
                }
                if (CanStartEntrance(session, rune.Rule.Entrance)) StartEntrance(f, session, spawn.Value, owner, rune.Rule);
            }
        }

        private static void TickBossRunes(Frame f)
        {
            try
            {
                var session = BossSessionFor(f);
                if (session == null) return;
                LogBossSpawns(f, session);
                TickChestCodex(f, session);
                // T-032: the rest is decided by the local hero (bag, character name, the moment it entered the world). In a
                // session with other peers none of them would make the same writes; Eleanor still restocks from her tables.
                if (!CoopSyncPolicy.Allows(CoopFeature.ShelfTopUp, CoopSafe(f)))
                {
                    if (_bossShop) CoopSkips(f, CoopFeature.ShelfTopUp, "Eleanor shelf top-up on entering the world; her restock tables still carry the Boss runes");
                    if (session.Codex != null) CoopSkips(f, CoopFeature.CodexPlain, "Gold-to-White change of an old Codex in the local bag");
                    return;
                }
                var codexRunes = SelectCodexRunes(session);
                bool codexRunesReady = codexRunes.Length > 0 && codexRunes.All(r => r.ViewReady);
                bool allRunesReady = session.Runes.Count > 0 && session.Runes.Values.All(r => r.ViewReady);
                // T-030: the straight-to-bag grants only run with codex_auto_grant; the Codex comes from the
                // fourth trial's final reward chest (CodexChest.cs).
                bool codexPending = _codexAutoGrant && session.Codex != null && !session.Codex.CodexAttempted &&
                    !string.IsNullOrWhiteSpace(_bossTomeCharacter) && session.Codex.ViewReady && codexRunesReady;
                bool tomePending = _codexAutoGrant && session.Codex == null && !session.TomeAttempted &&
                    !string.IsNullOrWhiteSpace(_bossTomeCharacter) && allRunesReady;
                // T-025 round 2: Boss runes are no longer handed out loose. The old loose grant called
                // PreviewAwardItemImmediate, which only creates the item and raises the pickup notice without putting
                // it in the bag: every session showed 19 pickups and the bag stayed empty. Runes come from Eleanor.
                bool shelfPending = _bossShop && session.Runes.Values.Any(r => r.ViewReady && !r.ShelfChecked);
                bool plainPending = session.Codex != null && !session.Codex.PlainChecked;
                if (!codexPending && !tomePending && !shelfPending && !plainPending) return;
                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
                if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(f, hero).IsValid) { session.HeroFrames = 0; return; }
                if (session.HeroFrames < NecromancyPolicy.GrantSettleFrames && ++session.HeroFrames < NecromancyPolicy.GrantSettleFrames) return;
                if (plainPending) MakeCodexPlain(f, hero, session);
                if (shelfPending) StockEleanorShelves(f, session);
                if (!codexPending && !tomePending) return;
                string name = HeroName(f, hero);
                if (codexPending && NecromancyPolicy.IsTargetCharacter(_bossTomeCharacter, name)) GrantBossCodex(f, hero, name, session);
                else if (tomePending && NecromancyPolicy.IsTargetCharacter(_bossTomeCharacter, name)) GrantBossTome(f, hero, name, session);
            }
            catch (Exception e) { BossError("tick", e); }
        }

        // T-025 round 3 (maintainer: "it should not be a unique item; a plain white one is the easiest to work
        // with"). A Gold Codex made by an older build is turned White with the game's own
        // EnchantmentsAPI.TryChangeItemRarity: it writes ItemComponent.Rarity and re-rolls the enchantments for the
        // new rarity, and leaves the rune slots alone. One attempt per session, for the first Codex in the bag.
        private static void MakeCodexPlain(Frame f, EntityRef hero, BossSession session)
        {
            session.Codex.PlainChecked = true;
            try
            {
                var data = session.Codex.Item;
                var codex = data == null ? default : InventoryAPI.GetFirstItemOfType(f, hero, data);
                if (!codex.IsValid) { Write("boss-runes CODEX plain: no Codex in the bag"); return; }
                int before = (int)ItemsAPI.GetRarity(f, codex);
                if (!BossRunePolicy.ShouldMakeCodexPlain(before)) { Write("boss-runes CODEX plain: already White entity=" + codex.Raw); return; }
                bool changed = EnchantmentsAPI.TryChangeItemRarity(f, codex, (ItemRarity)BossRunePolicy.GrantedBookRarity, default);
                Write("boss-runes CODEX plain: entity=" + codex.Raw + " rarity " + before + " -> " + (int)ItemsAPI.GetRarity(f, codex) + " changed=" + changed);
            }
            catch (Exception e) { Write("boss-runes CODEX plain FAILED " + e.GetType().Name + ": " + e.Message); }
        }

        // T-025 round 2: TryRestockVendor only runs on Eleanor's first stocking and on her daily reset, so the
        // table rows from StockEleanor never reach a shelf she already filled today (three play sessions showed
        // boss=21 in the tables and nothing for sale). Once the hero is in the world, put each view-ready rune she
        // lacks straight onto every shelf that exists, the way RewardStaticItems does it (ItemsAPI.Create, white,
        // then InventoryAPI.TransferCount with the shelf entity as container). A level she never stocked has no
        // shelf and is left to the native restock. One attempt per rune and session.
        private static void StockEleanorShelves(Frame f, BossSession session)
        {
            var runes = session.Runes.Values.Where(r => r.ViewReady && !r.ShelfChecked).OrderBy(r => r.Rule.Slot).ToArray();
            foreach (var rune in runes) rune.ShelfChecked = true;
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null) { Write("boss-runes eleanor shelves SKIP: RuntimeActivity storage missing"); return; }
            foreach (var (level, guid) in BossRunePolicy.EleanorRestockActivities)
            {
                try
                {
                    if (!lookup.ContainsKey(guid)) { Write("boss-runes eleanor L" + level + " shelf: activity not registered"); continue; }
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = guid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid) { Write("boss-runes eleanor L" + level + " shelf: none (never stocked)"); continue; }
                    if (InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) { Write("boss-runes eleanor L" + level + " shelf: entity is not an inventory"); continue; }
                    int had = 0, added = 0, failed = 0;
                    foreach (var rune in runes)
                    {
                        try
                        {
                            var id = new AssetRefHeroItemData { Id = BossGuid(rune.Rule.ItemGuid) };
                            if (InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) { ++had; continue; }
                            var item = ItemsAPI.Create(f, rune.Item, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                            // TransferCount settles what does not fit by itself (ResolveLeftoverItem), so a failed add
                            // is only logged; the item is not destroyed here.
                            if (item.IsValid) InventoryAPI.TransferCount(f, shelf, item, 1, NewInventoryItemSource.Loot, true, false, false);
                            if (item.IsValid && InventoryAPI.GetItemMatchingCount(f, shelf, id, false) > 0) { ++added; continue; }
                            ++failed;
                            Write(BossLabel(rune.Rule) + " eleanor L" + level + " shelf NOT ADDED item=" + item.Raw);
                        }
                        catch (Exception e) { ++failed; Write(BossLabel(rune.Rule) + " eleanor L" + level + " shelf FAILED " + e.GetType().Name + ": " + e.Message); }
                    }
                    Write("boss-runes eleanor L" + level + " shelf=" + shelf.Raw + " had=" + had + " added=" + added + " failed=" + failed);
                }
                catch (Exception e) { BossError("eleanor L" + level + " shelf", e); }
            }
        }

        private static CommodityData CloneCommodityData(AssetGuid guid, CommodityData source) => new()
        {
            Guid = guid, MaxItemsInStack = source.MaxItemsInStack, SalePrice = source.SalePrice,
            ItemValue = source.ItemValue, CanBeSold = source.CanBeSold,
            CanBeDestroyed = source.CanBeDestroyed, FilterType = source.FilterType,
        };

        private static BossRune[] SelectCodexRunes(BossSession session)
        {
            var keys = BossRunePolicy.SelectCodexRuneKeys(session.Runes.Values.Select(r => (r.Rule.Key, r.Rule.Slot)));
            return keys.Select(k => session.Runes.Values.First(r => string.Equals(r.Rule.Key, k, StringComparison.Ordinal))).ToArray();
        }

        // One-time: a new White Necromancy Codex with Warrick and Echo Knight written into its slots.
        private static void GrantBossCodex(Frame f, EntityRef hero, string name, BossSession session)
        {
            var codexState = session.Codex;
            codexState.CodexAttempted = true;
            var codexRunes = SelectCodexRunes(session);
            bool ready = codexRunes.Length > 0 && codexRunes.All(r => r.ViewReady);
            if (!BossRunePolicy.ShouldGrantCodex(_bossTomeCharacter, name, _bossGranted, codexState.ViewReady, ready)) return;
            try
            {
                var codexData = f.DynamicAssetDB.FindAsset(BossGuid(NecromancyPolicy.CodexItemGuid))?.TryCast<HeroItemData>() ??
                    Asset<HeroItemData>(f, NecromancyPolicy.CodexItemGuid) ?? throw new InvalidOperationException("Codex data missing");
                GrantBossWeapon(f, hero, name, codexRunes, codexData, "CODEX", BossRunePolicy.CodexGrantKey);
            }
            catch (Exception e) { Write("boss-runes CODEX FAILED " + e.GetType().Name + ": " + e.Message); }
        }

        // Fallback when Codex simulation registration is unavailable: a new White Tome of Healing with every ready Boss rune.
        private static void GrantBossTome(Frame f, EntityRef hero, string name, BossSession session)
        {
            session.TomeAttempted = true;
            if (!BossRunePolicy.ShouldGrantLegacyTome(_bossTomeCharacter, name, _bossGranted, false, true)) return;
            try
            {
                var tomeData = Asset<HeroItemData>(f, NecromancyPolicy.TomeOfHealing) ?? throw new InvalidOperationException("Tome of Healing data missing");
                GrantBossWeapon(f, hero, name, session.Runes.Values.OrderBy(r => r.Rule.Slot).ToArray(), tomeData, "TOME", BossRunePolicy.TomeGrantKey);
            }
            catch (Exception e) { Write("boss-runes TOME FAILED " + e.GetType().Name + ": " + e.Message); }
        }

        private static void GrantBossWeapon(Frame f, EntityRef hero, string name, BossRune[] runes, HeroItemData itemData, string tag, string grantKey)
        {
            var keys = runes.Select(r => r.Rule.Key).ToArray();
            var indices = runes.Select(r => ReadBossRune(f, r).m_index).ToArray();
            var item = ItemsAPI.Create(f, itemData, 1, (ItemRarity)BossRunePolicy.GrantedBookRarity, NewInventoryItemSource.Loot);
            bool added = item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false);
            Write("boss-runes " + tag + " created for '" + name + "' entity=" + item.Raw + " added=" + added);
            if (!added) return;
            int placed = WriteTomeRunes(f, hero, item, keys, indices);
            Write("boss-runes " + tag + " '" + name + "' runes placed " + placed + "/" + runes.Length);
            _bossGranted = BossRunePolicy.AddGrant(_bossGranted, name, grantKey);
            Interlocked.Exchange(ref _bossGrantDirty, 1);
        }

        private static void SaveBossGrants()
        {
            try
            {
                if (Interlocked.Exchange(ref _bossGrantDirty, 0) == 0) return;
                _bossGrantedEntry.Value = _bossGranted;
                MelonPreferences.Save();
                Write("granted_boss_runes = \"" + _bossGrantedEntry.Value + "\" saved");
            }
            catch (Exception e) { BossError("grant save", e); }
        }
    }
}
