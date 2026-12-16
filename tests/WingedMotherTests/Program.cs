using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NRFW.WingedMother;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool condition, string label)
    {
        if (condition)
        {
            _passed++;
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL: " + label);
        }
    }

    private static int Main()
    {
        TestCatalogAndGuids();
        TestEncounterStateMachine();
        TestSummonBoundaryMatrix();
        TestEggLayTracker();
        TestScreamTracker();
        TestScreamInterruptTracker();
        TestCeilingDropHeightSafety();
        TestScalingAndBoulderScatter();
        TestArenaSpawnAndStrandedParasitePolicy();
        TestAudioCatalogAndScheduler();
        TestHotkeyPolicyAndDetector();
        TestFourthTrialBridgeAndExternalScene();
        TestPropertyAndFuzzSuite();

        Console.WriteLine($"WingedMotherTests: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestCatalogAndGuids()
    {
        // 1. Private DynamicAssetDB GUID invariants (top 2 bits == 3, unique, zero collisions).
        var privateSet = new HashSet<long>();
        foreach (long g in WingedMotherCatalog.AllPrivateDynamicGuids)
        {
            Check(WingedMotherCatalog.IsPrivateDynamicGuid(g), $"private GUID has top bits == 3: 0x{g:X16}");
            Check(g < 0L, $"private GUID is negative signed int64: {g}");
            Check(privateSet.Add(g), $"private GUID is unique: 0x{g:X16}");
        }
        Check(privateSet.Count == 8, "all 8 private DynamicAssetDB GUIDs registered");
        Check(WingedMotherCatalog.IsPrivateDynamicGuid(WingedMotherCatalog.PrivateFallingProjectileDataGuid),
            "PrivateFallingProjectileDataGuid matches Winged Mother private GUID prefix");

        // Negative checks: shipped GUIDs, zero, and other plugins' dynamic GUIDs are NOT Winged Mother private GUIDs.
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(0L), "0 is not a private dynamic GUID");
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(WingedMotherCatalog.NpcSpiderBatBoss), "shipped NpcSpiderBatBoss is not private");
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(WingedMotherCatalog.DonorNpcPlaguedBoomerWorm), "shipped donor NPC is not private");

        // Non-collision and non-matching against Necromancy (T-015), Exotics (T-059), FourthTrial (T-174), and generic dynamic top-2-bit GUIDs.
        long necromancySlot14Item = unchecked((long)((0x0000543031350000UL + 14UL * 0x10UL + 1UL) | 0xC000000000000000UL));
        long exoticsPipe0 = unchecked((long)0xC000543035390001UL);
        long fourthTrialPlaylist = -611686018427287903L;
        long fourthTrialOtherNpc = -611686018427387861L;
        long genericDynamicTopBits = unchecked((long)0xC000000000000001UL);
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(necromancySlot14Item), "T-015 dynamic GUID does not match Winged Mother prefix");
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(exoticsPipe0), "T-059 dynamic GUID does not match Winged Mother prefix");
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(fourthTrialPlaylist), "T-174 playlist GUID does not match Winged Mother prefix");
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(fourthTrialOtherNpc), "T-174 NPC GUID does not match Winged Mother prefix (RecentEventsLog non-interference)");
        Check(!WingedMotherCatalog.IsPrivateDynamicGuid(genericDynamicTopBits), "generic top-2-bit dynamic GUID does not match Winged Mother prefix");
        Check(!privateSet.Contains(necromancySlot14Item), "no collision with Necromancy spider_bat rune GUID");
        Check(!privateSet.Contains(exoticsPipe0), "no collision with Exotics custom pipe GUID");
        Check(!privateSet.Contains(fourthTrialPlaylist), "no collision with FourthTrial private playlist GUID");
        Check(!privateSet.Contains(WingedMotherCatalog.NpcSpiderBatBoss), "no collision with shipped npcSpiderBatBoss");

        // Friendly spider_bat isolation check.
        Check(WingedMotherCatalog.IsHostileEncounterBossNpc(WingedMotherCatalog.PrivateBossNpcGuid), "private boss NPC recognized as hostile encounter boss");
        Check(!WingedMotherCatalog.IsHostileEncounterBossNpc(WingedMotherCatalog.NpcSpiderBatBoss), "shipped npcSpiderBatBoss (used by friendly rune) NOT matched as private encounter boss");

        // HealthComponent offsets, centralized config bounds, & HUD constants.
        Check(WingedMotherCatalog.ValidateHealthComponentOffsets(0x10, 0x40), "valid HealthComponent offsets (0x10, 0x40)");
        Check(!WingedMotherCatalog.ValidateHealthComponentOffsets(0x08, 0x40), "rejects drifted HealthAmountOffset");
        Check(!WingedMotherCatalog.ValidateHealthComponentOffsets(0x10, 0x48), "rejects drifted HealthMaxAmountOffset");
        Check(WingedMotherCatalog.WingedMotherZoneId < 0, "synthetic Boss HUD zone ID is negative");
        Check(WingedMotherCatalog.MinMaxLiveParasites == 0 && WingedMotherCatalog.MaxMaxLiveParasites == 12, "centralized MaxLiveParasites bounds 0..12");
        Check(WingedMotherCatalog.MinPerCastSpawns == 0 && WingedMotherCatalog.MaxPerCastSpawns == 6, "centralized per-cast spawn bounds 0..6");
        Check(Math.Abs(WingedMotherCatalog.ScreamApplyEffectEndSec - 2.083) < 0.0001, "ScreamApplyEffectEndSec matches 2.083s");
        Check(Math.Abs(WingedMotherAudioCatalog.IdleLoopPeriodSec - 1.600f) < 0.001f, "IdleLoopPeriodSec matches 1.600s");
        Check(Math.Abs(WingedMotherAudioCatalog.WalkLoopPeriodSec - 2.333f) < 0.001f, "WalkLoopPeriodSec matches 2.333s");
        Check(Math.Abs(WingedMotherCatalog.ScreamTunedCooldownSec - 18.0) < 0.0001, "ScreamTunedCooldownSec matches 18.0s");
        Check(Math.Abs(WingedMotherCatalog.SummonSharedMinDelaySec - 10.0) < 0.0001, "SummonSharedMinDelaySec matches 10.0s");
        Check(Math.Abs(WingedMotherCatalog.PincerGrabTunedCooldownSec - 26.0) < 0.0001, "PincerGrabTunedCooldownSec matches 26.0s");
        Check(Math.Abs(WingedMotherCatalog.PincerGrabTunedWeight - 1.30) < 0.0001, "PincerGrabTunedWeight matches 1.30");
        Check(Math.Abs(WingedMotherCatalog.Spin360TunedWeight - 1.15) < 0.0001, "Spin360TunedWeight matches 1.15");
        Check(WingedMotherCatalog.EggLaySpawnStartTimeRaw == 109227L, "EggLaySpawnStartTimeRaw matches 1.66667s (109227)");
        Check(WingedMotherCatalog.GetEggLaySpawnActionGuid(0) == WingedMotherCatalog.ParasiteSpawnAAction, "GetEggLaySpawnActionGuid(0) -> SpawnA");
        Check(WingedMotherCatalog.GetEggLaySpawnActionGuid(1) == WingedMotherCatalog.ParasiteSpawnBAction, "GetEggLaySpawnActionGuid(1) -> SpawnB");
        Check(WingedMotherCatalog.GetEggLaySpawnActionGuid(2) == WingedMotherCatalog.ParasiteSpawnCAction, "GetEggLaySpawnActionGuid(2) -> SpawnC");
        Check(WingedMotherCatalog.GetEggLaySpawnActionGuid(3) == WingedMotherCatalog.ParasiteSpawnAAction, "GetEggLaySpawnActionGuid(3) wraps to SpawnA");
        Check(WingedMotherCatalog.GetEggLaySpawnActionGuid(-1) == WingedMotherCatalog.ParasiteSpawnCAction, "GetEggLaySpawnActionGuid(-1) wraps safely to SpawnC");
        Check(WingedMotherCatalog.GetEggLaySpawnActionGuid(-3) == WingedMotherCatalog.ParasiteSpawnAAction, "GetEggLaySpawnActionGuid(-3) wraps safely to SpawnA");
        Check(WingedMotherCatalog.ResolveBossDisplayName(false) == "飞翼母虫", "localized Zh boss name");
        Check(WingedMotherCatalog.ResolveBossDisplayName(true) == "The Winged Mother", "localized En boss name");

        // Provenance tag formatting (UPPER_SNAKE_CASE).
        Check(WingedMotherCatalog.FormatProvenanceTag(FeatureProvenance.Native) == "NATIVE", "FormatProvenanceTag Native");
        Check(WingedMotherCatalog.FormatProvenanceTag(FeatureProvenance.RestoredNativeAsset) == "RESTORED_NATIVE_ASSET", "FormatProvenanceTag RestoredNativeAsset");
        Check(WingedMotherCatalog.FormatProvenanceTag(FeatureProvenance.NativeBugFix) == "NATIVE_BUG_FIX", "FormatProvenanceTag NativeBugFix");
        Check(WingedMotherCatalog.FormatProvenanceTag(FeatureProvenance.ModCompletion) == "MOD_COMPLETION", "FormatProvenanceTag ModCompletion");
        Check(WingedMotherCatalog.FormatProvenanceTag(FeatureProvenance.ModSubstitution) == "MOD_SUBSTITUTION", "FormatProvenanceTag ModSubstitution");

        // All 19 AI actions + 9 body/reaction actions + GroundMovement + private clones covered by GetMoveInfo.
        Check(WingedMotherCatalog.AllAiActionGuids.Length == 19, "exactly 19 AI action GUIDs cataloged");
        Check(WingedMotherCatalog.AllBodyReactionActionGuids.Length == 9, "exactly 9 body/reaction action GUIDs cataloged");
        int summonCount = 0;
        foreach (long g in WingedMotherCatalog.AllAiActionGuids)
        {
            var info = WingedMotherCatalog.GetMoveInfo(g);
            Check(!info.Key.StartsWith("unknown_", StringComparison.Ordinal), $"AI action known: {g} ({info.Key})");
            if (info.IsSummon) summonCount++;
        }
        Check(summonCount == 2, "exactly 2 AI actions marked IsSummon (SpawnParasites + Scream)");
        foreach (long g in WingedMotherCatalog.AllBodyReactionActionGuids)
        {
            var info = WingedMotherCatalog.GetMoveInfo(g);
            Check(!info.Key.StartsWith("unknown_", StringComparison.Ordinal) && !info.IsSummon, $"body/reaction action known: {g}");
        }

        // Shipped unfixed GUIDs stay Native when fix toggles are disabled; private cloned actions carry fixed/completed provenance.
        Check(WingedMotherCatalog.GetMoveInfo(WingedMotherCatalog.FrenzyProjectileAction).Provenance == FeatureProvenance.Native,
            "shipped FrenzyProjectileAction provenance is Native");
        Check(WingedMotherCatalog.GetMoveInfo(WingedMotherCatalog.PincerGrabAction).Provenance == FeatureProvenance.Native,
            "shipped PincerGrabAction provenance is Native");
        Check(WingedMotherCatalog.ResolveShippedActionGuid(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid) == WingedMotherCatalog.FrenzyProjectileAction,
            "PrivateFrenzyProjectileActionGuid remaps to shipped FrenzyProjectileAction");
        Check(WingedMotherCatalog.ResolveShippedActionGuid(WingedMotherCatalog.PrivatePincerGrabActionGuid) == WingedMotherCatalog.PincerGrabAction,
            "PrivatePincerGrabActionGuid remaps to shipped PincerGrabAction");
        Check(WingedMotherCatalog.ResolveShippedActionGuid(WingedMotherCatalog.ScreamAction) == WingedMotherCatalog.ScreamAction,
            "uncloned ScreamAction passes through unchanged");
        Check(WingedMotherCatalog.GetMoveInfo(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid).Provenance == FeatureProvenance.NativeBugFix,
            "PrivateFrenzyProjectile provenance is NativeBugFix");
        Check(WingedMotherCatalog.GetMoveInfo(WingedMotherCatalog.PrivatePincerGrabActionGuid).Provenance == FeatureProvenance.ModCompletion,
            "PrivatePincerGrab provenance is ModCompletion");
        Check(WingedMotherCatalog.GetMoveInfo(WingedMotherCatalog.BackLeftLegStompAction).Provenance == FeatureProvenance.NativeBugFix,
            "BackLeftLegStompAction provenance is NativeBugFix (0s -> 5s cooldown fix)");
        Check(WingedMotherCatalog.GetMoveInfo(WingedMotherCatalog.BackLeftLegStompAction).Provenance != FeatureProvenance.Native,
            "BackLeftLegStompAction is not mislabeled Native");
        Check(WingedMotherCatalog.PiRaw == 205887L && WingedMotherCatalog.TwoPiRaw == 411775L,
            "FP angle constants PiRaw/TwoPiRaw match Quantum fixed-point radians");

        // FlipYaw180Raw & WorldOffsetToLocalOffset pure-logic math tests.
        Check(WingedMotherCatalog.FlipYaw180Raw(0L) == WingedMotherCatalog.PiRaw, "FlipYaw180Raw(0) == PiRaw");
        long flipPi = WingedMotherCatalog.FlipYaw180Raw(WingedMotherCatalog.PiRaw);
        Check(flipPi == 0L || flipPi == WingedMotherCatalog.TwoPiRaw - 1L,
            "FlipYaw180Raw(PiRaw) wraps to 0 within 1 FP LSB (2*PiRaw == TwoPiRaw - 1)");
        Check(WingedMotherCatalog.FlipYaw180Raw(-WingedMotherCatalog.PiRaw) == 0L, "FlipYaw180Raw(-PiRaw) == 0");
        Check(WingedMotherCatalog.FlipYaw180Raw(WingedMotherCatalog.TwoPiRaw + 1000L) == WingedMotherCatalog.PiRaw + 1000L,
            "FlipYaw180Raw wraps > 2*Pi cleanly into [0, TwoPiRaw)");
        long doubleFlip = WingedMotherCatalog.FlipYaw180Raw(WingedMotherCatalog.FlipYaw180Raw(123456L));
        Check(Math.Abs(doubleFlip - 123456L) <= 1L,
            "FlipYaw180Raw double-flip roundtrip preserves angle within 1 FP LSB");
        long negFlip = WingedMotherCatalog.FlipYaw180Raw(-50000L);
        Check(negFlip >= 0L && negFlip < WingedMotherCatalog.TwoPiRaw &&
              Math.Abs(WingedMotherCatalog.FlipYaw180Raw(negFlip) - (WingedMotherCatalog.TwoPiRaw - 50000L)) <= 1L,
            "FlipYaw180Raw handles negative yaw and roundtrips modulo TwoPiRaw within 1 FP LSB");
        long minFlip = WingedMotherCatalog.FlipYaw180Raw(long.MinValue);
        Check(minFlip >= 0L && minFlip < WingedMotherCatalog.TwoPiRaw,
            "FlipYaw180Raw(long.MinValue) stays strictly inside [0, TwoPiRaw)");
        long multiTurn = WingedMotherCatalog.FlipYaw180Raw(3L * WingedMotherCatalog.TwoPiRaw + 12345L);
        Check(multiTurn == WingedMotherCatalog.PiRaw + 12345L,
            "FlipYaw180Raw wraps 3*TwoPiRaw multi-turn yaw cleanly");

        WingedMotherCatalog.WorldOffsetToLocalOffset(3.0, 4.0, 0.0, out double lx0, out double lz0);
        Check(Math.Abs(lx0 - 3.0) < 1e-6 && Math.Abs(lz0 - 4.0) < 1e-6, "WorldOffsetToLocalOffset yaw=0 is identity");
        WingedMotherCatalog.WorldOffsetToLocalOffset(0.0, 10.0, Math.PI / 2.0, out double lx90, out double lz90);
        Check(Math.Abs(lx90 - (-10.0)) < 1e-6 && Math.Abs(lz90 - 0.0) < 1e-6, "WorldOffsetToLocalOffset yaw=+90deg");
        WingedMotherCatalog.WorldOffsetToLocalOffset(3.0, 4.0, Math.PI, out double lx180, out double lz180);
        Check(Math.Abs(lx180 - (-3.0)) < 1e-6 && Math.Abs(lz180 - (-4.0)) < 1e-6, "WorldOffsetToLocalOffset yaw=180deg negates offset");
        WingedMotherCatalog.WorldOffsetToLocalOffset(0.0, 10.0, -Math.PI / 2.0, out double lxN90, out double lzN90);
        Check(Math.Abs(lxN90 - 10.0) < 1e-6 && Math.Abs(lzN90 - 0.0) < 1e-6, "WorldOffsetToLocalOffset yaw=-90deg");
        // Roundtrip with Quantum LocalToWorldPosition forward rotation: worldX = lx*cos + lz*sin, worldZ = -lx*sin + lz*cos
        double testYaw = 1.2345;
        WingedMotherCatalog.WorldOffsetToLocalOffset(7.5, -4.2, testYaw, out double lxRt, out double lzRt);
        double rtWorldX = lxRt * Math.Cos(testYaw) + lzRt * Math.Sin(testYaw);
        double rtWorldZ = -lxRt * Math.Sin(testYaw) + lzRt * Math.Cos(testYaw);
        Check(Math.Abs(rtWorldX - 7.5) < 1e-6 && Math.Abs(rtWorldZ - (-4.2)) < 1e-6,
            "WorldOffsetToLocalOffset is exact inverse of Quantum forward rotation");
        WingedMotherCatalog.WorldOffsetToLocalOffset(double.NaN, 1.0, 0.5, out double lxNan, out double lzNan);
        Check(lxNan == 0.0 && lzNan == 0.0, "WorldOffsetToLocalOffset rejects NaN cleanly");
        WingedMotherCatalog.WorldOffsetToLocalOffset(double.PositiveInfinity, 1.0, 0.5, out double lxInfX, out double lzInfX);
        Check(lxInfX == 0.0 && lzInfX == 0.0, "WorldOffsetToLocalOffset rejects +Infinity worldDx cleanly");
        WingedMotherCatalog.WorldOffsetToLocalOffset(1.0, double.NegativeInfinity, 0.5, out double lxInfZ, out double lzInfZ);
        Check(lxInfZ == 0.0 && lzInfZ == 0.0, "WorldOffsetToLocalOffset rejects -Infinity worldDz cleanly");
        WingedMotherCatalog.WorldOffsetToLocalOffset(1.0, 1.0, double.PositiveInfinity, out double lxInf, out double lzInf);
        Check(lxInf == 0.0 && lzInf == 0.0, "WorldOffsetToLocalOffset rejects Infinity yaw cleanly");
        Check(WingedMotherCatalog.GetMoveInfo(WingedMotherCatalog.GroundMovement).Key == "ground_movement",
            "GroundMovement is known");
        Check(WingedMotherCatalog.GetMoveInfo(12345L).Key == "unknown_12345",
            "unknown action returns deterministic fallback key");
    }

    private static void TestEncounterStateMachine()
    {
        var sm = new WingedMotherEncounterStateMachine();

        // Negative start guards & out-of-state calls.
        Check(!sm.RequestAbort("idle-abort"), "RequestAbort rejected in Idle");
        Check(!sm.MarkBossSpawned(0x999UL, 10), "MarkBossSpawned rejected in Idle");
        Check(!sm.TryBeginStart(false, true, true, false, false, out string r1) && r1 == "not-offline-solo", "rejects online/multiplayer start");
        Check(!sm.TryBeginStart(true, false, true, false, false, out string r2) && r2 == "assets-not-ready", "rejects start when assets not ready");
        Check(!sm.TryBeginStart(true, true, false, false, false, out string r3) && r3 == "hero-not-ready", "rejects start without hero");
        Check(!sm.TryBeginStart(true, true, true, true, false, out string r4) && r4 == "in-crucible", "rejects start inside Crucible");
        Check(!sm.TryBeginStart(true, true, true, false, true, out string r5) && r5 == "in-real-boss-battle", "rejects start during real boss battle");
        Check(sm.State == EncounterState.Idle && sm.EncounterId == 0, "state remains Idle after rejected starts");

        // Spawn failure recovery & abort during Spawning.
        Check(sm.TryBeginStart(true, true, true, false, false, out _), "round attempt begins");
        Check(sm.State == EncounterState.Spawning && sm.EncounterId == 1, "entered Spawning (id=1)");
        Check(!sm.MarkBossSpawned(0UL, 100), "rejects zero boss EntityRef");
        sm.MarkSpawnFailed("navmesh-missing");
        Check(sm.State == EncounterState.Idle && sm.RoundCount == 0 && sm.EndReason == "navmesh-missing", "spawn failure returns cleanly to Idle without incrementing RoundCount");

        Check(sm.TryBeginStart(true, true, true, false, false, out _), "spawning abort attempt begins");
        Check(sm.RequestAbort("spawning-abort"), "RequestAbort succeeds during Spawning");
        Check(sm.State == EncounterState.Aborted && sm.NeedsCleanup && !sm.RewardSettled, "Spawning abort enters Aborted cleanly");
        sm.CompleteCleanup();

        // Round 1: exact boundary checks + full victory with single-settlement invariant.
        Check(sm.TryBeginStart(true, true, true, false, false, out _), "round 1 begins");
        Check(sm.MarkBossSpawned(0x10001UL, 200), "round 1 boss spawned");
        Check(!sm.MarkBossSpawned(0x10002UL, 201), "MarkBossSpawned rejected while already Active");
        Check(sm.State == EncounterState.Active && sm.RoundCount == 1 && sm.BossEntityRaw == 0x10001UL, "round 1 Active");
        Check(!sm.TryBeginStart(true, true, true, false, false, out string rDup) && rDup == "encounter-already-active", "blocks duplicate start while Active");

        // Exact distanceSq == maxDist * maxDist stays active; invalid maxDisengageDist falls back to 45m.
        Check(sm.EvaluateActiveTick(bossAlive: true, heroAlive: true, distanceSq: 45f * 45f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.None,
            "exact distanceSq == maxDist^2 remains Active");
        Check(sm.EvaluateActiveTick(bossAlive: true, heroAlive: true, distanceSq: 45f * 45f, maxDisengageDist: float.NaN, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.None,
            "NaN maxDisengageDist falls back to default 45m");
        Check(sm.EvaluateActiveTick(bossAlive: true, heroAlive: true, distanceSq: 45f * 45f, maxDisengageDist: 0.5f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.None,
            "<= 1.0m maxDisengageDist falls back to default 45m");

        // Unverified frame boss death must NOT settle reward.
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: true, distanceSq: 25f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: false) == EncounterTransition.None,
            "unverified frame does not settle victory");
        Check(sm.State == EncounterState.Active && !sm.RewardSettled, "still Active and unsettled after unverified death frame");

        // Verified frame boss death settles reward ONCE.
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: true, distanceSq: 25f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.VictorySettleReward,
            "verified boss death fires VictorySettleReward");
        Check(sm.State == EncounterState.Victory && sm.RewardSettled && sm.NeedsCleanup, "state is Victory, RewardSettled=true, NeedsCleanup=true");

        // Re-evaluating cannot double-settle.
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: true, distanceSq: 25f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.None,
            "cannot double-settle victory reward");
        Check(!sm.TryBeginStart(true, true, true, false, false, out string rClean) && rClean == "cleanup-pending",
            "blocks new start before CompleteCleanup");

        // Round 2 after cleanup: clean retry.
        sm.CompleteCleanup();
        Check(sm.State == EncounterState.Idle && sm.BossEntityRaw == 0UL, "cleanup resets to Idle");
        Check(sm.TryBeginStart(true, true, true, false, false, out _), "round 2 starts cleanly");
        Check(sm.MarkBossSpawned(0x20002UL, 500), "round 2 boss spawned");
        Check(sm.RoundCount == 2 && !sm.RewardSettled, "round 2 has fresh RewardSettled=false");

        // Negative: player death gives ZERO reward even if boss also died.
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: false, distanceSq: 10f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.CleanupPlayerDefeated,
            "player death transitions to CleanupPlayerDefeated");
        Check(sm.State == EncounterState.PlayerDefeated && !sm.RewardSettled, "no reward on player defeat");
        sm.CompleteCleanup();

        // Negative: boss culled gives ZERO reward even when !bossAlive.
        Check(sm.TryBeginStart(true, true, true, false, false, out _) && sm.MarkBossSpawned(0x30003UL, 800), "round 3 active");
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: true, distanceSq: 10f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: true, isVerifiedFrame: true) == EncounterTransition.CleanupDisengaged,
            "culled boss transitions to CleanupDisengaged (never Victory)");
        Check(!sm.RewardSettled && sm.EndReason == "boss-culled", "no reward when boss culled");
        sm.CompleteCleanup();

        // Negative: heroTeleporting == true disengages with zero reward even if boss dies on same tick.
        Check(sm.TryBeginStart(true, true, true, false, false, out _) && sm.MarkBossSpawned(0x35003UL, 850), "round 3b active");
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: true, distanceSq: 4f, maxDisengageDist: 45f, heroTeleporting: true, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.CleanupDisengaged,
            "heroTeleporting=true transitions to CleanupDisengaged");
        Check(!sm.RewardSettled && sm.EndReason == "hero-teleported", "no reward on hero teleport");
        sm.CompleteCleanup();

        // Negative: negative / NaN / >maxDist^2 distanceSq disengages safely.
        Check(sm.TryBeginStart(true, true, true, false, false, out _) && sm.MarkBossSpawned(0x36003UL, 860), "round 3c active");
        Check(sm.EvaluateActiveTick(bossAlive: true, heroAlive: true, distanceSq: -10f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.CleanupDisengaged,
            "negative distanceSq rejected as out-of-range");
        sm.CompleteCleanup();

        Check(sm.TryBeginStart(true, true, true, false, false, out _) && sm.MarkBossSpawned(0x37003UL, 870), "round 3d active");
        Check(sm.EvaluateActiveTick(bossAlive: true, heroAlive: true, distanceSq: float.NaN, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.CleanupDisengaged,
            "NaN distanceSq rejected as out-of-range");
        sm.CompleteCleanup();

        // Negative: out of range / manual abort give ZERO reward.
        Check(sm.TryBeginStart(true, true, true, false, false, out _) && sm.MarkBossSpawned(0x40004UL, 900), "round 4 active");
        Check(sm.EvaluateActiveTick(bossAlive: true, heroAlive: true, distanceSq: 45f * 45f + 0.01f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.CleanupDisengaged,
            "distanceSq > maxDist^2 transitions to CleanupDisengaged");
        Check(!sm.RewardSettled && sm.EndReason == "out-of-range", "no reward on disengage");
        sm.CompleteCleanup();

        Check(sm.TryBeginStart(true, true, true, false, false, out _) && sm.MarkBossSpawned(0x50005UL, 1000), "round 5 active");
        Check(sm.RequestAbort("hotkey-abort"), "manual abort succeeds");
        Check(sm.State == EncounterState.Aborted && !sm.RewardSettled && sm.NeedsCleanup, "aborted with zero reward");
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: true, distanceSq: 4f, maxDisengageDist: 45f, heroTeleporting: false, bossCulled: false, isVerifiedFrame: true) == EncounterTransition.None,
            "aborted encounter cannot settle reward");
        sm.ResetAll();
        Check(sm.State == EncounterState.Idle && sm.EncounterId == 0 && sm.RoundCount == 0, "ResetAll clears all counters");
    }

    private static void TestSummonBoundaryMatrix()
    {
        // TimeInCombat < 30s vs >= 30s across live minion counts 0, 1, 2, 3.
        foreach (double t in new[] { -1.0, 0.0, 15.0, 29.999, double.NaN })
        {
            for (int live = 0; live <= 3; live++)
            {
                Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(t, live, 3),
                    $"summon blocked before 30s (t={t}, live={live})");
            }
        }

        // At t >= 30s, maxLiveParasites = 3 (0, 1, 2 allowed; 3, 4 blocked).
        Check(WingedMotherSummonPolicy.CanSelectSummonGroup(30.0, 0, 3), "t=30.0s live=0 cap=3 -> ALLOW");
        Check(WingedMotherSummonPolicy.CanSelectSummonGroup(30.0, 1, 3), "t=30.0s live=1 cap=3 -> ALLOW");
        Check(WingedMotherSummonPolicy.CanSelectSummonGroup(30.0, 2, 3), "t=30.0s live=2 cap=3 -> ALLOW");
        Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(30.0, 3, 3), "t=30.0s live=3 cap=3 -> BLOCK");
        Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(60.0, 4, 3), "t=60.0s live=4 cap=3 -> BLOCK");

        // At t >= 30s, maxLiveParasites = 2 (0, 1 allowed; 2, 3 blocked).
        Check(WingedMotherSummonPolicy.CanSelectSummonGroup(35.0, 0, 2), "t=35.0s live=0 cap=2 -> ALLOW");
        Check(WingedMotherSummonPolicy.CanSelectSummonGroup(35.0, 1, 2), "t=35.0s live=1 cap=2 -> ALLOW");
        Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(35.0, 2, 2), "t=35.0s live=2 cap=2 -> BLOCK");
        Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(35.0, 3, 2), "t=35.0s live=3 cap=2 -> BLOCK");

        // Death-replacement re-summon: once live count drops below cap, summon re-enables immediately.
        Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(50.0, 3, 3), "cap full at 3");
        Check(WingedMotherSummonPolicy.CanSelectSummonGroup(51.0, 2, 3), "re-enabled after 1 parasite dies (3->2)");

        // Negative / zero invalid inputs.
        Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(40.0, -1, 3), "negative live count rejected");
        Check(!WingedMotherSummonPolicy.CanSelectSummonGroup(40.0, 0, 0), "zero cap rejected");
    }

    private static void TestEggLayTracker()
    {
        var tracker = new EggLayTracker();

        // Negative / invalid input guards.
        Check(!tracker.ShouldTriggerEggLay(10, -0.5, 0.0167, 99, 0, 3, 1, out int cNegT, out bool sNegT) && cNegT == 0 && !sNegT, "egg-lay rejects negative prevTimeSec");
        Check(!tracker.ShouldTriggerEggLay(10, 4.75, 0.0, 99, 0, 3, 1, out int cZeroDt, out bool sZeroDt) && cZeroDt == 0 && !sZeroDt, "egg-lay rejects zero deltaTimeSec");
        Check(!tracker.ShouldTriggerEggLay(10, 4.75, -0.016, 99, 0, 3, 1, out int cNegDt, out _) && cNegDt == 0, "egg-lay rejects negative deltaTimeSec");
        Check(!tracker.ShouldTriggerEggLay(10, 4.75, double.NaN, 99, 0, 3, 1, out int cNanDt, out _) && cNanDt == 0, "egg-lay rejects NaN deltaTimeSec");
        Check(!tracker.ShouldTriggerEggLay(10, 4.75, 0.033, 99, -1, 3, 1, out int cNegL) && cNegL == 0, "egg-lay rejects negative liveOwnMinionCount");
        Check(!tracker.ShouldTriggerEggLay(-1, 4.75, 0.033, 99, 0, 3, 1, out int cNegC) && cNegC == 0, "egg-lay rejects negative castId");
        Check(!tracker.ShouldTriggerEggLay(9, 4.75, 0.033, 99, 0, 0, 1, out int cZeroCap, out bool sZeroCap) && cZeroCap == 0 && !sZeroCap, "egg-lay respects maxLiveParasites == 0 without skippedAtCap");
        Check(!tracker.ShouldTriggerEggLay(8, 4.75, 0.033, 99, 0, 3, 0, out int cZeroPer, out bool sZeroPer) && cZeroPer == 0 && !sZeroPer, "egg-lay respects perCastCount == 0 without skippedAtCap");
        tracker.Reset();
        Check(tracker.ActiveCastId == -1 && !tracker.SpawnedThisCast && tracker.SpawnFrame == -1, "EggLayTracker.Reset clears all state");

        // Pre-detach frames must not trigger.
        Check(!tracker.ShouldTriggerEggLay(10, 0.0, 0.0167, 100, 0, 3, 1, out int c0) && c0 == 0, "egg-lay t=0 does not trigger");
        Check(!tracker.ShouldTriggerEggLay(10, 4.70, 0.05, 110, 0, 3, 1, out int c1) && c1 == 0, "egg-lay t=4.70->4.75 does not trigger");

        // Exact 4.767s crossing triggers once.
        Check(tracker.ShouldTriggerEggLay(10, 4.75, 0.033, 111, 0, 3, 1, out int c2) && c2 == 1, "egg-lay crossing 4.767s triggers 1 spawn");
        // Same cast subsequent frames deduped.
        Check(!tracker.ShouldTriggerEggLay(10, 4.783, 0.033, 112, 1, 3, 1, out int c3) && c3 == 0, "same cast never spawns twice");
        Check(!tracker.ShouldTriggerEggLay(10, 4.75, 0.033, 113, 1, 3, 1, out int c4) && c4 == 0, "later frame in same cast still deduped");

        // Quantum rollback to frame <= spawnFrame allows deterministic re-fire!
        Check(tracker.ShouldTriggerEggLay(10, 4.75, 0.033, 111, 0, 3, 1, out int cRb) && cRb == 1, "rollback to spawnFrame re-triggers cleanly");

        // Completing cast and switching action is NOT an interruption.
        Check(!tracker.NotifyActionChanged(WingedMotherCatalog.ClawSwipeRightAction, 11, 7.467, frameNumber: 120), "completed egg-lay does not report interruption");

        // HIGH-3 regression: stale verified frameNumber < _castStartFrame MUST NOT clobber newer predicted cast or emit false EGG_LAY_INTERRUPTED!
        Check(!tracker.ShouldTriggerEggLay(12, 2.0, 0.0167, 205, 0, 3, 1, out _), "new predicted cast 12 started at frame 205");
        Check(!tracker.NotifyActionChanged(WingedMotherCatalog.ClawSwipeRightAction, 11, 1.5, frameNumber: 202),
            "stale verified frame 202 < castStartFrame 205 ignored without clobbering cast 12");
        Check(tracker.ActiveCastId == 12, "cast 12 remains active after stale verified notification");

        // NaN and negative prevActionTimeSec & exact 4.767s boundary in NotifyActionChanged.
        Check(!tracker.NotifyActionChanged(WingedMotherCatalog.ClawSwipeRightAction, 13, double.NaN, frameNumber: 206),
            "NaN prevActionTimeSec does not report interruption");
        Check(!tracker.ShouldTriggerEggLay(130, 1.0, 0.0167, 207, 0, 3, 1, out _), "cast 130 started");
        Check(!tracker.NotifyActionChanged(WingedMotherCatalog.ClawSwipeRightAction, 131, -0.1, frameNumber: 208),
            "negative prevActionTimeSec does not report interruption");
        Check(!tracker.ShouldTriggerEggLay(132, 4.70, 0.0167, 209, 0, 3, 1, out _), "cast 132 started");
        Check(!tracker.NotifyActionChanged(WingedMotherCatalog.ClawSwipeRightAction, 133, 4.767, frameNumber: 210),
            "exact 4.767s prevActionTimeSec is not before-detach interruption");
        Check(!tracker.ShouldTriggerEggLay(134, 4.70, 0.0167, 211, 0, 3, 1, out _), "cast 134 started");
        Check(tracker.NotifyActionChanged(WingedMotherCatalog.HitReactionFrontHeavyAction, 135, 4.766, frameNumber: 212),
            "4.766s prevActionTimeSec (< 4.767s) reports EGG_LAY_INTERRUPTED");

        // R2-M4 rollback interruption: cast 14 starts at 220, advances to predicted 225, then verified rollback at 223 interrupts!
        Check(!tracker.ShouldTriggerEggLay(14, 2.0, 0.0167, 220, 0, 3, 1, out _), "cast 14 started at frame 220");
        Check(!tracker.ShouldTriggerEggLay(14, 3.0, 0.0167, 225, 0, 3, 1, out _), "cast 14 predicted up to frame 225");
        Check(tracker.NotifyActionChanged(WingedMotherCatalog.HitReactionFrontHeavyAction, 15, 2.80, frameNumber: 223),
            "verified rollback interruption at frame 223 (>= castStartFrame 220, < lastSimFrame 225) reports EGG_LAY_INTERRUPTED");
        Check(!tracker.NotifyActionChanged(WingedMotherCatalog.ClawSwipeRightAction, 16, 1.0, frameNumber: 224),
            "non-egg-lay action change does not report interruption");

        // Cap clamping & R2-M3 skippedAtCap (including verified rollback replay at cap!).
        Check(tracker.ShouldTriggerEggLay(17, 4.75, 0.033, 300, 2, 3, 2, out int cClamp, out bool sClamp) && cClamp == 1 && !sClamp,
            "egg-lay clamps spawn count to remaining cap");
        Check(!tracker.ShouldTriggerEggLay(18, 4.75, 0.033, 400, 3, 3, 2, out int cFull, out bool sFull1) && cFull == 0 && sFull1,
            "egg-lay at full cap reports skippedAtCap=true on predicted frame 400");
        Check(!tracker.ShouldTriggerEggLay(18, 4.75, 0.033, 400, 3, 3, 2, out int cFullRb, out bool sFullRb) && cFullRb == 0 && sFullRb,
            "egg-lay at full cap still reports skippedAtCap=true on verified rollback replay of frame 400");
        Check(!tracker.ShouldTriggerEggLay(18, 4.783, 0.033, 401, 3, 3, 2, out int cFullNext, out bool sFullNext) && cFullNext == 0 && !sFullNext,
            "subsequent frame 401 after cap-skip is deduped (skippedAtCap=false)");
    }

    private static void TestScreamTracker()
    {
        var tracker = new ScreamTracker();

        // Negative / zero invalid inputs.
        Check(!tracker.CanConsumeScreamSpawn(-1, 900, 0, 3, 2, out string rNegCast) && rNegCast == "invalid-cast-id", "scream rejects castId < 0");
        Check(!tracker.CanConsumeScreamSpawn(19, 900, -1, 3, 2, out string rNegLive) && rNegLive == "invalid-live-count", "scream rejects liveOwnMinionCount < 0");
        Check(!tracker.CanConsumeScreamSpawn(19, 900, 0, 0, 2, out string rZeroCap) && rZeroCap == "total-cap-reached", "scream respects maxLiveParasites == 0");
        Check(!tracker.CanConsumeScreamSpawn(19, 900, 0, 3, 0, out string rZeroPer) && rZeroPer == "per-cast-cap-reached", "scream respects maxPerCast == 0");

        // M-3 split: CanConsumeScreamSpawn does NOT burn a slot until CommitScreamSpawn is called!
        Check(tracker.CanConsumeScreamSpawn(20, 1000, 0, 3, 2, out string rCan1) && rCan1 == "ok" && tracker.SpawnedThisCast == 0,
            "CanConsumeScreamSpawn checks without consuming slot");
        Check(tracker.CanConsumeScreamSpawn(20, 1001, 0, 3, 2, out string rCan2) && rCan2 == "ok" && tracker.SpawnedThisCast == 0,
            "failed spawn before CommitScreamSpawn does not lose per-cast slot");
        tracker.CommitScreamSpawn(20, 1001);
        Check(tracker.SpawnedThisCast == 1 && tracker.LastSpawnFrame == 1001, "CommitScreamSpawn records spawn #1");

        // Per-cast cap = 2, total cap = 3.
        Check(tracker.TryConsumeScreamSpawn(20, 1018, 1, 3, 2, out string r2) && r2 == "ok", "scream cast 20 spawn #2 allowed");
        Check(!tracker.TryConsumeScreamSpawn(20, 1036, 2, 3, 2, out string r3) && r3 == "per-cast-cap-reached", "scream cast 20 spawn #3 blocked by per-cast cap");

        // Single-entry rollback to frame 1018 prunes spawn #2 and allows deterministic re-run.
        Check(tracker.TryConsumeScreamSpawn(20, 1018, 1, 3, 2, out string rRb) && rRb == "ok", "rollback re-runs spawn #2 cleanly");
        Check(tracker.SpawnedThisCast == 2, "cast spawn count stays 2 after rollback replay");

        // Multi-entry rollback to frame 1000 prunes BOTH spawn #1 (1001) and spawn #2 (1018)!
        Check(tracker.CanConsumeScreamSpawn(20, 1000, 0, 3, 2, out string rMultiRb) && rMultiRb == "ok" && tracker.SpawnedThisCast == 0,
            "multi-entry rollback to frame 1000 prunes both spawns cleanly");
        tracker.CommitScreamSpawn(20, 1000);
        tracker.CommitScreamSpawn(20, 1018);
        Check(tracker.SpawnedThisCast == 2, "re-committed both spawns after multi-entry rollback");

        // New cast with 2 live allows 1 more, then hits total cap 3.
        Check(tracker.TryConsumeScreamSpawn(21, 1500, 2, 3, 2, out string r4) && r4 == "ok", "scream cast 21 spawn #1 (2->3) allowed");
        Check(!tracker.TryConsumeScreamSpawn(21, 1518, 3, 3, 2, out string r5) && r5 == "total-cap-reached", "scream cast 21 spawn #2 blocked by total cap 3");

        // After 1 parasite dies (live drops 3->2), next cast can re-summon.
        Check(tracker.TryConsumeScreamSpawn(22, 2000, 2, 3, 2, out string r6) && r6 == "ok", "replacement summon allowed after parasite death");

        // CommitScreamSpawn negative castId is a safe no-op; direct cast switch resets count cleanly.
        tracker.CommitScreamSpawn(-1, 2100);
        Check(tracker.ActiveCastId == 22 && tracker.SpawnedThisCast == 1, "CommitScreamSpawn(-1) is no-op");
        tracker.CommitScreamSpawn(23, 2200);
        Check(tracker.ActiveCastId == 23 && tracker.SpawnedThisCast == 1 && tracker.LastSpawnFrame == 2200, "CommitScreamSpawn direct cast switch resets prior cast frames");

        tracker.Reset();
        Check(tracker.ActiveCastId == -1 && tracker.SpawnedThisCast == 0 && tracker.LastSpawnFrame == -1, "ScreamTracker.Reset clears all state");
    }

    private static void TestScreamInterruptTracker()
    {
        var tracker = new ScreamInterruptTracker();

        // Invalid castId < 0 with ScreamAction is ignored.
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, -1, 0.5, 0, out bool iNegCast);
        Check(!iNegCast && tracker.TrackedCastId == -1, "ScreamInterruptTracker ignores castId < 0");

        // Exits Scream before 2.083s with 0 spawns -> interrupted!
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 30, 0.5, 0, out bool i1);
        Check(!i1 && tracker.TrackedCastId == 30 && tracker.ActiveCastId == 30, "active Scream cast tracked without false interrupt");
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 30, double.NaN, 0, out bool iNan);
        Check(!iNan, "NaN actionTimeSec preserves prior valid time without crash");
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 30, -1.0, 0, out bool iNegTime);
        Check(!iNegTime, "negative actionTimeSec preserves prior valid time without crash");
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 30, 2.082, 0, out bool i2);
        Check(!i2, "continuing Scream cast at 2.082s not interrupted");
        tracker.ObserveVerifiedAction(WingedMotherCatalog.HitReactionFrontHeavyAction, 31, 0.0, 0, out bool i3);
        Check(i3 && tracker.TrackedCastId == -1, "exiting Scream at 2.082s (< 2.083s) with 0 spawns reports SCREAM_INTERRUPTED");

        // Exact boundary 2.083s with 0 spawns -> NOT interrupted.
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 310, 2.083, 0, out _);
        tracker.ObserveVerifiedAction(WingedMotherCatalog.GroundMovement, 311, 0.0, 0, out bool iExact);
        Check(!iExact, "exiting Scream at exact 2.083s boundary is normal completion, not interrupt");

        // Exits Scream before 2.083s WITH 1 spawn -> NOT interrupted.
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 32, 1.1, 1, out bool i4);
        Check(!i4, "Scream cast with 1 spawn tracked");
        tracker.ObserveVerifiedAction(WingedMotherCatalog.HitReactionFrontHeavyAction, 33, 0.0, 0, out bool i5);
        Check(!i5, "exiting Scream with >=1 spawn is not interrupted");

        // Completes Scream at >= 2.083s with 0 spawns (e.g., capped) -> NOT interrupted.
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 34, 2.2, 0, out bool i6);
        Check(!i6, "Scream cast past ApplyEffectEndSec tracked");
        tracker.ObserveVerifiedAction(WingedMotherCatalog.GroundMovement, 35, 0.0, 0, out bool i7);
        Check(!i7, "exiting Scream at >=2.083s with 0 spawns is normal completion, not interrupt");

        // R2-M4 direct Scream A -> Scream B attribution:
        // Case 1: cast A had 0 spawns -> reports interrupt for A and tracks B cleanly.
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 36, 1.0, 0, out _);
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 37, 0.1, 0, out bool i8);
        Check(i8 && tracker.TrackedCastId == 37, "back-to-back interrupted Scream reports interrupt and tracks new cast");

        // Case 2: cast B spawned 1 on its final frame while transitioning directly to cast C ->
        // cast B is NOT interrupted, AND cast B's spawn MUST NOT leak onto cast C!
        tracker.ObserveVerifiedAction(WingedMotherCatalog.ScreamAction, 38, 0.2, spawnedCountForTrackedCast: 1, out bool i9);
        Check(!i9 && tracker.TrackedCastId == 38, "Scream B->C where B spawned 1 does not falsely interrupt B");
        tracker.ObserveVerifiedAction(WingedMotherCatalog.HitReactionFrontHeavyAction, 39, 0.0, spawnedCountForTrackedCast: 0, out bool i10);
        Check(i10 && tracker.TrackedCastId == -1, "Scream C started at 0 spawns (no leak from B) and accurately reports interrupt on early exit");

        tracker.Reset();
        Check(tracker.TrackedCastId == -1, "ScreamInterruptTracker.Reset clears active cast");
    }

    private static void TestCeilingDropHeightSafety()
    {
        // Donor KillFallHeight is 6.0m; when NOT zeroed, drop height MUST stay <= 5.0m!
        Check(WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(8.0f, donorKillFallZeroed: false) == 5.0f,
            "clamps 8.0m down to safe 5.0m (< 6.0m KillFallHeight)");
        Check(WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(4.0f, donorKillFallZeroed: false) == 4.0f,
            "preserves optimal 4.0m drop height");
        Check(WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(0.2f, donorKillFallZeroed: false) == 1.5f,
            "clamps too-low drop height up to 1.5m");
        Check(WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(float.NaN, donorKillFallZeroed: false) == 4.0f,
            "NaN falls back to 4.0m");
        Check(WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(8.0f, donorKillFallZeroed: true) == 8.0f,
            "allows full 8.0m when cloned parasite KillFallHeight is zeroed");
        Check(WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(15.0f, donorKillFallZeroed: true) == 8.0f,
            "clamps excessive 15.0m even when KillFallHeight is zeroed");
    }

    private static void TestScalingAndBoulderScatter()
    {
        // Phase 8 catalog constants sanity.
        Check(Math.Abs(WingedMotherCatalog.BackLegStompFixedCooldownSec - 5.0) < 0.0001, "BackLegStompFixedCooldownSec == 5.0");
        Check(WingedMotherCatalog.EnemyAffixPoiseDamage3Medium == 810518737393086215L, "EnemyAffixPoiseDamage3Medium GUID matches QDB");
        Check(Math.Abs(WingedMotherCatalog.ParasiteCombatSpeed - 2.0f) < 0.0001f, "ParasiteCombatSpeed == 2.0f");
        Check(Math.Abs(WingedMotherCatalog.FrenzyBoulderHeightY - 8.39) < 0.0001, "FrenzyBoulderHeightY == 8.39");
        Check(WingedMotherCatalog.FrenzyBoulderRangeMin == 5.0 && WingedMotherCatalog.FrenzyBoulderRangeMax == 15.0, "FrenzyBoulderRange 5..15m");
        Check(WingedMotherCatalog.FrenzyBoulderMinSpacing == 3.0 && WingedMotherCatalog.FrenzyBoulderMaxAttempts == 10, "FrenzyBoulder spacing/attempts");

        // WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(1, 25) == 25, "Lv1 area + Lv25 hero floors to 25");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(30, 15) == 30, "Lv30 area + Lv15 hero keeps 30");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(12, 12) == 12, "equal area/hero level keeps 12");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(0, 0) == 1, "zero inputs clamp to minLevel 1");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(-5, -1) == 1, "negative inputs clamp to minLevel 1");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(40, 20) == 30, "area > max clamps to 30");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(10, 50) == 30, "hero > max clamps to 30");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(1, 5, 10, 20) == 10, "custom min bound respected");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(1, 15, 20, 10) == 15, "reversed custom bounds normalized safely without throwing");
        Check(WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(-10, -5, -3, 10) == 1, "negative min bound floors at 1");

        // FrenzyBoulderScatterPolicy.PolarToRingOffset
        FrenzyBoulderScatterPolicy.PolarToRingOffset(0.0, 10.0, out double ox0, out double oz0);
        Check(Math.Abs(ox0 - 0.0) < 1e-6 && Math.Abs(oz0 - 10.0) < 1e-6, "angle=0 r=10 -> (0, 10)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(Math.PI / 2.0, 10.0, out double ox1, out double oz1);
        Check(Math.Abs(ox1 - 10.0) < 1e-6 && Math.Abs(oz1 - 0.0) < 1e-6, "angle=PI/2 r=10 -> (10, 0)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(Math.PI, 5.0, out double ox2, out double oz2);
        Check(Math.Abs(ox2 - 0.0) < 1e-6 && Math.Abs(oz2 - (-5.0)) < 1e-6, "angle=PI r=5 -> (0, -5)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(double.NaN, 5.0, out double oxNan, out double ozNan);
        Check(oxNan == 0.0 && ozNan == 0.0, "NaN angle returns (0, 0)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(double.PositiveInfinity, 5.0, out double oxInfA, out double ozInfA);
        Check(oxInfA == 0.0 && ozInfA == 0.0, "Infinity angle returns (0, 0)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(1.0, -5.0, out double oxNeg, out double ozNeg);
        Check(oxNeg == 0.0 && ozNeg == 0.0, "negative radius returns (0, 0)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(1.0, 0.0, out double oxZero, out double ozZero);
        Check(oxZero == 0.0 && ozZero == 0.0, "zero radius returns (0, 0)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(1.0, double.NaN, out double oxRNan, out double ozRNan);
        Check(oxRNan == 0.0 && ozRNan == 0.0, "NaN radius returns (0, 0)");
        FrenzyBoulderScatterPolicy.PolarToRingOffset(1.0, double.PositiveInfinity, out double oxRInf, out double ozRInf);
        Check(oxRInf == 0.0 && ozRInf == 0.0, "Infinity radius returns (0, 0)");

        // FrenzyBoulderScatterPolicy spacing, cast switch, invalid values, rollback pruning, 64-cap, and Reset
        var scatter = new FrenzyBoulderScatterPolicy();
        Check(scatter.GetSampleCountForCast(1) == 0, "empty scatter count is 0");
        Check(scatter.IsClearOfRecent(1, 5.0, 0.0), "first point is clear");
        Check(!scatter.IsClearOfRecent(1, double.NaN, 0.0), "NaN X rejected");
        Check(!scatter.IsClearOfRecent(1, 0.0, double.PositiveInfinity), "Infinity Z rejected");
        Check(!scatter.IsClearOfRecent(1, 0.0, 0.0, -1.0), "negative spacing rejected");
        Check(!scatter.IsClearOfRecent(1, 0.0, 0.0, double.NaN), "NaN spacing rejected");

        scatter.RecordSample(1, double.NaN, 0.0, 100);
        Check(scatter.GetSampleCountForCast(1) == 0, "NaN sample not recorded");

        scatter.RecordSample(1, 5.0, 0.0, 100);
        Check(scatter.GetSampleCountForCast(1) == 1, "first valid sample recorded");
        Check(scatter.IsClearOfRecent(1, 5.0, 0.0, 0.0), "minSpacing=0 allows identical coordinates");
        Check(!scatter.IsClearOfRecent(1, 7.99, 0.0, 3.0), "2.99m away rejected (< 3.0m)");
        Check(scatter.IsClearOfRecent(1, 8.0, 0.0, 3.0), "exact 3.0m boundary accepted");
        Check(scatter.IsClearOfRecent(1, 5.0, 3.01, 3.0), "3.01m away accepted");
        Check(scatter.IsClearOfRecent(2, 5.0, 0.0, 3.0), "different castId is clear of previous cast samples");

        // R4-M2 rollback pruning: PruneForFrame retains earlier frames and prunes >= frameNumber on rollback!
        scatter.RecordSample(1, 10.0, 0.0, 106);
        scatter.RecordSample(1, 15.0, 0.0, 112);
        Check(scatter.GetSampleCountForCast(1) == 3, "3 samples recorded across frames 100/106/112");
        scatter.PruneForFrame(1, 118);
        Check(scatter.GetSampleCountForCast(1) == 3, "forward frame 118 retains all 3 earlier samples");
        scatter.PruneForFrame(1, 112);
        Check(scatter.GetSampleCountForCast(1) == 2 && scatter.IsClearOfRecent(1, 15.0, 0.0, 3.0),
            "same-frame rollback to 112 prunes frame 112 sample so verified replay does not self-collide");
        scatter.PruneForFrame(1, 106);
        Check(scatter.GetSampleCountForCast(1) == 1 && scatter.IsClearOfRecent(1, 10.0, 0.0, 3.0) && !scatter.IsClearOfRecent(1, 5.0, 0.0, 3.0),
            "earlier rollback to 106 prunes frame 106 while keeping frame 100 sample");
        scatter.PruneForFrame(99, 200);
        Check(scatter.GetSampleCountForCast(99) == 0 && scatter.GetSampleCountForCast(1) == 0,
            "PruneForFrame on new castId clears prior cast samples");

        // Cast switch resets list cleanly.
        scatter.RecordSample(2, 5.0, 0.0, 200);
        Check(scatter.GetSampleCountForCast(2) == 1 && scatter.GetSampleCountForCast(1) == 0, "new castId clears old cast samples");
        Check(!scatter.IsClearOfRecent(2, 5.5, 0.0, 3.0), "new cast enforces spacing against its own samples");

        // 64-entry cap sliding window.
        for (int i = 0; i < 80; ++i)
            scatter.RecordSample(3, i * 10.0, 0.0, 300 + i);
        Check(scatter.GetSampleCountForCast(3) == FrenzyBoulderScatterPolicy.MaxRecordedSamples,
            "scatter sample buffer capped at 64 entries");
        Check(scatter.IsClearOfRecent(3, 0.0, 0.0, 3.0),
            "oldest evicted sample (x=0) no longer blocks after 64-entry sliding eviction");
        Check(!scatter.IsClearOfRecent(3, 790.0, 0.0, 3.0),
            "most recent sample (x=790) still enforces spacing");

        scatter.Reset();
        Check(scatter.GetSampleCountForCast(3) == 0 && scatter.IsClearOfRecent(3, 790.0, 0.0, 3.0),
            "FrenzyBoulderScatterPolicy.Reset clears all state");
    }

    private static void TestArenaSpawnAndStrandedParasitePolicy()
    {
        // Phase 25 (Audit F-2): Boss spawn candidate tables & ComputeBossSpawnCandidate geometry.
        Check(WingedMotherPolicy.BossSpawnCandidateAnglesDeg.Length == 8 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[0] == 0.0 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[1] == 45.0 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[2] == -45.0 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[3] == 90.0 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[4] == -90.0 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[5] == 135.0 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[6] == -135.0 &&
              WingedMotherPolicy.BossSpawnCandidateAnglesDeg[7] == 180.0,
            "BossSpawnCandidateAnglesDeg covers 8 multi-angle offsets (0, +-45, +-90, +-135, 180)");
        Check(WingedMotherPolicy.BossSpawnCandidateDistances.Length == 3 &&
              WingedMotherPolicy.BossSpawnCandidateDistances[0] == 9.0 &&
              WingedMotherPolicy.BossSpawnCandidateDistances[1] == 6.5 &&
              WingedMotherPolicy.BossSpawnCandidateDistances[2] == 4.5,
            "BossSpawnCandidateDistances steps 9.0 -> 6.5 -> 4.5");

        // Cardinal rotations from hero=(10, 20) facing +Z (0, 1) at d=9.0.
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, 0.0, 9.0, out double cx0, out double cz0);
        Check(Math.Abs(cx0 - 10.0) < 1e-6 && Math.Abs(cz0 - 29.0) < 1e-6, "ComputeBossSpawnCandidate angle=0 -> straight ahead");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, 90.0, 9.0, out double cx90, out double cz90);
        Check(Math.Abs(cx90 - 19.0) < 1e-6 && Math.Abs(cz90 - 20.0) < 1e-6, "ComputeBossSpawnCandidate angle=+90 -> right (+X)");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, -90.0, 9.0, out double cxN90, out double czN90);
        Check(Math.Abs(cxN90 - 1.0) < 1e-6 && Math.Abs(czN90 - 20.0) < 1e-6, "ComputeBossSpawnCandidate angle=-90 -> left (-X)");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, 180.0, 9.0, out double cx180, out double cz180);
        Check(Math.Abs(cx180 - 10.0) < 1e-6 && Math.Abs(cz180 - 11.0) < 1e-6, "ComputeBossSpawnCandidate angle=180 -> behind (-Z)");

        // Diagonal rotations (+-45, +-135).
        double diag = 9.0 * Math.Sqrt(0.5);
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, 45.0, 9.0, out double cx45, out double cz45);
        Check(Math.Abs(cx45 - (10.0 + diag)) < 1e-6 && Math.Abs(cz45 - (20.0 + diag)) < 1e-6, "ComputeBossSpawnCandidate angle=+45 diagonal");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, -45.0, 9.0, out double cxN45, out double czN45);
        Check(Math.Abs(cxN45 - (10.0 - diag)) < 1e-6 && Math.Abs(czN45 - (20.0 + diag)) < 1e-6, "ComputeBossSpawnCandidate angle=-45 diagonal");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, 135.0, 9.0, out double cx135, out double cz135);
        Check(Math.Abs(cx135 - (10.0 + diag)) < 1e-6 && Math.Abs(cz135 - (20.0 - diag)) < 1e-6, "ComputeBossSpawnCandidate angle=+135 diagonal");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, -135.0, 9.0, out double cxN135, out double czN135);
        Check(Math.Abs(cxN135 - (10.0 - diag)) < 1e-6 && Math.Abs(czN135 - (20.0 - diag)) < 1e-6, "ComputeBossSpawnCandidate angle=-135 diagonal");

        // Non-unit forward normalization & zero/NaN forward fallback to (0, 1).
        WingedMotherPolicy.ComputeBossSpawnCandidate(0.0, 0.0, 3.0, 4.0, 0.0, 10.0, out double cxNorm, out double czNorm);
        Check(Math.Abs(cxNorm - 6.0) < 1e-6 && Math.Abs(czNorm - 8.0) < 1e-6, "ComputeBossSpawnCandidate normalizes non-unit forward (3,4)");
        WingedMotherPolicy.ComputeBossSpawnCandidate(5.0, -5.0, 0.0, 0.0, 0.0, 6.5, out double cxZeroF, out double czZeroF);
        Check(Math.Abs(cxZeroF - 5.0) < 1e-6 && Math.Abs(czZeroF - 1.5) < 1e-6, "ComputeBossSpawnCandidate zero forward falls back to +Z (0,1)");
        WingedMotherPolicy.ComputeBossSpawnCandidate(5.0, -5.0, double.NaN, 1.0, 0.0, 4.5, out double cxNanF, out double czNanF);
        Check(Math.Abs(cxNanF - 5.0) < 1e-6 && Math.Abs(czNanF - (-0.5)) < 1e-6, "ComputeBossSpawnCandidate NaN forward falls back to +Z (0,1)");

        // Exact distance invariant across all 24 (distance x angle) table entries with arbitrary non-unit forward.
        foreach (double d in WingedMotherPolicy.BossSpawnCandidateDistances)
        {
            foreach (double a in WingedMotherPolicy.BossSpawnCandidateAnglesDeg)
            {
                WingedMotherPolicy.ComputeBossSpawnCandidate(-12.5, 34.25, -7.0, 2.5, a, d, out double px, out double pz);
                double actualDist = Math.Sqrt((px + 12.5) * (px + 12.5) + (pz - 34.25) * (pz - 34.25));
                Check(Math.Abs(actualDist - d) < 1e-6, $"ComputeBossSpawnCandidate exact distance d={d} a={a}");
            }
        }

        // Invalid distance / angle / hero guards.
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, 45.0, -5.0, out double cxNegD, out double czNegD);
        Check(cxNegD == 10.0 && czNegD == 20.0, "ComputeBossSpawnCandidate negative distance clamps to 0");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, 45.0, double.NaN, out double cxNanD, out double czNanD);
        Check(cxNanD == 10.0 && czNanD == 20.0, "ComputeBossSpawnCandidate NaN distance clamps to 0");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, 20.0, 0.0, 1.0, double.NaN, 5.0, out double cxNanA, out double czNanA);
        Check(Math.Abs(cxNanA - 10.0) < 1e-6 && Math.Abs(czNanA - 25.0) < 1e-6, "ComputeBossSpawnCandidate NaN angle falls back to 0deg");
        WingedMotherPolicy.ComputeBossSpawnCandidate(double.NaN, 20.0, 0.0, 1.0, 0.0, 5.0, out double cxNanH, out double czNanH);
        Check(cxNanH == 0.0 && czNanH == 0.0, "ComputeBossSpawnCandidate NaN heroX returns (0,0)");
        WingedMotherPolicy.ComputeBossSpawnCandidate(10.0, double.PositiveInfinity, 0.0, 1.0, 0.0, 5.0, out double cxInfH, out double czInfH);
        Check(cxInfH == 0.0 && czInfH == 0.0, "ComputeBossSpawnCandidate Infinity heroZ returns (0,0)");

        // Phase 25 (Audit F-3): IsParasiteStranded thresholds & edge cases.
        Check(WingedMotherPolicy.MaxParasiteHorizontalDistanceFromBoss == 45.0 &&
              WingedMotherPolicy.MaxParasiteDropBelowBossY == 15.0,
            "Stranded parasite thresholds match 45.0m horizontal / 15.0m vertical drop");
        Check(!WingedMotherPolicy.IsParasiteStranded(0.0, 10.0, 0.0, 10.0, 5.0, 10.0),
            "parasite within normal combat range is not stranded");
        Check(!WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 45.0, 20.0, 0.0),
            "exact 45.0m horizontal boundary is NOT stranded");
        Check(WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 45.01, 20.0, 0.0),
            "45.01m horizontal distance (> 45m) IS stranded");
        Check(!WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 27.0, 20.0, 36.0),
            "exact 45.0m diagonal (27,36) is NOT stranded");
        Check(WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 27.1, 20.0, 36.0),
            "diagonal > 45.0m IS stranded");
        Check(!WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 0.0, 5.0, 0.0),
            "exact 15.0m vertical drop below boss is NOT stranded");
        Check(WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 0.0, 4.99, 0.0),
            "15.01m drop below boss (> 15m) IS stranded");
        Check(!WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 0.0, 45.0, 0.0),
            "25m ABOVE boss is NOT stranded (ceiling drop / high ledge)");
        Check(WingedMotherPolicy.IsParasiteStranded(double.NaN, 20.0, 0.0, 0.0, 20.0, 0.0),
            "NaN bossX treated as stranded (fail-safe)");
        Check(WingedMotherPolicy.IsParasiteStranded(0.0, double.PositiveInfinity, 0.0, 0.0, 20.0, 0.0),
            "+Infinity bossY treated as stranded (fail-safe)");
        Check(WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 0.0, double.NegativeInfinity, 0.0),
            "-Infinity parasiteY treated as stranded (fail-safe)");
        Check(WingedMotherPolicy.IsParasiteStranded(0.0, 20.0, 0.0, 0.0, 20.0, double.NaN),
            "NaN parasiteZ treated as stranded (fail-safe)");
        Check(WingedMotherPolicy.IsParasiteStranded(-1e200, 0.0, 0.0, 1e200, 0.0, 0.0),
            "overflowing horizontal distance squared treated as stranded (fail-safe)");
    }

    private static void TestAudioCatalogAndScheduler()
    {
        // Verify ALL 19 AI actions + 9 body/reaction actions + both private clones have non-empty valid ModSubstitution cues.
        var nonWalkGuids = new List<long>();
        nonWalkGuids.AddRange(WingedMotherCatalog.AllAiActionGuids);
        nonWalkGuids.AddRange(WingedMotherCatalog.AllBodyReactionActionGuids);
        nonWalkGuids.Add(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid);
        nonWalkGuids.Add(WingedMotherCatalog.PrivatePincerGrabActionGuid);

        // Phase 37 audio regression gate: ban all 5 humanoid-contaminated / wrong Wwise event IDs globally.
        var bannedHumanoidAudioIds = new HashSet<uint>
        {
            1629160962u, // wingedBroodVoxSwingShort (humanoid-contaminated)
            1886920662u, // wingedBroodVoxRoar (humanoid-contaminated)
            3642167440u, // wingedBroodVoxDeath (humanoid-contaminated)
            3243828531u, // wingedBroodVoxHitReactLarge (plays death cries)
            246883658u,  // wingedBroodCombatBloodProjectileImpact (removed from egg-lay)
        };
        Check(WingedMotherAudioCatalog.EvVoxSwingShort == 743436529u, "EvVoxSwingShort uses creature-only wingedBroodBerserkerVoxSwingShort (743436529)");
        Check(WingedMotherAudioCatalog.EvVoxRoar == 1870027125u, "EvVoxRoar uses creature-only wingedBroodBerserkerVoxRoar (1870027125)");
        Check(WingedMotherAudioCatalog.EvVoxDeath == 18641765u, "EvVoxDeath uses creature-only wingedBroodBerserkerVoxDeath (18641765)");

        foreach (long g in nonWalkGuids)
        {
            Check(WingedMotherAudioCatalog.TryGetCues(g, out var cues) && cues != null && cues.Length > 0,
                $"audio cues present for action {g}");
            int prevMs = -1;
            if (cues != null)
            {
                foreach (var cue in cues)
                {
                    Check(cue.EventId != 0u && !string.IsNullOrWhiteSpace(cue.EventName), $"valid Wwise event on {g}");
                    Check(!bannedHumanoidAudioIds.Contains(cue.EventId), $"non-banned creature-only Wwise event {cue.EventId} on {g}");
                    Check(cue.Provenance == FeatureProvenance.ModSubstitution, $"cue provenance labeled ModSubstitution on {g}");
                    Check(cue.AtMs >= prevMs && cue.AtMs >= 0, $"cue timestamps monotonic on {g}");
                    prevMs = cue.AtMs;
                }
            }
        }
        foreach (var cue in WingedMotherAudioCatalog.IdleCues)
            Check(!bannedHumanoidAudioIds.Contains(cue.EventId), $"non-banned Wwise event {cue.EventId} on IdleCues");
        foreach (var cue in WingedMotherAudioCatalog.WalkCues)
            Check(!bannedHumanoidAudioIds.Contains(cue.EventId), $"non-banned Wwise event {cue.EventId} on WalkCues");
        foreach (var cue in WingedMotherAudioCatalog.PincerGrabMissCues)
            Check(!bannedHumanoidAudioIds.Contains(cue.EventId), $"non-banned Wwise event {cue.EventId} on PincerGrabMissCues");

        // Phase 44 Ruling 3 exact cue checks (122-take RMS + GLB kinematics verified):
        // SpawnParasitesAction == 6 cues (adds EvIncomingLarge @ 4470ms + EvWingFlapBig @ 4650ms for 4750..4783ms egg burst).
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.SpawnParasitesAction, out var eggCues);
        Check(eggCues != null && eggCues.Length == 6 &&
              eggCues[3].EventId == WingedMotherAudioCatalog.EvVoxRoar &&
              eggCues[4].AtMs == 4470 && eggCues[4].EventId == WingedMotherAudioCatalog.EvIncomingLarge &&
              eggCues[5].AtMs == 4650 && eggCues[5].EventId == WingedMotherAudioCatalog.EvWingFlapBig,
            "SpawnParasitesAction has exact 6 cues covering 4470ms EvIncomingLarge + 4650ms EvWingFlapBig egg-expulsion climax");

        // GapCloserAction shifts EvDivebomb 2300ms -> 1800ms (1080ms empirical median peak hits 2900ms landing).
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.GapCloserAction, out var gapCues);
        Check(gapCues != null && gapCues.Length == 3 &&
              gapCues[0].AtMs == 897 && gapCues[0].EventId == WingedMotherAudioCatalog.EvTakeOff1 &&
              gapCues[1].AtMs == 1800 && gapCues[1].EventId == WingedMotherAudioCatalog.EvDivebomb &&
              gapCues[2].AtMs == 2560 && gapCues[2].EventId == WingedMotherAudioCatalog.EvLandLarge,
            "GapCloserAction schedules EvDivebomb at 1800ms (not 2300ms) with TakeOff1@897ms and LandLarge@2560ms");

        // WingSlamAoeAction preserves verified leadMs EvLandLarge@2160ms and GLB f224-225 ground-collapse EvBodyfall@3373ms.
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.WingSlamAoeAction, out var slamCues);
        Check(slamCues != null && slamCues.Length == 3 &&
              slamCues[0].AtMs == 793 && slamCues[0].EventId == WingedMotherAudioCatalog.EvTakeOff2 &&
              slamCues[1].AtMs == 2160 && slamCues[1].EventId == WingedMotherAudioCatalog.EvLandLarge &&
              slamCues[2].AtMs == 3373 && slamCues[2].EventId == WingedMotherAudioCatalog.EvBodyfall,
            "WingSlamAoeAction preserves EvTakeOff2@793ms, EvLandLarge@2160ms, and EvBodyfall@3373ms");

        // LungeAndBiteAction replaces EvFsJump@817ms with forward-lunge telegraph EvVoxSwingShort@300ms + EvBite@607ms.
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.LungeAndBiteAction, out var lungeCues);
        Check(lungeCues != null && lungeCues.Length == 2 &&
              lungeCues[0].AtMs == 300 && lungeCues[0].EventId == WingedMotherAudioCatalog.EvVoxSwingShort &&
              lungeCues[1].AtMs == 607 && lungeCues[1].EventId == WingedMotherAudioCatalog.EvBite &&
              !lungeCues.Any(c => c.EventId == WingedMotherAudioCatalog.EvFsJump),
            "LungeAndBiteAction has EvVoxSwingShort@300ms + EvBite@607ms with zero EvFsJump");

        foreach (long hitGuid in new[]
        {
            WingedMotherCatalog.HitReactionBackHeavyAction,
            WingedMotherCatalog.HitReactionFrontHeavyAction,
            WingedMotherCatalog.HitReactionLeftHeavyAction,
            WingedMotherCatalog.HitReactionRightHeavyAction,
        })
        {
            WingedMotherAudioCatalog.TryGetCues(hitGuid, out var hitCues);
            Check(hitCues != null && hitCues.Length == 1 && hitCues[0].EventId == WingedMotherAudioCatalog.EvFsWalk,
                $"heavy hit reaction {hitGuid} has exact 1 cue (EvFsWalk recovery footfall only)");
        }

        // Dual-GUID mapping equivalence for 360FrenzyProjectile and PincerGrab (7 cues: EvVoxRoar@400ms + 5x EvKick + EvLandLarge@3560ms).
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.FrenzyNormalAction, out var frenzyNormal);
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.FrenzyProjectileAction, out var frenzyProjShipped);
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid, out var frenzyProjPrivate);
        Check(frenzyNormal.Length == 7 && frenzyProjShipped.Length == 7 && frenzyProjPrivate.Length == 7 &&
              frenzyNormal[0].AtMs == 400 && frenzyNormal[0].EventId == WingedMotherAudioCatalog.EvVoxRoar &&
              frenzyNormal[1].EventId == WingedMotherAudioCatalog.EvKick &&
              frenzyNormal[2].EventId == WingedMotherAudioCatalog.EvKick &&
              frenzyNormal[3].EventId == WingedMotherAudioCatalog.EvKick &&
              frenzyNormal[4].EventId == WingedMotherAudioCatalog.EvKick &&
              frenzyNormal[5].EventId == WingedMotherAudioCatalog.EvKick &&
              frenzyNormal[6].AtMs == 3560 && frenzyNormal[6].EventId == WingedMotherAudioCatalog.EvLandLarge,
            "all 3 stompAttack360 GUIDs share the 7-cue schedule (EvVoxRoar@400ms + 5x EvKick + EvLandLarge@3560ms)");

        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.PincerGrabAction, out var grabShipped);
        WingedMotherAudioCatalog.TryGetCues(WingedMotherCatalog.PrivatePincerGrabActionGuid, out var grabPrivate);
        Check(grabShipped.Length == 5 && grabPrivate.Length == 5, "shipped and private PincerGrab share 5-cue schedule");
        Check(WingedMotherAudioCatalog.PincerGrabMissCues.Length == 1 && WingedMotherAudioCatalog.PincerGrabMissCues[0].AtMs == 50,
            "PincerGrabMiss cue at 50ms present");

        // Walk footsteps (GenericMovementSoundsHandler emits no footsteps) vs idle wing flap.
        var walkCues = WingedMotherAudioCatalog.GetGroundMovementCues(isMoving: true);
        Check(walkCues.Length == 5 &&
              walkCues[0].AtMs == 20 && walkCues[1].AtMs == 900 && walkCues[2].AtMs == 1190 &&
              walkCues[3].AtMs == 1460 && walkCues[4].AtMs == 2100 &&
              walkCues.All(c => c.EventId == WingedMotherAudioCatalog.EvFsWalk && c.Provenance == FeatureProvenance.ModSubstitution),
            "walk has 5 EvFsWalk cues (20, 900, 1190, 1460, 2100ms) over 2.333s loop");
        Check(WingedMotherAudioCatalog.GetGroundMovementCues(isMoving: false).Length == 1 &&
              WingedMotherAudioCatalog.GetGroundMovementCues(isMoving: false)[0].EventId == WingedMotherAudioCatalog.EvWingFlapSoft,
            "idle has 900ms soft wing flap cue");

        // Scheduler firing, dedup, action change, invalid timestamps, Reset(), and loop wrap.
        var sched = new WingedMotherAudioScheduler();
        var due = new List<AudioCue>();

        sched.Advance(WingedMotherCatalog.ScreamAction, 1, float.NaN, due);
        Check(due.Count == 0, "scheduler ignores NaN actionTimeSec");
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, float.PositiveInfinity, due);
        Check(due.Count == 0, "scheduler ignores +Infinity actionTimeSec");
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, float.NegativeInfinity, due);
        Check(due.Count == 0, "scheduler ignores -Infinity actionTimeSec");
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, -0.5f, due);
        Check(due.Count == 0, "scheduler ignores negative actionTimeSec");

        sched.Advance(WingedMotherCatalog.ScreamAction, 1, 0.50f, due);
        Check(due.Count == 0, "scream cue does not fire before 767ms");
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, 0.77f, due);
        Check(due.Count == 1 && due[0].EventId == WingedMotherAudioCatalog.EvPoisonScream, "scream cue fires at 767ms");
        // R6-L2: minor rollback jitter (< 0.05s backwards) must NOT reset _firedMask or double-fire!
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, 0.75f, due);
        Check(due.Count == 0, "minor <0.05s rollback jitter does not reset firedMask");
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, 0.78f, due);
        Check(due.Count == 0, "recovering after <0.05s jitter does not double-fire scream cue");
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, 1.50f, due);
        Check(due.Count == 0, "scream cue does not double-fire in same cast");
        // R6-L2: switching to an unknown action resets cursor cleanly so returning to same (actionGuid, castKey) re-arms!
        sched.Advance(999999L, 99, 0.20f, due);
        Check(due.Count == 0, "unknown action emits 0 cues and advances cursor");
        sched.Advance(WingedMotherCatalog.ScreamAction, 1, 0.80f, due);
        Check(due.Count == 1, "returning from unknown action re-arms scream cue cleanly (no stale state)");
        sched.Advance(WingedMotherCatalog.ScreamAction, 2, 0.80f, due);
        Check(due.Count == 1, "new castKey re-arms scream cue");

        sched.Reset();
        sched.Advance(WingedMotherCatalog.ScreamAction, 2, 0.80f, due);
        Check(due.Count == 1, "Reset re-arms same (actionGuid, castKey)");

        // Idle loop wrap test.
        sched.AdvanceWithCues(WingedMotherCatalog.GroundMovement, 1, 0.95f, WingedMotherAudioCatalog.IdleCues, due);
        Check(due.Count == 1 && due[0].EventId == WingedMotherAudioCatalog.EvWingFlapSoft, "idle cycle 1 fires at 0.95s");
        sched.AdvanceWithCues(WingedMotherCatalog.GroundMovement, 1, 1.40f, WingedMotherAudioCatalog.IdleCues, due);
        Check(due.Count == 0, "idle cycle 1 does not repeat before wrap");
        sched.AdvanceWithCues(WingedMotherCatalog.GroundMovement, 1, 0.05f, WingedMotherAudioCatalog.IdleCues, due);
        Check(due.Count == 0, "idle wrap resets without premature fire");
        sched.AdvanceWithCues(WingedMotherCatalog.GroundMovement, 1, 0.92f, WingedMotherAudioCatalog.IdleCues, due);
        Check(due.Count == 1, "idle cycle 2 fires cleanly after wrap");

        // Phase 44 Ruling 3: walk (~GroundMovement) <-> idle (GroundMovement) transitions with identical castKey never collide in _firedMask.
        long walkKey = ~WingedMotherCatalog.GroundMovement;
        Check(walkKey != WingedMotherCatalog.GroundMovement, "synthetic WalkAudioKey (~GroundMovement) is distinct from GroundMovement");
        sched.AdvanceWithCues(walkKey, 1, 0.03f, WingedMotherAudioCatalog.WalkCues, due);
        Check(due.Count == 1 && due[0].AtMs == 20 && due[0].EventId == WingedMotherAudioCatalog.EvFsWalk,
            "switching from idle (castKey=1) to walk (~GroundMovement, castKey=1) immediately fires 20ms footstep");
        sched.AdvanceWithCues(walkKey, 1, 0.95f, WingedMotherAudioCatalog.WalkCues, due);
        Check(due.Count == 1 && due[0].AtMs == 900, "walk continues cleanly to 900ms footstep");
        sched.AdvanceWithCues(WingedMotherCatalog.GroundMovement, 1, 0.95f, WingedMotherAudioCatalog.IdleCues, due);
        Check(due.Count == 1 && due[0].EventId == WingedMotherAudioCatalog.EvWingFlapSoft,
            "switching back from walk to idle (same castKey=1, same timestamp=0.95s) resets _firedMask and fires idle flap");
        sched.AdvanceWithCues(walkKey, 1, 0.03f, WingedMotherAudioCatalog.WalkCues, due);
        Check(due.Count == 1 && due[0].AtMs == 20, "returning to walk re-arms 20ms footstep without collision");
        sched.AdvanceWithCues(walkKey, 1, 2.20f, WingedMotherAudioCatalog.WalkCues, due);
        Check(due.Count == 4 && due[0].AtMs == 900 && due[3].AtMs == 2100, "remaining 4 walk footsteps fire across 2.333s loop");
        sched.AdvanceWithCues(walkKey, 1, 0.03f, WingedMotherAudioCatalog.WalkCues, due);
        Check(due.Count == 1 && due[0].AtMs == 20, "walk loop wrap re-arms 20ms footstep cleanly");

        // Run-4 polish: WingedMotherGroundMotionTracker hysteresis & post-attack reset tests.
        var motion = new WingedMotherGroundMotionTracker();
        // First sample establishes anchor without reporting movement.
        Check(!motion.ObserveGroundPosition(10.0f, 20.0f, 0.016f), "ground motion first sample anchors without false walk");
        // Sub-interval samples preserve current state.
        Check(!motion.ObserveGroundPosition(10.01f, 20.0f, 0.02f), "ground motion waits for sampleInterval before classifying");
        // Clear walk speed (1.5 m/s over 0.06s = 0.09m > 0.40 m/s enter threshold) enters walk.
        Check(motion.ObserveGroundPosition(10.10f, 20.0f, 0.04f), "ground motion enters walking above 0.40 m/s");
        // Speed inside hysteresis band (0.30 m/s: 0.018m / 0.06s) stays walking (no oscillation!).
        Check(motion.ObserveGroundPosition(10.118f, 20.0f, 0.06f), "ground motion holds walking inside 0.20..0.40 m/s hysteresis band");
        // Paused frame (dt == 0) preserves state without collapsing speed.
        Check(motion.ObserveGroundPosition(10.118f, 20.0f, 0.0f), "ground motion ignores zero dt while paused");
        // NaN / Infinity inputs are safely ignored.
        Check(motion.ObserveGroundPosition(float.NaN, 20.0f, 0.06f), "ground motion ignores NaN position");
        Check(motion.ObserveGroundPosition(10.118f, float.PositiveInfinity, 0.06f), "ground motion ignores Infinity position");
        // Stopping (< 0.20 m/s: 0.002m / 0.06s = 0.033 m/s) exits walk cleanly.
        Check(!motion.ObserveGroundPosition(10.120f, 20.0f, 0.06f), "ground motion exits walking below 0.20 m/s");
        // Speed inside hysteresis band (0.30 m/s) while idle stays idle (no false entry!).
        Check(!motion.ObserveGroundPosition(10.138f, 20.0f, 0.06f), "ground motion stays idle inside 0.20..0.40 m/s hysteresis band");
        // Post-attack displacement regression: Reset() after leaving GroundMovement prevents stale pre-attack position
        // from triggering a false walk footstep on frame 1 of recovery even after jumping 15 meters!
        motion.ObserveGroundPosition(10.30f, 20.0f, 0.06f);
        Check(motion.IsMoving, "ground motion confirmed walking before attack");
        motion.Reset();
        Check(!motion.IsMoving, "ground motion Reset clears moving flag on leaving GroundMovement");
        Check(!motion.ObserveGroundPosition(25.30f, 20.0f, 0.06f), "first frame after 15m gap_closer does NOT falsely trigger walk");
        Check(!motion.ObserveGroundPosition(25.30f, 20.0f, 0.06f), "standing still after gap_closer remains idle");
    }

    private static void TestHotkeyPolicyAndDetector()
    {
        var (n1, vk1, fb1) = WingedMotherHotkeyPolicy.NormalizeHotkey("f7");
        Check(n1 == "F7" && vk1 == 0x76 && !fb1, "parses F7 cleanly");
        var (n2, vk2, fb2) = WingedMotherHotkeyPolicy.NormalizeHotkey("0x75");
        Check(n2 == "0x75" && vk2 == 0x75 && !fb2, "parses hex VK cleanly");
        var (n3, vk3, fb3) = WingedMotherHotkeyPolicy.NormalizeHotkey("invalid-key");
        Check(n3 == "F7" && vk3 == 0x76 && fb3, "invalid key falls back to F7");

        // TryParseVirtualKey boundaries.
        Check(!WingedMotherHotkeyPolicy.TryParseVirtualKey(null, out _, out _), "null hotkey rejected");
        Check(!WingedMotherHotkeyPolicy.TryParseVirtualKey("", out _, out _), "empty hotkey rejected");
        Check(!WingedMotherHotkeyPolicy.TryParseVirtualKey("   ", out _, out _), "whitespace hotkey rejected");
        Check(!WingedMotherHotkeyPolicy.TryParseVirtualKey("0x07", out _, out _), "hex VK 0x07 below min rejected");
        Check(WingedMotherHotkeyPolicy.TryParseVirtualKey("0x08", out string bMin, out int vkMin) && bMin == "0x08" && vkMin == 0x08, "hex VK 0x08 min accepted");
        Check(WingedMotherHotkeyPolicy.TryParseVirtualKey("0xFE", out string bMax, out int vkMax) && bMax == "0xFE" && vkMax == 0xFE, "hex VK 0xFE max accepted");
        Check(!WingedMotherHotkeyPolicy.TryParseVirtualKey("0xFF", out _, out _), "hex VK 0xFF above max rejected");
        Check(WingedMotherHotkeyPolicy.TryParseVirtualKey("a", out string chA, out int vkA) && chA == "A" && vkA == 'A', "single letter 'a' accepted");
        Check(WingedMotherHotkeyPolicy.TryParseVirtualKey("0", out string ch0, out int vk0) && ch0 == "0" && vk0 == '0', "single digit '0' accepted");

        // Invalid constructor cooldowns fall back safely to default 1.0s.
        var detBadCd = new WingedMotherHotkeyDetector(double.NaN);
        Check(detBadCd.Evaluate(true, true, false, false, false, 1.0) == HotkeyCommand.StartOrRetry, "NaN cooldown detector fires initially");
        detBadCd.Evaluate(true, false, false, false, false, 1.1);
        Check(detBadCd.Evaluate(true, true, false, false, false, 1.5) == HotkeyCommand.None, "NaN cooldown fell back to 1.0s default");

        var detNegCd = new WingedMotherHotkeyDetector(-2.0);
        Check(detNegCd.Evaluate(true, true, false, false, false, 1.0) == HotkeyCommand.StartOrRetry, "negative cooldown detector fires initially");
        detNegCd.Evaluate(true, false, false, false, false, 1.1);
        Check(detNegCd.Evaluate(true, true, false, false, false, 1.5) == HotkeyCommand.None, "negative cooldown fell back to 1.0s default");

        var det = new WingedMotherHotkeyDetector(1.0);
        // Unfocused & NaN nowSec blocked.
        Check(det.Evaluate(false, true, false, false, false, 1.0) == HotkeyCommand.None, "unfocused key ignored");
        det.Evaluate(true, false, false, false, false, 1.2);
        Check(det.Evaluate(true, true, false, false, false, double.NaN) == HotkeyCommand.None, "focused NaN nowSec ignored");
        det.Evaluate(true, false, false, false, false, 1.5);

        // Ctrl+F7 / Alt+F7 / Ctrl+Shift+F7 blocked.
        Check(det.Evaluate(true, true, true, false, false, 2.0) == HotkeyCommand.None, "Ctrl+F7 ignored");
        det.Evaluate(true, false, false, false, false, 2.1);
        Check(det.Evaluate(true, true, false, true, false, 3.0) == HotkeyCommand.None, "Alt+F7 ignored");
        det.Evaluate(true, false, false, false, false, 3.1);
        Check(det.Evaluate(true, true, true, false, true, 4.0) == HotkeyCommand.None, "Ctrl+Shift+F7 ignored");

        // Bare F7 rising edge fires StartOrRetry once.
        Check(det.Evaluate(true, false, false, false, false, 4.5) == HotkeyCommand.None, "release settles latch");
        Check(det.Evaluate(true, true, false, false, false, 5.0) == HotkeyCommand.StartOrRetry, "bare F7 fires StartOrRetry");
        Check(det.Evaluate(true, true, false, false, false, 5.1) == HotkeyCommand.None, "held bare F7 does not re-fire");

        // M-2 / LOW-1 regression: holding bare F7 past cooldown and pressing Shift MUST NOT synthesize phantom Abort!
        Check(det.Evaluate(true, true, false, false, true, 6.5) == HotkeyCommand.None,
            "pressing Shift while F7 already held does not fire phantom Abort");

        // Cooldown blocks rapid re-press (<1.0s).
        Check(det.Evaluate(true, false, false, false, false, 6.6) == HotkeyCommand.None, "release");
        Check(det.Evaluate(true, true, false, false, true, 7.0) == HotkeyCommand.Abort, "fresh Shift+F7 after cooldown fires Abort");
        Check(det.Evaluate(true, true, false, false, true, 7.1) == HotkeyCommand.None, "held Shift+F7 does not re-fire");

        // M-2 / LOW-1 regression: releasing Shift before F7 (even after 1.0s cooldown!) MUST NOT synthesize phantom StartOrRetry!
        Check(det.Evaluate(true, true, false, false, false, 8.5) == HotkeyCommand.None,
            "releasing Shift before F7 does not fire phantom StartOrRetry");

        // Releasing F7 then pressing Shift+F7 within cooldown vs after cooldown.
        det.Evaluate(true, false, false, false, false, 8.6);
        Check(det.Evaluate(true, true, false, false, false, 8.7) == HotkeyCommand.StartOrRetry, "fresh bare F7 fires after physical release");
        det.Evaluate(true, false, false, false, false, 8.8);
        Check(det.Evaluate(true, true, false, false, true, 9.2) == HotkeyCommand.None, "Shift+F7 inside 1.0s cooldown blocked");

        // Clock regression does not lock out forever; Reset clears cooldown AND latches held key (no phantom trigger across reset!).
        det.Evaluate(true, false, false, false, false, 9.3);
        Check(det.Evaluate(true, true, false, false, false, 1.0) == HotkeyCommand.StartOrRetry, "clock regression does not permanently jam detector");
        det.Reset();
        Check(det.Evaluate(true, true, false, false, false, 1.05) == HotkeyCommand.None, "holding F7 across Reset() does NOT fire phantom StartOrRetry");
        Check(det.Evaluate(true, false, false, false, false, 1.06) == HotkeyCommand.None, "release after Reset clears held latch");
        Check(det.Evaluate(true, true, false, false, false, 1.07) == HotkeyCommand.StartOrRetry, "fresh F7 press immediately after Reset fires (cooldown cleared)");

        // R2-L2 regression: alt-tab / menu-close focus gain while holding F7 (or Shift+F7) MUST NOT synthesize a phantom edge!
        Check(det.Evaluate(false, true, false, false, false, 10.0) == HotkeyCommand.None, "lost focus while F7 held");
        Check(det.Evaluate(true, true, false, false, false, 10.5) == HotkeyCommand.None, "regained focus while F7 still held does NOT fire phantom StartOrRetry");
        Check(det.Evaluate(true, true, false, false, false, 12.0) == HotkeyCommand.None, "continuing to hold F7 after focus regain still does not fire");
        Check(det.Evaluate(true, false, false, false, false, 12.1) == HotkeyCommand.None, "release F7 clears latch");
        Check(det.Evaluate(true, true, false, false, false, 12.2) == HotkeyCommand.StartOrRetry, "fresh F7 press after focus regain + release fires cleanly");

        Check(det.Evaluate(false, true, false, false, true, 15.0) == HotkeyCommand.None, "lost focus while Shift+F7 held");
        Check(det.Evaluate(true, true, false, false, true, 15.5) == HotkeyCommand.None, "regained focus while Shift+F7 held does NOT fire phantom Abort");
    }

    private static void TestPropertyAndFuzzSuite()
    {
        var sw = Stopwatch.StartNew();
        var rng = new Random(1752026);

        FuzzEncounterStateMachine(rng);
        FuzzSummonTrackers(rng);
        FuzzBoulderScatter(rng);
        FuzzAudioScheduler(rng);
        FuzzHotkeyDetector(rng);
        FuzzScalingAndRotationMath(rng);

        sw.Stop();
        Console.WriteLine($"WingedMotherTests fuzz suite (15,000 randomized steps, seed=1752026) completed in {sw.ElapsedMilliseconds} ms");
    }

    private static void FuzzEncounterStateMachine(Random rng)
    {
        var sm = new WingedMotherEncounterStateMachine();
        var settledIds = new HashSet<int>();
        int prevEncounterId = 0;
        int violations = 0;
        int victories = 0, defeats = 0, disengages = 0, aborts = 0, resets = 0, spawnFails = 0;

        for (int step = 0; step < 3000; ++step)
        {
            int op = rng.Next(100);
            if (op < 2)
            {
                sm.ResetAll();
                settledIds.Clear();
                prevEncounterId = 0;
                resets++;
                if (sm.State != EncounterState.Idle || sm.EncounterId != 0 || sm.RewardSettled || sm.RoundCount != 0)
                    violations++;
                continue;
            }

            if (sm.NeedsCleanup && rng.Next(100) < 80)
            {
                sm.CompleteCleanup();
                if (sm.State != EncounterState.Idle || sm.BossEntityRaw != 0UL)
                    violations++;
            }
            else if (sm.State == EncounterState.Idle && op < 75)
            {
                bool offline = rng.Next(100) < 92;
                bool assets = rng.Next(100) < 92;
                bool hero = rng.Next(100) < 92;
                bool crucible = rng.Next(100) < 6;
                bool realBoss = rng.Next(100) < 6;
                EncounterState before = sm.State;
                bool started = sm.TryBeginStart(offline, assets, hero, crucible, realBoss, out _);
                bool shouldStart = offline && assets && hero && !crucible && !realBoss && before == EncounterState.Idle;
                if (started != shouldStart) violations++;
                if (started && (sm.State != EncounterState.Spawning || sm.EncounterId <= prevEncounterId || sm.RewardSettled))
                    violations++;
            }
            else if (sm.State == EncounterState.Spawning && op < 80)
            {
                if (rng.Next(100) < 15)
                {
                    int beforeRounds = sm.RoundCount;
                    sm.MarkSpawnFailed("fuzz-fail");
                    spawnFails++;
                    if (sm.State != EncounterState.Idle || sm.RoundCount != beforeRounds || sm.RewardSettled)
                        violations++;
                }
                else
                {
                    ulong bossRaw = rng.Next(100) < 10 ? 0UL : (ulong)(step + 1);
                    EncounterState before = sm.State;
                    bool spawned = sm.MarkBossSpawned(bossRaw, step);
                    if (spawned != (before == EncounterState.Spawning && bossRaw != 0UL)) violations++;
                }
            }
            else if (op < 88)
            {
                bool bossAlive = rng.Next(100) < 60;
                bool heroAlive = rng.Next(100) < 85;
                float maxDist = rng.Next(100) < 10 ? float.NaN : (rng.Next(100) < 10 ? 0.5f : 45f);
                float distSq = rng.Next(100) switch
                {
                    < 6 => float.NaN,
                    < 12 => -5f,
                    < 22 => 2500f,
                    _ => (float)(rng.NextDouble() * 2025.0),
                };
                bool teleport = rng.Next(100) < 8;
                bool culled = rng.Next(100) < 8;
                bool verified = rng.Next(100) < 70;

                EncounterState before = sm.State;
                bool settledBefore = sm.RewardSettled;
                EncounterTransition tr = sm.EvaluateActiveTick(bossAlive, heroAlive, distSq, maxDist, teleport, culled, verified);

                if (before != EncounterState.Active)
                {
                    if (tr != EncounterTransition.None) violations++;
                }
                else
                {
                    float effMax = float.IsFinite(maxDist) && maxDist > 1.0f ? maxDist : WingedMotherCatalog.DefaultDisengageDistanceMeters;
                    bool outOfRange = !float.IsFinite(distSq) || distSq < 0f || distSq > effMax * effMax;

                    if (!heroAlive)
                    {
                        defeats++;
                        if (tr != EncounterTransition.CleanupPlayerDefeated || sm.RewardSettled) violations++;
                    }
                    else if (teleport || culled || outOfRange)
                    {
                        disengages++;
                        if (tr != EncounterTransition.CleanupDisengaged || sm.RewardSettled) violations++;
                    }
                    else if (!bossAlive && verified && !settledBefore)
                    {
                        victories++;
                        if (tr != EncounterTransition.VictorySettleReward || !sm.RewardSettled || !settledIds.Add(sm.EncounterId))
                            violations++;
                    }
                    else
                    {
                        if (tr != EncounterTransition.None) violations++;
                    }
                }
            }
            else
            {
                EncounterState before = sm.State;
                bool aborted = sm.RequestAbort("fuzz-abort");
                if (aborted != (before == EncounterState.Spawning || before == EncounterState.Active)) violations++;
                if (aborted)
                {
                    aborts++;
                    if (sm.State != EncounterState.Aborted || sm.RewardSettled) violations++;
                }
            }

            if (sm.EncounterId < prevEncounterId) violations++;
            prevEncounterId = sm.EncounterId;
            if (sm.State is EncounterState.Spawning or EncounterState.PlayerDefeated or EncounterState.Disengaged or EncounterState.Aborted)
            {
                if (sm.RewardSettled) violations++;
            }
        }

        Check(violations == 0, $"EncounterStateMachine 3000-step fuzz: 0 invariant violations (violations={violations})");
        Check(victories > 20 && defeats > 20 && disengages > 20 && aborts > 10 && resets > 5 && spawnFails > 5,
            $"EncounterStateMachine fuzz exercised all paths (V={victories} D={defeats} Dis={disengages} Ab={aborts} R={resets} SF={spawnFails})");
    }

    private static void FuzzSummonTrackers(Random rng)
    {
        var egg = new EggLayTracker();
        var scream = new ScreamTracker();
        var screamInt = new ScreamInterruptTracker();

        int eggViolations = 0, screamViolations = 0, intViolations = 0;
        int eggTriggers = 0, eggCapSkips = 0, screamCommits = 0, screamRollbacks = 0, screamInterrupts = 0;

        // 1. EggLayTracker fuzz across forward casts, rollbacks right around 4.767s, interruptions, and cap boundaries.
        int castId = 1;
        int frame = 100;
        double timeSec = 4.30;
        int monotonicSpawnsThisCast = 0;
        bool hadRollbackThisCast = false;

        for (int step = 0; step < 3000; ++step)
        {
            int mode = rng.Next(100);
            if (mode < 3)
            {
                // Interrupt / switch action
                long nextAction = rng.Next(2) == 0 ? WingedMotherCatalog.HitReactionFrontHeavyAction : WingedMotherCatalog.ClawSwipeRightAction;
                egg.NotifyActionChanged(nextAction, ++castId, timeSec, frame + 1);
                castId++;
                frame += 5;
                timeSec = rng.Next(4) == 0 ? 4.20 : 4.55;
                monotonicSpawnsThisCast = 0;
                hadRollbackThisCast = false;
                continue;
            }

            if (mode < 15 && frame > 10)
            {
                // Quantum rollback by 1..8 frames (including across 4.767s!)
                int back = rng.Next(1, 9);
                frame = Math.Max(1, frame - back);
                timeSec = Math.Max(0.0, timeSec - back * 0.025);
                hadRollbackThisCast = true;
            }
            else
            {
                frame++;
            }

            double dt = 0.008 + rng.NextDouble() * 0.042;
            int live = rng.Next(0, 6);
            int maxCap = rng.Next(0, 7);
            int perCast = rng.Next(0, 5);

            bool triggered = egg.ShouldTriggerEggLay(castId, timeSec, dt, frame, live, maxCap, perCast, out int spawnCount, out bool skippedAtCap);
            bool crossed = timeSec < WingedMotherCatalog.EggLayDetachTimeSec && (timeSec + dt) >= WingedMotherCatalog.EggLayDetachTimeSec;

            if (triggered)
            {
                eggTriggers++;
                monotonicSpawnsThisCast++;
                if (!crossed || skippedAtCap || spawnCount <= 0 || spawnCount > perCast || spawnCount > Math.Max(0, maxCap - live))
                    eggViolations++;
                if (!hadRollbackThisCast && monotonicSpawnsThisCast > 1)
                    eggViolations++;
            }
            else if (skippedAtCap)
            {
                eggCapSkips++;
                if (!crossed || spawnCount != 0 || maxCap <= 0 || perCast <= 0 || live < maxCap)
                    eggViolations++;
            }

            timeSec += dt;
            if (timeSec > 5.05)
            {
                egg.NotifyActionChanged(WingedMotherCatalog.GroundMovement, ++castId, timeSec, frame + 1);
                castId++;
                frame += 2;
                timeSec = rng.Next(4) == 0 ? 4.20 : 4.55;
                monotonicSpawnsThisCast = 0;
                hadRollbackThisCast = false;
            }
        }

        // 2. ScreamTracker rollback fuzz with exact frame-list oracle.
        var oracleFrames = new List<int>();
        int sCast = 1;
        int sFrame = 500;
        for (int step = 0; step < 3000; ++step)
        {
            if (rng.Next(100) < 8)
            {
                sCast++;
                sFrame += 20;
                oracleFrames.Clear();
            }
            else if (rng.Next(100) < 25)
            {
                sFrame = Math.Max(1, sFrame - rng.Next(1, 9));
                screamRollbacks++;
            }
            else
            {
                sFrame += rng.Next(1, 5);
            }

            int live = rng.Next(0, 6);
            int maxCap = rng.Next(0, 7);
            int maxPerCast = rng.Next(0, 5);

            for (int i = oracleFrames.Count - 1; i >= 0; --i)
                if (oracleFrames[i] >= sFrame) oracleFrames.RemoveAt(i);

            bool expectedCan = maxCap > 0 && live < maxCap && maxPerCast > 0 && oracleFrames.Count < maxPerCast;
            bool actualCan = scream.CanConsumeScreamSpawn(sCast, sFrame, live, maxCap, maxPerCast, out _);
            if (actualCan != expectedCan) screamViolations++;
            if (scream.SpawnedThisCast != oracleFrames.Count) screamViolations++;

            if (actualCan && rng.Next(100) < 75)
            {
                scream.CommitScreamSpawn(sCast, sFrame);
                oracleFrames.Add(sFrame);
                screamCommits++;
                if (scream.SpawnedThisCast != oracleFrames.Count || scream.SpawnedThisCast > maxPerCast)
                    screamViolations++;
            }
        }

        // 3. ScreamInterruptTracker oracle fuzz.
        int oTrackedCast = -1;
        double oLastTime = 0.0;
        int oSpawns = 0;
        int curActionCast = 1;
        for (int step = 0; step < 3000; ++step)
        {
            bool stayScream = oTrackedCast >= 0 && rng.Next(100) < 55;
            long actionGuid;
            int cId;
            double actTime;
            int passedSpawns;

            if (stayScream)
            {
                actionGuid = WingedMotherCatalog.ScreamAction;
                cId = oTrackedCast;
                actTime = rng.Next(100) < 8 ? double.NaN : oLastTime + rng.NextDouble() * 0.6;
                passedSpawns = oSpawns + (rng.Next(100) < 20 ? 1 : 0);
            }
            else
            {
                bool nextIsScream = rng.Next(100) < 40;
                actionGuid = nextIsScream ? WingedMotherCatalog.ScreamAction : WingedMotherCatalog.ClawSwipeRightAction;
                cId = ++curActionCast;
                actTime = rng.Next(100) < 8 ? double.NaN : rng.NextDouble() * 2.5;
                passedSpawns = oTrackedCast >= 0 ? oSpawns + (rng.Next(100) < 15 ? 1 : 0) : rng.Next(0, 2);
            }

            bool expectedInt = false;
            bool hadTracked = oTrackedCast >= 0;
            int clampedPassed = Math.Max(0, passedSpawns);
            if (hadTracked)
            {
                int finalTracked = Math.Max(oSpawns, clampedPassed);
                if (actionGuid != WingedMotherCatalog.ScreamAction || cId != oTrackedCast)
                {
                    if (finalTracked == 0 && double.IsFinite(oLastTime) && oLastTime >= 0.0 && oLastTime < WingedMotherCatalog.ScreamApplyEffectEndSec)
                        expectedInt = true;
                    oTrackedCast = -1;
                    oLastTime = 0.0;
                    oSpawns = 0;
                }
                else
                {
                    oSpawns = finalTracked;
                    if (double.IsFinite(actTime) && actTime >= 0.0) oLastTime = actTime;
                }
            }
            if (actionGuid == WingedMotherCatalog.ScreamAction && cId >= 0 && oTrackedCast != cId)
            {
                oTrackedCast = cId;
                oLastTime = double.IsFinite(actTime) && actTime >= 0.0 ? actTime : 0.0;
                oSpawns = hadTracked ? 0 : clampedPassed;
            }

            screamInt.ObserveVerifiedAction(actionGuid, cId, actTime, passedSpawns, out bool actualInt);
            if (actualInt != expectedInt || screamInt.TrackedCastId != oTrackedCast)
                intViolations++;
            if (actualInt) screamInterrupts++;
        }

        Check(eggViolations == 0 && eggTriggers > 20 && eggCapSkips > 5,
            $"EggLayTracker 3000-step rollback fuzz: 0 violations (triggers={eggTriggers} capSkips={eggCapSkips})");
        Check(screamViolations == 0 && screamCommits > 100 && screamRollbacks > 100,
            $"ScreamTracker 3000-step rollback fuzz: 0 violations (commits={screamCommits} rollbacks={screamRollbacks})");
        Check(intViolations == 0 && screamInterrupts > 50,
            $"ScreamInterruptTracker 3000-step fuzz: 0 violations (interrupts={screamInterrupts})");
    }

    private static void FuzzBoulderScatter(Random rng)
    {
        var scatter = new FrenzyBoulderScatterPolicy();
        var oracle = new List<(int Frame, double X, double Z)>();
        int activeCast = -1;
        int curCast = 1;
        int curFrame = 100;
        int violations = 0;
        int prunes = 0, records = 0;

        for (int step = 0; step < 2000; ++step)
        {
            int op = rng.Next(100);
            if (op < 3)
            {
                scatter.Reset();
                oracle.Clear();
                activeCast = -1;
                continue;
            }
            if (op < 10)
            {
                curCast++;
                curFrame += 10;
            }
            else if (op < 30)
            {
                curFrame = Math.Max(1, curFrame - rng.Next(0, 12));
                scatter.PruneForFrame(curCast, curFrame);
                if (curCast != activeCast)
                {
                    activeCast = curCast;
                    oracle.Clear();
                }
                else
                {
                    for (int i = oracle.Count - 1; i >= 0; --i)
                        if (oracle[i].Frame >= curFrame) oracle.RemoveAt(i);
                }
                prunes++;
            }
            else
            {
                curFrame += rng.Next(1, 7);
            }

            double x = rng.Next(100) < 5 ? double.NaN : (rng.NextDouble() * 30.0 - 15.0);
            double z = rng.Next(100) < 5 ? double.PositiveInfinity : (rng.NextDouble() * 30.0 - 15.0);
            double spacing = rng.Next(100) < 5 ? -1.0 : 3.0;

            bool expectedClear;
            if (!double.IsFinite(x) || !double.IsFinite(z) || !double.IsFinite(spacing) || spacing < 0.0)
            {
                expectedClear = false;
            }
            else if (curCast != activeCast || oracle.Count == 0)
            {
                expectedClear = true;
            }
            else
            {
                expectedClear = true;
                double minSq = spacing * spacing;
                foreach (var s in oracle)
                {
                    double dx = x - s.X;
                    double dz = z - s.Z;
                    if (dx * dx + dz * dz < minSq) { expectedClear = false; break; }
                }
            }

            bool actualClear = scatter.IsClearOfRecent(curCast, x, z, spacing);
            if (actualClear != expectedClear) violations++;

            if (rng.Next(100) < 55)
            {
                scatter.RecordSample(curCast, x, z, curFrame);
                if (double.IsFinite(x) && double.IsFinite(z))
                {
                    if (curCast != activeCast)
                    {
                        activeCast = curCast;
                        oracle.Clear();
                    }
                    if (oracle.Count >= FrenzyBoulderScatterPolicy.MaxRecordedSamples)
                        oracle.RemoveAt(0);
                    oracle.Add((curFrame, x, z));
                    records++;
                }
            }

            int expectedCount = curCast == activeCast ? oracle.Count : 0;
            if (scatter.GetSampleCountForCast(curCast) != expectedCount || expectedCount > FrenzyBoulderScatterPolicy.MaxRecordedSamples)
                violations++;
        }

        Check(violations == 0 && prunes > 100 && records > 500,
            $"FrenzyBoulderScatterPolicy 2000-step rollback fuzz: 0 violations (prunes={prunes} records={records})");
    }

    private static void FuzzAudioScheduler(Random rng)
    {
        var actions = new List<long>();
        actions.AddRange(WingedMotherCatalog.AllAiActionGuids);
        actions.AddRange(WingedMotherCatalog.AllBodyReactionActionGuids);
        actions.Add(WingedMotherCatalog.PrivateFrenzyProjectileActionGuid);
        actions.Add(WingedMotherCatalog.PrivatePincerGrabActionGuid);
        actions.Add(WingedMotherCatalog.GroundMovement);
        actions.Add(999991L);
        actions.Add(999992L);

        var sched = new WingedMotherAudioScheduler();
        var due = new List<AudioCue>(8);
        var firedInMonotonicCast = new HashSet<int>();

        long curAction = actions[0];
        int curCast = 1;
        float curTime = 0f;
        int violations = 0;
        int totalCuesFired = 0;

        for (int step = 0; step < 3000; ++step)
        {
            int op = rng.Next(100);
            if (op < 3)
            {
                sched.Reset();
                firedInMonotonicCast.Clear();
                curTime = 0f;
                continue;
            }
            if (op < 16)
            {
                curAction = actions[rng.Next(actions.Count)];
                curCast++;
                curTime = 0f;
                firedInMonotonicCast.Clear();
            }
            else if (op < 22)
            {
                // Invalid timestamp must emit 0 cues.
                float bad = rng.Next(4) switch { 0 => float.NaN, 1 => float.PositiveInfinity, 2 => float.NegativeInfinity, _ => -0.5f };
                sched.Advance(curAction, curCast, bad, due);
                if (due.Count != 0) violations++;
                continue;
            }
            else if (op < 30)
            {
                // Minor <0.05s rollback jitter must NOT reset firedMask.
                curTime = Math.Max(0f, curTime - (float)(rng.NextDouble() * 0.04));
            }
            else if (op < 35 && curTime > 0.2f)
            {
                // Loop wrap (>0.05s backwards) intentionally re-arms.
                curTime = 0.01f;
                firedInMonotonicCast.Clear();
            }
            else
            {
                curTime += (float)(0.02 + rng.NextDouble() * 0.35);
            }

            if (curAction == WingedMotherCatalog.GroundMovement)
            {
                // Phase 44 Ruling 3: walk uses distinct synthetic key ~GroundMovement with 5-cue WalkCues over 2.333s loop.
                sched.AdvanceWithCues(~curAction, curCast, curTime, WingedMotherAudioCatalog.GetGroundMovementCues(isMoving: true), due);
            }
            else
            {
                sched.Advance(curAction, curCast, curTime, due);
            }
            foreach (var cue in due)
            {
                totalCuesFired++;
                if (cue.EventId == 0u || cue.Provenance != FeatureProvenance.ModSubstitution || cue.AtSec > curTime + 1e-5f)
                    violations++;
                // Check dedup within monotonic cast (pair AtMs + EventId index)
                int key = cue.AtMs * 31 ^ (int)cue.EventId;
                if (!firedInMonotonicCast.Add(key))
                    violations++;
            }
        }

        Check(violations == 0 && totalCuesFired > 200,
            $"WingedMotherAudioScheduler 3000-step fuzz: 0 violations (cuesFired={totalCuesFired})");
    }

    private static void FuzzHotkeyDetector(Random rng)
    {
        const double cd = 1.0;
        var det = new WingedMotherHotkeyDetector(cd);

        bool oWasFocused = true;
        bool oWasKeyDown = false;
        double oLastTrigger = double.NaN;
        double now = 0.0;
        int violations = 0;
        int startCount = 0, abortCount = 0;

        for (int step = 0; step < 3000; ++step)
        {
            if (rng.Next(100) < 4)
            {
                det.Reset();
                oWasFocused = false;
                oWasKeyDown = false;
                oLastTrigger = double.NaN;
                continue;
            }

            bool focused = rng.Next(100) < 82;
            bool keyDown = rng.Next(100) < 45;
            bool ctrl = rng.Next(100) < 12;
            bool alt = rng.Next(100) < 12;
            bool shift = rng.Next(100) < 35;

            double evalNow;
            int timeOp = rng.Next(100);
            if (timeOp < 4)
            {
                evalNow = double.NaN;
            }
            else if (timeOp < 6)
            {
                now = Math.Max(0.0, now - 5.0);
                evalNow = now;
            }
            else
            {
                now += rng.NextDouble() * 0.6;
                evalNow = now;
            }

            HotkeyCommand expected;
            if (!focused)
            {
                oWasFocused = false;
                oWasKeyDown = false;
                expected = HotkeyCommand.None;
            }
            else if (!oWasFocused)
            {
                oWasFocused = true;
                oWasKeyDown = keyDown;
                expected = HotkeyCommand.None;
            }
            else
            {
                bool rising = keyDown && !oWasKeyDown;
                oWasKeyDown = keyDown;
                if (!rising || !double.IsFinite(evalNow) || ctrl || alt)
                {
                    expected = HotkeyCommand.None;
                }
                else if (!double.IsNaN(oLastTrigger) && evalNow >= oLastTrigger && (evalNow - oLastTrigger) < cd)
                {
                    expected = HotkeyCommand.None;
                }
                else
                {
                    oLastTrigger = evalNow;
                    expected = shift ? HotkeyCommand.Abort : HotkeyCommand.StartOrRetry;
                }
            }

            HotkeyCommand actual = det.Evaluate(focused, keyDown, ctrl, alt, shift, evalNow);
            if (actual != expected) violations++;
            if (actual == HotkeyCommand.StartOrRetry) startCount++;
            else if (actual == HotkeyCommand.Abort) abortCount++;
        }

        Check(violations == 0 && startCount > 100 && abortCount > 50,
            $"WingedMotherHotkeyDetector 3000-step fuzz: 0 violations (starts={startCount} aborts={abortCount})");
    }

    private static void FuzzScalingAndRotationMath(Random rng)
    {
        int violations = 0;

        for (int i = 0; i < 1000; ++i)
        {
            // 1. Scaling floor invariant
            int areaLv = rng.Next(-20, 61);
            int heroLv = rng.Next(-20, 61);
            int minLv = rng.Next(-10, 21);
            int maxLv = rng.Next(-10, 41);
            int eff = WingedMotherScalingPolicy.ComputeEffectiveEncounterLevel(areaLv, heroLv, minLv, maxLv);
            int lo = Math.Max(1, Math.Min(minLv, maxLv));
            int hi = Math.Max(lo, Math.Max(minLv, maxLv));
            int heroFloor = Math.Min(hi, Math.Max(lo, heroLv));
            int areaFloor = Math.Min(hi, Math.Max(lo, areaLv));
            if (eff < lo || eff > hi || eff < heroFloor || eff < areaFloor)
                violations++;

            // 2. FlipYaw180Raw invariant
            long yawRaw = (long)rng.Next(-5 * (int)WingedMotherCatalog.TwoPiRaw, 5 * (int)WingedMotherCatalog.TwoPiRaw);
            long flipped = WingedMotherCatalog.FlipYaw180Raw(yawRaw);
            long roundtrip = WingedMotherCatalog.FlipYaw180Raw(flipped);
            long normYaw = ((yawRaw % WingedMotherCatalog.TwoPiRaw) + WingedMotherCatalog.TwoPiRaw) % WingedMotherCatalog.TwoPiRaw;
            long diff = Math.Abs(roundtrip - normYaw);
            long circularDiff = Math.Min(diff, WingedMotherCatalog.TwoPiRaw - diff);
            if (flipped < 0 || flipped >= WingedMotherCatalog.TwoPiRaw || circularDiff > 1L)
                violations++;

            // 3. WorldOffsetToLocalOffset roundtrip & norm preservation
            double dx = rng.NextDouble() * 100.0 - 50.0;
            double dz = rng.NextDouble() * 100.0 - 50.0;
            double yawRad = (rng.NextDouble() * 8.0 - 4.0) * Math.PI;
            WingedMotherCatalog.WorldOffsetToLocalOffset(dx, dz, yawRad, out double lx, out double lz);
            double cos = Math.Cos(yawRad);
            double sin = Math.Sin(yawRad);
            double rtX = lx * cos + lz * sin;
            double rtZ = -lx * sin + lz * cos;
            double normBefore = dx * dx + dz * dz;
            double normAfter = lx * lx + lz * lz;
            if (Math.Abs(rtX - dx) > 1e-9 || Math.Abs(rtZ - dz) > 1e-9 || Math.Abs(normAfter - normBefore) > 1e-9)
                violations++;
        }

        Check(violations == 0, $"Scaling + FlipYaw180Raw + WorldOffsetToLocalOffset 1000-sample property fuzz: 0 violations (violations={violations})");
    }

    // ---- Mock FourthTrialBossApi types for reflection-bridge resilience tests ----
    private sealed class MockFourthTrialArgsV1 : EventArgs
    {
        public object Frame { get; }
        public string PresetKey { get; }
        public string EncounterId { get; }
        public long SourcePlaylistGuid { get; }
        public int DonorZoneGuid { get; }
        public long DonorSpawnerNpcGuid { get; }
        public ulong SpawnerEntityRaw { get; }
        public ulong[] MemberEntityRaws { get; }
        public long[] MemberNpcGuids { get; }

        public MockFourthTrialArgsV1(
            object frame,
            string presetKey,
            string encounterId,
            long sourcePlaylistGuid,
            int donorZoneGuid,
            long donorSpawnerNpcGuid,
            ulong spawnerEntityRaw,
            ulong[] memberEntityRaws,
            long[] memberNpcGuids)
        {
            Frame = frame;
            PresetKey = presetKey;
            EncounterId = encounterId;
            SourcePlaylistGuid = sourcePlaylistGuid;
            DonorZoneGuid = donorZoneGuid;
            DonorSpawnerNpcGuid = donorSpawnerNpcGuid;
            SpawnerEntityRaw = spawnerEntityRaw;
            MemberEntityRaws = memberEntityRaws;
            MemberNpcGuids = memberNpcGuids;
        }
    }

    private static class MockFourthTrialApiV1
    {
        public const int ApiVersion = 1;
        public static event EventHandler<MockFourthTrialArgsV1> EncounterPrepared;
        public static event EventHandler<MockFourthTrialArgsV1> BossesSpawned;
        public static event EventHandler<MockFourthTrialArgsV1> BattleEnteredPending;
        public static event EventHandler<MockFourthTrialArgsV1> BattleCleared;
        public static event EventHandler EncounterReset;

        public static void FirePrepared(MockFourthTrialArgsV1 args) => EncounterPrepared?.Invoke(null, args);
        public static void FireSpawned(MockFourthTrialArgsV1 args) => BossesSpawned?.Invoke(null, args);
        public static void FirePending(MockFourthTrialArgsV1 args) => BattleEnteredPending?.Invoke(null, args);
        public static void FireCleared(MockFourthTrialArgsV1 args) => BattleCleared?.Invoke(null, args);
        public static void FireReset() => EncounterReset?.Invoke(null, EventArgs.Empty);
    }

    private static class MockFourthTrialApiBadVersion
    {
        public const int ApiVersion = 2;
        public static event EventHandler<MockFourthTrialArgsV1> BossesSpawned { add { } remove { } }
        public static event EventHandler<MockFourthTrialArgsV1> BattleEnteredPending { add { } remove { } }
        public static event EventHandler<MockFourthTrialArgsV1> BattleCleared { add { } remove { } }
        public static event EventHandler EncounterReset { add { } remove { } }
    }

    private static class MockFourthTrialApiMissingEvent
    {
        public const int ApiVersion = 1;
        public static event EventHandler<MockFourthTrialArgsV1> BossesSpawned { add { } remove { } }
        public static event EventHandler<MockFourthTrialArgsV1> BattleEnteredPending { add { } remove { } }
        public static event EventHandler EncounterReset { add { } remove { } }
    }

    private sealed class MockBrokenArgs : EventArgs
    {
        public object Frame { get; } = null;
        public string PresetKey { get; } = "";
    }

    private static class MockFourthTrialApiBrokenArgs
    {
        public const int ApiVersion = 1;
        public static event EventHandler<MockBrokenArgs> BossesSpawned { add { } remove { } }
        public static event EventHandler<MockBrokenArgs> BattleEnteredPending { add { } remove { } }
        public static event EventHandler<MockBrokenArgs> BattleCleared { add { } remove { } }
        public static event EventHandler EncounterReset { add { } remove { } }
    }

    private static void TestFourthTrialBridgeAndExternalScene()
    {
        // 1. Adoption decision policy
        Check(WingedMotherFourthTrialPolicy.IsWingedMotherPresetKey("winged_mother"), "preset 'winged_mother' recognized");
        Check(WingedMotherFourthTrialPolicy.IsWingedMotherPresetKey(" WINGED_MOTHER "), "preset trimmed/case-insensitive");
        Check(WingedMotherFourthTrialPolicy.IsWingedMotherPresetKey("spider_bat_boss"), "alias 'spider_bat_boss' recognized");
        Check(!WingedMotherFourthTrialPolicy.IsWingedMotherPresetKey("broken_vow"), "non-WM preset rejected");
        Check(!WingedMotherFourthTrialPolicy.IsWingedMotherPresetKey(null), "null preset rejected");

        var decAdopt = WingedMotherFourthTrialPolicy.EvaluateBossesSpawned(
            "winged_mother",
            new[] { 123456UL },
            new[] { WingedMotherCatalog.PrivateBossNpcGuid },
            out ulong adoptedRaw,
            out int memberIdx);
        Check(decAdopt == SceneAdoptionDecision.AdoptPrivateBoss && adoptedRaw == 123456UL && memberIdx == 0,
            "adopts private Winged Mother NPC at index 0");

        var decMulti = WingedMotherFourthTrialPolicy.EvaluateBossesSpawned(
            "custom",
            new[] { 111UL, 222UL },
            new[] { 999L, WingedMotherCatalog.PrivateBossNpcGuid },
            out ulong adoptedMultiRaw,
            out int memberMultiIdx);
        Check(decMulti == SceneAdoptionDecision.AdoptPrivateBoss && adoptedMultiRaw == 222UL && memberMultiIdx == 1,
            "adopts private Winged Mother NPC inside custom multi-boss preset at index 1");

        var decFallback = WingedMotherFourthTrialPolicy.EvaluateBossesSpawned(
            "winged_mother",
            new[] { 555UL },
            new[] { WingedMotherCatalog.NpcSpiderBatBoss },
            out ulong fbRaw,
            out int fbIdx);
        Check(decFallback == SceneAdoptionDecision.WarnFallbackVanillaBoss && fbRaw == 0UL && fbIdx == -1,
            "warns loudly if winged_mother preset fell back to vanilla NpcSpiderBatBoss");

        var decZeroRaw = WingedMotherFourthTrialPolicy.EvaluateBossesSpawned(
            "winged_mother",
            new[] { 0UL },
            new[] { WingedMotherCatalog.PrivateBossNpcGuid },
            out ulong zeroRaw,
            out _);
        Check(decZeroRaw == SceneAdoptionDecision.WarnFallbackVanillaBoss && zeroRaw == 0UL,
            "rejects zero entity raw under winged_mother preset");

        var decIgnore = WingedMotherFourthTrialPolicy.EvaluateBossesSpawned(
            "keepers",
            new[] { 777UL, 888UL },
            new[] { 1001L, 1002L },
            out ulong ignRaw,
            out int ignIdx);
        Check(decIgnore == SceneAdoptionDecision.Ignore && ignRaw == 0UL && ignIdx == -1,
            "ignores non-Winged-Mother Fourth Trial presets");

        Check(WingedMotherFourthTrialPolicy.MatchesAdoptedBoss(123456UL, new[] { 999UL, 123456UL }),
            "MatchesAdoptedBoss detects adopted entity");
        Check(!WingedMotherFourthTrialPolicy.MatchesAdoptedBoss(123456UL, new[] { 999UL }),
            "MatchesAdoptedBoss rejects unrelated entities");
        Check(!WingedMotherFourthTrialPolicy.MatchesAdoptedBoss(0UL, new[] { 0UL }),
            "MatchesAdoptedBoss rejects zero raw");

        // 2. ExternalScene state machine invariants (never settles F7 reward, never triggers F7 disengage)
        var sm = new WingedMotherEncounterStateMachine();
        Check(sm.OwnershipMode == EncounterOwnershipMode.None, "fresh state machine has OwnershipMode.None");
        Check(!sm.TryBeginExternalScene(0UL, 10), "TryBeginExternalScene rejects zero bossRaw");
        Check(sm.TryBeginExternalScene(9001UL, 100), "TryBeginExternalScene adopts valid scene boss");
        Check(sm.State == EncounterState.Active && sm.OwnershipMode == EncounterOwnershipMode.ExternalScene,
            "ExternalScene enters Active with ExternalScene ownership");
        Check(sm.RewardSettled, "ExternalScene marks RewardSettled=true so F7 copper can never settle");
        Check(!sm.TryBeginExternalScene(9001UL, 101), "TryBeginExternalScene is idempotent for same bossRaw");
        Check(!sm.TryBeginStart(true, true, true, false, false, out string f7Rej) && f7Rej == "encounter-already-active",
            "F7 start blocked while ExternalScene is active");
        Check(sm.EvaluateActiveTick(bossAlive: false, heroAlive: true, distanceSq: 99999f, maxDisengageDist: 45f,
            heroTeleporting: true, bossCulled: true, isVerifiedFrame: true) == EncounterTransition.None,
            "EvaluateActiveTick is a strict no-op in ExternalScene mode (never settles F7 copper or F7 disengage)");
        sm.CompleteCleanup();
        Check(sm.State == EncounterState.Idle && sm.OwnershipMode == EncounterOwnershipMode.None && sm.BossEntityRaw == 0UL,
            "CompleteCleanup restores Idle + OwnershipMode.None");

        // 3. ExternalScene tick matrix (boss death, Crucible exit, boss gone, hero defeat, continue)
        Check(WingedMotherFourthTrialPolicy.EvaluateExternalSceneTick(true, true, true, true, out string rOk) == ExternalSceneTickAction.Continue && rOk == "",
            "ExternalScene tick continues while boss+hero alive in Crucible");
        Check(WingedMotherFourthTrialPolicy.EvaluateExternalSceneTick(true, false, true, true, out string rWin) == ExternalSceneTickAction.BossDefeatedCleanupMinions && rWin == "scene-boss-defeated",
            "ExternalScene boss death triggers BossDefeatedCleanupMinions");
        Check(WingedMotherFourthTrialPolicy.EvaluateExternalSceneTick(true, true, false, true, out string rDefeat) == ExternalSceneTickAction.EndedCleanupMinions && rDefeat == "scene-player-defeated",
            "ExternalScene hero defeat triggers EndedCleanupMinions");
        Check(WingedMotherFourthTrialPolicy.EvaluateExternalSceneTick(false, false, true, true, out string rGone) == ExternalSceneTickAction.EndedCleanupMinions && rGone == "scene-boss-gone",
            "ExternalScene boss despawned triggers EndedCleanupMinions");
        Check(WingedMotherFourthTrialPolicy.EvaluateExternalSceneTick(true, true, true, false, out string rExit) == ExternalSceneTickAction.EndedCleanupMinions && rExit == "scene-crucible-exited",
            "ExternalScene Crucible exit triggers EndedCleanupMinions");

        // 4. Pre-pending audio gating & parasite level matching
        Check(!WingedMotherFourthTrialPolicy.ShouldPublishExternalSceneAudio(false, true, false),
            "ExternalScene suppresses boss audio behind fog gate before BattleEnteredPending");
        Check(!WingedMotherFourthTrialPolicy.ShouldPublishExternalSceneAudio(false, false, true),
            "ExternalScene suppresses death audio if boss was never pending");
        Check(WingedMotherFourthTrialPolicy.ShouldPublishExternalSceneAudio(true, true, false),
            "ExternalScene enables boss audio after BattleEnteredPending while alive");
        Check(WingedMotherFourthTrialPolicy.ShouldPublishExternalSceneAudio(true, false, true),
            "ExternalScene allows DeathReactionAction audio after BattleEnteredPending");
        Check(!WingedMotherFourthTrialPolicy.ShouldPublishExternalSceneAudio(true, false, false),
            "ExternalScene stops non-death audio when boss dead");

        Check(WingedMotherFourthTrialPolicy.ComputeExternalSceneParasiteLevel(30, 17) == 30,
            "ExternalScene parasite matches higher Crucible boss level (30)");
        Check(WingedMotherFourthTrialPolicy.ComputeExternalSceneParasiteLevel(18, 25) == 18,
            "ExternalScene parasite matches lower Crucible boss level (18)");
        Check(WingedMotherFourthTrialPolicy.ComputeExternalSceneParasiteLevel(99, 10) == WingedMotherCatalog.MaxEncounterLevel,
            "ExternalScene parasite level clamps upper bound to MaxEncounterLevel");
        Check(WingedMotherFourthTrialPolicy.ComputeExternalSceneParasiteLevel(0, 22) == 22,
            "ExternalScene parasite falls back to current level if boss level unreadable");
        Check(WingedMotherFourthTrialPolicy.ComputeExternalSceneParasiteLevel(-1, 0) == WingedMotherCatalog.MinEncounterLevel,
            "ExternalScene parasite clamps invalid levels to MinEncounterLevel");

        // 5. Reflection binder graceful degradation & full v1 round-trip
        var binding = new FourthTrialApiReflectionBinding();
        Check(!binding.TryBind(null, null, null, null, null, null, null, out string sNull) && sNull == "api-type-not-found" && !binding.IsBound,
            "reflection binder degrades cleanly when FourthTrialBossApi is absent");
        Check(!binding.TryBind(typeof(MockFourthTrialApiBadVersion), null, null, null, null, null, null, out string sVer) && sVer == "unsupported-api-version=2" && !binding.IsBound,
            "reflection binder rejects unsupported ApiVersion without throwing");
        Check(!binding.TryBind(typeof(MockFourthTrialApiMissingEvent), null, null, null, null, null, null, out string sEv) && sEv == "required-event-missing" && !binding.IsBound,
            "reflection binder rejects API missing required event without throwing");
        Check(!binding.TryBind(typeof(MockFourthTrialApiBrokenArgs), null, null, null, null, null, null, out string sProps) && sProps == "event-args-properties-missing" && !binding.IsBound,
            "reflection binder rejects EventArgs missing required properties without throwing");

        var preparedHits = new List<FourthTrialEncounterPayload>();
        var spawnedHits = new List<FourthTrialEncounterPayload>();
        var pendingHits = new List<FourthTrialEncounterPayload>();
        var clearedHits = new List<FourthTrialEncounterPayload>();
        int resetHits = 0;
        var errors = new List<string>();
        bool throwOnPending = false;

        bool bound = binding.TryBind(
            typeof(MockFourthTrialApiV1),
            p => preparedHits.Add(p),
            p => spawnedHits.Add(p),
            p => { if (throwOnPending) throw new InvalidOperationException("simulated-boom"); pendingHits.Add(p); },
            p => clearedHits.Add(p),
            () => resetHits++,
            err => errors.Add(err),
            out string sOk);

        Check(bound && binding.IsBound && binding.BoundApiVersion == 1 && sOk == "bound-v1",
            "reflection binder attaches cleanly to valid FourthTrialBossApi v1");

        object fakeFrame = new object();
        var args = new MockFourthTrialArgsV1(
            fakeFrame,
            "winged_mother",
            "fourth-trial-winged-mother",
            sourcePlaylistGuid: -4611686018427387904L,
            donorZoneGuid: -874381071,
            donorSpawnerNpcGuid: 92273670L,
            spawnerEntityRaw: 7777UL,
            memberEntityRaws: new[] { 987654321UL },
            memberNpcGuids: new[] { WingedMotherCatalog.PrivateBossNpcGuid });

        MockFourthTrialApiV1.FirePrepared(args);
        MockFourthTrialApiV1.FireSpawned(args);
        MockFourthTrialApiV1.FirePending(args);
        MockFourthTrialApiV1.FireCleared(args);
        MockFourthTrialApiV1.FireReset();

        Check(preparedHits.Count == 1 && ReferenceEquals(preparedHits[0].FrameObj, fakeFrame),
            "EncounterPrepared forwarded with exact Frame object");
        Check(spawnedHits.Count == 1 &&
              spawnedHits[0].PresetKey == "winged_mother" &&
              spawnedHits[0].EncounterId == "fourth-trial-winged-mother" &&
              spawnedHits[0].DonorZoneGuid == -874381071 &&
              spawnedHits[0].SpawnerEntityRaw == 7777UL &&
              spawnedHits[0].MemberEntityRaws.Length == 1 && spawnedHits[0].MemberEntityRaws[0] == 987654321UL &&
              spawnedHits[0].MemberNpcGuids.Length == 1 && spawnedHits[0].MemberNpcGuids[0] == WingedMotherCatalog.PrivateBossNpcGuid,
            "BossesSpawned forwarded with all exact BCL payload fields");
        Check(pendingHits.Count == 1 && clearedHits.Count == 1 && resetHits == 1 && errors.Count == 0,
            "BattleEnteredPending, BattleCleared, and EncounterReset all delivered cleanly");

        // Exception isolation: subscriber exception must NEVER propagate back to publisher!
        throwOnPending = true;
        bool escaped = false;
        try { MockFourthTrialApiV1.FirePending(args); }
        catch (Exception) { escaped = true; }
        Check(!escaped && errors.Count == 1 && errors[0].Contains("BattleEnteredPending", StringComparison.Ordinal),
            "subscriber exception isolated and reported to onError without leaking to publisher");

        // Detach removes all 5 event handlers cleanly.
        binding.Detach();
        Check(!binding.IsBound && binding.BoundApiVersion == 0, "Detach clears IsBound and BoundApiVersion");
        throwOnPending = false;
        MockFourthTrialApiV1.FirePrepared(args);
        MockFourthTrialApiV1.FireSpawned(args);
        MockFourthTrialApiV1.FirePending(args);
        MockFourthTrialApiV1.FireCleared(args);
        MockFourthTrialApiV1.FireReset();
        Check(preparedHits.Count == 1 && spawnedHits.Count == 1 && pendingHits.Count == 1 && clearedHits.Count == 1 && resetHits == 1,
            "detached reflection binder receives zero further callbacks");
    }
}
