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
            _invisDieLogs = _visualAttachLogs = _timelineGuardLogs = 0;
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
            bool on = _invisibilitySystem.IsEnabledInHierarchy(f);
            if (!on)
            {
                _invisibilitySystem.Enable(f);
                Write("ENABLED InvisibilitySystem (was off); now=" + _invisibilitySystem.IsEnabledInHierarchy(f));
            }
            else if (_invisibilityEnableChecks == 0)
            {
                Write("InvisibilitySystem enabled");
            }
            ++_invisibilityEnableChecks;
        }

        // ---- 2. Invisibility diagnostics --------------------------------------------------------

        private static void AfterInvisibilityActionExecute(InvisibilityActionData __instance, Frame __0, EntityRef __1, bool __result)
        {
            try
            {
                if (!Active("execute") || !_enabled || __0 == null || _invisExecLogs >= 20) return;
                if (__0.IsVerified) { Write("invisibility Execute action=" + (__instance?.Guid.Value ?? 0) + " entity=" + __1.Raw + " ok=" + __result); ++_invisExecLogs; }
                Success("execute");
            }
            catch (Exception e) { Error("execute", e); }
        }

        private static void AfterInvisibilityDamageResolved(Frame __0, Damage __1, DamageResponse __2)
        {
            try
            {
                if (!Active("damage") || !_enabled || __0 == null || _invisBreakLogs >= 5) return;
                if (__0.IsVerified) { Write("InvisibilitySystem.OnDamageResolved hit entity=" + __1.HitEntity.Raw); ++_invisBreakLogs; }
                Success("damage");
            }
            catch (Exception e) { Error("damage", e); }
        }

        private static void AfterInvisibilityPlayerDied(Frame __0, EntityRef __1, Damage __2, DamageResponse __3, int __4)
        {
            try
            {
                if (!Active("died") || !_enabled || __0 == null || _invisDieLogs >= 5) return;
                if (__0.IsVerified) { Write("InvisibilitySystem.OnPlayerDied entity=" + __1.Raw); ++_invisDieLogs; }
                Success("died");
            }
            catch (Exception e) { Error("died", e); }
        }

        // ---- 3. HeroView dynamic InvisibilityVisualEffect & empty-timeline guard ----------------

        private static void AfterHeroViewOnEnable(HeroView __instance)
        {
            try { if (Active("visual-enable")) { EnsureInvisibilityVisualEffect(__instance, "OnEnable"); Success("visual-enable"); } }
            catch (Exception e) { Error("visual-enable", e); }
        }

        private static void AfterHeroViewBoundToEntity(HeroView __instance, Frame __0, EntityRef __1)
        {
            try { if (Active("visual-bound")) { EnsureInvisibilityVisualEffect(__instance, "OnBoundToEntity"); Success("visual-bound"); } }
            catch (Exception e) { Error("visual-bound", e); }
        }

        private static void EnsureInvisibilityVisualEffect(HeroView heroView, string stage)
        {
            if (!_enabled || heroView == null) return;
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
                    effect.enabled = false;
                    effect.enabled = true;
                }
                if (added || effect.m_renderers == null || effect.m_renderers.Count == 0)
                {
                    effect.RefreshRenderers();
                }
                if (added && Interlocked.Increment(ref _visualAttachLogs) <= 20)
                    Write("attached InvisibilityVisualEffect on HeroView (" + stage + ") go=" + go.name +
                          " renderers=" + (effect.m_renderers?.Count ?? -1));
            }
        }

        private static void BeforeInvisibilityActivated(InvisibilityVisualEffect __instance, EventInvisibilityActivated __0)
        {
            try
            {
                if (!Active("invis-activated-prep") || !_enabled || __instance == null) return;
                if (__instance.m_entityView == null)
                    __instance.m_entityView = __instance.gameObject?.GetComponent(Il2CppType.Of<Il2CppMoon.Forsaken.EntityView>())?.TryCast<Il2CppMoon.Forsaken.EntityView>();
                if (__instance.m_renderers == null || __instance.m_renderers.Count == 0)
                    __instance.RefreshRenderers();
                Success("invis-activated-prep");
            }
            catch (Exception e) { Error("invis-activated-prep", e); }
        }

        // Shipped InvisibilityActionView (spectreView.prefab) has empty Timeline and 0 serialized bindings.
        // Skip TimelineActionView playback cleanly so no NullReferenceException fires while InvisibilityVisualEffect
        // drives the alpha fade and shader state.
        private static bool BeforeTimelineStartView(TimelineActionView __instance)
        {
            try
            {
                if (!Active("timeline-start-guard") || !_enabled || __instance == null) return true;
                bool isInvis = __instance.TryCast<InvisibilityActionView>() != null;
                if (!isInvis) return true;
                bool hasTimeline = __instance.Timeline != null || __instance.m_runningTimeline != null;
                bool hasEffective = __instance.EffectiveTimeline != null;
                Success("timeline-start-guard");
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
            try
            {
                if (!Active("timeline-update-guard") || !_enabled || __instance == null) return true;
                bool isInvis = __instance.TryCast<InvisibilityActionView>() != null;
                if (!isInvis) return true;
                bool hasRunning = __instance.m_runningTimeline != null || __instance.Timeline != null;
                bool hasEffective = __instance.EffectiveTimeline != null;
                Success("timeline-update-guard");
                if (StealthPolicy.ShouldGuardEmptyTimeline(isInvis, hasRunning, hasEffective))
                    return false;
            }
            catch (Exception e) { Error("timeline-update-guard", e); }
            return true;
        }

        // ---- 4. Spectre utility rune (3603178977604993781) acquisition --------------------------

        private static bool InitSpectreAndShop(Frame f)
        {
            var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
            if (spectre == null || f.InstanceDataStorage?.m_storageItemAttachments?.m_lookup?.ContainsKey(StealthPolicy.SpectreRuneGuid) != true) return false;
            long firstAction = spectre.Actions != null && spectre.Actions.Length > 0 ? spectre.Actions[0].Id.Value : 0;
            RuneDataRef runeRef = RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } });
            if (runeRef.IsDefault || !spectre.IsUtility || firstAction != StealthPolicy.SpectreActionGuid) return false;
            if (!spectre.CanBeDropped)
            {
                RestoreAssets.Add(() => { if (spectre.CanBeDropped) spectre.CanBeDropped = false; });
                spectre.CanBeDropped = true;
            }
            Write("spectre verified: guid=" + spectre.Guid.Value + " isUtility=" + spectre.IsUtility +
                  " canBeDropped=" + spectre.CanBeDropped + " action=" + firstAction +
                  " runeIndex=" + runeRef.m_index + " default=" + runeRef.IsDefault);

            return true;
        }

        private static void StockEleanorSpectre(Frame f)
        {
            var always = UnconditionalStockConditions(f);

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

                    if (removed != 0) continue; // Native/another mod owns an existing row.
                    const int extra = 1;
                    var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + extra);
                    for (int k = 0; k < kept.Count; ++k) items[k] = kept[k];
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
                    var owned = items[kept.Count];
                    RestoreShopRows.Add(() =>
                    {
                        var current = table.Items;
                        if (current == null) return;
                        var rest = new List<VendorTableData.VendorTableItem>();
                        foreach (var row in current) if (row?.Pointer != owned.Pointer) rest.Add(row);
                        if (rest.Count == current.Length) return;
                        bool original = rest.Count == (old?.Length ?? 0);
                        for (int i = 0; original && i < rest.Count; ++i) original = rest[i]?.Pointer == old[i]?.Pointer;
                        table.Items = original ? old : new Il2CppReferenceArray<VendorTableData.VendorTableItem>(rest.ToArray());
                    });
                    table.Items = items;
                    var back = table.Items;
                    if (back == null || back.Length != kept.Count + extra)
                        throw new InvalidOperationException("Items readback mismatch");
                    Write("eleanor L" + level + " table=" + guid + " shipped=" + kept.Count + " spectre=" + extra);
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

        private static bool GiveSpectre(Frame f, EntityRef hero)
        {
            var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
            if (spectre == null) return false;
            var id = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } };
            int before = InventoryAPI.GetItemMatchingCount(f, hero, id, true);
            bool added = false;
            if (before == 0)
            {
                var item = ItemsAPI.Create(f, spectre, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                added = item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false);
            }
            int after = before > 0 ? before : InventoryAPI.GetItemMatchingCount(f, hero, id, true);
            bool confirmed = StealthPolicy.GrantConfirmed(before, added, after);
            Write("spectre grant epoch=" + _binding.Epoch + " hero=" + hero.Raw + " added=" + added + " count=" + before + "->" + after + " confirmed=" + confirmed);
            return confirmed;
        }
    }
}
