using System;
using System.Linq;
using System.Collections.Generic;
using Nrfw;

internal static class ResolverRegression
{
    internal static void Run(Action<bool,string> check)
    {
        check(ViewOwnership.LoadDecision(true,true,false,false) == WrapperLoad.Wait &&
            ViewOwnership.LoadDecision(false,true,false,false) == WrapperLoad.ReplaceNull &&
            ViewOwnership.LoadDecision(false,true,true,false) == WrapperLoad.Foreign &&
            ViewOwnership.LoadDecision(false,false,false,false) == WrapperLoad.Insert, "in-flight wins, null completion recoverable, foreign value protected");
        check(ViewOwnership.RetryDelay(1) > 0 && ViewOwnership.RetryDelay(20) == 30000, "bounded release backoff");
        var old = new Dictionary<int,int>();
        var next = new Dictionary<int,int>();
        var a = new ViewOwnership();
        a.Keys.Add(((IntPtr)1, 7));
        check(a.Conflicts((IntPtr)1,7) && !a.Conflicts((IntPtr)2,7) && !a.Conflicts((IntPtr)1,8), "pending release blocks only the original resolver/key pair");
        var b = new ViewOwnership();
        bool fail = true;
        void Add(ViewOwnership ledger, Dictionary<int,int> table, int key, int value) =>
            ledger.Insert(() => table.Add(key,value), () => table.TryGetValue(key,out int n) && n == value,
                () => { if (key == 2 && fail) return; table.Remove(key); });
        Add(a,old,1,10); Add(a,old,2,20); Add(b,old,3,30);
        try { Add(b,old,1,10); } catch (ArgumentException) { }
        check(b.Count == 1, "same-pointer collision gives no ownership");
        Add(b,next,1,99);
        check(!a.Release(_ => {}) && a.Count == 1 && !old.ContainsKey(1) && old[3] == 30, "failed removal retained; other entries processed");
        fail = false;
        check(a.Release(_ => {}) && !old.ContainsKey(2) && next[1] == 99, "retry original resolver only");
        Add(a,old,1,11);
        old[1] = 12;
        check(a.Release(_ => {}) && old[1] == 12 && b.Release(_ => {}) && next.Count == 0, "second registration; foreign replacement preserved");
        var jobs = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var shared = new Dictionary<int,int>();
        System.Threading.Tasks.Parallel.Invoke(() => jobs.Enqueue(() => Add(a,shared,1,1)), () => jobs.Enqueue(() => Add(b,shared,2,2)));
        while (jobs.TryDequeue(out var job)) job();
        check(a.Release(_ => {}) && shared.Count == 1 && shared[2] == 2, "simultaneous producers, serialized main-thread writes and independent retirement");
        check(b.Release(_ => {}) && shared.Count == 0, "second plugin cleanly unloads");
        bool throwOnce = true, present = false;
        a.Insert(() => present = true, () => { if (throwOnce) { throwOnce = false; throw new InvalidOperationException(); } return present; }, () => present = false);
        check(!a.Release(_ => {}) && present && a.Release(_ => {}) && !present, "throwing readback retains original collection for retry");
        check(ViewOwnership.CanUndoTail(3,4,3,false) && ViewOwnership.CanUndoTail(3,4,4,true) &&
              !ViewOwnership.CanUndoTail(3,4,4,false) && !ViewOwnership.CanUndoTail(3,4,5,true), "storage rollback: partial lookup, owned tail, foreign tail, shifted tail");
        check(SelectionSlotPolicy.SameMap((IntPtr)1,(IntPtr)1) && !SelectionSlotPolicy.SameMap((IntPtr)1,(IntPtr)2) &&
              !SelectionSlotPolicy.SameMap(IntPtr.Zero,IntPtr.Zero), "missing/replaced map cannot reuse snapshot");
        check(SelectionSlotPolicy.AbiHolds(true,24,16) && !SelectionSlotPolicy.AbiHolds(true,24,8) && !SelectionSlotPolicy.AbiHolds(false,24,16), "boxed selection ABI");
        check(SelectionSlotPolicy.IsPlausible(true,4,4,4) && !SelectionSlotPolicy.IsPlausible(true,5,-1,4) && !SelectionSlotPolicy.IsPlausible(true,int.MinValue,-1,256), "selection length boundaries");
        var plan = SelectionSlotPolicy.RestorePlan(new[] {new SelectionSlotPolicy.SlotState(1,true,true)}, new[]{0,1,1,-1});
        check(plan.SequenceEqual(new[]{(0,SelectionSlotPolicy.RestoreOp.Remove),(1,SelectionSlotPolicy.RestoreOp.Set)}), "rollback touched valid keys only");
    }
}
