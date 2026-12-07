using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using CrucibleUnlock;

internal static class BossOrderPolicyTests
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Boss order policy: " + name);
        ++_checks;
    }

    internal static void Run()
    {
        _checks = 0;
        // Defaults and parsing.
        var native = BossOrderPolicy.Parse(BossOrderPolicy.DefaultValue, out string error, out bool repeated);
        Check(native != null && error == null && !repeated && BossOrderPolicy.IsNative(native), "default is native order");
        Check(BossOrderPolicy.Describe(native) == BossOrderPolicy.DefaultValue, "describe round trip");

        var reversed = BossOrderPolicy.Parse("executioner, spider_horse, riven_twins, plagued_darak, darak, bloated_warrick, warrick", out error, out repeated);
        Check(reversed != null && reversed.SequenceEqual(new[] { 6, 5, 4, 3, 2, 1, 0 }) && !repeated, "reverse order with spaces");
        Check(!BossOrderPolicy.IsNative(reversed), "reverse is not native");

        var chinese = BossOrderPolicy.Parse("背誓人，双子，沃里克，堕落外壳，达拉克，变异达拉克，回声骑士", out error, out repeated);
        Check(chinese != null && chinese.SequenceEqual(new[] { 6, 4, 0, 1, 2, 3, 5 }), "Chinese names and full-width comma");

        var aliases = BossOrderPolicy.Parse("Broken-Vow,ECHO KNIGHT,twins,husk,plagued,Darak,1", out error, out repeated);
        Check(aliases != null && aliases.SequenceEqual(new[] { 6, 5, 4, 1, 3, 2, 0 }), "aliases, case, hyphen and numeric position");

        var repeat = BossOrderPolicy.Parse("executioner,executioner,executioner,executioner,executioner,executioner,executioner", out error, out repeated);
        Check(repeat != null && repeated && repeat.All(x => x == 6), "repeats allowed and reported");

        Check(BossOrderPolicy.Parse("warrick,darak", out error, out _) == null && error.Contains("expected 7"), "too few rejected");
        Check(BossOrderPolicy.Parse(BossOrderPolicy.DefaultValue + ",warrick", out error, out _) == null, "too many rejected");
        Check(BossOrderPolicy.Parse("warrick,darak,darak,darak,darak,darak,lady_of_the_lake", out error, out _) == null && error.Contains("unknown boss"), "unknown rejected");
        Check(BossOrderPolicy.Parse("", out error, out _) == null, "empty rejected");
        Check(BossOrderPolicy.Parse(null, out error, out _) == null, "null rejected");
        Check(BossOrderPolicy.Parse(",,,", out error, out _) == null, "separators only rejected");

        // Real shipped playlist (read-only static extraction already used by third-trial tests).
        string path = Path.Combine(AppContext.BaseDirectory, "SecondPlaylist.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        Check(root.GetProperty("Guid").GetProperty("Value").GetInt64() == TrialRepairPolicy.PlaylistGuid, "fixture is the second trial");
        var entries = root.GetProperty("Entries").EnumerateArray().ToArray();
        int count = entries.Length;
        var randomized = entries.Select(e => e.GetProperty("RandomizedFromType").GetBoolean()).ToArray();
        var types = entries.Select(e => e.GetProperty("FloorType").GetInt32()).ToArray();
        var floors = entries.Select(e => e.GetProperty("SpecificFloor").GetProperty("Id").GetProperty("Value").GetInt64()).ToArray();
        var nuggets = entries.Select(e => e.TryGetProperty("Nuggets", out var n) && n.ValueKind == JsonValueKind.Array
            ? n.EnumerateArray().Select(x => x.GetProperty("Id").GetProperty("Value").GetInt64()).ToArray() : new long[0]).ToArray();

        var slots = BossOrderPolicy.MapTemplate(count, randomized, types, floors, nuggets, out string reason);
        Check(slots != null && reason == null, "shipped template accepted: " + reason);
        Check(slots.SequenceEqual(new[] { 0, 1, 2, 3, 4, 5, 6 }), "shipped slots are the verified native order");
        Check(types[0] != types[1], "fixture keeps the distinct first-slot FloorType that must stay with its position");

        // Shape changes are refused.
        Check(BossOrderPolicy.MapTemplate(count - 1, randomized.Take(count - 1).ToArray(), types.Take(count - 1).ToArray(),
            floors.Take(count - 1).ToArray(), nuggets.Take(count - 1).ToArray(), out reason) == null, "short template refused");
        var badFloor = (long[])floors.Clone(); badFloor[3] = 1;
        Check(BossOrderPolicy.MapTemplate(count, randomized, types, badFloor, nuggets, out reason) == null && reason.Contains("slot 4"), "other arena refused");
        var dupNuggets = nuggets.Select(x => x.ToArray()).ToArray(); dupNuggets[2] = dupNuggets[1];
        Check(BossOrderPolicy.MapTemplate(count, randomized, types, floors, dupNuggets, out reason) == null && reason.Contains("duplicate"), "duplicate boss refused");
        var unknown = nuggets.Select(x => x.ToArray()).ToArray(); unknown[5] = new[] { 42L };
        Check(BossOrderPolicy.MapTemplate(count, randomized, types, floors, unknown, out reason) == null && reason.Contains("unknown nugget"), "unknown nugget refused");
        var twoNuggets = nuggets.Select(x => x.ToArray()).ToArray(); twoNuggets[0] = new[] { nuggets[0][0], nuggets[1][0] };
        Check(BossOrderPolicy.MapTemplate(count, randomized, types, floors, twoNuggets, out reason) == null, "multi-nugget slot refused");
        var badReward = (int[])types.Clone(); badReward[7] = 2;
        Check(BossOrderPolicy.MapTemplate(count, randomized, badReward, floors, nuggets, out reason) == null && reason.Contains("reward"), "changed reward refused");
        var randomBoss = (bool[])randomized.Clone(); randomBoss[0] = true;
        Check(BossOrderPolicy.MapTemplate(count, randomBoss, types, floors, nuggets, out reason) == null, "randomized boss slot refused");

        // Source mapping: floors pick the template slot holding the configured boss.
        Check(BossOrderPolicy.SourceSlots(slots, reversed).SequenceEqual(new[] { 6, 5, 4, 3, 2, 1, 0 }), "reverse sources");
        var shuffledTemplate = new[] { 3, 0, 6, 1, 5, 2, 4 };
        var src = BossOrderPolicy.SourceSlots(shuffledTemplate, native);
        Check(src.Select(s => shuffledTemplate[s]).SequenceEqual(native), "sources follow nugget identity, not position");
        Check(BossOrderPolicy.SourceSlots(slots, repeat).All(s => s == 6), "repeat sources");
        Check(BossOrderPolicy.SourceSlots(null, native) == null && BossOrderPolicy.SourceSlots(slots, new[] { 0 }) == null, "invalid source inputs");

        // Applying the reverse order to the shipped nuggets.
        var desired = BossOrderPolicy.SourceSlots(slots, reversed).Select(s => nuggets[s][0]).ToArray();
        Check(desired.SequenceEqual(BossOrderPolicy.NuggetGuids.Reverse()), "reverse desired nuggets");
        Check(desired[0] == 494262534656620643L && desired[2] == 347037536032162506L, "executioner first, twins third");

        Console.WriteLine("PASS: " + _checks + " boss order parsing, shipped-template mapping and source-slot checks.");
    }
}
