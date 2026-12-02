using System;
using System.Collections.Generic;
using CrucibleUnlock;
using static CrucibleUnlock.FloorShufflerPolicy;

// T-042: pure heal classification plus the raw-layout walker on a synthetic frame heap laid out like native.
internal static unsafe class FloorShufflerPolicyTests
{
    private static int _checks;
    private static void Check(bool value, string label) { if (!value) throw new Exception("FAIL: " + label); ++_checks; }

    private static void Expect(int key, int count, int readIndex, bool specific, HealAction action, HealReason reason, string label)
    {
        var d = Classify(key, count, readIndex, specific);
        Check(d.Action == action && d.Reason == reason, label + " -> " + d.Action + "/" + d.Reason);
    }

    public static void Run()
    {
        _checks = 0;
        Expect(4, 0, 0, false, HealAction.Orphan, HealReason.Empty, "empty Reward list (the crash state) is orphaned");
        Expect(2, 5, 8, false, HealAction.ResetIndex, HealReason.OutOfRange, "shrunk Arena list index past end resets");
        Expect(2, 5, 5, false, HealAction.ResetIndex, HealReason.OutOfRange, "index equal to count resets");
        Expect(2, 5, -1, false, HealAction.ResetIndex, HealReason.OutOfRange, "negative index resets");
        Expect(2, 5, 3, false, HealAction.Keep, HealReason.None, "valid list kept");
        Expect(2, 5, 0, false, HealAction.Keep, HealReason.None, "fresh list kept");
        Expect(0, 0, 0, false, HealAction.Keep, HealReason.None, "orphaned entry ignored");
        Expect(0, 3, 9, true, HealAction.Keep, HealReason.None, "orphaned entry ignored even when its old type is specific");
        Expect(2, 5, 3, true, HealAction.Orphan, HealReason.SpecificEntry, "list a specific entry would shrink is orphaned");
        Expect(4, 0, 0, true, HealAction.Orphan, HealReason.Empty, "empty reason wins over specific");
        Expect(6, 1, 7, true, HealAction.Orphan, HealReason.SpecificEntry, "specific wins over out-of-range");

        Check(SpecificType(true, 4, 6) == 0, "random entry has no specific type");
        Check(SpecificType(false, 4, 6) == 6, "resolved SpecificFloor type beats the unused entry FloorType (second playlist BossC)");
        Check(SpecificType(false, 4, 0) == 4, "unresolved floor falls back to entry FloorType");
        Check(Contains(new[] { 6, 4 }, 4) && !Contains(new[] { 6 }, 4) && !Contains(null, 4) && !Contains(new[] { 0 }, 0), "type membership");
        Check(MixedType(new[] { 2, 5 }, new[] { 6, 4 }) == 0, "first statue playlist does not mix");
        Check(MixedType(new[] { 4, 5 }, new[] { 2 }) == 0, "third trial playlist does not mix");
        Check(MixedType(new[] { 2 }, new[] { 2 }) == 2, "mixed random+specific type reported");
        Check(Format(new HealRecord { Index = 3, Key = 4, Count = 0, ReadIndex = 0, Action = HealAction.Orphan, Reason = HealReason.Empty })
            == "[floor-shuffler] HEALED type=4 count=0 readIndex=0 action=orphan reason=empty entry=3", "log format orphan");
        Check(Format(new HealRecord { Index = 0, Key = 2, Count = 3, ReadIndex = 8, Action = HealAction.ResetIndex, Reason = HealReason.OutOfRange })
            == "[floor-shuffler] HEALED type=2 count=3 readIndex=8 action=reset-index reason=out-of-range entry=0", "log format reset");
        Check(ReasonName(HealReason.SpecificEntry) == "specific-entry", "specific reason name");

        RawWalker();
        Console.WriteLine("PASS: " + _checks + " floor shuffler heal classification and raw-layout walker checks; no game assemblies loaded.");
    }

    // Synthetic heap: shuffles header @64 {Count, cap, Stride=16, Items=128}; entries @128;
    // floor list headers @1024 + 64*n {Count, cap, Stride=32, Items}.
    private static unsafe byte* _h;
    private static unsafe void W(int offset, int value) => *(int*)(_h + offset) = value;
    private static unsafe int R(int offset) => *(int*)(_h + offset);
    private static int FloorList(int n, int count, int stride = 32)
    { int at = FloorListAt(n); W(at, count); W(at + 4, count); W(at + 8, stride); W(at + 12, 4096 + 512 * n); return at; }
    private static void Entry(int i, int key, int type, int readIndex, int floors)
    { int at = 128 + 16 * i; W(at, key); W(at + 4, type); W(at + 8, readIndex); W(at + 12, floors); }
    private static void Header(int count, int stride = 16) { W(64, count); W(68, count); W(72, stride); W(76, 128); }
    private static unsafe int HealAt(int offset, int[] specific, List<HealRecord> records) => Heal(_h, offset, specific, records);

    private static unsafe void RawWalker()
    {
        IntPtr block = System.Runtime.InteropServices.Marshal.AllocHGlobal(8192);
        try
        {
            _h = (byte*)block;
            for (int i = 0; i < 8192; ++i) _h[i] = 0;
            Header(5);
            Entry(0, 4, 4, 0, FloorList(0, 0));      // empty Reward list
            Entry(1, 2, 2, 8, FloorList(1, 3));      // shrunk Arena list
            Entry(2, 5, 5, 0, FloorList(2, 1));      // healthy Checkpoint list
            Entry(3, 6, 6, 0, FloorList(3, 1));      // Boss list a specific entry would shrink
            Entry(4, 0, 0, 3, FloorList(4, 2));      // key 0 entry (never written by the heal) is left alone
            var records = new List<HealRecord>();
            int healed = HealAt(64, new[] { 6 }, records);
            Check(healed == 3 && records.Count == 3, "three entries healed");
            // Orphans are compacted out; survivors keep their order; the header Count drops, capacity/stride/items stay.
            Check(R(64) == 3 && R(68) == 5 && R(72) == 16 && R(76) == 128, "table compacted to three entries, header otherwise unchanged");
            Check(R(128) == 2 && R(132) == 2 && R(136) == 0 && R(140) == FloorListAt(1), "shrunk Arena list moved to slot 0 with its index reset");
            Check(R(144) == 5 && R(148) == 5 && R(152) == 0 && R(156) == FloorListAt(2), "healthy Checkpoint list moved to slot 1 untouched");
            Check(R(160) == 0 && R(168) == 3 && R(172) == FloorListAt(4), "key 0 entry moved to slot 2 untouched");
            Check(R(176) == 0 && R(180) == 0 && R(184) == 0 && R(188) == 0 && R(192) == 0 && R(204) == 0, "vacated slots zeroed");
            Check(R(FloorListAt(0)) == 0 && R(FloorListAt(3)) == 1 && R(FloorListAt(3) + 12) == 4096 + 512 * 3,
                "detached lists themselves are left untouched in the heap");
            Check(records[0].Reason == HealReason.Empty && records[0].Index == 0 && records[1].Reason == HealReason.OutOfRange &&
                records[2].Reason == HealReason.SpecificEntry && records[2].Index == 3 && records[1].ReadIndex == 8 && records[1].Count == 3,
                "records carry pre-heal values and original entry indices");
            Check(HealAt(64, new[] { 6 }, null) == 0 && R(64) == 3, "heal is idempotent");
            Check(HealAt(64, new[] { 2, 5 }, null) == 2 && R(64) == 1 && R(128) == 0 && R(140) == FloorListAt(4),
                "several specific types are detached in one pass");

            Check(HealAt(0, new[] { 4 }, null) == 0, "unallocated shuffler list is a no-op");
            Header(0);
            Check(HealAt(64, new[] { 4 }, null) == 0, "empty shuffler list is a no-op");

            // A bad header aborts before any write, even if an earlier entry qualified.
            Header(2);
            Entry(0, 4, 4, 0, FloorList(0, 0));
            Entry(1, 2, 2, 0, FloorList(1, 3, stride: 24));
            Check(Throws(() => HealAt(64, null, null)) && R(128) == 4 && R(64) == 2, "bad floor list stride throws with no partial write");
            Check(!TryHeal(_h, 64, null, null, out string layout) && layout != null && layout.Contains("stride=24") && R(128) == 4 && R(64) == 2,
                "TryHeal reports the layout error for this generation without writing");
            Header(2, stride: 12);
            Check(Throws(() => HealAt(64, null, null)) && R(128) == 4, "bad entry stride throws");
            Header(MaxEntries + 1);
            Check(Throws(() => HealAt(64, null, null)), "absurd entry count throws");
            Header(1);
            Entry(0, 4, 4, 0, -8);
            Check(Throws(() => HealAt(64, null, null)), "negative floor list offset throws");
            Entry(0, 4, 4, 0, 0);
            var once = new List<HealRecord>();
            Check(TryHeal(_h, 64, null, once, out string none) && none == null && once.Count == 1 && R(64) == 0 && R(128) == 0,
                "after a failed generation the next valid one heals (null floor list counts as empty and is detached)");
            Check(Throws(() => Heal(null, 64, null, null)) && Throws(() => HealAt(-4, null, null)), "null heap and negative offset rejected");
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(block); _h = null; }
        Relocation();
    }

    // The walker stores offsets only, never absolute addresses: the same heap bytes healed at two different base
    // addresses (two processes, or a late joiner restored from a snapshot) give the same bytes.
    private static unsafe void Relocation()
    {
        const int size = 8192;
        IntPtr a = System.Runtime.InteropServices.Marshal.AllocHGlobal(size), b = System.Runtime.InteropServices.Marshal.AllocHGlobal(size + 64);
        try
        {
            _h = (byte*)a;
            for (int i = 0; i < size; ++i) _h[i] = 0;
            Header(4);
            Entry(0, 4, 4, 0, FloorList(0, 0));
            Entry(1, 2, 2, 9, FloorList(1, 3));
            Entry(2, 5, 5, 0, FloorList(2, 1));
            Entry(3, 6, 6, 0, FloorList(3, 2));
            byte* other = (byte*)b + 40;   // different, unaligned-to-a base address
            Buffer.MemoryCopy(_h, other, size, size);
            Check(Heal(_h, 64, new[] { 6 }, null) == 3 && Heal(other, 64, new[] { 6 }, null) == 3, "both copies heal");
            Check(new ReadOnlySpan<byte>(_h, size).SequenceEqual(new ReadOnlySpan<byte>(other, size)),
                "heal result is independent of the heap base address");
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(a); System.Runtime.InteropServices.Marshal.FreeHGlobal(b); _h = null;
        }
    }

    private static int FloorListAt(int n) => 1024 + 64 * n;

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (InvalidOperationException) { return true; }
    }
}
