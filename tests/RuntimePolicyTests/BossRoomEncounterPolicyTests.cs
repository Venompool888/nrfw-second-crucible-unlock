using System;
using CrucibleUnlock;

internal static class BossRoomEncounterPolicyTests
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL (BossRoomEncounterPolicy): " + name);
        _checks++;
    }

    internal static void Run()
    {
        var spec = FourthKeepersPolicy.KeepersBossRoomSpec;
        Check(BossRoomEncounterPolicy.ValidateSpec(spec, out string err) && err == null,
            "KeepersBossRoomSpec passes validation");

        // Native MainBossCountMax == 4 invariant: 1..4 allowed, 0 or 5 rejected.
        Check(!BossRoomEncounterPolicy.ValidateSpec(new BossRoomEncounterSpec
        {
            Id = "zero",
            SourcePlaylistGuid = spec.SourcePlaylistGuid,
            DonorSpawnerNpcGuid = spec.DonorSpawnerNpcGuid,
            DonorZoneGuid = spec.DonorZoneGuid,
            Members = Array.Empty<BossRoomMemberPlacement>()
        }, out _), "0 members rejected");

        var fiveMembers = new BossRoomMemberPlacement[5];
        for (int i = 0; i < 5; ++i)
            fiveMembers[i] = new BossRoomMemberPlacement { ProfileKey = FourthKeepersPolicy.SwordShieldProfileKey };
        Check(!BossRoomEncounterPolicy.ValidateSpec(new BossRoomEncounterSpec
        {
            Id = "five",
            SourcePlaylistGuid = spec.SourcePlaylistGuid,
            DonorSpawnerNpcGuid = spec.DonorSpawnerNpcGuid,
            DonorZoneGuid = spec.DonorZoneGuid,
            Members = fiveMembers
        }, out _), "5 members rejected due to native MainBossCountMax == 4 stackalloc limit");

        // Counterexample for t089.12 failure: BossEnemySpawnerOverride.OnUpdateEntityInstance tick
        // must replace when Spawned <= 0 (alreadySpawned=false) and conditions pass on donor Darak spawner.
        Check(BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            routeActive: true,
            sourcePlaylist: FourthTrialPolicy.PrivatePlaylistGuid,
            spawnerNpcGuid: FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            alreadySpawned: false,
            behaviourType: 0,
            triggered: false,
            wasTriggered: false,
            conditionsPassed: true,
            spec: spec),
            "BossEnemySpawnerOverride replaces on unspawned donor spawner");

        // Idempotency once Spawned == 1: do not respawn over live replacement group.
        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            routeActive: true,
            sourcePlaylist: FourthTrialPolicy.PrivatePlaylistGuid,
            spawnerNpcGuid: FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            alreadySpawned: true,
            behaviourType: 0,
            triggered: false,
            wasTriggered: false,
            conditionsPassed: true,
            spec: spec),
            "alreadySpawned passes through without respawn");

        // Atrium / non-donor spawner (instanceGuid=158462410 in logs) must never match.
        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            routeActive: true,
            sourcePlaylist: FourthTrialPolicy.PrivatePlaylistGuid,
            spawnerNpcGuid: 158462410L,
            alreadySpawned: false,
            behaviourType: 0,
            triggered: false,
            wasTriggered: false,
            conditionsPassed: true,
            spec: spec),
            "unrelated Atrium/other spawner never replaced");

        // Native BehaviourType == 1 requires rising edge (!WasTriggered && Triggered).
        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            routeActive: true,
            sourcePlaylist: FourthTrialPolicy.PrivatePlaylistGuid,
            spawnerNpcGuid: FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            alreadySpawned: false,
            behaviourType: BossRoomEncounterPolicy.BossSpawnerTriggeredBehaviourType,
            triggered: false,
            wasTriggered: false,
            conditionsPassed: true,
            spec: spec),
            "triggered spawner waits when Triggered == false");

        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            routeActive: true,
            sourcePlaylist: FourthTrialPolicy.PrivatePlaylistGuid,
            spawnerNpcGuid: FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            alreadySpawned: false,
            behaviourType: BossRoomEncounterPolicy.BossSpawnerTriggeredBehaviourType,
            triggered: true,
            wasTriggered: true,
            conditionsPassed: true,
            spec: spec),
            "triggered spawner ignores held trigger after WasTriggered == true");

        Check(BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            routeActive: true,
            sourcePlaylist: FourthTrialPolicy.PrivatePlaylistGuid,
            spawnerNpcGuid: FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            alreadySpawned: false,
            behaviourType: BossRoomEncounterPolicy.BossSpawnerTriggeredBehaviourType,
            triggered: true,
            wasTriggered: false,
            conditionsPassed: true,
            spec: spec),
            "triggered spawner fires on rising edge (!WasTriggered && Triggered)");

        // ConditionCollection gate check.
        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            routeActive: true,
            sourcePlaylist: FourthTrialPolicy.PrivatePlaylistGuid,
            spawnerNpcGuid: FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            alreadySpawned: false,
            behaviourType: 0,
            triggered: false,
            wasTriggered: false,
            conditionsPassed: false,
            spec: spec),
            "unmet ConditionCollection defers replacement");

        // Fallback NpcSpawnerData.TrySpawnEntityForSpawner path check.
        Check(BossRoomEncounterPolicy.ShouldReplaceStaticTrySpawn(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomSpawnerNpcGuid, false, spec),
            "static TrySpawn replaces when unspawned");
        Check(!BossRoomEncounterPolicy.ShouldReplaceStaticTrySpawn(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomSpawnerNpcGuid, true, spec),
            "static TrySpawn passes when alreadySpawned");

        // Secondary trap: native SetAvailableForFightStateOnAllEnemies wakes ONLY MainNpc.
        // Multi-member specs with WakeAllOnPending must wake MinionsList on Pending; CoordinatorManaged delegates to coordinator.
        var multiWakeSpec = new BossRoomEncounterSpec
        {
            Id = "duo-wake-test",
            SourcePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid,
            DonorSpawnerNpcGuid = FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            DonorZoneGuid = FourthKeepersPolicy.BossRoomZoneGuid,
            WakeMode = BossRoomWakeMode.WakeAllOnPending,
            HudMode = BossRoomHudMode.Native,
            Members = new[]
            {
                new BossRoomMemberPlacement { ProfileKey = FourthKeepersPolicy.SwordShieldProfileKey },
                new BossRoomMemberPlacement { ProfileKey = FourthKeepersPolicy.GreatSwordProfileKey }
            }
        };
        Check(BossRoomEncounterPolicy.ShouldWakeMinionsOnPending(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomZoneGuid, multiWakeSpec),
            "WakeAllOnPending wakes MinionsList for multi-boss encounters without coordinator");
        Check(!BossRoomEncounterPolicy.ShouldWakeMinionsOnPending(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomZoneGuid, spec),
            "CoordinatorManaged leaves phase-1 pair asleep until coordinator handles them");

        // Counterexample for t089.12 silent fallback: entering Pending without replacement must log loudly.
        Check(BossRoomEncounterPolicy.ShouldReportUnreplacedBossOnPending(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomZoneGuid,
            BossRoomEncounterPolicy.BossBattleStatePending, hasReplacementSpawner: false, spec: spec),
            "unreplaced boss room at Pending triggers diagnostic mismatch alert");
        Check(!BossRoomEncounterPolicy.ShouldReportUnreplacedBossOnPending(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomZoneGuid,
            BossRoomEncounterPolicy.BossBattleStatePending, hasReplacementSpawner: true, spec: spec),
            "replaced boss room at Pending does not trigger mismatch alert");

        var suppressHudSpec = new BossRoomEncounterSpec
        {
            Id = "suppress-hud-test",
            SourcePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid,
            DonorSpawnerNpcGuid = FourthKeepersPolicy.BossRoomSpawnerNpcGuid,
            DonorZoneGuid = FourthKeepersPolicy.BossRoomZoneGuid,
            WakeMode = BossRoomWakeMode.CoordinatorManaged,
            HudMode = BossRoomHudMode.SuppressToNoBoss,
            Members = spec.Members
        };
        Check(spec.HudMode == BossRoomHudMode.KeepersDynamicMultiBar,
            "Keepers uses KeepersDynamicMultiBar HUD mode");
        Check(!BossRoomEncounterPolicy.ShouldSuppressBossHud(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomZoneGuid, spec),
            "KeepersDynamicMultiBar does not suppress HUD to NoBoss");
        Check(BossRoomEncounterPolicy.ShouldSuppressBossHud(
            true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomZoneGuid, suppressHudSpec),
            "SuppressToNoBoss suppresses donor single-boss HUD");
        Check(!BossRoomEncounterPolicy.ShouldSuppressBossHud(
            true, FourthTrialPolicy.PrivatePlaylistGuid, 999999, suppressHudSpec),
            "wrong zone does not suppress HUD");

        // Two-stage ground snap selector (covers sloped BossC floors above desired.Y).
        Check(BossRoomEncounterPolicy.SelectGroundSnapStage(
            highProbeYRaw: 57L << 16, highSnappedYRaw: (55L << 16) + 32768L,
            lowProbeYRaw: 55L << 16, lowSnappedYRaw: 55L << 16) == 1,
            "two-stage ground snap picks high probe hit when floor rises above desired.Y");
        Check(BossRoomEncounterPolicy.SelectGroundSnapStage(
            highProbeYRaw: 57L << 16, highSnappedYRaw: 57L << 16,
            lowProbeYRaw: 55L << 16, lowSnappedYRaw: 54L << 16) == 2,
            "two-stage ground snap falls back to low probe when floor drops more than 2m below high probe");
        Check(BossRoomEncounterPolicy.SelectGroundSnapStage(
            highProbeYRaw: 57L << 16, highSnappedYRaw: 57L << 16,
            lowProbeYRaw: 55L << 16, lowSnappedYRaw: 55L << 16) == 0,
            "two-stage ground snap returns 0 fallback when both probes miss");

        Console.WriteLine("PASS: " + _checks + " boss-room encounter policy checks.");
    }
}
