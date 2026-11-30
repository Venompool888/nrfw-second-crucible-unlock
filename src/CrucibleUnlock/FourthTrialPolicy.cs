namespace CrucibleUnlock
{
    public static class FourthTrialPolicy
    {
        public const long FourthStepGuid = 3608783914008302703L;
        public const long OriginalPlaylistGuid = 1947223579627560150L;
        public const long PrivatePlaylistGuid = -611686018427287903L;
        public const long TemplatePlaylistGuid = 1509816363606571268L;
        public const long BossFloorGuid = 402881206395237272L;
        public const long ExecutionerNuggetGuid = 494262534656620643L;
        public const long SpawnPointGuid = 971106865823820898L;
        public const int ExpectedTemplateEntries = 8;
        public const int ExpectedEntries = 2;
        public const string Path = "fourth-trial/broken-vow/playlist";
        public const string BowlName = "fourthStatueBowlInteraction";

        public static bool IsPrivateGuid(long guid) => ((ulong)guid >> 62) == 3UL;

        public static bool IsBossRushPlaylist(long playlistGuid) =>
            playlistGuid == TrialRepairPolicy.PlaylistGuid || playlistGuid == PrivatePlaylistGuid;
    }
}
