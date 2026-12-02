using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Survival
{
    internal sealed class SurvivalHud
    {
        private const int MaxErrors = 3;
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkAlt = 0x12;
        private readonly HotkeyEdgeState _hotkey = new HotkeyEdgeState();
        private GUIStyle _headerStyle;
        private GUIStyle _lineStyle;
        private GUIStyle _warnStyle;
        private int _errors;
        private bool _faulted;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        public bool PollToggleHotkey(int virtualKey)
        {
            try
            {
                bool focused = IsCurrentProcessForeground();
                bool noModifiers =
                    (GetAsyncKeyState(VkControl) & 0x8000) == 0 &&
                    (GetAsyncKeyState(VkAlt) & 0x8000) == 0 &&
                    (GetAsyncKeyState(VkShift) & 0x8000) == 0;
                bool down = focused && noModifiers && (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
                return _hotkey.Step(focused, down);
            }
            catch
            {
                _hotkey.Reset();
                return false;
            }
        }

        public void ResetHotkey() => _hotkey.Reset();

        public void Draw(SurvivalHudSnapshot snapshot, bool visible, Action<string> logError)
        {
            if (_faulted || !visible || !snapshot.SessionActive || !snapshot.HasBoundHero)
                return;

            try
            {
                var tex = Texture2D.whiteTexture;
                if (tex == null) return;

                EnsureStyles();
                if (_headerStyle == null || _lineStyle == null || _warnStyle == null)
                    return;

                int sw = Screen.width;
                int sh = Screen.height;
                if (sw < 320 || sh < 200) return;

                const float panelW = 292f;
                const float panelH = 104f;
                float x = 18f;
                float y = 18f;
                if (x + panelW > sw) x = Math.Max(4f, sw - panelW - 4f);
                if (y + panelH > sh) y = Math.Max(4f, sh - panelH - 4f);

                bool starving = SurvivalPolicy.IsStarving(snapshot);
                float hungerFrac = snapshot.HungerEnabled && snapshot.HasHungerComponent && snapshot.HungerInitialized
                    ? SurvivalPolicy.ComputeHungerFraction(snapshot.CurrentHunger, snapshot.MaxHunger)
                    : 0f;

                Color prevColor = GUI.color;
                try
                {
                    // Translucent dark card background
                    GUI.color = new Color(0.06f, 0.07f, 0.09f, 0.78f);
                    GUI.DrawTexture(new Rect(x, y, panelW, panelH), tex);

                    // Top accent bar (amber normally, crimson while starving)
                    GUI.color = starving
                        ? new Color(0.90f, 0.22f, 0.18f, 0.95f)
                        : new Color(0.84f, 0.64f, 0.28f, 0.90f);
                    GUI.DrawTexture(new Rect(x, y, panelW, 3f), tex);

                    // Header line
                    GUI.color = Color.white;
                    GUI.Label(new Rect(x + 10f, y + 7f, panelW - 20f, 20f), SurvivalPolicy.FormatHeaderLine(snapshot), _headerStyle);

                    // Hunger progress bar
                    float barX = x + 10f;
                    float barY = y + 29f;
                    float barW = panelW - 20f;
                    const float barH = 10f;

                    GUI.color = new Color(0.18f, 0.19f, 0.22f, 0.92f);
                    GUI.DrawTexture(new Rect(barX, barY, barW, barH), tex);

                    if (snapshot.HungerEnabled && snapshot.HasHungerComponent && snapshot.HungerInitialized && hungerFrac > 0f)
                    {
                        GUI.color = starving
                            ? new Color(0.88f, 0.20f, 0.18f, 0.95f)
                            : hungerFrac > 0.50f
                                ? new Color(0.32f, 0.76f, 0.36f, 0.95f)
                                : new Color(0.92f, 0.66f, 0.20f, 0.95f);
                        GUI.DrawTexture(new Rect(barX + 1f, barY + 1f, (barW - 2f) * hungerFrac, barH - 2f), tex);
                    }

                    // Status lines
                    GUI.color = Color.white;
                    GUI.Label(
                        new Rect(x + 10f, y + 43f, panelW - 20f, 18f),
                        SurvivalPolicy.FormatHungerLine(snapshot),
                        starving ? _warnStyle : _lineStyle);

                    int remRespawns = SurvivalPolicy.RemainingRespawns(snapshot.MaxRespawnAttempts, snapshot.DeathsUsed);
                    bool respawnAlert = snapshot.PermadeathEnabled || (snapshot.LimitedRespawnEnabled && remRespawns == 0);
                    GUI.Label(
                        new Rect(x + 10f, y + 61f, panelW - 20f, 18f),
                        SurvivalPolicy.FormatRespawnLine(snapshot),
                        respawnAlert ? _warnStyle : _lineStyle);

                    GUI.Label(
                        new Rect(x + 10f, y + 79f, panelW - 20f, 18f),
                        SurvivalPolicy.FormatDangerLine(snapshot),
                        _lineStyle);
                }
                finally
                {
                    GUI.color = prevColor;
                }
            }
            catch (Exception e)
            {
                if (++_errors >= MaxErrors) _faulted = true;
                logError?.Invoke("hud-draw error (" + _errors + "/" + MaxErrors + "): " + e.GetType().Name + ": " + e.Message);
            }
        }

        private void EnsureStyles()
        {
            if (_headerStyle != null) return;
            var skin = GUI.skin;
            var baseLabel = skin?.label;
            if (baseLabel == null) return;

            _headerStyle = new GUIStyle(baseLabel)
            {
                fontSize = 13,
            };
            _headerStyle.normal.textColor = new Color(0.96f, 0.84f, 0.52f, 1f);

            _lineStyle = new GUIStyle(baseLabel)
            {
                fontSize = 12,
            };
            _lineStyle.normal.textColor = new Color(0.92f, 0.94f, 0.96f, 1f);

            _warnStyle = new GUIStyle(baseLabel)
            {
                fontSize = 12,
            };
            _warnStyle.normal.textColor = new Color(1.0f, 0.42f, 0.36f, 1f);
        }

        private static bool IsCurrentProcessForeground()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            return pid != 0 && pid == (uint)Environment.ProcessId;
        }
    }
}
