using System;
using CrucibleUnlock;

internal static class KeepersBossConfigPolicyTests
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL (KeepersBossConfigPolicy): " + name);
        _checks++;
    }

    internal static void Run()
    {
        // Scoped Keepers boss spawner identification (rejects Third Trial and Broken Vow).
        Check(KeepersBossConfigPolicy.MatchesKeepersBossSpawner(
            true, true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomSpawnerNpcGuid),
            "matches private Fourth Trial playlist + Keepers BossC donor spawner");
        Check(!KeepersBossConfigPolicy.MatchesKeepersBossSpawner(
            true, true, TrialRepairPolicy.PlaylistGuid, FourthKeepersPolicy.BossRoomSpawnerNpcGuid),
            "rejects Third Trial playlist so shared Keepers remain regular mobs");
        Check(!KeepersBossConfigPolicy.MatchesKeepersBossSpawner(
            true, true, FourthTrialPolicy.PrivatePlaylistGuid, BrokenVowBossPolicy.InstanceGuid),
            "rejects Broken Vow spawner on Floor 2");
        Check(!KeepersBossConfigPolicy.MatchesKeepersBossSpawner(
            false, true, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomSpawnerNpcGuid),
            "rejects when keepers route inactive");
        Check(!KeepersBossConfigPolicy.MatchesKeepersBossSpawner(
            true, false, FourthTrialPolicy.PrivatePlaylistGuid, FourthKeepersPolicy.BossRoomSpawnerNpcGuid),
            "rejects outside active crucible run");

        // Boss-tier stat scaling (~9,528 total HP across ss1 + ss2 + gs).
        long ssScaledHp = KeepersBossConfigPolicy.ScaleStatRaw(false, KeepersBossConfigPolicy.StatMaxHealth, 41713550L);
        long gsScaledHp = KeepersBossConfigPolicy.ScaleStatRaw(true, KeepersBossConfigPolicy.StatMaxHealth, 62259200L);
        Check(ssScaledHp == 187710975L, "sword-shield HP scales x4.5 (~2,864 HP)");
        Check(gsScaledHp == 249036800L, "greatsword HP scales x4.0 (3,800 HP)");
        long councilTotalHp = (ssScaledHp * 2 + gsScaledHp) / 65536L;
        Check(councilTotalHp >= 9000 && councilTotalHp <= 10000, "council total HP matches Floor 1 Crucible Boss tier (~9,528)");

        Check(KeepersBossConfigPolicy.ScaleStatRaw(false, KeepersBossConfigPolicy.StatDamage, 400000L) == 420000L,
            "damage scales +5% (below Floor 2 Broken Vow +15%)");
        Check(KeepersBossConfigPolicy.ScaleStatRaw(true, KeepersBossConfigPolicy.StatBuildupThresholdCoefficient, 65536L) == 131072L,
            "status buildup threshold scales x2");
        Check(KeepersBossConfigPolicy.ScaleStatRaw(false, KeepersBossConfigPolicy.StatPoiseDefense, 65536L) == 98304L,
            "poise defense gets +0.5 bonus");
        Check(KeepersBossConfigPolicy.ScaleStatRaw(true, KeepersBossConfigPolicy.StatPoiseDamage, 65536L) == 98304L,
            "poise damage gets +0.5 bonus");
        Check(KeepersBossConfigPolicy.ScaleStatRaw(true, 999, 12345L) == 12345L,
            "unrelated StatType remains unchanged");

        // Boss trace defer logic: single payout on last surviving member.
        Check(!KeepersBossConfigPolicy.ShouldDropCouncilBossTraces(true, true),
            "defers Boss traces while another council member is alive");
        Check(KeepersBossConfigPolicy.ShouldDropCouncilBossTraces(true, false),
            "drops Boss traces on final surviving council member");
        Check(KeepersBossConfigPolicy.ShouldDropCouncilBossTraces(false, true),
            "non-Keepers boss never deferred");

        // Phase-1 / Phase-2 live HUD & drop filter across MainNpc despawn.
        ulong[] p1 = KeepersBossConfigPolicy.FilterActiveBossRaws(
            new[] { 101UL, 102UL, 103UL },
            new[] { true, true, true },
            new[] { false, true, true });
        Check(p1.Length == 1 && p1[0] == 101UL, "Phase 1 shows only ss1 while pair stands by");

        ulong[] p1ToP2Transition = KeepersBossConfigPolicy.FilterActiveBossRaws(
            new[] { 101UL, 102UL, 103UL },
            new[] { false, true, true },
            new[] { false, true, true });
        Check(p1ToP2Transition.Length == 2 && p1ToP2Transition[0] == 102UL && p1ToP2Transition[1] == 103UL,
            "Phase 1->2 transition frame avoids 1-frame empty HUD while standby pair wakes");

        ulong[] p2Immediate = KeepersBossConfigPolicy.FilterActiveBossRaws(
            new[] { 101UL, 102UL, 103UL },
            new[] { false, true, true },
            new[] { false, false, false });
        Check(p2Immediate.Length == 2 && p2Immediate[0] == 102UL && p2Immediate[1] == 103UL,
            "Phase 2 immediate shows ss2 + gs while ss1 corpse still exists");

        ulong[] p2DespawnedMain = KeepersBossConfigPolicy.FilterActiveBossRaws(
            new[] { 102UL, 103UL },
            new[] { true, true },
            new[] { false, false });
        Check(p2DespawnedMain.Length == 2 && p2DespawnedMain[0] == 102UL && p2DespawnedMain[1] == 103UL,
            "Phase 2 continues showing ss2 + gs after ss1 MainNpc despawns and nulls");

        ulong[] p2OneLeft = KeepersBossConfigPolicy.FilterActiveBossRaws(
            new[] { 103UL },
            new[] { true },
            new[] { false });
        Check(p2OneLeft.Length == 1 && p2OneLeft[0] == 103UL,
            "Phase 2 shows remaining gs after ss2 also despawns");

        Check(KeepersBossConfigPolicy.HasOtherLivingMember(102UL, new[] { 102UL, 103UL }, new[] { false, true }),
            "HasOtherLivingMember remains true for ss2 when MainNpc ss1 already despawned and gs lives");
        Check(!KeepersBossConfigPolicy.HasOtherLivingMember(103UL, new[] { 103UL }, new[] { false }),
            "HasOtherLivingMember returns false when final Keeper gs dies");

        // Phase-1 standby Animator freeze warmup gate.
        Check(!KeepersBossConfigPolicy.ShouldFreezeStandbyAnimator(false, true, 10),
            "never freeze active fighter");
        Check(!KeepersBossConfigPolicy.ShouldFreezeStandbyAnimator(true, false, 10),
            "never freeze before weapon is equipped");
        Check(!KeepersBossConfigPolicy.ShouldFreezeStandbyAnimator(true, true, KeepersBossConfigPolicy.StandbyPoseWarmupFrames - 1),
            "never freeze before warmup frames elapse");
        Check(KeepersBossConfigPolicy.ShouldFreezeStandbyAnimator(true, true, KeepersBossConfigPolicy.StandbyPoseWarmupFrames),
            "freeze once standing by with weapon equipped and warmup satisfied");

        // Localized Boss HUD names.
        Check(KeepersBossConfigPolicy.ResolveKeeperBossName(false, "黑口剑盾僵尸", "en-US") == "守誓者 · 执盾卫",
            "zh-CN sword-shield name resolved from Simplified label");
        Check(KeepersBossConfigPolicy.ResolveKeeperBossName(true, "大劍戰士", "en-US") == "守誓者 · 執劍衛",
            "zh-TW greatsword name resolved from Traditional characters");
        Check(KeepersBossConfigPolicy.ResolveKeeperBossName(false, "剣盾の番人", "en-US") == "誓いの守護者・盾衛",
            "ja name resolved from Kana");
        Check(KeepersBossConfigPolicy.ResolveKeeperBossName(true, "대검 수호자", "en-US") == "서약의 수호자 · 대검병",
            "ko name resolved from Hangul");
        Check(KeepersBossConfigPolicy.ResolveKeeperBossName(false, "Страж", "en-US") == "Хранитель клятвы — Щитоносец",
            "ru name resolved from Cyrillic");
        Check(KeepersBossConfigPolicy.ResolveKeeperBossName(true, "Risen Fighter", "en-US") == "Oathkeeper Greatsword",
            "en fallback resolves English name");

        var cache = new KeepersBossConfigPolicy.KeepersTargetCache();
        var frame1 = new IntPtr(0x1000);
        var game1 = new IntPtr(0x3000);
        var game2 = new IntPtr(0x4000);
        Check(!cache.TryLookupFrame(frame1, 1, out _), "unseen frame misses frame cache");
        cache.RecordFrame(frame1, 1, false);
        Check(cache.TryLookupFrame(frame1, 1, out bool inFourth) && !inFourth, "non-fourth-trial frame cached");
        cache.RecordFrame(frame1, 2, true);
        Check(cache.TryLookupFrame(frame1, 2, out inFourth) && inFourth, "fourth-trial frame cached");

        cache.RecordKeeper(game1, 500L, 101UL, false);
        cache.RecordKeeper(game1, 500L, 102UL, false);
        Check(cache.TryLookupEntity(game1, 500L, 101UL, out bool isGs, out bool fastMiss) && !isGs && !fastMiss,
            "cached shield keeper hits");
        Check(!cache.TryLookupEntity(game1, 500L, 999UL, out _, out fastMiss) && !fastMiss,
            "fewer than 3 keepers cannot fast-miss unknown entity");
        Check(!cache.NeedsPresenceCheck(game1, 500L, out _, out _, out _), "needs 3 keepers before presence check");
        cache.RecordKeeper(game1, 500L, 103UL, true);
        Check(cache.TryLookupEntity(game1, 500L, 103UL, out isGs, out fastMiss) && isGs && !fastMiss,
            "cached greatsword keeper hits");
        Check(cache.NeedsPresenceCheck(game1, 500L, out ulong e0, out ulong e1, out ulong e2) &&
            e0 == 101UL && e1 == 102UL && e2 == 103UL, "3 keepers triggers once-per-frame presence check");
        cache.MarkAllThreeVerified();
        Check(!cache.TryLookupEntity(game1, 500L, 999UL, out _, out fastMiss) && fastMiss,
            "verified 3-keeper frame fast-misses unrelated entity");
        Check(!cache.TryLookupEntity(game2, 500L, 101UL, out _, out fastMiss) && !fastMiss,
            "different game pointer invalidates keeper cache");
        cache.RecordFrame(frame1, 3, true);
        Check(!cache.TryLookupEntity(game1, 500L, 999UL, out _, out fastMiss) && !fastMiss,
            "new frame resets allThreeVerifiedThisFrame");

        Console.WriteLine($"PASS: KeepersBossConfigPolicy {_checks} checks passed.");
    }
}
