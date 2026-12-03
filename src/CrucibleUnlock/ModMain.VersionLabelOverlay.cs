using System;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CrucibleUnlock;

public partial class ModMain
{
    private GameObject _badgeCanvas;
    private Text _badgeText;

    // T-081: only the non-interactive badge. Canvas and Font live in runtime-only modules.
    private void CreateVersionLabel(ref string step)
    {
        var canvasType = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name.StartsWith("UnityEngine", StringComparison.Ordinal))
            .Select(a => a.GetType("UnityEngine.Canvas")).FirstOrDefault(t => t != null)
            ?? throw new TypeLoadException("UnityEngine.Canvas runtime metadata unavailable");
        _badgeCanvas = new GameObject("NRFW_CrucibleUnlock_VersionLabel");
        _badgeCanvas.hideFlags = HideFlags.DontSave;
        Object.DontDestroyOnLoad(_badgeCanvas);
        var rawCanvas = _badgeCanvas.AddComponent(Il2CppType.From(canvasType));
        var canvas = WrapBadgeProxy(rawCanvas, canvasType);
        SetBadgeEnum(canvas, "renderMode", 0); // ScreenSpaceOverlay
        BadgeProperty(canvasType, "sortingOrder").SetValue(canvas, 29000);

        step = "canvas.scaler";
        var scaler = AddBadgeComponent<CanvasScaler>(_badgeCanvas);
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        step = "background";
        var panel = CreateBadgeRect(_badgeCanvas.transform, "VersionBadge");
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.zero;
        panel.anchoredPosition = new Vector2(8f, 8f);
        panel.sizeDelta = new Vector2(520f, 30f);
        var image = AddBadgeComponent<Image>(panel.gameObject);
        image.color = new Color(0f, 0f, 0f, 0.55f);
        image.raycastTarget = false;

        step = "text";
        var label = CreateBadgeRect(panel, "BadgeText");
        label.anchorMin = Vector2.zero;
        label.anchorMax = Vector2.one;
        label.offsetMin = new Vector2(6f, 2f);
        label.offsetMax = new Vector2(-6f, -2f);
        _badgeText = AddBadgeComponent<Text>(label.gameObject);
        _badgeText.fontSize = 15;
        _badgeText.raycastTarget = false;
        SetBadgeEnum(_badgeText, "alignment", 3); // MiddleLeft
        SetBadgeEnum(_badgeText, "horizontalOverflow", 1);

        step = "font";
        var fontProperty = BadgeProperty(typeof(Text), "font");
        var font = CreateBadgeFont(fontProperty.PropertyType);
        fontProperty.SetValue(_badgeText, font);
    }

    private static T AddBadgeComponent<T>(GameObject go) where T : Component =>
        go.AddComponent(Il2CppType.Of<T>())?.TryCast<T>() ?? throw new InvalidOperationException("Cannot add " + typeof(T).Name);

    private static RectTransform CreateBadgeRect(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.hideFlags = HideFlags.DontSave;
        var rect = AddBadgeComponent<RectTransform>(go);
        rect.parent = parent; // The two-argument SetParent overload is stripped.
        rect.localScale = Vector3.one;
        rect.localPosition = Vector3.zero;
        rect.localRotation = Quaternion.identity;
        return rect;
    }

    private static PropertyInfo BadgeProperty(Type type, string name) =>
        type.GetProperty(name) ?? throw new MissingMemberException(type.FullName, name);

    private static void SetBadgeEnum(object target, string name, int value)
    {
        var property = BadgeProperty(target.GetType(), name);
        property.SetValue(target, Enum.ToObject(property.PropertyType, value));
    }

    // T-081: AddComponent can return a base Component proxy, not a valid Canvas setter target.
    private static Object WrapBadgeProxy(Object raw, Type target) => target.IsInstanceOfType(raw)
        ? raw : (Object)Activator.CreateInstance(target, new object[] { raw.Pointer });

    private static Object CreateBadgeFont(Type type)
    {
        string[] names = { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI" };
        const string method = "CreateDynamicFontFromOSFont";
        var array = type.GetMethod(method, new[] { typeof(Il2CppStringArray), typeof(int) });
        var raw = (Object)array?.Invoke(null, new object[] { new Il2CppStringArray(names), 16 });
        if (raw == null)
        {
            var single = type.GetMethod(method, new[] { typeof(string), typeof(int) }) ?? throw new MissingMethodException(type.FullName, method);
            foreach (var name in names)
            {
                raw = (Object)single.Invoke(null, new object[] { name, 16 });
                if (raw != null) break;
            }
        }
        if (raw == null) throw new InvalidOperationException("No badge font available");
        var font = WrapBadgeProxy(raw, type);
        font.hideFlags = HideFlags.DontSave;
        Object.DontDestroyOnLoad(font);
        return font;
    }

    private void ApplyVersionLabel(string text, bool mixed)
    {
        _badgeText.text = text;
        _badgeText.color = mixed ? new Color(1f, 0.35f, 0.35f) : Color.white;
    }

    private void DestroyVersionLabel()
    {
        if (_badgeCanvas != null) Object.Destroy(_badgeCanvas);
    }
}
