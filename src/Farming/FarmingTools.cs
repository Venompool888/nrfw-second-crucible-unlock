using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Farming
{
    public sealed partial class FarmingMod
    {
        private sealed class CustomToolState
        {
            internal CustomToolSpec Spec;
            internal ToolItemData Asset;
            internal volatile bool ViewReady;
        }

        private sealed class CustomToolViewState
        {
            internal CustomToolState Tool;
            internal ToolItemDataAsset Wrapper;
            internal LocalizedMessage NameMsg;
            internal bool AssetListed;
            internal bool ContextDetached;
        }

        private sealed class FarmingSession
        {
            internal IntPtr Storage, Manager;
            internal readonly Dictionary<long, CustomToolState> Tools = new();
            internal readonly Dictionary<ulong, SpawnedPlotRecord> Plots = new();
            internal int HeroFrames;
            internal bool ShelvesToppedUp;
            internal bool StarterGrantAttempted;
            internal bool WaterFillInitialized;
            internal bool ViewWaitLogged;
            internal int NextPlotSequence;

            internal bool ToolsViewReady
            {
                get
                {
                    if (Tools.Count < FarmingPolicy.CustomTools.Length) return false;
                    foreach (var t in Tools.Values)
                        if (!t.ViewReady) return false;
                    return true;
                }
            }
        }

        private static readonly object ToolViewContextLock = new();
        private static RuntimeAssetResolutionContext _toolViewContext;
        private static FarmingSession _toolViewSession;
        private static readonly Dictionary<long, CustomToolViewState> ToolViews = new();
        private static readonly HashSet<long> ToolViewFailures = new();
        private static bool _toolTemplateWaitLogged;
        private static IntPtr _itemOrderMap;
        private static int _itemOrderCount;
        private static bool _itemOrderFailed;

        private static void RegisterCustomTools(Frame f, InstanceDataStorageSystem storage, FarmingSession session)
        {
            var templateGuid = MakeGuid(FarmingPolicy.CopperShovelTemplateGuid);
            var templateShovel = Asset<GenericToolItemData>(f, FarmingPolicy.CopperShovelTemplateGuid)
                ?? throw new InvalidOperationException("shipped copperShovel GenericToolItemData missing");

            var templateAttach = storage.Resolve(new ItemAttachmentsId { InternalId = templateGuid.Value }).Get(f);
            if (templateAttach == null || templateAttach.ItemData.IsDefault || templateAttach.CommodityData.IsDefault || templateAttach.EquipmentData.IsDefault)
                throw new InvalidOperationException("shipped copperShovel ItemAttachments incomplete");

            var templateCommodity = templateAttach.CommodityData.Get(f)
                ?? throw new InvalidOperationException("shipped copperShovel CommodityData missing");
            var templateEquip = templateAttach.EquipmentData.Get(f)
                ?? throw new InvalidOperationException("shipped copperShovel EquipmentData missing");

            // Verify shipped farming actions exist before binding.
            if (Asset<ActionData>(f, FarmingPolicy.HoeToolUseActionGuid) == null)
                throw new InvalidOperationException("shipped hoeToolUseActionData missing");
            if (Asset<ActionData>(f, FarmingPolicy.WateringCanToolUseActionGuid) == null)
                throw new InvalidOperationException("shipped wateringCanToolUseData missing");
            if (Asset<ActionData>(f, FarmingPolicy.RefillWateringCanActionGuid) == null)
                throw new InvalidOperationException("shipped refillWateringCanActionData missing");
            if (Asset<ActionData>(f, FarmingPolicy.RefillWateringCanFromWellActionGuid) == null)
                throw new InvalidOperationException("shipped refillWateringCanFromWellActionData missing");

            foreach (var spec in FarmingPolicy.CustomTools)
            {
                try
                {
                    var state = RegisterSingleTool(f, storage, templateShovel, templateCommodity, templateEquip, spec);
                    session.Tools[spec.ItemGuid] = state;
                }
                catch (Exception e)
                {
                    Write("tool " + spec.Key + " SIM NOT READY: " + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        private static CustomToolState RegisterSingleTool(
            Frame f,
            InstanceDataStorageSystem storage,
            GenericToolItemData templateShovel,
            CommodityData templateCommodity,
            EquipmentData templateEquip,
            CustomToolSpec spec)
        {
            var itemGuid = MakeGuid(spec.ItemGuid);
            var itemDataGuid = MakeGuid(spec.ItemDataGuid);

            if (f.DynamicAssetDB.FindAsset(itemGuid) != null)
                throw new InvalidOperationException("dynamic asset GUID collision " + spec.Key);
            if (storage.m_storageItemData.m_lookup.ContainsKey(itemDataGuid.Value))
                throw new InvalidOperationException("ItemData GUID collision " + spec.Key);
            if (storage.m_storageCommodityData.m_lookup.ContainsKey(itemGuid.Value))
                throw new InvalidOperationException("CommodityData GUID collision " + spec.Key);
            if (storage.m_storageEquipmentData.m_lookup.ContainsKey(itemGuid.Value))
                throw new InvalidOperationException("EquipmentData GUID collision " + spec.Key);
            if (storage.m_storageItemAttachments.m_lookup.ContainsKey(itemGuid.Value))
                throw new InvalidOperationException("ItemAttachments GUID collision " + spec.Key);

            string path = "NRFW/Farming/Tools/" + spec.Key;
            ToolItemData toolAsset;
            if (spec.IsWateringCan)
            {
                var wc = new WateringCanToolItemData();
                CopyToolBaseFields(templateShovel, wc);
                wc.Path = path;
                wc.Guid = default;
                wc.RefillFromWaterSourceAction = new AssetRefActionData { Id = MakeGuid(FarmingPolicy.RefillWateringCanActionGuid) };
                wc.RefillFromWellAction = new AssetRefActionData { Id = MakeGuid(FarmingPolicy.RefillWateringCanFromWellActionGuid) };
                var drain = default(FP);
                drain.RawValue = FarmingPolicy.WateringCanDrainRateRaw;
                wc.WaterDrainRate = drain;
                toolAsset = wc;
            }
            else
            {
                toolAsset = CloneAsset(f, templateShovel, path);
            }

            toolAsset.UseAction = new AssetRefActionData { Id = MakeGuid(spec.UseActionGuid) };
            var itemType = templateShovel.ItemType;
            itemType.ToolType = (ToolType)spec.ToolType;
            toolAsset.ItemType = itemType;
            toolAsset.ThomasApproved = true;
            toolAsset.CanBeSold = true;
            toolAsset.CanBeDropped = true;
            toolAsset.CanBeDestroyed = true;
            toolAsset.BaseItemValue = spec.BaseItemValue;
            toolAsset.MaxItemsInStack = 1;
            toolAsset.CraftingIngredients = new Il2CppReferenceArray<ItemReagentData>(0);

            f.AddAsset(toolAsset, itemGuid);
            if (f.DynamicAssetDB.FindAsset(itemGuid)?.Pointer != toolAsset.Pointer ||
                toolAsset.Guid.Value != itemGuid.Value ||
                toolAsset.UseAction.Id.Value != spec.UseActionGuid)
                throw new InvalidOperationException("AddAsset readback failed for " + spec.Key);

            var oldItemRef = new AssetRefHeroItemData { Id = itemGuid };
            var itemData = new ItemData { Guid = itemDataGuid, OldItemData = oldItemRef };
            var commodity = new CommodityData
            {
                Guid = itemGuid,
                MaxItemsInStack = 1,
                SalePrice = spec.BaseItemValue,
                ItemValue = spec.BaseItemValue,
                CanBeSold = true,
                CanBeDestroyed = true,
                FilterType = templateCommodity.FilterType,
            };
            var equipData = new EquipmentData { Guid = itemGuid, EquipType = templateEquip.EquipType };
            var attachments = new ItemAttachments { Guid = itemGuid, OldItemId = oldItemRef };

            attachments.ItemData = storage.Add(itemData);
            attachments.CommodityData = storage.Add(commodity);
            attachments.EquipmentData = storage.Add(equipData);
            var attached = storage.Add(attachments).Get(f);

            if (attached == null || attached.Pointer != attachments.Pointer ||
                storage.Resolve(new ItemAttachmentsId { InternalId = itemGuid.Value }).Get(f)?.Pointer != attachments.Pointer)
                throw new InvalidOperationException("ItemAttachments readback failed for " + spec.Key);

            var resolvedToolType = toolAsset.GetToolType(f);
            Write("tool " + spec.Key + " SIM READY guid=0x" + spec.ItemGuid.ToString("X16") +
                  " action=" + spec.UseActionGuid + " farmToolType=" + resolvedToolType +
                  " isWateringCan=" + spec.IsWateringCan);
            return new CustomToolState { Spec = spec, Asset = toolAsset };
        }

        private static void CopyToolBaseFields(GenericToolItemData src, WateringCanToolItemData dst)
        {
            // EquippableItemData & ToolItemData fields
            dst.DamageDealtPerHit = src.DamageDealtPerHit;
            dst.ItemCoreStatsModifiers = src.ItemCoreStatsModifiers;
            dst.BaseAttributes = src.BaseAttributes;

            // HeroItemData fields
            dst.ItemType = src.ItemType;
            dst.ThomasApproved = true;
            dst.ReadyForReview = src.ReadyForReview;
            dst.DropLevel = src.DropLevel;
            dst.DropFrequency = src.DropFrequency;
            dst.DropRegion = src.DropRegion;
            dst.MaxItemsInStack = 1;
            dst.EquipmentOnly = src.EquipmentOnly;
            dst.CanBeSold = true;
            dst.CanBeDestroyed = true;
            dst.CanBeDropped = true;
            dst.CanBeDroppedOnDeath = src.CanBeDroppedOnDeath;
            dst.BaseItemValue = src.BaseItemValue;
            dst.PlagueValue = src.PlagueValue;
            dst.DistributeWhenLooted = src.DistributeWhenLooted;
            dst.LegacySalePrice = src.LegacySalePrice;
            dst.LegacySellPrice = src.LegacySellPrice;
            dst.UniqueItemConfig = src.UniqueItemConfig;
            dst.HandType = src.HandType;
            dst.UpgradeTemplate = src.UpgradeTemplate;
            dst.CraftingIngredients = new Il2CppReferenceArray<ItemReagentData>(0);
            dst.CraftedQuantityOverride = src.CraftedQuantityOverride;
            dst.RequiredLearnedRecipe = src.RequiredLearnedRecipe;
            dst.CraftingStations = src.CraftingStations;
            dst.PlagueAmplifier = src.PlagueAmplifier;
            dst.FilterType = src.FilterType;
        }

        private static T CloneAsset<T>(Frame f, T original, string path) where T : AssetObject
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

        // ---- Main thread: register tool Unity wrappers, 3D prefabs, localized names, and sort order ----

        private static void DetachToolAssetFromContext(RuntimeAssetResolutionContext ctx, CustomToolViewState view)
        {
            if (ctx == null || view?.Tool == null) return;
            var guid = MakeGuid(view.Tool.Spec.ItemGuid);
            if (view.Wrapper != null && ctx.m_loadedWrappers != null &&
                ctx.m_loadedWrappers.TryGetValue(guid, out var old) && old?.Pointer == view.Wrapper.Pointer)
                ctx.m_loadedWrappers.Remove(guid);
            if (ctx.m_assetByGuid != null && view.Tool.Asset != null &&
                ctx.m_assetByGuid.TryGetValue(guid, out var asset) && asset?.Pointer == view.Tool.Asset.Pointer)
                ctx.m_assetByGuid.Remove(guid);
            if (view.AssetListed && view.Tool.Asset != null && ctx.m_allAssets != null)
            {
                ctx.m_allAssets.Remove(view.Tool.Asset);
                view.AssetListed = false;
            }
        }

        // Simulation-thread AfterCreateSystems runs before InitializeContentSystem.OnInit / SelectionSystem.GetLootSelectionPool.
        // Detach stale 0xC000... HeroItemData entries from ResourceManager before asset validation iterates m_allAssets.
        private static void DetachStaleToolViewsFromContext()
        {
            lock (ToolViewContextLock)
            {
                var ctx = _toolViewContext;
                if (ctx == null || ToolViews.Count == 0) return;
                try
                {
                    foreach (var v in ToolViews.Values)
                    {
                        if (v.ContextDetached) continue;
                        v.ContextDetached = true;
                        if (v.Tool != null) v.Tool.ViewReady = false;
                        DetachToolAssetFromContext(ctx, v);
                    }
                }
                catch (Exception e) { Error("detach-tool-views", e); }
            }
        }

        private static void RetireToolViews(IntPtr currentResolver)
        {
            CustomToolViewState[] records;
            lock (ToolViewContextLock)
            {
                var oldCtx = _toolViewContext;
                records = new CustomToolViewState[ToolViews.Count];
                ToolViews.Values.CopyTo(records, 0);
                foreach (var v in records)
                {
                    if (v.Tool != null) v.Tool.ViewReady = false;
                    if (!v.ContextDetached && oldCtx != null && oldCtx.Pointer == currentResolver)
                    {
                        try { DetachToolAssetFromContext(oldCtx, v); }
                        catch (Exception e) { Error("retire-tool-view", e); }
                    }
                    v.ContextDetached = true;
                    v.AssetListed = false;
                }
                ToolViews.Clear();
                ToolViewFailures.Clear();
                _toolViewContext = null;
                _toolViewSession = null;
                _toolTemplateWaitLogged = false;
                _itemOrderCount = 0;
            }
            foreach (var v in records)
            {
                try { if (v?.NameMsg != null) UnityObject.Destroy(v.NameMsg); }
                catch (Exception e) { Error("retire-tool-namemsg", e); }
                try { if (v?.Wrapper != null) UnityObject.Destroy(v.Wrapper); }
                catch (Exception e) { Error("retire-tool-wrapper", e); }
            }
        }

        private static void RemoveToolView(RuntimeAssetResolutionContext ctx, CustomToolViewState view)
        {
            lock (ToolViewContextLock)
            {
                if (ctx != null && view != null && !view.ContextDetached)
                {
                    DetachToolAssetFromContext(ctx, view);
                    view.ContextDetached = true;
                }
            }
            if (view?.NameMsg != null) UnityObject.Destroy(view.NameMsg);
            if (view?.Wrapper != null) UnityObject.Destroy(view.Wrapper);
        }

        private static void PumpToolViews()
        {
            try
            {
                var session = _session;
                if (session == null && _toolViewSession == null) return;
                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;
                if (_toolViewSession != null && (session != _toolViewSession ||
                    resolver?.Pointer != _toolViewContext?.Pointer ||
                    manager?.Pointer != _toolViewSession.Manager))
                {
                    RetireToolViews(resolver?.Pointer ?? IntPtr.Zero);
                    RetirePlotViews();
                }

                if (session == null || session.Tools.Count == 0) return;
                var ctx = manager?.Pointer == session.Manager
                    ? _toolViewContext ?? resolver?.TryCast<RuntimeAssetResolutionContext>()
                    : null;
                if (ctx == null || ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null || ctx.m_allAssets == null)
                {
                    if (!session.ViewWaitLogged)
                    {
                        session.ViewWaitLogged = true;
                        Write("tool VIEW waiting for runtime resolver");
                    }
                    return;
                }

                lock (ToolViewContextLock)
                {
                    if (_session != session) return;
                    _toolViewSession = session;
                    _toolViewContext = ctx;
                }
                EnsureItemSortOrder();

                if (ToolViews.Count + ToolViewFailures.Count >= session.Tools.Count) return;

                if (!ctx.TryFindWrapperImpl(MakeGuid(FarmingPolicy.CopperShovelTemplateGuid), out var shovelBase, true))
                {
                    if (!_toolTemplateWaitLogged)
                    {
                        _toolTemplateWaitLogged = true;
                        Write("tool VIEW waiting for shipped copperShovel wrapper");
                    }
                    return;
                }

                var shovelWrapper = shovelBase?.TryCast<GenericToolItemDataAsset>();
                if (shovelWrapper == null) return;

                foreach (var tool in session.Tools.Values)
                {
                    long id = tool.Spec.ItemGuid;
                    if (ToolViews.ContainsKey(id) || ToolViewFailures.Contains(id)) continue;
                    if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer) return;
                    var viewState = new CustomToolViewState { Tool = tool };
                    try
                    {
                        if (!RegisterSingleToolView(ctx, viewState, shovelWrapper, session)) return;
                        Write("tool " + tool.Spec.Key + " VIEW READY prefab=" + tool.Spec.PrefabGuidHex);
                    }
                    catch (Exception e)
                    {
                        ToolViewFailures.Add(id);
                        Write("tool " + tool.Spec.Key + " VIEW FAILED: " + e.GetType().Name + ": " + e.Message);
                        try { RemoveToolView(ctx, viewState); } catch { }
                    }
                }
                EnsureItemSortOrder();
            }
            catch (Exception e) { Error("pump-tool-views", e); }
        }

        private static bool RegisterSingleToolView(
            RuntimeAssetResolutionContext ctx,
            CustomToolViewState viewState,
            GenericToolItemDataAsset shovelTemplate,
            FarmingSession session)
        {
            var spec = viewState.Tool.Spec;
            var guid = MakeGuid(spec.ItemGuid);

            ToolItemDataAsset wrapper;
            if (spec.IsWateringCan)
            {
                var wcWrapper = ScriptableObject.CreateInstance<WateringCanToolItemDataAsset>();
                if (wcWrapper == null) throw new InvalidOperationException("CreateInstance<WateringCanToolItemDataAsset> failed");
                wcWrapper.ItemIcon = shovelTemplate.ItemIcon;
                wcWrapper.ItemTexture = shovelTemplate.ItemTexture;
                wcWrapper.ItemIconRef = shovelTemplate.ItemIconRef;
                wcWrapper.ItemTextureRef = shovelTemplate.ItemTextureRef;
                wcWrapper.DescriptionData = shovelTemplate.DescriptionData;
                wcWrapper.OutOfResourceMessageRef = shovelTemplate.OutOfResourceMessageRef;
                wrapper = wcWrapper;
            }
            else
            {
                var hoeWrapper = UnityObject.Instantiate(shovelTemplate);
                if (hoeWrapper == null) throw new InvalidOperationException("Instantiate copperShovel wrapper failed");
                wrapper = hoeWrapper;
            }

            wrapper.AssetGuid = guid;
            wrapper.hideFlags = HideFlags.DontSave;
            string displayName = _useEnglish ? spec.NameEn : spec.NameZh;
            wrapper.name = displayName;

            if (FarmingPolicy.TryParsePooledPrefabGuid(spec.PrefabGuidHex, out ulong d1, out ulong d2))
            {
                var sguid = new SerializableGuid(d1, d2);
                wrapper.PrefabRef = new PooledPrefabRef { Guid = sguid };
            }

            if (shovelTemplate.ItemNameMsg != null)
            {
                var msg = UnityObject.Instantiate(shovelTemplate.ItemNameMsg);
                if (msg != null)
                {
                    msg.hideFlags = HideFlags.DontSave;
                    msg.Id = "nrfw.farming." + spec.Key + ".Name";
                    msg.English = spec.NameEn;
                    msg.SimplifiedChinese = displayName;
                    msg.TraditionalChinese = displayName;
                    msg.French = spec.NameEn;
                    msg.Italian = spec.NameEn;
                    msg.German = spec.NameEn;
                    msg.Spanish = spec.NameEn;
                    msg.BrazilianPortuguese = spec.NameEn;
                    msg.Korean = spec.NameEn;
                    msg.Russian = spec.NameEn;
                    msg.Japanese = spec.NameEn;
                    msg.Polish = spec.NameEn;
                    wrapper.ItemNameMsg = msg;
                    viewState.NameMsg = msg;
                }
            }

            viewState.Wrapper = wrapper;
            lock (ToolViewContextLock)
            {
                if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    if (viewState.NameMsg != null) { UnityObject.Destroy(viewState.NameMsg); viewState.NameMsg = null; }
                    UnityObject.Destroy(wrapper);
                    viewState.Wrapper = null;
                    return false;
                }
                if (ctx.m_assetByGuid.ContainsKey(guid) || ctx.m_loadedWrappers.ContainsKey(guid))
                    throw new InvalidOperationException("resolver GUID collision 0x" + spec.ItemGuid.ToString("X16"));

                ctx.m_assetByGuid.Add(guid, viewState.Tool.Asset);
                ctx.m_loadedWrappers.Add(guid, wrapper);
                ctx.m_allAssets.Add(viewState.Tool.Asset);
                viewState.AssetListed = true;

                if (!ctx.TryFindWrapperImpl(guid, out var found, false) || found?.Pointer != wrapper.Pointer)
                    throw new InvalidOperationException("TryFindWrapperImpl readback failed for " + spec.Key);

                ToolViews[spec.ItemGuid] = viewState;
                viewState.Tool.ViewReady = true;
            }
            return true;
        }

        // Ensures both custom tools AND all 11 native seeds exist in InventoryHelper.s_hierarchicalItemTypeMap
        // so Grinnich's buy screen and the player inventory never throw KeyNotFoundException when sorting.
        private static void EnsureItemSortOrder()
        {
            if (_itemOrderFailed) return;
            try
            {
                int ready = ToolViews.Count;
                if (ready == 0) return;
                var map = InventoryHelper.s_hierarchicalItemTypeMap;
                if (map == null || (map.Pointer == _itemOrderMap && ready == _itemOrderCount)) return;

                var shovelKey = new AssetRefHeroItemData { Id = MakeGuid(FarmingPolicy.CopperShovelTemplateGuid) };
                int toolOrder = map.TryGetValue(shovelKey, out int o) ? o : map.Count;
                int added = 0;

                foreach (long id in ToolViews.Keys)
                {
                    var key = new AssetRefHeroItemData { Id = MakeGuid(id) };
                    if (!map.ContainsKey(key)) { map[key] = toolOrder; ++added; }
                }

                // Also ensure all 11 shipped native seeds have valid sort entries.
                int seedOrder = map.Count;
                foreach (var seed in FarmingPolicy.Seeds)
                {
                    var key = new AssetRefHeroItemData { Id = MakeGuid(seed.SeedGuid) };
                    if (map.TryGetValue(key, out int existing)) { seedOrder = existing; break; }
                }
                foreach (var seed in FarmingPolicy.Seeds)
                {
                    var key = new AssetRefHeroItemData { Id = MakeGuid(seed.SeedGuid) };
                    if (!map.ContainsKey(key)) { map[key] = seedOrder; ++added; }
                }

                _itemOrderMap = map.Pointer;
                _itemOrderCount = ready;
                Write("item sort order ensured: added=" + added + " entries=" + map.Count);
            }
            catch (Exception e)
            {
                _itemOrderFailed = true;
                Write("item sort order FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Ensures the hero's watering can starts full the first time they acquire/hold it in a session,
        // while keeping native water drain & refill-from-well/water-source behavior intact afterwards.
        private static unsafe void EnsureInitialWaterFill(Frame f, EntityRef hero, FarmingSession session)
        {
            if (session.WaterFillInitialized) return;
            try
            {
                var wcKey = new AssetRefHeroItemData { Id = MakeGuid(FarmingPolicy.WateringCanItemGuid) };
                if (InventoryAPI.GetItemMatchingCount(f, hero, wcKey, true) <= 0) return;
                session.WaterFillInitialized = true;
                var toolComp = TryGetCompPtr<HeroToolComponent>(f, hero, ref _heroToolCompIdx, "HeroToolComponent");
                if (toolComp == null) return;
                if (toolComp->WateringCanWaterFillPercentage.RawValue <= 0)
                {
                    toolComp->WateringCanWaterFillPercentage.RawValue = FarmingPolicy.FullWaterLevelRaw;
                    Write("initialized watering can fill to 100% for hero=" + hero.Raw);
                }
            }
            catch (Exception e) { Error("water-fill", e); }
        }

        private static void AfterItemGetName(HeroItemDataAsset __instance, ref string __result)
        {
            if (!_enabled || __instance == null) return;
            var spec = FarmingPolicy.FindCustomTool(__instance.AssetGuid.Value);
            if (spec != null) __result = _useEnglish ? spec.NameEn : spec.NameZh;
        }

        private static void AfterItemGetDescription(HeroItemDataAsset __instance, ref string __result)
        {
            if (!_enabled || __instance == null) return;
            var spec = FarmingPolicy.FindCustomTool(__instance.AssetGuid.Value);
            if (spec != null) __result = _useEnglish ? spec.DescEn : spec.DescZh;
        }
    }
}
