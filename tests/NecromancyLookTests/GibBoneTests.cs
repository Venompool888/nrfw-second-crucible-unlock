using System;
using System.Collections.Generic;
using Necromancy;

// T-048: which GibSystem.m_allBones entries are dropped before minion VFX clones are destroyed.
internal static class GibBoneTests
{
    internal static void Run(Action<bool, string> check)
    {
        IntPtr P(long value) => new IntPtr(value);
        var skeleton = new List<(IntPtr Pointer, bool Alive)>
        {
            (P(100), true), // pelvis
            (P(200), true), // spine bone the clone hangs on
            (P(201), true), // VFX clone root
            (P(202), true), // VFX child "Smoke"
            (P(300), true), // arm
            (P(203), true), // VFX child "Sparks"
        };
        var owned = new HashSet<IntPtr> { P(201), P(202), P(203) };
        check(MinionLookPolicy.MayDestroyVfxAfterGibForget(true), "clones may be destroyed after their bones were forgotten");
        check(!MinionLookPolicy.MayDestroyVfxAfterGibForget(false),
            "T-095 r2: a failed gib forget keeps the clones alive (destroying them leaves dead m_allBones entries)");
        check(MinionLookPolicy.MayDestroyVfxClone(true, true), "T-095 r3: forgotten and moved off the skeleton -> destroy");
        check(!MinionLookPolicy.MayDestroyVfxClone(true, false),
            "T-095 r3: a clone still on a live bone is parked, not destroyed (a same-frame GibSystem.Init would snapshot it)");
        check(!MinionLookPolicy.MayDestroyVfxClone(false, true) && !MinionLookPolicy.MayDestroyVfxClone(false, false),
            "T-095 r3: without a successful gib forget a clone is never destroyed");
        check(MinionLookPolicy.ParkedVfxNext(true, true, 1) == MinionLookPolicy.ParkedVfxAction.Destroy,
            "T-095 r4: a parked clone whose retry forget and detach succeed is destroyed");
        check(MinionLookPolicy.ParkedVfxNext(false, false, 1) == MinionLookPolicy.ParkedVfxAction.Retry &&
              MinionLookPolicy.ParkedVfxNext(true, false, MinionLookPolicy.MaxParkedVfxAttempts - 1) == MinionLookPolicy.ParkedVfxAction.Retry,
            "T-095 r4: a failed retry below the attempt cap is retried later, never destroyed");
        check(MinionLookPolicy.ParkedVfxNext(false, true, MinionLookPolicy.MaxParkedVfxAttempts) == MinionLookPolicy.ParkedVfxAction.GiveUp,
            "T-095 r4: after the attempt cap a clone stays parked and is no longer tracked (not destroyed)");
        int gapPrev = 0; bool growing = true;
        for (int a = 0; a <= 8; ++a) { int g = MinionLookPolicy.ParkedVfxRetryFrames(a); if (g < gapPrev || g <= 0) growing = false; gapPrev = g; }
        check(growing && MinionLookPolicy.ParkedVfxRetryFrames(0) == 30 && MinionLookPolicy.ParkedVfxRetryFrames(99) == 960,
            "T-095 r4: retry gaps grow from 30 frames and stop growing at 960 frames");
        check(MinionLookPolicy.MaxParkedVfx > 0 && MinionLookPolicy.MaxParkedVfx <= 1024, "T-095 r4: parked tracking has a hard cap");
        var removals = MinionLookPolicy.GibBoneRemovals(skeleton, owned);
        check(removals.Count == 3 && removals[0] == 5 && removals[1] == 3 && removals[2] == 2,
            "clone transforms are removed, highest index first so RemoveAt keeps later indices valid");
        var kept = new List<long>();
        var sorted = new HashSet<int>(removals);
        for (int i = 0; i < skeleton.Count; ++i)
            if (!sorted.Contains(i)) kept.Add(skeleton[i].Pointer.ToInt64());
        check(kept.Count == 3 && kept[0] == 100 && kept[1] == 200 && kept[2] == 300,
            "the character's own bones, including the bone the clone hung on, stay in the list");

        var stale = new List<(IntPtr Pointer, bool Alive)> { (P(100), true), (P(201), false), (P(300), true), (IntPtr.Zero, false) };
        var staleRemovals = MinionLookPolicy.GibBoneRemovals(stale, new HashSet<IntPtr>());
        check(staleRemovals.Count == 2 && staleRemovals[0] == 3 && staleRemovals[1] == 1,
            "Transforms already destroyed by an earlier cleanup are dropped even when not owned now");

        check(MinionLookPolicy.GibBoneRemovals(skeleton, new HashSet<IntPtr> { P(999) }).Count == 0,
            "an unrelated GibSystem without the clones is left untouched");
        check(MinionLookPolicy.GibBoneRemovals(skeleton, null).Count == 0, "no owned set and no dead entries removes nothing");
        check(MinionLookPolicy.GibBoneRemovals(null, owned).Count == 0, "missing bone list is ignored");
    }
}
