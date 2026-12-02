using System;
using UnityEngine;

namespace WorldEvents
{
    // Locked reflection bridge discovered by ExcavationHub (zero compile-time dependency).
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "sandbox_world";
        public static string TabId => "world_events";
        public static string TabTitle => "世界导演与天气";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 10;

        public static string GetStatusSummary()
        {
            var inst = WorldEventsMod.Instance;
            if (inst == null || !inst.IsActive)
                return "已禁用 (版本守卫或 Hook 安装失败)";
            var t = WorldEventsRuntime.Telemetry;
            if (!t.HasSimulation)
                return "待命 (等待进入世界)";
            return WorldEventsPolicy.GetDifficultyLabel(t.RealmDifficulty)
                + " | " + t.Clock24
                + " | " + WorldEventsPolicy.GetWeatherTypeLabel(t.WeatherEnum);
        }

        public static bool TryExecuteAction(string actionId, string arg)
        {
            var inst = WorldEventsMod.Instance;
            if (inst == null || !inst.IsActive || string.IsNullOrEmpty(actionId)) return false;
            switch (actionId)
            {
                case "jump_dawn":
                    WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dawn);
                    return true;
                case "jump_noon":
                    WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Noon);
                    return true;
                case "jump_dusk":
                    WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dusk);
                    return true;
                case "jump_midnight":
                    WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Midnight);
                    return true;
                case "weather_default":
                    WorldEventsRuntime.RequestRestoreRegionDefault();
                    return true;
                case "weather":
                    if (string.IsNullOrEmpty(arg)) return false;
                    WorldEventsRuntime.RequestApplyWeatherPreset(arg);
                    return true;
                case "reset_vanilla":
                    WorldEventsRuntime.RequestResetAllToVanilla();
                    return true;
                default:
                    return false;
            }
        }

        public static void DrawHubContent(float contentWidth)
        {
            var inst = WorldEventsMod.Instance;
            if (inst == null || !inst.IsActive || inst.Panel == null)
            {
                GUILayout.Label("【世界导演与天气】已禁用（详见 MelonLoader 日志）");
                return;
            }
            inst.Panel.DrawHubContent(contentWidth);
        }
    }
}
