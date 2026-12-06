using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CrucibleUnlock;

// T-042: managed model of the native FloorTypeShuffler on the native raw layout (build 22928553 disassembly):
// Add 05C98970, TryGetValue 05C98B40, Reshuffle 05C97F80, ReadNextToAppendToPlaylist 05C983F0,
// TryRemoveChunk 05C98660, ResetReadIndexUponRunCompleted 05C97C90, Reset 05C98CB0 and the FinishGenerating
// playlist walk 05C91D60. The real FloorShufflerPolicy.Heal walker runs on the model heap before generation.
internal static unsafe class FloorShufflerModelTests
{
    private static int _checks;
    private static void Check(bool value, string label) { if (!value) throw new Exception("FAIL: " + label); ++_checks; }

    private const int Entrance = 1, Arena = 2, Reward = 4, Checkpoint = 5, Boss = 6;
    private const long EntranceFloor = 100, RewardA = 400, CheckpointA = 500, BossC = 600, ArenaBase = 200;
    private const int ArenaChunks = 10;

    private sealed class Entry { public bool Random; public int Type; public long Specific; }
    private sealed class Playlist { public string Name; public int Respite = -1; public List<Entry> Entries = new List<Entry>(); }
    private enum HealMode { None, EmptyAndRangeOnly, Full }

    private sealed class ImpossibleShuffle : Exception { public ImpossibleShuffle(string m) : base(m) { } }

    private sealed class Model : IDisposable
    {
        private const int HeapSize = 4 << 20;
        private readonly IntPtr _block;
        private readonly byte* _heap;
        private int _top = 64;
        private readonly int _shuffles;
        private readonly Dictionary<int, List<(long floor, long chunk)>> _aggregator = new Dictionary<int, List<(long, long)>>();
        private readonly Dictionary<long, int> _floorType = new Dictionary<long, int>();
        private uint _rng = 12345;
        public readonly List<FloorShufflerPolicy.HealRecord> Healed = new List<FloorShufflerPolicy.HealRecord>();
        public List<(long floor, long chunk)> Runtime = new List<(long, long)>();
        public int MaxEntries, SkippedHeals;

        public Model(bool arenaF1 = false)
        {
            _block = Marshal.AllocHGlobal(HeapSize);
            _heap = (byte*)_block;
            for (int i = 0; i < HeapSize; ++i) _heap[i] = 0;
            Floor(EntranceFloor, Entrance, 1);
            for (int i = 0; i < ArenaChunks; ++i) Floor(ArenaBase + i, Arena, 10 + i);
            if (arenaF1) Floor(ArenaF1Policy.ArenaF1FloorGuid, ArenaF1Policy.FloorTypeArena, 1000);
            Floor(RewardA, Reward, 40);       // exactly one Reward chunk, as the crash implies
            Floor(CheckpointA, Checkpoint, 50);
            Floor(BossC, Boss, 60);           // BossC chunk reused by every boss room
            _shuffles = NewList(FloorShufflerPolicy.EntrySize);   // allocated with the state component
        }
        public void Dispose() => Marshal.FreeHGlobal(_block);

        private void Floor(long floor, int type, long chunk)
        {
            _floorType[floor] = type;
            if (!_aggregator.TryGetValue(type, out var list)) _aggregator[type] = list = new List<(long, long)>();
            list.Add((floor, chunk));
        }
        public int TypeOf(long floor) => _floorType.TryGetValue(floor, out int t) ? t : 0;

        // ---- raw QList: header {Count@0, Capacity@4, Stride@8, Items@0xC}; element = heap + Items + Stride*i
        private int Alloc(int size) { int at = _top; _top += (size + 15) & ~15; if (_top > HeapSize) throw new OutOfMemoryException(); return at; }

        // A late joiner restored from this peer's snapshot: same heap bytes at another address, fresh process statics.
        public Model Clone()
        {
            var copy = new Model(TypeOf(ArenaF1Policy.ArenaF1FloorGuid) == Arena);
            Buffer.MemoryCopy(_heap, copy._heap, HeapSize, HeapSize);
            copy._top = _top; copy._rng = _rng; copy.Runtime = new List<(long, long)>(Runtime);
            return copy;
        }
        private int NewList(int stride) { int h = Alloc(16); I(h) = 0; I(h + 4) = 4; I(h + 8) = stride; I(h + 12) = Alloc(4 * stride); return h; }
        private ref int I(int offset) => ref *(int*)(_heap + offset);
        private ref long L(int offset) => ref *(long*)(_heap + offset);
        private int Count(int list) => I(list);
        private int At(int list, int i) { if ((uint)i >= (uint)I(list)) throw new IndexOutOfRangeException(); return I(list + 12) + I(list + 8) * i; }
        private int Append(int list)
        {
            if (I(list) == I(list + 4))
            {
                int stride = I(list + 8), items = Alloc(2 * I(list + 4) * stride);
                Buffer.MemoryCopy(_heap + I(list + 12), _heap + items, I(list) * stride, I(list) * stride);
                I(list + 12) = items; I(list + 4) *= 2;
            }
            return I(list + 12) + I(list + 8) * I(list)++;
        }
        private void RemoveAt(int list, int index)
        {
            int stride = I(list + 8), items = I(list + 12), n = I(list);
            Buffer.MemoryCopy(_heap + items + stride * (index + 1), _heap + items + stride * index, (n - index - 1) * stride, (n - index - 1) * stride);
            I(list)--;
        }

        // ---- shuffler. Entry (16) = {Key@0, List.FloorType@4, List.ReadIndex@8, List.ShuffledFloors@12}
        private int TryGetValue(int type)
        {
            for (int i = 0; i < Count(_shuffles); ++i) { int e = At(_shuffles, i); if (I(e) == type) return e + 4; }
            return -1;
        }
        private void Add(int type)
        {
            int floors = NewList(FloorShufflerPolicy.GeneratedEntrySize);
            int list = Alloc(12); I(list) = type; I(list + 4) = 0; I(list + 8) = floors;
            Reshuffle(list);
            int e = Append(_shuffles); I(e) = type; I(e + 4) = type; I(e + 8) = 0; I(e + 12) = floors;
        }
        private void Reshuffle(int list)
        {
            int floors = I(list + 8);
            I(floors) = 0;
            var options = _aggregator.TryGetValue(I(list), out var o) ? new List<(long floor, long chunk)>(o) : new List<(long, long)>();
            for (int i = options.Count - 1; i > 0; --i) { _rng = _rng * 1103515245 + 12345; int j = (int)(_rng % (uint)(i + 1)); (options[i], options[j]) = (options[j], options[i]); }
            foreach (var (floor, chunk) in options) { int g = Append(floors); L(g) = 0; L(g + 8) = floor; L(g + 16) = chunk; L(g + 24) = 0; }
        }
        private (long floor, long chunk) ReadNext(int list)
        {
            int floors = I(list + 8);
            if (I(list + 4) >= Count(floors)) throw new ImpossibleShuffle("Impossible shuffle, index out of range. " + I(list + 4) + ", " + Count(floors));
            int g = At(floors, I(list + 4)++);
            var item = (L(g + 8), L(g + 16));
            if (I(list + 4) >= Count(floors)) { Reshuffle(list); I(list + 4) = 0; }
            return item;
        }
        private void TryRemoveChunk(int list, long chunk)
        {
            int floors = I(list + 8);
            for (int i = Count(floors) - 1; i >= 0; --i) if (L(At(floors, i) + 16) == chunk) RemoveAt(floors, i);
        }
        private void ResetReadIndex(int list, int floorIndex)
        {
            if (floorIndex < 0 || floorIndex > Runtime.Count) return;            // native warns and returns
            for (int idx = floorIndex; idx >= 0; --idx)
            {
                if (idx >= Runtime.Count) throw new IndexOutOfRangeException("runtime playlist index");
                long floor = Runtime[idx].floor;
                if (TypeOf(floor) != I(list)) continue;
                int floors = I(list + 8);
                for (int ri = I(list + 4); ri >= 0; --ri)
                {
                    if (L(At(floors, ri) + 8) != floor) continue;          // At() bounds-checks like the native indexer
                    if (Count(floors) - 1 < 0) throw new ArgumentException("Clamp min > max");
                    I(list + 4) = Math.Clamp(ri + 1, 0, Count(floors) - 1);
                    return;
                }
            }
        }
        public void RunEnded(int floorIndex)   // UpdateShufflesAfterRun -> FloorTypeShuffler.Reset
        {
            for (int i = 0; i < Count(_shuffles); ++i) ResetReadIndex(At(_shuffles, i) + 4, floorIndex);
        }

        private void AddRandom(int type)
        {
            int list = TryGetValue(type);
            if (list < 0) { Add(type); list = TryGetValue(type); }
            Runtime.Add(ReadNext(list));
        }

        // injectError: this generation's heal sees an invalid table header (as if a read failed on this peer) and
        // must skip with no writes; nothing carries over to later generations (the plugin has no latch either).
        public void HealBefore(Playlist playlist, HealMode mode, bool injectError = false)
        {
            var specific = new List<int>();
            foreach (var e in playlist.Entries)
            {
                int t = FloorShufflerPolicy.SpecificType(e.Random, e.Type, TypeOf(e.Specific));
                if (t != 0 && !specific.Contains(t)) specific.Add(t);
            }
            int stride = I(_shuffles + 8);
            if (injectError) I(_shuffles + 8) = 12;
            bool ok = FloorShufflerPolicy.TryHeal(_heap, _shuffles, mode == HealMode.Full ? specific.ToArray() : null, Healed, out string error);
            I(_shuffles + 8) = stride;
            if (ok == injectError) throw new InvalidOperationException("unexpected heal outcome: " + (error ?? "ok"));
            if (!ok) ++SkippedHeals;
        }
        public void Generate(Playlist playlist, HealMode mode, bool injectError = false)
        {
            if (mode != HealMode.None) HealBefore(playlist, mode, injectError);
            Runtime = new List<(long, long)> { (EntranceFloor, 1) };
            foreach (var e in playlist.Entries)
            {
                if (Runtime.Count == playlist.Respite) AddRandom(Checkpoint);
                if (e.Random) { AddRandom(e.Type); continue; }
                long chunk = -1;
                if (!_aggregator.TryGetValue(TypeOf(e.Specific), out var options)) continue;
                foreach (var option in options) if (option.floor == e.Specific) { chunk = option.chunk; break; }
                if (chunk < 0) continue;
                int list = TryGetValue(TypeOf(e.Specific));      // resolved floor type, not entry.Type
                if (list >= 0) TryRemoveChunk(list, chunk);
                Runtime.Add((e.Specific, chunk));
            }
            MaxEntries = Math.Max(MaxEntries, EntryCount);
        }

        public int EntryCount => Count(_shuffles);
        public int ListCount(int type) { int l = TryGetValue(type); return l < 0 ? -1 : Count(I(l + 8)); }
        public int ReadIndex(int type) { int l = TryGetValue(type); return l < 0 ? -1 : I(l + 4); }
        public byte[] Snapshot() { var copy = new byte[_top]; Marshal.Copy(_block, copy, 0, _top); return copy; }
    }

    private static Playlist First()
    {
        var p = new Playlist { Name = "first", Respite = 5 };
        for (int i = 0; i < 8; ++i) p.Entries.Add(new Entry { Random = true, Type = Arena });
        p.Entries.Add(new Entry { Type = Boss, Specific = BossC });
        p.Entries.Add(new Entry { Type = Reward, Specific = RewardA });
        return p;
    }
    private static Playlist Second()
    {
        var p = new Playlist { Name = "second", Respite = 5 };
        p.Entries.Add(new Entry { Type = Reward, Specific = BossC });   // native data: unused FloorType 4 on a BossC floor
        for (int i = 0; i < 6; ++i) p.Entries.Add(new Entry { Specific = BossC });
        p.Entries.Add(new Entry { Random = true, Type = Reward });
        return p;
    }
    private static Playlist Third()
    {
        var p = new Playlist { Name = "third", Respite = 5 };
        for (int i = 0; i < 7; ++i) p.Entries.Add(new Entry { Type = Arena, Specific = ArenaBase + i });
        p.Entries.Add(new Entry { Random = true, Type = Reward });
        return p;
    }
    private static Playlist Fourth()
    {
        var p = new Playlist { Name = "fourth" };
        p.Entries.Add(new Entry { Type = Reward, Specific = BossC });
        p.Entries.Add(new Entry { Random = true, Type = Reward });
        return p;
    }
    private static Playlist Fifth() => new Playlist { Name = "BossHorde", Entries = {
        new Entry { Type = Checkpoint, Specific = BossC }, new Entry { Random = true, Type = Reward } } };
    private static Playlist ShippedFourth() => new Playlist { Name = "fourth (shipped)", Entries = {
        new Entry { Type = Checkpoint, Specific = CheckpointA }, new Entry { Random = true, Type = Reward } } };
    private static Playlist ShippedThird() => new Playlist { Name = "third (shipped)", Respite = 5, Entries = {
        new Entry { Type = 3, Specific = 1096750908143090161L }, // not in the runtime index
        new Entry { Type = Reward, Specific = CheckpointA } } };
    private static Playlist Default()
    {
        var p = new Playlist { Name = "default", Respite = 5 };
        p.Entries.Add(new Entry { Type = Reward, Specific = RewardA });
        return p;
    }

    private static string RunSequence(HealMode mode, params Playlist[] sequence) => RunSequence(mode, null, sequence);

    // Returns null on success or the first exception message. runEnds[i] >= 0 ends run i at that floor index.
    private static string RunSequence(HealMode mode, int[] runEnds, params Playlist[] sequence)
    {
        using var model = new Model();
        try
        {
            for (int i = 0; i < sequence.Length; ++i)
            {
                model.Generate(sequence[i], mode);
                if (runEnds != null && i < runEnds.Length && runEnds[i] >= 0) model.RunEnded(runEnds[i]);
            }
            return null;
        }
        catch (Exception e) when (e is ImpossibleShuffle || e is IndexOutOfRangeException || e is ArgumentException) { return e.GetType().Name + ": " + e.Message; }
    }

    public static void Run()
    {
        _checks = 0;
        Check(RunSequence(HealMode.None, Fifth(), First(), Fifth()) ==
            "ImpossibleShuffle: Impossible shuffle, index out of range. 0, 0", "BossHorde reads the emptied reward without healing");
        for (int freshSession = 0; freshSession < 2; ++freshSession)
        {
            using var m = new Model(arenaF1: true);
            Check(m.EntryCount == 0, "new session has no cached table");
            m.Generate(Fifth(), HealMode.Full);
            m.Generate(First(), HealMode.None);
            Check(m.ListCount(Reward) == 0, "specific RewardA deleted the only chunk");
            m.HealBefore(Fifth(), HealMode.Full);
            var once = m.Snapshot();
            m.HealBefore(Fifth(), HealMode.Full);
            Check(m.Healed.Count == 1 && m.Healed[0].Reason == FloorShufflerPolicy.HealReason.Empty &&
                once.AsSpan().SequenceEqual(m.Snapshot()), "BossHorde pre-generation heal is byte-idempotent");
            m.Generate(Fifth(), HealMode.Full);
            Check(m.Runtime.Count == 3 && m.Runtime[1].floor == BossC && m.Runtime[2].floor == RewardA &&
                m.ListCount(Reward) == 1 && m.ListCount(Checkpoint) == 1, "BossHorde rebuilt Reward; did not detach Checkpoint for BossC");
            bool drewF1 = false;
            for (int i = 0; i < ArenaChunks + 1; ++i)
            {
                m.Generate(First(), HealMode.Full);
                drewF1 |= m.Runtime.Exists(room => room.floor == ArenaF1Policy.ArenaF1FloorGuid);
            }
            Check(drewF1 && m.ListCount(Arena) == ArenaChunks + 1, "ArenaF1 drawn from the shared Arena list");
            m.Generate(Third(), HealMode.Full);
            Check(m.ListCount(Arena) == -1, "third's specific arenas detached the expanded Arena pool before removal");
            m.RunEnded(m.Runtime.Count - 1);
            m.Generate(First(), HealMode.Full);
            Check(m.ListCount(Arena) == ArenaChunks + 1, "random Arena rebuilt with F1 after reset");
        }
        // The crash: second -> first -> second (solo or online; players are not involved).
        string crash = RunSequence(HealMode.None, Second(), First(), Second());
        Check(crash == "ImpossibleShuffle: Impossible shuffle, index out of range. 0, 0", "vanilla second -> first -> second reproduces the crash: " + crash);
        Check(RunSequence(HealMode.None, Second(), Second(), Second()) == null, "vanilla second -> second is fine");
        Check(RunSequence(HealMode.None, First(), Second(), Second()) == null, "vanilla first -> second -> second is fine");
        Check(RunSequence(HealMode.Full, Second(), First(), Second()) == null, "full heal: second -> first -> second survives");
        Check(RunSequence(HealMode.EmptyAndRangeOnly, Second(), First(), Second()) == null, "empty-list orphan alone also prevents the throw");
        Check(RunSequence(HealMode.None, Third(), First(), Fourth()) != null, "vanilla third -> first -> fourth also crashes");
        Check(RunSequence(HealMode.Full, Third(), First(), Fourth()) == null, "full heal: third -> first -> fourth survives");
        Check(RunSequence(HealMode.None, Second(), Default(), Second()) != null, "vanilla default playlist (specific RewardA) also empties Reward");
        Check(RunSequence(HealMode.Full, Second(), Default(), Second()) == null, "full heal covers the default playlist");

        // Arena shrink: first -> third -> first.
        string arena = RunSequence(HealMode.None, First(), Third(), First());
        Check(arena != null && arena.StartsWith("ImpossibleShuffle: Impossible shuffle, index out of range. 8, 3"), "vanilla first -> third -> first throws on the shrunk Arena list: " + arena);
        Check(RunSequence(HealMode.Full, First(), Third(), First()) == null, "full heal: first -> third -> first survives");
        Check(RunSequence(HealMode.EmptyAndRangeOnly, First(), Third(), First()) == null, "out-of-range reset alone also prevents the throw");

        // Run-end reset (FinalizeCerimCryptRun -> UpdateShufflesAfterRun) on the shrunk Arena list.
        string runEnd = RunSequence(HealMode.None, new[] { -1, 7 }, First(), Third());
        Check(runEnd != null && runEnd.StartsWith("IndexOutOfRangeException"), "vanilla third run end throws on the shrunk Arena list: " + runEnd);
        Check(RunSequence(HealMode.Full, new[] { -1, 7 }, First(), Third()) == null, "full heal: lists never shrink, run end is safe");
        Check(RunSequence(HealMode.Full, new[] { 10, 8, 7, 2, 9 }, First(), Second(), Third(), Fourth(), First()) == null, "run ends after every trial are safe with heal");

        // What the full heal did in the crash sequence, and its bounded cost.
        using (var model = new Model())
        {
            model.Generate(Second(), HealMode.Full);
            Check(model.ListCount(Reward) == 1 && model.EntryCount == 2, "second trial creates Reward and Checkpoint lists");
            model.Generate(First(), HealMode.Full);
            Check(model.Healed.Count == 1 && model.Healed[0].Key == Reward && model.Healed[0].Reason == FloorShufflerPolicy.HealReason.SpecificEntry,
                "before the first trial the Reward list is orphaned for the specific RewardA (not after it empties)");
            Check(model.ListCount(Reward) == -1, "orphan is invisible to TryGetValue");
            Check(model.EntryCount == 2, "the orphaned entry is compacted out: Checkpoint + the new Arena list only");
            model.Generate(Second(), HealMode.Full);
            Check(model.ListCount(Reward) == 1 && model.ReadIndex(Reward) == 0 && model.EntryCount == 3,
                "second trial rebuilds a fresh Reward list in the freed slot");
            model.RunEnded(9);
            Check(true, "run end after compaction does not throw");
        }
        using (var model = new Model())
        {
            model.Generate(Second(), HealMode.Full);
            model.Generate(Second(), HealMode.Full);
            Check(model.Healed.Count == 0 && model.EntryCount == 2,
                "second -> second: specific BossC floors (entry FloorType 4) resolve to Boss and leave the Reward list alone");
        }

        // No latch (review finding): one failed heal skips only that generation. second -> first(heal fails) -> second:
        // the first trial empties the Reward list unhealed, and the next generation's heal still detaches it.
        using (var model = new Model())
        {
            model.Generate(Second(), HealMode.Full);
            model.Generate(First(), HealMode.Full, injectError: true);
            Check(model.SkippedHeals == 1 && model.ListCount(Reward) == 0, "a failed heal writes nothing and the first trial empties the Reward list");
            int before = model.Healed.Count;
            model.Generate(Second(), HealMode.Full);
            Check(model.Healed.Count == before + 1 && model.Healed[before].Reason == FloorShufflerPolicy.HealReason.Empty &&
                model.ListCount(Reward) == 1, "the next generation heals again: empty Reward list detached and rebuilt, no crash");
        }
        string latched = RunSequenceLatched(Second(), First(), Second());
        Check(latched == "ImpossibleShuffle: Impossible shuffle, index out of range. 0, 0",
            "a heal that latched off after that error would bring the crash back: " + latched);

        // Long alternations (review finding: entries grew by one per generation and hit the 256 cap after ~256-511
        // generations). With compaction the table never holds more than the three randomly read types.
        foreach (var cycle in new[]
        {
            new Func<Playlist>[] { First, Third },
            new Func<Playlist>[] { Second, First },
            new Func<Playlist>[] { Second, Default },
            new Func<Playlist>[] { Third, Default, First, Default },
            new Func<Playlist>[] { Fifth, First, Fifth, ShippedFourth, Second, ShippedThird, Third, Default, Fourth },
        })
        {
            string name = string.Join("/", Array.ConvertAll(cycle, c => c().Name));
            foreach (bool runEnds in new[] { false, true })
                using (var model = new Model())
                {
                    string failure = null;
                    try
                    {
                        for (int i = 0; i < 600; ++i)
                        {
                            model.Generate(cycle[i % cycle.Length](), HealMode.Full);
                            if (runEnds) model.RunEnded(model.Runtime.Count - 1);
                        }
                    }
                    catch (Exception e) when (e is ImpossibleShuffle || e is IndexOutOfRangeException || e is ArgumentException) { failure = e.Message; }
                    Check(failure == null && model.MaxEntries <= 3 && model.SkippedHeals == 0,
                        "600 generations of " + name + (runEnds ? " with run ends" : "") + ": no throw, never more than 3 entries (max=" +
                        model.MaxEntries + ", failure=" + (failure ?? "none") + ")");
                }
        }

        // Mixed session with a late joiner: the host's heal fails once (process-local), then a peer joins from the
        // host's snapshot at another heap address with fresh statics. Both continue identically.
        var session = new List<Playlist>();
        var kinds = new Func<Playlist>[] { First, Second, Third, Fourth, Default, Fifth, ShippedThird, ShippedFourth };
        uint seed = 7;
        for (int i = 0; i < 300; ++i) { seed = seed * 1664525 + 1013904223; session.Add(kinds[(int)(seed >> 16) % kinds.Length]()); }
        using (var host = new Model())
        {
            host.Generate(Second(), HealMode.Full); host.RunEnded(host.Runtime.Count - 1);
            // The unhealed first trial ends early (floor 2), before its Reward floor; a run end that reached the emptied
            // Reward list would throw like vanilla, which is the cost of one skipped generation.
            host.Generate(First(), HealMode.Full, injectError: true); host.RunEnded(2);
            using (var joiner = host.Clone())
            {
                foreach (var p in session)
                {
                    host.Generate(p, HealMode.Full); host.RunEnded(host.Runtime.Count - 1);
                    joiner.Generate(p, HealMode.Full); joiner.RunEnded(joiner.Runtime.Count - 1);
                }
                Check(host.MaxEntries <= 3 && joiner.MaxEntries <= 3, "300-generation mixed session stays at no more than 3 entries");
                Check(host.Snapshot().AsSpan().SequenceEqual(joiner.Snapshot()),
                    "host (with an earlier failed heal) and a late joiner at another address end with identical heap bytes");
            }
        }

        Console.WriteLine("PASS: " + _checks + " native shuffler model checks (second->first->second, first->third->first, run-end reset, " +
            "BossHorde, ArenaF1, fresh sessions, idempotence, no-latch recovery, 600-generation alternations, late joiner); no game assemblies loaded.");
    }

    // What the previous build did after any heal error: stop healing for the rest of the process.
    private static string RunSequenceLatched(params Playlist[] sequence)
    {
        using var model = new Model();
        try
        {
            model.Generate(sequence[0], HealMode.Full);
            model.Generate(sequence[1], HealMode.Full, injectError: true);
            for (int i = 2; i < sequence.Length; ++i) model.Generate(sequence[i], HealMode.None);
            return null;
        }
        catch (Exception e) when (e is ImpossibleShuffle || e is IndexOutOfRangeException || e is ArgumentException) { return e.GetType().Name + ": " + e.Message; }
    }
}
