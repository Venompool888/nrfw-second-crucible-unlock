namespace CrucibleUnlock
{
    public sealed class DualGroupChallengeConfig
    {
        public bool Enabled { get; set; } = false;
        public bool RequireSoloPasses { get; set; } = true;
        public float SpawnForwardDistanceMeters { get; set; } = 5.0f;
        public float PairSpacingMeters { get; set; } = 2.5f;

        public DualGroupChallengeConfig Clone() => new DualGroupChallengeConfig
        {
            Enabled = Enabled,
            RequireSoloPasses = RequireSoloPasses,
            SpawnForwardDistanceMeters = SpawnForwardDistanceMeters,
            PairSpacingMeters = PairSpacingMeters,
        };
    }
}
