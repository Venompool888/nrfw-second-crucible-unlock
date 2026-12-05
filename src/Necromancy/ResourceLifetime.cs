using System;
using System.Collections.Generic;
using System.Linq;

namespace Necromancy;

internal static class ResourceLifetime
{
    internal const int SpawnLimit = 64; // existing one-frame diagnostic batch
    internal const int NavSamples = 4; // per hook: the four distinct agents in the original nav incident
    internal const int FailureSamples = 3;
    internal const long SweepInterval = 5L << 16; // same simulation cadence as roster sampling

    internal static bool Sample<T>(HashSet<T> samples, T key) => samples.Count < NavSamples && samples.Add(key);
    internal static void Sweep(IEnumerable<ulong> keys, Func<ulong, bool> gone, Action<ulong> retire)
    {
        foreach (ulong raw in keys.Where(gone).ToArray()) retire(raw);
    }
}

internal sealed class SpawnBatch<TKey,T>
{
    private readonly Dictionary<TKey,T> pending = new();
    private bool blocked, reported;
    internal int Count => pending.Count;
    internal bool Add(TKey key, T value, bool needed)
    {
        if (blocked || !needed || Count >= ResourceLifetime.SpawnLimit) return false;
        pending[key] = value;
        if (Count != ResourceLifetime.SpawnLimit || reported) return false;
        return reported = true;
    }
    internal bool Allow(bool allowed)
    {
        blocked = !allowed;
        if (blocked) pending.Clear();
        return allowed;
    }
    internal KeyValuePair<TKey,T>[] Drain()
    { var batch = pending.ToArray(); pending.Clear(); return batch; }
}

internal sealed class ReadFailureBudget
{
    internal int Attempts { get; private set; }
    internal int DelayMs => Math.Min(60000, 5000 << Math.Min(4, Attempts));
    internal bool Failed()
    {
        if (Attempts < int.MaxValue) ++Attempts;
        return Attempts <= ResourceLifetime.FailureSamples;
    }
    internal int Recover() { int n = Attempts; Attempts = 0; return n; }
}

// Only retired sources enter the FIFO. Live minions never compete for late-hit slots.
internal sealed class RaisedOwnerCache
{
    private readonly Dictionary<(IntPtr Context, ulong Entity), ulong> live = new(), recent = new();
    private readonly Queue<(IntPtr Context, ulong Entity)> order = new();
    internal const int RetiredLimit = ResourceLifetime.SpawnLimit * 2; // retain two full spawn batches after retirement
    private bool reported;
    internal void Remember((IntPtr, ulong) key, ulong owner) { lock (live) live.TryAdd(key, owner); }
    internal bool Lookup((IntPtr, ulong) key, out ulong owner)
    { lock (live) return live.TryGetValue(key, out owner) || recent.TryGetValue(key, out owner); }
    internal bool Retire(Func<ulong, bool> gone)
    {
        bool report = false;
        (IntPtr Context, ulong Entity)[] keys;
        lock (live) keys = live.Keys.ToArray();
        foreach (var key in keys)
        {
            if (!gone(key.Entity)) continue;
            lock (live)
            {
                if (!live.Remove(key, out ulong owner) || !recent.TryAdd(key, owner)) continue;
                order.Enqueue(key);
                if (order.Count > RetiredLimit) recent.Remove(order.Dequeue());
                if (order.Count == RetiredLimit && !reported) reported = report = true;
            }
        }
        return report;
    }
    internal void Clear() { lock (live) { live.Clear(); recent.Clear(); order.Clear(); reported = false; } }
}

internal sealed class LookCopies<T> where T : class
{
    private readonly Dictionary<int, (T Original, T Copy)> owned = new();
    internal void Observe(int originalId, T original, int id, T instance)
    {
        if (originalId != 0 && id != 0 && id != originalId)
            owned.TryAdd(id, (owned.TryGetValue(originalId, out var prior) ? prior.Original : original, instance));
    }
    internal bool Original(int id, out T original)
    {
        bool found = owned.TryGetValue(id, out var row); original = row.Original; return found;
    }
    internal int ReleaseDetached(HashSet<int> attached, Action<T> destroy)
    {
        int released = 0;
        foreach (var row in owned.Where(p => !attached.Contains(p.Key)).ToArray())
        { destroy(row.Value.Copy); owned.Remove(row.Key); ++released; }
        return released;
    }
}
