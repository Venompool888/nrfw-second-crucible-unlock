using System;
using UnityEngine;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        private static readonly HotkeyChordDetector OverlayHotkey = new();
        private static bool _overlayVisible, _wasDocked;

        public override void OnUpdate()
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled) return;
                if (ExcavationHubBridge.HubControlled) _wasDocked = true;
                else if (!SiteDisabled(nameof(OnUpdate)))
                {
                    bool focused = Application.isFocused;
                    bool fired = OverlayHotkey.Update(focused && !_wasDocked, IsKeyDown(PvpArenaPolicy.VkControl),
                        IsKeyDown(PvpArenaPolicy.VkMenuAlt), IsKeyDown(PvpArenaPolicy.VkShift), IsKeyDown(PvpArenaPolicy.VkF10));
                    _wasDocked = false;
                    if (fired)
                    {
                        _overlayVisible = !_overlayVisible;
                        Write("[ui] overlay " + (_overlayVisible ? "OPENED" : "CLOSED") + " (Ctrl+F10)");
                    }
                    SiteSuccess(nameof(OnUpdate));
                }
                FlushLogs();
            }
            catch (Exception ex) { HookFailed(nameof(OnUpdate), ex); }
        }

        public override void OnGUI()
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || ExcavationHubBridge.HubControlled || SiteDisabled(nameof(OnGUI))) return;
                DrawOverlay();
                SiteSuccess(nameof(OnGUI));
            }
            catch (Exception ex) { HookFailed(nameof(OnGUI), ex); }
        }
    }
}
