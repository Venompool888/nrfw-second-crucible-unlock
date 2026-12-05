using System;
using System.Runtime.InteropServices;
using Nrfw.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace Survival;

internal sealed class SurvivalHud
{
    private readonly HotkeyEdgeState _hotkey = new();
    private UguiCanvasRoot _root;
    private Text _text;
    private Image _bar;
    private string _lastText;
    private float _fraction = -1;
    private long _generation = -1, _revision = -1;
    private long _inputGeneration = -1;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public bool PollToggleHotkey(int vk, long generation)
    {
        if (generation != _inputGeneration) { _hotkey.Reset(); _inputGeneration = generation; }
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        bool eligible = pid == (uint)Environment.ProcessId && !Down(0x10) && !Down(0x11) && !Down(0x12);
        return _hotkey.StepBare(eligible, Down(vk));
    }

    internal void Render(long generation, bool visible, long revision, SurvivalHudSnapshot snap)
    {
        if (generation != _generation) { Dispose(); _generation = generation; }
        if (!visible) { _root?.SetVisible(false); return; }
        if (_root == null || !_root.IsAlive)
        {
            _root = UguiCanvasHelper.CreateOverlayCanvas("NRFW Survival HUD", 9000, interactive: false);
            var card = UguiCanvasHelper.CreatePanel(_root.RootRect, "Survival", new Color(.06f,.07f,.09f,.85f));
            UguiCanvasHelper.AnchorTopLeft(card.rectTransform, 18, 18, 354, 112);
            _text = UguiCanvasHelper.CreateText(card.transform, "Status", "", 16, Color.white, UguiCanvasHelper.AlignUpperLeft, wrap: false);
            _text.supportRichText = false;
            UguiCanvasHelper.StretchFull(_text.rectTransform, 10, 4, 8, 12);
            _bar = UguiCanvasHelper.CreatePanel(card.transform, "Hunger", Color.white);
            _lastText = null; _fraction = -1; _revision = -1;
        }
        _root.SetVisible(true);
        if (_revision == revision) return;
        var text = SurvivalPolicy.FormatHeaderLine(snap) + "\n" + SurvivalPolicy.FormatHungerLine(snap) + "\n" +
            SurvivalPolicy.FormatRespawnLine(snap) + "\n" + SurvivalPolicy.FormatDangerLine(snap);
        if (text != _lastText) { _text.text = text; _lastText = text; }
        float fraction = snap.HungerInitialized ? SurvivalPolicy.ComputeHungerFraction(snap.CurrentHunger, snap.MaxHunger) : 0;
        if (fraction != _fraction)
        {
            UguiCanvasHelper.AnchorTopLeft(_bar.rectTransform, 10, 100, 334 * fraction, 5);
            _bar.color = SurvivalPolicy.IsStarving(snap) ? Color.red : Color.green;
            _fraction = fraction;
        }
        _revision = revision;
    }

    internal void Dispose() { _root?.Destroy(); _root = null; _text = null; _bar = null; }
}
