using System.Collections;
using System.Reflection;
using Il2CppQuantum;
using Nrfw;
using Row = Il2CppQuantum.VendorTableData.VendorTableItem;

internal static class GrowthChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Stock(check);
        Resolver(check);
        FileLog(check);
    }

    private static void Stock(Action<bool,string> check)
    {
        var table = new VendorTableData { Address = (IntPtr)10 };
        var foreign = new Row { Address = (IntPtr)1 };
        var owned = new Row { Address = (IntPtr)2 };
        FrameWriteGate.PublishStock(table, new(new[] { foreign, owned }), 1);
        table.FailBefore = true;
        for (int i = 0; i < 3600; i++)
        {
            try { FrameWriteGate.PublishStock(table, new(new[] { foreign, new Row { Address = (IntPtr)(100 + i) } }), 1); }
            catch (IOException) { }
        }
        var receipts = (IList)typeof(FrameWriteGate).GetField("Stock", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        int Count() => receipts.Count;
        check(Count() == 1, "3600 rejected replacements must retain one receipt, not 3601");
        var receipt = receipts[0];
        var retained = (ICollection)receipt.GetType().GetField("Rows", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(receipt);
        check(retained.Count == 2, "receipt keeps the live row and last uncertain write, not 3600 failed candidates");
        table.FailBefore = false;
        var committed = new Row { Address = (IntPtr)9000 };
        table.LoseReadAfterWrite = true;
        try { FrameWriteGate.PublishStock(table, new(new[]{foreign,committed}), 1); } catch (IOException) { }
        for (int i = 0; i < 100; ++i)
        {
            try { FrameWriteGate.PublishStock(table, new(new[]{foreign,owned}), 1); } catch (IOException) { }
        }
        check(Count() == 1 && table.Raw.Data[1] == committed, "unreadable post-commit state blocks speculative replacement");
        table.LoseReadAfterWrite = table.FailRead = false;
        table.IgnoreWrite = true;
        bool rejected = false;
        try { FrameWriteGate.PublishStock(table, new(new[]{foreign,owned}), 1); } catch (InvalidOperationException) { rejected = true; }
        check(rejected && table.Raw.Data[1] == committed, "mismatched readback is not a committed replacement");
        FrameWriteGate.RetireStock(_ => {});
        check(Count() == 1, "silent retire write failure cannot discard ownership");
        table.IgnoreWrite = false;
        table.FailAfter = true;
        try { FrameWriteGate.PublishStock(table, new(new[] { foreign, committed, new Row { Address = (IntPtr)3 } }), 2); }
        catch (IOException) { }
        table.FailAfter = false;
        FrameWriteGate.RetireStock(_ => {});
        check(table.Raw.Data.SequenceEqual(new[]{foreign}), "post-commit throw and carried owned prefix retire by identity");

        var tables = Enumerable.Range(1, 128).Select(i => new VendorTableData { Address = (IntPtr)i }).ToArray();
        var messages = new List<string>();
        void Publish(VendorTableData t) => FrameWriteGate.PublishStock(t, new(new[] { foreign, owned }), 1, messages.Add);
        foreach (var t in tables.Take(64)) Publish(t);
        tables[0].FailRead = true;
        try { Publish(tables[64]); } catch (IOException) { }
        check(Count() == 64 && tables[64].Raw == null, "unreadable oldest blocks untracked write");
        tables[0].FailRead = false;
        foreach (var t in tables.Skip(64)) Publish(t);
        check(Count() == 64 && tables.Take(64).All(t => t.Raw.Data.SequenceEqual(new[]{foreign})), "evict oldest only after retiring its owned rows");
        check(messages.Count == 1 && messages[0].Contains("capacity=64"), "capacity warnings are throttled");
        FrameWriteGate.RetireStock(messages.Add);
        check(Count() == 0 && tables.All(t => t.Raw.Data.SequenceEqual(new[]{foreign})), "capacity never orphans an owned row");
    }

    private static void Resolver(Action<bool,string> check)
    {
        int destroyed = 0, errors = 0;
        long now = 0;
        var messages = new List<string>();
        var queue = new ResolverViews(_ => errors++, messages.Add, () => now);
        var ctx = new Il2Cpp.RuntimeAssetResolutionContext { Address = (IntPtr)17 };
        AssetGuid key = new(21);
        var unreadable = new ViewOwnership();
        unreadable.Keys.Add((ctx.Address, key.Value));
        unreadable.Insert(() => {}, () => throw new IOException(), () => throw new Exception("unsafe remove"));
        for (int i = 0; i < 128; ++i) queue.Retire(unreadable, () => destroyed++, "old-" + i);
        check(messages.Count == 64 && messages.Last().Contains("name=old-63 attempts=0 reason=capacity"), "retired generations cannot exceed 64");
        check(!queue.CanInsert(ctx, key), "retirement conflict blocks new insertion during grace period");
        queue.Finish();
        queue.Finish();
        var routine = MelonLoader.MelonCoroutines.Started.Single();
        check(routine.MoveNext() && errors == 64, "one bounded pass and one scheduled coroutine");
        now = 60000;
        check(!routine.MoveNext() && queue.Drain() && errors == 64 && destroyed == 0, "expired generations terminate retry without touching obsolete rows");
        check(messages.Count == 128 && messages.Last().Contains("attempts=1 reason=expired"), "each expiry logged once");
        check(queue.CanInsert(ctx, key), "expired old generation no longer blocks an empty resolver");
        ctx.m_loadedWrappers[key] = new() { Address = (IntPtr)18 };
        bool rejected = false;
        try { queue.CanInsert(ctx, key); } catch (InvalidOperationException) { rejected = true; }
        check(rejected, "abandon does not authorize replacement of a surviving foreign wrapper");
        MelonLoader.MelonCoroutines.Started.Remove(routine);
        queue.Retire(new(), () => { destroyed++; throw new IOException(); }, "broken-destroy");
        queue.Retire(new(), () => destroyed++, "healthy");
        for (int i = 0; i < 8; i++) { queue.Drain(); now += 6500; }
        check(destroyed == 9 && queue.Drain() && messages.Last().Contains("name=broken-destroy attempts=8 reason=attempts pending=0"), "permanent destroy fault gives up; healthy peer completes once");
    }

    private static void FileLog(Action<bool,string> check)
    {
        var echo = new List<string>();
        var output = new System.Text.StringBuilder();
        var times = new List<long>();
        long now = 0;
        bool locked = true;
        var queue = new PendingFileLog(echo: echo.Add, open: _ =>
        {
            times.Add(now);
            return locked ? throw new IOException("locked") : new StringWriter(output);
        });
        for (int i = 0; i < 10000; ++i) { queue.Enqueue(i.ToString()); queue.Flush("log", now); ++now; }
        check(times.SequenceEqual(new long[]{0,250,750,1750,3750,7750}), "10,000 failed-file frames do not open 10,000 times");
        check(echo.Count == 10000, "file backoff never blocks live console diagnostics");
        locked = false;
        now = 15750;
        queue.Flush("log", now);
        queue.Flush("log", now);
        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        check(lines.Length == 513 && lines[0] == "log queue: 丢弃了 9488 行 capacity=512" &&
            lines.Skip(1).SequenceEqual(Enumerable.Range(9488,512).Select(i => i.ToString())), "one drop summary then newest 512 lines, FIFO");
        int opens = times.Count;
        check(opens == 7, "idle flush must not reopen a drained file");
        locked = true;
        queue.Enqueue("again");
        queue.Flush("log", now);
        now += 249;
        queue.Flush("log", now);
        check(times.Count == opens + 1, "first retry is not immediate");
        queue.Flush("log", ++now);
        check(times.Count == opens + 2, "success resets exponential delay");
        for (int i = 0; i < 10; ++i) { now += 30000; queue.Flush("log", now); }
        long last = now;
        locked = false;
        queue.Flush("log", ++now);
        check(times.Last() == last, "permanent failure cannot retry every frame");
        now = last + 30000;
        queue.Flush("log", now);
        check(times.Last() == now && output.ToString().EndsWith("丢弃了 0 行 capacity=512" + Environment.NewLine + "again" + Environment.NewLine), "30-second ceiling allows recovery without overflow");

        output.Clear();
        var concurrent = new PendingFileLog(open: _ => new StringWriter(output));
        Parallel.For(0, 10000, i => concurrent.Enqueue(i.ToString()));
        concurrent.Flush("log", 0);
        var burst = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        check(burst.Length == 513 && burst[0].Contains("丢弃了 9488 行") && burst.Skip(1).Distinct().Count() == 512, "concurrent producers cannot race past the cap or lose the drop count");
    }
}
