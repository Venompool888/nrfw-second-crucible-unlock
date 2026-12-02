namespace CrucibleUnlock
{
    public static class EchoCapPolicy
    {
        public const int NativeDefault = 16;
        public const int SecondTrialLimit = 2000;

        public static bool InRaisedScope(bool active, long playlist) => active && FourthTrialPolicy.IsBossRushPlaylist(playlist);

        public static bool ShouldRaise(bool active, long playlist, int current) =>
            InRaisedScope(active, playlist) && current == NativeDefault;

        public static bool ShouldRestore(int current) => current == SecondTrialLimit;
    }
}
