using System;
using System.Collections.Generic;
using PvpArena;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Assert(bool condition, string name)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine("PASS: " + name);
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL: " + name);
        }
    }

    private static bool Approx(float a, float b) => Math.Abs(a - b) < 0.0001f;

    private static int Main()
    {
        TestDuelClamping();
        TestArenaClamping();
        TestGuidRegistryAndNegatives();
        TestGameFlagToggleGuard();
        TestHotkeyChordDetector();
        TestManifestBuildGuard();
        TestHookTableIntegrity();
        TestSimFailurePolicy();
        TestIntentOwnership();
        TestDuelHudLogs();
        Assert(PvpArenaPolicy.Version == "0.1.0-combo.20261203-1", "T-091 plugin version");

        Console.WriteLine($"PvpArenaTests summary: passed={_passed}, failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestDuelHudLogs()
    {
        var visible = new DuelHudLogPolicy();
        var teams = new DuelHudLogPolicy();
        int lines = 0;
        for (int tick = 0; tick < 60 * 3600; ++tick)
        {
            if (visible.Observe(false, DuelModePreset.Vanilla, 0) != 0) ++lines;
            if (teams.Observe(false, DuelModePreset.Vanilla) != 0) ++lines;
        }
        Assert(lines == 2, "one hour of identical False callbacks logs only the first state per site");
        Assert(visible.Observe(true, DuelModePreset.Vanilla, 0) == 2 &&
               visible.Observe(true, DuelModePreset.OneVOne, 0) == 3 &&
               visible.Observe(true, DuelModePreset.OneVOne, 1) == 4, "value, preset and slots each report a transition");
        int last = 4;
        for (int i = 0; i < 1000; ++i)
        {
            int n = visible.Observe(i % 2 != 0, DuelModePreset.OneVOne, 1);
            if (n != 0) { if (n != ++last) throw new Exception("non-sequential HUD budget"); }
        }
        Assert(last == DuelHudLogPolicy.Limit && teams.Observe(true, DuelModePreset.Vanilla) == 2,
            "alternation cannot exceed cap or exhaust other site's budget");
    }

    private static void TestSimFailurePolicy()
    {
        var policy = new SimFailurePolicy();
        var first = policy.Failure(0);
        Assert(first.Log && first.Full && first.Suppressed == 0, "first failure includes stack, even at time zero");
        Assert(!policy.Failure(1).Log, "second failure suppressed");
        policy.Success();
        Assert(!policy.Failure(9999).Log, "success does not reopen rate window");
        var next = policy.Failure(10000);
        Assert(next.Log && !next.Full && next.Suppressed == 2, "window boundary reports suppressed count, not stack");
        for (int i = 3; i <= 29; ++i) policy.Failure(10001);
        Assert(!policy.Disabled, "29 consecutive failures do not trip breaker despite earlier failures");
        var trip = policy.Failure(10002);
        Assert(trip.Log && policy.Disabled && trip.Suppressed == 27, "30th consecutive failure always reports disable and remaining suppressions");
        policy.Success();
        Assert(policy.Disabled && !policy.Failure(30000).Log, "disable latched; no repeat disable line");
        var hook = new SimFailurePolicy();
        for (int i = 0; i < 40; ++i) hook.Failure(0, allowDisable: false);
        var summary = hook.Failure(10000, allowDisable: false);
        Assert(!hook.Disabled && summary.Log && !summary.Full && summary.Suppressed == 39, "hook remains visible beyond old cap, independent of disabled module");
        policy.Reset();
        Assert(!policy.Disabled && policy.Failure(30001).Full, "new session starts with fresh stack and breaker");
    }

    private static void TestIntentOwnership()
    {
        var a = new FrameOwner(1, 42);
        Assert(a.Accepts(new FrameOwner(1, 42)), "matching generation and hero accepted");
        Assert(!a.Accepts(new FrameOwner(2, 42)), "same raw across sessions rejected");
        Assert(!a.Accepts(new FrameOwner(1, 23)), "same session cannot target replacement hero");
        Assert(!new FrameOwner(1, 0).Accepts(new(1, 0)) && !new FrameOwner(0, 42).Accepts(new(0, 42)), "no session/hero is not an identity");
        var slot = new IntentSlot<string>();
        foreach (var pair in new[] { ("start", "abort"), ("abort", "start"), ("start", "start") })
        {
            slot.Submit(a, pair.Item1, pair.Item1); slot.Submit(a, pair.Item2, pair.Item2);
            Assert(slot.Take().Value == pair.Item2 && slot.Take() == null, $"{pair} last intent consumed once");
        }
        var configs = new IntentSlot<DuelConfigValues>();
        var first = DuelConfigValues.VanillaDefaults;
        var next = new DuelConfigValues(false, false, 32, 3, 2, 69, DuelModePreset.OneVOne, 2);
        configs.Submit(a, "apply", first);
        using var gate = new System.Threading.Barrier(2);
        var worker = System.Threading.Tasks.Task.Run(() =>
        {
            var taken = configs.Take(); gate.SignalAndWait(); gate.SignalAndWait();
            return taken.Value == first && taken.Value.DuelRadius == PvpArenaPolicy.DefaultDuelRadius;
        });
        gate.SignalAndWait(); configs.Submit(a, "reset", next); gate.SignalAndWait();
        Assert(worker.Result && configs.Take().Value == next && configs.Take() == null, "reset during consumption survives; complete immutable snapshots on both sides");
    }

    private static void TestDuelClamping()
    {
        var valid = new DuelConfigValues(true, false, 22.5f, 5.0f, 1.5f, 75, DuelModePreset.TwoVTwo, 1.25f);
        Assert(valid.DuelsEnabled && !valid.AutoAcceptDuels, "duel booleans preserved");
        Assert(Approx(valid.DuelRadius, 22.5f), "duel radius in-range preserved");
        Assert(Approx(valid.CountdownDuration, 5.0f), "duel countdown in-range preserved");
        Assert(Approx(valid.DuelParryCooldown, 1.5f), "duel parry cooldown in-range preserved");
        Assert(valid.StartingFocusValue == 75, "duel starting focus in-range preserved");
        Assert(valid.ModePreset == DuelModePreset.TwoVTwo, "duel mode 2v2 preserved");
        Assert(Approx(valid.PvpDamageScalar, 1.25f), "pvp damage scalar in-range preserved");

        // Negative / out-of-range / NaN / Infinity inputs
        var under = new DuelConfigValues(true, true, -10f, 0f, -2f, -50, (DuelModePreset)999, -5f);
        Assert(Approx(under.DuelRadius, PvpArenaPolicy.MinDuelRadius), "duel radius underflow clamped to min");
        Assert(Approx(under.CountdownDuration, PvpArenaPolicy.MinCountdownDuration), "countdown underflow clamped to min");
        Assert(Approx(under.DuelParryCooldown, PvpArenaPolicy.MinDuelParryCooldown), "parry cooldown underflow clamped to min");
        Assert(under.StartingFocusValue == PvpArenaPolicy.MinStartingFocus, "focus underflow clamped to min");
        Assert(under.ModePreset == DuelModePreset.Vanilla, "invalid enum cast falls back to Vanilla");
        Assert(Approx(under.PvpDamageScalar, PvpArenaPolicy.MinPvpDamageScalar), "damage scalar underflow clamped to min");

        var over = new DuelConfigValues(false, false, 500f, 999f, 50f, 999, DuelModePreset.OneVOne, 99f);
        Assert(Approx(over.DuelRadius, PvpArenaPolicy.MaxDuelRadius), "duel radius overflow clamped to max");
        Assert(Approx(over.CountdownDuration, PvpArenaPolicy.MaxCountdownDuration), "countdown overflow clamped to max");
        Assert(Approx(over.DuelParryCooldown, PvpArenaPolicy.MaxDuelParryCooldown), "parry cooldown overflow clamped to max");
        Assert(over.StartingFocusValue == PvpArenaPolicy.MaxStartingFocus, "focus overflow clamped to max");
        Assert(Approx(over.PvpDamageScalar, PvpArenaPolicy.MaxPvpDamageScalar), "damage scalar overflow clamped to max");

        var nonFinite = new DuelConfigValues(true, true, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 50, DuelModePreset.Vanilla, float.NaN);
        Assert(Approx(nonFinite.DuelRadius, PvpArenaPolicy.DefaultDuelRadius), "NaN duel radius falls back to default");
        Assert(Approx(nonFinite.CountdownDuration, PvpArenaPolicy.DefaultCountdownDuration), "+Inf countdown falls back to default");
        Assert(Approx(nonFinite.DuelParryCooldown, PvpArenaPolicy.DefaultDuelParryCooldown), "-Inf parry cooldown falls back to default");
        Assert(Approx(nonFinite.PvpDamageScalar, PvpArenaPolicy.DefaultPvpDamageScalar), "NaN damage scalar falls back to default");

        Assert(PvpArenaPolicy.ParseDuelMode("1v1") == DuelModePreset.OneVOne, "parse 1v1");
        Assert(PvpArenaPolicy.ParseDuelMode("2v2") == DuelModePreset.TwoVTwo, "parse 2v2");
        Assert(PvpArenaPolicy.ParseDuelMode("3v3-unknown") == DuelModePreset.Vanilla, "parse unknown duel mode falls back to Vanilla");
        Assert(PvpArenaPolicy.ParseDuelMode(null) == DuelModePreset.Vanilla, "parse null duel mode falls back to Vanilla");
    }

    private static void TestArenaClamping()
    {
        var clampedLow = new ArenaConfigValues(true, false, 0f, -1f, float.NaN, 0.1f, 0f, 0, 0, true);
        Assert(Approx(clampedLow.TimeToStartFirstRound, PvpArenaPolicy.MinArenaFirstRoundSeconds), "arena first round min clamp");
        Assert(Approx(clampedLow.TimeToStartSubsequentRound, PvpArenaPolicy.MinArenaTransitionSeconds), "arena subsequent round min clamp");
        Assert(Approx(clampedLow.TimeToStartRestart, PvpArenaPolicy.DefaultArenaSubsequentRoundSeconds), "arena NaN restart fallback");
        Assert(Approx(clampedLow.TimeToStartEnd, PvpArenaPolicy.MinArenaTransitionSeconds), "arena end min clamp");
        Assert(Approx(clampedLow.TimeToAutoLeave, PvpArenaPolicy.MinArenaAutoLeaveSeconds), "arena auto-leave min clamp");
        Assert(clampedLow.RoundWinsNeeded == PvpArenaPolicy.MinRoundWinsNeeded, "arena round wins min clamp");
        Assert(clampedLow.MinPlayersRequired == PvpArenaPolicy.MinArenaPlayers, "arena min players min clamp");

        var clampedHigh = new ArenaConfigValues(false, true, 120f, 120f, 120f, 120f, 999f, 50, 16, false);
        Assert(Approx(clampedHigh.TimeToStartFirstRound, PvpArenaPolicy.MaxArenaFirstRoundSeconds), "arena first round max clamp");
        Assert(Approx(clampedHigh.TimeToStartSubsequentRound, PvpArenaPolicy.MaxArenaTransitionSeconds), "arena subsequent round max clamp");
        Assert(Approx(clampedHigh.TimeToAutoLeave, PvpArenaPolicy.MaxArenaAutoLeaveSeconds), "arena auto-leave max clamp");
        Assert(clampedHigh.RoundWinsNeeded == PvpArenaPolicy.MaxRoundWinsNeeded, "arena round wins max clamp");
        Assert(clampedHigh.MinPlayersRequired == PvpArenaPolicy.MaxArenaPlayers, "arena min players max clamp");

        Assert(Approx(PvpArenaPolicy.ClampNpcSummonDistance(0.1f), PvpArenaPolicy.MinNpcSummonDistance), "npc summon distance min clamp");
        Assert(Approx(PvpArenaPolicy.ClampNpcSummonDistance(25f), PvpArenaPolicy.MaxNpcSummonDistance), "npc summon distance max clamp");
        Assert(Approx(PvpArenaPolicy.ClampNpcSummonDistance(float.NaN), PvpArenaPolicy.DefaultNpcSummonDistance), "npc summon distance NaN fallback");
    }

    private static void TestGuidRegistryAndNegatives()
    {
        var allCoreGuids = new List<long>
        {
            PvpArenaPolicy.DuelArenaDirectorStrategyGuid,
            PvpArenaPolicy.SacramentGallowsFfaZoneStrategyGuid,
            PvpArenaPolicy.FfaPvpTeamGuid,
            PvpArenaPolicy.HeroArenaMasterArmorSetGuid,
            PvpArenaPolicy.ArenaMasterBodyArmorGuid,
            PvpArenaPolicy.ArenaMasterPantsArmorGuid,
            PvpArenaPolicy.NpcArenaMasterSacramentGuid,
            PvpArenaPolicy.NpcArenaMasterArenaGuid,
            PvpArenaPolicy.ArenaMasterEntityDataGuid,
            PvpArenaPolicy.LocalTestMatchmakingStrategyGuid,
            PvpArenaPolicy.UnconditionalStockTemplateTableGuid
        };
        allCoreGuids.AddRange(PvpArenaPolicy.SacramentArmorerStockTableGuids);
        allCoreGuids.AddRange(PvpArenaPolicy.EleanorStockTableGuids);

        Assert(PvpArenaPolicy.AreAllDistinctPositiveGuids(allCoreGuids), "all 16 configured GUIDs are positive and unique");
        Assert(PvpArenaPolicy.ArenaMasterArmorPieceGuids.Length == 2, "Arena Master armor set has 2 non-zero pieces (Body + Pants)");
        Assert(PvpArenaPolicy.ResolveVendorStockTables(ArenaVendorTarget.Armorer).Length == 4, "Armorer resolves 4 independent root stock tables (L1/L4/L5/L6)");
        Assert(PvpArenaPolicy.ResolveVendorStockTables(ArenaVendorTarget.Eleanor).Length == 1, "Eleanor resolves L1 root stock table only (avoids TownEconomy L4-L6 chain duplicates)");
        var bothTables = new HashSet<long>(PvpArenaPolicy.ResolveVendorStockTables(ArenaVendorTarget.Both));
        Assert(bothTables.Count == 5, "Both target resolves 5 distinct root stock tables");
        foreach (long inherited in PvpArenaPolicy.InheritedL2L3StockTableGuids)
            Assert(!bothTables.Contains(inherited), "inherited L2/L3 and Eleanor L4-L6 table " + inherited + " excluded to prevent duplicate vendor rows");
        Assert(PvpArenaPolicy.ShouldBlockFfaZone(false, true, PvpArenaPolicy.SacramentGallowsFfaZoneStrategyGuid), "Gallows FFA blocked when FFA disabled");
        Assert(!PvpArenaPolicy.ShouldBlockFfaZone(true, true, PvpArenaPolicy.SacramentGallowsFfaZoneStrategyGuid), "Gallows FFA allowed when FFA+zone enabled");
        Assert(!PvpArenaPolicy.ShouldBlockFfaZone(false, false, 999999L), "non-Gallows FFA strategy is never blocked");
        Assert(PvpArenaPolicy.ParseVendorTarget("Eleanor") == ArenaVendorTarget.Eleanor, "parse Eleanor target");
        Assert(PvpArenaPolicy.ParseVendorTarget("MiraAndMeri") == ArenaVendorTarget.Armorer, "parse MiraAndMeri alias");
        Assert(PvpArenaPolicy.ParseVendorTarget("garbage") == ArenaVendorTarget.Armorer, "unknown vendor target falls back to Armorer");

        // Negative cases
        Assert(!PvpArenaPolicy.IsValidPositiveGuid(0), "zero GUID rejected");
        Assert(!PvpArenaPolicy.IsValidPositiveGuid(-42), "negative GUID rejected");
        Assert(!PvpArenaPolicy.AreAllDistinctPositiveGuids(Array.Empty<long>()), "empty GUID list rejected");
        Assert(!PvpArenaPolicy.AreAllDistinctPositiveGuids(new[] { 100L, 100L }), "duplicate GUID list rejected");
        Assert(!PvpArenaPolicy.AreAllDistinctPositiveGuids(new[] { 100L, 0L }), "list containing zero GUID rejected");
        Assert(!PvpArenaPolicy.AreAllDistinctPositiveGuids(null), "null GUID list rejected");
    }

    private static void TestGameFlagToggleGuard()
    {
        var guard = new GameFlagToggleGuard();
        const int unrelatedFlags = 16 | 4096 | 8192; // AllowCheats | IsQuickPlay | PlayPrologue

        // Conservative off-state: never mutates flags
        int untouched = guard.Apply(unrelatedFlags, ffaEnabled: false, enablePvpFlag: true, enableFriendlyFireFlag: true);
        Assert(untouched == unrelatedFlags && !guard.HasBaseline && !guard.IsActive, "FFA off is a pure no-op");

        // Enable PvP + FriendlyFire
        int enabled = guard.Apply(unrelatedFlags, ffaEnabled: true, enablePvpFlag: true, enableFriendlyFireFlag: true);
        Assert(enabled == (unrelatedFlags | 1 | 4), "FFA on sets Pvp(1) and FriendlyFire(4) while preserving unrelated bits");
        Assert(guard.HasBaseline && guard.BaselineManagedBits == 0 && guard.IsActive, "baseline captured as 0");

        // Simulate game changing an unrelated flag (e.g. +2048 IsGameStart) while FFA is active, then turning FFA off
        int midSessionFlags = enabled | 2048;
        int restored = guard.Apply(midSessionFlags, ffaEnabled: false, enablePvpFlag: true, enableFriendlyFireFlag: true);
        Assert(restored == (unrelatedFlags | 2048), "FFA off restores ONLY managed bits and preserves game's new unrelated flag");
        Assert(!guard.HasBaseline && !guard.IsActive, "guard clears baseline after restore");

        // Idempotent restore when inactive
        int restoredAgain = guard.Restore(restored);
        Assert(restoredAgain == restored, "second Restore is idempotent");

        // Non-zero baseline (Pvp bit 1 already set before mod enabled FFA)
        int prePvp = unrelatedFlags | 1;
        int subFfOnly = guard.Apply(prePvp, ffaEnabled: true, enablePvpFlag: false, enableFriendlyFireFlag: true);
        Assert(subFfOnly == (unrelatedFlags | 4), "sub-flag selection toggles managed bits accurately");
        int restoredNonZero = guard.Restore(subFfOnly);
        Assert(restoredNonZero == prePvp, "restore recovers original non-zero Pvp baseline");
    }

    private static void TestHotkeyChordDetector()
    {
        var detector = new HotkeyChordDetector();

        // Negative cases: bare F10, other modifiers, unfocused window
        Assert(!detector.Update(appFocused: true, ctrlDown: false, altDown: false, shiftDown: false, f10Down: true), "bare F10 must NOT trigger");
        detector.Update(true, false, false, false, false);
        Assert(!detector.Update(appFocused: true, ctrlDown: true, altDown: true, shiftDown: false, f10Down: true), "Ctrl+Alt+F10 must NOT trigger");
        detector.Update(true, false, false, false, false);
        Assert(!detector.Update(appFocused: true, ctrlDown: true, altDown: false, shiftDown: true, f10Down: true), "Ctrl+Shift+F10 must NOT trigger");
        detector.Update(true, false, false, false, false);
        Assert(!detector.Update(appFocused: false, ctrlDown: true, altDown: false, shiftDown: false, f10Down: true), "unfocused Ctrl+F10 must NOT trigger");
        Assert(!detector.Update(true, true, false, false, true), "refocus with held F10 must not open panel");
        Assert(!detector.Update(appFocused: true, ctrlDown: true, altDown: false, shiftDown: false, f10Down: false), "Ctrl alone must NOT trigger");

        // Positive rising edge: Ctrl+F10 fires once
        Assert(detector.Update(appFocused: true, ctrlDown: true, altDown: false, shiftDown: false, f10Down: true), "Ctrl+F10 rising edge fires once");
        // Held across next frames: must NOT re-fire
        Assert(!detector.Update(appFocused: true, ctrlDown: true, altDown: false, shiftDown: false, f10Down: true), "held Ctrl+F10 does not repeat");
        // Releasing Ctrl while F10 stays held, then pressing Ctrl again: must NOT double-fire
        Assert(!detector.Update(appFocused: true, ctrlDown: false, altDown: false, shiftDown: false, f10Down: true), "releasing Ctrl while holding F10 does not fire");
        Assert(!detector.Update(appFocused: true, ctrlDown: true, altDown: false, shiftDown: false, f10Down: true), "re-pressing Ctrl while F10 still held does not double-fire");

        // Releasing F10 resets latch, next Ctrl+F10 fires once
        Assert(!detector.Update(appFocused: true, ctrlDown: true, altDown: false, shiftDown: false, f10Down: false), "releasing F10 rearms detector");
        Assert(detector.Update(appFocused: true, ctrlDown: true, altDown: false, shiftDown: false, f10Down: true), "second Ctrl+F10 after release fires once");
    }

    private static void TestManifestBuildGuard()
    {
        const string validManifest = "\"AppState\" { \"appid\" \"1371980\" \"buildid\" \"22928553\" }";
        Assert(PvpArenaPolicy.IsExpectedManifestBuild(validManifest, out string detected) && detected == "22928553",
            "valid 22928553 appmanifest passes");

        // Negative cases
        Assert(!PvpArenaPolicy.IsExpectedManifestBuild("\"buildid\" \"22928554\"", out string wrong) && wrong == "22928554",
            "mismatched buildid fails");
        Assert(!PvpArenaPolicy.IsExpectedManifestBuild("\"appid\" \"1371980\"", out _),
            "missing buildid fails");
        Assert(!PvpArenaPolicy.IsExpectedManifestBuild("", out _), "empty manifest fails");
        Assert(!PvpArenaPolicy.IsExpectedManifestBuild(null, out _), "null manifest fails");
    }

    private static void TestHookTableIntegrity()
    {
        Assert(PvpArenaPolicy.Hooks.Length == 14, "expected 14 registered Harmony hooks");
        var seen = new HashSet<string>();
        bool allValid = true;
        bool hasCreateSystems = false;
        bool hasIcfParryHook = false;
        foreach (var h in PvpArenaPolicy.Hooks)
        {
            if (string.IsNullOrWhiteSpace(h.Type) || string.IsNullOrWhiteSpace(h.Method) || string.IsNullOrWhiteSpace(h.Return) || h.Args == null)
                allValid = false;
            if (h.Type == "Il2CppQuantum.SystemSetup" && h.Method == "CreateSystems")
                hasCreateSystems = true;
            if (h.Method == "GetEffectiveDuelParryCooldown")
                hasIcfParryHook = true;
            string key = h.Type + "::" + h.Method + "(" + string.Join(",", h.Args) + ")";
            if (!seen.Add(key))
                allValid = false;
        }
        Assert(allValid, "all hook descriptors are non-empty and unique");
        Assert(hasCreateSystems, "SystemSetup.CreateSystems hook registered for clean world-reload reset");
        Assert(!hasIcfParryHook, "ICF-folded GetEffectiveDuelParryCooldown (0x09DD2D0) must NEVER be hooked");
    }
}
