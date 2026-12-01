namespace CrucibleUnlock
{
    public sealed class CrucibleExpansionConfig
    {
        public bool EnableArenaF1 { get; set; } = true;
        public bool EnableHiddenBoons { get; set; } = true;
        public bool EnableSkipFloorBoons { get; set; } = true;
        public bool EnableFifthTrial { get; set; } = true;
        public bool EnableKeepersCoordinator { get; set; } = false;
        public bool EnableBountyElitesExpansion { get; set; } = false;

        public CrucibleExpansionConfig Clone() => new CrucibleExpansionConfig
        {
            EnableArenaF1 = EnableArenaF1,
            EnableHiddenBoons = EnableHiddenBoons,
            EnableSkipFloorBoons = EnableSkipFloorBoons,
            EnableFifthTrial = EnableFifthTrial,
            EnableKeepersCoordinator = EnableKeepersCoordinator,
            EnableBountyElitesExpansion = EnableBountyElitesExpansion,
        };
    }
}
