using System;

namespace CrucibleUnlock
{
    public sealed class KeepersCoordinatorParameters
    {
        public long KeeperSwordShield1PureId { get; set; }
        public long KeeperSwordShield2PureId { get; set; }
        public long KeeperGreatSwordPureId { get; set; }
        public long ArenaCenterXRaw { get; set; }
        public long ArenaCenterYRaw { get; set; }
        public long ArenaCenterZRaw { get; set; }
        public long ArenaRadiusRaw { get; set; }
        public long KeepersBlinkGuid { get; set; }
        public long GreatSwordDashGuid { get; set; }
        public long SwordShieldDashGuid { get; set; }
        public long DashCooldownMinRaw { get; set; }
        public long DashCooldownMaxRaw { get; set; }
        public long DashDistFromTargetRaw { get; set; }
        public long SwordShieldGrabGuid { get; set; }
        public long SwordShieldGrabOffsetZRaw { get; set; }
        public long GreatSwordGrabReleaseMinRaw { get; set; }
        public long GreatSwordGrabReleaseMaxRaw { get; set; }
    }

    public sealed class BountyEliteSpec
    {
        public string Key { get; }
        public string DisplayLabel { get; }
        public long NpcGuid { get; }
        public long EntityDataGuid { get; }
        public long ControllerGuid { get; }
        public long ViewDataGuid { get; }
        public long SignatureVfxGuid { get; }
        public long SignatureProjectileGuid { get; }
        public long LootSourceGuid { get; }
        public int EnemyType { get; }
        public int CharacterType { get; }

        public BountyEliteSpec(
            string key,
            string displayLabel,
            long npcGuid,
            long entityDataGuid,
            long controllerGuid,
            long viewDataGuid,
            long signatureVfxGuid,
            long signatureProjectileGuid,
            long lootSourceGuid,
            int enemyType,
            int characterType)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            DisplayLabel = displayLabel ?? throw new ArgumentNullException(nameof(displayLabel));
            NpcGuid = npcGuid;
            EntityDataGuid = entityDataGuid;
            ControllerGuid = controllerGuid;
            ViewDataGuid = viewDataGuid;
            SignatureVfxGuid = signatureVfxGuid;
            SignatureProjectileGuid = signatureProjectileGuid;
            LootSourceGuid = lootSourceGuid;
            EnemyType = enemyType;
            CharacterType = characterType;
        }
    }

    // Pure policy, verified QDB asset table, and parameter validator for the Keepers
    // 3-Boss AI Coordinator (BossBattleType=110, AiCoordinatorSystem::UpdateKeepers)
    // and the two unplaced bounty elite presets (Reaper Hammer & The Red Knife).
    public static class KeepersCoordinatorPolicy
    {
        public const int BossBattleTypeKeepers = 110;
        // Private high-bit (0b11) GUID; distinct from Third (-...904) and Fourth (-...903).
        public const long PrivateCoordinatorGuid = -611686018427287900L;
        public const string CoordinatorPath = "crucible-expansion/keepers/coordinator";

        // Verified QDB assets for Keepers 3-Boss coordination
        public const long KeepersBlinkLeftGuid = 3343704259559081122L;      // keeperBlinkDodgeLeftData
        public const long KeepersBlinkRightGuid = 2303651043286609196L;     // keeperBlinkDodgeRightData
        public const long GreatSwordDashGuid = 2661299930784519690L;        // enemyKeeperGreatSwordDualDashData
        public const long SwordShieldDashGuid = 2239564534238500356L;       // enemySwordKeeperDualDashData
        public const long SwordShieldGrabGuid = 2830999542154224409L;       // keeperSwordShieldGrabPairedActionData
        public const long GreatSwordGrabGuid = 1484833376915808628L;        // keeperGreatSwordGrabPairedActionData

        // Verified Keepers boss views & weapons
        public const long BossGreatSwordViewGuid = 106323795813796503L;     // keeperBossGreatSwordViewData
        public const long BossSwordShieldViewGuid = 245547919822075436L;    // keeperBossViewData
        public const long GreatSwordBossViewGuid = 383052750050437675L;     // keeperGreatSwordBossViewData
        public const long GreatSwordWeaponGuid = 4494428972466418711L;      // enemyKeeperGreatSwordData
        public const long SwordShieldWeaponGuid = 717510086814971040L;      // keeperSwordShieldData
        public const long BladedShieldGuid = 537577379193314381L;           // enemyKeeperBladedShieldData

        // Default synthetic placeholder PureIds for standalone coordinator registration;
        // callers binding a live 3-Keeper encounter override these with the spawned instances' PureIds.
        public const long DefaultSwordShield1PureId = -900050001L;
        public const long DefaultSwordShield2PureId = -900050002L;
        public const long DefaultGreatSwordPureId = -900050003L;

        // Verified fixed-point defaults (FP raw = value * 65536)
        public const long DefaultArenaRadiusRaw = 18L * 65536L;             // 18.0m
        public const long DefaultDashCooldownMinRaw = 8L * 65536L;          // 8.0s
        public const long DefaultDashCooldownMaxRaw = 14L * 65536L;         // 14.0s
        public const long DefaultDashDistFromTargetRaw = 6L * 65536L;       // 6.0m
        public const long DefaultSwordShieldGrabOffsetZRaw = 2L * 65536L;   // 2.0m
        public const long DefaultGrabReleaseMinRaw = 45875L;                // ~0.70s
        public const long DefaultGrabReleaseMaxRaw = 131072L;               // 2.00s

        public static readonly long[] RequiredKeepersAssetGuids =
        {
            KeepersBlinkLeftGuid,
            KeepersBlinkRightGuid,
            GreatSwordDashGuid,
            SwordShieldDashGuid,
            SwordShieldGrabGuid,
            GreatSwordGrabGuid,
            BossGreatSwordViewGuid,
            BossSwordShieldViewGuid,
            GreatSwordBossViewGuid,
            GreatSwordWeaponGuid,
            SwordShieldWeaponGuid,
            BladedShieldGuid,
        };

        public static readonly BountyEliteSpec[] BountyElites =
        {
            new BountyEliteSpec(
                "bounty_reaper_hammer",
                "冥使",
                3417361860364166744L, // npcBountyReaperHammer
                3471286581261683247L, // humanoidBounty2HandedData
                308458699083970017L,  // bountyGrimReaperHammerAiControllerData
                489828314076955347L,  // bountyGrimReaperHammerViewData
                2280335921958454895L, // bountyGrimReaperGhostSpikesViewData
                3083362925826269557L, // magic throw projectile
                4256231516590584610L, // lootSourceReaperBounty
                2,
                64),
            new BountyEliteSpec(
                "bounty_the_red_knife",
                "血红",
                3289768531971344072L, // npcBountyTheRedKnife
                1329867128922229021L, // humanoidBountyData
                2879697663566292994L, // bountyRedDaggerKnifeAiControllerData
                3282272832855152235L, // bountyRedDaggerKnifeViewAData
                4083216405717982547L, // redDaggerExplosiveTrapViewData
                0L,
                2688837892963640724L, // lootSourceTheRedBounty
                2,
                60),
        };

        public static bool IsPrivateGuid(long guid) => ((ulong)guid >> 62) == 3UL;

        public static KeepersCoordinatorParameters CreateDefaultParameters(
            long swordShield1PureId = DefaultSwordShield1PureId,
            long swordShield2PureId = DefaultSwordShield2PureId,
            long greatSwordPureId = DefaultGreatSwordPureId,
            long arenaCenterXRaw = 0L,
            long arenaCenterYRaw = 0L,
            long arenaCenterZRaw = 0L)
        {
            return new KeepersCoordinatorParameters
            {
                KeeperSwordShield1PureId = swordShield1PureId,
                KeeperSwordShield2PureId = swordShield2PureId,
                KeeperGreatSwordPureId = greatSwordPureId,
                ArenaCenterXRaw = arenaCenterXRaw,
                ArenaCenterYRaw = arenaCenterYRaw,
                ArenaCenterZRaw = arenaCenterZRaw,
                ArenaRadiusRaw = DefaultArenaRadiusRaw,
                KeepersBlinkGuid = KeepersBlinkLeftGuid,
                GreatSwordDashGuid = GreatSwordDashGuid,
                SwordShieldDashGuid = SwordShieldDashGuid,
                DashCooldownMinRaw = DefaultDashCooldownMinRaw,
                DashCooldownMaxRaw = DefaultDashCooldownMaxRaw,
                DashDistFromTargetRaw = DefaultDashDistFromTargetRaw,
                SwordShieldGrabGuid = SwordShieldGrabGuid,
                SwordShieldGrabOffsetZRaw = DefaultSwordShieldGrabOffsetZRaw,
                GreatSwordGrabReleaseMinRaw = DefaultGrabReleaseMinRaw,
                GreatSwordGrabReleaseMaxRaw = DefaultGrabReleaseMaxRaw,
            };
        }

        // Validates all fields consumed by AiCoordinatorSystem::UpdateKeepers and
        // <UpdateKeepers>g__SortAgentArray|23_11 (which throws if any of the 3 agents fail to match).
        public static bool ValidateParameters(KeepersCoordinatorParameters p, out string error)
        {
            if (p == null) { error = "parameters null"; return false; }
            if (p.KeeperSwordShield1PureId == 0L || p.KeeperSwordShield2PureId == 0L || p.KeeperGreatSwordPureId == 0L)
            { error = "all three Keeper PureIds must be non-zero"; return false; }
            if (p.KeeperSwordShield1PureId == p.KeeperSwordShield2PureId ||
                p.KeeperSwordShield1PureId == p.KeeperGreatSwordPureId ||
                p.KeeperSwordShield2PureId == p.KeeperGreatSwordPureId)
            { error = "all three Keeper PureIds must be distinct"; return false; }
            if (p.ArenaRadiusRaw <= 0L) { error = "ArenaRadius must be positive"; return false; }
            if (p.KeepersBlinkGuid <= 0L) { error = "KeepersBlink asset GUID must be positive"; return false; }
            if (p.GreatSwordDashGuid <= 0L) { error = "GreatSwordDash asset GUID must be positive"; return false; }
            if (p.SwordShieldDashGuid <= 0L) { error = "SwordShieldDash asset GUID must be positive"; return false; }
            if (p.SwordShieldGrabGuid <= 0L) { error = "SwordShieldGrab asset GUID must be positive"; return false; }
            if (p.DashCooldownMinRaw <= 0L || p.DashCooldownMaxRaw < p.DashCooldownMinRaw)
            { error = "DashCooldown range invalid"; return false; }
            if (p.DashDistFromTargetRaw <= 0L) { error = "DashDistFromTarget must be positive"; return false; }
            if (p.SwordShieldGrabOffsetZRaw <= 0L) { error = "SwordShieldGrabOffsetZ must be positive"; return false; }
            if (p.GreatSwordGrabReleaseMinRaw < 0L || p.GreatSwordGrabReleaseMaxRaw <= p.GreatSwordGrabReleaseMinRaw)
            { error = "GreatSwordGrabReleaseWindow invalid"; return false; }
            error = null;
            return true;
        }

        public static bool ValidateBountyElite(BountyEliteSpec spec, out string error)
        {
            if (spec == null) { error = "spec null"; return false; }
            if (string.IsNullOrWhiteSpace(spec.Key)) { error = "key empty"; return false; }
            if (spec.NpcGuid <= 0L || spec.EntityDataGuid <= 0L || spec.ControllerGuid <= 0L ||
                spec.ViewDataGuid <= 0L || spec.SignatureVfxGuid <= 0L || spec.LootSourceGuid <= 0L)
            { error = "missing required asset GUID"; return false; }
            if (spec.EnemyType != 2) { error = "expected Elite EnemyType=2"; return false; }
            if (spec.CharacterType <= 0) { error = "invalid CharacterType"; return false; }
            error = null;
            return true;
        }

        public const long ThirdTrialOriginalPlaylistGuid = 5973112006018325L;
        public const long ThirdTrialPrivatePlaylistGuid = -611686018427287904L;

        // Guard: never alter Third Trial's 7-room dual-enemy balance.
        public static bool ShouldAllowCoordinatorBinding(bool enableKeepersCoordinator, long sourcePlaylistGuid) =>
            enableKeepersCoordinator &&
            sourcePlaylistGuid != ThirdTrialPrivatePlaylistGuid &&
            sourcePlaylistGuid != ThirdTrialOriginalPlaylistGuid &&
            (sourcePlaylistGuid == FifthTrialPolicy.FifthPlaylistGuid || sourcePlaylistGuid == 0L);

        public static bool ShouldAllowBountyEliteInjection(bool enableBountyElitesExpansion, long sourcePlaylistGuid) =>
            enableBountyElitesExpansion &&
            sourcePlaylistGuid == FifthTrialPolicy.FifthPlaylistGuid;
    }
}
