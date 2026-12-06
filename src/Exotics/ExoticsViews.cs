using Nrfw;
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
        private static readonly ResolverViews Releases = new(e => ReportError("resolver-release", e));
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
        private static IntPtr _jawGutterActionViewsCtxPtr;
        private static bool _jawGutterViewsPatched;
        private static ViewOwnership _jawGutterActionRows;
        private static readonly List<UnityObject> JawGutterOwnedViewObjects = new();
        private static IntPtr _jawGutterTentacleTitleCtxPtr;
        private static LocalizedMessage _jawGutterTentacleTitleMsg;

        private static IntPtr _orderMapPtr;
        private static int _orderRegisteredCount;
        private static bool _orderFailed;
        private static int _jawGutterReflectLogged;

        private sealed class PipeViewRecord
        {
            internal RegisteredPipe Pipe;
            internal WeaponStaticDataAsset Wrapper;
            internal LocalizedMessage NameMsg;
            internal readonly ViewOwnership Rows = new();
        }

        private static void RetirePipeViews()
        {
            foreach (var rec in PipeViews.Values)
            {
                rec.Pipe.ViewReady = false;
                rec.Pipe.ArmamentViewMapped = false;
                QueueRelease(rec);
            }
            Write("resolver retire views=" + PipeViews.Count + " allAssets=0");
            if (_viewSession != null)
            {
                Releases.Retire(_viewSession.WhipViewRows, () => { });
                _viewSession.PlagueWhipArmamentViewMapped = false;
            }
            if (_jawGutterActionRows != null)
            {
                var owned = JawGutterOwnedViewObjects.ToArray();
                JawGutterOwnedViewObjects.Clear();
                Releases.Retire(_jawGutterActionRows, () =>
                {
                    foreach (var o in owned)
                        if (o != null) UnityObject.Destroy(o);
                });
                _jawGutterActionRows = null;
            }
            PipeViews.Clear();
            PipeViewFailures.Clear();
            _pipeTemplateWaitLogged = false;
            _plagueWhipViewPatched = false;
            _jawGutterViewsPatched = false;
            _jawGutterActionViewsCtxPtr = IntPtr.Zero;
            DisposeAllPlagueWhipRigs(clearMeshCache: true);
            DisposeAllJawGutterRigs();
            _orderRegisteredCount = 0;
            _viewContext = null;
            _viewSession = null;
        }

        private static void QueueRelease(PipeViewRecord rec) => Releases.Retire(rec.Rows, () =>
        {
            if (rec.Wrapper != null) UnityObject.Destroy(rec.Wrapper);
            if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
        });

        private static void PumpExoticsViews()
        {
            try
            {
                var session = _session;
                var live = Releases.LiveStorage();
                Releases.Drain();
                if (!live.HasValue) return;
                if (session != null && session.Storage != live.Value) session = null;
                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;

                if (_viewSession != null && (session != _viewSession ||
                    resolver?.Pointer != _viewContext?.Pointer ||
                    manager?.Pointer != _viewSession.Manager))
                {
                    RetirePipeViews();
                    Releases.Drain();
                }

                var ctx = resolver?.TryCast<RuntimeAssetResolutionContext>();
                if (session != null && manager?.Pointer == session.Manager &&
                    ctx != null && ctx.m_assetByGuid != null && ctx.m_loadedWrappers != null && ctx.m_allAssets != null)
                {
                    if (_session != session) return;
                    _viewSession = session;
                    _viewContext = ctx;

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
                                PipeViews[reg.Spec.ItemGuid].Rows, () => reg.ArmamentViewMapped = true);
                        }
                    }

                    if (session.PlagueWhipArmamentReady && !session.PlagueWhipArmamentViewMapped)
                    {
                        if (!TryMapArmamentView(ExoticsPolicy.PlagueWhipRuntimeArmamentGuid, ExoticsPolicy.CoiledDawnArmamentGuid,
                                "plagueWhip(coiledDawn)", session.WhipViewRows, () => session.PlagueWhipArmamentViewMapped = true))
                        {
                            TryMapArmamentView(ExoticsPolicy.PlagueWhipRuntimeArmamentGuid, ExoticsPolicy.BloodRustedSwordArmamentGuid,
                                "plagueWhip(fallback)", session.WhipViewRows, () => session.PlagueWhipArmamentViewMapped = true);
                        }
                    }

                    EnsureJawGutterActionViews(ctx);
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
            var rec = new PipeViewRecord { Pipe = reg };
            try
            {
                var templateWrapper = templateBase?.TryCast<WeaponStaticDataAsset>();
                if (templateWrapper == null || templateWrapper.AssetGuid.Value != ExoticsPolicy.TomeOfHealingItemGuid)
                    throw new InvalidOperationException("tomeOfHealing template wrapper type/GUID mismatch");

                var itemGuid = MakeGuid(spec.ItemGuid);
                if (!Releases.CanInsert(ctx, itemGuid)) return;
                rec.Wrapper = cloned = UnityObject.Instantiate(templateWrapper);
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

                rec.NameMsg = nameMsg = CloneLocalizedMessage(templateWrapper.ItemNameMsg, "nrfw.exotics." + spec.Key + ".Name", spec.NameZh, spec.NameEn);
                if (nameMsg != null) cloned.ItemNameMsg = nameMsg;

                if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    UnityObject.Destroy(cloned);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                    return;
                }

                ResolverViews.Insert(rec.Rows, ctx, itemGuid, reg.Item, cloned);

                if (!ctx.TryFindWrapperImpl(itemGuid, out var found, false) || found?.Pointer != cloned.Pointer ||
                    found.AssetGuid.Value != itemGuid.Value ||
                    !ctx.m_assetByGuid.TryGetValue(itemGuid, out var data) || data?.Pointer != reg.Item.Pointer ||
                    found.AssetObject?.Pointer != reg.Item.Pointer)
                    throw new InvalidOperationException("pipe wrapper readback verification failed");

                PipeViews[spec.ItemGuid] = rec;
                reg.ViewReady = true;
                Write("pipe " + spec.Key + " VIEW READY prefab=" + (_config.UseCustomPipePrefabs ? spec.PrefabKey : "template") +
                      " icon=" + iconApplied);
            }
            catch (Exception e)
            {
                PipeViewFailures.Add(spec.ItemGuid);
                Write("pipe " + spec.Key + " VIEW NOT READY: " + e.GetType().Name + ": " + e.Message);
                QueueRelease(rec);
            }
        }

        private static bool TryMapArmamentView(long targetArmGuid, long templateArmGuid, string label, ViewOwnership rows, Action onMapped)
        {
            var viewFrame = ViewFrame.Active;
            if (viewFrame == null || viewFrame.IsDisposed) return false;
            var viewsLookup = viewFrame.ArmamentViews.Item1?.ViewsLookup;
            if (viewsLookup == null) return false;

            var templateRef = new AssetRefArmamentData { Id = MakeGuid(templateArmGuid) };
            if (!viewsLookup.TryGetValue(templateRef, out var templateView) || templateView == null) return false;

            var targetRef = new AssetRefArmamentData { Id = MakeGuid(targetArmGuid) };
            if (!viewsLookup.ContainsKey(targetRef))
                rows.Insert(() => viewsLookup.Add(targetRef, templateView),
                    () => viewsLookup.TryGetValue(targetRef, out var current) && current?.Pointer == templateView.Pointer,
                    () => viewsLookup.Remove(targetRef));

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

                // Shipped heroPlagueWhipView.prefab has MeshFilter(mesh=NONE); bind real whipAView.prefab (32-bone rigged whipA_MDL) and rendered whip icon.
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

        private static void EnsureJawGutterActionViews(RuntimeAssetResolutionContext ctx)
        {
            if (ctx == null || ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null || !_config.EnableJawGutterRestoration) return;
            if (_jawGutterActionViewsCtxPtr != ctx.Pointer)
            {
                _jawGutterActionViewsCtxPtr = ctx.Pointer;
                _jawGutterViewsPatched = false;
            }
            if (_jawGutterViewsPatched) return;

            try
            {
                if (!ctx.TryFindWrapperImpl(MakeGuid(ExoticsPolicy.JawGutterSkill2Guid), out var tplActionBase, true)) return;
                var actionWrapperTpl = tplActionBase?.TryCast<MeleeAttackDataAsset>();
                if (actionWrapperTpl == null) return;

                if (!ctx.TryFindWrapperImpl(MakeGuid(ExoticsPolicy.TomeOfHealingItemGuid), out var tomeBase, true)) return;
                var msgTpl = tomeBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg;
                if (msgTpl == null) return;

                ActionData hookAction = null;
                if (_config.EnableJawGutterHookshot &&
                    !TryGetPublishedJawGutterAction(JawGutterPolicy.HookshotActionGuid, out hookAction))
                    return;

                ActionData reflectAction = null;
                if (_config.EnableJawGutterReflect &&
                    !TryGetPublishedJawGutterAction(JawGutterPolicy.ReflectActionGuid, out reflectAction))
                    return;

                _jawGutterActionRows ??= new ViewOwnership();
                int inserted = 0;

                if (hookAction != null &&
                    InsertJawGutterActionView(ctx, actionWrapperTpl, msgTpl, JawGutterPolicy.HookshotActionGuid, hookAction,
                        JawGutterPolicy.HookshotIconResourceName, "hookshot", "钩爪飞索", "Jaw Hookshot"))
                    ++inserted;

                if (reflectAction != null &&
                    InsertJawGutterActionView(ctx, actionWrapperTpl, msgTpl, JawGutterPolicy.ReflectActionGuid, reflectAction,
                        JawGutterPolicy.SpinIconResourceName, "reflect", "链钩回旋", "Lasso Spin"))
                    ++inserted;

                // Keep native uiIconSkillHookTentackle on JawGutterSkill2Guid; localize its display title cleanly
                // and keep the DontSave LocalizedMessage alive across retirements like ShippedPatchedNameMsgs.
                bool patchedTentacleTitle = false;
                if (_jawGutterTentacleTitleCtxPtr != ctx.Pointer || _jawGutterTentacleTitleMsg == null)
                {
                    var title = _config.UseEnglishText ? "Tentacle Slam" : "触手重砸";
                    var msg = CloneLocalizedMessage(msgTpl, "nrfw.exotics.jawGutter.skill.tentacle", "触手重砸", "Tentacle Slam");
                    _jawGutterTentacleTitleMsg = msg;
                    _jawGutterTentacleTitleCtxPtr = ctx.Pointer;
                    var info = actionWrapperTpl.Info;
                    info.LocalizedLegacyName = msg;
                    info.NameString = title;
                    actionWrapperTpl.Info = info;
                    patchedTentacleTitle = true;
                }

                _jawGutterViewsPatched = true;
                Write("module-A jawGutter VIEW actionWrappers=" + inserted + " tentacleTitle=" + patchedTentacleTitle);
            }
            catch (Exception e)
            {
                _jawGutterViewsPatched = true;
                Write("module-A jawGutter VIEW FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool InsertJawGutterActionView(
            RuntimeAssetResolutionContext ctx,
            MeleeAttackDataAsset template,
            LocalizedMessage msgTpl,
            long actionGuidValue,
            ActionData simAction,
            string iconResource,
            string key,
            string nameZh,
            string nameEn)
        {
            var guid = MakeGuid(actionGuidValue);
            if (!Releases.CanInsert(ctx, guid)) return false;

            var cloned = UnityObject.Instantiate(template);
            if (cloned == null) throw new InvalidOperationException("jawGutter MeleeAttackDataAsset clone failed: " + key);
            cloned.AssetGuid = guid;
            cloned.hideFlags = HideFlags.DontSave;
            cloned.View = null;

            string title = _config.UseEnglishText ? nameEn : nameZh;
            cloned.name = title;

            var sprite = LoadEmbeddedIcon(actionGuidValue, iconResource, "jawGutter_" + key);
            if (sprite != null) cloned.Icon = sprite;

            var msg = CloneLocalizedMessage(msgTpl, "nrfw.exotics.jawGutter.skill." + key, nameZh, nameEn);
            var info = cloned.Info;
            info.LocalizedLegacyName = msg;
            info.NameString = title;
            cloned.Info = info;

            JawGutterOwnedViewObjects.Add(cloned);
            JawGutterOwnedViewObjects.Add(msg);

            ResolverViews.Insert(_jawGutterActionRows, ctx, guid, simAction, cloned);
            return true;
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

        private static void DisposeEmbeddedIcons()
        {
            foreach (var entry in EmbeddedIcons.Values)
            {
                try { if (entry.Sprite != null) UnityObject.Destroy(entry.Sprite); } catch { }
                try { if (entry.Texture != null) UnityObject.Destroy(entry.Texture); } catch { }
            }
            EmbeddedIcons.Clear();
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
    }
}
