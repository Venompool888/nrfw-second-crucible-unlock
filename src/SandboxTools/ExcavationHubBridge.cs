using System;

namespace SandboxTools
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "sandbox_world";
        public static string TabId => "sandbox_tools";
        public static string TabTitle => "沙盒录片与传送";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 20;

        public static string GetStatusSummary() => SandboxToolsMod.GetHubStatusSummary();

        public static void DrawHubContent(float contentWidth) =>
            SandboxToolsMod.DrawHubContentInternal(isEmbedded: true);

        public static bool TryExecuteAction(string actionId, string arg) =>
            SandboxToolsMod.TryExecuteHubAction(actionId, arg);
    }
}
