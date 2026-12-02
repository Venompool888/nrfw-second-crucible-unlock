using System;
using System.Collections.Generic;
using CrucibleUnlock;

internal static class BrokenVowCompletePolicyTests
{
    internal static void Run()
    {
        if (BrokenVowCompletePolicy.PackShieldState(BrokenVowCompletePolicy.ShieldStateAttached) != 0 ||
            BrokenVowCompletePolicy.PackShieldState(BrokenVowCompletePolicy.ShieldStateDetached) != 16777216 ||
            BrokenVowCompletePolicy.PackShieldState(BrokenVowCompletePolicy.ShieldStateDetachedAlive) != 33554432)
            throw new Exception("BrokenVowCompletePolicy shield state bit-packing mismatch.");

        var unwiredGuids = new long[]
        {
            BrokenVowCompletePolicy.LongRunAttackGuid,
            BrokenVowCompletePolicy.DelayedAttackGuid,
            BrokenVowCompletePolicy.DelayedAttackFollowUpGuid,
            BrokenVowCompletePolicy.SpinAttackForwardGuid,
            BrokenVowCompletePolicy.Phase2TauntGuid,
            BrokenVowCompletePolicy.ShieldLeftAttackGuid,
            BrokenVowCompletePolicy.ShieldRightAttackGuid
        };
        if (new HashSet<long>(unwiredGuids).Count != unwiredGuids.Length)
            throw new Exception("Duplicate unwired attack GUIDs.");

        if (!BrokenVowCompletePolicy.IsPhase2TauntOncePerFight(
                BrokenVowCompletePolicy.Phase2TauntCooldownRaw,
                BrokenVowCompletePolicy.Phase2TauntWeightRaw) ||
            BrokenVowCompletePolicy.IsPhase2TauntOncePerFight(65536L, BrokenVowCompletePolicy.Phase2TauntWeightRaw) ||
            BrokenVowCompletePolicy.IsPhase2TauntOncePerFight(BrokenVowCompletePolicy.Phase2TauntCooldownRaw, 65536L))
            throw new Exception("BrokenVowCompletePolicy Phase 2 taunt invariant mismatch.");

        if (BrokenVowCompletePolicy.CooldownFlagRangedRetaliation != 4)
            throw new Exception("CooldownFlags.RangedRetaliation constant mismatch.");

        int first = 0, second = 0;
        var failure = new InvalidOperationException("commit failed");
        try
        {
            BrokenVowCompletePolicy.Commit(new List<(Action, Action)>
            {
                (() => first = 1, () => first = 0),
                (() => second = 2, () => second = 0),
                (() => throw failure, () => { })
            });
            throw new Exception("Failed commit was not reported.");
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error, failure)) { }
        if (first != 0 || second != 0) throw new Exception("Failed second write must undo the first write.");
        BrokenVowCompletePolicy.Commit(new List<(Action, Action)>
        {
            (() => first = 1, () => first = 0),
            (() => second = 2, () => second = 0)
        });
        if (first != 1 || second != 2) throw new Exception("Retry must commit both fields together.");

        Console.WriteLine("PASS: Broken Vow complete AI restoration policy checks.");
    }
}
