using System;
using System.IO;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Nrfw;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Arsenal;

public sealed partial class ArsenalMod
{
    private static ResolverViews _views;
    private static ViewOwnership _whipViewRows;
    private static WeaponStaticDataAsset _whipStaticWrapper;
    private static bool _whipStaticSnapCaptured;
    private static PooledPrefabRef _whipOrigPrefabRef;
    private static WeaponStaticDataAsset.MovesetLabel _whipOrigMoveset;
    private static Sprite _whipOrigIcon;
    private static Sprite _whipOrigTexture;
    private static Texture2D _whipIconTexture;
    private static Sprite _whipIconSprite;
    private static IntPtr _plagueWhipViewCtxPtr;
    private static bool _whipViewPatched;
    private static bool _whipArmamentMapped;

    private static void InitViewsPipeline()
    {
        if (_views != null) return;
        _views = new ResolverViews(e => Error("views", e));
        _views.Bind(
            "Arsenal",
            PumpAllArsenalViews,
            () => _session?.Storage ?? IntPtr.Zero,
            () => Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>(),
            _ => { });
    }

    private static void PumpAllArsenalViews()
    {
        _views?.Drain();
        PumpPlagueWhipViews();
        PumpBucklerProjectileView();
    }

    private static void FinishViewsPipeline()
    {
        RevertPlagueWhipView();
        RetireBucklerProjectileView();
        _views?.Finish();
        if (_whipIconSprite != null)
        {
            UnityObject.Destroy(_whipIconSprite);
            _whipIconSprite = null;
        }
        if (_whipIconTexture != null)
        {
            UnityObject.Destroy(_whipIconTexture);
            _whipIconTexture = null;
        }
    }

    private static void PumpPlagueWhipViews()
    {
        if (!IsViewActive() || !_config.EnablePlagueWhip)
        {
            RevertPlagueWhipView();
            return;
        }

        var ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
        if (ctx == null || ctx.Pointer == IntPtr.Zero) return;

        if (ctx.Pointer != _plagueWhipViewCtxPtr)
        {
            _plagueWhipViewCtxPtr = ctx.Pointer;
            _whipViewPatched = false;
            _whipStaticSnapCaptured = false;
            _whipStaticWrapper = null;
        }

        EnsurePlagueWhipStaticAssetView(ctx);

        if (_ownedWhipArmament != null && !_whipArmamentMapped)
        {
            TryMapPlagueWhipArmamentView();
        }
    }

    private static void EnsurePlagueWhipStaticAssetView(RuntimeAssetResolutionContext ctx)
    {
        if (_whipViewPatched && _whipStaticWrapper != null)
        {
            return;
        }

        try
        {
            if (ctx.m_loadedWrappers == null ||
                !ctx.TryFindWrapperImpl(MakeGuid(ArsenalCatalog.PlagueWhipItemGuid), out var whipBase, true) ||
                whipBase == null)
            {
                return;
            }

            var whipAsset = whipBase.TryCast<WeaponStaticDataAsset>();
            if (whipAsset == null)
            {
                return;
            }

            if (!_whipStaticSnapCaptured || _whipStaticWrapper?.Pointer != whipAsset.Pointer)
            {
                _whipStaticSnapCaptured = true;
                _whipStaticWrapper = whipAsset;
                _whipOrigPrefabRef = whipAsset.PrefabRef;
                _whipOrigMoveset = whipAsset.Moveset;
                _whipOrigIcon = whipAsset.ItemIcon;
                _whipOrigTexture = whipAsset.ItemTexture;
            }

            EnsureWhipIconSpriteLoaded();

            // Shipped heroPlagueWhipView.prefab has MeshFilter(mesh=NONE); bind real whipAView.prefab
            // (32-bone rigged whipA_MDL) and embedded plague_whip.png icon.
            whipAsset.PrefabRef = new PooledPrefabRef
            {
                Guid = new SerializableGuid(ArsenalCatalog.PlagueWhipPrefabData1, ArsenalCatalog.PlagueWhipPrefabData2),
            };
            whipAsset.Moveset = WeaponStaticDataAsset.MovesetLabel.Katana;
            if (_whipIconSprite != null)
            {
                whipAsset.ItemIcon = _whipIconSprite;
                whipAsset.ItemTexture = _whipIconSprite;
            }

            _whipViewPatched = true;
            Write("plagueWhip VIEW patched prefab=whipAView moveset=Katana icon=" + (_whipIconSprite != null));
        }
        catch (Exception e)
        {
            Error("plagueWhip-static-view", e);
        }
    }

    private static void TryMapPlagueWhipArmamentView()
    {
        if (_whipArmamentMapped || _views == null)
            return;

        try
        {
            IntPtr? live = _views.LiveStorage();
            IntPtr curStorage = _session?.Storage ?? IntPtr.Zero;
            if (!live.HasValue || live.Value == IntPtr.Zero || live.Value != curStorage)
                return;

            var viewFrame = ViewFrame.Active;
            if (viewFrame == null || viewFrame.IsDisposed)
                return;

            var viewsLookup = viewFrame.ArmamentViews.Item1?.ViewsLookup;
            if (viewsLookup == null)
                return;

            var coiledRef = new AssetRefArmamentData { Id = MakeGuid(ArsenalCatalog.CoiledDawnArmamentGuid) };
            var bloodRef = new AssetRefArmamentData { Id = MakeGuid(ArsenalCatalog.BloodRustedSwordArmamentGuid) };
            string label;
            if (!viewsLookup.TryGetValue(coiledRef, out var templateView) || templateView == null)
            {
                if (!viewsLookup.TryGetValue(bloodRef, out templateView) || templateView == null)
                    return;
                label = "plagueWhip(fallback)";
            }
            else
            {
                label = "plagueWhip(coiledDawn)";
            }

            var targetRef = new AssetRefArmamentData { Id = MakeGuid(ArsenalCatalog.PlagueWhipRuntimeArmamentGuid) };
            var rows = _whipViewRows ??= new ViewOwnership();
            if (!viewsLookup.ContainsKey(targetRef))
            {
                rows.Insert(
                    () => viewsLookup.Add(targetRef, templateView),
                    () => viewsLookup.TryGetValue(targetRef, out var current) && current?.Pointer == templateView.Pointer,
                    () => viewsLookup.Remove(targetRef));
            }

            _whipArmamentMapped = true;
            Write(label + " ARMAMENT-VIEW mapped");
        }
        catch (Exception e)
        {
            Error("plagueWhip-armament-view", e);
        }
    }

    internal static void RevertPlagueWhipView()
    {
        try
        {
            if (_whipViewPatched && _whipStaticSnapCaptured && _whipStaticWrapper != null)
            {
                _whipStaticWrapper.PrefabRef = _whipOrigPrefabRef;
                _whipStaticWrapper.Moveset = _whipOrigMoveset;
                if (_whipIconSprite == null || _whipStaticWrapper.ItemIcon == _whipIconSprite)
                    _whipStaticWrapper.ItemIcon = _whipOrigIcon;
                if (_whipIconSprite == null || _whipStaticWrapper.ItemTexture == _whipIconSprite)
                    _whipStaticWrapper.ItemTexture = _whipOrigTexture;
                _whipViewPatched = false;
            }

            if (_whipViewRows != null && _whipViewRows.Count > 0 && _views != null)
            {
                var rowsToRetire = _whipViewRows;
                _whipViewRows = null;
                _views.Retire(rowsToRetire, () => { });
                _views.Drain();
            }
            _whipArmamentMapped = false;
        }
        catch (Exception e)
        {
            Error("plagueWhip-view-revert", e);
        }
    }

    private static void EnsureWhipIconSpriteLoaded()
    {
        if (_whipIconSprite != null) return;
        using Stream stream = typeof(ArsenalMod).Assembly.GetManifestResourceStream(ArsenalCatalog.PlagueWhipIconResourceName);
        if (stream == null)
            throw new FileNotFoundException("Missing embedded plague whip icon", ArsenalCatalog.PlagueWhipIconResourceName);

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            stream.CopyTo(ms);
            bytes = ms.ToArray();
        }

        _whipIconTexture = new Texture2D(2, 2) { hideFlags = HideFlags.DontSave };
        if (!ImageConversion.LoadImage(_whipIconTexture, new Il2CppStructArray<byte>(bytes), false))
            throw new InvalidOperationException("ImageConversion.LoadImage failed for plague_whip.png");

        _whipIconSprite = Sprite.Create(
            _whipIconTexture,
            new Rect(0f, 0f, _whipIconTexture.width, _whipIconTexture.height),
            new Vector2(0.5f, 0.5f),
            100f);
        _whipIconSprite.hideFlags = HideFlags.DontSave;
    }
}
