using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using CrucibleUnlock;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

internal static class Program
{
    static int _checks, _failures;
    static readonly Type Repair = typeof(BossOrderRepair);
    static readonly long[] N = BossOrderPolicy.NuggetGuids;

    static int Main()
    {
        Test("native order installs no hook and leaves playlist untouched", () =>
        {
            BossOrderRepair.Configure(new[] { 0, 1, 2, 3, 4, 5, 6 });
            BossOrderRepair.Install();
            Check(TrialRepairLog.Patches.Count == 0, "no patch");
            Check(TrialRepairLog.Lines.Any(l => l.Contains("native order")), "native log");
            var (f, p) = World();
            Init(f);
            Check(Nuggets(p).SequenceEqual(N) && p.Entries.All(e => e.NuggetWrites == 0), "untouched");
        });
        Test("null order is treated as native", () =>
        {
            BossOrderRepair.Configure(null);
            BossOrderRepair.Install();
            Check(TrialRepairLog.Patches.Count == 0, "no patch");
        });
        Test("reverse order rewrites only slot nuggets after InitializeContentSystem.OnInit", () =>
        {
            BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
            BossOrderRepair.Install();
            Check(TrialRepairLog.Patches.SequenceEqual(new[] { "InitializeContentSystem.OnInit/-/AfterInit" }), "postfix on content init");
            var (f, p) = World();
            var before = p.Entries.Select(e => (e.RandomizedFromType, e.FloorType, e.SpecificFloor.Id.Value, e.Marker)).ToArray();
            var entryObjects = p.Entries.ToArray();
            var reward = p.Entries[7]; var rewardNuggets = reward.Nuggets;
            Init(f);
            Check(Nuggets(p).SequenceEqual(N.Reverse()), "reversed nuggets");
            Check(p.Entries.Count == 8 && p.Entries.ToArray().SequenceEqual(entryObjects), "same entry objects and count");
            var after = p.Entries.Select(e => (e.RandomizedFromType, e.FloorType, e.SpecificFloor.Id.Value, e.Marker)).ToArray();
            Check(before.SequenceEqual(after), "FloorType/SpecificFloor/other fields stay with each position");
            Check(p.Entries[0].FloorType == (InfiniteDungeonFloorType)4 && p.Entries[0].Nuggets[0].Id.Value == N[6], "first slot keeps its FloorType but now holds executioner");
            Check(ReferenceEquals(reward.Nuggets, rewardNuggets) && reward.NuggetWrites == 0, "reward untouched");
            Check(TrialRepairLog.Lines.Any(l => l.StartsWith("[boss-order] APPLIED 1:executioner(494262534656620643)")), "applied log");
        });
        Test("re-initialising the same asset is idempotent", () =>
        {
            BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
            BossOrderRepair.Install();
            var (f, p) = World();
            Init(f);
            int writes = p.Entries.Sum(e => e.NuggetWrites);
            Init(f); Init(f);
            Check(p.Entries.Sum(e => e.NuggetWrites) == writes, "no further writes");
            Check(Nuggets(p).SequenceEqual(N.Reverse()), "order kept");
            Check(TrialRepairLog.Lines.Count(l => l.Contains("already applied")) == 2, "already-applied logs");
            Check(TrialRepairLog.Lines.Count(l => l.Contains("captured template")) == 1, "captured once");
        });
        Test("repeated boss fills every floor and stays idempotent", () =>
        {
            BossOrderRepair.Configure(Enumerable.Repeat(6, 7).ToArray());
            BossOrderRepair.Install();
            var (f, p) = World();
            Init(f); Init(f);
            Check(Nuggets(p).All(n => n == N[6]), "all executioner");
            Check(TrialRepairLog.Lines.Count(l => l.Contains("captured template")) == 1, "repeat state recognised as own");
        });
        Test("a fresh asset object is captured from its own shipped data", () =>
        {
            BossOrderRepair.Configure(new[] { 4, 0, 1, 2, 3, 5, 6 });
            BossOrderRepair.Install();
            var (f, p) = World();
            Init(f);
            var p2 = Playlist(); f.Context.ResourceManager.Assets[TrialRepairPolicy.PlaylistGuid] = p2;
            Init(f);
            Check(Nuggets(p2).SequenceEqual(new[] { N[4], N[0], N[1], N[2], N[3], N[5], N[6] }), "second asset reordered");
            Check(TrialRepairLog.Lines.Count(l => l.Contains("captured template")) == 2, "two captures");
        });
        Test("shipped template already shuffled is mapped by nugget, not position", () =>
        {
            BossOrderRepair.Configure(new[] { 0, 1, 2, 3, 4, 5, 6 }.Reverse().ToArray());
            BossOrderRepair.Install();
            var (f, p) = World();
            // Swap nuggets of slots 0 and 3 before first sight.
            var a = p.Entries[0].Nuggets; p.Entries[0].Nuggets = p.Entries[3].Nuggets; p.Entries[3].Nuggets = a;
            Init(f);
            Check(Nuggets(p).SequenceEqual(N.Reverse()), "configured order still exact");
        });
        foreach (var (name, mutate) in new (string, Action<InfiniteDungeonPlaylist>)[]
        {
            ("missing entry", p => p.Entries.RemoveAt(3)),
            ("unknown nugget", p => p.Entries[2].Nuggets = Arr(42)),
            ("duplicate boss", p => p.Entries[2].Nuggets = Arr(N[1])),
            ("other arena", p => p.Entries[5].SpecificFloor = new AssetRefInfiniteDungeonFloorData { Id = new AssetGuid { Value = 9 } }),
            ("changed reward", p => p.Entries[7].FloorType = InfiniteDungeonFloorType.Arena),
            ("null nuggets", p => p.Entries[1].Nuggets = null),
        })
            Test("changed playlist shape is refused: " + name, () =>
            {
                BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
                BossOrderRepair.Install();
                var (f, p) = World();
                mutate(p);
                var snapshot = p.Entries.Select(e => e.Nuggets).ToArray();
                int writes = p.Entries.Sum(e => e.NuggetWrites);
                Init(f);
                Check(p.Entries.Select(e => e.Nuggets).SequenceEqual(snapshot) && p.Entries.Sum(e => e.NuggetWrites) == writes, "no writes");
                Check(TrialRepairLog.Lines.Any(l => l.Contains("SKIP playlist shape changed")), "skip logged");
            });
        Test("missing playlist is skipped", () =>
        {
            BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
            BossOrderRepair.Install();
            var f = new Frame();
            Init(f);
            Check(TrialRepairLog.Lines.Any(l => l.Contains("SKIP second trial playlist missing")), "skip logged");
        });
        Test("readback mismatch restores the native order and disables", () =>
        {
            BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
            BossOrderRepair.Install();
            var (f, p) = World();
            p.Entries[2].CorruptWrites = true;
            Init(f);
            Check(Nuggets(p).SequenceEqual(N), "native restored");
            Check(TrialRepairLog.Lines.Any(l => l.Contains("DISABLED readback mismatch; native order restored=True")), "disabled log");
            p.Entries[2].CorruptWrites = false;
            int writes = p.Entries.Sum(e => e.NuggetWrites);
            Init(f);
            Check(p.Entries.Sum(e => e.NuggetWrites) == writes, "inactive after disable");
        });
        Test("patch failure unpatches and stays inactive", () =>
        {
            BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
            TrialRepairLog.FailPatch = true;
            bool threw = false;
            try { BossOrderRepair.Install(); } catch (InvalidOperationException) { threw = true; }
            TrialRepairLog.FailPatch = false;
            Check(threw && TrialRepairLog.Unpatched == 1, "rollback");
            var (f, p) = World();
            Init(f);
            Check(Nuggets(p).SequenceEqual(N), "inactive");
        });
        Test("three runtime errors disable the module", () =>
        {
            BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
            BossOrderRepair.Install();
            var broken = new Frame();
            typeof(Frame).GetField("Context").SetValue(broken, null);
            for (int i = 0; i < 4; ++i) Init(broken);
            Check(TrialRepairLog.Lines.Count(l => l.StartsWith("[boss-order] ERROR")) == 3, "three errors logged");
            Check(TrialRepairLog.Lines.Any(l => l.Contains("disabled after errors")), "disabled");
            var (f, p) = World();
            Init(f);
            Check(Nuggets(p).SequenceEqual(N), "no apply after disable");
        });
        Test("null frame is ignored", () =>
        {
            BossOrderRepair.Configure(new[] { 6, 5, 4, 3, 2, 1, 0 });
            BossOrderRepair.Install();
            Init(null);
            Check(!TrialRepairLog.Lines.Any(l => l.Contains("ERROR")), "no error");
        });
        Console.WriteLine("BossOrderRepair tests: " + (_checks) + " checks, " + _failures + " failures (managed fakes only; no game DLL execution)");
        return _failures == 0 ? 0 : 1;
    }

    static void Test(string name, Action body)
    {
        Reset();
        try { body(); Console.WriteLine("PASS " + name); }
        catch (Exception e) { _failures++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
    }
    static void Check(bool ok, string what) { if (!ok) throw new Exception(what); _checks++; }
    static void Reset()
    {
        foreach (var name in new[] { "_order", "_harmony" }) Repair.GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
        Repair.GetField("_enabled", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, false);
        Repair.GetField("_errors", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, 0);
        ((System.Collections.IDictionary)Repair.GetField("Captures", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)).Clear();
        TrialRepairLog.Lines.Clear(); TrialRepairLog.Patches.Clear(); TrialRepairLog.Unpatched = 0; TrialRepairLog.FailPatch = false;
    }
    static void Init(Frame f) => Repair.GetMethod("AfterInit", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { f });
    static (Frame, InfiniteDungeonPlaylist) World()
    {
        var f = new Frame(); var p = Playlist();
        f.Context.ResourceManager.Assets[TrialRepairPolicy.PlaylistGuid] = p;
        return (f, p);
    }
    static Il2CppStructArray<AssetRefNuggetData> Arr(long v)
    { var a = new Il2CppStructArray<AssetRefNuggetData>(1); a[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = v } }; return a; }
    static long[] Nuggets(InfiniteDungeonPlaylist p) => Enumerable.Range(0, 7).Select(i => p.Entries[i].Nuggets[0].Id.Value).ToArray();
    static InfiniteDungeonPlaylist Playlist()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SecondPlaylist.json")));
        var p = new InfiniteDungeonPlaylist { Guid = new AssetGuid { Value = doc.RootElement.GetProperty("Guid").GetProperty("Value").GetInt64() } };
        foreach (var e in doc.RootElement.GetProperty("Entries").EnumerateArray())
        {
            Il2CppStructArray<AssetRefNuggetData> nuggets = null; long first = 0;
            if (e.TryGetProperty("Nuggets", out var n) && n.ValueKind == JsonValueKind.Array && n.GetArrayLength() > 0)
            {
                var ids = n.EnumerateArray().Select(x => x.GetProperty("Id").GetProperty("Value").GetInt64()).ToArray();
                nuggets = new Il2CppStructArray<AssetRefNuggetData>(ids.Length);
                for (int i = 0; i < ids.Length; ++i) nuggets[i] = new AssetRefNuggetData { Id = new AssetGuid { Value = ids[i] } };
                first = ids[0];
            }
            var entry = new InfiniteDungeonPlaylistEntry
            {
                RandomizedFromType = e.GetProperty("RandomizedFromType").GetBoolean(),
                FloorType = (InfiniteDungeonFloorType)e.GetProperty("FloorType").GetInt32(),
                SpecificFloor = new AssetRefInfiniteDungeonFloorData { Id = new AssetGuid { Value = e.GetProperty("SpecificFloor").GetProperty("Id").GetProperty("Value").GetInt64() } },
                Original = first,
            };
            entry.Nuggets = nuggets; entry.NuggetWrites = 0;
            p.Entries.Add(entry);
        }
        return p;
    }
}
