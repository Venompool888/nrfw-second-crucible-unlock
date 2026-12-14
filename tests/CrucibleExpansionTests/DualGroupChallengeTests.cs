using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;
using Nrfw;

internal static class DualGroupChallengeTests
{
    public static void RunAll(Action<bool, string> assert)
    {
        TestDefaultOffBaselineUnchanged(assert);
        TestCatalogInvariantsAndStrippedRejection(assert);
        TestSoloPrerequisiteAndSequentialUnlock(assert);
        TestIndependentRetryAndZeroRewards(assert);
        TestSafeExitAndDerivativeFullCleanup(assert);
        TestSessionGateAndExcavationModeStrictReady(assert);
        TestCrossWorldSessionRotationClearsStaleState(assert);
        TestExternalCandidateSnapshotSync(assert);
        TestHotkeyChordEdgeDetectorAndCommands(assert);
    }

    private static void TestDefaultOffBaselineUnchanged(Action<bool, string> assert)
    {
        var defaultConfig = new DualGroupChallengeConfig();
        assert(!defaultConfig.Enabled, "DualGroupChallengeConfig must default to Enabled=false");
        assert(!DualGroupChallengePolicy.ShouldInstallRuntime(defaultConfig),
            "Default-off config must NOT install runtime detours");
        assert(!DualGroupChallengePolicy.ShouldInstallRuntime(null),
            "Null config must NOT install runtime detours");

        var machine = new DualGroupChallengeStateMachine(defaultConfig);
        assert(machine.IsBaselineUnchanged, "Disabled state machine must keep baseline unchanged");
        assert(machine.State == DualGroupChallengeState.Disabled, "Expected Disabled state");

        var validGate = new DualGroupSessionGate(true, true, 1, 100L);
        assert(!machine.TryStartGroup(DualGroupId.GroupA, validGate, out string reason) && reason == "disabled-by-default",
            "Negative: disabled challenge must reject start");
        assert(!machine.TryRetryGroup(DualGroupId.GroupA, validGate, out _, out reason) && reason == "disabled-by-default",
            "Negative: disabled challenge must reject retry");
        assert(!machine.MarkSoloPassed("bandit_axe_a"),
            "Negative: disabled challenge must ignore solo pass mutations");
        assert(machine.IsBaselineUnchanged, "Baseline unchanged invariant must still hold after rejected calls");
    }

    private static void TestCatalogInvariantsAndStrippedRejection(Action<bool, string> assert)
    {
        assert(DualGroupChallengePolicy.Members.Length == 4, "Expected exactly 4 members across Group A and Group B");
        assert(DualGroupChallengePolicy.GetGroupMembers(DualGroupId.GroupA).Length == 2, "Group A must have 2 members");
        assert(DualGroupChallengePolicy.GetGroupMembers(DualGroupId.GroupB).Length == 2, "Group B must have 2 members");
        assert(DualGroupChallengePolicy.MaxExtraRewards == 0, "First edition must grant 0 extra rewards");
        assert(DualGroupChallengePolicy.DisableLootDrops, "First edition must disable loot drops");
        assert(DualGroupChallengePolicy.DisableWorldRandomSpawn, "First edition must disable world random spawn");
        assert(DualGroupChallengePolicy.FixedSpawnRateRaw == 0L, "Private NPC SpawnRate must be 0");

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenTemplateGuids = new HashSet<long>();
        var seenPrivateGuids = new HashSet<long>();
        foreach (var m in DualGroupChallengePolicy.Members)
        {
            assert(seenKeys.Add(m.Key), "Duplicate member key: " + m.Key);
            assert(seenTemplateGuids.Add(m.NpcTemplateGuid), "Duplicate template GUID: " + m.NpcTemplateGuid);
            assert(seenPrivateGuids.Add(m.PrivateNpcGuid), "Duplicate private GUID: " + m.PrivateNpcGuid);
            assert(DualGroupChallengePolicy.ValidateMemberSpec(m, out string err), "Member invalid: " + m.Key + " -> " + err);
            assert(DualGroupChallengePolicy.IsPrivateDynamicGuid(m.PrivateNpcGuid), "Private NPC GUID must use DynamicExplicit prefix");
            string log = DualGroupChallengePolicy.FormatStructuredLog(m, "PASS", "verified");
            assert(log.Contains("key=" + m.Key) && log.Contains("npc=") && log.Contains("view=") &&
                   log.Contains("avatar=") && log.Contains("costume=") && log.Contains("result=PASS") && log.Contains("reason=verified"),
                "Structured log missing required fields: " + log);
        }

        // Negative: stripped GUID rejection
        foreach (long stripped in DualGroupChallengePolicy.KnownStrippedGuids)
        {
            assert(DualGroupChallengePolicy.IsKnownStrippedGuid(stripped), "Stripped GUID missing from set: " + stripped);
        }
        var badMember = new DualGroupMemberSpec(DualGroupId.GroupA, "bad", "badNpc", "Bad",
            64114430064722272L, DualGroupChallengePolicy.PrivateDynamicGuid(99L), 1L, 1L, 1L, 0L, "v", "c");
        assert(!DualGroupChallengePolicy.ValidateMemberSpec(badMember, out string badErr) && badErr == "stripped-guid-detected",
            "Negative: stripped template GUID must be rejected");
    }

    private static void TestSoloPrerequisiteAndSequentialUnlock(Action<bool, string> assert)
    {
        var cfg = new DualGroupChallengeConfig { Enabled = true, RequireSoloPasses = true };
        var machine = new DualGroupChallengeStateMachine(cfg);
        machine.SetPreflightResult(true);
        var gate = new DualGroupSessionGate(true, true, 1, 42L);

        // Negative: cannot open Group A or B before solo passes
        assert(!machine.CanOpenGroup(DualGroupId.GroupA, out string r1) && r1 == "solo-prerequisite-missing",
            "Negative: Group A must stay locked before solo passes");
        assert(!machine.TryStartGroup(DualGroupId.GroupA, gate, out _),
            "Negative: TryStartGroup(GroupA) must fail before solo passes");

        // Partial solo pass (only axe, missing spear)
        machine.MarkSoloPassed("bandit_axe_a");
        assert(!machine.CanOpenGroup(DualGroupId.GroupA, out _),
            "Negative: Group A must stay locked when only 1 of 2 solo passes completed");

        // Even if Group B solos pass early, Group B MUST stay locked until Group A is cleared
        machine.MarkSoloPassed("bandit_bow");
        machine.MarkSoloPassed("humanoid_katana_a");
        assert(!machine.CanOpenGroup(DualGroupId.GroupB, out string rB) && rB == "group-a-not-cleared",
            "Negative: Group B must stay locked when Group A is not cleared");
        assert(!machine.TryStartGroup(DualGroupId.GroupB, gate, out _),
            "Negative: TryStartGroup(GroupB) must reject before Group A clear");

        // Complete Group A solos -> Group A opens
        machine.MarkSoloPassed("bandit_spear_a");
        assert(machine.CanOpenGroup(DualGroupId.GroupA, out _), "Group A should unlock once both solo passes complete");
        assert(machine.TryStartGroup(DualGroupId.GroupA, gate, out _), "Group A should start cleanly");
        assert(machine.State == DualGroupChallengeState.Active && machine.ActiveGroup == DualGroupId.GroupA,
            "State must be Active(GroupA)");

        // Negative: cannot start Group B concurrently while Group A is Active
        assert(!machine.TryStartGroup(DualGroupId.GroupB, gate, out string rActive) && rActive == "encounter-already-active",
            "Negative: cannot start another encounter while Active");

        // Eliminate Group A enemies -> Group B unlocks
        machine.RegisterMainEntity(101UL);
        machine.RegisterMainEntity(102UL);
        assert(!machine.TryCompleteActive(gate, out _, out string rAlive) && rAlive == "enemies-still-alive",
            "Negative: cannot complete encounter while enemies are alive");
        machine.MarkEntityEliminated(101UL, out bool done1);
        assert(!done1, "Should not complete after 1/2 deaths");
        machine.MarkEntityEliminated(102UL, out bool done2);
        assert(done2, "Should signal completion after 2/2 deaths");
        assert(machine.TryCompleteActive(gate, out var cleanupA, out _), "Group A completion failed");
        assert(machine.GroupACleared && machine.GroupAClearCount == 1, "Group A clear flag/count mismatch");
        assert(cleanupA.MainEntityRaws.Length == 2, "Group A completion should return cleanup plan for 2 entities");

        // Now Group B unlocks!
        assert(machine.CanOpenGroup(DualGroupId.GroupB, out _), "Group B must unlock after Group A cleared + B solos passed");
    }

    private static void TestIndependentRetryAndZeroRewards(Action<bool, string> assert)
    {
        var cfg = new DualGroupChallengeConfig { Enabled = true, RequireSoloPasses = true };
        var machine = new DualGroupChallengeStateMachine(cfg);
        machine.SetPreflightResult(true);
        foreach (var m in DualGroupChallengePolicy.Members) machine.MarkSoloPassed(m.Key);
        var gate = new DualGroupSessionGate(true, true, 1, 77L);

        // Run & clear Group A
        assert(machine.TryStartGroup(DualGroupId.GroupA, gate, out _), "Start Group A");
        machine.RegisterMainEntity(11UL);
        machine.RegisterMainEntity(12UL);
        machine.MarkEntityEliminated(11UL, out _);
        machine.MarkEntityEliminated(12UL, out _);
        assert(machine.TryCompleteActive(gate, out _, out _), "Complete Group A");

        // Run & clear Group B
        assert(machine.TryStartGroup(DualGroupId.GroupB, gate, out _), "Start Group B");
        machine.RegisterMainEntity(21UL);
        machine.RegisterMainEntity(22UL);
        machine.MarkEntityEliminated(21UL, out _);
        machine.MarkEntityEliminated(22UL, out _);
        assert(machine.TryCompleteActive(gate, out _, out _), "Complete Group B");
        assert(machine.GroupBCleared && machine.GroupBClearCount == 1, "Group B cleared");

        // Retry Group A independently (without resetting Group B unlock) and retry Group B independently
        assert(machine.TryRetryGroup(DualGroupId.GroupA, gate, out _, out _), "Independent retry of Group A failed");
        assert(machine.ActiveGroup == DualGroupId.GroupA && machine.GroupACleared && machine.GroupBCleared,
            "Retrying Group A must preserve prior clear unlocks");
        assert(machine.TryRetryGroup(DualGroupId.GroupB, gate, out var retryCleanup, out _), "Independent retry of Group B failed");
        assert(machine.ActiveGroup == DualGroupId.GroupB, "Retry should switch cleanly to Group B after cleanup");
        assert(retryCleanup.TotalCount == 0, "No entities spawned before cleanup");
    }

    private static void TestSafeExitAndDerivativeFullCleanup(Action<bool, string> assert)
    {
        var cfg = new DualGroupChallengeConfig { Enabled = true, RequireSoloPasses = true };
        var machine = new DualGroupChallengeStateMachine(cfg);
        machine.SetPreflightResult(true);
        foreach (var m in DualGroupChallengePolicy.Members) machine.MarkSoloPassed(m.Key);
        var gate = new DualGroupSessionGate(true, true, 1, 99L);

        assert(machine.TryStartGroup(DualGroupId.GroupA, gate, out _), "Start Group A");
        machine.RegisterMainEntity(201UL);
        machine.RegisterMainEntity(202UL);
        // Track derivatives spawned by main entities, plus nested derivative from a derivative
        assert(machine.RegisterDerivativeEntity(201UL, 301UL), "Should track derivative of main entity");
        assert(machine.RegisterDerivativeEntity(301UL, 302UL), "Should track nested derivative");
        assert(!machine.RegisterDerivativeEntity(9999UL, 303UL), "Negative: must NOT track foreign/native entity's spawns");

        // Eliminating main entities while derivative is alive must NOT finish encounter
        machine.MarkEntityEliminated(201UL, out _);
        machine.MarkEntityEliminated(202UL, out bool finishedWithDerivativeAlive);
        assert(!finishedWithDerivativeAlive, "Negative: cannot finish while tracked derivative is still alive");

        // Safe exit clears both main entities AND all derivatives, returning to Ready
        DualGroupCleanupPlan exitPlan = machine.SafeExit("player-exit");
        assert(exitPlan.MainEntityRaws.SequenceEqual(new[] { 201UL, 202UL }), "Exit cleanup must include all main entities");
        assert(exitPlan.DerivativeEntityRaws.SequenceEqual(new[] { 301UL, 302UL }), "Exit cleanup must include all derivatives");
        assert(machine.TrackedMainCount == 0 && machine.TrackedDerivativeCount == 0, "Tracking counts must be 0 after safe exit");
        assert(machine.State == DualGroupChallengeState.Ready && machine.ActiveGroup == DualGroupId.None,
            "State must return cleanly to Ready after safe exit");
    }

    private static void TestSessionGateAndExcavationModeStrictReady(Action<bool, string> assert)
    {
        // Verify ExcavationModeGate strict check rejects "pending" (unlike Check which allows pending)
        var prevState = AppDomain.CurrentDomain.GetData(ExcavationModeGate.StateKey);
        try
        {
            AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, "pending");
            ExcavationModeGate.PublishPermission("pending", true, true, new IntPtr(100), new IntPtr(200));
            assert(!ExcavationModeGate.IsConfirmedOfflineSession(new IntPtr(100), new IntPtr(200), true),
                "Negative: IsConfirmedOfflineSession must reject 'pending' state");

            AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, "ready");
            ExcavationModeGate.PublishPermission("ready", true, true, new IntPtr(100), new IntPtr(200));
            assert(ExcavationModeGate.IsConfirmedOfflineSession(new IntPtr(100), new IntPtr(200), true),
                "Confirmed ready offline session with matching pointers should pass");
            assert(!ExcavationModeGate.IsConfirmedOfflineSession(new IntPtr(100), new IntPtr(200), false),
                "Negative: online session must be rejected");
            assert(!ExcavationModeGate.IsConfirmedOfflineSession(new IntPtr(101), new IntPtr(200), true),
                "Negative: mismatched Game pointer must be rejected");
            assert(!ExcavationModeGate.IsConfirmedOfflineSession(new IntPtr(100), new IntPtr(201), true),
                "Negative: mismatched Storage pointer must be rejected");
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(ExcavationModeGate.StateKey, prevState);
            ExcavationModeGate.PublishPermission(null, null, null, IntPtr.Zero, IntPtr.Zero);
        }

        // StateMachine negative gate cases
        var cfg = new DualGroupChallengeConfig { Enabled = true, RequireSoloPasses = false };
        var machine = new DualGroupChallengeStateMachine(cfg);
        machine.SetPreflightResult(true);

        assert(!machine.TryStartGroup(DualGroupId.GroupA, new DualGroupSessionGate(false, true, 1, 10L), out _),
            "Negative: reject unconfirmed ExcavationMode");
        assert(!machine.TryStartGroup(DualGroupId.GroupA, new DualGroupSessionGate(true, false, 1, 10L), out _),
            "Negative: reject unverified frame");
        assert(!machine.TryStartGroup(DualGroupId.GroupA, new DualGroupSessionGate(true, true, 2, 10L), out _),
            "Negative: reject multiplayer (playerCount > 1)");
        assert(!machine.TryStartGroup(DualGroupId.GroupA, new DualGroupSessionGate(true, true, 1, 0L), out _),
            "Negative: reject zero session token");
    }

    private static void TestCrossWorldSessionRotationClearsStaleState(Action<bool, string> assert)
    {
        var cfg = new DualGroupChallengeConfig { Enabled = true, RequireSoloPasses = false };
        var machine = new DualGroupChallengeStateMachine(cfg);
        machine.SetPreflightResult(true);

        var session1 = new DualGroupSessionGate(true, true, 1, 1001L);
        assert(machine.TryStartGroup(DualGroupId.GroupA, session1, out _), "Start in session 1");
        machine.RegisterMainEntity(501UL);
        machine.RegisterDerivativeEntity(501UL, 601UL);
        machine.MarkEntityEliminated(501UL, out _);
        machine.MarkEntityEliminated(601UL, out _);

        // Negative: stale session token cannot complete session 1 encounter if rotated
        var staleGate = new DualGroupSessionGate(true, true, 1, 9999L);
        assert(!machine.TryCompleteActive(staleGate, out _, out string reason) && reason == "stale-session-token",
            "Negative: stale session token must be rejected");

        // World/session switch clears old EntityRefs and resets prior clear/solo/preflight state
        assert(machine.TryCompleteActive(session1, out _, out _), "Complete in session 1");
        assert(machine.GroupACleared && machine.GroupAClearCount == 1, "Session 1 clear recorded");

        var rotationPlan = machine.OnSessionChanged(1002L);
        assert(rotationPlan.TotalCount == 0, "Completed session 1 already retired refs");
        assert(machine.TrackedMainCount == 0 && machine.TrackedDerivativeCount == 0,
            "Session change must clear tracked entity counts");
        assert(!machine.GroupACleared && !machine.GroupBCleared && machine.GroupAClearCount == 0 && !machine.PreflightReady,
            "Negative: cross-world session rotation must NOT carry over prior clear progress or preflight readiness");
        assert(machine.State == DualGroupChallengeState.Locked && machine.ActiveGroup == DualGroupId.None,
            "Session change must reset encounter back to Locked until re-preflighted");
    }

    private static void TestExternalCandidateSnapshotSync(Action<bool, string> assert)
    {
        var cfg = new DualGroupChallengeConfig { Enabled = true, RequireSoloPasses = true };
        var machine = new DualGroupChallengeStateMachine(cfg);
        machine.SetPreflightResult(true);

        var external = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["bandit_axe_a"] = "solo_passed",
            ["bandit_spear_a"] = "preflight_pass",
            ["npcBanditBow_DONOTUSE"] = "solo_passed",
            ["humanoid_katana_a"] = "solo_active",
        };
        int synced = machine.SyncExternalCandidateSnapshot(external);
        assert(synced == 2, "Expected 2 valid solo passes synced (axe + bow); preflight_pass/solo_active must be ignored");
        assert(!machine.AreGroupSolosPassed(DualGroupId.GroupA), "Group A must remain locked while spear is only preflight_pass");
        assert(!machine.AreGroupSolosPassed(DualGroupId.GroupB), "Group B must remain locked while katana is solo_active");

        external["bandit_spear_a"] = "solo_passed";
        synced = machine.SyncExternalCandidateSnapshot(external);
        assert(synced == 1 && machine.AreGroupSolosPassed(DualGroupId.GroupA),
            "Group A should unlock once both external statuses are solo_passed");
    }

    private static void TestHotkeyChordEdgeDetectorAndCommands(Action<bool, string> assert)
    {
        // Hotkeys must NOT conflict with F6 (0x75) - F11 (0x7A)
        int[] bannedFKeys = { 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A };
        foreach (int fk in bannedFKeys)
        {
            assert(DualGroupChallengePolicy.VkGroupAChord != fk &&
                   DualGroupChallengePolicy.VkGroupBChord != fk &&
                   DualGroupChallengePolicy.VkExitChord != fk,
                "Challenge hotkey must not collide with F6-F11");
        }

        var edge = new DualGroupChordEdgeDetector(300);
        assert(!edge.Update(true, isFocused: false, nowMs: 1000), "Negative: unfocused chord ignored");
        assert(!edge.Update(true, isFocused: true, nowMs: 1100), "Negative: held chord across focus transition ignored");
        assert(!edge.Update(false, isFocused: true, nowMs: 1200), "Release resets edge");
        assert(edge.Update(true, isFocused: true, nowMs: 1300), "Focused rising edge triggers");
        assert(!edge.Update(true, isFocused: true, nowMs: 1350), "Held chord does not repeat");
        assert(!edge.Update(false, isFocused: true, nowMs: 1400), "Release inside cooldown");
        assert(!edge.Update(true, isFocused: true, nowMs: 1450), "Negative: chord inside 300ms cooldown blocked");
        assert(!edge.Update(false, isFocused: true, nowMs: 1550), "Release before cooldown end");
        assert(edge.Update(true, isFocused: true, nowMs: 1650), "Rising edge after cooldown succeeds");

        assert(DualGroupChallengePolicy.ParseCommand("start_a") == DualGroupChallengeCommandKind.StartOrRetryGroupA, "Parse start_a");
        assert(DualGroupChallengePolicy.ParseCommand("retry_b") == DualGroupChallengeCommandKind.StartOrRetryGroupB, "Parse retry_b");
        assert(DualGroupChallengePolicy.ParseCommand("safe_exit") == DualGroupChallengeCommandKind.SafeExit, "Parse safe_exit");
        assert(DualGroupChallengePolicy.ParseCommand("unknown") == DualGroupChallengeCommandKind.None, "Negative: unknown command");

        // Request generation validation rejects pre-init ExpectedGeneration==0 once session rotates
        assert(!DualGroupChallengePolicy.IsRequestGenerationValid(0L, 1L),
            "Negative: pre-init generation=0 request must be rejected after session rotation");
        assert(!DualGroupChallengePolicy.IsRequestGenerationValid(1L, 0L),
            "Negative: request must be rejected when current generation is 0");
        assert(DualGroupChallengePolicy.IsRequestGenerationValid(2L, 2L),
            "Matching non-zero session generation must pass");
        assert(!DualGroupChallengePolicy.IsExternalSoloStatusPassed("preflight_passed"),
            "Negative: preflight_passed must be rejected");
    }
}
