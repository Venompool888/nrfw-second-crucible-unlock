using System;
using System.Collections.Generic;
using System.Linq;
using Necromancy;

// T-013 layer-1 tests: profile parsing, tier/override selection, default stuck mode, per-minion stuck hold.
// No game assemblies, so they also run where vendor/generated is missing. NecromancyHookAudit repeats the
// parser/selection checks next to the interop metadata checks.
internal static class Program
{
    private static int _failures, _tests;
    private const long S = 1L << 16;   // one second / one meter in 16.16 fixed point

    private static int Main()
    {
        Run("teleport landing rejects a lower floor while allowing an ordinary step", () =>
        {
            const long ownerY = 40 * S;
            Assert(!NecromancyPolicy.NeedsMinionLandingCorrection(ownerY - 3 * S / 4, ownerY), "ordinary step");
            Assert(NecromancyPolicy.NeedsMinionLandingCorrection(ownerY - 3 * S / 4 - 1, ownerY), "drop past the floor band");
            Assert(NecromancyPolicy.NeedsMinionLandingCorrection(ownerY - 5 * S, ownerY), "lower map level");
            Assert(!NecromancyPolicy.NeedsMinionLandingCorrection(ownerY + S, ownerY), "native landing above the owner");
        });
        Run("floor correction requires a supported owner and a nearby level hit", () =>
        {
            const long ownerY = -40 * S;
            Assert(NecromancyPolicy.IsOwnerOnMinionLandingFloor(ownerY, ownerY - S / 4), "feet close to floor");
            Assert(!NecromancyPolicy.IsOwnerOnMinionLandingFloor(ownerY, ownerY - S / 4 - 1), "airborne owner");
            Assert(!NecromancyPolicy.IsOwnerOnMinionLandingFloor(ownerY, ownerY + S / 2), "surface above the owner's feet");
            Assert(NecromancyPolicy.IsMinionLandingOnOwnerLevel(ownerY - 3 * S / 4, ownerY), "stairs below the owner");
            Assert(NecromancyPolicy.IsMinionLandingOnOwnerLevel(ownerY + 3 * S / 4, ownerY), "stairs above the owner");
            Assert(!NecromancyPolicy.IsMinionLandingOnOwnerLevel(ownerY - S, ownerY), "lower floor");
            Assert(!NecromancyPolicy.IsMinionLandingOnOwnerLevel(ownerY + S, ownerY), "overhead platform");
        });
        Run("deep-drop rescue only triggers >= 8 m below owner within 20 m horizontal", () =>
        {
            Assert(Math.Abs(NecromancyPolicy.HorizontalDistanceRaw(0, 0, 3 * S, 4 * S) - 5.0) < 1e-6, "3-4-5 horizontal distance");
            Assert(NecromancyPolicy.IsDeepDropRescueCandidate(17 * S, 2.5), "17 m cliff drop nearby");
            Assert(NecromancyPolicy.IsDeepDropRescueCandidate(8 * S, 20.0), "boundary 8 m dy and 20 m horizontal");
            Assert(!NecromancyPolicy.IsDeepDropRescueCandidate(8 * S - 1, 1.0), "stairs/bridges under 8 m stay untouched");
            Assert(!NecromancyPolicy.IsDeepDropRescueCandidate(-2 * S, 1.0), "minion above owner");
            Assert(!NecromancyPolicy.IsDeepDropRescueCandidate(17 * S, 20.01), "far away minion is not snatched");
            Assert(!NecromancyPolicy.IsDeepDropRescueCandidate(17 * S, -0.1), "negative horizontal distance rejected");
        });

        Run("ground rise suppresses sink correction until emergence ends", () =>
        {
            Assert(!NecromancyPolicy.IsSinkCorrectionCandidate(2 * S, rising: true), "no ordinary lift");
            Assert(!NecromancyPolicy.IsSinkCorrectionCandidate(17 * S, rising: true), "no deep rescue");
            Assert(NecromancyPolicy.IsSinkCorrectionCandidate(17 * S, rising: false), "resume after rise");
        });

        // ---- parser ----
        Run("all fields parse with invariant decimals and any key case", () =>
        {
            var errors = new List<string>();
            var p = NecromancyPolicy.ParseMinionProfile(" Teleport=60,follow_start=8,follow_stop=2.5, formation_radius=3,enemy_search_radius=15," +
                "follow_speed=1.5,avoid_radius=1,avoid_speed=0.75,stuck=OFFFOLLOW ", errors);
            Equal(new MinionProfile(60, 8, 2.5, 3, 15, 1.5, 1, 0.75, StuckHoldMode.OffFollow), p);
            Equal(0, errors.Count);
        });
        Run("unknown keys are ignored without an error (forward compatible)", () =>
        {
            var errors = new List<string>();
            Equal(new MinionProfile(FollowStart: 4), NecromancyPolicy.ParseMinionProfile("future_key=1,follow_start=4", errors));
            Equal(0, errors.Count);
        });
        Run("malformed values are reported once each and leave the field unset", () =>
        {
            var errors = new List<string>();
            var p = NecromancyPolicy.ParseMinionProfile("teleport=NaN,follow_start=-1,follow_stop=,stuck=bad,avoid_speed=1e100,missing_equals", errors);
            Equal(new MinionProfile(), p);
            Equal(6, errors.Count);
            Assert(errors.Any(e => e.Contains("stuck=bad")), "bad stuck mode named in the error");
        });
        Run("a later valid value wins; a later invalid value keeps the earlier one", () =>
        {
            var errors = new List<string>();
            Equal(new MinionProfile(TeleportDistance: 50, StuckHold: StuckHoldMode.Never),
                NecromancyPolicy.ParseMinionProfile("teleport=40,teleport=50,teleport=-3,stuck=vanilla,stuck=never", errors));
            Equal(1, errors.Count);
        });
        Run("empty and null text give an empty profile", () =>
        {
            var errors = new List<string>();
            Equal(new MinionProfile(), NecromancyPolicy.ParseMinionProfile("", errors));
            Equal(new MinionProfile(), NecromancyPolicy.ParseMinionProfile(null, errors));
            Equal(0, errors.Count);
        });

        // ---- overrides ----
        Run("overrides resolve decimal GUIDs, last entry wins, bad entries are reported", () =>
        {
            var errors = new List<string>();
            var o = NecromancyPolicy.ParseMinionProfileOverrides(
                "42:stuck=never; bad-guid:teleport=99; missing_colon; 0:teleport=1; 77:follow_speed=x,follow_stop=3; 42:teleport=50,stuck=never", errors);
            Equal(2, o.Count);
            Equal(new MinionProfile(TeleportDistance: 50, StuckHold: StuckHoldMode.Never), o[42]);
            Equal(new MinionProfile(FollowStop: 3), o[77]);
            Equal(4, errors.Count);
            Assert(errors.Any(e => e.Contains("npc:77") && e.Contains("follow_speed")), "field error names its NPC");
        });

        // ---- selection ----
        var boss = new MinionProfile(TeleportDistance: 60, StuckHold: StuckHoldMode.Never);
        var tiers = new Dictionary<string, MinionProfile>
        {
            ["boss"] = boss, ["giant"] = new(TeleportDistance: 30), ["elite"] = new(FollowStart: 6), ["normal"] = new(StuckHold: StuckHoldMode.Vanilla),
        };
        var overrides = new Dictionary<long, MinionProfile> { [NecromancyPolicy.WarrickBossNpc] = new(FollowSpeed: 2) };
        Run("an NPC override beats its tier and is named npc:<guid>", () =>
        {
            var (name, p) = NecromancyPolicy.SelectMinionProfile(NecromancyPolicy.WarrickBossNpc, 3, tiers, overrides);
            Equal("npc:" + NecromancyPolicy.WarrickBossNpc, name);
            Equal(new MinionProfile(FollowSpeed: 2), p);
        });
        Run("EnemyType Boss/Giant/Elite pick their tier", () =>
        {
            Equal(("boss", boss), NecromancyPolicy.SelectMinionProfile(NecromancyPolicy.WarrickEnemyNpc, 3, tiers, overrides));
            Equal(("giant", tiers["giant"]), NecromancyPolicy.SelectMinionProfile(NecromancyPolicy.WarrickEnemyNpc, 1, tiers, overrides));
            Equal(("elite", tiers["elite"]), NecromancyPolicy.SelectMinionProfile(5, 2, tiers, overrides));
        });
        Run("Normal, Critters, PlotEnemy and unknown types use normal", () =>
        {
            foreach (int t in new[] { 0, 4, 5, 99, -1 })
                Equal(("normal", tiers["normal"]), NecromancyPolicy.SelectMinionProfile(5, t, tiers, overrides));
        });
        Run("unresolved NpcData falls back to the normal profile, named default", () =>
        {
            Equal(("default", tiers["normal"]), NecromancyPolicy.SelectMinionProfile(null, null, tiers, overrides));
        });

        // ---- default stuck mode (fix on top of 190990c) ----
        Run("a profile without stuck= keeps the documented default offfollow, not vanilla", () =>
        {
            Equal(StuckHoldMode.OffFollow, NecromancyPolicy.StuckModeOf(new MinionProfile(TeleportDistance: 50)));
            Equal(StuckHoldMode.OffFollow, NecromancyPolicy.StuckModeOf(new MinionProfile()));
            Equal(StuckHoldMode.OffFollow, NecromancyPolicy.StuckModeOf(null));
            var errors = new List<string>();
            var o = NecromancyPolicy.ParseMinionProfileOverrides("123:teleport=50", errors);
            Equal(StuckHoldMode.OffFollow, NecromancyPolicy.StuckModeOf(o[123]));
        });
        Run("an explicit stuck= is kept", () =>
        {
            foreach (var m in new[] { StuckHoldMode.Vanilla, StuckHoldMode.OffFollow, StuckHoldMode.Never })
                Equal(m, NecromancyPolicy.StuckModeOf(new MinionProfile(StuckHold: m)));
        });

        // ---- per-minion stuck hold ----
        Run("offfollow is exactly the 0.16.1 rule", () =>
        {
            foreach (bool following in new[] { false, true })
            foreach (bool inRange in new[] { false, true })
            foreach (bool near in new[] { false, true })
            foreach (long held in new[] { 0L, 9 * S, 11 * S })
            foreach (int max in new[] { 0, 10 })
            foreach (long? hit in new long?[] { null, 19 * S, 10 * S })
                Equal(NecromancyPolicy.ShouldHoldStuckTeleport(following, inRange, near, held, max, 20 * S, hit),
                      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, following, inRange, near, held, max, 20 * S, hit));
        });
        Run("never holds a following minion like an off-follow one (a recent hit extends past the cap)", () =>
        {
            Assert(!NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, true, true, false, 11 * S, 10, 20 * S, 19 * S), "offfollow: following capped at 10 s");
            Assert(NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 11 * S, 10, 20 * S, 19 * S), "never: recent hit extends");
            Assert(!NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 11 * S, 10, 20 * S, null), "never: no hit, past cap");
            Assert(NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 11 * S, 0, 20 * S, null), "never: 0 = unlimited off-follow rule");
            Assert(!NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, false, false, 0, 0, 20 * S, 20 * S), "never: out of range is not held");
        });
        Run("vanilla never holds, even near the owner", () =>
        {
            foreach (bool following in new[] { false, true })
            foreach (bool near in new[] { false, true })
                Assert(!NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Vanilla, following, true, near, 0, 0, 20 * S, 20 * S), "vanilla held");
        });

        // ---- round 2: spacing rings ----
        Run("spacing= parses; a profile without it uses the tier default", () =>
        {
            var errors = new List<string>();
            var p = NecromancyPolicy.ParseMinionProfile("spacing=2.5", errors);
            Equal(new MinionProfile(Spacing: 2.5), p);
            Equal(0, errors.Count);
            Equal(2.5, NecromancyPolicy.SpacingOf(p, 0));
            Equal(1.5, NecromancyPolicy.SpacingOf(new MinionProfile(TeleportDistance: 40), 3));   // Boss
            Equal(1.2, NecromancyPolicy.SpacingOf(new MinionProfile(), 1));                       // Giant
            Equal(0.8, NecromancyPolicy.SpacingOf(null, 2));                                      // Elite
            Equal(0.5, NecromancyPolicy.SpacingOf(null, 0));
            Equal(0.5, NecromancyPolicy.SpacingOf(null, null));
            Equal(0.0, NecromancyPolicy.SpacingOf(NecromancyPolicy.ParseMinionProfile("spacing=0", errors), 3));
        });
        Run("rings: one each, small personal radius innermost, gap = both radii", () =>
        {
            var rings = NecromancyPolicy.AssignRings(new (ulong, double, double)[] { (30, 2, 1.5), (20, 2, 0.5), (10, 2, 0.5), (40, 2, 1.5) });
            Equal(4, rings.Count);
            Equal(2.0, rings[10]);            // base radius wins over clearance 1 + 0.5
            Equal(3.0, rings[20]);            // 2 + 0.5 + 0.5
            Equal(5.0, rings[30]);            // 3 + 0.5 + 1.5
            Equal(8.0, rings[40]);            // 5 + 1.5 + 1.5
        });
        Run("rings: a lone big minion keeps clear of the owner; a larger base radius is kept", () =>
        {
            Equal(2.5, NecromancyPolicy.AssignRings(new (ulong, double, double)[] { (1, 2, 1.5) })[1]);
            var rings = NecromancyPolicy.AssignRings(new (ulong, double, double)[] { (1, 6, 0.5), (2, 2, 0.5) });
            Equal(6.0, rings[1]);
            Equal(7.0, rings[2]);             // never inside the ring before it
        });
        Run("rings: spacing 0, negative or NaN leaves the minion out", () =>
        {
            var rings = NecromancyPolicy.AssignRings(new (ulong, double, double)[] { (1, 2, 0), (2, 2, -1), (3, 2, double.NaN), (4, 2, 0.5) });
            Equal(1, rings.Count);
            Equal(2.0, rings[4]);
            Equal(0, NecromancyPolicy.AssignRings(new (ulong, double, double)[0]).Count);
        });
        Run("a ring only pulls inward", () =>
        {
            Equal(5.0, NecromancyPolicy.EffectiveRing(9, 2, 5));      // outside: walk in to the ring
            Equal(3.5, NecromancyPolicy.EffectiveRing(3.5, 2, 5));    // inside: stay where it stands
            Equal(2.0, NecromancyPolicy.EffectiveRing(0.5, 2, 5));    // closer than the shipped radius: shipped behavior
            Equal(2.0, NecromancyPolicy.EffectiveRing(9, 2, 2));      // ring == base
            Equal(5.0, NecromancyPolicy.EffectiveRing(double.NaN, 2, 5));
        });
        Run("follow start of a ringed minion lies outside its rest distance and never shrinks", () =>
        {
            Equal(7.0, NecromancyPolicy.RestDistance(5, 2));
            Equal(8.0, NecromancyPolicy.RingFollowStart(3, 5, 2));
            Equal(12.0, NecromancyPolicy.RingFollowStart(12, 5, 2));
            Assert(NecromancyPolicy.RingFollowStart(3, 2, 2) > NecromancyPolicy.RestDistance(2, 2), "start inside rest distance");
        });

        // ---- round 2: assist teleport ----
        var idleFar = new (double, bool, bool, bool)[] { (20, false, true, true), (12, false, false, true), (15, false, false, true) };
        var allBusy = new (double, bool, bool, bool)[] { (20, false, true, true), (12, false, true, true) };
        Run("assist: an idle minion comes at once, the closest one, whatever the owner's health", () =>
        {
            Equal((1, AssistReason.IdleMinion), NecromancyPolicy.ChooseAssist(true, 1.0, 0.5, idleFar, 100, 6));
            Equal((1, AssistReason.IdleMinion), NecromancyPolicy.ChooseAssist(true, null, 0.5, idleFar, 100, 6));
        });
        Run("assist: when every minion is fighting, one comes only under the health threshold", () =>
        {
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(true, 0.5, 0.5, allBusy, 100, 6));
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(true, null, 0.5, allBusy, 100, 6));
            Equal((1, AssistReason.LowHealth), NecromancyPolicy.ChooseAssist(true, 0.49, 0.5, allBusy, 100, 6));
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(true, 0.0, 0.0, allBusy, 100, 6));   // threshold 0 = never
        });
        Run("assist: nothing out of combat, inside the cooldown, with a minion nearby or without minions", () =>
        {
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(false, 0.1, 0.5, idleFar, 100, 6));
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(true, 0.1, 0.5, idleFar, 5.9, 6));
            Equal((1, AssistReason.IdleMinion), NecromancyPolicy.ChooseAssist(true, 0.1, 0.5, idleFar, 6, 6));
            var oneNear = new (double, bool, bool, bool)[] { (20, false, false, true), (4, true, true, true) };
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(true, 0.1, 0.5, oneNear, 100, 6));
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(true, 0.1, 0.5, new (double, bool, bool, bool)[0], 100, 6));
        });
        Run("assist: a minion playing its entrance is skipped; the next rule still applies", () =>
        {
            var entrance = new (double, bool, bool, bool)[] { (12, false, false, false), (20, false, true, true) };
            Equal((-1, AssistReason.None), NecromancyPolicy.ChooseAssist(true, 0.9, 0.5, entrance, 100, 6));
            Equal((1, AssistReason.LowHealth), NecromancyPolicy.ChooseAssist(true, 0.2, 0.5, entrance, 100, 6));
        });
        Run("assist: fighting = dealt damage in the last 5 seconds; near = inside the radius on the same level", () =>
        {
            Assert(NecromancyPolicy.MinionFighting(20 * S, 15 * S), "hit 5 s ago");
            Assert(!NecromancyPolicy.MinionFighting(20 * S, 15 * S - 1), "hit just over 5 s ago");
            Assert(!NecromancyPolicy.MinionFighting(20 * S, null), "never hit");
            Assert(!NecromancyPolicy.MinionFighting(20 * S, 21 * S), "hit in the future (rollback)");
            Assert(NecromancyPolicy.AssistNear(6, 3, 6), "edge of the radius");
            Assert(!NecromancyPolicy.AssistNear(6.1, 0, 6), "outside the radius");
            Assert(!NecromancyPolicy.AssistNear(1, -3.1, 6), "another floor");
        });
        Run("assist: after the teleport only a target away from the owner is dropped", () =>
        {
            Equal(12.0, NecromancyPolicy.AssistTargetKeepRadius(6));
            Equal(40.0, NecromancyPolicy.AssistTargetKeepRadius(20));
            Assert(!NecromancyPolicy.AssistDropsTarget(12, 12), "target at the keep radius");
            Assert(NecromancyPolicy.AssistDropsTarget(12.1, 12), "target beyond the keep radius");
        });
        Run("owner health ratio from FP raw values; nonsense reads as unknown", () =>
        {
            Equal(0.5, NecromancyPolicy.HealthRatio(50 * S, 100 * S));
            Equal(0.0, NecromancyPolicy.HealthRatio(0, 100 * S));
            Equal(1.0, NecromancyPolicy.HealthRatio(130 * S, 100 * S));   // over the cap (buff) still reads full
            Equal(null, NecromancyPolicy.HealthRatio(50 * S, 0));
            Equal(null, NecromancyPolicy.HealthRatio(-1, 100 * S));
            Equal(null, NecromancyPolicy.HealthRatio(900 * S, 100 * S));
        });
        Run("assist settings are clamped", () =>
        {
            Equal(2f, NecromancyPolicy.ClampAssistRadius(0));
            Equal(30f, NecromancyPolicy.ClampAssistRadius(500));
            Equal(6f, NecromancyPolicy.ClampAssistRadius(float.NaN));
            Equal(1f, NecromancyPolicy.ClampAssistHealthRatio(3));
            Equal(0f, NecromancyPolicy.ClampAssistHealthRatio(-1));
            Equal(1f, NecromancyPolicy.ClampAssistCooldown(0));
        });

        // ---- T-145 hot-path slimming ----
        Run("no-minion frame hook fast path and nav probe switch", () =>
        {
            Assert(!NecromancyPolicy.ShouldRunMinionFrameHook(0), "zero minions in frame skips regen/SearchPath/AreAllies");
            Assert(!NecromancyPolicy.ShouldRunMinionFrameHook(0, hasRetiredOfflineSources: false), "zero minions and no retired sources skips damage hook");
            Assert(NecromancyPolicy.ShouldRunMinionFrameHook(1), "active minion runs hook");
            Assert(NecromancyPolicy.ShouldRunMinionFrameHook(0, hasRetiredOfflineSources: true), "retired offline damage source still checked");
            Assert(!NecromancyPolicy.ShouldInstallNavProbe(false), "nav probe off by default");
            Assert(NecromancyPolicy.ShouldInstallNavProbe(true), "nav probe installs when enabled");
            Equal(1500, NecromancyPolicy.MissingViewFallbackScanIntervalMs);
        });

        Run("ground-rise FindObjectsOfType fallback throttles to 1 s and runs at most once per expiry burst", () =>
        {
            var gate = new NecromancyIntervalGate();
            bool expiringDone = false;
            Equal(1000, MinionGroundRisePolicy.FallbackScanIntervalMs);
            Assert(!MinionGroundRisePolicy.ShouldRunFallbackScan(false, false, ref expiringDone, ref gate, 100), "empty pending skips scan");
            Assert(MinionGroundRisePolicy.ShouldRunFallbackScan(true, false, ref expiringDone, ref gate, 100), "first pending tick scans");
            Assert(!MinionGroundRisePolicy.ShouldRunFallbackScan(true, false, ref expiringDone, ref gate, 500), "throttled inside 1000 ms");
            Assert(MinionGroundRisePolicy.ShouldRunFallbackScan(true, false, ref expiringDone, ref gate, 1100), "scans again at 1000 ms");
            Assert(!MinionGroundRisePolicy.ShouldRunFallbackScan(true, false, ref expiringDone, ref gate, 1500), "throttled before expiry");
            // First expiring tick forces one scan, then throttles instead of scanning every frame.
            Assert(MinionGroundRisePolicy.ShouldRunFallbackScan(true, true, ref expiringDone, ref gate, 1600), "expiring request forces one scan");
            Assert(!MinionGroundRisePolicy.ShouldRunFallbackScan(true, true, ref expiringDone, ref gate, 1616), "expiring burst does not scan every frame");
            Assert(MinionGroundRisePolicy.ShouldRunFallbackScan(true, true, ref expiringDone, ref gate, 2600), "next interval scans again");
            Assert(!MinionGroundRisePolicy.ShouldRunFallbackScan(false, false, ref expiringDone, ref gate, 2616), "clearing pending resets expiring flag");
            Assert(!expiringDone, "expiring flag cleared");
        });

        Run("T-139 entities spawned by a raised minion join its team, inherit raised status, and get nav data", () =>
        {
            const long P = NecromancyPolicy.TeamPlayersNoFF, E = NecromancyPolicy.TeamEnemies;
            var team = NecromancyPolicy.SpawnedMinionFix.Team;
            var nav = NecromancyPolicy.SpawnedMinionFix.Nav;
            var kill = NecromancyPolicy.SpawnedMinionFix.Kill;
            var promote = NecromancyPolicy.SpawnedMinionFix.Promote;
            var none = NecromancyPolicy.SpawnedMinionFix.None;
            // Broken Vow minion's shield / Siren split / Boomer worm: enemy team, no nav data, creator has both.
            Equal(team | nav | promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, E, true, false));
            // Child that already got nav data at spawn changes team and inherits raised status.
            Equal(team | promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, E, true, true));
            // Config off keeps the team and skips promotion, still repairs missing nav data.
            Equal(nav, NecromancyPolicy.PlanSpawnedMinion(true, false, false, P, E, true, false));
            Equal(none, NecromancyPolicy.PlanSpawnedMinion(true, false, false, P, E, true, true));
            // No nav source anywhere: remove it instead of throwing every tick.
            Equal(kill, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, E, false, false));
            // Vanilla boss spawning its own child, or an entity already marked raised: untouched.
            Equal(none, NecromancyPolicy.PlanSpawnedMinion(false, false, true, E, E, true, false));
            Equal(none, NecromancyPolicy.PlanSpawnedMinion(true, true, true, P, E, true, false));
            // Same team and nav already present, or creator team unknown: still promotes for look/cap/lineage.
            Equal(promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, P, true, true));
            Equal(promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, 0, E, true, true));
            // Spawned entity without a TeamComponent: no team write, nav repair + promote still apply.
            Equal(promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, 0, true, true));
            Equal(nav | promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, 0, true, false));
            // Stale nav index on spawned child (e.g. nav=21 while creator is on nav=58/78) overwrites with creator nav.
            Equal(team | nav | promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, E, true, true, navDiffers: true));
            Equal(nav | promote, NecromancyPolicy.PlanSpawnedMinion(true, false, true, P, P, true, true, navDiffers: true));
            Equal(nav, NecromancyPolicy.PlanSpawnedMinion(true, false, false, P, E, true, true, navDiffers: true));
            // T-139 AttachShield cleanup: only raised minions without a valid NpcSpawner need pre-attach cleanup.
            Assert(NecromancyPolicy.NeedsAttachShieldCleanup(true, false), "raised minion without NpcSpawner");
            Assert(!NecromancyPolicy.NeedsAttachShieldCleanup(true, true), "raised minion with valid NpcSpawner");
            Assert(!NecromancyPolicy.NeedsAttachShieldCleanup(false, false), "vanilla boss without NpcSpawner");
            Assert(!NecromancyPolicy.NeedsAttachShieldCleanup(false, true), "vanilla boss with NpcSpawner");
            // Global 5-minion cap for new summons while allowing existing splits/children past 5.
            Equal(0, NecromancyPolicy.EffectiveBossCount(0, 0, 1));
            Equal(0, NecromancyPolicy.EffectiveBossCount(0, 4, 1));
            // Broken Vow itself died (direct=0) while only its detached shield stays alive (total=1 < 5): allow re-summon.
            Equal(0, NecromancyPolicy.EffectiveBossCount(0, 1, 1));
            Equal(1, NecromancyPolicy.EffectiveBossCount(0, 5, 1));
            Equal(3, NecromancyPolicy.EffectiveBossCount(0, 8, 3));
            Equal(4, NecromancyPolicy.EffectiveBossCount(4, 6, 3));
        });

        Console.WriteLine(_tests - _failures + "/" + _tests + " passed");
        return _failures == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        _tests++;
        try { test(); Console.WriteLine("PASS " + name); }
        catch (Exception e) { _failures++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
    }

    private static void Assert(bool ok, string what) { if (!ok) throw new Exception(what); }
    private static void Equal<T>(T expected, T actual)
    {
        if (!Equals(expected, actual)) throw new Exception("expected " + expected + ", got " + actual);
    }
}
