using System;
using System.Collections.Generic;

namespace BountiesWillem;

internal sealed record SessionBinding(long Epoch, ulong Hero)
{
    internal bool Accepts(SessionBinding other) => Epoch > 0 && Hero != 0 && this == other;
}

// Each callback owns its failure streak. The lifetime budget also bounds intermittent failures.
internal sealed class FaultGate
{
    private int streak, suppressed;
    private bool reported;
    private long nextReport;
    internal bool Disabled => streak >= 5;
    internal void Success() => streak = 0;
    internal void Fail(string site, Exception ex, Action<string> log)
    {
        if (Disabled) return;
        ++streak;
        long now = Environment.TickCount64;
        if (!reported) { reported = true; nextReport = now + 30000; log(site + " ERROR " + ex); }
        else if (++suppressed > 0 && now >= nextReport) { log(site + " suppressed=" + suppressed); suppressed = 0; nextReport = now + 30000; }
        if (Disabled) log("DISABLED " + site + " consecutive=" + streak + " suppressed=" + suppressed);
    }
    internal void Reset() { streak = suppressed = 0; reported = false; }
}

// Entries survive failed destroy/readback. Consume strictly in reverse creation order.
internal sealed class OwnedEntities
{
    private readonly List<ulong> entries = new();
    internal int Count => entries.Count;
    internal bool Contains(ulong raw) => entries.Contains(raw);
    internal void Add(ulong raw) { if (raw != 0 && !Contains(raw)) entries.Add(raw); }
    internal void NewWorld() => entries.Clear();
    internal void Cleanup(Func<ulong, bool> remove, Action<Exception> failed)
    {
        for (int i = entries.Count - 1; i >= 0; --i)
        {
            try { if (remove(entries[i])) entries.RemoveAt(i); }
            catch (Exception ex) { failed(new InvalidOperationException("cleanup entity=" + entries[i], ex)); }
        }
    }
}
