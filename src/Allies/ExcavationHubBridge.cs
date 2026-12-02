using System;

namespace Allies
{
    // Locked reflection bridge discovered by ExcavationHub (zero compile-time dependency).
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "classes_allies";
        public static string TabId => "allies";
        public static string TabTitle => "佣兵与宠物狗";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 20;

        public static string GetStatusSummary()
        {
            if (!AlliesMod.IsEnabled)
                return "已禁用 (版本守卫或 Hook 安装失败)";
            var snap = AlliesMod.CurrentSnapshot;
            return "佣兵: " + snap.ActiveAllies + "/" + snap.MaxAllies
                + " | 宠物: " + snap.ActivePets
                + " | 互殴: " + (snap.EnemyBrawlEnabled ? "开(" + snap.ConvertedEnemyCount + ")" : "关");
        }

        public static bool TryExecuteAction(string actionId, string arg) =>
            AlliesMod.TryExecuteHubAction(actionId, arg);

        public static void DrawHubContent(float contentWidth) =>
            AlliesMod.DrawHubContentInternal(contentWidth);
    }
}
