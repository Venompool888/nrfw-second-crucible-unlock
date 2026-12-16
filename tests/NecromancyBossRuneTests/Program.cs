using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Necromancy;
using Nrfw;

internal static class Program
{
    private static int _tests, _failures;
    private const string Valid = "{\"key\":\"one\",\"slot\":0,\"npc\":1}";

    private static string MethodSource(string file, string declaration, [CallerFilePath] string testFile = "")
    {
        string source = File.ReadAllText(Path.Combine(Path.GetDirectoryName(testFile), "../../src/Necromancy", file)).Replace("\r\n", "\n");
        int start = source.IndexOf(declaration, StringComparison.Ordinal);
        return start < 0 ? "" : source[start..source.IndexOf("\n        }", start, StringComparison.Ordinal)];
    }

    private static bool Before(string source, string gate, string use)
    {
        int index = source.IndexOf(gate, StringComparison.Ordinal);
        return index >= 0 && index < source.IndexOf(use, StringComparison.Ordinal);
    }

    private static int Main()
    {
        var fallbackGate = new NecromancyIntervalGate();
        Check(fallbackGate.TryTake(100, 10), "fallback scans immediately on first miss");
        Check(!fallbackGate.TryTake(100, 10) && !fallbackGate.TryTake(109, 10) && fallbackGate.TryTake(110, 10),
            "fallback scans no more than once per ten update frames");
        fallbackGate = default;
        Check(fallbackGate.TryTake(113, 10), "new world clears fallback cooldown");
        var fileFlush = new NecromancyIntervalGate();
        Check(fileFlush.TryTake(1000, 500) && !fileFlush.TryTake(1499, 500) && fileFlush.TryTake(1500, 500),
            "file batches flush no more than once per half second");
        var defaults = BossRunePolicy.Parse(BossRunePolicy.DefaultJson, out var errors, out var fallback);
        Check(!fallback && errors.Length == 0 && defaults.Length == 21 &&
              defaults.Select(r => r.Slot).SequenceEqual(Enumerable.Range(0, 21)) &&
              defaults.All(r => r.Enabled && r.MaxActive == 1 && r.Icon == r.Key + ".png" && r.NameZh.Length > 0 && r.NameZh.Length <= 8 && r.DescZh.EndsWith("为你作战（同时最多 1 个）。") &&
                  r.NameEn.StartsWith("Rune of ") && r.DescZh.Length > 0 && r.DescEn.Length > 0) &&
              defaults.Select(r => r.Npc).Distinct().Count() == 21 && defaults.Skip(2).All(r => r.Entrance == null), "T-024: 21 Boss runes, slots 0..20, one per NpcData");
        Check(defaults[13] == new BossRuneRule("riven_twins", 13, 28886172581790096, true, 1, "riven_twins.png", "血脉折磨", "Rune of the Riven Twins",
                  "采石场的囚犯说，这对逃犯是「我们当中最坏的」。他们躲在无名山口的塞利姆密室里。\n在 8 米内的尸体上召出分裂双子为你作战（同时最多 1 个）。", "Summon the Riven Twins from a corpse within 8 meters to fight for you (maximum 1 active)."),
              "T-025 round 4: maintainer's rune name; description is flavor line + effect line");
        {
            // T-015's two-rune file: the 19 new defaults are appended; an old custom row keeps its key/slot and blocks the default it collides with.
            var old = BossRunePolicy.Parse("[{\"key\":\"warrick\",\"slot\":0,\"npc\":\"2680182020363611965\",\"health_scale\":0.2}," +
                                           "{\"key\":\"echo_knight\",\"slot\":1,\"npc\":\"790324362694538264\",\"enabled\":false}]", out _, out _);
            var merged = BossRunePolicy.WithMissingDefaults(old, out var added);
            Check(merged.Length == 21 && added.Length == 19 && added[0] == "echo_knight_mounted" && merged[0].HealthScale == 0.2 && !merged[1].Enabled &&
                  merged.Select(r => r.Slot).Distinct().Count() == 21, "T-024: old file gets the 19 missing defaults, keeps its own rows");
            var mine = BossRunePolicy.Parse("[{\"key\":\"darak\",\"slot\":200,\"npc\":\"1\"},{\"key\":\"mine\",\"slot\":13,\"npc\":\"2\"}]", out _, out _);
            merged = BossRunePolicy.WithMissingDefaults(mine, out added);
            Check(merged.Length == 21 && !added.Contains("darak") && !added.Contains("riven_twins") && merged.Count(r => r.Key == "darak") == 1 &&
                  merged.Single(r => r.Key == "darak").Slot == 200, "T-024: a default whose key or slot is taken is not added");
            Check(BossRunePolicy.WithMissingDefaults(defaults, out added).Length == 21 && added.Length == 0, "T-024: full default file adds nothing");

            var any = BossRunePolicy.AnyWeaponClasses;
            Check(any.Length == 34 && any.Distinct().Count() == 34 && any.Min() == 1 && any.Max() == 37, "T-025: any-weapon list has 34 distinct classes 1..37");
            Check(!any.Contains(0) && !any.Contains(19) && !any.Contains(26) && !any.Contains(28), "T-025: None (shields/lantern/tome), Unarmed, Torch and 28 are left out");
            Check(new[] { 1, 13, 20, 24, 25, 30, 35, 37 }.All(any.Contains), "T-025: sword, great axe, bow, staff, wand, crossbow, tome class, bowgun fit");
            var tables = BossRunePolicy.EleanorStockTables;
            Check(tables.Select(t => t.Level).SequenceEqual(new[] { 1, 4, 5, 6 }) && tables.Select(t => t.Table).Distinct().Count() == 4 &&
                  !tables.Any(t => t.Table == BossRunePolicy.IlariaLevel1StockTable), "T-025: Eleanor L1/L4/L5/L6 tables, distinct, not the template table");
            var shelves = BossRunePolicy.EleanorRestockActivities;
            Check(shelves.Select(s => s.Level).SequenceEqual(new[] { 1, 2, 3, 4, 5, 6 }) && shelves.Select(s => s.Activity).Distinct().Count() == 6 &&
                  shelves.All(s => s.Activity > 0) && !shelves.Any(s => tables.Any(t => t.Table == s.Activity)),
                "T-025: Eleanor restock activities L1..L6, distinct, not stock tables");
            Check(BossRunePolicy.MenuHookDelaySeconds >= 5 && BossRunePolicy.MenuHookDelaySeconds <= 12,
                "T-025: late hooks wait 5-12 s after the first update (after other mods' startup, before the main menu)");
            Check(BossRunePolicy.GrantedBookRarity == 0 && !BossRunePolicy.ShouldMakeCodexPlain(0) &&
                  new[] { 1, 2, 3 }.All(BossRunePolicy.ShouldMakeCodexPlain),
                "T-025: granted Codex/tome is White; a Blue, Purple or Gold Codex from an older build is made White");
            Check(NecromancyPolicy.Hooks.Count(h => h.Type.StartsWith("Il2CppMoon.Forsaken.RuneScreen", StringComparison.Ordinal) && h.Return == "System.Boolean") == 2,
                "T-025: rune screen unique check and rune list filter are both hooked");
        }
        Check(!fallback && errors.Length == 0 &&
              defaults[0] == new BossRuneRule("warrick", 0, 2680182020363611965, true, 1, "warrick.png",
                  "未归人", "Rune of Warrick", "他曾经也是个人，家里有个叫西格莉德的妻子。灾疠把他留在了水手寨的门前，再没回去。\n在 8 米内的尸体上召出沃里克为你作战（同时最多 1 个）。",
                  "Summon Warrick from a corpse within 8 meters to fight for you (maximum 1 active).") &&
              (defaults[1] with { Entrance = null }) == new BossRuneRule("echo_knight", 1, 790324362694538264, true, 1, "echo_knight.png",
                  "天选冠军", "Rune of the Echo Knight", "他们接受了试炼，经历了狂暴和沉默。他们没有成为英雄，成了非生非死的怨灵，在密室里猎杀后来的塞利姆。\n在 8 米内的尸体上召出回声骑士为你作战（同时最多 1 个）。",
                  "Summon the Echo Knight from a corpse within 8 meters to fight for you (maximum 1 active)."), "two default Boss runes");
        Check((defaults[0].ItemGuid, defaults[0].ActionGuid, defaults[0].ItemDataGuid) ==
              (unchecked((long)0xC000543031350001UL), unchecked((long)0xC000543031350002UL), unchecked((long)0x8000543031350003UL)), "Warrick I/A/L");
        Check((defaults[1].ItemGuid, defaults[1].ActionGuid, defaults[1].ItemDataGuid) ==
              (unchecked((long)0xC000543031350011UL), unchecked((long)0xC000543031350012UL), unchecked((long)0x8000543031350013UL)), "Echo Knight I/A/L");
        Check(BossRunePolicy.ShouldRestoreRaiseCast(22455697660660456, null) &&
              BossRunePolicy.ShouldRestoreRaiseCast(943531419627853566, null),
              "T-029: both shipped corpse-raising actions use the left-hand cast");
        Check(defaults.Where(r => BossRunePolicy.ShouldRestoreRaiseCast(r.ActionGuid, r)).Select(r => r.Slot)
                  .SequenceEqual(new[] { 0 }.Concat(Enumerable.Range(2, 19))),
              "T-029: the T-018 Echo Knight rune is the sole default Boss cast excluded");
        Check(!BossRunePolicy.ShouldRestoreRaiseCast(2754443711296488034, null) &&
              !BossRunePolicy.ShouldRestoreRaiseCast(203502697017737707, null) &&
              !BossRunePolicy.ShouldRestoreRaiseCast(defaults[0].ItemGuid, defaults[0]) &&
              !BossRunePolicy.ShouldRestoreRaiseCast(defaults[0].ActionGuid, null) &&
              !BossRunePolicy.ShouldRestoreRaiseCast(defaults[0].ActionGuid, defaults[0] with { Enabled = false }),
              "T-029: healing, the special entrance action and absent or inactive rune actions are excluded");
        foreach (var (field, value) in new[] { ("key", "\"one\""), ("slot", "0"), ("key", "\"UPPER\""), ("key", "\"a-b\""), ("key", "\"\""),
                     ("key", "\"\\uD800\""), ("slot", "-1"), ("slot", "256"), ("slot", "1.5"), ("slot", "null"), ("npc", "0"), ("npc", "-1"), ("npc", "1.5"),
                     ("max_active", "0"), ("max_active", "6"), ("max_active", "false"), ("enabled", "7"),
                     ("icon", "\"../unsafe.png\""), ("icon", "\"folder\\\\image.png\""), ("icon", "\"wrong.jpg\"") })
        {
            string row = "{\"key\":" + (field == "key" ? value : "\"two\"") + ",\"slot\":" + (field == "slot" ? value : "1") +
                         ",\"npc\":" + (field == "npc" ? value : "2") +
                         (field == "key" || field == "slot" || field == "npc" ? "" : ",\"" + field + "\":" + value) + "}";
            var rules = BossRunePolicy.Parse("[" + Valid + "," + row + ", {\"key\":\"three\",\"slot\":255,\"npc\":3}]", out errors, out fallback);
            Check(!fallback && errors.Length == 1 && errors[0].Contains(field) && rules.Select(r => r.Key).SequenceEqual(new[] { "one", "three" }),
                "reject row: " + field + "=" + value);
        }
        foreach (string invalid in new[] { "[", "{}", "null" })
        {
            var rules = BossRunePolicy.Parse(invalid, out errors, out fallback);
            Check(fallback && errors.Length == 1 && rules.Length == defaults.Length && rules.Zip(defaults).All(pair =>
                  (pair.First with { Entrance = pair.Second.Entrance }) == pair.Second && SameEntrance(pair.First.Entrance, pair.Second.Entrance)),
                  "whole file fallback: " + invalid);
        }
        var custom = BossRunePolicy.Parse("/* table */[{\"key\":\"a_2\",\"slot\":255,\"npc\":\"42\",\"max_active\":5,\"enabled\":false,\"icon\":null,}," + Valid + ",]", out errors, out fallback);
        Check(!fallback && errors.Length == 0 && custom.Length == 2 && !custom[0].Enabled && custom[0].MaxActive == 5 && custom[0].Npc == 42 &&
              custom[0].Icon == "" && custom[1].Enabled && custom[1].MaxActive == 1, "comments, trailing commas, defaults and overrides");
        string ledger = BossRunePolicy.AddGrant("", "Hero A", "warrick");
        Check(ledger == "Hero A:warrick" && BossRunePolicy.AddGrant(ledger, "hero a", "WARRICK") == ledger, "grant add, no duplicate");
        Check(BossRunePolicy.HasGrant(ledger, " HERO A ", "Warrick") && !BossRunePolicy.HasGrant(ledger, "Hero B", "warrick") &&
              !BossRunePolicy.HasGrant(ledger, "Hero A", "echo_knight") && !BossRunePolicy.HasGrant("Hero A", "Hero A", "warrick"), "grant lookup exact, case-insensitive");
        var healthDefaults = BossRunePolicy.Parse(BossRunePolicy.DefaultJson, out _, out _);
        Check(healthDefaults.All(r => r.HealthScale == 0.05 && r.HealthRaw == 3277), "default Boss health scale 0.05 (raw 3277), below shipped 0.1");
        Check(BossRunePolicy.Parse("[{\"key\":\"a\",\"slot\":3,\"npc\":\"1\"}]", out _, out _).Single().HealthScale == 0.05, "missing health_scale uses the default");
        Check(BossRunePolicy.Parse("[{\"key\":\"a\",\"slot\":3,\"npc\":\"1\",\"health_scale\":0.2}]", out _, out _).Single().HealthRaw == 13107, "explicit health_scale 0.2 -> raw 13107");
        foreach (string bad in new[] { "0", "0.005", "1.5", "-0.1", "\"0.05\"", "true" })
            Check(BossRunePolicy.Parse("[{\"key\":\"a\",\"slot\":3,\"npc\":\"1\",\"health_scale\":" + bad + "}]", out var badErrors, out _).Length == 0 && badErrors.Length == 1, "health_scale " + bad + " rejected");
        string tomes = BossRunePolicy.AddGrant(ledger, "Hero A", BossRunePolicy.TomeGrantKey);
        Check(BossRunePolicy.HasGrant(tomes, "hero a", BossRunePolicy.TomeGrantKey) && !BossRunePolicy.HasGrant(ledger, "Hero A", BossRunePolicy.TomeGrantKey) &&
              !BossRunePolicy.HasGrant(tomes, "Hero B", BossRunePolicy.TomeGrantKey), "tome grant recorded per character, separate from rune grants");
        Check(BossRunePolicy.Parse("[{\"key\":\"@tome\",\"slot\":9,\"npc\":\"1\"}]", out _, out _).Length == 0, "tome grant key is not a valid rule key");
        ledger = BossRunePolicy.AddGrant(ledger, "Hero A", "echo_knight");
        Check(BossRunePolicy.RemoveGrant(ledger, "hero a", "ECHO_KNIGHT") == "Hero A:warrick" &&
              BossRunePolicy.RemoveGrant(ledger, "Hero B", "echo_knight") == ledger, "grant removal exact, case-insensitive");
        Check(NecromancyPolicy.DefaultMinionNpc == "native" && NecromancyPolicy.MinionNpcGuid(NecromancyPolicy.DefaultMinionNpc) == 0 &&
              NecromancyPolicy.MinionNpcGuid("warrick_boss") != 0, "native minion default, explicit boss still available");
        Check(!NecromancyPolicy.BossFollowStillExpired(20, 0), "zero follow teleport limit disables the fallback");
        Check(!NecromancyPolicy.BossFollowStillExpired(20, -1), "negative follow teleport limit disables the fallback");
        Check(!NecromancyPolicy.BossFollowStillExpired(1.49, 1.5), "follow teleport does not expire below the limit");
        Check(NecromancyPolicy.BossFollowStillExpired(1.5, 1.5), "follow teleport expires at the limit");
        Check(NecromancyPolicy.BossFollowStillExpired(2, 1.5), "follow teleport expires above the limit");
        Check(NecromancyPolicy.ClampBossFollowTeleportSeconds(-1f) == 0f, "negative follow teleport config clamps to zero");
        Check(NecromancyPolicy.ClampBossFollowTeleportSeconds(1.5f) == 1.5f, "follow teleport config preserves fractional seconds");
        Check(NecromancyPolicy.ClampBossFollowTeleportSeconds(12f) == 10f, "follow teleport config caps at ten seconds");
        long t20 = 20L << 16;
        Check(NecromancyPolicy.BossIdleShouldFollow(false, 8, 3, 3, 3, false, t20, null), "idle Boss minion away from its owner starts following");
        Check(!NecromancyPolicy.BossIdleShouldFollow(true, 8, 3, 3, 3, false, t20, null), "idle-follow leaves an already following minion alone");
        double rest = NecromancyPolicy.RestDistance(2, 2);
        Check(!NecromancyPolicy.BossIdleShouldFollow(false, 3.8, rest, 9, 3, false, t20, null) &&
              !NecromancyPolicy.BossIdleShouldFollow(false, 5, rest, 9, 3, false, t20, null) &&
              NecromancyPolicy.BossIdleShouldFollow(false, 5.01, rest, 9, 3, false, t20, null), "idle-follow starts beyond formation + stop + 1 m");
        Check(!NecromancyPolicy.BossIdleShouldFollow(false, 8, 3, 2.9, 3, false, t20, null), "idle-follow waits for the still time");
        Check(!NecromancyPolicy.BossIdleShouldFollow(false, 8, 3, 5.9, 3, true, t20, null) &&
              NecromancyPolicy.BossIdleShouldFollow(false, 8, 3, 6, 3, true, t20, null), "an action in progress doubles the idle-follow wait");
        Check(!NecromancyPolicy.BossIdleShouldFollow(false, 8, 3, 9, 3, false, t20, 16L << 16) &&
              NecromancyPolicy.BossIdleShouldFollow(false, 8, 3, 9, 3, false, t20, 14L << 16), "a hit in the last five seconds keeps the minion in combat");
        Check(!NecromancyPolicy.BossIdleShouldFollow(false, 8, 3, 99, 0, false, t20, null), "zero idle-follow seconds disables it");
        Check(NecromancyPolicy.BossIdleFollowEnd(4, rest, false, false, 1, false) == "arrived" &&
              NecromancyPolicy.BossIdleFollowEnd(4.01, rest, false, false, 1, false) == null,
              "arrival includes the edge of the formation even if follow never started");
        Check(NecromancyPolicy.BossIdleFollowEnd(8, rest, true, true, 2, false) == null &&
              NecromancyPolicy.BossIdleFollowEnd(8, rest, true, false, 3, false) == "stopped",
              "outside formation, end only once native follow has started and then stopped");
        Check(NecromancyPolicy.BossIdleFollowEnd(10, rest, false, false, 1, true) == "hit" &&
              NecromancyPolicy.BossIdleFollowEnd(10, rest, false, false, 30, false) == "timeout" &&
              NecromancyPolicy.BossIdleFollowEnd(10, rest, false, false, 29, false) == null, "hit and timeout remain independent exits");
        Check(NecromancyPolicy.ClampBossIdleFollowSeconds(-1f) == 0f && NecromancyPolicy.ClampBossIdleFollowSeconds(3f) == 3f &&
              NecromancyPolicy.ClampBossIdleFollowSeconds(99f) == 30f, "idle-follow config clamps to 0..30 seconds");
        // T-036 regression: before the fix only Boss-rune minions got the navmesh re-pick, so a plain raised minion
        // stood still after an area change.
        Check(NecromancyPolicy.WantsNavDynamicSearch(false, true, true), "a plain raised minion gets the navmesh re-pick");
        Check(NecromancyPolicy.WantsNavDynamicSearch(false, false, true), "the plain-minion re-pick does not depend on the Boss setting");
        Check(!NecromancyPolicy.WantsNavDynamicSearch(false, true, false), "minion_nav_dynamic_search=false leaves plain minions vanilla");
        Check(NecromancyPolicy.WantsNavDynamicSearch(true, true, false), "a Boss-rune minion follows the Boss setting");
        Check(!NecromancyPolicy.WantsNavDynamicSearch(true, false, true), "boss_minion_nav_dynamic_search=false leaves Boss-rune minions vanilla");
        const long echo = 790324362694538264, warrick = 2680182020363611965, second = 1L << 16, quarter = second / 4;
        var entrance = BossEntrancePolicy.DefaultFor(echo);
        var expected = new BossEntrance(true, 203502697017737707, 131072, new[] { 2918908058815642059, 2653262915339319819 }, true, true, 0, 144179);
        var automatic = BossRunePolicy.Parse($"[{{\"key\":\"one\",\"slot\":0,\"npc\":{echo}}},{{\"key\":\"two\",\"slot\":1,\"npc\":{warrick}}}]", out errors, out fallback);
        Check(!fallback && errors.Length == 0 && SameEntrance(automatic[0].Entrance, expected) && automatic[1].Entrance == null,
            "missing entrance defaults only for Echo Knight");
        Check(SameEntrance(defaults[1].Entrance, entrance) && defaults[0].Entrance == null, "shipped entrance matches DefaultFor");
        var disabled = BossRunePolicy.Parse($"[{{\"key\":\"one\",\"slot\":0,\"npc\":{echo},\"entrance\":{{\"enabled\":false}}}}]", out errors, out fallback);
        Check(!fallback && errors.Length == 0 && disabled.Single().Entrance is { Enabled: false }, "enabled:false overrides default without minion_actions");
        var overrides = BossRunePolicy.Parse("[{\"key\":\"one\",\"slot\":0,\"npc\":1,\"entrance\":{\"player_action\":\"0\",\"player_action_seconds\":0.1,\"minion_actions\":[\"2\",3],\"invincible\":false,\"pause_ai\":false}}]", out errors, out fallback);
        Check(!fallback && errors.Length == 0 && SameEntrance(overrides.Single().Entrance,
            new BossEntrance(true, 0, 6554, new long[] { 2, 3 }, false, false)), "entrance overrides, mixed GUID forms and 16.16 seconds");
        Check(overrides.Single().Entrance is { MinionDelayRaw: 0, MinionStartRaw: 0 }, "omitted minion timings default to zero");
        var timings = BossRunePolicy.Parse("[{\"key\":\"one\",\"slot\":0,\"npc\":1,\"entrance\":{\"minion_actions\":[1],\"minion_delay_seconds\":10,\"minion_start_seconds\":2.25}}]", out errors, out fallback);
        Check(!fallback && errors.Length == 0 && timings.Single().Entrance is { MinionDelayRaw: 10 * second, MinionStartRaw: 2 * second + quarter },
            "explicit minion timings use 16.16 seconds");
        foreach (var (field, json) in new[]
        {
            ("entrance", "null"), ("extra", "{\"enabled\":false,\"extra\":true}"),
            ("player_action", "{\"minion_actions\":[1],\"player_action\":\"bad\"}"),
            ("minion_actions", "{\"minion_actions\":[0]}"), ("minion_actions", "{\"minion_actions\":[]}"),
            ("minion_actions", "{\"minion_actions\":[1,2,3,4,5]}"), ("minion_actions", "{}"),
            ("player_action_seconds", "{\"minion_actions\":[1],\"player_action_seconds\":0}"),
            ("player_action_seconds", "{\"minion_actions\":[1],\"player_action_seconds\":11}"),
            ("player_action_seconds", "{\"minion_actions\":[1],\"player_action_seconds\":\"2\"}"),
            ("enabled", "{\"enabled\":1,\"minion_actions\":[1]}"),
            ("invincible", "{\"enabled\":false,\"invincible\":null}"), ("pause_ai", "{\"enabled\":false,\"pause_ai\":0}")
        }.Concat(from field in new[] { "minion_delay_seconds", "minion_start_seconds" }
                 from value in new[] { "-1", "11", "\"2\"" }
                 select (field, $"{{\"minion_actions\":[1],\"{field}\":{value}}}")))
        {
            var rules = BossRunePolicy.Parse("[" + Valid[..^1] + ",\"entrance\":" + json + "}]", out errors, out fallback);
            Check(!fallback && rules.Length == 1 && rules[0].Key == "one" &&
                rules[0].Entrance == null && errors.Length == 1 && errors[0].StartsWith("#1 entrance: ") &&
                errors[0]["#1 entrance: ".Length..].Contains(field), "reject entrance only: " + json);
        }

        // The shipped Echo Knight default has no delay; exercise the prelude path with an explicit one.
        Check(new EntranceRun(entrance, 0).Start() == (EntranceCommand.Execute, 0, null, 144179L, false), "default entrance starts mid-timeline without prelude");
        var delayedSpec = entrance with { MinionDelayRaw = 101581, MinionStartRaw = 160563 };
        const long start = 100 * second;
        long restart = start + delayedSpec.MinionDelayRaw;
        var delayed = new EntranceRun(delayedSpec, start);
        Check(delayed.Start() == (EntranceCommand.Execute, 0, null, 0L, true), "entrance plays prelude from zero");
        delayed.Executed(start, false);
        Check(delayed.Next(start, true, false).Command == EntranceCommand.Wait, "failed prelude does not end the entrance");
        Check(delayed.Next(restart - 1, true, false).Command == EntranceCommand.Wait, "prelude waits even when action is not executing");
        Check(delayed.Next(restart, true, true) == (EntranceCommand.Execute, 0, null, delayedSpec.MinionStartRaw, false),
            "prelude restarts step 0 at the configured time and offset");
        delayed.Executed(restart, true);
        Check(delayed.Next(restart + quarter - 1, true, false).Command == EntranceCommand.Wait, "grace period starts at the formal execute");
        Check(delayed.Next(restart + quarter, true, false) == (EntranceCommand.Execute, 1, null, 0L, false), "delayed entrance advances normally");
        delayed.Executed(restart + quarter, true);
        Check(delayed.Next(restart + 2 * quarter, true, false) is (EntranceCommand.Finish, _, "done", _, _), "delayed entrance finishes normally");
        var lost = new EntranceRun(delayedSpec, start);
        lost.Start();
        lost.Executed(start, true);
        Check(lost.Next(start + 1, false, true) is (EntranceCommand.Finish, _, "minion gone", _, _), "prelude handles minion loss");
        var reversed = new EntranceRun(delayedSpec, start);
        reversed.Start();
        Check(reversed.Next(start - 1, true, false) is (EntranceCommand.Finish, _, "clock went backwards", _, _), "prelude handles clock reversal");

        var noDelay = entrance with { MinionDelayRaw = 0 };
        EntranceRun Started(bool running = true)
        {
            var run = new EntranceRun(noDelay, start);
            run.Start();
            run.Executed(start, running);
            return run;
        }
        var normal = new EntranceRun(noDelay, start);
        Check(normal.Start() == (EntranceCommand.Execute, 0, null, noDelay.MinionStartRaw, false), "no delay starts step 0 at the configured offset");
        normal.Executed(start, true);
        Check(normal.Next(start + quarter - 1, true, false).Command == EntranceCommand.Wait, "entrance waits at least 0.25 seconds");
        Check(normal.Next(start + quarter, true, true).Command == EntranceCommand.Wait, "entrance waits while action is running");
        Check(normal.Next(start + second, true, false) == (EntranceCommand.Execute, 1, null, 0L, false), "entrance executes step 1 after step 0 stops");
        normal.Executed(start + second, true);
        Check(normal.Next(start + second + quarter, true, false) is (EntranceCommand.Finish, _, "done", _, _), "entrance finishes after step 1 stops");
        Check(normal.Next(start, false, true) is (EntranceCommand.Finish, _, "done", _, _) && normal.Start().Command == EntranceCommand.Finish,
            "entrance finish is terminal");
        Check(Started(false).Next(start, true, false) is (EntranceCommand.Finish, _, "action 1 did not start", _, _), "entrance handles failed start immediately");
        var timeout = Started();
        Check(timeout.Next(start + 20 * second, true, true).Command == EntranceCommand.Wait &&
            timeout.Next(start + 20 * second + 1, true, true) is (EntranceCommand.Finish, _, "action 1 timed out", _, _), "entrance times out after 20 seconds");
        Check(Started().Next(start + 1, false, true) is (EntranceCommand.Finish, _, "minion gone", _, _), "entrance handles minion loss");
        Check(Started().Next(start - 1, true, true) is (EntranceCommand.Finish, _, "clock went backwards", _, _), "entrance handles clock reversal");
        long cut = start + expected.PlayerCutRaw;
        Check(!normal.PlayerCutDue(cut - 1) && normal.PlayerCutDue(cut) && !normal.PlayerCutDue(start + 3 * second),
            "player cut is independent of finish and due exactly once");
        Check(!new EntranceRun(entrance with { PlayerAction = 0 }, start).PlayerCutDue(start + 10 * second), "no cut with no player action");

        // T-028: the Boss pawn has no AiControllerComponent; it is on PawnComponent.ControllerRef's entity.
        // The pre-fix lookup (pawn only) answered None for exactly this case.
        const ulong controllerRaw = 9223372049739682999;
        Check(EntranceAiLookup.Choose(true, true, controllerRaw, true, false, out var aiPath) == EntranceAiHost.Controller &&
              aiPath == "pawn.controller=" + controllerRaw, "T-028: Boss pawn without own AI resolves to its controller entity");
        Check(EntranceAiLookup.Choose(true, true, controllerRaw, true, true, out aiPath) == EntranceAiHost.Controller &&
              aiPath == "pawn.controller=" + controllerRaw, "T-028: controller wins over AI on the pawn itself");
        Check(EntranceAiLookup.Choose(true, false, 0, false, true, out aiPath) == EntranceAiHost.Self && aiPath == "self",
            "T-028: invalid ControllerRef falls back to the pawn's own AI");
        Check(EntranceAiLookup.Choose(false, false, 0, false, true, out aiPath) == EntranceAiHost.Self && aiPath == "self",
            "T-028: no PawnComponent falls back to the entity's own AI");
        Check(EntranceAiLookup.Choose(true, true, controllerRaw, false, true, out aiPath) == EntranceAiHost.Self && aiPath == "self",
            "T-028: controller without AI falls back to the pawn's own AI");
        Check(EntranceAiLookup.Choose(false, false, 0, false, false, out aiPath) == EntranceAiHost.None && aiPath == "noPawn,selfNoAi",
            "T-028: miss without PawnComponent names both reasons");
        Check(EntranceAiLookup.Choose(true, false, 0, false, false, out aiPath) == EntranceAiHost.None &&
              aiPath == "pawn.controller=invalid,selfNoAi", "T-028: miss with invalid ControllerRef names both reasons");
        Check(EntranceAiLookup.Choose(true, true, controllerRaw, false, false, out aiPath) == EntranceAiHost.None &&
              aiPath == "controller=" + controllerRaw + " noAi,selfNoAi", "T-028: miss with AI-less controller names the controller");
        Check(EntranceAiLookup.Choose(false, true, controllerRaw, true, false, out _) == EntranceAiHost.None,
            "T-028: a controller is only trusted when read from a PawnComponent");

        // T-023 Necromancy Codex pure-logic checks.
        Check(NecromancyPolicy.CodexItemGuid == unchecked((long)0xC000543032330001UL) &&
              NecromancyPolicy.CodexItemDataGuid == unchecked((long)0x8000543032330003UL) &&
              NecromancyPolicy.CodexArmamentGuid == unchecked((long)0xC000543032330004UL) &&
              NecromancyPolicy.CodexSelectionSeedId == unchecked((long)0x8000543032330005UL) &&
              NecromancyPolicy.TomeOfHealingArmamentGuid == 1468002652873386458L,
              "T-023 Codex fixed GUIDs and TomeOfHealing armament GUID match spec");
        long[] distinctGuids = new[]
        {
            NecromancyPolicy.CodexItemGuid, NecromancyPolicy.CodexItemDataGuid,
            NecromancyPolicy.CodexArmamentGuid, NecromancyPolicy.CodexSelectionSeedId,
            NecromancyPolicy.TomeOfHealing, NecromancyPolicy.TomeOfHealingArmamentGuid,
            NecromancyPolicy.RaiseMinionRune, NecromancyPolicy.ReviveRune, NecromancyPolicy.HealMinionsRune,
        }.Concat(defaults.SelectMany(r => new[] { r.ItemGuid, r.ActionGuid, r.ItemDataGuid })).ToArray();
        Check(distinctGuids.Distinct().Count() == distinctGuids.Length, "T-023 Codex GUIDs do not collide with any of the 21 Boss runes or shipped items");

        Check(BossRunePolicy.SelectCodexRuneKeys(defaults.Select(r => (r.Key, r.Slot))).SequenceEqual(new[] { "warrick", "echo_knight" }),
              "T-023/T-024: SelectCodexRuneKeys picks Warrick and Echo Knight from all 21 default Boss runes");
        Check(BossRunePolicy.SelectCodexRuneKeys(new[] { ("darak", 6), ("echo_knight", 1), ("boar_mutated", 3) }).SequenceEqual(new[] { "echo_knight" }) &&
              BossRunePolicy.SelectCodexRuneKeys(new[] { ("warrick", 0), ("darak", 6) }).SequenceEqual(new[] { "warrick" }),
              "SelectCodexRuneKeys keeps whichever default codex rune is enabled");
        Check(BossRunePolicy.SelectCodexRuneKeys(new[] { ("darak", 6), ("boar_mutated", 3), ("golden_knight", 4) }).SequenceEqual(new[] { "boar_mutated", "golden_knight" }) &&
              BossRunePolicy.SelectCodexRuneKeys(Array.Empty<(string, int)>()).Length == 0,
              "SelectCodexRuneKeys falls back to lowest two slots when defaults disabled, or empty");

        Check(NecromancyPolicy.IsNecromancyTome(NecromancyPolicy.TomeOfHealing) &&
              NecromancyPolicy.IsNecromancyTome(NecromancyPolicy.CodexItemGuid) &&
              !NecromancyPolicy.IsNecromancyTome(0) &&
              !NecromancyPolicy.IsNecromancyTome(NecromancyPolicy.CodexArmamentGuid) &&
              !NecromancyPolicy.IsNecromancyTome(NecromancyPolicy.RaiseMinionRune),
              "IsNecromancyTome matches Tome of Healing and Necromancy Codex only");
        Check(NecromancyPolicy.TomeAccepts(NecromancyPolicy.CodexItemGuid, NecromancyPolicy.RaiseMinionRune) &&
              NecromancyPolicy.TomeAccepts(NecromancyPolicy.CodexItemGuid, NecromancyPolicy.ReviveRune) &&
              NecromancyPolicy.TomeAccepts(NecromancyPolicy.CodexItemGuid, NecromancyPolicy.HealMinionsRune) &&
              NecromancyPolicy.TomeAccepts(NecromancyPolicy.TomeOfHealing, NecromancyPolicy.RaiseMinionRune) &&
              !NecromancyPolicy.TomeAccepts(NecromancyPolicy.CodexItemGuid, NecromancyPolicy.ReleasedHealRune) &&
              !NecromancyPolicy.TomeAccepts(NecromancyPolicy.CodexItemGuid, 0) &&
              !NecromancyPolicy.TomeAccepts(12345L, NecromancyPolicy.RaiseMinionRune),
              "TomeAccepts allows the three necromancy runes on Codex and Tome of Healing only");

        Check(BossRunePolicy.CodexGrantKey == "@codex" &&
              BossRunePolicy.CodexGrantKey != BossRunePolicy.TomeGrantKey &&
              BossRunePolicy.CodexIconFile == "necromancy_codex.png" &&
              BossRunePolicy.CodexNameZh == "死灵法典" &&
              BossRunePolicy.CodexNameEn == "Necromancy Codex" &&
              !string.IsNullOrWhiteSpace(BossRunePolicy.CodexDescZh) &&
              !string.IsNullOrWhiteSpace(BossRunePolicy.CodexDescEn),
              "T-023 Codex grant key, icon filename, and localized text constants match spec");
        string withLegacyTome = BossRunePolicy.AddGrant(ledger, "Hero A", BossRunePolicy.TomeGrantKey);
        Check(BossRunePolicy.ShouldGrantCodex("Hero A", "hero a", withLegacyTome, true, true) &&
              !BossRunePolicy.HasGrant(withLegacyTome, "Hero A", BossRunePolicy.CodexGrantKey),
              "@codex and @tome are isolated: a hero with @tome still qualifies for @codex");
        string withCodex = BossRunePolicy.AddGrant(withLegacyTome, "Hero A", BossRunePolicy.CodexGrantKey);
        Check(BossRunePolicy.HasGrant(withCodex, "hero a", BossRunePolicy.TomeGrantKey) &&
              BossRunePolicy.HasGrant(withCodex, "hero a", BossRunePolicy.CodexGrantKey) &&
              !BossRunePolicy.ShouldGrantCodex("Hero A", "hero a", withCodex, true, true) &&
              BossRunePolicy.RemoveGrant(withCodex, "HERO A", BossRunePolicy.CodexGrantKey) == withLegacyTome,
              "@codex does not re-grant once recorded and preserves @tome");
        Check(!BossRunePolicy.ShouldGrantCodex("", "Hero A", "", true, true) &&
              !BossRunePolicy.ShouldGrantCodex("Hero A", "Hero B", "", true, true) &&
              !BossRunePolicy.ShouldGrantCodex("Hero A", "Hero A", "", false, true) &&
              !BossRunePolicy.ShouldGrantCodex("Hero A", "Hero A", "", true, false) &&
              !BossRunePolicy.ShouldGrantLegacyTome("Hero A", "Hero A", "", true, true) &&
              BossRunePolicy.ShouldGrantLegacyTome("Hero A", "Hero A", "", false, true),
              "Codex grant decision requires target match, codex/runes ready, and suppresses legacy tome when codex is active");
        Check(BossRunePolicy.Parse("[{\"key\":\"@codex\",\"slot\":9,\"npc\":\"1\"}]", out var codexKeyErrors, out _).Length == 0 &&
              codexKeyErrors.Length == 1,
              "@codex is rejected as a rule JSON key");

        // T-030: the Codex in the fourth trial's final reward chest.
        Check(BossRunePolicy.FourthTrialPlaylistGuid == CrucibleUnlock.FourthTrialPolicy.PrivatePlaylistGuid &&
              BossRunePolicy.IsFourthTrial(CrucibleUnlock.FourthTrialPolicy.PrivatePlaylistGuid) &&
              !BossRunePolicy.IsFourthTrial(CrucibleUnlock.TrialRepairPolicy.PlaylistGuid) &&
              !BossRunePolicy.IsFourthTrial(CrucibleUnlock.FourthTrialPolicy.OriginalPlaylistGuid) &&
              !BossRunePolicy.IsFourthTrial(0),
              "T-030: the fourth trial is CrucibleUnlock's private Broken Vow playlist, not the second trial or the shipped fourth playlist");
        Check(BossRunePolicy.IsFinalRewardChest(new[] { 230378855340384223L }) &&
              BossRunePolicy.IsFinalRewardChest(new[] { 1L, BossRunePolicy.FinalRewardLootSource }) &&
              !BossRunePolicy.IsFinalRewardChest(new[] { 1L, 2L }) &&
              !BossRunePolicy.IsFinalRewardChest(new long[0]) &&
              !BossRunePolicy.IsFinalRewardChest(null),
              "T-030: only a chest whose loot sources include crucibleFinalRewardLootSourceData is the final reward chest");
        Check(BossRunePolicy.CodexChestGrantKey == "@codex-chest" &&
              BossRunePolicy.CodexChestGrantKey != BossRunePolicy.CodexGrantKey &&
              BossRunePolicy.CodexChestGrantKey != BossRunePolicy.TomeGrantKey &&
              BossRunePolicy.CodexChestDefault && !BossRunePolicy.CodexAutoGrantDefault,
              "T-030: chest grant has its own key; the chest is on and the straight-to-bag grant is off by default");
        Check(BossRunePolicy.ChestCodexDecision(true, "Hero A", "", true, true) == BossRunePolicy.ChestCodexPlacement.Place &&
              BossRunePolicy.ChestCodexDecision(true, "Hero A", withCodex, true, true) == BossRunePolicy.ChestCodexPlacement.Place,
              "T-030: a character with the older @codex / @tome grants still finds the Codex in the chest");
        string withChest = BossRunePolicy.AddGrant(withCodex, "Hero A", BossRunePolicy.CodexChestGrantKey);
        Check(BossRunePolicy.ChestCodexDecision(true, "hero a", withChest, true, true) == BossRunePolicy.ChestCodexPlacement.AlreadyTaken &&
              BossRunePolicy.ChestCodexDecision(true, "Hero B", withChest, true, true) == BossRunePolicy.ChestCodexPlacement.Place &&
              BossRunePolicy.HasGrant(withChest, "Hero A", BossRunePolicy.CodexGrantKey) &&
              BossRunePolicy.RemoveGrant(withChest, "HERO A", BossRunePolicy.CodexChestGrantKey) == withCodex,
              "T-030: once per character (case-insensitive); other characters and other grant keys are unaffected");
        Check(BossRunePolicy.ChestCodexDecision(false, "Hero A", "", true, true) == BossRunePolicy.ChestCodexPlacement.LootNotGenerated &&
              BossRunePolicy.ChestCodexDecision(true, "", "", true, true) == BossRunePolicy.ChestCodexPlacement.NoCharacter &&
              BossRunePolicy.ChestCodexDecision(true, "  ", "", true, true) == BossRunePolicy.ChestCodexPlacement.NoCharacter &&
              BossRunePolicy.ChestCodexDecision(true, "Hero A", "", false, true) == BossRunePolicy.ChestCodexPlacement.CodexNotReady &&
              BossRunePolicy.ChestCodexDecision(true, "Hero A", "", true, false) == BossRunePolicy.ChestCodexPlacement.RunesNotReady,
              "T-030: no Codex before the chest loot exists, without a character name, or before the Codex and its runes are ready");
        Check(BossRunePolicy.ChestCodexState(true, 1) == BossRunePolicy.ChestCodexOutcome.Waiting &&
              BossRunePolicy.ChestCodexState(true, 0) == BossRunePolicy.ChestCodexOutcome.Taken &&
              BossRunePolicy.ChestCodexState(false, 0) == BossRunePolicy.ChestCodexOutcome.LeftBehind &&
              BossRunePolicy.ChestCodexState(false, 1) == BossRunePolicy.ChestCodexOutcome.LeftBehind,
              "T-030: recorded only when the Codex has left a chest that still exists; a chest that is gone is not recorded");
        Check(BossRunePolicy.Parse("[{\"key\":\"@codex-chest\",\"slot\":9,\"npc\":\"1\"}]", out var chestKeyErrors, out _).Length == 0 &&
              chestKeyErrors.Length == 1,
              "T-030: @codex-chest is rejected as a rule JSON key");
        Check(NecromancyPolicy.Hooks.Count(h => h.Type == "Il2CppQuantum.LinkedContainerData" && h.Method == "Interact" &&
                  h.Return == "Il2CppQuantum.ActionData" &&
                  h.Args.SequenceEqual(new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef" })) == 1,
              "T-030: the chest hook is declared once in the hook table");
        Check(NecromancyPolicy.IsDuplicateRaiseMinionAction(NecromancyPolicy.RaiseMinionAction) &&
              !NecromancyPolicy.IsDuplicateRaiseMinionAction(NecromancyPolicy.ReviveAction) &&
              !NecromancyPolicy.IsDuplicateRaiseMinionAction(0),
              "T-064: only RaiseMinionAction triggers duplicate ActionView deduplication");
        Check(NecromancyPolicy.Hooks.Count(h => h.Type == "Il2CppMoon.Forsaken.EntityView" && h.Method == "RegisterActionView" &&
                  h.Return == "Void" && h.Args.SequenceEqual(new[] { "Il2CppMoon.Forsaken.ActionView" })) == 1 &&
              NecromancyPolicy.Hooks.Count(h => h.Type == "Il2CppMoon.Forsaken.HeroItemView" && h.Method == "RegisterActionView" &&
                  h.Return == "Void" && h.Args.SequenceEqual(new[] { "Il2CppMoon.Forsaken.ActionView" })) == 1,
              "T-064: EntityView and HeroItemView RegisterActionView hooks declared in the hook table");

        const long M = 65536;
        Check(!NecromancyPolicy.IsSinkCorrectionCandidate(M) && !NecromancyPolicy.IsSinkCorrectionCandidate(-3 * M) &&
              NecromancyPolicy.IsSinkCorrectionCandidate(M + 1) && NecromancyPolicy.IsSinkCorrectionCandidate(2 * M),
              "T-037: only minions more than 1 m below their owner are checked for sinking");
        Check(NecromancyPolicy.SinkCorrectionProbeStart(2 * M) == 3 * M && NecromancyPolicy.SinkCorrectionProbeStart(3 * M / 2) == 5 * M / 2 &&
              NecromancyPolicy.SinkCorrectionProbeStart(10 * M) == 3 * M,
              "T-037: the sink probe starts 1 m above the owner's height, at most 3 m above the minion");
        Check(NecromancyPolicy.IsSinkCorrectionRise(2 * M, 2 * M) && NecromancyPolicy.IsSinkCorrectionRise(3 * M, 2 * M) &&
              !NecromancyPolicy.IsSinkCorrectionRise(3 * M + 1, 2 * M) && !NecromancyPolicy.IsSinkCorrectionRise(NecromancyPolicy.SinkFeetProbeStart, 2 * M) &&
              !NecromancyPolicy.IsSinkCorrectionRise(-M, 2 * M),
              "T-037: a lift goes up past the feet probe and never above 1 m over the owner");

        // T-076: minion ground-rise transition (reversed Crucible descent curve + melt pool timing + sim guard).
        Check(Before(MethodSource("MinionGroundRise.cs", "void TickMinionGroundRiseSim("),
            "CoopSkips(f, CoopFeature.GroundRiseSim", "damage->IgnoreDamage ="), "T-106: gate before writing rise immunity");
        string restore = MethodSource("MinionGroundRise.cs", "void RestoreSimRise(");
        Check(restore.Contains("var host = active.AiHost;") && restore.Contains("GetPointer(host, _entranceAiIndex)") && !restore.Contains("FindEntranceAi("),
            "T-106: restore only the AI component on the recorded host");
        Check(MethodSource("NecromancyMod.cs", "void VisualError(").Contains("StopGroundRiseVisuals();") &&
              MethodSource("NecromancyMod.cs", "void Error(").Contains("StopGroundRiseVisuals();"),
            "T-106: visual and global cutoffs both retire ground-rise visuals");
        Check(Before(MethodSource("NecromancyMod.cs", "void AfterGestureCommand("),
            "CoopSkips(__0, CoopFeature.GestureReaction", "LastReaction.TryGetValue"), "T-106: gate before reading the local cooldown");
        Check(MethodSource("CoopSync.cs", "string CoopConfigDigest()").Contains("CoopSyncPolicy.RiseSettings(_riseEnabled, _risePauseAi, _riseDurationSeconds)"),
            "T-106: runtime config digest uses rise settings");
        {
            var rises = new Dictionary<ulong, int> { [7] = 1, [8] = 2 };
            var pools = new List<int> { 3, 4 };
            var visited = new List<int>();
            void Clean(int id) { visited.Add(id); if (id == 1 || id == 3) throw new InvalidOperationException(); }
            MinionGroundRisePolicy.ClearActiveVisuals(rises, pools, Clean, Clean);
            Check(rises.Count == 0 && pools.Count == 0 && visited.OrderBy(x => x).SequenceEqual(new[] { 1, 2, 3, 4 }),
                "T-106: visual cutoff attempts every offset and pool, clears both tables despite cleanup errors");
        }
        Check(MinionGroundRisePolicy.DefaultEnabled && MinionGroundRisePolicy.DefaultPauseAi &&
              Math.Abs(MinionGroundRisePolicy.DefaultDurationSeconds - 1.2f) < 1e-6f &&
              MinionGroundRisePolicy.ParseVfxMode(MinionGroundRisePolicy.DefaultVfxModeText) == MinionRiseVfxMode.Ghost &&
              MinionGroundRisePolicy.ParseVfxMode("ORIGINAL") == MinionRiseVfxMode.Original &&
              MinionGroundRisePolicy.ParseVfxMode("cerim") == MinionRiseVfxMode.Original &&
              MinionGroundRisePolicy.ParseVfxMode("off") == MinionRiseVfxMode.Off &&
              MinionGroundRisePolicy.ParseVfxMode("unknown") == MinionRiseVfxMode.Ghost &&
              MinionGroundRisePolicy.ParseVfxMode(null) == MinionRiseVfxMode.Ghost,
              "T-076: ground-rise defaults and VFX mode parsing");
        Check(Math.Abs(MinionGroundRisePolicy.ClampDuration(0.1f) - MinionGroundRisePolicy.MinDurationSeconds) < 1e-6f &&
              Math.Abs(MinionGroundRisePolicy.ClampDuration(99f) - MinionGroundRisePolicy.MaxDurationSeconds) < 1e-6f &&
              Math.Abs(MinionGroundRisePolicy.ClampDuration(float.NaN) - MinionGroundRisePolicy.DefaultDurationSeconds) < 1e-6f &&
              Math.Abs(MinionGroundRisePolicy.ClampDuration(1.8f) - 1.8f) < 1e-6f &&
              MinionGroundRisePolicy.DurationRaw(1.2f) == (long)Math.Round(1.2 * 65536.0),
              "T-076: duration clamping rejects out-of-range and NaN inputs");
        Check(MinionGroundRisePolicy.ShouldRiseFromGround(true, false) &&
              !MinionGroundRisePolicy.ShouldRiseFromGround(true, true) &&
              !MinionGroundRisePolicy.ShouldRiseFromGround(false, false),
              "T-076: ground-rise skips minions with an active custom boss entrance or when disabled");
        Check(Math.Abs(MinionGroundRisePolicy.ComputeStartDepth(1.8) - 2.1) < 1e-9 &&
              Math.Abs(MinionGroundRisePolicy.ComputeStartDepth(0.4) - MinionGroundRisePolicy.MinDepth) < 1e-9 &&
              Math.Abs(MinionGroundRisePolicy.ComputeStartDepth(8.0) - MinionGroundRisePolicy.MaxDepth) < 1e-9 &&
              Math.Abs(MinionGroundRisePolicy.ComputeStartDepth(0.0) - MinionGroundRisePolicy.DefaultDepth) < 1e-9 &&
              Math.Abs(MinionGroundRisePolicy.ComputeStartDepth(double.NaN) - MinionGroundRisePolicy.DefaultDepth) < 1e-9,
              "T-076: dynamic start depth clamps measured height and falls back to 2.4 m on missing bounds");
        Check(Math.Abs(MinionGroundRisePolicy.EvaluateOffsetY(0.0, 1.2, 2.5) + 2.5f) < 1e-5f &&
              Math.Abs(MinionGroundRisePolicy.EvaluateOffsetY(-0.5, 1.2, 2.5) + 2.5f) < 1e-5f &&
              MinionGroundRisePolicy.EvaluateOffsetY(1.2, 1.2, 2.5) == 0f &&
              MinionGroundRisePolicy.EvaluateOffsetY(5.0, 1.2, 2.5) == 0f &&
              MinionGroundRisePolicy.EvaluateOffsetY(0.5, 0.0, 2.5) == 0f,
              "T-076: rise curve endpoints start at -startDepth and settle cleanly at 0");
        {
            double prev = -3.0;
            bool monotonic = true;
            for (int i = 1; i <= 24; ++i)
            {
                float y = MinionGroundRisePolicy.EvaluateOffsetY(i * 0.05, 1.2, 3.0);
                if (y <= prev || y > 0f) { monotonic = false; break; }
                prev = y;
            }
            float y0 = MinionGroundRisePolicy.EvaluateOffsetY(0.0, 1.2, 3.0);
            float yQuarter = MinionGroundRisePolicy.EvaluateOffsetY(0.3, 1.2, 3.0);
            float yThreeQuarter = MinionGroundRisePolicy.EvaluateOffsetY(0.9, 1.2, 3.0);
            float yEnd = MinionGroundRisePolicy.EvaluateOffsetY(1.2, 1.2, 3.0);
            Check(monotonic && (yQuarter - y0) > (yEnd - yThreeQuarter),
                  "T-076: reversed Crucible curve rises monotonically without overshoot and decelerates into landing");
        }
        {
            var s0 = MinionGroundRisePolicy.EvaluateMeltPool(0.0, 1.2);
            var sPeak = MinionGroundRisePolicy.EvaluateMeltPool(0.3, 1.2);
            var sTail = MinionGroundRisePolicy.EvaluateMeltPool(1.6, 1.2);
            var sDone = MinionGroundRisePolicy.EvaluateMeltPool(2.05, 1.2);
            Check(s0.PoolAlpha == 0f && s0.GlowAlpha == 0f && !s0.Finished &&
                  sPeak.PoolAlpha == 1f && sPeak.GlowAlpha > 0f && sPeak.GlowIntensity > 0f && !sPeak.Finished &&
                  sTail.PoolAlpha > 0f && sTail.PoolAlpha < 1f && sTail.GlowAlpha == 0f && !sTail.Finished &&
                  sDone.PoolAlpha == 0f && sDone.GlowAlpha == 0f && sDone.Finished,
                  "T-076: melt pool fades in, sustains glow/pool during rise, fades out cleanly after landing");
        }
        {
            var run = new MinionRiseSimRun(10L << 16, MinionGroundRisePolicy.DurationRaw(1.2f));
            Check(!run.ShouldFinish(10L << 16, true, out _) &&
                  !run.ShouldFinish((10L << 16) + 30000, true, out _) &&
                  run.ShouldFinish((10L << 16) + MinionGroundRisePolicy.DurationRaw(1.2f), true, out var rDone) && rDone == "done" &&
                  run.ShouldFinish((10L << 16) + 100, false, out var rGone) && rGone == "minion gone" &&
                  run.ShouldFinish((10L << 16) - 1, true, out var rBack) && rBack == "clock went backwards",
                  "T-076: sim rise run finishes deterministically at duration or early exit on death/rollback");
        }

        string summon = MethodSource("NecromancyMod.cs", "void ApplySummon(");
        Check(Before(summon, "CoopSkips(f, CoopFeature.SummonNpcReplacement", "GetAsset(") &&
              Before(summon, "CoopSkips(f, CoopFeature.SummonNpcReplacement", "d.MinionNpcData ="),
            "T-118: safe mode skips the peer-local asset load and summon write");
        Check(summon.Split("SummonWritten[d.Pointer]").Length == 2 &&
              Before(summon, "d.MaxActiveMinions = max;", "SummonWritten[d.Pointer]"),
            "T-118: failed summon asset loads are not cached; only successful writes are");
        string worldReset = MethodSource("NecromancyMod.cs", "void AfterCreateSystems(");
        Check(Before(worldReset, "ResetSummonOverrides();", "ResetCoopSession();") &&
              Before(MethodSource("NecromancyMod.cs", "void ResetSummonOverrides("), "if (data.MinionNpcData.Id.Value == written.Npc)", "data.MinionNpcData = written.OriginalNpc;"),
            "T-118: undo old summon overrides before deciding the next co-op session");
        Check(new[] { "_bossNavFailed", "_spacingFailed", "_assistFailed", "_bossFollowTeleportFailed", "_bossIdleFollowFailed",
                      "_followDiagnosticsFailed", "_minionLandingFailed", "_sinkFailed", "_sinkCorrectionFailed",
                      "_stuckHoldOff", "_assistHealthOff", "_rosterOff" }.All(flag => worldReset.Contains(flag + " = false;")),
            "T-118: each simulation feature starts the new world without its old runtime latch");
        string simRiseReset = MethodSource("MinionGroundRise.cs", "void ResetMinionGroundRiseSim(");
        Check(simRiseReset.Contains("_riseImmunityFailed = false;") && simRiseReset.Contains("_riseAiPauseFailed = false;") &&
              MethodSource("MinionGroundRise.cs", "void ResetMinionGroundRiseVisuals(").Contains("_riseSoundFailed = false;"),
            "T-118: new worlds retry rise simulation and sound after a runtime failure");
        string bossViewsSource = File.ReadAllText(Path.Combine(NecromancySourceDir(), "BossRuneViews.cs"));
        string bossCodexSource = File.ReadAllText(Path.Combine(NecromancySourceDir(), "BossCodex.cs"));
        Check(!bossViewsSource.Contains("m_allAssets", StringComparison.Ordinal) &&
              !bossCodexSource.Contains("m_allAssets", StringComparison.Ordinal),
            "T-163: BossRuneViews and BossCodex never put dynamic assets into static ctx.m_allAssets");
        string registerBossView = MethodSource("BossRuneViews.cs", "bool RegisterBossView(");
        string pumpCodexView = MethodSource("BossCodex.cs", "void PumpBossCodexView(");
        string pumpViews = MethodSource("BossRuneViews.cs", "void PumpBossViews(");
        Check(registerBossView.Contains("ResolverViews.Insert(view.Rows, ctx, i, rune.Item, view.Item)") &&
              registerBossView.Contains("ResolverViews.Insert(view.Rows, ctx, a, rune.Action, view.Action)") &&
              pumpCodexView.Contains("Releases.CanInsert(ctx, codexGuid)") &&
              pumpCodexView.Contains("ResolverViews.Insert(codexView.Rows, ctx, codexGuid, codex.Item, cloned)"),
            "T-163: Boss runes and Codex register views through ResolverViews/ViewOwnership without m_allAssets");
        Check(Before(pumpViews, "Releases.LiveStorage()", "RetireBossViews()") &&
              Before(pumpViews, "RetireBossViews()", "Releases.CanInsert(ctx, BossGuid(id))"),
            "T-163: PumpBossViews binds to live verified storage and retires stale views before Session 2 inserts");
        string retireViews = MethodSource("BossRuneViews.cs", "void RetireBossViews(");
        Check(new[] { "_bossOrderFailed", "_bossNameFailed", "_bossCodexViewFailed" }.All(flag => retireViews.Contains(flag + " = false;")) &&
              retireViews.Contains("QueueRelease(view);") && retireViews.Contains("RemoveBossCodexView();"),
            "T-118/T-163: retiring boss views re-arms item sort, names and codex lookup and queues ownership release");
        Check(MethodSource("NecromancyMod.cs", "void OnInitializeMelon(").Contains("Releases.Bind(\"Necromancy\"") &&
              MethodSource("NecromancyMod.cs", "void OnDeinitializeMelon(").Contains("RetireBossViews();") &&
              MethodSource("NecromancyMod.cs", "void OnDeinitializeMelon(").Contains("Releases.Finish();") &&
              MethodSource("NecromancyMod.cs", "void OnUpdate(").Contains("if (_bossEnabled) PumpBossViews();"),
            "T-163: NecromancyMod binds ResolverViews, drains/retires views even after cutoff, and finishes on deinit");
        string installBoss = MethodSource("BossRunes.cs", "void InstallBossRunes(");
        string beforeContentInit = MethodSource("BossRunes.cs", "void BeforeBossContentInit(");
        string stockEleanor = MethodSource("BossRunes.cs", "void StockEleanor(");
        Check(Before(worldReset, "RetireBossShopStock();", "if (!_enabled) return;") &&
              installBoss.Contains("nameof(BeforeBossContentInit)") &&
              installBoss.Contains("HarmonyLib.Priority.Last") &&
              beforeContentInit.Contains("RetireBossShopStock();") &&
              beforeContentInit.Contains("StripEleanorBossRows(__0);") &&
              !beforeContentInit.Contains("if (!_enabled)") &&
              stockEleanor.Contains("BossShopStock.Add((table, added));"),
            "T-163: dynamic Boss rune rows in Eleanor's static VendorTableData are retired on world reset and stripped before ValidateAssets");
        {
            Check(ViewOwnership.LoadDecision(true, true, false, false) == WrapperLoad.Wait &&
                  ViewOwnership.LoadDecision(false, true, false, false) == WrapperLoad.ReplaceNull &&
                  ViewOwnership.LoadDecision(false, true, true, false) == WrapperLoad.Foreign &&
                  ViewOwnership.LoadDecision(false, false, false, true) == WrapperLoad.Foreign &&
                  ViewOwnership.LoadDecision(false, false, false, false) == WrapperLoad.Insert,
                "T-163: ViewOwnership LoadDecision waits in-flight, recovers cached null, protects foreign/asset collisions");
            Check(ViewOwnership.RetryDelay(0) == 100 && ViewOwnership.RetryDelay(20) == 30000,
                "T-163: ViewOwnership RetryDelay backoff is bounded");
            var oldTable = new Dictionary<int, int>();
            var newTable = new Dictionary<int, int>();
            var ownerA = new ViewOwnership();
            ownerA.Keys.Add(((IntPtr)1, 42));
            Check(ownerA.Conflicts((IntPtr)1, 42) && !ownerA.Conflicts((IntPtr)2, 42) && !ownerA.Conflicts((IntPtr)1, 43),
                "T-163: ViewOwnership pending release conflicts only on matching (resolver, guid)");
            bool blockRemove = true;
            ownerA.Insert(() => oldTable.Add(1, 10), () => oldTable.TryGetValue(1, out int v) && v == 10, () => oldTable.Remove(1));
            ownerA.Insert(() => oldTable.Add(2, 20), () => oldTable.TryGetValue(2, out int v) && v == 20, () => { if (!blockRemove) oldTable.Remove(2); });
            Check(!ownerA.Release(_ => { }) && ownerA.Count == 1 && !oldTable.ContainsKey(1) && oldTable[2] == 20,
                "T-163: failed removal stays queued while succeeded entries release");
            blockRemove = false;
            Check(ownerA.Release(_ => { }) && ownerA.Count == 0 && !oldTable.ContainsKey(2),
                "T-163: queued removal succeeds on retry");
            var ownerB = new ViewOwnership();
            ownerB.Insert(() => newTable.Add(1, 11), () => newTable.TryGetValue(1, out int v) && v == 11, () => newTable.Remove(1));
            newTable[1] = 99;
            Check(ownerB.Release(_ => { }) && newTable[1] == 99,
                "T-163: foreign replacement is never removed by stale owner");
        }
        string targetValid = MethodSource("NecromancyMod.cs", "bool BeforeTargetStillValid(");
        Check(Before(targetValid, "if (!_enabled) return true;", "BossTargetSuppressed.") &&
              Before(targetValid, "if (!_enabled) return true;", "AssistRetarget."),
            "T-118: disabled target-validation prefix lets the native check run");
        Check(MethodSource("NecromancyMod.cs", "void Error(").Contains("DisableSimulation();") &&
              MethodSource("NecromancyMod.cs", "void OnDeinitializeMelon(").Contains("DisableSimulation();") &&
              Before(MethodSource("NecromancyMod.cs", "void DisableSimulation("), "_enabled = false;", "BossTargetSuppressed.Clear();"),
            "T-118: runtime cutoff and deinitialization drain the target suppression table");

        string endOfFrame = MethodSource("NecromancyMod.cs", "void AfterEndOfFrame(");
        Check(Before(endOfFrame, "if (!_enabled)", "RestoreEntrancesAfterCutoff(__0);") &&
              Before(endOfFrame, "RestoreEntrancesAfterCutoff(__0);", "EnsureEnabled(__0);"),
            "T-142: after the simulation cutoff the end-of-frame tick still undoes Boss entrance guards");
        string entranceCutoff = MethodSource("BossEntrance.cs", "void RestoreEntrancesAfterCutoff(");
        Check(Before(entranceCutoff, "RestoreEntrance(f, active);", "session.Entrances.Clear();") &&
              entranceCutoff.Contains("restored entrance overrides"),
            "T-142: the cutoff restore puts back each entrance guard before dropping the entrances");
        string damageHooks = MethodSource("MinionDamage.cs", "byte BeforeResolveRaisedDamage(") +
                             MethodSource("MinionDamage.cs", "byte BeforeRaisedProjectileImpact(") +
                             MethodSource("MinionDamage.cs", "void RememberRaisedDamageSource(");
        string damageBreaker = MethodSource("MinionDamage.cs", "void DamageError(");
        Check(damageHooks.Contains("DamageError(\"minion-damage-resolve\"") && damageHooks.Contains("DamageError(\"minion-projectile-impact\"") &&
              damageHooks.Contains("DamageError(\"remember-raised-source\"") && !damageHooks.Replace("DamageError(", "").Contains("Error(") &&
              damageBreaker.Contains("_damageProtectionActive = false;") && !damageBreaker.Contains("DisableSimulation"),
            "T-142: damage hook failures use their own budget and turn off only damage protection");
        Check(!MethodSource("NecromancyMod.cs", "void ResetSummonOverrides(").Contains("Error(\""),
            "T-142: a summon reset failure is logged without spending the simulation budget");
        Check(new[] { "ResetWorldBreakers();", "ResetCoopSession();", "_bossSession = null;", "FollowStartRestore.Clear();", "Minions.Clear();",
                      "MinionBirth.Clear();", "_rosterOff = false;" }.All(step => Before(worldReset, step, "if (!_enabled) return;")),
            "T-142: a new world clears session state even while the simulation is cut off");
        string breakers = MethodSource("NecromancyMod.cs", "void ResetWorldBreakers(");
        Check(new[] { "ref _errors, 0", "ref _visualErrors, 0", "ref _riseVisualsStopped, 0", "_visualsDisabled = false;", "ResetDamageBreaker();",
                      "RequestVisualRestore(" }.All(text => breakers.Contains(text)) && !breakers.Contains("_enabled = true"),
            "T-142: a new world resets the error budgets and visual latches but keeps the simulation cutoff");
        string restorePass = MethodSource("NecromancyMod.cs", "void RunPendingVisualRestore(");
        Check(Before(MethodSource("NecromancyMod.cs", "void VisualError("), "_visualsDisabled = true;", "RequestVisualRestore(") &&
              restorePass.Contains("RemoveAddedEffect(") && restorePass.Contains("RestoreMinionLook(") &&
              Before(MethodSource("NecromancyMod.cs", "void OnUpdate("), "RunPendingVisualRestore();", "EnsureMinionVisuals();"),
            "T-142: the visual cutoff restores applied looks once, on the main thread, with the existing helpers");
        Check(MethodSource("NecromancyMod.cs", "void OnUpdate(").Contains("catch (Exception e) { Write(\"grant save ERROR "),
            "T-142: the character grant save cannot throw out of OnUpdate");
        string tickRise = MethodSource("MinionGroundRise.cs", "void TickMinionGroundRiseSim(");
        int riseSkip = tickRise.IndexOf("CoopFeature.GroundRiseSim", StringComparison.Ordinal);
        int riseOff = tickRise.IndexOf("if (!_enabled)", StringComparison.Ordinal);
        Check(riseSkip >= 0 && riseOff > riseSkip && tickRise[riseSkip..riseOff].Contains("RestoreActiveSimRises(f);"),
            "T-142: an unreadable offline flag also ends the rises in progress");

        Check(BossRunePolicy.EmbeddedIconResourceName("darak.png") == "Necromancy.Icons.darak.png" &&
              BossRunePolicy.EmbeddedIconResourceName("") == null &&
              BossRunePolicy.EmbeddedIconResourceName(" ") == null,
            "T-169: embedded icon resource name helper formats valid filenames and rejects blanks");
        {
            string necroDir = NecromancySourceDir();
            string csproj = File.ReadAllText(Path.Combine(necroDir, "../CrucibleUnlock/CrucibleUnlock.csproj"));
            Check(csproj.Contains("<EmbeddedResource Include=\"..\\Necromancy\\Icons\\*.png\" LogicalName=\"Necromancy.Icons.%(Filename)%(Extension)\" />", StringComparison.Ordinal),
                "T-169: CrucibleUnlock.csproj embeds Necromancy Icons/*.png as manifest resources");

            var expectedIcons = defaults.Select(r => r.Icon).Append(BossRunePolicy.CodexIconFile).Distinct().ToArray();
            bool allValid512Rgba = expectedIcons.Length == 22 && expectedIcons.All(file => IsValid512RgbaPng(Path.Combine(necroDir, "Icons", file)));
            Check(allValid512Rgba, "T-169: all 21 Boss rune PNGs plus Codex PNG exist in src/Necromancy/Icons as 512x512 RGBA");

            string loadBossIcon = MethodSource("BossRuneViews.cs", "Sprite LoadBossIcon(");
            Check(Before(loadBossIcon, "File.Exists(path)", "GetManifestResourceStream(resourceName)"),
                "T-169: LoadBossIcon prefers disk override before falling back to embedded resource");
        }

        Console.WriteLine($"{_tests - _failures}/{_tests} boss rune checks passed.");
        return _failures == 0 ? 0 : 1;
    }

    private static string NecromancySourceDir([CallerFilePath] string testFile = "") =>
        Path.Combine(Path.GetDirectoryName(testFile), "../../src/Necromancy");

    private static bool IsValid512RgbaPng(string path)
    {
        if (!File.Exists(path)) return false;
        byte[] header = new byte[26];
        using var fs = File.OpenRead(path);
        if (fs.Read(header, 0, header.Length) < header.Length) return false;
        byte[] sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        if (!header.AsSpan(0, 8).SequenceEqual(sig)) return false;
        if (header[12] != 'I' || header[13] != 'H' || header[14] != 'D' || header[15] != 'R') return false;
        int width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
        int height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
        byte colorType = header[25];
        return width == 512 && height == 512 && colorType == 6;
    }

    private static bool SameEntrance(BossEntrance a, BossEntrance b) => a == null || b == null ? a == b :
        (a with { MinionActions = b.MinionActions }) == b && a.MinionActions.SequenceEqual(b.MinionActions);

    private static void Check(bool ok, string label)
    {
        ++_tests;
        if (!ok) ++_failures;
        Console.WriteLine((ok ? "PASS: " : "FAIL: ") + label);
    }
}
