using System;
using EchoCombo;

internal static class Program
{
    private static int _passed;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        _passed++;
    }

    private static void CheckClose(double actual, double expected, string name)
    {
        if (Math.Abs(actual - expected) > 1e-4)
            throw new InvalidOperationException($"FAIL {name}: expected {expected}, got {actual}");
        _passed++;
    }

    public static int Main()
    {
        TestDefaultConfig();
        TestDirectStudioJsonExport();
        TestRejectsInvalidConfigs();
        TestLandingAndQuaternionMath();
        TestStateMachineHappyPath();
        TestStateMachineEdgeCases();
        TestRuntimeSafety();
        TestDeferredRestore();
        TestRobustness();
        Console.WriteLine($"PASS: EchoComboTests {_passed}/{_passed} checks passed.");
        return 0;
    }

    private static void TestDefaultConfig()
    {
        var table = EchoComboPolicy.ParseConfig(EchoComboPolicy.DefaultConfigJson);
        Check(table.Errors.Length == 0, "default config has zero parse errors");
        Check(table.Rules.Length == 1, "default config has 1 rule");
        var r = table.Rules[0];
        Check(r.Name == "测试", "default rule name matches");
        CheckClose(r.Chance, 1.0, "default chance 1.0");
        CheckClose(r.CooldownSeconds, 8.0, "default cooldown 8.0");
        Check(r.OpenerGuid == 2814110073010214213L, "opener maps to echoKnightAttackDAttackData");
        Check(r.Steps.Length == 5, "5 enabled steps");
        Check(r.Steps[0].Kind == ComboNodeKind.Move && Math.Abs(r.Steps[0].EndSec - 1.687) < 1e-4, "opener cut at 1.687s");
        Check(r.Steps[1].Kind == ComboNodeKind.BlinkOut, "step 1 is blink_out");
        Check(r.Steps[2].Kind == ComboNodeKind.Wait && Math.Abs(r.Steps[2].Duration - 1.0) < 1e-4, "step 2 is wait 1.0s");
        Check(r.Steps[3].Kind == ComboNodeKind.BlinkIn && r.Steps[3].PositionMode == BlinkPositionMode.TargetRelative, "step 3 is blink_in target_relative");
        CheckClose(r.Steps[3].OffsetZ, 1.8, "default blink_in offsetZ 1.8m");
        Check(r.Steps[4].Kind == ComboNodeKind.Move && r.Steps[4].ActionGuid == 2908228002438339425L, "step 4 maps to echoKnightAttackAAttackData");
        CheckClose(r.Steps[4].StartSec, 0.45, "follow-up startSec 0.45");
        Check(EchoComboPolicy.IsEchoKnightNpc(790324362694538264L), "recognizes main Echo Knight NPC");
        Check(EchoComboPolicy.IsEchoKnightNpc(3396401964116667469L), "recognizes plagued Echo Knight NPC");
        Check(!EchoComboPolicy.IsEchoKnightNpc(123456L), "rejects unrelated NPC");
        CheckClose(EchoComboPolicy.ParkHeightMeters, 0.0, "ground-level park avoids camera pull-up");
        CheckClose(EchoComboPolicy.BlinkVfxHeightOffset, 0.0, "no extra VFX vertical offset above prefab children");
        Check(EchoComboPolicy.BlinkOutVfxKeys.Length >= 2, "blink-out VFX keys populated");
        Check(EchoComboPolicy.BlinkInVfxKeys.Length >= 2, "blink-in VFX keys populated");
        Check(EchoComboPolicy.BlinkOutVfxKeys[0] == "pooled_prefab_3e6482e0d1d73d643a393d43a6d7c335", "primary blink-out key matches catalog.bin");
        Check(EchoComboPolicy.BlinkInVfxKeys[0] == "pooled_prefab_ff158aabee4dac7468cd42f2ae551e16", "primary blink-in key matches catalog.bin");
    }

    private static void TestDirectStudioJsonExport()
    {
        string studioJson = @"{
          ""schemaVersion"": 1,
          ""name"": ""直导测试"",
          ""arena"": { ""startPos"": { ""x"": 0, ""z"": -3, ""yawDeg"": 0 }, ""targetPos"": { ""x"": 0, ""z"": 3 } },
          ""nodes"": [
            { ""id"": ""m1"", ""type"": ""move"", ""enabled"": true, ""clipName"": ""attackDashForwardD1Step"", ""startSec"": 0, ""endSec"": 1.5 },
            { ""id"": ""muted"", ""type"": ""move"", ""enabled"": false, ""clipName"": ""attackB"", ""startSec"": 0, ""endSec"": 2.0 },
            { ""id"": ""bo"", ""type"": ""blink_out"", ""enabled"": true, ""vfxDuration"": 0.22 },
            { ""id"": ""w"", ""type"": ""wait"", ""enabled"": true, ""duration"": 1.2 },
            { ""id"": ""bi"", ""type"": ""blink_in"", ""enabled"": true, ""positionMode"": ""target_relative"", ""offsetX"": 0, ""offsetZ"": 2.8, ""faceTarget"": true },
            { ""id"": ""m2"", ""type"": ""move"", ""enabled"": true, ""clipName"": ""attackAoEE"", ""startSec"": 0.85, ""endSec"": 4.6 }
          ]
        }";
        var table = EchoComboPolicy.ParseConfig(studioJson);
        Check(table.Errors.Length == 0, "direct studio export parses cleanly");
        Check(table.Rules.Length == 1 && table.Rules[0].Steps.Length == 5, "disabled node filtered out leaving 5 steps");
        Check(table.Rules[0].Steps[4].ActionGuid == 2209306885487320688L, "attackAoEE maps to echoKnightAttackEAttackData");

        string orbFieldJson = @"{
          ""schemaVersion"": 1,
          ""name"": ""测试"",
          ""arena"": { ""startPos"": { ""x"": 0, ""z"": -3, ""yawDeg"": 0 }, ""targetPos"": { ""x"": 0, ""z"": 3 } },
          ""nodes"": [
            { ""id"": ""move_28_5qpu"", ""type"": ""move"", ""enabled"": true, ""clipName"": ""attackDashForwardD1Step"", ""label"": ""疾冲突刺 · 一段"", ""startSec"": 0, ""endSec"": 1.687, ""speed"": 1, ""blendIn"": 0.16, ""rootMotion"": ""carry"", ""yawOffsetDeg"": 0, ""emitGhostOrb"": ""auto"", ""orbEmitSec"": null },
            { ""id"": ""blink_out_29_3n64"", ""type"": ""blink_out"", ""enabled"": true, ""label"": ""闪现消失"", ""vfxDuration"": 0.22, ""vfxStyle"": ""echo_void"", ""leaveGhost"": true },
            { ""id"": ""wait_30_xyv4"", ""type"": ""wait"", ""enabled"": true, ""label"": ""潜伏等待"", ""duration"": 1, ""visibleBehavior"": ""hold_pose"" },
            { ""id"": ""blink_in_31_b94q"", ""type"": ""blink_in"", ""enabled"": true, ""label"": ""闪现现身"", ""vfxDuration"": 0.22, ""vfxStyle"": ""echo_void"", ""positionMode"": ""target_relative"", ""offsetX"": 0, ""offsetZ"": 2.8, ""faceTarget"": true, ""yawDeg"": 0 },
            { ""id"": ""move_35_v8eb"", ""type"": ""move"", ""enabled"": true, ""clipName"": ""attackSwipeTripleA1stStep"", ""label"": ""三连横扫 · 一段"", ""startSec"": 0.612, ""endSec"": 5.98, ""speed"": 1, ""blendIn"": 0.16, ""rootMotion"": ""carry"", ""yawOffsetDeg"": 0, ""emitGhostOrb"": ""auto"", ""orbEmitSec"": null }
          ]
        }";
        var orbTable = EchoComboPolicy.ParseConfig(orbFieldJson);
        Check(orbTable.Errors.Length == 0, "studio export with emitGhostOrb fields parses cleanly");
        Check(orbTable.Rules.Length == 1 && orbTable.Rules[0].Steps.Length == 5, "5 steps parsed from orbFieldJson");
        Check(orbTable.Rules[0].Name == "测试", "rule name preserved");
    }

    private static void TestRejectsInvalidConfigs()
    {
        Check(EchoComboPolicy.ParseConfig("").Errors.Length > 0, "rejects empty json");
        Check(EchoComboPolicy.ParseConfig("{ bad json").Errors.Length > 0, "rejects syntax error json");
        Check(EchoComboPolicy.ParseConfig(@"{""nodes"":[{""type"":""blink_out""}]}").Errors.Length > 0, "rejects non-move opener");
        Check(EchoComboPolicy.ParseConfig(@"{""nodes"":[{""type"":""move"",""clipName"":""nonExistentClip"",""startSec"":0,""endSec"":1}]}").Errors.Length > 0, "rejects unknown clipName");
        Check(EchoComboPolicy.ParseConfig(@"{""nodes"":[{""type"":""move"",""clipName"":""attackB"",""startSec"":2,""endSec"":1}]}").Errors.Length > 0, "rejects endSec <= startSec");
        Check(EchoComboPolicy.ParseConfig(@"{""nodes"":[{""type"":""move"",""clipName"":""attackB"",""startSec"":0,""endSec"":1},{""type"":""wait"",""duration"":-1}]}").Errors.Length > 0, "rejects negative wait duration");
        Check(EchoComboPolicy.ParseConfig(@"{""combos"":[{""name"":""badChance"",""chance"":1.5,""nodes"":[{""type"":""move"",""clipName"":""attackB""}]}]}").Errors.Length > 0, "rejects chance > 1");
    }

    private static void TestLandingAndQuaternionMath()
    {
        // Target at (0,3) facing -Z (0,-1): behind is +Z, front is -Z, left is +X, right is -X.
        var behind = new ComboStep { Kind = ComboNodeKind.BlinkIn, PositionMode = BlinkPositionMode.TargetRelative, OffsetX = 0, OffsetZ = 2.8, FaceTarget = true };
        var r1 = EchoComboPolicy.ComputeBlinkLanding(behind, 0, -2, 0, 0, 3, 0, -1);
        CheckClose(r1.X, 0.0, "behind X");
        CheckClose(r1.Z, 5.8, "behind Z");
        CheckClose(Math.Abs(r1.YawRad), Math.PI, "behind faces -Z toward target");

        var left = new ComboStep { Kind = ComboNodeKind.BlinkIn, PositionMode = BlinkPositionMode.TargetRelative, OffsetX = 3.0, OffsetZ = 0, FaceTarget = true };
        var r2 = EchoComboPolicy.ComputeBlinkLanding(left, 0, -2, 0, 0, 3, 0, -1);
        CheckClose(r2.X, 3.0, "left X");
        CheckClose(r2.Z, 3.0, "left Z");
        CheckClose(r2.YawRad, -Math.PI / 2, "left faces -X toward target");

        var vanishRel = new ComboStep { Kind = ComboNodeKind.BlinkIn, PositionMode = BlinkPositionMode.VanishRelative, OffsetX = 0, OffsetZ = 2.0, FaceTarget = false, YawDeg = 90 };
        var r3 = EchoComboPolicy.ComputeBlinkLanding(vanishRel, 1, 2, 0, 0, 0, 0, -1);
        CheckClose(r3.X, 1.0, "vanishRel X");
        CheckClose(r3.Z, 4.0, "vanishRel Z");
        CheckClose(r3.YawRad, Math.PI / 2, "explicit yawDeg 90");

        var q = EchoComboPolicy.YawToQuaternionRaw(Math.PI / 2);
        double norm = Math.Sqrt(Math.Pow(q.Y / 65536.0, 2) + Math.Pow(q.W / 65536.0, 2));
        CheckClose(norm, 1.0, "quaternion is unit length");
    }

    private static void TestStateMachineHappyPath()
    {
        var rule = EchoComboPolicy.ParseConfig(EchoComboPolicy.DefaultConfigJson).Rules[0];
        long t0 = 100L << 16;
        var run = new EchoComboRun(rule, t0);

        // Before 1.687s -> Wait
        var a1 = run.Tick(t0 + EchoComboPolicy.SecondsRaw(0.8), true, true);
        Check(a1.Command == RunCommandKind.Wait && !run.IsHidden, "mid-opener waits visibly");

        // At 1.687s -> AbortAndEnterHidden
        var a2 = run.Tick(t0 + EchoComboPolicy.SecondsRaw(1.69), true, true);
        Check(a2.Command == RunCommandKind.AbortAndEnterHidden && run.IsHidden, "cut triggers hide");

        // During 1.0s wait -> HoldHidden
        var a3 = run.Tick(t0 + EchoComboPolicy.SecondsRaw(2.10), true, false);
        Check(a3.Command == RunCommandKind.HoldHidden && run.IsHidden, "wait holds hidden");

        // Wait finishes -> ExitHiddenTeleportAndAdvance with same-tick Move followup
        var a4 = run.Tick(t0 + EchoComboPolicy.SecondsRaw(2.70), true, false);
        Check(a4.Command == RunCommandKind.ExitHiddenTeleportAndAdvance && !run.IsHidden && a4.BlinkInStep != null, "wait end triggers blink_in");
        Check(a4.ActionGuid == 2908228002438339425L, "same-tick triggers follow-up swipe");
        CheckClose(a4.StartRaw / 65536.0, 0.45, "same-tick follow-up starts at 0.45s");

        // Running cleanly during follow-up
        var a5 = run.Tick(t0 + EchoComboPolicy.SecondsRaw(4.0), true, true);
        Check(a5.Command == RunCommandKind.Wait, "follow-up executing");

        // Follow-up ends early -> Finish done
        var a6 = run.Tick(t0 + EchoComboPolicy.SecondsRaw(5.0), true, false);
        Check(a6.Command == RunCommandKind.Finish && a6.Reason == "done", "finishes cleanly");
    }

    private static void TestRuntimeSafety()
    {
        Check(EchoComboPolicy.AllowsSimulation(true), "explicit offline permits simulation");
        Check(!EchoComboPolicy.AllowsSimulation(false) && !EchoComboPolicy.AllowsSimulation(null), "online/unknown never permit writes");

        int? saved = null;
        int value = 7;
        EchoComboPolicy.RestoreSaved(ref saved, x => value = x);
        Check(value == 7, "unowned flag untouched");
        saved = 1;
        EchoComboPolicy.RestoreSaved(ref saved, x => value = x);
        Check(value == 1 && saved == null, "restore original lock and relinquish ownership");
        value = 9;
        EchoComboPolicy.RestoreSaved(ref saved, x => value = x);
        Check(value == 9, "cleanup does not overwrite subsequent lock");

        var changed = new System.Collections.Generic.List<int>();
        bool[] visible = { true, false, true };
        try
        {
            EchoComboPolicy.HideEnabled(new[] { 0, 1, 2 }, changed, i => visible[i], i =>
            {
                if (i == 2) throw new InvalidOperationException();
                visible[i] = false;
            });
        }
        catch (InvalidOperationException) { }
        Check(changed.Count == 1 && changed[0] == 0 && !visible[0], "partial hide records each successful disable immediately");
        foreach (var i in changed) visible[i] = true;
        Check(visible[0] && !visible[1] && visible[2], "partial restore preserves pre-hidden renderers");

        var rule = EchoComboPolicy.ParseConfig(EchoComboPolicy.DefaultConfigJson).Rules[0];
        foreach (bool executing in new[] { true, false })
        {
            var run = new EchoComboRun(rule, 0);
            long hide = rule.Steps[0].PlayDurationRaw;
            long appear = hide + rule.Steps[2].DurationRaw;
            run.Tick(hide, true, true);
            run.Tick(appear, true, false);
            var cut = run.Tick(appear + rule.Steps[4].PlayDurationRaw, true, executing);
            Check(cut.Command == RunCommandKind.Finish && cut.AbortCurrent == executing, "cut only aborts the still-playing followup: " + executing);
        }
    }

    private static void TestDeferredRestore()
    {
        var pending = new PendingRestores<string>();
        int? block = 0, ai = 0;
        int blockWrites = 0, aiAttempts = 0, abandoned = 0;
        pending.Add(42, "boss");
        Check(pending.Contains(42) && blockWrites == 0, "enqueue on unload does not touch simulation");
        bool Attempt(string _)
        {
            EchoComboPolicy.RestoreSaved(ref block, x => blockWrites++);
            try { EchoComboPolicy.RestoreSaved(ref ai, x => { if (++aiAttempts == 1) throw new InvalidOperationException(); }); }
            catch (InvalidOperationException) { }
            return !block.HasValue && !ai.HasValue;
        }
        pending.Drain(Attempt, _ => abandoned++);
        Check(pending.Contains(42) && block == null && ai.HasValue, "partial failure retains only the unwritten flag");
        pending.Drain(Attempt, _ => abandoned++);
        Check(!pending.Contains(42) && blockWrites == 1 && aiAttempts == 2 && abandoned == 0, "next drain recovers without replaying successful writes");
        pending.Add(42, "boss");
        for (int i = 0; i < 4; i++) pending.Drain(_ => false, _ => abandoned++);
        Check(pending.Contains(42) && abandoned == 0, "four failing frames retain ownership");
        pending.Drain(_ => false, _ => abandoned++);
        Check(!pending.Contains(42) && abandoned == 1, "fifth failure abandons once");

        Check(EchoComboPolicy.SameExecution(123, 123, 7, 7), "cut matches exact action-layer request");
        Check(!EchoComboPolicy.SameExecution(123, 123, 7, 8), "same GUID restarted natively is not cut");
        Check(!EchoComboPolicy.SameExecution(123, 123, null, 7) && !EchoComboPolicy.SameExecution(123, 456, 7, 7), "unbound request or different layer action cannot be cut");
    }

    private static void TestRobustness()
    {
        // T-146: a bad positionMode rejects only that combo; it must never throw (which used to load the 100% test combo).
        string badMode = @"{""combos"":[
          {""name"":""good"",""nodes"":[{""type"":""move"",""clipName"":""attackB"",""startSec"":0,""endSec"":1}]},
          {""name"":""bad"",""nodes"":[{""type"":""move"",""clipName"":""attackB"",""startSec"":0,""endSec"":1},{""type"":""blink_in"",""positionMode"":""behind""}]}
        ]}";
        ComboTable badTable = null;
        bool threw = false;
        try { badTable = EchoComboPolicy.ParseConfig(badMode); }
        catch (Exception) { threw = true; }
        Check(!threw, "unknown positionMode does not throw out of ParseConfig");
        Check(badTable != null && badTable.Rules.Length == 1 && badTable.Rules[0].Name == "good", "unknown positionMode drops only its own combo");
        Check(badTable != null && badTable.Errors.Length == 1 && badTable.Errors[0].Contains("positionMode"), "unknown positionMode is reported as a config warning");
        var single = EchoComboPolicy.ParseConfig(@"{""nodes"":[{""type"":""move"",""clipName"":""attackB"",""startSec"":0,""endSec"":1},{""type"":""blink_in"",""positionMode"":""""}]}");
        Check(single.Rules.Length == 0 && single.Errors.Length == 1, "empty positionMode leaves no combo rather than a fallback");
        foreach (var mode in new[] { "target_relative", "vanish_relative", "absolute" })
        {
            var ok = EchoComboPolicy.ParseConfig(@"{""nodes"":[{""type"":""move"",""clipName"":""attackB"",""startSec"":0,""endSec"":1},{""type"":""blink_in"",""positionMode"":""" + mode + @"""}]}");
            Check(ok.Errors.Length == 0 && ok.Rules.Length == 1, "valid positionMode still parses: " + mode);
        }

        // Restore only while the live value is still the one we wrote.
        int? saved = 0;
        int live = 1, writes = 0;
        bool wrote = EchoComboPolicy.RestoreOwned(ref saved, v => { if (live != 1) return false; live = v; writes++; return true; });
        Check(wrote && live == 0 && writes == 1 && saved == null, "unchanged flag is restored and ownership released");
        saved = 0;
        live = 5;
        wrote = EchoComboPolicy.RestoreOwned(ref saved, v => { if (live != 1) return false; live = v; writes++; return true; });
        Check(!wrote && live == 5 && writes == 1 && saved == null, "flag changed by the game keeps its value and ownership is dropped");
        saved = 0;
        try { EchoComboPolicy.RestoreOwned<int>(ref saved, _ => throw new InvalidOperationException()); }
        catch (InvalidOperationException) { }
        Check(saved == 0, "unavailable component keeps ownership for the next attempt");
        saved = null;
        int calls = 0;
        Check(!EchoComboPolicy.RestoreOwned(ref saved, _ => { calls++; return true; }) && calls == 0, "nothing saved means nothing read or written");

        // Pending restores keyed by game pointer: a lone stale session entry is purged too.
        var restores = new System.Collections.Generic.Dictionary<IntPtr, PendingRestores<string>>();
        restores[new IntPtr(0x1000)] = new PendingRestores<string>();
        Check(EchoComboPolicy.RemoveOtherKeys(restores, new IntPtr(0x2000)) == 1 && restores.Count == 0, "lone stale session restore is purged");
        restores[new IntPtr(0x1000)] = new PendingRestores<string>();
        restores[new IntPtr(0x2000)] = new PendingRestores<string>();
        Check(EchoComboPolicy.RemoveOtherKeys(restores, new IntPtr(0x2000)) == 1 && restores.Count == 1 && restores.ContainsKey(new IntPtr(0x2000)),
            "current session restores survive the purge");
        Check(EchoComboPolicy.RemoveOtherKeys(restores, new IntPtr(0x2000)) == 0 && restores.Count == 1, "purge is a no-op when only the current session is queued");

        // Hidden-view fallback scan throttle.
        int countdown = 0;
        Check(EchoComboPolicy.TakeViewRescan(ref countdown), "first unresolved frame scans immediately");
        int scans = 0;
        for (int i = 1; i < EchoComboPolicy.ViewRescanIntervalFrames; i++) if (EchoComboPolicy.TakeViewRescan(ref countdown)) scans++;
        Check(scans == 0, "no rescan inside the interval");
        Check(EchoComboPolicy.TakeViewRescan(ref countdown), "rescan once the interval elapses");
        Check(EchoComboPolicy.ViewRescanIntervalFrames > 1, "fallback scan is actually throttled");

        // Raw action-layer request index guard.
        Check(EchoComboPolicy.IsValidRequestLayer(0) && EchoComboPolicy.IsValidRequestLayer(1), "audited Base/Action layers are readable");
        Check(!EchoComboPolicy.IsValidRequestLayer(-1) && !EchoComboPolicy.IsValidRequestLayer(EchoComboPolicy.RequestLayerSlots), "invalid or unaudited layer is never read");
        Check(!EchoComboPolicy.SameExecution(123, 123, 7, null), "unreadable current request never matches a cut");

        // Log rotation and VFX retry bounds.
        Check(!EchoComboPolicy.ShouldRotateLog(0) && !EchoComboPolicy.ShouldRotateLog(EchoComboPolicy.MaxLogBytes), "small log is kept");
        Check(EchoComboPolicy.ShouldRotateLog(EchoComboPolicy.MaxLogBytes + 1), "oversized log is rotated at startup");
        Check(EchoComboPolicy.MaxVfxRetries > 0 && EchoComboPolicy.MaxVfxRetries <= 5, "VFX retry is allowed but bounded");
    }

    private static void TestStateMachineEdgeCases()
    {
        var rule = EchoComboPolicy.ParseConfig(EchoComboPolicy.DefaultConfigJson).Rules[0];
        long t0 = 50L << 16;

        // Opener interrupted externally (e.g. parried) after grace period
        var r1 = new EchoComboRun(rule, t0);
        var c1 = r1.Tick(t0 + EchoComboPolicy.SecondsRaw(0.30), true, false);
        Check(c1.Command == RunCommandKind.Finish && c1.Reason == "opener interrupted", "early parry cancels combo");

        // Entity dies while hidden
        var r2 = new EchoComboRun(rule, t0);
        r2.Tick(t0 + EchoComboPolicy.SecondsRaw(1.70), true, true);
        var c2 = r2.Tick(t0 + EchoComboPolicy.SecondsRaw(2.00), false, false);
        Check(c2.Command == RunCommandKind.Finish && c2.Reason == "entity gone", "death ends run cleanly");

        // Timeout safety
        var r3 = new EchoComboRun(rule, t0);
        var c3 = r3.Tick(t0 + EchoComboPolicy.SecondsRaw(26.0), true, true);
        Check(c3.Command == RunCommandKind.Finish && c3.Reason == "combo timed out", "safety timeout triggers");

        // Clock backwards
        var r4 = new EchoComboRun(rule, t0);
        var c4 = r4.Tick(t0 - 100, true, true);
        Check(c4.Command == RunCommandKind.Finish && c4.Reason == "clock went backwards", "clock backwards handled");

        // Cooldown & deterministic chance
        Check(!EchoComboPolicy.CooldownElapsed(100L << 16, 105L << 16, 8.0), "cooldown blocks inside 8s");
        Check(EchoComboPolicy.CooldownElapsed(100L << 16, 108L << 16, 8.0), "cooldown opens at 8s");
        Check(EchoComboPolicy.ShouldTrigger(42UL, 100L << 16, 1.0), "chance 1.0 always triggers");
        Check(!EchoComboPolicy.ShouldTrigger(42UL, 100L << 16, 0.0), "chance 0.0 never triggers");
    }
}
