using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private static readonly object BossViewContextLock = new();
        private static RuntimeAssetResolutionContext _bossViewContext;
        private static BossSession _bossViewSession;
        private static readonly Dictionary<long, BossView> BossViews = new();
        private static readonly HashSet<long> BossViewFailures = new();
        private static bool _bossViewWaitLogged;

        private sealed class BossView
        {
            internal BossRune Rune;
            internal HeroRuneDataAsset Item;
            internal RaiseMinionActionDataAsset Action;
            internal bool ItemListed, ActionListed;
            internal bool ContextDetached;
            internal LocalizedMessage NameMsg;
        }

        private static void DetachBossWrapperFromContext(RuntimeAssetResolutionContext ctx, AssetObject data, AssetBase wrapper, bool listed)
        {
            if (ctx == null || data == null) return;
            var guid = data.Guid;
            if (wrapper != null && ctx.m_loadedWrappers != null &&
                ctx.m_loadedWrappers.TryGetValue(guid, out var old) && old?.Pointer == wrapper.Pointer)
                ctx.m_loadedWrappers.Remove(guid);
            if (ctx.m_assetByGuid != null &&
                ctx.m_assetByGuid.TryGetValue(guid, out var asset) && asset?.Pointer == data.Pointer)
                ctx.m_assetByGuid.Remove(guid);
            if (listed && ctx.m_allAssets != null)
                ctx.m_allAssets.Remove(data);
        }

        // Simulation-thread AfterCreateSystems runs before InitializeContentSystem.OnInit / SelectionSystem.GetLootSelectionPool.
        // Detach stale 0xC000... HeroItemData entries from ResourceManager before asset validation iterates m_allAssets.
        private static void DetachStaleBossViewsFromContext()
        {
            lock (BossViewContextLock)
            {
                var ctx = _bossViewContext;
                if (ctx == null) return;
                try
                {
                    foreach (var view in BossViews.Values)
                    {
                        if (view.ContextDetached) continue;
                        view.ContextDetached = true;
                        if (view.Rune != null) view.Rune.ViewReady = false;
                        DetachBossWrapperFromContext(ctx, view.Rune?.Item, view.Item, view.ItemListed);
                        DetachBossWrapperFromContext(ctx, view.Rune?.Action, view.Action, view.ActionListed);
                        view.ItemListed = false;
                        view.ActionListed = false;
                    }
                    var codex = _bossCodexView;
                    if (codex != null && !codex.ContextDetached)
                    {
                        codex.ContextDetached = true;
                        if (codex.Codex != null)
                        {
                            codex.Codex.ViewReady = false;
                            codex.Codex.ArmamentViewMapped = false;
                        }
                        DetachBossWrapperFromContext(ctx, codex.Codex?.Item, codex.Item, codex.ItemListed);
                        codex.ItemListed = false;
                    }
                }
                catch (Exception e) { BossError("VIEW detach", e); }
            }
        }

        private static void RetireBossViews(IntPtr currentResolver)
        {
            BossView[] views;
            BossCodexView codexView;
            RuntimeAssetResolutionContext oldCtx;
            lock (BossViewContextLock)
            {
                oldCtx = _bossViewContext;
                views = new BossView[BossViews.Count];
                BossViews.Values.CopyTo(views, 0);
                foreach (var view in views)
                {
                    if (view.Rune != null) view.Rune.ViewReady = false;
                    if (!view.ContextDetached && oldCtx != null && oldCtx.Pointer == currentResolver)
                    {
                        try
                        {
                            DetachBossWrapperFromContext(oldCtx, view.Rune?.Item, view.Item, view.ItemListed);
                            DetachBossWrapperFromContext(oldCtx, view.Rune?.Action, view.Action, view.ActionListed);
                        }
                        catch (Exception e) { BossError("VIEW detach", e); }
                    }
                    view.ContextDetached = true;
                    view.ItemListed = false;
                    view.ActionListed = false;
                }

                codexView = _bossCodexView;
                if (codexView != null)
                {
                    if (codexView.Codex != null)
                    {
                        codexView.Codex.ViewReady = false;
                        codexView.Codex.ArmamentViewMapped = false;
                    }
                    if (!codexView.ContextDetached && oldCtx != null && oldCtx.Pointer == currentResolver)
                    {
                        try { DetachBossWrapperFromContext(oldCtx, codexView.Codex?.Item, codexView.Item, codexView.ItemListed); }
                        catch (Exception e) { BossError("codex VIEW detach", e); }
                    }
                    codexView.ContextDetached = true;
                    codexView.ItemListed = false;
                    _bossCodexView = null;
                }

                BossViews.Clear();
                BossViewFailures.Clear();
                _bossOrderCount = 0;
                _bossNameCount = 0;
                _bossNameWaitLogged = false;
                _bossCodexViewFailed = false;
                _bossCodexWaitLogged = false;
                _bossViewContext = null;
                _bossViewSession = null;
                _bossViewWaitLogged = false;
            }

            foreach (var view in views)
            {
                try
                {
                    if (view.Item != null) { UnityObject.Destroy(view.Item); view.Item = null; }
                    if (view.Action != null) { UnityObject.Destroy(view.Action); view.Action = null; }
                    if (view.NameMsg != null) { UnityObject.Destroy(view.NameMsg); view.NameMsg = null; }
                }
                catch (Exception e) { BossError("VIEW remove", e); }
            }
            if (codexView != null)
            {
                try { DestroyBossCodexViewResources(codexView); }
                catch (Exception e) { BossError("codex VIEW remove", e); }
            }
        }

        private static void PumpBossViews()
        {
            try
            {
                var session = _bossSession;
                if (session == null && _bossViewSession == null) return;
                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;
                if (_bossViewSession != null && (session != _bossViewSession || resolver?.Pointer != _bossViewContext?.Pointer ||
                    manager?.Pointer != _bossViewSession.Manager))
                    RetireBossViews(resolver?.Pointer ?? IntPtr.Zero);
                if (session == null || (session.Runes.Count == 0 && session.Codex == null)) return;
                var ctx = manager?.Pointer == session.Manager ? _bossViewContext ?? resolver?.TryCast<RuntimeAssetResolutionContext>() : null;
                if (ctx == null || ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null || ctx.m_allAssets == null)
                {
                    if (!session.ViewContextWaitLogged)
                    {
                        session.ViewContextWaitLogged = true;
                        Write("boss-runes VIEW waiting for runtime resolver; frame manager=" + session.Manager + "; view manager=" + manager?.Pointer);
                    }
                    return;
                }
                lock (BossViewContextLock)
                {
                    if (_bossSession != session) return;
                    _bossViewSession = session;
                    _bossViewContext = ctx;
                }
                EnsureBossItemOrder();
                EnsureBossRuneNames(ctx);
                bool runesPending = BossViews.Count + BossViewFailures.Count < session.Runes.Count;
                bool codexPending = session.Codex != null && !_bossCodexViewFailed && (!session.Codex.ViewReady || !session.Codex.ArmamentViewMapped);
                if (!runesPending && !codexPending) return;

                if (runesPending)
                {
                    if (!ctx.TryFindWrapperImpl(BossGuid(NecromancyPolicy.RaiseMinionRune), out var itemBase, true) ||
                        !ctx.TryFindWrapperImpl(BossGuid(RaiseMinionActionGuid), out var actionBase, true))
                    {
                        if (!_bossViewWaitLogged) { _bossViewWaitLogged = true; Write("boss-runes VIEW waiting for shipped raiseMinion wrappers"); }
                    }
                    else
                    {
                        var item = itemBase?.TryCast<HeroRuneDataAsset>();
                        var action = actionBase?.TryCast<RaiseMinionActionDataAsset>();
                        foreach (var rune in session.Runes.Values)
                        {
                            long id = rune.Rule.ItemGuid;
                            if (BossViews.ContainsKey(id) || BossViewFailures.Contains(id)) continue;
                            if (_bossSession != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer) return;
                            var view = new BossView { Rune = rune };
                            try
                            {
                                if (!RegisterBossView(session, ctx, view, item, action)) return;
                                Write(BossLabel(rune.Rule) + " VIEW READY item/action TryFindWrapperImpl verified");
                            }
                            catch (Exception e)
                            {
                                BossViewFailures.Add(id);
                                Write(BossLabel(rune.Rule) + " VIEW NOT READY: " + e.GetType().Name + ": " + e.Message);
                                try { RemoveBossView(ctx, view); }
                                catch (Exception cleanup) { BossError("VIEW rollback", cleanup); }
                            }
                        }
                    }
                }

                if (codexPending && _bossSession == session && Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer == ctx.Pointer)
                    PumpBossCodexView(session, ctx);
            }
            catch (Exception e) { BossError("VIEW pump", e); }
        }

        // T-025 round 3: the vendor, bag and compendium sorters call InventoryHelper.GetItemTypeOrderNumber, which
        // looks the item up in a Dictionary<AssetRefHeroItemData,int> built once from the shipped item list
        // (LoadHierarchicalItemTypeMap, value = position in that list) and throws KeyNotFoundException for anything
        // else. One Boss rune on Eleanor's shelf therefore left her whole buy page empty. Every registered Boss rune
        // gets the shipped raise-minion rune's number, the Codex the Tome of Healing's. Main thread, same as the UI.
        private static IntPtr _bossOrderMap;
        private static int _bossOrderCount;
        private static bool _bossOrderFailed;

        private static void EnsureBossItemOrder()
        {
            if (_bossOrderFailed) return;
            try
            {
                int ready = BossViews.Count + (_bossCodexView != null ? 1 : 0);
                if (ready == 0) return;
                var map = InventoryHelper.s_hierarchicalItemTypeMap;
                if (map == null || (map.Pointer == _bossOrderMap && ready == _bossOrderCount)) return;
                int runeOrder = BossItemOrder(map, NecromancyPolicy.RaiseMinionRune), added = 0;
                foreach (long id in BossViews.Keys) added += AddBossItemOrder(map, id, runeOrder);
                if (_bossCodexView != null) added += AddBossItemOrder(map, NecromancyPolicy.CodexItemGuid, BossItemOrder(map, NecromancyPolicy.TomeOfHealing));
                _bossOrderMap = map.Pointer;
                _bossOrderCount = ready;
                Write("boss-runes item order: added=" + added + " of " + ready + " runeOrder=" + runeOrder + " entries=" + map.Count);
            }
            catch (Exception e)
            {
                _bossOrderFailed = true;
                Write("boss-runes item order FAILED (shop and bag sorting will break on Boss runes) " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static int BossItemOrder(Il2CppSystem.Collections.Generic.Dictionary<AssetRefHeroItemData, int> map, long template) =>
            map.TryGetValue(new AssetRefHeroItemData { Id = BossGuid(template) }, out int order) ? order : map.Count;

        private static int AddBossItemOrder(Il2CppSystem.Collections.Generic.Dictionary<AssetRefHeroItemData, int> map, long item, int order)
        {
            var key = new AssetRefHeroItemData { Id = BossGuid(item) };
            if (map.ContainsKey(key)) return 0;
            map[key] = order;
            return 1;
        }

        // T-025 round 4: the item tooltip (vendor, bag) does not call HeroItemDataAsset.GetName; it reads the
        // wrapper's ItemNameMsg, and without one shows the Unity object name. The shipped raise-minion rune has no
        // ItemNameMsg, so every Boss rune was titled "RAISEMINION(CLONE)". Each wrapper gets its own message, cloned
        // from the Tome of Healing's (the Codex does the same), and its object name is set to the rune name as the
        // fallback. Retried each pump until the tome wrapper is loaded; stops for good after a failure.
        private static int _bossNameCount;
        private static bool _bossNameFailed, _bossNameWaitLogged;

        private static void EnsureBossRuneNames(RuntimeAssetResolutionContext ctx)
        {
            if (_bossNameFailed || BossViews.Count == 0 || BossViews.Count == _bossNameCount) return;
            try
            {
                if (!ctx.TryFindWrapperImpl(BossGuid(NecromancyPolicy.TomeOfHealing), out var tomeBase, true) ||
                    tomeBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg == null)
                {
                    if (!_bossNameWaitLogged) { _bossNameWaitLogged = true; Write("boss-runes NAME-MSG waiting for the Tome of Healing wrapper"); }
                    return;
                }
                var template = tomeBase.TryCast<HeroItemDataAsset>().ItemNameMsg;
                int made = 0;
                foreach (var view in BossViews.Values)
                {
                    if (view.NameMsg != null || view.Item == null) continue;
                    var rule = view.Rune.Rule;
                    string en = rule.NameEn, zh = _bossEnglish ? en : rule.NameZh;
                    var msg = UnityObject.Instantiate(template);
                    if (msg == null) throw new InvalidOperationException("ItemNameMsg clone failed");
                    msg.hideFlags = HideFlags.DontSave;
                    msg.Id = "nrfw.necromancy.bossRune." + rule.Key + ".Name";
                    msg.English = en; msg.SimplifiedChinese = zh; msg.TraditionalChinese = zh;
                    msg.French = en; msg.Italian = en; msg.German = en; msg.Spanish = en; msg.BrazilianPortuguese = en;
                    msg.Korean = en; msg.Russian = en; msg.Japanese = en; msg.Polish = en;
                    view.NameMsg = msg;
                    view.Item.ItemNameMsg = msg;
                    view.Item.name = zh;
                    ++made;
                }
                _bossNameCount = BossViews.Count;
                Write("boss-runes NAME-MSG set on " + made + " rune wrapper(s), " + _bossNameCount + " total");
            }
            catch (Exception e)
            {
                _bossNameFailed = true;
                Write("boss-runes NAME-MSG FAILED (tooltips keep the internal name) " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool RegisterBossView(BossSession session, RuntimeAssetResolutionContext ctx, BossView view, HeroRuneDataAsset item, RaiseMinionActionDataAsset action)
        {
            if (item == null || item.AssetGuid.Value != NecromancyPolicy.RaiseMinionRune || action == null || action.AssetGuid.Value != RaiseMinionActionGuid)
                throw new InvalidOperationException("shipped wrapper type/GUID mismatch");
            var rune = view.Rune;
            var i = BossGuid(rune.Rule.ItemGuid);
            var a = BossGuid(rune.Rule.ActionGuid);
            view.Item = UnityObject.Instantiate(item);
            view.Action = UnityObject.Instantiate(action);
            if (view.Item == null || view.Action == null) throw new InvalidOperationException("wrapper clone failed");
            view.Item.AssetGuid = i;
            view.Action.AssetGuid = a;
            view.Item.hideFlags = HideFlags.DontSave;
            view.Action.hideFlags = HideFlags.DontSave;
            ApplyBossIcon(view);
            lock (BossViewContextLock)
            {
                if (_bossSession != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    UnityObject.Destroy(view.Item); view.Item = null;
                    UnityObject.Destroy(view.Action); view.Action = null;
                    return false;
                }
                foreach (var guid in new[] { i, a })
                    if (ctx.m_assetByGuid.ContainsKey(guid) || ctx.m_loadedWrappers.ContainsKey(guid) || ctx.m_wrappersBeingLoaded?.ContainsKey(guid) == true)
                        throw new InvalidOperationException("resolver GUID collision " + BossId(guid.Value));
                ctx.m_assetByGuid.Add(i, rune.Item);
                ctx.m_assetByGuid.Add(a, rune.Action);
                ctx.m_loadedWrappers.Add(i, view.Item);
                ctx.m_loadedWrappers.Add(a, view.Action);
                ctx.m_allAssets.Add(rune.Item);
                view.ItemListed = true;
                ctx.m_allAssets.Add(rune.Action);
                view.ActionListed = true;
                VerifyBossWrapper(ctx, i, view.Item, rune.Item);
                VerifyBossWrapper(ctx, a, view.Action, rune.Action);
                BossViews.Add(rune.Rule.ItemGuid, view);
                rune.ViewReady = true;
            }
            return true;
        }

        private static void VerifyBossWrapper(RuntimeAssetResolutionContext ctx, AssetGuid guid, AssetBase wrapper, AssetObject asset)
        {
            if (!ctx.TryFindWrapperImpl(guid, out var found, false) || found?.Pointer != wrapper.Pointer || found.AssetGuid.Value != guid.Value ||
                !ctx.m_assetByGuid.TryGetValue(guid, out var data) || data?.Pointer != asset.Pointer || found.AssetObject?.Pointer != asset.Pointer)
                throw new InvalidOperationException("wrapper readback failed " + BossId(guid.Value));
        }

        private static void RemoveBossView(RuntimeAssetResolutionContext ctx, BossView view)
        {
            lock (BossViewContextLock)
            {
                if (!view.ContextDetached)
                {
                    RemoveBossWrapper(ctx, view.Rune.Item, view.Item, view.ItemListed);
                    RemoveBossWrapper(ctx, view.Rune.Action, view.Action, view.ActionListed);
                    view.ContextDetached = true;
                    view.ItemListed = false;
                    view.ActionListed = false;
                }
            }
            if (view.Item != null) { UnityObject.Destroy(view.Item); view.Item = null; }
            if (view.Action != null) { UnityObject.Destroy(view.Action); view.Action = null; }
            if (view.NameMsg != null) { UnityObject.Destroy(view.NameMsg); view.NameMsg = null; }
        }

        private static void RemoveBossWrapper(RuntimeAssetResolutionContext ctx, AssetObject data, AssetBase wrapper, bool listed)
        {
            if (wrapper == null) return;
            DetachBossWrapperFromContext(ctx, data, wrapper, listed);
            UnityObject.Destroy(wrapper);
        }

#if BOSS_RUNE_PNG
        private static readonly Dictionary<long, (Texture2D Texture, Sprite Sprite)> BossIcons = new();

        private static Sprite LoadBossIcon(long cacheKey, string iconFile, string label)
        {
            if (string.IsNullOrEmpty(iconFile)) return null;
            if (!BossIcons.TryGetValue(cacheKey, out var image))
            {
                Texture2D texture = null;
                Sprite sprite = null;
                try
                {
                    string path = Path.Combine(_bossIconDirectory, iconFile);
                    if (!File.Exists(path)) throw new FileNotFoundException("PNG not found: " + iconFile);
                    var bytes = File.ReadAllBytes(path);
                    texture = new Texture2D(2, 2) { hideFlags = HideFlags.DontSave };
                    if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(bytes), false))
                        throw new InvalidOperationException("PNG decode failed");
                    sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100);
                    if (sprite == null) throw new InvalidOperationException("Sprite.Create returned null");
                    sprite.hideFlags = HideFlags.DontSave;
                    Write(label + " ICON loaded " + iconFile + " " + texture.width + "x" + texture.height);
                }
                catch (Exception e)
                {
                    Write(label + " ICON kept original: " + e.Message);
                    if (sprite != null) UnityObject.Destroy(sprite);
                    if (texture != null) UnityObject.Destroy(texture);
                    texture = null;
                    sprite = null;
                }
                BossIcons.Add(cacheKey, image = (texture, sprite));
            }
            return image.Sprite;
        }
#endif
        private static void ApplyBossIcon(BossView view)
        {
#if BOSS_RUNE_PNG
            var rule = view.Rune.Rule;
            var sprite = LoadBossIcon(rule.ItemGuid, rule.Icon, BossLabel(rule));
            if (sprite == null) return;
            view.Item.ItemIcon = sprite;
            view.Item.ItemTexture = sprite;
            view.Action.Icon = sprite;
#endif
        }

        private static BossRuneRule BossTextRule(HeroItemDataAsset wrapper) => wrapper != null &&
            BossViews.TryGetValue(wrapper.AssetGuid.Value, out var view) && view.Item.Pointer == wrapper.Pointer ? view.Rune.Rule : null;

        private static bool IsBossCodexWrapper(HeroItemDataAsset wrapper) => wrapper != null &&
            wrapper.AssetGuid.Value == NecromancyPolicy.CodexItemGuid &&
            _bossCodexView?.Item != null &&
            _bossCodexView.Item.Pointer == wrapper.Pointer;

        private static void AfterBossName(HeroItemDataAsset __instance, ref string __result)
        {
            try
            {
                if (IsBossCodexWrapper(__instance)) { __result = _bossEnglish ? BossRunePolicy.CodexNameEn : BossRunePolicy.CodexNameZh; return; }
                var rule = BossTextRule(__instance);
                if (rule != null) __result = _bossEnglish ? rule.NameEn : rule.NameZh;
            }
            catch (Exception e) { BossError("GetName", e); }
        }

        private static void AfterBossDescription(HeroItemDataAsset __instance, ref string __result)
        {
            try
            {
                if (IsBossCodexWrapper(__instance)) { __result = _bossEnglish ? BossRunePolicy.CodexDescEn : BossRunePolicy.CodexDescZh; return; }
                var rule = BossTextRule(__instance);
                if (rule != null) __result = _bossEnglish ? rule.DescEn : rule.DescZh;
            }
            catch (Exception e) { BossError("GetDescription", e); }
        }
    }
}
