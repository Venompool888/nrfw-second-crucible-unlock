using System;

namespace BountiesWillem
{
    // Locked reflection bridge discovered by ExcavationHub (zero compile-time dependency).
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "combat_trials";
        public static string TabId => "bounties_willem";
        public static string TabTitle => "悬赏·舒适度·Willem";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 20;

        public static string GetStatusSummary()
        {
            if (!BountiesWillemMod.IsEnabled)
                return "已禁用 (版本守卫或 Hook 安装失败)";
            var hunt = BountyHuntRuntime.CurrentSnapshot;
            var comfort = HousingComfortRuntime.CurrentSnapshot;
            string huntText = !string.IsNullOrEmpty(hunt.ActiveHuntName)
                ? hunt.ActiveHuntName + " " + hunt.DefeatedCount + "/" + hunt.TotalTargets
                : "待命(6悬赏)";
            string comfortText = comfort.NativeComfortAvailable
                ? "舒适度 " + comfort.FinalComfortScore + " (" + comfort.CurrentGradeName + ")"
                : "不在屋内";
            return huntText + " | " + comfortText;
        }

        public static bool TryExecuteAction(string actionId, string arg) =>
            BountiesWillemMod.TryExecuteHubAction(actionId, arg);

        public static void DrawHubContent(float contentWidth) =>
            BountiesWillemMod.DrawHubContentInternal(contentWidth);
    }
}
