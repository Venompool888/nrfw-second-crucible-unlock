using System;

namespace PvpArena
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "combat_trials";
        public static string TabId => "pvp_arena";
        public static string TabTitle => "决斗与竞技场";
        public static string StatusBadge => "EXP";
        public static int SortOrder => 30;

        public static string GetStatusSummary()
        {
            if (!PvpArenaMod.IsModEnabled) return "未启用";
            return "大师护甲表=" + PvpArenaMod.InjectedStockTableCount +
                   " | FFA=" + (PvpArenaMod.FfaEnabled ? "开" : "关") +
                   " | 状态=" + PvpArenaMod.ArenaLastStatus;
        }

        public static void DrawHubContent(float contentWidth)
        {
            if (!PvpArenaMod.IsModEnabled)
            {
                UnityEngine.GUILayout.Label("NRFWPvpArena 未启用（请检查版本门控日志）。");
                return;
            }
            PvpArenaMod.DrawHubContentInternal(contentWidth, isEmbedded: true);
        }

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (!PvpArenaMod.IsModEnabled || string.IsNullOrEmpty(actionId)) return false;
            switch (actionId.Trim().ToLowerInvariant())
            {
                case "summon_arena_master":
                    PvpArenaMod.RequestSummonArenaMasterNpc();
                    return true;
                case "despawn_arena_master":
                    PvpArenaMod.RequestDespawnArenaMasterNpc();
                    return true;
                case "restock_vendors":
                    PvpArenaMod.RequestVendorRestock();
                    return true;
                default:
                    return false;
            }
        }
    }
}
