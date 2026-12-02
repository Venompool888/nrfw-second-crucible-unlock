using System;
using UnityEngine;

namespace BossRematch
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "combat_trials";
        public static string TabId => "boss_rematch";
        public static string TabTitle => "大世界 Boss 重战";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 20;

        public static string GetStatusSummary()
        {
            if (!BossRematchMod.IsActive) return "未启用或版本校验未通过";
            string sp = BossRematchRuntime.IsMultiplayerBlockedNow
                ? "联机只读"
                : BossRematchRuntime.IsSinglePlayerAllowedNow
                    ? $"单机就绪(已加载战区 {BossRematchRuntime.LoadedDirectorCount})"
                    : "待进世界";
            bool autoAll = BossRematchMod.ActiveConfig?.AutoRematchAll.Value == true;
            return $"{sp} | 全局重战={(autoAll ? "开" : "关")} | 招式恢复={MoveInjectionRuntime.LastInjectedBossMoves} | 抓取={MoveInjectionRuntime.LastInjectedEnemyGrabs}";
        }

        public static void DrawHubContent(float contentWidth)
        {
            var ui = BossRematchMod.ActiveUi;
            if (ui == null)
            {
                GUILayout.Label("Boss 重战模块尚未就绪。", Array.Empty<GUILayoutOption>());
                return;
            }
            ui.DrawBody(contentWidth, inHub: true);
        }

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (string.Equals(actionId, "reset_all_loaded", StringComparison.OrdinalIgnoreCase))
                return BossRematchRuntime.RequestManualResetAllLoaded(force: true) > 0;
            if (string.Equals(actionId, "reset_boss", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(arg))
                return BossRematchRuntime.RequestManualReset(arg.Trim(), force: true);
            return false;
        }
    }
}
