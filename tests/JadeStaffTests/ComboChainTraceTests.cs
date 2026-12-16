#nullable enable
using System;
using System.Collections.Generic;
using NRFWJadeStaff;

internal static class ComboChainTraceTests
{
    private const long RawOne = JadeStaffPolicy.RawFpOne;

    private static JadeComboChainSample MakeSample(
        long actionGuid,
        int reqId,
        int localFrame,
        int simTick,
        long wallMs,
        long? staminaRaw = 60L * RawOne,
        bool hasController = true,
        bool attackDown = false,
        bool attackWasPressed = false,
        bool attackWasReleased = false,
        int inputModifiers = 0,
        bool hasMoveInput = false,
        int queuedPluginIndex = -1,
        bool wasAttackReleased = true,
        bool shouldUpdateCombo = true,
        int mhAtk = 0,
        int mhHeroAtk = 0,
        bool holdingInput = false,
        int comboLen = 4,
        long comboNextGuid = 0,
        bool? allowsQueue = true,
        bool? intNext = null,
        bool? canAffordKicks = null,
        bool? intKicks = null) =>
        new(
            actionGuid,
            reqId,
            localFrame,
            simTick,
            wallMs,
            staminaRaw,
            hasController,
            attackDown,
            attackWasPressed,
            attackWasReleased,
            inputModifiers,
            hasMoveInput,
            queuedPluginIndex,
            wasAttackReleased,
            shouldUpdateCombo,
            mhAtk,
            mhHeroAtk,
            holdingInput,
            comboLen,
            comboNextGuid,
            allowsQueue,
            intNext,
            canAffordKicks,
            intKicks);

    private static List<string> Feed(JadeComboChainTrace trace, IEnumerable<JadeComboChainSample> samples)
    {
        var all = new List<string>();
        foreach (var s in samples)
        {
            var lines = trace.Observe(in s);
            for (int i = 0; i < lines.Count; i++) all.Add(lines[i]);
        }
        return all;
    }

    internal static void Run(Action<bool, string> assert)
    {
        // 1. Full 4-stage completion -> COMPLETED_KICKS, single summary line, no detail spam.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 100, 1000, attackDown: true, attackWasPressed: true),
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 47, 130, 1400, queuedPluginIndex: 3),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 0, 131, 1416),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 165, 1980, queuedPluginIndex: 3),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 0, 166, 2000, comboNextGuid: JadeStaffPolicy.ActionJadeB2124KicksGuid, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 66, 215, 2800, queuedPluginIndex: 9, canAffordKicks: true, intNext: true, intKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124KicksGuid, 4, 0, 216, 2816),
                MakeSample(JadeStaffPolicy.ActionJadeB2124KicksGuid, 4, 86, 250, 3400),
                MakeSample(0L, 0, 0, 251, 3416),
            });
            assert(lines.Count == 1, "completed 4-stage emits 1 summary line");
            assert(lines[0].Contains("outcome=Kicks->idle") && lines[0].Contains("reason=COMPLETED_KICKS"),
                "completed 4-stage classifies COMPLETED_KICKS");
        }

        // 2a. Spin exhaustion with stamina <= 0 -> SPIN_EXHAUSTED + detail.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 40, 600),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 0, 41, 616, staminaRaw: 5L * RawOne, canAffordKicks: true, comboNextGuid: JadeStaffPolicy.ActionJadeB2124KicksGuid),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 66, 90, 1400, staminaRaw: 0L, attackDown: true, attackWasPressed: true, canAffordKicks: false),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 105, 1650, staminaRaw: -2L * RawOne, canAffordKicks: false),
                MakeSample(0L, 0, 0, 106, 1666, staminaRaw: 0L),
            });
            assert(lines.Count == 2, "spin stop emits summary + detail line");
            assert(lines[0].Contains("reason=SPIN_EXHAUSTED"), "stamina<=0 classified as SPIN_EXHAUSTED");
            assert(lines[1].StartsWith("[combo-diag-detail]"), "spin stop emits detail line");
        }

        // 2b. Spin exhaustion with POSITIVE stamina where CanAffordKicks=false -> SPIN_EXHAUSTED.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 40, 600),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 66, 90, 1400, staminaRaw: 10L * RawOne, canAffordKicks: false),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 105, 1650, staminaRaw: 12L * RawOne, canAffordKicks: false),
                MakeSample(0L, 0, 0, 106, 1666),
            });
            assert(lines.Count == 2 && lines[0].Contains("reason=SPIN_EXHAUSTED"),
                "positive stamina with CanAffordKicks=false classified as SPIN_EXHAUSTED");
        }

        // 3. B2 single-slot queue (-1 -> 9 is NOT a swallow; subsequent press while _prevQueuedPluginIndex=9 IS !SWALLOW).
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 10, 20, 300, attackDown: true, attackWasPressed: true, queuedPluginIndex: 9),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 42, 35, 550, attackDown: true, attackWasPressed: true, queuedPluginIndex: 9),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 0, 41, 650, canAffordKicks: true, comboNextGuid: JadeStaffPolicy.ActionJadeB2124KicksGuid),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 95, 1450, canAffordKicks: true),
                MakeSample(0L, 0, 0, 96, 1466),
            });
            assert(lines.Count == 2 && lines[0].Contains("reason=SPIN_NO_INPUT_B2_SWALLOWED") &&
                lines[0].Contains("press=[f10,f42!SWALLOW(q=9)]"),
                "B2 first -1->9 press is not falsely tagged !SWALLOW while second press with prev q=9 is !SWALLOW");
        }

        // 4. Held Attack across B2 -> Spin with WasAttackReleased=false -> SPIN_NO_INPUT_HELD_FROM_B2.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 45, 35, 550, attackDown: true, wasAttackReleased: false),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 0, 36, 566, attackDown: true, wasAttackReleased: false, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 90, 1400, attackDown: true, wasAttackReleased: false, canAffordKicks: true),
                MakeSample(0L, 0, 0, 91, 1416),
            });
            assert(lines.Count == 2 && lines[0].Contains("reason=SPIN_NO_INPUT_HELD_FROM_B2"),
                "held Attack across B2->Spin classified as SPIN_NO_INPUT_HELD_FROM_B2");
        }

        // 5a-d. Spin press while q=-1 that never queues across 4 sub-causes.
        static string RunSpinPressMiss(bool wasRel, int mod, bool? allowQ)
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 0, 31, 416, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 30, 50, 700, attackDown: true, attackWasPressed: true, queuedPluginIndex: -1, wasAttackReleased: wasRel, inputModifiers: mod, allowsQueue: allowQ),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 90, 1400, canAffordKicks: true),
                MakeSample(0L, 0, 0, 91, 1416),
            });
            return lines[0];
        }
        assert(RunSpinPressMiss(false, 0, true).Contains("reason=SPIN_PRESSED_NOT_QUEUED_WAS_REL_0"), "wasRel=0 press miss");
        assert(RunSpinPressMiss(true, 4, true).Contains("reason=SPIN_PRESSED_NOT_QUEUED_MODIFIER"), "modifier press miss");
        assert(RunSpinPressMiss(true, 0, false).Contains("reason=SPIN_PRESSED_NOT_QUEUED_NO_ALLOW_QUEUE"), "disallowQueue press miss");
        assert(RunSpinPressMiss(true, 0, true).Contains("reason=SPIN_PRESSED_NOT_QUEUED_OTHER"), "other press miss");

        // 6. Queue set during Spin then cleared before exit -> SPIN_QUEUE_DROPPED + drop context.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 0, 31, 416, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 25, 45, 650, attackDown: true, attackWasPressed: true, queuedPluginIndex: 9, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 67, 80, 1200, queuedPluginIndex: -1, canAffordKicks: true, intNext: true, intKicks: false, allowsQueue: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 95, 1450, canAffordKicks: true),
                MakeSample(0L, 0, 0, 96, 1466),
            });
            assert(lines.Count == 2 && lines[0].Contains("reason=SPIN_QUEUE_DROPPED") && lines[1].Contains("Spin.drop=["),
                "Spin queue drop records SPIN_QUEUE_DROPPED and drop context");
        }

        // 7. Queue still populated on exit -> SPIN_QUEUE_HELD_NOT_EXEC.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 95, 1450, queuedPluginIndex: 9, canAffordKicks: true),
                MakeSample(0L, 0, 0, 96, 1466, queuedPluginIndex: 9),
            });
            assert(lines.Count == 2 && lines[0].Contains("reason=SPIN_QUEUE_HELD_NOT_EXEC"),
                "queue held at Spin exit classified as SPIN_QUEUE_HELD_NOT_EXEC");
        }

        // 8. ComboNextGuid mismatch during Spin -> SPIN_COMBO_NEXT_MISMATCH.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 5, 35, 480, comboNextGuid: JadeStaffPolicy.ActionJadeB1Guid, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 95, 1450, canAffordKicks: true),
                MakeSample(0L, 0, 0, 96, 1466),
            });
            assert(lines.Count == 2 && lines[0].Contains("reason=SPIN_COMBO_NEXT_MISMATCH"),
                "ComboNextGuid mismatch classified as SPIN_COMBO_NEXT_MISMATCH");
        }

        // 9. Early interrupt (f40 to another action) -> SPIN_INTERRUPTED_OTHER.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 40, 60, 900, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionRollTripGuid, 4, 0, 61, 916),
            });
            assert(lines.Count == 2 && lines[0].Contains("reason=SPIN_INTERRUPTED_OTHER"),
                "Spin exited early to RollTrip classified as SPIN_INTERRUPTED_OTHER");
        }

        // 10. Direct Spin -> B1 restart flushes chain #1 AND begins chain #2 cleanly.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 80, 1200, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 4, 0, 81, 1216),
                MakeSample(0L, 0, 0, 90, 1366),
            });
            assert(lines.Count == 3, "Spin->B1 flushes #1 (summary+detail) and later idle flushes #2 (STOPPED_BEFORE_SPIN)");
            assert(lines[0].StartsWith("[combo-diag] #1 outcome=Spin->B1"), "chain #1 records Spin->B1 restart");
            assert(lines[2].StartsWith("[combo-diag] #2 outcome=B1->idle reason=STOPPED_BEFORE_SPIN"),
                "chain #2 immediately captured B1->idle");
        }

        // 11. Late press 4 ticks after Spin -> idle emits [combo-diag-post] ... latePress=+4.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 94, 90, 1400, canAffordKicks: true),
                MakeSample(0L, 0, 0, 91, 1416),
                MakeSample(0L, 0, 0, 92, 1433),
                MakeSample(0L, 0, 0, 93, 1450),
                MakeSample(0L, 0, 0, 94, 1466, attackDown: true, attackWasPressed: true),
            });
            assert(lines.Count == 3 && lines[2].StartsWith("[combo-diag-post] #1 latePress=+4"),
                "late press 4 ticks after Spin->idle emits [combo-diag-post] latePress=+4");
        }

        // 12. Missing controller does not throw, and MaxChains caps output at 24 chains.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB1Guid, 1, 0, 10, 100, hasController: false, queuedPluginIndex: -1),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 2, 54, 30, 400, hasController: false),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 3, 118, 80, 1200, hasController: false),
                MakeSample(0L, 0, 0, 81, 1216, hasController: false),
            });
            assert(lines.Count == 2 && lines[1].Contains("Spin.ctrl=0"),
                "missing controller degrades safely and logs Spin.ctrl=0");

            var capped = new JadeComboChainTrace();
            int totalEmitted = 0;
            int tick = 0;
            for (int c = 1; c <= JadeComboChainTrace.MaxChains + 3; c++)
            {
                var batch = Feed(capped, new[]
                {
                    MakeSample(JadeStaffPolicy.ActionJadeB1Guid, c * 10 + 1, 0, ++tick, tick * 16L),
                    MakeSample(0L, 0, 0, ++tick, tick * 16L),
                });
                totalEmitted += batch.Count;
            }
            assert(totalEmitted == JadeComboChainTrace.MaxChains && capped.Finished,
                "MaxChains=24 caps emitted chains");
        }

        // 13. 3-stage chain starting at B2 -> Spin -> Kicks -> idle completes cleanly, and Spin -> B2 restarts cleanly.
        {
            var trace = new JadeComboChainTrace();
            var lines = Feed(trace, new[]
            {
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 1, 0, 100, 1000, attackDown: true, attackWasPressed: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 1, 54, 139, 1650, queuedPluginIndex: 9),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 2, 0, 140, 1666, comboNextGuid: JadeStaffPolicy.ActionJadeB2124KicksGuid, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 2, 66, 182, 2350, queuedPluginIndex: 9, canAffordKicks: true, intNext: true, intKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124KicksGuid, 3, 0, 183, 2366),
                MakeSample(JadeStaffPolicy.ActionJadeB2124KicksGuid, 3, 86, 217, 2933),
                MakeSample(0L, 0, 0, 218, 2950),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 4, 0, 230, 3150, attackDown: true, attackWasPressed: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2124Guid, 5, 94, 300, 4300, canAffordKicks: true),
                MakeSample(JadeStaffPolicy.ActionJadeB2Guid, 6, 0, 301, 4316),
                MakeSample(0L, 0, 0, 310, 4466),
            });
            assert(lines.Count == 4 &&
                lines[0].StartsWith("[combo-diag] #1 outcome=Kicks->idle reason=COMPLETED_KICKS") &&
                lines[1].StartsWith("[combo-diag] #2 outcome=Spin->B2") &&
                lines[3].StartsWith("[combo-diag] #3 outcome=B2->idle reason=STOPPED_BEFORE_SPIN"),
                "3-stage B2->Spin->Kicks completes COMPLETED_KICKS and Spin->B2 restarts cleanly");
        }
    }
}
