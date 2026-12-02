using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace NRFWExotics
{
    public sealed partial class ExoticsMod
    {
        private static readonly object ViewContextLock = new();
        private static RuntimeAssetResolutionContext _viewContext;
        private static ExoticsSession _viewSession;
        private static readonly Dictionary<long, PipeViewRecord> PipeViews = new();
        private static readonly HashSet<long> PipeViewFailures = new();
        private static readonly Dictionary<long, (Texture2D Texture, Sprite Sprite)> EmbeddedIcons = new();
        private static bool _pipeTemplateWaitLogged;

        private static IntPtr _nameMsgCtxPtr;
        private static readonly Dictionary<long, LocalizedMessage> ShippedPatchedNameMsgs = new();
        private static bool _nameMsgFailed, _nameMsgWaitLogged;
        private static IntPtr _plagueWhipViewCtxPtr;
        private static bool _plagueWhipViewPatched;

        private static IntPtr _orderMapPtr;
        private static int _orderRegisteredCount;
        private static bool _orderFailed;
        private static bool _jawGutterSpinSuppressedLogged;
        private static int _jawGutterReflectLogged;
        private static long _jawGutterLbDownSinceMs;
        private static bool _jawGutterOtherPressed;
        private static int _jawGutterTapLogs;

        private sealed class PipeViewRecord
        {
            internal RegisteredPipe Pipe;
            internal WeaponStaticDataAsset Wrapper;
            internal LocalizedMessage NameMsg;
            internal bool ItemListed;
            internal bool ContextDetached;
        }

        private static void DetachWrapperFromContext(RuntimeAssetResolutionContext ctx, AssetObject data, AssetBase wrapper, bool listed)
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

        // Simulation-thread ResetSession runs before InitializeContentSystem.OnInit / SelectionSystem.GetLootSelectionPool.
        // Detach stale 0xC000... HeroItemData entries from ResourceManager before asset validation iterates m_allAssets.
        private static void DetachStalePipeViewsFromContext()
        {
            lock (ViewContextLock)
            {
                var ctx = _viewContext;
                if (ctx == null || PipeViews.Count == 0) return;
                try
                {
                    foreach (var rec in PipeViews.Values)
                    {
                        if (rec.ContextDetached) continue;
                        rec.ContextDetached = true;
                        if (rec.Pipe != null)
                        {
                            rec.Pipe.ViewReady = false;
                            rec.Pipe.ArmamentViewMapped = false;
                        }
                        DetachWrapperFromContext(ctx, rec.Pipe?.Item, rec.Wrapper, rec.ItemListed);
                        rec.ItemListed = false;
                    }
                }
                catch (Exception e)
                {
                    ReportError("pipe-view-detach", e);
                }
            }
        }

        private static void RetirePipeViews(IntPtr currentResolver)
        {
            PipeViewRecord[] records;
            lock (ViewContextLock)
            {
                var oldCtx = _viewContext;
                records = new PipeViewRecord[PipeViews.Count];
                PipeViews.Values.CopyTo(records, 0);
                foreach (var rec in records)
                {
                    if (rec.Pipe != null)
                    {
                        rec.Pipe.ViewReady = false;
                        rec.Pipe.ArmamentViewMapped = false;
                    }
                    if (!rec.ContextDetached && oldCtx != null && oldCtx.Pointer == currentResolver)
                    {
                        try { DetachWrapperFromContext(oldCtx, rec.Pipe?.Item, rec.Wrapper, rec.ItemListed); }
                        catch (Exception e) { ReportError("pipe-view-retire", e); }
                    }
                    rec.ContextDetached = true;
                    rec.ItemListed = false;
                }

                PipeViews.Clear();
                PipeViewFailures.Clear();
                _pipeTemplateWaitLogged = false;
                _plagueWhipViewPatched = false;
                _orderRegisteredCount = 0;
                _viewContext = null;
                _viewSession = null;
            }

            foreach (var rec in records)
            {
                try { if (rec.Wrapper != null) UnityObject.Destroy(rec.Wrapper); }
                catch (Exception e) { ReportError("pipe-view-destroy", e); }

                try { if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg); }
                catch (Exception e) { ReportError("pipe-namemsg-destroy", e); }

                try
                {
                    var viewFrame = ViewFrame.Active;
                    var lookup = viewFrame != null && !viewFrame.IsDisposed ? viewFrame.ArmamentViews.Item1?.ViewsLookup : null;
                    if (rec.Pipe != null)
                        lookup?.Remove(new AssetRefArmamentData { Id = MakeGuid(rec.Pipe.Spec.ArmamentGuid) });
                }
                catch (Exception e) { ReportError("pipe-armview-remove", e); }
            }

            try
            {
                var viewFrame = ViewFrame.Active;
                var lookup = viewFrame != null && !viewFrame.IsDisposed ? viewFrame.ArmamentViews.Item1?.ViewsLookup : null;
                lookup?.Remove(new AssetRefArmamentData { Id = MakeGuid(ExoticsPolicy.PlagueWhipRuntimeArmamentGuid) });
            }
            catch { }
        }

        private static void PumpExoticsViews()
        {
            try
            {
                var session = _session;
                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;

                if (_viewSession != null && (session != _viewSession ||
                    resolver?.Pointer != _viewContext?.Pointer ||
                    manager?.Pointer != _viewSession.Manager))
                {
                    RetirePipeViews(resolver?.Pointer ?? IntPtr.Zero);
                }

                var ctx = resolver?.TryCast<RuntimeAssetResolutionContext>();
                if (session != null && manager?.Pointer == session.Manager &&
                    ctx != null && ctx.m_assetByGuid != null && ctx.m_loadedWrappers != null && ctx.m_allAssets != null)
                {
                    lock (ViewContextLock)
                    {
                        if (_session != session) return;
                        _viewSession = session;
                        _viewContext = ctx;
                    }

                    foreach (var reg in session.Pipes.Values)
                    {
                        if (!reg.ViewReady && !PipeViewFailures.Contains(reg.Spec.ItemGuid))
                        {
                            if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer) return;
                            TryRegisterPipeView(ctx, reg, session);
                        }
                        if (reg.ViewReady && !reg.ArmamentViewMapped)
                        {
                            TryMapArmamentView(reg.Spec.ArmamentGuid, ExoticsPolicy.TomeOfHealingArmamentGuid, reg.Spec.Key,
                                () => reg.ArmamentViewMapped = true);
                        }
                    }

                    if (session.PlagueWhipArmamentReady && !session.PlagueWhipArmamentViewMapped)
                    {
                        if (!TryMapArmamentView(ExoticsPolicy.PlagueWhipRuntimeArmamentGuid, ExoticsPolicy.CoiledDawnArmamentGuid,
                                "plagueWhip(coiledDawn)", () => session.PlagueWhipArmamentViewMapped = true))
                        {
                            TryMapArmamentView(ExoticsPolicy.PlagueWhipRuntimeArmamentGuid, ExoticsPolicy.BloodRustedSwordArmamentGuid,
                                "plagueWhip(fallback)", () => session.PlagueWhipArmamentViewMapped = true);
                        }
                    }
                }
                else if (session != null && session.Pipes.Count > 0 && !session.ViewContextWaitLogged)
                {
                    session.ViewContextWaitLogged = true;
                    Write("pipes VIEW waiting for runtime resolver");
                }

                EnsurePlagueWhipView(ctx);
                EnsureShippedNameMessages(ctx);
                EnsureItemSortOrder();
            }
            catch (Exception e)
            {
                ReportError("view-pump", e);
            }
        }

        private static void TryRegisterPipeView(RuntimeAssetResolutionContext ctx, RegisteredPipe reg, ExoticsSession session)
        {
            var spec = reg.Spec;
            var templateGuid = MakeGuid(ExoticsPolicy.TomeOfHealingItemGuid);
            if (!ctx.TryFindWrapperImpl(templateGuid, out var templateBase, true))
            {
                if (!_pipeTemplateWaitLogged)
                {
                    _pipeTemplateWaitLogged = true;
                    Write("pipe VIEW waiting for shipped tomeOfHealing wrapper");
                }
                return;
            }

            WeaponStaticDataAsset cloned = null;
            LocalizedMessage nameMsg = null;
            bool listed = false;
            try
            {
                var templateWrapper = templateBase?.TryCast<WeaponStaticDataAsset>();
                if (templateWrapper == null || templateWrapper.AssetGuid.Value != ExoticsPolicy.TomeOfHealingItemGuid)
                    throw new InvalidOperationException("tomeOfHealing template wrapper type/GUID mismatch");

                var itemGuid = MakeGuid(spec.ItemGuid);
                cloned = UnityObject.Instantiate(templateWrapper);
                if (cloned == null) throw new InvalidOperationException("pipe WeaponStaticDataAsset clone failed");
                cloned.AssetGuid = itemGuid;
                cloned.hideFlags = HideFlags.DontSave;
                cloned.name = _config.UseEnglishText ? spec.NameEn : spec.NameZh;

                if (_config.UseCustomPipePrefabs && (spec.PrefabGuidData1 != 0 || spec.PrefabGuidData2 != 0))
                {
                    var prefabGuid = new SerializableGuid(spec.PrefabGuidData1, spec.PrefabGuidData2);
                    cloned.PrefabRef = new PooledPrefabRef { Guid = prefabGuid };
                }

                bool iconApplied = ApplyEmbeddedIcon(cloned, spec.ItemGuid, spec.IconResourceName, "pipe " + spec.Key);

                nameMsg = CloneLocalizedMessage(templateWrapper.ItemNameMsg, "nrfw.exotics." + spec.Key + ".Name", spec.NameZh, spec.NameEn);
                if (nameMsg != null) cloned.ItemNameMsg = nameMsg;

                lock (ViewContextLock)
                {
                    if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                    {
                        UnityObject.Destroy(cloned);
                        if (nameMsg != null) UnityObject.Destroy(nameMsg);
                        return;
                    }
                    if (ctx.m_assetByGuid.ContainsKey(itemGuid) || ctx.m_loadedWrappers.ContainsKey(itemGuid) ||
                        ctx.m_wrappersBeingLoaded?.ContainsKey(itemGuid) == true)
                        throw new InvalidOperationException("resolver GUID collision " + HexId(spec.ItemGuid));

                    ctx.m_assetByGuid.Add(itemGuid, reg.Item);
                    ctx.m_loadedWrappers.Add(itemGuid, cloned);
                    ctx.m_allAssets.Add(reg.Item);
                    listed = true;

                    if (!ctx.TryFindWrapperImpl(itemGuid, out var found, false) || found?.Pointer != cloned.Pointer ||
                        found.AssetGuid.Value != itemGuid.Value ||
                        !ctx.m_assetByGuid.TryGetValue(itemGuid, out var data) || data?.Pointer != reg.Item.Pointer ||
                        found.AssetObject?.Pointer != reg.Item.Pointer)
                        throw new InvalidOperationException("pipe wrapper readback verification failed");

                    PipeViews[spec.ItemGuid] = new PipeViewRecord
                    {
                        Pipe = reg,
                        Wrapper = cloned,
                        NameMsg = nameMsg,
                        ItemListed = true,
                    };
                    reg.ViewReady = true;
                }
                Write("pipe " + spec.Key + " VIEW READY prefab=" + (_config.UseCustomPipePrefabs ? spec.PrefabKey : "template") +
                      " icon=" + iconApplied);
            }
            catch (Exception e)
            {
                PipeViewFailures.Add(spec.ItemGuid);
                Write("pipe " + spec.Key + " VIEW NOT READY: " + e.GetType().Name + ": " + e.Message);
                try { lock (ViewContextLock) { RemoveWrapper(ctx, reg.Item, cloned, listed); } } catch { }
                try { if (nameMsg != null) UnityObject.Destroy(nameMsg); } catch { }
            }
        }

        private static bool TryMapArmamentView(long targetArmGuid, long templateArmGuid, string label, Action onMapped)
        {
            var viewFrame = ViewFrame.Active;
            if (viewFrame == null || viewFrame.IsDisposed) return false;
            var viewsLookup = viewFrame.ArmamentViews.Item1?.ViewsLookup;
            if (viewsLookup == null) return false;

            var templateRef = new AssetRefArmamentData { Id = MakeGuid(templateArmGuid) };
            if (!viewsLookup.TryGetValue(templateRef, out var templateView) || templateView == null) return false;

            var targetRef = new AssetRefArmamentData { Id = MakeGuid(targetArmGuid) };
            if (!viewsLookup.ContainsKey(targetRef))
                viewsLookup.Add(targetRef, templateView);

            onMapped();
            Write(label + " ARMAMENT-VIEW mapped");
            return true;
        }

        private static void EnsurePlagueWhipView(RuntimeAssetResolutionContext ctx)
        {
            if (!_config.EnableExoticWeapons || ctx == null || ctx.m_loadedWrappers == null) return;
            if (ctx.Pointer != _plagueWhipViewCtxPtr)
            {
                _plagueWhipViewCtxPtr = ctx.Pointer;
                _plagueWhipViewPatched = false;
            }
            if (_plagueWhipViewPatched) return;

            try
            {
                if (!ctx.TryFindWrapperImpl(MakeGuid(ExoticsPolicy.PlagueWhipItemGuid), out var wrapperBase, true)) return;
                var wrapper = wrapperBase?.TryCast<WeaponStaticDataAsset>();
                if (wrapper == null) return;

                // Shipped heroPlagueWhipView.prefab has MeshFilter(mesh=NONE); bind real whipAView.prefab and rendered whip icon.
                wrapper.PrefabRef = new PooledPrefabRef
                {
                    Guid = new SerializableGuid(ExoticsPolicy.PlagueWhipPrefabData1, ExoticsPolicy.PlagueWhipPrefabData2),
                };
                wrapper.Moveset = (WeaponStaticDataAsset.MovesetLabel)ExoticsPolicy.MovesetKatana;
                bool iconApplied = ApplyEmbeddedIcon(wrapper, ExoticsPolicy.PlagueWhipItemGuid,
                    ExoticsPolicy.PlagueWhipIconResourceName, "plagueWhip");

                _plagueWhipViewPatched = true;
                Write("module-A plagueWhip VIEW patched prefab=whipAView moveset=Katana icon=" + iconApplied);
            }
            catch (Exception e)
            {
                _plagueWhipViewPatched = true;
                Write("module-A plagueWhip VIEW FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool ApplyEmbeddedIcon(HeroItemDataAsset wrapper, long cacheKey, string resourceName, string label)
        {
            var sprite = LoadEmbeddedIcon(cacheKey, resourceName, label);
            if (sprite == null || wrapper == null) return false;
            wrapper.ItemIcon = sprite;
            wrapper.ItemTexture = sprite;
            return true;
        }

        private static Sprite LoadEmbeddedIcon(long cacheKey, string resourceName, string label)
        {
            if (string.IsNullOrEmpty(resourceName)) return null;
            if (EmbeddedIcons.TryGetValue(cacheKey, out var cached))
                return cached.Sprite;

            Texture2D texture = null;
            Sprite sprite = null;
            try
            {
                using var stream = typeof(ExoticsMod).Assembly.GetManifestResourceStream(resourceName)
                    ?? throw new FileNotFoundException("Embedded PNG not found: " + resourceName);
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                var bytes = ms.ToArray();

                texture = new Texture2D(2, 2) { hideFlags = HideFlags.DontSave };
                if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(bytes), false))
                    throw new InvalidOperationException("PNG decode failed");
                sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100);
                if (sprite == null) throw new InvalidOperationException("Sprite.Create returned null");
                sprite.hideFlags = HideFlags.DontSave;
                Write(label + " ICON loaded " + resourceName + " " + texture.width + "x" + texture.height);
            }
            catch (Exception e)
            {
                Write(label + " ICON fallback: " + e.GetType().Name + ": " + e.Message);
                if (sprite != null) UnityObject.Destroy(sprite);
                if (texture != null) UnityObject.Destroy(texture);
                texture = null;
                sprite = null;
            }
            EmbeddedIcons[cacheKey] = (texture, sprite);
            return sprite;
        }

        private static void EnsureShippedNameMessages(RuntimeAssetResolutionContext ctx)
        {
            if (_nameMsgFailed || ctx == null || ctx.m_loadedWrappers == null) return;
            var targets = ExoticsPolicy.GetEnabledNameMsgTargets(_config);
            if (targets.Count == 0) return;

            if (ctx.Pointer != _nameMsgCtxPtr)
            {
                _nameMsgCtxPtr = ctx.Pointer;
                ShippedPatchedNameMsgs.Clear();
                _nameMsgWaitLogged = false;
            }
            if (ShippedPatchedNameMsgs.Count >= targets.Count) return;

            try
            {
                if (!ctx.TryFindWrapperImpl(MakeGuid(ExoticsPolicy.TomeOfHealingItemGuid), out var tplBase, true) ||
                    tplBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg == null)
                {
                    if (!_nameMsgWaitLogged)
                    {
                        _nameMsgWaitLogged = true;
                        Write("name-msg waiting for template LocalizedMessage wrapper");
                    }
                    return;
                }

                var template = tplBase.TryCast<HeroItemDataAsset>().ItemNameMsg;
                int updated = 0;
                foreach (var target in targets)
                {
                    if (ShippedPatchedNameMsgs.ContainsKey(target.ItemGuid)) continue;
                    if (!ctx.TryFindWrapperImpl(MakeGuid(target.ItemGuid), out var wrapperBase, true)) continue;
                    var wrapper = wrapperBase?.TryCast<HeroItemDataAsset>();
                    if (wrapper == null) continue;

                    // Keep shipped non-empty ItemNameMsg for items with AlwaysOverride=false; always patch unnamed prototype spells.
                    if (!target.AlwaysOverride && wrapper.ItemNameMsg != null &&
                        !string.IsNullOrWhiteSpace(wrapper.ItemNameMsg.English))
                    {
                        ShippedPatchedNameMsgs[target.ItemGuid] = wrapper.ItemNameMsg;
                        continue;
                    }

                    var msg = CloneLocalizedMessage(template, "nrfw.exotics." + target.Key + ".Name", target.NameZh, target.NameEn);
                    if (msg != null)
                    {
                        wrapper.ItemNameMsg = msg;
                        wrapper.name = _config.UseEnglishText ? target.NameEn : target.NameZh;
                        ShippedPatchedNameMsgs[target.ItemGuid] = msg;
                        ++updated;
                    }
                }

                if (updated > 0)
                    Write("name-msg patched=" + updated + " (total=" + ShippedPatchedNameMsgs.Count + "/" + targets.Count + ")");
            }
            catch (Exception e)
            {
                _nameMsgFailed = true;
                Write("name-msg FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static LocalizedMessage CloneLocalizedMessage(LocalizedMessage template, string id, string nameZh, string nameEn)
        {
            if (template == null) return null;
            var msg = UnityObject.Instantiate(template);
            if (msg == null) throw new InvalidOperationException("LocalizedMessage clone failed");
            msg.hideFlags = HideFlags.DontSave;
            string zh = _config.UseEnglishText ? nameEn : nameZh;
            msg.Id = id;
            msg.English = nameEn;
            msg.SimplifiedChinese = zh;
            msg.TraditionalChinese = zh;
            msg.French = nameEn;
            msg.Italian = nameEn;
            msg.German = nameEn;
            msg.Spanish = nameEn;
            msg.BrazilianPortuguese = nameEn;
            msg.Korean = nameEn;
            msg.Russian = nameEn;
            msg.Japanese = nameEn;
            msg.Polish = nameEn;
            return msg;
        }

        private static void EnsureItemSortOrder()
        {
            if (_orderFailed) return;
            try
            {
                var map = InventoryHelper.s_hierarchicalItemTypeMap;
                var all = ExoticsPolicy.GetAllShoppableItems();
                if (map == null || (map.Pointer == _orderMapPtr && _orderRegisteredCount == all.Count)) return;

                int tomeOrder = map.TryGetValue(ItemRef(ExoticsPolicy.TomeOfHealingItemGuid), out int tOrder) ? tOrder : map.Count;
                int runeOrder = map.TryGetValue(ItemRef(ExoticsPolicy.ReleasedHealRuneGuid), out int rOrder) ? rOrder : map.Count;
                int added = 0;

                foreach (var entry in all)
                {
                    var key = ItemRef(entry.ItemGuid);
                    if (map.ContainsKey(key)) continue;
                    map[key] = entry.Module == ExoticsModule.PrototypeSpells ? runeOrder : tomeOrder;
                    ++added;
                }

                _orderMapPtr = map.Pointer;
                _orderRegisteredCount = all.Count;
                if (added > 0)
                    Write("item sort order backfilled=" + added + " (mapEntries=" + map.Count + ")");
            }
            catch (Exception e)
            {
                _orderFailed = true;
                Write("item sort order FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void RemoveWrapper(RuntimeAssetResolutionContext ctx, AssetObject data, AssetBase wrapper, bool listed)
        {
            if (wrapper == null) return;
            if (ctx != null && data != null)
            {
                var guid = data.Guid;
                if (ctx.m_loadedWrappers.TryGetValue(guid, out var old) && old?.Pointer == wrapper.Pointer)
                    ctx.m_loadedWrappers.Remove(guid);
                if (ctx.m_assetByGuid.TryGetValue(guid, out var asset) && asset?.Pointer == data.Pointer)
                    ctx.m_assetByGuid.Remove(guid);
                if (listed) ctx.m_allAssets.Remove(data);
            }
            UnityObject.Destroy(wrapper);
        }

        private static void AfterItemGetName(HeroItemDataAsset __instance, ref string __result)
        {
            if (!_enabled || __instance == null) return;
            try
            {
                if (ExoticsPolicy.TryGetTextOverride(__instance.AssetGuid.Value, _config, out string name, out _, out bool always) &&
                    !string.IsNullOrEmpty(name) &&
                    (always || string.IsNullOrWhiteSpace(__result)))
                {
                    __result = name;
                }
            }
            catch (Exception e) { ReportError("GetName", e); }
        }

        private static void AfterItemGetDescription(HeroItemDataAsset __instance, ref string __result)
        {
            if (!_enabled || __instance == null) return;
            try
            {
                if (ExoticsPolicy.TryGetTextOverride(__instance.AssetGuid.Value, _config, out _, out string desc, out bool always) &&
                    !string.IsNullOrEmpty(desc) &&
                    (always || string.IsNullOrWhiteSpace(__result)))
                {
                    __result = desc;
                }
            }
            catch (Exception e) { ReportError("GetDescription", e); }
        }

        private static bool BeforeJawGutterReflect(ActionView __instance)
        {
            try
            {
                if (!_enabled || !_config.EnableExoticWeapons || __instance is null || __instance.QuantumAsset is not null) return true;
                if (__instance.name != "reflect") return true;
                var parent = __instance.transform.parent;
                if (parent?.name != "actions" || parent.parent?.name != "jawGutterView(Clone)") return true;
                if (Interlocked.Exchange(ref _jawGutterReflectLogged, 1) == 0)
                    Write("jawGutterView/actions/reflect skipped: null QuantumAsset");
                return false;
            }
            catch (Exception e) { ReportError("jawGutter-reflect", e); return true; }
        }

        // Prevent HeroPlagueWhipView.OnUpdate from applying lassoBlockLoop spin postprocess to jawGutterView.
        private static bool BeforeHeroPlagueWhipOnUpdate(HeroPlagueWhipView __instance)
        {
            if (!_enabled || !_config.EnableExoticWeapons || __instance == null) return true;
            try
            {
                if (!ExoticsPolicy.IsJawGutterViewObjectName(__instance.name)) return true;
                if (!_jawGutterSpinSuppressedLogged)
                {
                    _jawGutterSpinSuppressedLogged = true;
                    Write("module-A jawGutter lassoBlockLoop suppressed on HeroPlagueWhipView");
                }
                return false;
            }
            catch (Exception e)
            {
                ReportError("jawGutter-view", e);
                return true;
            }
        }

        // Quick LB tap (released within JawGutterTapMaxHoldMs without modifier face-button combos)
        // triggers OffhandAttack1 (katarAttackA1) while preserving hold-LB blocking & LB+X/Y specials.
        private static void AfterLocalInput(QuantumLocalInputSource __instance, Frame __0)
        {
            if (!_enabled || !_config.EnableExoticWeapons || __instance == null || __0 == null) return;
            try
            {
                var revised = __instance.m_revisedInput;
                if (revised == null) return;
                var input = __instance.m_input;
                bool gameplay = input.GameplayInputSent && !revised.CinematicLock &&
                    !__instance.m_cancellingMenu && __instance.m_menuBuffer <= 0;
                bool lb = revised.GetButton(RevisedInputActions.Default_Block, true);
                if (!gameplay)
                {
                    _jawGutterLbDownSinceMs = 0;
                    _jawGutterOtherPressed = false;
                    return;
                }

                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
                var item = hero.IsValid ? EquipmentAPI.GetEquippedOffhand(__0, hero) : default;
                var armament = item.IsValid ? ArmamentAPI.TryGetRuntimeArmament(__0, item) : null;
                long armGuid = armament?.Id.Value ?? 0;
                if (armGuid != ExoticsPolicy.JawGutterArmamentGuid)
                {
                    _jawGutterLbDownSinceMs = 0;
                    _jawGutterOtherPressed = false;
                    return;
                }

                long now = Environment.TickCount64;
                if (lb)
                {
                    if (_jawGutterLbDownSinceMs == 0)
                    {
                        _jawGutterLbDownSinceMs = now;
                        _jawGutterOtherPressed = false;
                    }
                    if ((int)input.Modifiers != 0 ||
                        input.Attack._frameDown > input.Attack._frameUp ||
                        revised.GetButton(RevisedInputActions.Default_SpecialAttack, true))
                    {
                        _jawGutterOtherPressed = true;
                    }
                    return;
                }

                long downSince = _jawGutterLbDownSinceMs;
                bool otherPressed = _jawGutterOtherPressed;
                _jawGutterLbDownSinceMs = 0;
                _jawGutterOtherPressed = false;
                if (downSince <= 0) return;

                long elapsed = now - downSince;
                if (!ExoticsPolicy.ShouldTriggerJawGutterTap(armGuid, gameplay, lb, elapsed, otherPressed))
                    return;

                input.Offhand = true;
                input.Attack = true;
                input.Modifiers = (InputModifier)ExoticsPolicy.JawGutterTapModifiers((int)input.Modifiers);
                __instance.m_input = input;
                if (_jawGutterTapLogs < 5)
                {
                    ++_jawGutterTapLogs;
                    Write("module-A jawGutter tap-LB routed offhandAttack1 holdMs=" + elapsed);
                }
            }
            catch (Exception e) { ReportError("jawGutter-input", e); }
        }
    }
}
