namespace CrucibleUnlock
{
    public sealed class DualGroupChallengeConfig
    {
        public bool Enabled { get; set; } = false;
        public bool RequireSoloPasses { get; set; } = true;
        public bool EnableHotkeys { get; set; } = true;
        public string StartupCommand { get; set; } = "";
        public float SpawnForwardDistanceMeters { get; set; } = 5.0f;
        public float PairSpacingMeters { get; set; } = 2.5f;

        public DualGroupChallengeConfig Clone() => new DualGroupChallengeConfig
        {
            Enabled = Enabled,
            RequireSoloPasses = RequireSoloPasses,
            EnableHotkeys = EnableHotkeys,
            StartupCommand = StartupCommand ?? "",
            SpawnForwardDistanceMeters = SpawnForwardDistanceMeters,
            PairSpacingMeters = PairSpacingMeters,
        };
    }
}
