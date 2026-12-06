using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;

namespace Nrfw.Ui;

/// <summary>
/// Reusable, 100% IL2CPP-safe Unity uGUI ScreenSpaceOverlay Canvas builder.
/// No Rest for the Wicked uses a custom SRP (MoonRenderPipeline) + HDR/FSR3 where
/// MoonRenderPipelineView.DrawUI composites ScreenSpaceOverlay Canvases via
/// ScriptableRenderContext.DrawUIOverlay_Internal, whereas legacy IMGUI OnGUI() is never composited.
///
/// Resolves UnityEngine.UIModule (Canvas) and UnityEngine.TextRenderingModule (Font/TextAnchor)
/// at runtime via reflection so plugins only need compile-time references to
/// UnityEngine.CoreModule and UnityEngine.UI (both present in vendor/generated).
/// </summary>
internal sealed class UguiCanvasRoot
{
    internal GameObject RootObject { get; }
    internal RectTransform RootRect { get; }
    internal Component CanvasComponent { get; }
    internal CanvasScaler Scaler { get; }
    internal GraphicRaycaster Raycaster { get; }

    internal UguiCanvasRoot(
        GameObject rootObject,
        RectTransform rootRect,
        Component canvasComponent,
        CanvasScaler scaler,
        GraphicRaycaster raycaster)
    {
        RootObject = rootObject;
        RootRect = rootRect;
        CanvasComponent = canvasComponent;
        Scaler = scaler;
        Raycaster = raycaster;
    }

    internal bool IsAlive => RootObject != null;

    internal void SetVisible(bool visible)
    {
        if (RootObject != null && RootObject.activeSelf != visible)
            RootObject.SetActive(visible);
    }

    internal void Destroy()
    {
        if (RootObject != null)
        {
            UnityEngine.Object.Destroy(RootObject);
        }
    }
}

internal static class UguiCanvasHelper
{
    // Mirrors UnityEngine.TextAnchor values without compile-time TextRenderingModule reference.
    internal const int AlignUpperLeft = 0;
    internal const int AlignUpperCenter = 1;
    internal const int AlignUpperRight = 2;
    internal const int AlignMiddleLeft = 3;
    internal const int AlignMiddleCenter = 4;
    internal const int AlignMiddleRight = 5;
    internal const int AlignLowerLeft = 6;
    internal const int AlignLowerCenter = 7;

    private static readonly string[] CjkFontCandidates =
    {
        "Microsoft YaHei UI",
        "Microsoft YaHei",
        "SimHei",
        "Segoe UI",
    };

    private static bool _reflectionInit;
    private static Type _canvasType;
    private static Type _renderModeType;
    private static PropertyInfo _canvasRenderModeProp;
    private static PropertyInfo _canvasSortingOrderProp;
    private static PropertyInfo _canvasPixelPerfectProp;

    private static Type _fontType;
    private static Type _textAnchorType;
    private static Type _fontStyleType;
    private static Type _horizOverflowType;
    private static Type _vertOverflowType;
    private static PropertyInfo _textFontProp;
    private static PropertyInfo _textAlignmentProp;
    private static PropertyInfo _textFontStyleProp;
    private static PropertyInfo _textHorizOverflowProp;
    private static PropertyInfo _textVertOverflowProp;

    private static bool _fontAttempted;
    private static UnityEngine.Object _cjkFont;
    private static Sprite _whiteSprite;
    private static Texture2D _whiteTex;
    private static readonly HashSet<string> LoggedWarnings = new(StringComparer.Ordinal);

    internal static bool HasCjkFont
    {
        get
        {
            EnsureFontLoaded();
            return _cjkFont != null;
        }
    }

    internal static UguiCanvasRoot CreateOverlayCanvas(
        string name,
        int sortingOrder,
        bool interactive,
        float refWidth = 1920f,
        float refHeight = 1080f)
    {
        EnsureReflection();
        EnsureFontLoaded();

        if (_canvasType == null || _canvasRenderModeProp == null || _renderModeType == null)
            throw new InvalidOperationException("UnityEngine.Canvas runtime metadata unavailable.");

        var rootGo = new GameObject(name);
        rootGo.hideFlags = HideFlags.DontSave;
        UnityEngine.Object.DontDestroyOnLoad(rootGo);

        try
        {
            var canvasIl2Type = Il2CppType.From(_canvasType);
            Component rawCanvas = rootGo.AddComponent(canvasIl2Type);
            if (rawCanvas == null)
                throw new InvalidOperationException("Failed to add UnityEngine.Canvas component.");

            // AddComponent(Il2CppSystem.Type) returns a base UnityEngine.Component proxy;
            // wrap its native pointer as UnityEngine.Canvas before writing Canvas properties.
            object canvasProxy = UguiReflectionGuard.WrapProxy(rawCanvas, rawCanvas.Pointer, _canvasType);
            UguiReflectionGuard.SetPropertyStrict(canvasProxy, _canvasRenderModeProp, Enum.ToObject(_renderModeType, 0)); // ScreenSpaceOverlay
            if (_canvasSortingOrderProp != null)
                UguiReflectionGuard.SetPropertyStrict(canvasProxy, _canvasSortingOrderProp, sortingOrder);
            if (_canvasPixelPerfectProp != null)
                UguiReflectionGuard.SetPropertyStrict(canvasProxy, _canvasPixelPerfectProp, true);

            CanvasScaler scaler = AddComp<CanvasScaler>(rootGo);
            if (scaler != null)
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(refWidth, refHeight);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 0.5f;
            }

            GraphicRaycaster raycaster = null;
            if (interactive)
            {
                raycaster = AddComp<GraphicRaycaster>(rootGo);
            }

            RectTransform rootRect = rootGo.GetComponent(Il2CppType.Of<RectTransform>())?.TryCast<RectTransform>()
                ?? AddComp<RectTransform>(rootGo);

            return new UguiCanvasRoot(rootGo, rootRect, (canvasProxy as Component) ?? rawCanvas, scaler, raycaster);
        }
        catch
        {
            try { UnityEngine.Object.Destroy(rootGo); } catch { }
            throw;
        }
    }

    internal static T AddComp<T>(GameObject go) where T : Component
    {
        if (go == null) return null;
        var comp = go.AddComponent(Il2CppType.Of<T>());
        return comp != null ? comp.TryCast<T>() : null;
    }

    internal static RectTransform CreateRect(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.hideFlags = HideFlags.DontSave;
        var rt = AddComp<RectTransform>(go);
        AttachToParent(rt, parent);
        return rt;
    }

    internal static void AttachToParent(RectTransform child, Transform parent)
    {
        if (child == null || parent == null) return;
        // Avoid Transform.SetParent(Transform, bool) which is a stripped IL2CPP stub in Unity 6000.
        child.parent = parent;
        child.localScale = Vector3.one;
        child.localPosition = Vector3.zero;
        child.localRotation = Quaternion.identity;
    }

    internal static void StretchFull(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
    {
        if (rt == null) return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
    }

    internal static void AnchorTopLeft(RectTransform rt, float x, float y, float width, float height)
    {
        if (rt == null) return;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(width, height);
    }

    internal static void AnchorBottomLeft(RectTransform rt, float x, float yFromBottom, float width, float height)
    {
        if (rt == null) return;
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = new Vector2(x, yFromBottom);
        rt.sizeDelta = new Vector2(width, height);
    }

    internal static Image CreatePanel(Transform parent, string name, Color color, bool raycastTarget = false)
    {
        var rt = CreateRect(parent, name);
        var img = AddComp<Image>(rt.gameObject);
        if (img != null)
        {
            img.sprite = GetWhiteSprite();
            img.type = Image.Type.Simple;
            img.color = color;
            img.raycastTarget = raycastTarget;
        }
        return img;
    }

    internal static void AddBorder(Transform parent, Color color, float thickness)
    {
        if (parent == null || thickness <= 0f) return;

        var top = CreatePanel(parent, "BorderTop", color).rectTransform;
        top.anchorMin = new Vector2(0f, 1f);
        top.anchorMax = new Vector2(1f, 1f);
        top.pivot = new Vector2(0.5f, 1f);
        top.anchoredPosition = Vector2.zero;
        top.sizeDelta = new Vector2(0f, thickness);

        var bottom = CreatePanel(parent, "BorderBottom", color).rectTransform;
        bottom.anchorMin = new Vector2(0f, 0f);
        bottom.anchorMax = new Vector2(1f, 0f);
        bottom.pivot = new Vector2(0.5f, 0f);
        bottom.anchoredPosition = Vector2.zero;
        bottom.sizeDelta = new Vector2(0f, thickness);

        var left = CreatePanel(parent, "BorderLeft", color).rectTransform;
        left.anchorMin = new Vector2(0f, 0f);
        left.anchorMax = new Vector2(0f, 1f);
        left.pivot = new Vector2(0f, 0.5f);
        left.anchoredPosition = Vector2.zero;
        left.sizeDelta = new Vector2(thickness, 0f);

        var right = CreatePanel(parent, "BorderRight", color).rectTransform;
        right.anchorMin = new Vector2(1f, 0f);
        right.anchorMax = new Vector2(1f, 1f);
        right.pivot = new Vector2(1f, 0.5f);
        right.anchoredPosition = Vector2.zero;
        right.sizeDelta = new Vector2(thickness, 0f);
    }

    internal static Text CreateText(
        Transform parent,
        string name,
        string content,
        int fontSize,
        Color color,
        int alignCode = AlignMiddleLeft,
        bool wrap = true,
        bool bold = false,
        bool raycastTarget = false)
    {
        EnsureReflection();
        EnsureFontLoaded();

        var rt = CreateRect(parent, name);
        var txt = AddComp<Text>(rt.gameObject);
        if (txt == null) return null;

        txt.text = content ?? "";
        txt.fontSize = fontSize;
        txt.color = color;
        txt.supportRichText = true;
        txt.raycastTarget = raycastTarget;
        txt.lineSpacing = 1.15f;
        ApplyTextRuntimeProps(txt, alignCode, wrap, bold);
        return txt;
    }

    internal static void ApplyTextRuntimeProps(Text txt, int alignCode, bool wrap, bool bold)
    {
        if (txt == null) return;
        EnsureReflection();
        EnsureFontLoaded();

        if (_cjkFont != null && _textFontProp != null)
            UguiReflectionGuard.TrySetProperty(txt, _textFontProp, _cjkFont, LogWarnOnce, "Text.font");
        if (_textAlignmentProp != null && _textAnchorType != null)
            UguiReflectionGuard.TrySetProperty(txt, _textAlignmentProp, Enum.ToObject(_textAnchorType, alignCode), LogWarnOnce, "Text.alignment");
        if (_textFontStyleProp != null && _fontStyleType != null)
            UguiReflectionGuard.TrySetProperty(txt, _textFontStyleProp, Enum.ToObject(_fontStyleType, bold ? 1 : 0), LogWarnOnce, "Text.fontStyle");
        if (_textHorizOverflowProp != null && _horizOverflowType != null)
            UguiReflectionGuard.TrySetProperty(txt, _textHorizOverflowProp, Enum.ToObject(_horizOverflowType, wrap ? 0 : 1), LogWarnOnce, "Text.horizontalOverflow");
        if (_textVertOverflowProp != null && _vertOverflowType != null)
            UguiReflectionGuard.TrySetProperty(txt, _textVertOverflowProp, Enum.ToObject(_vertOverflowType, 1), LogWarnOnce, "Text.verticalOverflow");
    }

    internal static Sprite GetWhiteSprite()
    {
        if (_whiteSprite != null) return _whiteSprite;
        _whiteTex = new Texture2D(1, 1);
        _whiteTex.hideFlags = HideFlags.DontSave;
        UnityEngine.Object.DontDestroyOnLoad(_whiteTex);
        _whiteTex.SetPixel(0, 0, Color.white);
        _whiteTex.Apply();

        _whiteSprite = Sprite.Create(_whiteTex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f));
        _whiteSprite.hideFlags = HideFlags.DontSave;
        UnityEngine.Object.DontDestroyOnLoad(_whiteSprite);
        return _whiteSprite;
    }

    private static void EnsureReflection()
    {
        if (_reflectionInit) return;
        _reflectionInit = true;

        _canvasType = ResolveUnityType("UnityEngine.Canvas");
        if (_canvasType != null)
        {
            _canvasRenderModeProp = _canvasType.GetProperty("renderMode", BindingFlags.Public | BindingFlags.Instance);
            _canvasSortingOrderProp = _canvasType.GetProperty("sortingOrder", BindingFlags.Public | BindingFlags.Instance);
            _canvasPixelPerfectProp = _canvasType.GetProperty("pixelPerfect", BindingFlags.Public | BindingFlags.Instance);
            _renderModeType = _canvasRenderModeProp?.PropertyType ?? ResolveUnityType("UnityEngine.RenderMode");
        }

        var textType = typeof(Text);
        _textFontProp = textType.GetProperty("font", BindingFlags.Public | BindingFlags.Instance);
        _textAlignmentProp = textType.GetProperty("alignment", BindingFlags.Public | BindingFlags.Instance);
        _textFontStyleProp = textType.GetProperty("fontStyle", BindingFlags.Public | BindingFlags.Instance);
        _textHorizOverflowProp = textType.GetProperty("horizontalOverflow", BindingFlags.Public | BindingFlags.Instance);
        _textVertOverflowProp = textType.GetProperty("verticalOverflow", BindingFlags.Public | BindingFlags.Instance);

        _fontType = _textFontProp?.PropertyType ?? ResolveUnityType("UnityEngine.Font");
        _textAnchorType = _textAlignmentProp?.PropertyType ?? ResolveUnityType("UnityEngine.TextAnchor");
        _fontStyleType = _textFontStyleProp?.PropertyType ?? ResolveUnityType("UnityEngine.FontStyle");
        _horizOverflowType = _textHorizOverflowProp?.PropertyType ?? ResolveUnityType("UnityEngine.HorizontalWrapMode");
        _vertOverflowType = _textVertOverflowProp?.PropertyType ?? ResolveUnityType("UnityEngine.VerticalWrapMode");
    }

    private static void EnsureFontLoaded()
    {
        if (_fontAttempted) return;
        _fontAttempted = true;
        EnsureReflection();
        if (_fontType == null) return;

        try
        {
            object created = null;
            MethodInfo createArray = _fontType.GetMethod(
                "CreateDynamicFontFromOSFont",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(Il2CppStringArray), typeof(int) },
                null);

            if (createArray != null)
            {
                var il2Names = new Il2CppStringArray(CjkFontCandidates);
                created = createArray.Invoke(null, new object[] { il2Names, 16 });
            }

            if (created == null)
            {
                MethodInfo createSingle = _fontType.GetMethod(
                    "CreateDynamicFontFromOSFont",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(string), typeof(int) },
                    null);
                if (createSingle != null)
                {
                    for (int i = 0; i < CjkFontCandidates.Length; i++)
                    {
                        created = createSingle.Invoke(null, new object[] { CjkFontCandidates[i], 16 });
                        if (created != null) break;
                    }
                }
            }

            if (created is UnityEngine.Object fontObj && fontObj != null)
            {
                object wrapped = UguiReflectionGuard.WrapProxy(fontObj, fontObj.Pointer, _fontType);
                if (wrapped is UnityEngine.Object typedFont && typedFont != null)
                {
                    typedFont.hideFlags = HideFlags.DontSave;
                    try { UnityEngine.Object.DontDestroyOnLoad(typedFont); } catch { }
                    _cjkFont = typedFont;
                }
            }
        }
        catch (Exception ex)
        {
            LogWarnOnce("EnsureFontLoaded: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static void LogWarnOnce(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        lock (LoggedWarnings)
        {
            if (!LoggedWarnings.Add(message)) return;
        }
        try { MelonLogger.Warning("[UguiCanvasHelper] " + message); } catch { }
    }

    private static Type ResolveUnityType(string fullName)
    {
        Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
        for (int i = 0; i < asms.Length; i++)
        {
            try
            {
                string name = asms[i].GetName().Name ?? "";
                if (!name.StartsWith("UnityEngine", StringComparison.Ordinal)) continue;
                Type t = asms[i].GetType(fullName, throwOnError: false);
                if (t != null) return t;
            }
            catch { }
        }
        return null;
    }
}
