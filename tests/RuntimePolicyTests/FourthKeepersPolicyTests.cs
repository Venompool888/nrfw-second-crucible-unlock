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
        Check(CoordinatorZoneGuid != 0 && TargetingZoneGuid == 0, "private zone outside UpdateKeepers (no zone-0 culling/inactivity pass), zone 0 inside it (native target selection)");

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
        const long radius = 196608, distanceSq = radius * radius, minSq = 32768L * 32768L;
        Check(GrabMinCosRaw == 42126, "50-degree half angle (grab resolve span 100 degrees)");
        bool Grab(long d = distanceSq, long y = secondRaw, long cos = 42126, long now = 12 * secondRaw,
            long entry = 9 * secondRaw, long last = 3 * secondRaw) => CanStartGrab(d, y, cos, now, entry, last);
        Check(Grab() && Grab(y: -secondRaw) && Grab(d: minSq), "inclusive 0.5..3 m, both heights, 50-degree half angle and clocks");
        Check(!Grab(d: distanceSq + 1) && !Grab(d: minSq - 1) && !Grab(cos: 42125), "outside horizontal range or cone");
        Check(GrabClocksReady(3 * secondRaw, 0, -1) && !GrabClocksReady(3 * secondRaw - 1, 0, -1) &&
            !GrabClocksReady(20 * secondRaw, 0, 11 * secondRaw + 1), "clock gate checked before any interop");
        Check(ArenaRadiusRaw == 30 * secondRaw && ArenaRadiusRaw > (long)(28.1 * secondRaw),
            "arena radius covers every keeper position observed on this floor (28.1 m; 15 m and 22 m refused every relay)");
        Check(ReleaseWindowMinRaw == 157286 && ReleaseWindowMaxRaw == 183501 &&
            ReleaseWindowMaxRaw + SectionStart < 211833, "relay blink reaches section 5 before the ~3.23 s victim lock ends");
        Check(!Grab(y: secondRaw + 1) && !Grab(y: -secondRaw - 1), "outside either height limit");
        Check(!Grab(entry: 9 * secondRaw + 1) && !Grab(last: 3 * secondRaw + 1), "early phase or cooldown");
        Check(Grab(now: 3 * secondRaw, entry: 0, last: -1), "first grab needs only the entry delay");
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

        const long otherArenaSpawner = -1572110364L;
        const long outsideSpawner = 123L;
        Check(SlotFor(SwordShield1SpawnerGuid) == FourthKeeperSlot.SwordShield1, "first sword-shield spawner slot");
        Check(SlotFor(SwordShield2SpawnerGuid) == FourthKeeperSlot.SwordShield2, "second sword-shield spawner slot");
        Check(SlotFor(GreatSwordSpawnerGuid) == FourthKeeperSlot.GreatSword, "greatsword spawner slot");
        Check(SlotFor(otherArenaSpawner) == FourthKeeperSlot.None, "arena non-slot spawner");
        var spawners = ArenaSpawnerGuids;
        Check(spawners.Length == 11 && spawners.Distinct().Count() == 11, "eleven distinct arena spawners");
        Check(spawners.Contains(SwordShield1SpawnerGuid) && spawners.Contains(SwordShield2SpawnerGuid) &&
              spawners.Contains(GreatSwordSpawnerGuid), "all three slot spawners are in the arena");

        Check(ProfileKeyFor(FourthKeeperSlot.SwordShield1) == "keeper_sword_shield_left" && AgentIndexFor(FourthKeeperSlot.SwordShield1) == 0,
            "first sword-shield profile and agent index");
        Check(ProfileKeyFor(FourthKeeperSlot.SwordShield2) == "keeper_sword_shield_left" && AgentIndexFor(FourthKeeperSlot.SwordShield2) == 1,
            "second sword-shield profile and agent index");
        Check(ProfileKeyFor(FourthKeeperSlot.GreatSword) == "keeper_greatsword" && AgentIndexFor(FourthKeeperSlot.GreatSword) == 2,
            "greatsword profile and agent index");
        Check(ProfileKeyFor(FourthKeeperSlot.None) == null && AgentIndexFor(FourthKeeperSlot.None) == -1, "no profile or agent index for a non-slot");
        Check(EntryNuggetGuids.SequenceEqual(new[] { ArenaNuggetGuid, ArenaLightsNuggetGuid, ArenaEnvironmentNuggetGuid }),
            "arena combat nugget precedes lights and environment");
        Check(ArenaCenterXRaw == (long)Math.Round(-1815.5 * 65536), "arena centre raw X");
        Check(ArenaCenterYRaw == (long)Math.Round(55.03 * 65536), "arena centre raw Y");
        Check(ArenaCenterZRaw == (long)Math.Round(-2103.5 * 65536), "arena centre raw Z");

        Check(!UseKeepersRoute(false, true, true), "not installed: classic route");
        Check(!UseKeepersRoute(true, false, true), "online: classic route");
        Check(!UseKeepersRoute(true, null, true), "offline flag unavailable: classic route");
        Check(!UseKeepersRoute(true, true, false), "restored enemies not ready: classic route");
        Check(UseKeepersRoute(true, true, true), "installed offline with restored enemies: Keepers route");

        const long fourth = FourthTrialPolicy.PrivatePlaylistGuid;
        Check(DecideSpawn(false, fourth, SwordShield1SpawnerGuid, true) == FourthKeeperSpawnDecision.Pass, "route off: pass");
        Check(DecideSpawn(true, ThirdTrialPolicy.PlaylistGuid, SwordShield1SpawnerGuid, true) == FourthKeeperSpawnDecision.Pass, "other playlist: pass");
        Check(DecideSpawn(true, fourth, outsideSpawner, true) == FourthKeeperSpawnDecision.Pass, "outside arena: pass");
        Check(DecideSpawn(true, fourth, otherArenaSpawner, false) == FourthKeeperSpawnDecision.Block, "arena non-slot: block");
        Check(DecideSpawn(true, fourth, SwordShield1SpawnerGuid, true) == FourthKeeperSpawnDecision.Replace, "slot ready: replace");
        Check(DecideSpawn(true, fourth, SwordShield1SpawnerGuid, false) == FourthKeeperSpawnDecision.Pass, "slot not ready: pass");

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
