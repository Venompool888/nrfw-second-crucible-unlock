using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;

namespace Stealth
{
    // Module A: InvisibilitySystem registration, HeroView InvisibilityVisualEffect attachment,
    // InvisibilityActionView empty-timeline guard, and spectre utility rune acquisition.
    public sealed partial class StealthMod
    {
        private static SystemBase _invisibilitySystem;
        private static int _invisibilityEnableChecks;
        private static bool _shelfTopUpDone;
        private static int _invisExecLogs, _invisBreakLogs, _invisDieLogs, _visualAttachLogs, _timelineGuardLogs;

        private static void ResetInvisibilitySession()
        {
            _invisibilitySystem = null;
            _invisibilityEnableChecks = 0;
            _shelfTopUpDone = false;
            _invisExecLogs = 0;
            _invisBreakLogs = 0;
            _invisDieLogs = 0;
        }

        // ---- 1. SystemSetup.CreateSystems: register missing InvisibilitySystem ------------------

        private static void RegisterMissingInvisibilitySystem(ref Il2CppReferenceArray<SystemBase> systems)
        {
            try
            {
                var present = new HashSet<string>();
                foreach (var sys in systems) CollectSystemTree(sys, present, 0);
                string[] missing = StealthPolicy.MissingSystems(present);
                Write("systems: InvisibilitySystem=" + present.Contains(StealthPolicy.InvisibilitySystemName) +
                      "; total=" + present.Count);
                if (missing.Length == 0) return;

                var grown = new Il2CppReferenceArray<SystemBase>(systems.Length + missing.Length);
                for (int i = 0; i < systems.Length; ++i) grown[i] = systems[i];
                for (int i = 0; i < missing.Length; ++i)
                {
                    SystemBase created = new InvisibilitySystem();
                    grown[systems.Length + i] = created;
                    _invisibilitySystem = created;
                }
                systems = grown;
                Write("APPENDED missing systems: " + string.Join(", ", missing));
            }
            catch (Exception e) { Error("register-invisibility-system", e); }
        }

        private static void CollectSystemTree(SystemBase system, HashSet<string> present, int depth)
        {
            if (system == null || depth > 16) return;
            string name = system.GetIl2CppType().Name;
            present.Add(name);
            if (name == StealthPolicy.InvisibilitySystemName && _invisibilitySystem == null)
                _invisibilitySystem = system;
            var children = system._children;
            if (children != null)
                foreach (var child in children) CollectSystemTree(child, present, depth + 1);
        }

        private static void EnsureInvisibilitySystemEnabled(Frame f)
        {
            if (_invisibilityEnableChecks >= 3 || _invisibilitySystem == null) return;
            ++_invisibilityEnableChecks;
            bool on = _invisibilitySystem.IsEnabledInHierarchy(f);
            if (!on)
            {
                _invisibilitySystem.Enable(f);
                Write("ENABLED InvisibilitySystem (was off); now=" + _invisibilitySystem.IsEnabledInHierarchy(f));
            }
            else if (_invisibilityEnableChecks == 1)
            {
                Write("InvisibilitySystem enabled");
            }
        }

        // ---- 2. Invisibility diagnostics --------------------------------------------------------

        private static void AfterInvisibilityActionExecute(InvisibilityActionData __instance, Frame __0, EntityRef __1, bool __result)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            if (Interlocked.Increment(ref _invisExecLogs) <= 20)
                Write("invisibility Execute action=" + (__instance?.Guid.Value ?? 0) + " entity=" + __1.Raw + " ok=" + __result);
        }

        private static void AfterInvisibilityDamageResolved(Frame __0, Damage __1, DamageResponse __2)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            if (Interlocked.Increment(ref _invisBreakLogs) <= 5)
                Write("InvisibilitySystem.OnDamageResolved hit entity=" + __1.HitEntity.Raw);
        }

        private static void AfterInvisibilityPlayerDied(Frame __0, EntityRef __1, Damage __2, DamageResponse __3, int __4)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            if (Interlocked.Increment(ref _invisDieLogs) <= 5)
                Write("InvisibilitySystem.OnPlayerDied entity=" + __1.Raw);
        }

        // ---- 3. HeroView dynamic InvisibilityVisualEffect & empty-timeline guard ----------------

        private static void AfterHeroViewOnEnable(HeroView __instance)
        {
            if (!_enabled || !_invisibilityEnabled || __instance == null) return;
            EnsureInvisibilityVisualEffect(__instance, "OnEnable");
        }

        private static void AfterHeroViewBoundToEntity(HeroView __instance, Frame __0, EntityRef __1)
        {
            if (!_enabled || !_invisibilityEnabled || __instance == null) return;
            EnsureInvisibilityVisualEffect(__instance, "OnBoundToEntity");
        }

        private static void EnsureInvisibilityVisualEffect(HeroView heroView, string stage)
        {
            try
            {
                var go = heroView.gameObject;
                if (go == null) return;
                var effectType = Il2CppType.Of<InvisibilityVisualEffect>();
                var effect = go.GetComponent(effectType)?.TryCast<InvisibilityVisualEffect>();
                bool added = false;
                if (effect == null)
                {
                    effect = go.AddComponent(effectType)?.TryCast<InvisibilityVisualEffect>();
                    added = effect != null;
                }
                if (effect == null) return;

                if (effect.m_entityView == null) effect.m_entityView = heroView;
                if (added)
                {
                    // AddComponent runs Awake/OnEnable while m_entityView is still null; cycle enabled
                    // once m_entityView is bound so OnEnable sees the HeroView and subscribes cleanly.
                    try
                    {
                        effect.enabled = false;
                        effect.enabled = true;
                    }
                    catch (Exception) { }
                }
                if (added || effect.m_renderers == null || effect.m_renderers.Count == 0)
                {
                    try { effect.RefreshRenderers(); }
                    catch (Exception) { }
                }
                if (added && Interlocked.Increment(ref _visualAttachLogs) <= 20)
                    Write("attached InvisibilityVisualEffect on HeroView (" + stage + ") go=" + go.name +
                          " renderers=" + (effect.m_renderers?.Count ?? -1));
            }
            catch (Exception e) { Error("invis-visual-" + stage, e); }
        }

        private static void BeforeInvisibilityActivated(InvisibilityVisualEffect __instance, EventInvisibilityActivated __0)
        {
            if (!_enabled || __instance == null) return;
            try
            {
                if (__instance.m_entityView == null)
                    __instance.m_entityView = __instance.gameObject?.GetComponent(Il2CppType.Of<Il2CppMoon.Forsaken.EntityView>())?.TryCast<Il2CppMoon.Forsaken.EntityView>();
                if (__instance.m_renderers == null || __instance.m_renderers.Count == 0)
                    __instance.RefreshRenderers();
            }
            catch (Exception e) { Error("invis-activated-prep", e); }
        }

        // Shipped InvisibilityActionView (spectreView.prefab) has empty Timeline and 0 serialized bindings.
        // Skip TimelineActionView playback cleanly so no NullReferenceException fires while InvisibilityVisualEffect
        // drives the alpha fade and shader state.
        private static bool BeforeTimelineStartView(TimelineActionView __instance)
        {
            if (!_enabled || __instance == null) return true;
            try
            {
                bool isInvis = __instance.TryCast<InvisibilityActionView>() != null;
                if (!isInvis) return true;
                bool hasTimeline = __instance.Timeline != null;
                bool hasEffective = __instance.EffectiveTimeline != null;
                if (StealthPolicy.ShouldGuardEmptyTimeline(isInvis, hasTimeline, hasEffective))
                {
                    if (Interlocked.Increment(ref _timelineGuardLogs) <= 10)
                        Write("guarded empty Timeline on InvisibilityActionView.OnStartView");
                    return false;
                }
            }
            catch (Exception e) { Error("timeline-start-guard", e); }
            return true;
        }

        private static bool BeforeTimelineUpdateView(TimelineActionView __instance, float __0)
        {
            if (!_enabled || __instance == null) return true;
            try
            {
                bool isInvis = __instance.TryCast<InvisibilityActionView>() != null;
                if (!isInvis) return true;
                bool hasRunning = __instance.m_runningTimeline != null || __instance.Timeline != null;
                bool hasEffective = __instance.EffectiveTimeline != null;
                if (StealthPolicy.ShouldGuardEmptyTimeline(isInvis, hasRunning, hasEffective))
                    return false;
            }
            catch (Exception e) { Error("timeline-update-guard", e); }
            return true;
        }

        // ---- 4. Spectre utility rune (3603178977604993781) acquisition --------------------------

        private static void InitSpectreAndShop(Frame f)
        {
            var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
            if (spectre == null)
            {
                Write("spectre HeroRuneData missing: guid=" + StealthPolicy.SpectreRuneGuid);
                return;
            }

            // Ensure spectre is droppable and verify shipped IsUtility / action linkage.
            if (!spectre.CanBeDropped) spectre.CanBeDropped = true;
            long firstAction = spectre.Actions != null && spectre.Actions.Length > 0 ? spectre.Actions[0].Id.Value : 0;
            RuneDataRef runeRef = RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } });
            Write("spectre verified: guid=" + spectre.Guid.Value + " isUtility=" + spectre.IsUtility +
                  " canBeDropped=" + spectre.CanBeDropped + " action=" + firstAction +
                  " runeIndex=" + runeRef.m_index + " default=" + runeRef.IsDefault);

            if (_spectreInShop) StockEleanorSpectre(f, AllowShopRowsNow(f));
        }

        // Shared static VendorTableData assets: always strip our previous spectre entry first,
        // then append 1 unconditional spectre row when addRow is true (offline sessions).
        private static void StockEleanorSpectre(Frame f, bool addRow)
        {
            ConditionCollection always = null;
            if (addRow)
            {
                try { always = UnconditionalStockConditions(f); }
                catch (Exception e) { Error("eleanor-template", e); return; }
            }

            foreach (var (level, guid) in StealthPolicy.EleanorStockTables)
            {
                try
                {
                    var table = Asset<VendorTableData>(f, guid);
                    if (table == null) { Write("eleanor L" + level + " table missing: " + guid); continue; }
                    var kept = new List<VendorTableData.VendorTableItem>();
                    int removed = 0;
                    var old = table.Items;
                    if (old != null)
                    {
                        for (int k = 0; k < old.Length; ++k)
                        {
                            var row = old[k];
                            if (row?.Item != null && row.Item.ItemData.Id.Value == StealthPolicy.SpectreRuneGuid) ++removed;
                            else kept.Add(row);
                        }
                    }

                    int extra = addRow ? 1 : 0;
                    var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + extra);
                    for (int k = 0; k < kept.Count; ++k) items[k] = kept[k];
                    if (addRow)
                    {
                        items[kept.Count] = new VendorTableData.VendorTableItem
                        {
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } },
                                Level = 1,
                                Stack = new PersistentStackData { Count = 1 },
                                Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                    }
                    table.Items = items;
                    var back = table.Items;
                    if (back == null || back.Length != kept.Count + extra)
                        throw new InvalidOperationException("Items readback mismatch");
                    Write("eleanor L" + level + " table=" + guid + " shipped=" + kept.Count + " spectre=" + extra +
                          (removed > 0 ? " (replaced " + removed + ")" : ""));
                }
                catch (Exception e) { Error("eleanor-L" + level, e); }
            }
        }

        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, StealthPolicy.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) + N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0)
                throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }

        private static void TopUpEleanorSpectreShelves(Frame f)
        {
            _shelfTopUpDone = true;
            var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
            if (spectre == null) return;
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null) { Write("eleanor shelves SKIP: RuntimeActivity storage missing"); return; }

            var spectreRef = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } };
            foreach (var (level, guid) in StealthPolicy.EleanorRestockActivities)
            {
                try
                {
                    if (!lookup.ContainsKey(guid)) continue;
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = guid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid || InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;
                    if (InventoryAPI.GetItemMatchingCount(f, shelf, spectreRef, false) > 0)
                    {
                        Write("eleanor L" + level + " shelf=" + shelf.Raw + " already stocks spectre");
                        continue;
                    }
                    var item = ItemsAPI.Create(f, spectre, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                    if (item.IsValid)
                        InventoryAPI.TransferCount(f, shelf, item, 1, NewInventoryItemSource.Loot, true, false, false);
                    int after = InventoryAPI.GetItemMatchingCount(f, shelf, spectreRef, false);
                    Write("eleanor L" + level + " shelf=" + shelf.Raw + " added spectre count=" + after);
                }
                catch (Exception e) { Error("eleanor-shelf-L" + level, e); }
            }
        }

        private static void TryGrantSpectre(Frame f, EntityRef hero)
        {
            string name = HeroName(f, hero);
            if (!StealthPolicy.IsTargetCharacter(_targetCharacter, name))
            {
                if (hero.Raw != _lastRejectedHero)
                {
                    _lastRejectedHero = hero.Raw;
                    Write("spectre grant waiting: loaded character does not match configured grant_character");
                }
                return;
            }

            _grantedName = name;
            _grantDone = true;
            try
            {
                var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
                if (spectre == null) { Write("spectre grant SKIP: HeroRuneData missing"); return; }
                var id = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } };
                int before = InventoryAPI.GetItemMatchingCount(f, hero, id, true);
                if (!StealthPolicy.ShouldAwardSpectre(_grantRequested, f.IsVerified, hero.IsValid, before))
                {
                    Write("spectre grant SKIP: hero already holds count=" + before);
                    return;
                }
                var item = ItemsAPI.Create(f, spectre, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                bool added = item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false);
                int after = InventoryAPI.GetItemMatchingCount(f, hero, id, true);
                Write("GRANTED spectre entity=" + item.Raw + " added=" + added + " count " + before + " -> " + after);
            }
            catch (Exception e) { Error("grant-spectre", e); }
        }

        private static void TryGrantSpectreDirect(Frame f, EntityRef hero)
        {
            try
            {
                var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
                if (spectre == null) { Write("hub spectre grant SKIP: HeroRuneData missing"); return; }
                var id = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } };
                int before = InventoryAPI.GetItemMatchingCount(f, hero, id, true);
                if (before > 0)
                {
                    Write("hub spectre grant SKIP: hero already holds count=" + before);
                    return;
                }
                var item = ItemsAPI.Create(f, spectre, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                bool added = item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false);
                int after = InventoryAPI.GetItemMatchingCount(f, hero, id, true);
                Write("HUB GRANTED spectre entity=" + item.Raw + " added=" + added + " count " + before + " -> " + after);
            }
            catch (Exception e) { Error("hub-grant-spectre", e); }
        }
    }
}
