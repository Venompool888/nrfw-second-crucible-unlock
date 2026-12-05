using System;
using System.Linq;
using CrucibleUnlock;
using static CrucibleUnlock.FourthKeepersPolicy;

internal static class FourthKeepersPolicyTests
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        _checks++;
    }

    internal static void Run()
    {
        Check(IsPrivateGuid(CoordinatorGuid) && (unchecked((ulong)CoordinatorGuid) >> 62) == 3UL, "coordinator GUID has private high bits");
        Check(CoordinatorGuid != FourthTrialPolicy.PrivatePlaylistGuid && CoordinatorGuid != ThirdTrialPolicy.PlaylistGuid,
            "coordinator GUID does not collide with either private playlist");
        Check(CoordinatorZoneGuid == BossRoomZoneGuid && TargetingZoneGuid == BossRoomZoneGuid && BossRoomZoneGuid != 0,
            "coordinator and targeting share the non-zero BossC zone (no zone-0 culling/inactivity pass, native target selection matches player)");

        const long secondRaw = 1L << 16;
        Check(BlinkDuration == 53885 && TeleportStart == 26214 && TeleportEnd == 29491 && SectionStart == 27525 &&
            SectionId == 5 && SectionMask == -1, "blink timeline constants");
        Check(SearchSource == 0 && SearchMode == 1 && SearchOrient && SearchMin == 294912 && SearchMax == 393216 &&
            SearchY == 65536 && SearchAngle == 360 * secondRaw, "blink fallback constants");
        Check(BlinkShape(53885, new[] { 7, 2 }, 0, false, false) == BlinkTimelineShape.Original, "original blink");
        Check(BlinkShape(53885, new[] { 7, 5, 2 }, 1, true, true) == BlinkTimelineShape.Patched, "patched blink");
        Check(BlinkShape(53884, new[] { 2, 7 }, 0, false, false) == BlinkTimelineShape.Unknown &&
            BlinkShape(53885, new[] { 2, 2 }, 0, false, false) == BlinkTimelineShape.Unknown &&
            BlinkShape(53885, new[] { 2, 7 }, 1, true, false) == BlinkTimelineShape.Unknown &&
            BlinkShape(53885, new[] { 2, 7, 5 }, 1, false, true) == BlinkTimelineShape.Unknown &&
            BlinkShape(53885, new[] { 2, 7, 5 }, 1, true, false) == BlinkTimelineShape.Unknown, "reject divergent or partial patches");
        Check(RequiredActionGuids.Contains(1484833376915808628L), "greatsword paired action dependency");
        const long minDist = 26214L, maxDist = 157286L, minSq = minDist * minDist, radiusSq = maxDist * maxDist;
        const long lockMinDist = 16384L, lockMaxDist = 140902L, lockMinSq = lockMinDist * lockMinDist, lockMaxSq = lockMaxDist * lockMaxDist;
        Check(GrabMinCosRaw == 53684 && GrabLockMinCosRaw == 53684, "35-degree half angle (grab initiation & lock span 70 degrees)");
        bool Grab(long d = radiusSq, long y = 98304L, long cos = 53684, long now = 21 * secondRaw,
            long entry = 15 * secondRaw, long last = 6 * secondRaw, bool invincible = false) =>
            CanStartGrab(d, y, cos, now, entry, last, invincible);
        Check(Grab() && Grab(y: -secondRaw) && Grab(d: minSq), "inclusive 0.40..2.40 m, height -1.0..+1.5 m, 35-degree half angle and clocks");
        Check(!Grab(d: radiusSq + 1) && !Grab(d: minSq - 1) && !Grab(cos: 53683), "outside horizontal initiation range or cone");
        Check(!Grab(invincible: true), "reject grab initiation while victim is invincible");
        Check(GrabClocksReady(6 * secondRaw, 0, -1) && !GrabClocksReady(6 * secondRaw - 1, 0, -1) &&
            !GrabClocksReady(20 * secondRaw, 0, 5 * secondRaw + 1), "clock gate checked before any interop");
        Check(CanLockGrabVictim(lockMaxSq, 98304L, 53684, false) && CanLockGrabVictim(lockMinSq, -secondRaw, 53684, false),
            "live windup lock allows 0.25..2.15 m, height -1.0..+1.5 m, 35-degree half angle");
        Check(!CanLockGrabVictim(lockMaxSq + 1, 0, 65536, false) && !CanLockGrabVictim(lockMinSq - 1, 0, 65536, false),
            "live windup lock rejects step-back beyond 2.15 m (even inside 2.40 m start range)");
        Check(!CanLockGrabVictim(secondRaw * secondRaw, 0, 53683, false) &&
            !CanLockGrabVictim(secondRaw * secondRaw, 98305L, 65536, false) &&
            !CanLockGrabVictim(secondRaw * secondRaw, -secondRaw - 1, 65536, false),
            "live windup lock rejects flanking or out-of-height targets");
        Check(!CanLockGrabVictim(secondRaw * secondRaw, 0, 65536, true),
            "live windup lock rejects point-blank invincible/dodging victim so grab cleanly whiffs");
        Check(ArenaRadiusRaw == 22 * secondRaw,
            "arena radius covers the playable BossC circle while rejecting out-of-bounds relay points");
        Check(ReleaseWindowMinRaw == 157286 && ReleaseWindowMaxRaw == 183501 &&
            ReleaseWindowMaxRaw + SectionStart < 211833, "relay blink reaches section 5 before the ~3.23 s victim lock ends");
        Check(!Grab(y: 98304L + 1) && !Grab(y: -secondRaw - 1), "outside either height limit");
        Check(!Grab(entry: 15 * secondRaw + 1) && !Grab(last: 6 * secondRaw + 1), "early phase or cooldown");
        Check(Grab(now: 6 * secondRaw, entry: 0, last: -1), "first grab needs only the entry delay");
        Check(!IsDiagnosticDue(secondRaw - 1, 0), "no sample before one second since reset");
        Check(IsDiagnosticDue(secondRaw, 0), "sample at one second since reset");
        Check(!IsDiagnosticDue(2 * secondRaw, secondRaw + 1), "no sample before one full second since the last sample");
        Check(IsDiagnosticDue(3 * secondRaw, secondRaw), "sample after a longer gap");
        Check(!IsDiagnosticDue(secondRaw, 2 * secondRaw), "no sample if simulation time goes backwards");

        Check(EnteredPhaseTwo(1, 2), "native transition from phase one to two is marked");
        Check(!EnteredPhaseTwo(2, 2), "steady phase two is not marked again");
        Check(!EnteredPhaseTwo(0, 2), "no phase two mark without observing phase one");
        Check(!EnteredPhaseTwo(1, 1), "steady phase one is not marked");
        Check(ShouldEnablePairFightState(1, 2), "phase 1 -> 2 enables pair fight state via BossBattleDirector");
        Check(!ShouldEnablePairFightState(0, 1) && !ShouldEnablePairFightState(1, 1) &&
            !ShouldEnablePairFightState(2, 2) && !ShouldEnablePairFightState(-1, 2),
            "only an actual phase 1 -> 2 wake re-enables pair fight state");

        Check(BossFloorGuid == FourthTrialPolicy.BossFloorGuid && BossRoomFloorType == 4 && BossRoomNuggetGuid == 1895530167724632230L,
            "BossC floor, type, and darakBossFight nugget");
        Check(BossRoomSpawnerNpcGuid == 92273670L && BossBattleStatePending == 2,
            "BossC Darak spawner GUID and BossBattleState.Pending value");

        Check(ProfileKeyFor(FourthKeeperSlot.SwordShield1) == "keeper_sword_shield_left" && AgentIndexFor(FourthKeeperSlot.SwordShield1) == 0,
            "first sword-shield profile and agent index");
        Check(ProfileKeyFor(FourthKeeperSlot.SwordShield2) == "keeper_sword_shield_left" && AgentIndexFor(FourthKeeperSlot.SwordShield2) == 1,
            "second sword-shield profile and agent index");
        Check(ProfileKeyFor(FourthKeeperSlot.GreatSword) == "keeper_greatsword" && AgentIndexFor(FourthKeeperSlot.GreatSword) == 2,
            "greatsword profile and agent index");
        Check(ProfileKeyFor(FourthKeeperSlot.None) == null && AgentIndexFor(FourthKeeperSlot.None) == -1, "no profile or agent index for a non-slot");
        Check(EntryNuggetGuids.SequenceEqual(new[] { BossRoomNuggetGuid }),
            "BossC Keepers floor uses only darakBossFight nugget");
        Check(ArenaCenterXRaw == (long)Math.Round(-3616.5 * 65536), "boss room centre raw X");
        Check(ArenaCenterYRaw == (long)Math.Round(55.33 * 65536), "boss room centre raw Y");
        Check(ArenaCenterZRaw == (long)Math.Round(-1522.0 * 65536), "boss room centre raw Z");
        Check(SwordShield1XRaw == ArenaCenterXRaw && SwordShield1ZRaw == (long)Math.Round(-1525.0 * 65536), "ss1 formation offset");
        Check(SwordShield2XRaw == (long)Math.Round(-3620.5 * 65536) && SwordShield2ZRaw == (long)Math.Round(-1518.0 * 65536) &&
            GreatSwordXRaw == (long)Math.Round(-3612.5 * 65536) && GreatSwordZRaw == (long)Math.Round(-1518.0 * 65536), "ss2 and gs flank offsets");

        Check(!UseKeepersRoute(false, true, true), "not installed: classic route");
        Check(!UseKeepersRoute(true, false, true), "online: classic route");
        Check(!UseKeepersRoute(true, null, true), "offline flag unavailable: classic route");
        Check(!UseKeepersRoute(true, true, false), "restored enemies not ready: classic route");
        Check(UseKeepersRoute(true, true, true), "installed offline with restored enemies: Keepers route");

        const long fourth = FourthTrialPolicy.PrivatePlaylistGuid;
        const long otherSpawner = 123L;
        Check(DecideBossRoomSpawn(false, fourth, BossRoomSpawnerNpcGuid, true) == FourthKeeperSpawnDecision.Pass, "route off: pass");
        Check(DecideBossRoomSpawn(true, ThirdTrialPolicy.PlaylistGuid, BossRoomSpawnerNpcGuid, true) == FourthKeeperSpawnDecision.Pass, "other playlist: pass");
        Check(DecideBossRoomSpawn(true, fourth, otherSpawner, true) == FourthKeeperSpawnDecision.Pass, "other spawner: pass");
        Check(DecideBossRoomSpawn(true, fourth, BossRoomSpawnerNpcGuid, true) == FourthKeeperSpawnDecision.Replace, "boss room spawner ready: replace");
        Check(DecideBossRoomSpawn(true, fourth, BossRoomSpawnerNpcGuid, false) == FourthKeeperSpawnDecision.Pass, "boss room spawner not ready: pass");
        Check(ShouldFormCouncilInBossRoom(true, BossBattleStatePending), "Pending state forms council");
        Check(!ShouldFormCouncilInBossRoom(true, 3) && !ShouldFormCouncilInBossRoom(false, BossBattleStatePending), "non-Pending or missing director waits");
        Check(!ShouldSuppressBossHud(true, fourth, BossRoomZoneGuid), "BossC keepers uses KeepersDynamicMultiBar instead of SuppressToNoBoss");
        Check(!ShouldSuppressBossHud(true, fourth, 0) && !ShouldSuppressBossHud(false, fourth, BossRoomZoneGuid), "HUD suppression scoped to keepers BossC zone");

        foreach (int phase in new[] { 0, 1, 2, 3 })
            Check(DecideGuard(phase, true, true, true, healthWithoutController: true) == FourthKeepersGuardAction.DestroyCoordinator,
                "health without controller: destroy even when all three are alive, phase " + phase);
        Check(DecideGuard(1, false, false, false, false) == FourthKeepersGuardAction.DestroyCoordinator, "nobody alive: destroy");
        Check(DecideGuard(0, true, true, true, false) == FourthKeepersGuardAction.EnterPhaseOne, "phase 0 all alive: enter phase one");
        Check(DecideGuard(0, false, true, true, false) == FourthKeepersGuardAction.DestroyCoordinator, "phase 0 first keeper dead: destroy");
        Check(DecideGuard(1, true, false, false, false) == FourthKeepersGuardAction.RunNative, "phase 1 first alive and pair dead: run native");
        Check(DecideGuard(1, false, true, true, false) == FourthKeepersGuardAction.RunNative, "phase 1 first dead and pair alive: run native");
        Check(DecideGuard(1, false, true, false, false) == FourthKeepersGuardAction.DestroyCoordinator, "phase 1 first dead and only one of the pair alive: destroy");
        Check(DecideGuard(2, false, true, true, false) == FourthKeepersGuardAction.RunNative, "phase 2 first dead and pair alive: run native");
        Check(DecideGuard(2, true, false, true, false) == FourthKeepersGuardAction.DestroyCoordinator, "phase 2 pair incomplete despite first alive: destroy");
        Check(DecideGuard(3, true, true, true, false) == FourthKeepersGuardAction.DestroyCoordinator, "unknown phase 3: destroy");
        Check(ShouldWakePairOnDestroy(0), "wake pair on destroy in phase 0");
        Check(ShouldWakePairOnDestroy(1), "wake pair on destroy in phase 1");
        Check(!ShouldWakePairOnDestroy(2), "do not wake pair on destroy in phase 2");
        Check(!ShouldWakePairOnDestroy(3), "do not wake pair on destroy in unknown phase 3");

        Console.WriteLine("PASS: " + _checks + " T-089 Keepers policy checks; no game assemblies loaded.");
    }
}
