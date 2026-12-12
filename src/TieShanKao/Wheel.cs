#nullable enable
using System;
using System.Reflection;
using HarmonyLib;
using Il2CppMoon.Forsaken;
using UnityEngine;
using UnityEngine.UI;

namespace TieShanKao;

// Local UI extension. A null Gesture/Callout stays null: no invented asset
// ID is registered, saved, or sent over Quantum's player-command channel.
internal sealed class Wheel
{
    private static Wheel? live;
    private readonly HarmonyLib.Harmony patches = new("rin2.tieshankao.localwheel");
    private readonly TieMod mod;
    private GestureScreen? screen;
    private GesturePage? page;
    private GestureSlot? slot;
    private Sprite? previous;
    private Color oldColor;
    private bool oldEnabled, oldActive;
    private string? oldText;
    private const string Label = "铁山靠";
    private int touched = -10;
    private bool failed;

    internal Wheel(TieMod owner) { mod = owner; }

    internal void Install()
    {
        Hook("OnSlotPressed",nameof(Press),false,typeof(GestureSlot));
        Hook("ConfirmSelectedGesture",nameof(Confirm),false);
        Hook("OnUpdateActiveScreen",nameof(Refresh),true,typeof(float));
        Hook("Hide",nameof(Hide),false);
        live = this;
    }

    private void Hook(string target, string method, bool after, params Type[] args)
    {
        var original = typeof(GestureScreen).GetMethod(target,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,
            null,args,null) ?? throw new MissingMethodException(target);
        var handler = new HarmonyMethod(typeof(Wheel),method);
        if (after) patches.Patch(original,postfix:handler);
        else patches.Patch(original,prefix:handler);
    }

    private static void Refresh(GestureScreen __instance)
    {
        if (live == null || live.failed) return;
        try { live.Sync(__instance); }
        catch (Exception e) { live.Disable(e); }
    }

    private static void Hide(GestureScreen __instance)
    {
        if (live == null || live.failed) return;
        try { if (live.screen == __instance) live.Clear(); }
        catch (Exception e) { live.Disable(e); }
    }

    private static bool Press(GestureScreen __instance, GestureSlot __0) => PassThrough(__instance,__0);
    private static bool Confirm(GestureScreen __instance)
    {
        try { return PassThrough(__instance,__instance.m_selectedSlot); }
        catch { return true; }
    }

    private static bool PassThrough(GestureScreen view, GestureSlot? item)
    {
        var w = live;
        if (w == null || w.failed) return true;
        try
        {
            if (item == null || item != w.slot || view != w.screen || w.page != view.CurrentPage ||
                !Empty(item) || item.icon.sprite != w.mod.Icon || Editing(view)) return true;
            w.Play();
            return false;
        }
        catch (Exception e) { w.Disable(e); return true; }
    }

    private static bool Editing(GestureScreen view) =>
        view.GestureSwapScreen != null && view.GestureSwapScreen.IsVisible;
    private static bool Empty(GestureSlot? s) =>
        s != null && s.icon != null && s.Gesture == null && s.Callout == null;

    private bool OwnsImage(GestureSlot s) => s.icon.sprite == mod.Icon;

    private void Sync(GestureScreen view)
    {
        if (view == null || !view.isActiveAndEnabled || !view.IsVisible || Editing(view)) { Clear(); return; }
        var current = view.CurrentPage;
        if (screen != view || page != current) Clear();
        screen = view;
        page = current;
        touched = Time.frameCount;
        if (current == null) return;
        if (slot != null && !Empty(slot)) RestoreSlot();
        if (slot == null)
        {
            var items = new[] { current.Up,current.UpRight,current.Right,current.DownRight,
                                current.Down,current.DownLeft,current.Left,current.UpLeft };
            // Never fill a callout page or displace an equipped gesture.
            foreach (var s in items) if (s != null && s.Callout != null) return;
            foreach (var s in items)
            {
                if (!Empty(s) || !s.gameObject.activeInHierarchy) continue;
                var image = s.icon;
                if (image.enabled && image.gameObject.activeSelf && image.sprite != null && image.sprite != view.EmptyGestureIcon) continue;
                slot = s;
                previous = image.sprite;
                oldEnabled = image.enabled;
                oldActive = image.gameObject.activeSelf;
                oldColor = image.color;
                break;
            }
        }
        if (slot == null) return;
        var icon = slot.icon;
        if (!OwnsImage(slot))
        {
            if (icon.sprite != previous && icon.sprite != view.EmptyGestureIcon && icon.sprite != null)
            { RestoreSlot(); return; }
            icon.sprite = mod.Icon;
            if (!icon.gameObject.activeSelf) icon.gameObject.SetActive(true);
            icon.color = Color.white;
            icon.enabled = true;
        }
        var label = view.GestureName;
        if (label == null) return;
        if (view.m_selectedSlot == slot)
        {
            if (label.text != Label) oldText = label.text;
            label.text = Label;
        }
        else RestoreText();
    }

    private void RestoreText()
    {
        if (oldText != null && screen != null && screen.GestureName != null && screen.GestureName.text == Label)
            screen.GestureName.text = oldText;
        oldText = null;
    }

    private void RestoreSlot()
    {
        var s = slot;
        slot = null;
        if (s != null && Empty(s) && OwnsImage(s))
        {
            s.icon.sprite = previous;
            s.icon.color = oldColor;
            s.icon.enabled = oldEnabled;
            if (!oldActive) s.icon.gameObject.SetActive(false);
        }
        previous = null;
        RestoreText();
    }

    private void Clear()
    {
        RestoreSlot();
        screen = null;
        page = null;
        touched = -10;
    }

    internal bool Open => !failed && screen != null && screen.IsVisible && Time.frameCount-touched <= 2;
    internal void Play()
    {
        var view = screen;
        var hero = view != null ? view.Context?.HeroView : null;
        Clear();
        if (view != null) view.RequestBackClose();
        mod.Request(hero);
    }

    private void Disable(Exception e)
    {
        failed = true;
        try { Clear(); } catch { }
        mod.LoggerInstance.Warning("Wheel inactive, hotkey remains available. "+e.Message);
    }

    internal void Shutdown()
    {
        live = null;
        try { Clear(); }
        finally { patches.UnpatchSelf(); }
    }
}
