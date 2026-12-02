using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;

internal static class Program
{
    private static int _tests;
    private static int _failures;

    private static int Main()
    {
        Run("Module A: ArenaF1 FloorType activation positive and negative cases", TestArenaF1);
        Run("Module B: HiddenBoon whitelist completeness and non-overlap with blocklist", TestHiddenBoonsWhitelist);
        Run("Module B: HiddenBoon negative cases reject NYI/POC shells, unsafe boons, disabled toggles, active weights", TestHiddenBoonsNegative);
        Run("Module C1: FifthTrial 7-boss director sequence and QDB playlist validation", TestFifthTrialDirectorsAndPlaylist);
        Run("Module C1: FifthTrial defeat-flag bypass, fallback clear, and fifth ritual bowl isolation", TestFifthTrialRuntimePolicies);
        Run("Module C2: Keepers 3-boss coordinator parameter validation positive and negative cases", TestKeepersCoordinator);
        Run("Module C2: Keepers Third-Trial protection and Bounty Elites metadata verification", TestKeepersScopeAndBountyElites);
        Run("T-072: Keepers live council formation, gating, PureId mapping, and tracker lifecycle", TestKeepersCouncilPolicyAndTracker);

        Console.WriteLine($"Crucible expansion tests: {_tests - _failures}/{_tests} passed (pure managed policy checks; no game DLL execution).");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestArenaF1()
    {
        Assert(ArenaF1Policy.ArenaF1FloorGuid == 663449030134706965L, "ArenaF1 GUID mismatch");
        Assert(ArenaF1Policy.ShouldPatchFloorType(true, ArenaF1Policy.ArenaF1FloorGuid, ArenaF1Policy.FloorTypeUnknown),
            "Should patch ArenaF1 when enabled and Unknown(0)");
        Assert(!ArenaF1Policy.ShouldPatchFloorType(false, ArenaF1Policy.ArenaF1FloorGuid, ArenaF1Policy.FloorTypeUnknown),
            "Must not patch ArenaF1 when disabled");
        Assert(!ArenaF1Policy.ShouldPatchFloorType(true, ArenaF1Policy.ArenaF1FloorGuid + 1, ArenaF1Policy.FloorTypeUnknown),
            "Must not patch foreign floor GUID");
        Assert(!ArenaF1Policy.ShouldPatchFloorType(true, ArenaF1Policy.ArenaF1FloorGuid, ArenaF1Policy.FloorTypeArena),
            "Must not re-patch already Arena(2) floor");
        Assert(!ArenaF1Policy.ShouldPatchFloorType(true, ArenaF1Policy.ArenaF1FloorGuid, 6),
            "Must not patch Boss(6) floor");
        Assert(ArenaF1Policy.IsActivated(ArenaF1Policy.ArenaF1FloorGuid, ArenaF1Policy.FloorTypeArena),
            "Activation check failed for Arena(2)");
        Assert(!ArenaF1Policy.IsActivated(ArenaF1Policy.ArenaF1FloorGuid, ArenaF1Policy.FloorTypeUnknown),
            "Unknown(0) must not count as activated");
    }

    private static void TestHiddenBoonsWhitelist()
    {
        // All 11 explicitly requested real-logic boons + 02FlameTrailNYI prereq + 04PhoenixRebirth + 5 safe skip boons
        long[] requiredCore =
        {
            2902351326500157471L, // 06RunicSacrifice
            87699802198556819L,   // 05VitalTransference
            2862307193167218664L, // 04DarkPact
            1137803178330076320L, // 01BerserkerNYI
            3388892187158920679L, // 04SacralShield
            4457190777438040766L, // 03PyroclasmNYI
            21303378460571117L,   // 02UntamedVolleyNYI
            2503809686373480556L, // 05ElectrifiedNYI
            778376723834535976L,  // 02CorruptedHeart
            3703123754048556086L, // 01RunicSurge
            2701985726094328268L, // 01MightOfEchoes
            3374141076331586186L, // 02FlameTrailNYI (prereq for 03PyroclasmNYI)
            2092373439457192521L, // 04PhoenixRebirth
        };

        var seen = new HashSet<long>();
        foreach (var spec in HiddenBoonPolicy.Whitelist)
        {
            Assert(seen.Add(spec.Guid), "Duplicate boon GUID in whitelist: " + spec.Guid);
            Assert(!HiddenBoonPolicy.IsExcluded(spec.Guid), "Whitelisted boon appears in blocklist: " + spec.Name);
            Assert(spec.RestoredWeightRaw == HiddenBoonPolicy.DefaultRestoredWeightRaw, "Unexpected restored weight for " + spec.Name);
            Assert(HiddenBoonPolicy.TryGetRestoredWeightRaw(spec.Guid, true, true, 0L, out long w) && w == 65536L,
                "Expected weight 65536 for whitelisted boon " + spec.Name);
        }

        foreach (long guid in requiredCore)
            Assert(HiddenBoonPolicy.TryGetSpec(guid, out _), "Required boon missing from whitelist: " + guid);

        // Verify 03PyroclasmNYI prerequisite (02FlameTrailNYI) is also enabled in whitelist.
        Assert(HiddenBoonPolicy.TryGetSpec(4457190777438040766L, out var pyro) &&
               HiddenBoonPolicy.TryGetSpec(pyro.PrerequisiteBoonGuid, out _),
            "03PyroclasmNYI prerequisite 02FlameTrailNYI must be whitelisted");

        Assert(HiddenBoonPolicy.Whitelist.Count(x => x.Group == HiddenBoonGroup.SkipFloor) == 5,
            "Expected 5 verified safe skip-floor boons");
    }

    private static void TestHiddenBoonsNegative()
    {
        // Every empty NYI/POC shell and unsafe SetNextRoom/EndRun boon MUST be rejected.
        long[] mustReject =
        {
            1659269776619311456L, // 01StormcallerNYI
            2455247063737405648L, // 02GlacialArmorNYI
            54723746798135979L,   // 02IndestructibleGearNYI
            1863939797294114655L, // 03ChainLightningNYI
            501134844363987931L,  // 04BallLightningNYI
            2811120199357809035L, // 04LightningRodNYI
            1377297221169990519L, // 01KnightsCharisma
            1427239551421161284L, // 01ChampionsCharisma
            1088135262694188868L, // 01KingsCharisma
            1952785076291541938L, // hellFireAuraPOC
            1591768809050580187L, // iceAuraPOC
            1578122702486822458L, // lightningAuraPOC
            1103718304594769697L, // plagueAuraPOC
            2793907989019758282L, // 03PendingRespite (unbounded SetNextRoom)
            3310139721533828091L, // 02ShortRespite (SetNextRoom + EndAfterXRooms=1)
        };

        foreach (long guid in mustReject)
        {
            Assert(HiddenBoonPolicy.IsExcluded(guid), "Shell/unsafe boon missing from blocklist: " + guid);
            Assert(!HiddenBoonPolicy.TryGetRestoredWeightRaw(guid, true, true, 0L, out _),
                "Shell/unsafe boon must NEVER be enabled: " + guid);
        }

        // Toggle isolation
        Assert(!HiddenBoonPolicy.TryGetRestoredWeightRaw(2902351326500157471L, false, true, 0L, out _),
            "Combat boon must not enable when enableHiddenBoons=false");
        Assert(!HiddenBoonPolicy.TryGetRestoredWeightRaw(2092373439457192521L, false, true, 0L, out _),
            "Revive boon must not enable when enableHiddenBoons=false");
        Assert(HiddenBoonPolicy.TryGetRestoredWeightRaw(2380485671864939854L, false, true, 0L, out _),
            "Skip-floor boon should enable when enableSkipFloorBoons=true");
        Assert(!HiddenBoonPolicy.TryGetRestoredWeightRaw(2380485671864939854L, true, false, 0L, out _),
            "Skip-floor boon must not enable when enableSkipFloorBoons=false");

        // Never overwrite already active weight (>0) or unknown/zero GUID
        Assert(!HiddenBoonPolicy.TryGetRestoredWeightRaw(2902351326500157471L, true, true, 65536L, out _),
            "Must not overwrite boon with existing positive weight");
        Assert(!HiddenBoonPolicy.TryGetRestoredWeightRaw(0L, true, true, 0L, out _), "Zero GUID rejected");
        Assert(!HiddenBoonPolicy.TryGetRestoredWeightRaw(999999999999L, true, true, 0L, out _), "Unknown GUID rejected");
    }

    private static void TestFifthTrialDirectorsAndPlaylist()
    {
        Assert(FifthTrialPolicy.BossDirectors.Length == FifthTrialPolicy.ExpectedBossCount, "Expected 7 BossHorde directors");
        var strategySet = new HashSet<long>();
        var zoneSet = new HashSet<int>();
        for (int i = 0; i < FifthTrialPolicy.BossDirectors.Length; i++)
        {
            var d = FifthTrialPolicy.BossDirectors[i];
            Assert(d.WaveIndex == i, "WaveIndex must be sequential 0..6");
            Assert(strategySet.Add(d.StrategyGuid), "Duplicate strategy GUID: " + d.StrategyGuid);
            Assert(zoneSet.Add(d.ZoneGuid), "Duplicate zone GUID: " + d.ZoneGuid);
            Assert(d.WaveControlledSpawnerIds.Length >= 1, "Missing wave spawner for " + d.Name);
            Assert(FifthTrialPolicy.TryGetBossDirector(d.StrategyGuid, out var found) && found.Name == d.Name,
                "Lookup failed for " + d.Name);
        }

        // Verify SpiderHorse has both mounted + dismounted spawners and Executioner has world-event flag
        Assert(FifthTrialPolicy.TryGetBossDirector(752558447995206197L, out var spider) && spider.WaveControlledSpawnerIds.Length == 2,
            "SpiderHorse must track 2 wave spawners");
        Assert(FifthTrialPolicy.TryGetBossDirector(FifthTrialPolicy.ExecutionerStrategyGuid, out var exec) && exec.HasWorldEventDefeatFlag,
            "Executioner must record world-event defeat flag");

        // Shipped playlist invariant validation + negative mutations
        Assert(FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 4, FifthTrialPolicy.SpawnPointGuid, 2,
            false, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 4),
            "Valid shipped fifth playlist rejected");

        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid + 1, 4, FifthTrialPolicy.SpawnPointGuid, 2,
            false, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 4), "Wrong GUID accepted");
        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 2, FifthTrialPolicy.SpawnPointGuid, 2,
            false, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 4), "Non-BossHorde type accepted");
        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 4, FifthTrialPolicy.SpawnPointGuid + 1, 2,
            false, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 4), "Wrong SpawnPoint accepted");
        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 4, FifthTrialPolicy.SpawnPointGuid, 3,
            false, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 4), "Wrong entry count accepted");
        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 4, FifthTrialPolicy.SpawnPointGuid, 2,
            true, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 4), "Randomized entry0 accepted");
        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 4, FifthTrialPolicy.SpawnPointGuid, 2,
            false, FifthTrialPolicy.BossFloorGuid + 1, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 4), "Wrong boss floor accepted");
        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 4, FifthTrialPolicy.SpawnPointGuid, 2,
            false, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid + 1, true, 4), "Wrong nugget accepted");
        Assert(!FifthTrialPolicy.ValidateShippedPlaylist(
            FifthTrialPolicy.FifthPlaylistGuid, 4, FifthTrialPolicy.SpawnPointGuid, 2,
            false, FifthTrialPolicy.BossFloorGuid, FifthTrialPolicy.BossRushHordeNuggetGuid, true, 2), "Non-reward entry1 accepted");
    }

    private static void TestFifthTrialRuntimePolicies()
    {
        // Repeatable boss defeat-flag bypass
        foreach (var d in FifthTrialPolicy.BossDirectors)
            Assert(FifthTrialPolicy.ShouldBypassDefeatedCheck(true, true, FifthTrialPolicy.FifthPlaylistGuid, d.StrategyGuid),
                "Should bypass defeated check in BossHorde for " + d.Name);

        Assert(!FifthTrialPolicy.ShouldBypassDefeatedCheck(false, true, FifthTrialPolicy.FifthPlaylistGuid, FifthTrialPolicy.ExecutionerStrategyGuid),
            "Must not bypass when disabled");
        Assert(!FifthTrialPolicy.ShouldBypassDefeatedCheck(true, false, FifthTrialPolicy.FifthPlaylistGuid, FifthTrialPolicy.ExecutionerStrategyGuid),
            "Must not bypass outside Crucible run");
        Assert(!FifthTrialPolicy.ShouldBypassDefeatedCheck(true, true, TrialRepairPolicy.PlaylistGuid, FifthTrialPolicy.ExecutionerStrategyGuid),
            "Must not bypass on Second Trial playlist");
        Assert(!FifthTrialPolicy.ShouldBypassDefeatedCheck(true, true, FourthTrialPolicy.PrivatePlaylistGuid, FifthTrialPolicy.ExecutionerStrategyGuid),
            "Must not bypass on Fourth Trial playlist");
        Assert(!FifthTrialPolicy.ShouldBypassDefeatedCheck(true, true, FifthTrialPolicy.FifthPlaylistGuid, 12345L),
            "Must not bypass for foreign strategy GUID");

        // Fallback floor finish
        Assert(FifthTrialPolicy.ShouldMarkBossHordeFloorFinished(true, true, FifthTrialPolicy.FifthPlaylistGuid, 7, 7, false),
            "Should mark finished at 7/7 verified active BossHorde");
        Assert(!FifthTrialPolicy.ShouldMarkBossHordeFloorFinished(false, true, FifthTrialPolicy.FifthPlaylistGuid, 7, 7, false),
            "Predicted frame must not mark finished");
        Assert(!FifthTrialPolicy.ShouldMarkBossHordeFloorFinished(true, false, FifthTrialPolicy.FifthPlaylistGuid, 7, 7, false),
            "Inactive director must not mark finished");
        Assert(!FifthTrialPolicy.ShouldMarkBossHordeFloorFinished(true, true, TrialRepairPolicy.PlaylistGuid, 7, 7, false),
            "Second trial must not trigger BossHorde finish");
        Assert(!FifthTrialPolicy.ShouldMarkBossHordeFloorFinished(true, true, FifthTrialPolicy.FifthPlaylistGuid, 6, 7, false),
            "6/7 must not mark finished");
        Assert(!FifthTrialPolicy.ShouldMarkBossHordeFloorFinished(true, true, FifthTrialPolicy.FifthPlaylistGuid, 7, 7, true),
            "Already finished room must not re-fire");

        // Fifth ritual bowl isolation
        long a = TrialRepairPolicy.OfferingGuid, b = RitualViewPolicy.BowlDataGuid;
        Assert(RitualViewPolicy.ShouldCreateFifth(a, b, FifthTrialPolicy.BowlName, true, true, 1, true, true),
            "Fifth bowl should create when enabled");
        Assert(!RitualViewPolicy.ShouldCreateFifth(a, b, FifthTrialPolicy.BowlName, true, true, 1, true, false),
            "Fifth bowl must not create when disabled");
        Assert(!RitualViewPolicy.ShouldCreateFifth(a, b, FourthTrialPolicy.BowlName, true, true, 1, true, true),
            "Fifth bowl rule must not consume fourth bowl");
        Assert(!RitualViewPolicy.ShouldCreateFourth(a, b, FifthTrialPolicy.BowlName, true, true, 1, true, true),
            "Fourth bowl rule must not consume fifth bowl");
        Assert(!RitualViewPolicy.ShouldCreate(a, b, FifthTrialPolicy.BowlName, true, true, 1, true),
            "Second bowl rule must not consume fifth bowl");
    }

    private static void TestKeepersCoordinator()
    {
        Assert(KeepersCoordinatorPolicy.IsPrivateGuid(KeepersCoordinatorPolicy.PrivateCoordinatorGuid),
            "Keepers coordinator GUID must use private high-bit prefix");
        Assert(KeepersCoordinatorPolicy.PrivateCoordinatorGuid != FourthTrialPolicy.PrivatePlaylistGuid &&
               KeepersCoordinatorPolicy.PrivateCoordinatorGuid != KeepersCoordinatorPolicy.ThirdTrialPrivatePlaylistGuid,
            "Keepers coordinator GUID collides with existing trial private GUIDs");

        var valid = KeepersCoordinatorPolicy.CreateDefaultParameters();
        Assert(KeepersCoordinatorPolicy.ValidateParameters(valid, out string err) && err == null,
            "Default Keepers coordinator parameters rejected: " + err);

        // Negative cases for every invariant checked by UpdateKeepers / SortAgentArray
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(null, out _), "Null parameters accepted");

        var zeroAgent = KeepersCoordinatorPolicy.CreateDefaultParameters(swordShield1PureId: 0L);
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(zeroAgent, out _), "Zero PureId accepted");

        var dupAgent = KeepersCoordinatorPolicy.CreateDefaultParameters(swordShield1PureId: 100L, swordShield2PureId: 100L, greatSwordPureId: 200L);
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(dupAgent, out _), "Duplicate PureIds accepted");

        var badRadius = KeepersCoordinatorPolicy.CreateDefaultParameters(); badRadius.ArenaRadiusRaw = 0L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badRadius, out _), "Zero ArenaRadius accepted");

        var badBlink = KeepersCoordinatorPolicy.CreateDefaultParameters(); badBlink.KeepersBlinkGuid = 0L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badBlink, out _), "Zero KeepersBlink accepted");

        var badGsDash = KeepersCoordinatorPolicy.CreateDefaultParameters(); badGsDash.GreatSwordDashGuid = 0L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badGsDash, out _), "Zero GreatSwordDash accepted");

        var badSsDash = KeepersCoordinatorPolicy.CreateDefaultParameters(); badSsDash.SwordShieldDashGuid = 0L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badSsDash, out _), "Zero SwordShieldDash accepted");

        var badGrab = KeepersCoordinatorPolicy.CreateDefaultParameters(); badGrab.SwordShieldGrabGuid = 0L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badGrab, out _), "Zero SwordShieldGrab accepted");

        var badCooldown = KeepersCoordinatorPolicy.CreateDefaultParameters(); badCooldown.DashCooldownMinRaw = 20L * 65536L; badCooldown.DashCooldownMaxRaw = 10L * 65536L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badCooldown, out _), "Inverted DashCooldown accepted");

        var badDist = KeepersCoordinatorPolicy.CreateDefaultParameters(); badDist.DashDistFromTargetRaw = -1L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badDist, out _), "Negative DashDistFromTarget accepted");

        var badGrabOffset = KeepersCoordinatorPolicy.CreateDefaultParameters(); badGrabOffset.SwordShieldGrabOffsetZRaw = 0L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badGrabOffset, out _), "Zero SwordShieldGrabOffsetZ accepted");

        var badWindow = KeepersCoordinatorPolicy.CreateDefaultParameters(); badWindow.GreatSwordGrabReleaseMinRaw = 65536L; badWindow.GreatSwordGrabReleaseMaxRaw = 65536L;
        Assert(!KeepersCoordinatorPolicy.ValidateParameters(badWindow, out _), "Zero-width GreatSwordGrabReleaseWindow accepted");
    }

    private static void TestKeepersScopeAndBountyElites()
    {
        // Keepers coordinator MUST NEVER touch Third Trial's 7-room dual-enemy balance.
        Assert(!KeepersCoordinatorPolicy.ShouldAllowCoordinatorBinding(true, KeepersCoordinatorPolicy.ThirdTrialPrivatePlaylistGuid),
            "Keepers binding must never allow Third Trial private playlist");
        Assert(!KeepersCoordinatorPolicy.ShouldAllowCoordinatorBinding(true, KeepersCoordinatorPolicy.ThirdTrialOriginalPlaylistGuid),
            "Keepers binding must never allow Third Trial original playlist");
        Assert(!KeepersCoordinatorPolicy.ShouldAllowCoordinatorBinding(false, FifthTrialPolicy.FifthPlaylistGuid),
            "Keepers binding must stay off when disabled");
        Assert(KeepersCoordinatorPolicy.ShouldAllowCoordinatorBinding(true, FifthTrialPolicy.FifthPlaylistGuid),
            "Keepers binding should allow Fifth Trial when enabled");
        Assert(KeepersCoordinatorPolicy.ShouldAllowCoordinatorBinding(true, 0L),
            "Keepers binding should allow standalone mode when enabled");

        // Bounty elites verification (Reaper Hammer + The Red Knife)
        Assert(KeepersCoordinatorPolicy.BountyElites.Length == 2, "Expected 2 bounty elite metadata specs");
        var reaper = KeepersCoordinatorPolicy.BountyElites.Single(x => x.NpcGuid == 3417361860364166744L);
        var redKnife = KeepersCoordinatorPolicy.BountyElites.Single(x => x.NpcGuid == 3289768531971344072L);
        Assert(KeepersCoordinatorPolicy.ValidateBountyElite(reaper, out _), "ReaperHammer spec invalid");
        Assert(KeepersCoordinatorPolicy.ValidateBountyElite(redKnife, out _), "TheRedKnife spec invalid");
        Assert(reaper.SignatureProjectileGuid == 3083362925826269557L, "ReaperHammer projectile GUID mismatch");
        Assert(redKnife.SignatureVfxGuid == 4083216405717982547L, "TheRedKnife trap VFX GUID mismatch");

        // Negative bounty elite validation
        var badElite = new BountyEliteSpec("bad", "bad", 0L, 1L, 1L, 1L, 1L, 0L, 1L, 2, 60);
        Assert(!KeepersCoordinatorPolicy.ValidateBountyElite(badElite, out _), "Zero NpcGuid bounty elite accepted");
        var nonElite = new BountyEliteSpec("bad", "bad", 1L, 1L, 1L, 1L, 1L, 0L, 1L, 0, 60);
        Assert(!KeepersCoordinatorPolicy.ValidateBountyElite(nonElite, out _), "Non-elite EnemyType accepted");

        Assert(!KeepersCoordinatorPolicy.ShouldAllowBountyEliteInjection(false, FifthTrialPolicy.FifthPlaylistGuid),
            "Bounty elite injection must stay off when disabled");
        Assert(KeepersCoordinatorPolicy.ShouldAllowBountyEliteInjection(true, FifthTrialPolicy.FifthPlaylistGuid),
            "Bounty elite injection allowed on Fifth Trial when enabled");
        Assert(!KeepersCoordinatorPolicy.ShouldAllowBountyEliteInjection(true, KeepersCoordinatorPolicy.ThirdTrialPrivatePlaylistGuid),
            "Bounty elite injection must never touch Third Trial");
    }

    private static void TestKeepersCouncilPolicyAndTracker()
    {
        // Gating checks: positive and every negative gate
        Assert(KeepersCouncilPolicy.CanSummon(true, true, true, true, true, 3.0, out string okErr) && okErr == null,
            "Valid summon conditions rejected: " + okErr);
        Assert(!KeepersCouncilPolicy.CanSummon(false, true, true, true, true, 3.0, out _), "Disabled feature accepted");
        Assert(!KeepersCouncilPolicy.CanSummon(true, false, true, true, true, 3.0, out _), "Unready excavation mode accepted");
        Assert(!KeepersCouncilPolicy.CanSummon(true, true, false, true, true, 3.0, out _), "Online session accepted");
        Assert(!KeepersCouncilPolicy.CanSummon(true, true, true, false, true, 3.0, out _), "Unready enemies accepted");
        Assert(!KeepersCouncilPolicy.CanSummon(true, true, true, true, false, 3.0, out _), "Missing coordinator asset accepted");
        Assert(!KeepersCouncilPolicy.CanSummon(true, true, true, true, true, 0.5, out _), "Cooldown violation accepted");

        // Triangle formation geometry
        var form = KeepersCouncilPolicy.ComputeTriangleFormation(10f, 5f, 20f, 0f, 1f);
        Assert(form.GreatSwordZ > form.SwordShield1Z && form.GreatSwordZ > form.SwordShield2Z,
            "GreatSword should lead the triangle ahead of the flanking sword-shield Keepers");
        Assert(form.SwordShield1X < form.SwordShield2X,
            "Left and right flanks should separate along lateral axis");
        Assert(Math.Abs(form.ArenaCenterX - (form.GreatSwordX + form.SwordShield1X + form.SwordShield2X) / 3f) < 0.001f,
            "ArenaCenterX should match triangle centroid");

        // Degenerate zero forward fallback must not produce NaN
        var zeroFwd = KeepersCouncilPolicy.ComputeTriangleFormation(0f, 0f, 0f, 0f, 0f);
        Assert(!float.IsNaN(zeroFwd.GreatSwordX) && !float.IsNaN(zeroFwd.GreatSwordZ), "Zero forward produced NaN");

        // PureId resolution
        Assert(KeepersCouncilPolicy.TryResolvePureId(101UL, 101UL, 102UL, 103UL, out long pGs) && pGs == KeepersCouncilPolicy.GreatSwordPureId,
            "GreatSword PureId mismatch");
        Assert(KeepersCouncilPolicy.TryResolvePureId(102UL, 101UL, 102UL, 103UL, out long pSs1) && pSs1 == KeepersCouncilPolicy.SwordShield1PureId,
            "SwordShield1 PureId mismatch");
        Assert(KeepersCouncilPolicy.TryResolvePureId(103UL, 101UL, 102UL, 103UL, out long pSs2) && pSs2 == KeepersCouncilPolicy.SwordShield2PureId,
            "SwordShield2 PureId mismatch");
        Assert(!KeepersCouncilPolicy.TryResolvePureId(999UL, 101UL, 102UL, 103UL, out _), "Foreign entity resolved PureId");
        Assert(!KeepersCouncilPolicy.TryResolvePureId(0UL, 101UL, 102UL, 103UL, out _), "Zero entity resolved PureId");

        // Health offset validation
        Assert(KeepersCouncilPolicy.ValidateHealthOffsets(0x10, 0x40), "Verified health offsets rejected");
        Assert(!KeepersCouncilPolicy.ValidateHealthOffsets(0x14, 0x40), "Bad health amount offset accepted");

        // Tracker lifecycle, ephemeral save protection, and victory transition
        var tracker = new KeepersCouncilTracker();
        Assert(!tracker.HasActiveEntities, "Fresh tracker must have no active entities");
        tracker.Start(101UL, 102UL, 103UL, 104UL);
        Assert(tracker.State == KeepersCouncilState.Active, "Tracker did not enter Active");
        Assert(tracker.IsEphemeralEntity(101UL) && tracker.IsEphemeralEntity(102UL) &&
               tracker.IsEphemeralEntity(103UL) && tracker.IsEphemeralEntity(104UL),
            "All 4 runtime entities must be marked ephemeral");
        Assert(!tracker.IsEphemeralEntity(200UL) && !tracker.IsEphemeralEntity(0UL),
            "Non-council entity marked ephemeral");

        // Partial defeat keeps Active
        bool finished = tracker.Update(id => id == 101UL ? (false, 0, 500) : (true, 250, 500), 2);
        Assert(!finished && tracker.State == KeepersCouncilState.Active && tracker.CoordinatorPhase == 2,
            "Partial defeat should stay Active at phase 2");

        // Full defeat triggers Victory and clears coordinator ID
        finished = tracker.Update(_ => (false, 0, 500), 2);
        Assert(finished && tracker.State == KeepersCouncilState.Victory && tracker.CoordinatorRaw == 0UL,
            "All dead should trigger Victory and clear CoordinatorRaw");

        tracker.Reset();
        Assert(tracker.State == KeepersCouncilState.Idle && !tracker.HasActiveEntities,
            "Reset must clear state and ephemeral entities");

        // Duplicate Keeper entity IDs must be rejected
        bool threw = false;
        try { tracker.Start(101UL, 101UL, 103UL, 104UL); }
        catch (ArgumentException) { threw = true; }
        Assert(threw, "Duplicate Keeper entity IDs must throw");
    }

    private static void Run(string name, Action test)
    {
        _tests++;
        try { test(); Console.WriteLine("PASS: " + name); }
        catch (Exception e) { _failures++; Console.WriteLine("FAIL: " + name + " -> " + e.Message); }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
