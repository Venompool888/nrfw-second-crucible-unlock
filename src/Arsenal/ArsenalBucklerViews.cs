using System;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Nrfw;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Arsenal;

public sealed partial class ArsenalMod
{
    private static ResolverViews _views;
    private static ViewOwnership _bucklerViewRows;
    private static AssetBase _bucklerViewWrapper;
    private static IntPtr _bucklerViewCtxPtr;
    private static IntPtr _bucklerViewClonePtr;
    private static IntPtr _bucklerViewFailedCtxPtr;

    private static void InitBucklerViewsPipeline()
    {
        if (_views != null) return;
        _views = new ResolverViews(e => Error("views", e));
        _views.Bind(
            "Arsenal",
            PumpBucklerProjectileView,
            () => _session?.Storage ?? IntPtr.Zero,
            () => Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>(),
            _ => { });
    }

    private static void FinishBucklerViewsPipeline()
    {
        RetireBucklerProjectileView();
        _views?.Finish();
    }

    private static void PumpBucklerProjectileView()
    {
        bool enabled = _config.EnableShieldRunes && ArsenalBucklerRepair.BoomerangEnabled;
        bool hasTicket = ArsenalBucklerRepair.TryGetReadyClone(out IntPtr ticketStorage, out IntPtr ticketClonePtr, out var ticketClone);
        var ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
        bool ctxValid = ctx != null && ctx.Pointer != IntPtr.Zero && ctx.m_assetByGuid != null && ctx.m_loadedWrappers != null;
        IntPtr? liveStorage = _views != null ? _views.LiveStorage() : null;
        bool storageMatches = hasTicket && liveStorage.HasValue && liveStorage.Value != IntPtr.Zero && liveStorage.Value == ticketStorage;
        bool hasActiveWrapper = _bucklerViewRows != null;
        bool pendingDrain = _views != null && !_views.Drain();

        var action = ArsenalBucklerViewPolicy.DecideBucklerViewWrapper(
            _enabled && !_quitting && ctxValid,
            enabled,
            hasTicket,
            storageMatches,
            hasTicket && ticketClonePtr == _bucklerViewClonePtr,
            ctxValid && ctx.Pointer == _bucklerViewCtxPtr,
            hasActiveWrapper,
            pendingDrain,
            ctxValid && ctx.Pointer == _bucklerViewFailedCtxPtr);

        if (action == BucklerViewWrapperAction.Retire)
        {
            RetireBucklerProjectileView();
            return;
        }
        if (action != BucklerViewWrapperAction.Insert)
            return;

        AssetGuid projGuid = Guid(ArsenalBucklerCatalog.BucklerThrowProjectileGuid);
        try
        {
            if (ticketClone.ViewData.Id.Value != ArsenalBucklerCatalog.ThrowAxeViewDataGuid)
            {
                _bucklerViewFailedCtxPtr = ctx.Pointer;
                Write("WARN buckler projectile VIEW skipped: unexpected ViewData=" + ticketClone.ViewData.Id.Value);
                return;
            }

            if (!_views.CanInsert(ctx, projGuid))
                return;

            if (!ctx.TryFindWrapperImpl(Guid(ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid), out var tplBase, true))
                return;

            if (tplBase == null || tplBase.TryCast<ProjectileDataAsset>() == null)
            {
                _bucklerViewFailedCtxPtr = ctx.Pointer;
                Write("WARN buckler projectile VIEW skipped: throwAxe ProjectileDataAsset template unavailable");
                return;
            }

            AssetBase wrapper = UnityObject.Instantiate(tplBase);
            if (wrapper == null)
            {
                _bucklerViewFailedCtxPtr = ctx.Pointer;
                Write("WARN buckler projectile VIEW skipped: ProjectileDataAsset clone returned null");
                return;
            }

            wrapper.AssetGuid = projGuid;
            wrapper.hideFlags = HideFlags.DontSave;
            wrapper.name = "NRFW_BucklerThrowProjectile";

            var rows = new ViewOwnership();
            ResolverViews.Insert(rows, ctx, projGuid, ticketClone, wrapper);

            bool ok = ctx.TryFindWrapperImpl(projGuid, out var found, false) &&
                      found != null &&
                      found.Pointer == wrapper.Pointer &&
                      found.AssetGuid.Value == projGuid.Value &&
                      found.TryCast<EntityDataWithViewDataAsset>()?.EntityViewDataRef.Id.Value == ArsenalBucklerCatalog.ThrowAxeViewDataGuid &&
                      ctx.m_assetByGuid.TryGetValue(projGuid, out var obj) &&
                      obj?.Pointer == ticketClonePtr;

            if (!ok)
            {
                _bucklerViewFailedCtxPtr = ctx.Pointer;
                _views.Retire(rows, () => { if (wrapper != null) UnityObject.Destroy(wrapper); });
                _views.Drain();
                Write("WARN buckler projectile VIEW readback failed guid=0x" + unchecked((ulong)ArsenalBucklerCatalog.BucklerThrowProjectileGuid).ToString("X16"));
                return;
            }

            _bucklerViewRows = rows;
            _bucklerViewWrapper = wrapper;
            _bucklerViewCtxPtr = ctx.Pointer;
            _bucklerViewClonePtr = ticketClonePtr;
            Write("buckler projectile VIEW wrapper ready guid=0x" +
                  unchecked((ulong)ArsenalBucklerCatalog.BucklerThrowProjectileGuid).ToString("X16") +
                  " viewData=" + ArsenalBucklerCatalog.ThrowAxeViewDataGuid);
        }
        catch (Exception e)
        {
            _bucklerViewFailedCtxPtr = ctx.Pointer;
            Write("WARN buckler projectile VIEW insert failed: " + e.GetType().Name + ": " + e.Message);
        }
    }

    internal static void RetireBucklerProjectileView()
    {
        var rows = _bucklerViewRows;
        var wrapper = _bucklerViewWrapper;
        _bucklerViewRows = null;
        _bucklerViewWrapper = null;
        _bucklerViewCtxPtr = IntPtr.Zero;
        _bucklerViewClonePtr = IntPtr.Zero;
        if (rows == null && wrapper == null) return;
        try
        {
            if (rows != null && _views != null)
            {
                _views.Retire(rows, () => { if (wrapper != null) UnityObject.Destroy(wrapper); });
                _views.Drain();
            }
            else if (wrapper != null)
            {
                UnityObject.Destroy(wrapper);
            }
        }
        catch (Exception e)
        {
            Error("buckler-view-retire", e);
        }
    }
}
