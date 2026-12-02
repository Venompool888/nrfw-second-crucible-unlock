namespace Classes
{
    public static class ExcavationHubBridge
    {
        private static bool _hubControlled;
        public static bool HubControlled
        {
            get => _hubControlled;
            set { if (value && !_hubControlled) ClassesMod.ClosePanel(); _hubControlled = value; }
        }
        public static string Category => "classes_allies";
        public static string TabId => "classes";
        public static string TabTitle => "职业与特质";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 10;

        public static string GetStatusSummary() => ClassesMod.GetHubStatusSummary();

        public static void DrawHubContent(float contentWidth) =>
            ClassesMod.DrawHubContentInternal(contentWidth);
    }
}
