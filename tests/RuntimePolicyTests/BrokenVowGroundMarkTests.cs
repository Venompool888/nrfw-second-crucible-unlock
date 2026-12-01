using System;
using CrucibleUnlock;

internal static class BrokenVowGroundMarkTests
{
    internal static void Run()
    {
        const long shieldSlam = 2349966605911163758L;
        const long echoKnight = 1391302550643816261L;
        const long otherSmallArea = 1731200086129670444L;
        bool Show(long guid, int state) => BrokenVowGroundMarkPolicy.ShouldShow(guid, state);
        if (!Show(shieldSlam, 0) || !Show(shieldSlam, 1) || Show(shieldSlam, 2) || Show(shieldSlam, 3))
            throw new Exception("Shield slam must stay visible until native damage has entered Linger.");
        if (Show(echoKnight, 1) || Show(otherSmallArea, 1))
            throw new Exception("Shared view or duplicate asset name must not enable the marker.");
        // Both areas can share a position. The older one enters Linger
        // while the later one is still active, then prediction rewinds.
        foreach (var (first, second, expected) in new[] { (1, 1, 2), (2, 1, 1), (1, 1, 2), (2, 2, 0) })
            if ((Show(shieldSlam, first) ? 1 : 0) + (Show(shieldSlam, second) ? 1 : 0) != expected)
                throw new Exception("Overlapping slams must follow individual native states.");

        // Native tracks peak at impact, then fade to zero before damage ends.
        CheckHeldIntro(new[] { (0f, 0f), (.1f, 1f), (1.2267f, .303997f), (2.9f, 0f) },
            BrokenVowGroundMarkPolicy.CoreHoldTime, .303997f);
        CheckHeldIntro(new[] { (0f, 0f), (.1f, 1f), (1.51382f, .695504f), (5f, 0f) },
            BrokenVowGroundMarkPolicy.SidesHoldTime, .695504f);
        Console.WriteLine("PASS: Broken Vow native phase, overlapping areas and original art sustain keys.");
    }

    private static void CheckHeldIntro((float time, float opacity)[] authored, float anchor, float expected)
    {
        var held = BrokenVowGroundMarkPolicy.HeldIntro(authored, key => key.time, anchor);
        if (held.Length != 3 || held[^1].opacity != expected || authored[^1].opacity != 0f)
            throw new Exception("The held native layer must stay legible without changing the pooled original.");
        for (int i = 0; i < held.Length; i++)
            if (held[i] != authored[i]) throw new Exception("Altered the authored impact animation.");
        foreach (float bad in new[] { 0f, .75f, authored[^1].time })
        {
            try { BrokenVowGroundMarkPolicy.HeldIntro(authored, key => key.time, bad); }
            catch (InvalidOperationException) { continue; }
            throw new Exception("Unexpected native track structure must be rejected.");
        }
    }
}
