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
        var spec = new BossRoomEncounterSpec
        {
            Id = "test-boss-room",
            PresetKey = "custom",
            SourcePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid,
            DonorSpawnerNpcGuid = FourthTrialOpeningConfigPolicy.DefaultDonorSpawnerNpcGuid,
            DonorZoneGuid = FourthTrialOpeningConfigPolicy.DefaultDonorZoneGuid,
            WakeMode = BossRoomWakeMode.WakeAllOnPending,
            HudMode = BossRoomHudMode.CustomMultiBar,
            ForceIsBoss = true,
            Members = new[]
            {
                new BossRoomMemberPlacement { ProfileKey = "keeper_sword_shield_left" },
                new BossRoomMemberPlacement { ProfileKey = "keeper_greatsword" }
            }
        };

        Check(BossRoomEncounterPolicy.ValidateSpec(spec, out string err) && err == null,
            "valid multi-member spec passes validation");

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
            fiveMembers[i] = new BossRoomMemberPlacement { NpcGuid = 100 + i };
        Check(!BossRoomEncounterPolicy.ValidateSpec(new BossRoomEncounterSpec
        {
            Id = "five",
            SourcePlaylistGuid = spec.SourcePlaylistGuid,
            DonorSpawnerNpcGuid = spec.DonorSpawnerNpcGuid,
            DonorZoneGuid = spec.DonorZoneGuid,
            Members = fiveMembers
        }, out _), "5 members rejected due to native MainBossCountMax == 4 stackalloc limit");

        Check(BossRoomEncounterPolicy.ValidateSpec(new BossRoomEncounterSpec
        {
            Id = "direct-npc-guid",
            SourcePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid,
            DonorSpawnerNpcGuid = FourthTrialOpeningConfigPolicy.DefaultDonorSpawnerNpcGuid,
            DonorZoneGuid = FourthTrialOpeningConfigPolicy.DefaultDonorZoneGuid,
            HudMode = BossRoomHudMode.CustomSingleBar,
            Members = new[] { new BossRoomMemberPlacement { NpcGuid = 123456789L } }
        }, out _), "direct NpcGuid member without ProfileKey passes validation");

        Check(BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            true, FourthTrialPolicy.PrivatePlaylistGuid, spec.DonorSpawnerNpcGuid,
            false, 0, false, false, true, spec),
            "BossEnemySpawnerOverride replaces on unspawned donor spawner");

        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            true, FourthTrialPolicy.PrivatePlaylistGuid, spec.DonorSpawnerNpcGuid,
            true, 0, false, false, true, spec),
            "alreadySpawned passes through without respawn");

        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            true, FourthTrialPolicy.PrivatePlaylistGuid, 158462410L,
            false, 0, false, false, true, spec),
            "unrelated spawner never replaced");

        Check(!BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            true, FourthTrialPolicy.PrivatePlaylistGuid, spec.DonorSpawnerNpcGuid,
            false, BossRoomEncounterPolicy.BossSpawnerTriggeredBehaviourType, true, true, true, spec),
            "triggered spawner ignores held trigger after WasTriggered");

        Check(BossRoomEncounterPolicy.ShouldSpawnOnBossOverrideTick(
            true, FourthTrialPolicy.PrivatePlaylistGuid, spec.DonorSpawnerNpcGuid,
            false, BossRoomEncounterPolicy.BossSpawnerTriggeredBehaviourType, true, false, true, spec),
            "triggered spawner fires on rising edge");

        Check(BossRoomEncounterPolicy.ShouldWakeMinionsOnPending(
            true, FourthTrialPolicy.PrivatePlaylistGuid, spec.DonorZoneGuid, spec),
            "WakeAllOnPending wakes MinionsList for multi-boss encounters");

        Check(BossRoomEncounterPolicy.SelectGroundSnapStage(57L << 16, (55L << 16) + 32768L, 55L << 16, 55L << 16) == 1,
            "two-stage ground snap picks high probe hit");
        Check(BossRoomEncounterPolicy.SelectGroundSnapStage(57L << 16, 57L << 16, 55L << 16, 54L << 16) == 2,
            "two-stage ground snap falls back to low probe");

        Check(BossRoomEncounterPolicy.ShouldKeepBossBattleAlive(
            true, FourthTrialPolicy.PrivatePlaylistGuid, spec.DonorZoneGuid, true, 1, spec),
            "keeps boss battle alive while MinionsList member lives");
        Check(!BossRoomEncounterPolicy.ShouldKeepBossBattleAlive(
            true, FourthTrialPolicy.PrivatePlaylistGuid, spec.DonorZoneGuid, true, 0, spec),
            "allows Defeated once all members are dead");

        Console.WriteLine("PASS: " + _checks + " boss-room encounter policy checks.");
    }
}
