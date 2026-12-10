using System;
using System.Collections.Generic;
using System.Threading;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Arsenal
{
    public sealed partial class ArsenalMod
    {
        // Main-thread caches for item order map and localized ItemNameMsg wrappers.
        private static IntPtr _orderMapPtr;
        private static bool _orderMapFailed;
        private static IntPtr _nameMsgCtxPtr;
        private static readonly Dictionary<long, LocalizedMessage> PatchedNameMsgs = new();
        private sealed record NameBinding(HeroItemDataAsset Wrapper, LocalizedMessage Original, LocalizedMessage Owned);
        private static readonly Dictionary<long, NameBinding> OwnedNames = new();

        private static void ReleaseName(long id)
        {
            if (!OwnedNames.TryGetValue(id, out var b)) return;
            if (b.Wrapper != null && b.Owned != null && b.Wrapper.ItemNameMsg == b.Owned)
                b.Wrapper.ItemNameMsg = b.Original;
            if (b.Owned != null) UnityObject.Destroy(b.Owned);
            OwnedNames.Remove(id);
        }

        private static void ResetNames()
        {
            PatchedNameMsgs.Clear();
            int before = OwnedNames.Count;
            foreach (var id in new List<long>(OwnedNames.Keys))
                try { ReleaseName(id); } catch (Exception e) { Error("name-retire", e); }
            if (before != 0) Write("name-msg retired=" + (before - OwnedNames.Count) + " pending=" + OwnedNames.Count);
        }

        private static bool _nameMsgWaitLogged;
        private static long _nameRetryAt;
        private static int _uiGeneration = -1;
        private static IReadOnlyList<(long ItemGuid, string Key, string NameZh, string NameEn)> _nameTargets;

        public override void OnApplicationQuit()
        {
            _quitting = true;
            FinishViewsPipeline();
            DisposeAllPlagueWhipRigs();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            try { _simHarmony?.UnpatchSelf(); } catch (Exception e) { Error("unpatch-sim", e); }
            try { _menuHarmony?.UnpatchSelf(); } catch (Exception e) { Error("unpatch-menu", e); }
            StopPlagueWhipDamageHook();
            FinishViewsPipeline();
            ResetRuneIconOverrides();
            DisposeAllPlagueWhipRigs();
            ArsenalBucklerRepair.ResetRuntimeState();
            ArsenalOnlinePeerGate.Reset();
            ArsenalQdbSnapshot.ResetSessionBaseline();
            ResetWhipSimOwnership();
            _simHarmony = _menuHarmony = null;
            _menuHooksInstalled = _menuHookSkipLogged = _worldSimSeen = false;
            _session = null;
            _staticQdbMutated = false;
            _uiGeneration = -1;
            ResetNames();
            FlushWhipTrace();
            Flush(512);
        }

        public override void OnUpdate()
        {
            if (!_enabled || _quitting) return;
            try
            {
                int generation = Volatile.Read(ref _generation);
                if (_uiGeneration != generation)
                {
                    if (_uiGeneration >= 0) ArsenalBucklerRepair.ResetViewState();
                    _uiGeneration = generation;
                    _orderMapFailed = _nameMsgWaitLogged = false;
                    _orderMapPtr = _nameMsgCtxPtr = IntPtr.Zero;
                    _nameRetryAt = 0;
                    _runeIconRetryCooldown = 0;
                    ResetNames();
                    EnsureRuneIconOverrides();
                    DisposeAllPlagueWhipRigs();
                    RevertPlagueWhipView();
                    RetireBucklerProjectileView();
                    _bucklerViewFailedCtxPtr = IntPtr.Zero;
                }

                if (!IsViewActive())
                {
                    if (OwnedNames.Count > 0 || PatchedNameMsgs.Count > 0)
                    {
                        ResetNames();
                        _nameRetryAt = 0;
                    }
                    EnsureRuneIconOverrides(); // restores any active rune icon overrides
                    if (_whipViewPatched || _whipArmamentMapped)
                    {
                        RevertPlagueWhipView();
                    }
                    RetireBucklerProjectileView();
                    DisposeAllPlagueWhipRigs();
                    ArsenalBucklerRepair.ResetViewState();
                    return;
                }

                CaptureHero();
                TryInstallMenuHooks();
                EnsureItemOrderMap();
                EnsureNameMessages();
                EnsureRuneIconOverrides();
                PumpAllArsenalViews();
            }
            catch (Exception e) { Error("ui-update", e); }
            finally
            {
                FlushWhipTrace();
                Flush();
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
            var targets = _nameTargets;
            if (targets.Count == 0 || Environment.TickCount64 < _nameRetryAt) return;
            try
            {
                var ctx = Il2CppMoon.Forsaken.Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                if (ctx == null) return;
                if (ctx.Pointer != _nameMsgCtxPtr)
                {
                    _nameMsgCtxPtr = ctx.Pointer;
                    ResetNames();
                    _nameMsgWaitLogged = false;
                }
                if (PatchedNameMsgs.Count >= targets.Count || ctx.m_loadedWrappers == null) return;
                _nameRetryAt = Environment.TickCount64 + 1000;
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

                    string msgId = "nrfw.arsenal." + key + ".Name";
                    ReleaseName(itemGuid); // also retries a failed retirement before allocating again
                    var existing = wrapper.ItemNameMsg;
                    var msg = existing != null && existing.Id == msgId ? existing : UnityObject.Instantiate(template);
                    if (msg == null) throw new InvalidOperationException("LocalizedMessage clone failed");
                    if (msg != existing) OwnedNames[itemGuid] = new(wrapper, existing, msg);
                    msg.hideFlags = HideFlags.DontSave;
                    msg.Id = msgId;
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
                _nameRetryAt = Environment.TickCount64 + 5000;
                Error("name-msg", e);
            }
        }

        private static void AfterItemGetName(HeroItemDataAsset __instance, ref string __result)
        {
            if (!IsViewActive()) return;
            try
            {
                if (__instance != null && ArsenalPolicy.TryGetTextOverride(__instance.AssetGuid.Value, _config.UseEnglishText, _config, out string name, out _) &&
                    !string.IsNullOrEmpty(name))
                    __result = name;
            }
            catch (Exception e) { Error("GetName", e); }
        }

        private static void AfterItemGetDescription(HeroItemDataAsset __instance, ref string __result)
        {
            if (!IsViewActive()) return;
            try
            {
                if (__instance != null && ArsenalPolicy.TryGetTextOverride(__instance.AssetGuid.Value, _config.UseEnglishText, _config, out _, out string desc) &&
                    !string.IsNullOrEmpty(desc))
                    __result = desc;
            }
            catch (Exception e) { Error("GetDescription", e); }
        }

    }
}
