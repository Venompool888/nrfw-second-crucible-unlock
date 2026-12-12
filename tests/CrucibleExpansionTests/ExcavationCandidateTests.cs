using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;
using Nrfw;

internal static class ExcavationCandidateTests
{
    public static void RunAll(Action<bool, string> assert)
    {
        TestDefaultOffBaseline(assert);
        TestBatch2AndBlacklistAndSharedController(assert);
        TestExperimentalPlaguedBaseGatingAndSpiderBatFilter(assert);
        TestLostVesselModRebuiltAndTurkeyIsolation(assert);
        TestMissingPrototypesNeverForged(assert);
        TestStandaloneActionStudiesAndUnusableViews(assert);
        TestRuntimeSessionGateAndCrossWorldCleanup(assert);
    }

    private static void TestDefaultOffBaseline(Action<bool, string> assert)
    {
        var defaultCfg = new ExcavationCandidateConfig();
        assert(!defaultCfg.Enabled, "ExcavationCandidateConfig must default to Enabled=false");
        assert(!ExcavationCandidateCatalog.ShouldInstallRuntime(defaultCfg), "Default-off config must not install runtime");
        assert(!ExcavationCandidateCatalog.ShouldInstallRuntime(null), "Null config must not install runtime");
    }

    private static void TestBatch2AndBlacklistAndSharedController(Action<bool, string> assert)
    {
        var batch2 = ExcavationCandidateCatalog.Candidates.Where(c => c.Batch == CandidateBatchKind.Batch2Humanoid).ToArray();
        assert(batch2.Length == 4, "Batch 2 must contain exactly 4 humanoids");

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenPrivateGuids = new HashSet<long>();
        foreach (var c in ExcavationCandidateCatalog.Candidates)
        {
            assert(seenKeys.Add(c.Key), "Duplicate candidate key: " + c.Key);
            assert(seenPrivateGuids.Add(c.PrivateNpcGuid), "Duplicate private NPC GUID: " + c.PrivateNpcGuid);
            assert(ExcavationCandidateCatalog.ValidateCandidateSpec(c, out string err), "Invalid candidate " + c.Key + ": " + err);
            assert(ExcavationCandidateCatalog.IsPrivateDynamicGuid(c.PrivateNpcGuid), "Private NPC GUID must use DynamicExplicit prefix");
        }

        // Shared controller protection on bandit_greataxe_a
        var greatAxe = batch2.Single(x => x.Key == "bandit_greataxe_a");
        assert(greatAxe.SharedControllerWithActiveNpc && greatAxe.ControllerGuid == 569603327514589945L,
            "bandit_greataxe_a must flag shared controller 569603327514589945");

        // isolaSacra blacklist retention on 2H hammer & drunk rapier
        var hammer2H = batch2.Single(x => x.Key == "bandit_hammer_2h_a");
        var drunkRapier = batch2.Single(x => x.Key == "bandit_rapier_shield_drunk_a");
        assert(hammer2H.InIsolaSacraBlacklist && drunkRapier.InIsolaSacraBlacklist,
            "Batch 2 blacklisted prototypes must record InIsolaSacraBlacklist=true");
        assert(drunkRapier.OffhandWeaponGuid == 1251322866790635608L,
            "Drunk rapier must retain buckler shield (1251322866790635608)");
    }

    private static void TestExperimentalPlaguedBaseGatingAndSpiderBatFilter(Action<bool, string> assert)
    {
        var exp = ExcavationCandidateCatalog.Candidates.Where(c => c.Batch == CandidateBatchKind.Experimental).ToArray();
        assert(exp.Length == 3, "Experimental group must contain 3 entries");

        // npcPlaguedHumanoidBase MUST remain blocked when runtime ActionList count == 0
        var plaguedBase = exp.Single(x => x.Key == "plagued_humanoid_base");
        assert(plaguedBase.Disposition == CandidateSafetyDisposition.GatedRequiresRuntimeActionCheck,
            "plagued_humanoid_base must require runtime action check");
        assert(!ExcavationCandidateCatalog.IsPlaguedHumanoidPlayable(0, true),
            "Negative: plagued_humanoid_base with 0 runtime actions MUST stay blocked");
        assert(!ExcavationCandidateCatalog.IsPlaguedHumanoidPlayable(3, false),
            "Negative: plagued_humanoid_base without hit-reaction closure MUST stay blocked");
        assert(ExcavationCandidateCatalog.IsPlaguedHumanoidPlayable(3, true),
            "plagued_humanoid_base playable only when runtime actions>0 and hit reaction valid");

        // npcSpiderBatBoss private filtered controller must drop Scream (3012697206780692174) and NEVER substitute batParasiteData
        var spiderBat = exp.Single(x => x.Key == "spider_bat_boss_safe");
        assert(spiderBat.Disposition == CandidateSafetyDisposition.SafeWithPrivateActionFilter,
            "spider_bat_boss_safe must use SafeWithPrivateActionFilter");
        assert(ExcavationCandidateCatalog.IsPrivateDynamicGuid(spiderBat.PrivateControllerGuid),
            "spider_bat_boss_safe must own a private DynamicExplicit controller");
        assert(!ExcavationCandidateCatalog.ShouldKeepActionOnFilteredController(spiderBat, ExcavationCandidateCatalog.SpiderBatScreamActionGuid),
            "Negative: filtered controller must strip spiderBatScreamAttackData (3012697206780692174)");
        assert(ExcavationCandidateCatalog.ShouldKeepActionOnFilteredController(spiderBat, ExcavationCandidateCatalog.SpiderBatSpawnParasitesActionGuid),
            "Valid non-scream spiderBat action should be retained on private controller");
        assert(ExcavationCandidateCatalog.ShouldBlockSpawnMinion(ExcavationCandidateCatalog.SpiderBatScreamMissingMinionGuid, 0L),
            "Negative: SpawnMinion guard must block stripped 64114430064722272");
        assert(ExcavationCandidateCatalog.ShouldBlockSpawnMinion(2082453292890251050L, 0L),
            "Negative: SpawnMinion guard must block stripped batParasiteData (2082453292890251050)");
        assert(ExcavationCandidateCatalog.ShouldBlockSpawnMinion(999L, ExcavationCandidateCatalog.SpiderBatScreamMissingActionGuid),
            "Negative: SpawnMinion guard must block stripped spawn action 554568190610494349");

        // Negative: bad candidate missing private controller when Disposition == SafeWithPrivateActionFilter
        var badFiltered = new ExcavationCandidateSpec("bad_sb", "npcSpiderBatBoss", "bad",
            CandidateBatchKind.Experimental, CandidateSafetyDisposition.SafeWithPrivateActionFilter,
            true, 1L, ExcavationCandidateCatalog.PrivateDynamicGuid(90L), 0L, 1L, 1L, 0L, 0L,
            "v", "c", true, true, new[] { 1L }, null, null, "test", "bad");
        assert(!ExcavationCandidateCatalog.ValidateCandidateSpec(badFiltered, out _),
            "Negative: filtered candidate without private controller GUID must be rejected");
    }

    private static void TestLostVesselModRebuiltAndTurkeyIsolation(Action<bool, string> assert)
    {
        var lv = ExcavationCandidateCatalog.Candidates.Single(x => x.Key == "lost_vessel_rebuilt");
        assert(lv.Batch == CandidateBatchKind.ModRebuilt, "lost_vessel_rebuilt must be CandidateBatchKind.ModRebuilt");
        assert(lv.SourceTag.Contains("Mod 重建", StringComparison.Ordinal), "lost_vessel_rebuilt MUST carry 「Mod 重建」 tag");
        assert(lv.EntityGuid == ExcavationCandidateCatalog.LostVesselEntityGuid &&
               lv.ControllerGuid == ExcavationCandidateCatalog.LostVesselControllerGuid,
            "lost_vessel_rebuilt must pair 2275533361257597540 + 1448089679643747869");
        assert(lv.RequiredSubAssetGuids.Contains(ExcavationCandidateCatalog.PlaguedRangerMaggotProjectileGuid),
            "lost_vessel_rebuilt must include plaguedRangerMaggotData (3814632168720815918)");

        // Turkey isolation checks
        assert(ExcavationCandidateCatalog.IsForbiddenTurkeyNode("plaguedTurkeyAvatar", 0L),
            "Negative: plaguedTurkeyAvatar node must be forbidden");
        assert(ExcavationCandidateCatalog.IsForbiddenTurkeyNode("turkeyMonsterRig", 0L),
            "Negative: turkeyMonsterRig node must be forbidden");
        assert(ExcavationCandidateCatalog.IsForbiddenTurkeyNode("", ExcavationCandidateCatalog.PlaguedTurkeyStrippedEntityGuid),
            "Negative: stripped PlaguedTurkey entity GUID must be forbidden");
        assert(ExcavationCandidateCatalog.IsForbiddenTurkeyNode("", ExcavationCandidateCatalog.PlaguedTurkeyAvatarPathId),
            "Negative: plaguedTurkeyAvatar PathID must be forbidden");
        assert(!ExcavationCandidateCatalog.IsForbiddenTurkeyNode("lostVesselAvatar", 4594345782579155353L),
            "lostVesselAvatar should be permitted");

        // Negative: ModRebuilt without 「Mod 重建」 label must fail validation
        var unlabeled = new ExcavationCandidateSpec("bad_lv", "lostVesselData", "bad",
            CandidateBatchKind.ModRebuilt, CandidateSafetyDisposition.ModRebuiltIsolated,
            true, 0L, ExcavationCandidateCatalog.PrivateDynamicGuid(91L), 0L, 2275533361257597540L, 1448089679643747869L, 0L, 0L,
            "lostVesselView", "lostVesselAvatar", false, false, null, null, new[] { "plaguedTurkeyAvatar" }, "原包已有", "bad");
        assert(!ExcavationCandidateCatalog.ValidateCandidateSpec(unlabeled, out _),
            "Negative: ModRebuilt without 「Mod 重建」 tag must be rejected");
    }

    private static void TestMissingPrototypesNeverForged(Action<bool, string> assert)
    {
        assert(ExcavationCandidateCatalog.MissingPrototypes.Length == 2,
            "Expected exactly 2 missing prototype gap records (tide_lurker, bat_parasite)");
        foreach (var gap in ExcavationCandidateCatalog.MissingPrototypes)
        {
            assert(!gap.CanRegisterOrSpawn, "Missing prototype must NEVER allow registration or spawning: " + gap.Key);
            assert(ExcavationCandidateCatalog.IsKnownStrippedGuid(gap.StrippedEntityGuid),
                "Stripped entity GUID must be blocked: " + gap.StrippedEntityGuid);
            assert(gap.MissingComponents.Length >= 4, "Gap record must enumerate missing entity/npc/controller/actions");
            foreach (long a in gap.StrippedActionGuids)
                assert(ExcavationCandidateCatalog.IsKnownStrippedGuid(a), "Stripped action GUID missing from blocklist: " + a);
        }

        assert(ExcavationCandidateCatalog.IsForbiddenProxyForMissingPrototype("npcCrabCritter"),
            "Negative: npcCrabCritter must not proxy tideLurkerData");
        assert(ExcavationCandidateCatalog.IsForbiddenProxyForMissingPrototype("savorCrabFodderView"),
            "Negative: savorCrabFodderView must not proxy tideLurkerData");
        assert(ExcavationCandidateCatalog.IsForbiddenProxyForMissingPrototype("npcPlaguedBoomerWorm"),
            "Negative: npcPlaguedBoomerWorm must not proxy batParasiteData");
    }

    private static void TestStandaloneActionStudiesAndUnusableViews(Action<bool, string> assert)
    {
        assert(ExcavationCandidateCatalog.StandaloneActionStudies.Length == 3,
            "Expected 3 standalone action study records");
        var seen = new HashSet<long>();
        foreach (var s in ExcavationCandidateCatalog.StandaloneActionStudies)
        {
            assert(seen.Add(s.ActionGuid), "Duplicate standalone action GUID: " + s.ActionGuid);
            assert(s.IsUsableStandalone && s.DurationSeconds > 0f && s.BoneTrackCount > 80,
                "Standalone action study invalid: " + s.ActionName);
            assert(!ExcavationCandidateCatalog.IsKnownStrippedGuid(s.ActionGuid),
                "Standalone action must not be in stripped set: " + s.ActionName);
        }

        assert(ExcavationCandidateCatalog.UnusableSiblingActionGuids.Contains(1075010025090872013L) &&
               ExcavationCandidateCatalog.UnusableSiblingActionGuids.Contains(2710696161293466659L),
            "Unusable tornCrawler swipe actions without ActionView must be recorded");
    }

    private static void TestRuntimeSessionGateAndCrossWorldCleanup(Action<bool, string> assert)
    {
        // Strict ExcavationMode confirmed ready check rejects 'pending'
        var prevState = AppDomain.CurrentDomain.GetData(ExcavationModeGate.StateKey);
        try
        {
            AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, "pending");
            ExcavationModeGate.PublishPermission("pending", true, true, new IntPtr(10), new IntPtr(20));
            assert(!ExcavationModeGate.IsConfirmedOfflineSession(new IntPtr(10), new IntPtr(20), true),
                "Negative: IsConfirmedOfflineSession must reject pending");

            AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, "ready");
            ExcavationModeGate.PublishPermission("ready", true, true, new IntPtr(10), new IntPtr(20));
            assert(ExcavationModeGate.IsConfirmedOfflineSession(new IntPtr(10), new IntPtr(20), true),
                "Confirmed ready offline session must pass");
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, prevState);
            ExcavationModeGate.PublishPermission(null, null, null, IntPtr.Zero, IntPtr.Zero);
        }

        // Session gate negative checks + cross-world state reset
        var session = new CandidateRuntimeSessionState();
        var storage1 = new IntPtr(1001);
        var storage2 = new IntPtr(1002);
        var game1 = new IntPtr(5001);
        var game2 = new IntPtr(5002);

        assert(!session.ShouldProcessStorage(storage1, new CandidateSessionGate(false, true, 1, 1L), out _),
            "Negative: unconfirmed session must block storage processing");
        assert(!session.ShouldProcessStorage(storage1, new CandidateSessionGate(true, false, 1, 1L), out _),
            "Negative: unverified frame must block storage processing");
        assert(!session.ShouldProcessStorage(storage1, new CandidateSessionGate(true, true, 2, 1L), out _),
            "Negative: multiplayer (playerCount > 1) must block storage processing");

        var validGate = new CandidateSessionGate(true, true, 1, 5001L);
        assert(session.RotateIfChanged(game1, storage1) && session.SessionGeneration == 1, "Initial session rotation");
        assert(session.ShouldProcessStorage(storage1, validGate, out _), "Ready offline verified storage should process");
        session.VerifiedStorages.Add(storage1);
        session.RegisteredKeys.Add("spider_bat_boss_safe");
        session.CandidateResults["plagued_humanoid_base"] = "gated-blocked:empty-runtime-action-list(count=0)";
        assert(!session.ShouldProcessStorage(storage1, validGate, out _), "Already processed storage must not re-run");

        // World/session switch clears old registered keys, results, and verified storages
        assert(session.RotateIfChanged(game2, storage2) && session.SessionGeneration == 2, "Second world rotation");
        assert(session.VerifiedStorages.Count == 0 && session.RegisteredKeys.Count == 0 && session.CandidateResults.Count == 0,
            "Cross-world rotation must clear all prior registered keys, results, and storage caches");

        session.RegisteredKeys.Add("lost_vessel_rebuilt");
        session.ResetOnStop();
        assert(session.RegisteredKeys.Count == 0 && session.LastGamePtr == IntPtr.Zero && session.LastStoragePtr == IntPtr.Zero,
            "ResetOnStop must clear all tracking state and pointers");

        // Actual filtered action list simulation for spider_bat_boss_safe
        var spiderBat = ExcavationCandidateCatalog.Candidates.Single(x => x.Key == "spider_bat_boss_safe");
        long[] originalActions =
        {
            ExcavationCandidateCatalog.SpiderBatSpawnParasitesActionGuid, // 2933707980425554764 (keep)
            ExcavationCandidateCatalog.SpiderBatScreamActionGuid,         // 3012697206780692174 (filter out)
            64114430064722272L,                                           // stripped (filter out)
        };
        long[] filtered = ExcavationCandidateCatalog.FilterControllerActions(spiderBat, originalActions);
        assert(filtered.Length == 1 && filtered[0] == ExcavationCandidateCatalog.SpiderBatSpawnParasitesActionGuid,
            "Controller filter must drop Scream (3012697206780692174) & stripped GUID while retaining 2933707980425554764");

        // ComboParams filtering negative check
        assert(!ExcavationCandidateCatalog.ShouldKeepActionSelection(
                spiderBat,
                ExcavationCandidateCatalog.SpiderBatSpawnParasitesActionGuid,
                new[] { ExcavationCandidateCatalog.SpiderBatScreamActionGuid }),
            "Negative: ShouldKeepActionSelection must reject entry whose ComboParams contains filtered Scream action");
        assert(ExcavationCandidateCatalog.ShouldKeepActionSelection(
                spiderBat,
                ExcavationCandidateCatalog.SpiderBatSpawnParasitesActionGuid,
                new[] { 123456789L }),
            "Valid entry + valid combo should be kept");

        // Plagued humanoid base closure checks (no hardcoded true)
        assert(!ExcavationCandidateCatalog.EvaluatePlaguedHumanoidClosure(0, true, true, true, out _),
            "Negative: empty runtime action list must remain gated-blocked");
        assert(!ExcavationCandidateCatalog.EvaluatePlaguedHumanoidClosure(3, false, true, true, out _),
            "Negative: missing view closure must remain gated-blocked");
        assert(!ExcavationCandidateCatalog.EvaluatePlaguedHumanoidClosure(3, true, false, true, out _),
            "Negative: missing combat/ability action must remain gated-blocked");
        assert(!ExcavationCandidateCatalog.EvaluatePlaguedHumanoidClosure(3, true, true, false, out _),
            "Negative: broken paired reaction closure must remain gated-blocked");
        assert(ExcavationCandidateCatalog.EvaluatePlaguedHumanoidClosure(3, true, true, true, out _),
            "Full runtime closure should pass");

        // Runtime LostVessel view turkey node validation
        assert(ExcavationCandidateCatalog.ValidateTurkeyNodeStates(
            new[] { ("lostVesselAvatar", 0L, true), ("plaguedTurkeyAvatar", 0L, false) }, out _),
            "Inactive plaguedTurkeyAvatar must pass isolation check");
        assert(!ExcavationCandidateCatalog.ValidateTurkeyNodeStates(
            new[] { ("lostVesselAvatar", 0L, true), ("plaguedTurkeyAvatar", 0L, true) }, out _),
            "Negative: active plaguedTurkeyAvatar must fail isolation check");
    }
}
