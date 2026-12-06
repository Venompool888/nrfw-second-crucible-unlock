using System;
using System.Linq;
using Necromancy;

// T-014 layer-1 tests: reaction-table parsing, matching priority, cooldown and pick. No game assemblies.
internal static class Program
{
    private static int _failures, _tests;

    private const long Bestial = 2126111680215882670;   // bestialPowerGestureData
    private const long Fisticuffs = 1770795828947168763; // fisticuffsGestureData
    private const long DelayedAoe = 4386907888524794362;
    private const long OverheadAoe = 1578638975510328898;
    private const long JumpSlam = 2630019745959013014;
    private const long Boss = NecromancyPolicy.WarrickBossNpc, Giant = NecromancyPolicy.WarrickEnemyNpc, Wildling = NecromancyPolicy.WildlingSwordNpc;

    private static int Main()
    {
        // ---- default table keeps T-012 ----
        Run("default JSON: T-012's Warrick rule first, then T-024's Boss rules and T-139's Broken Vow Salute", () =>
        {
            var t = Parse(GestureReactions.DefaultJson(Bestial, DelayedAoe));
            Equal(0, t.Errors.Length);
            Equal(64, t.Rules.Length);   // Warrick 3 + Echo Knight 3 + 19 Bosses x 3 + Broken Vow Salute 1
            Equal(t.Rules.Length, t.Rules.Select(x => x.Name).Distinct().Count());
            foreach (long g in new[] { Bestial, Fisticuffs, 2294983198120055393L })
                Equal(21, t.Rules.Count(x => x.Gesture == g));
            Equal(1, t.Rules.Count(x => x.Gesture == GestureReactions.SaluteGesture));
            Assert(t.Rules.All(x => x.Actions.Length >= 1 && !x.Any && x.Tiers.Length == 0 && x.Npcs.Length >= 1), "every rule names NPCs and has a move");
            var echo = GestureReactions.Match(t, Fisticuffs, 790324362694538264, null, "Boss");
            Assert(echo != null && echo.Pick == ReactionPick.Cycle &&
                   echo.Actions.SequenceEqual(new[] { 2908228002438339425L, 2814110073010214213L, 2209306885487320688L }), "Echo Knight fisticuffs cycle from T-014 playtest");
            Equal(2653262915339319819L, GestureReactions.Match(t, 2294983198120055393, 790324362694538264, null, "Boss")?.Actions[0] ?? 0);
            Equal(2599707175916694820L, GestureReactions.Match(t, 2294983198120055393, Boss, null, "Boss")?.Actions[0] ?? 0);
            Equal(GestureReactions.ExecutionerShieldDetachAction,
                GestureReactions.Match(t, GestureReactions.SaluteGesture, GestureReactions.ExecutionerNpc, null, "Boss")?.Actions[0] ?? 0);
            Assert(GestureReactions.Match(t, GestureReactions.SaluteGesture, Boss, null, "Boss") == null, "Warrick still ignores salute");
            Assert(GestureReactions.Match(t, Bestial, Wildling, null, "Normal") == null, "ordinary minions still have no rule");
            var r = t.Rules[0];
            Assert(r.Npcs.SequenceEqual(new[] { Boss, Giant }), "who should be both Warrick GUIDs");
            Equal(Bestial, r.Gesture);
            Assert(r.Actions.SequenceEqual(new[] { DelayedAoe }), "action");
            Equal(ReactionPick.First, r.Pick);
            Equal(3, r.CooldownSeconds);
            Assert(!r.Any && r.Tiers.Length == 0 && r.Profiles.Length == 0, "no wider who keys");
        });
        Run("default JSON and built-in default behave the same for every minion and gesture", () =>
        {
            var file = Parse(GestureReactions.DefaultJson(Bestial, DelayedAoe));
            var builtIn = GestureReactions.Default(Bestial, DelayedAoe);
            foreach (long g in new[] { Bestial, Fisticuffs, 0L })
                foreach (long npc in new[] { Boss, Giant, Wildling, 0L })
                    foreach (string tier in new[] { "Boss", "Giant", "Normal", "" })
                    {
                        var a = GestureReactions.Match(file, g, npc, null, tier);
                        var b = GestureReactions.Match(builtIn, g, npc, null, tier);
                        Assert((a == null) == (b == null) && (a == null || a.Actions.SequenceEqual(b.Actions)), $"g={g} npc={npc} tier={tier}");
                    }
        });
        Run("default rules: Warrick reacts to the three gestures; the wildling never does", () =>
        {
            var t = GestureReactions.Default(Bestial, DelayedAoe);
            Assert(GestureReactions.Match(t, Bestial, Boss, null, "Boss")?.Actions.SequenceEqual(new[] { DelayedAoe }) == true, "boss Warrick");
            Assert(GestureReactions.Match(t, Bestial, Giant, null, "Giant") != null, "giant Warrick");
            Assert(GestureReactions.Match(t, Bestial, Wildling, null, "Boss") == null, "wildling with a boss tier still has no rule");
            Assert(GestureReactions.Match(t, Fisticuffs, Boss, null, "Boss")?.Actions.SequenceEqual(new[] { OverheadAoe }) == true, "fisticuffs");
            Assert(GestureReactions.Match(t, 0, Boss, null, "Boss") == null, "zero gesture");
            Assert(GestureReactions.Match(t, GestureReactions.SaluteGesture, Boss, null, "Boss") == null, "salute has no rule for Warrick");
            Assert(t.HasGesture(Bestial) && t.HasGesture(Fisticuffs) && t.HasGesture(GestureReactions.SaluteGesture) &&
                   !t.HasGesture(3115933807331107955L) && !t.HasGesture(0), "HasGesture");
        });
        Run("T-139 Broken Vow shield toggle and missing-default supplementation", () =>
        {
            Equal(GestureReactions.ExecutionerShieldDetachAction,
                GestureReactions.ResolveExecutionerShieldAction(GestureReactions.ExecutionerShieldDetachAction, false));
            Equal(GestureReactions.ExecutionerShieldAttachAction,
                GestureReactions.ResolveExecutionerShieldAction(GestureReactions.ExecutionerShieldDetachAction, true));
            Equal(DelayedAoe, GestureReactions.ResolveExecutionerShieldAction(DelayedAoe, true));

            var defaults = Parse(GestureReactions.DefaultJson(Bestial, DelayedAoe));
            var empty = GestureReactions.WithMissingDefaults(Parse(@"{ ""rules"": [] }"), defaults, out string[] emptyAdded);
            Equal(0, empty.Rules.Length);
            Equal(0, emptyAdded.Length);

            var legacy = Parse(@"{ ""rules"": [ { ""name"": ""warrick-bestial-power"", ""who"": [""2680182020363611965""], ""gesture"": ""2126111680215882670"", ""action"": ""4386907888524794362"" } ] }");
            var merged = GestureReactions.WithMissingDefaults(legacy, defaults, out string[] added);
            Equal(64, merged.Rules.Length);
            Assert(added.Contains("executioner-salute-shield-detach"), "supplements salute rule for older files");
            Equal(GestureReactions.ExecutionerShieldDetachAction,
                GestureReactions.Match(merged, GestureReactions.SaluteGesture, GestureReactions.ExecutionerNpc, null, "Boss").Actions[0]);

            var custom = Parse(@"{ ""rules"": [ { ""name"": ""custom-exec-salute"", ""who"": ""1859337488004007071"", ""gesture"": ""1098964258206622719"", ""action"": ""123"" } ] }");
            var kept = GestureReactions.WithMissingDefaults(custom, defaults, out string[] keptAdded);
            Equal(123L, GestureReactions.Match(kept, GestureReactions.SaluteGesture, GestureReactions.ExecutionerNpc, null, "Boss").Actions[0]);
            Assert(!keptAdded.Contains("executioner-salute-shield-detach"), "custom rule for same NPC+gesture is not overridden");
        });
        Run("seed GUIDs come from roar_gesture/roar_action, keywords and junk fall back to T-012 defaults", () =>
        {
            Equal(123L, GestureReactions.SeedGuid(" 123 ", NecromancyPolicy.DefaultRoarGesture));
            Equal(Bestial, GestureReactions.SeedGuid("roar", NecromancyPolicy.DefaultRoarGesture));
            Equal(Bestial, GestureReactions.SeedGuid("", NecromancyPolicy.DefaultRoarGesture));
            Equal(DelayedAoe, GestureReactions.SeedGuid("-5", NecromancyPolicy.DefaultRoarAction));
            Equal(DelayedAoe, GestureReactions.SeedGuid(null, NecromancyPolicy.DefaultRoarAction));
        });

        // ---- matching priority ----
        const string Layered = @"{ ""rules"": [
            { ""who"": ""*"",              ""gesture"": ""2126111680215882670"", ""action"": ""1"" },
            { ""who"": ""tier:boss"",      ""gesture"": ""2126111680215882670"", ""action"": ""2"" },
            { ""who"": ""profile:warrick"", ""gesture"": ""2126111680215882670"", ""action"": ""3"" },
            { ""who"": ""2680182020363611965"", ""gesture"": ""2126111680215882670"", ""action"": ""4"" },
            { ""who"": ""2598229157892424643"", ""gesture"": ""1770795828947168763"", ""action"": ""5"" }
        ] }";
        Run("most specific key wins regardless of file order: NPC GUID > profile > tier > *", () =>
        {
            var t = Parse(Layered);
            Equal(4L, GestureReactions.Match(t, Bestial, Boss, "warrick", "Boss").Actions[0]);
            Equal(3L, GestureReactions.Match(t, Bestial, Giant, "warrick", "Boss").Actions[0]);
            Equal(2L, GestureReactions.Match(t, Bestial, Giant, null, "BOSS").Actions[0]);
            Equal(1L, GestureReactions.Match(t, Bestial, Giant, null, "Giant").Actions[0]);
            Equal(1L, GestureReactions.Match(t, Bestial, 0, null, "").Actions[0]);
        });
        Run("different gestures pick different rules for the same minion", () =>
        {
            var t = Parse(Layered);
            Equal(5L, GestureReactions.Match(t, Fisticuffs, Wildling, null, "Normal").Actions[0]);
            Equal(1L, GestureReactions.Match(t, Bestial, Wildling, null, "Normal").Actions[0]);
            Assert(GestureReactions.Match(t, Fisticuffs, Boss, null, "Boss") == null, "fisticuffs only for the wildling");
        });
        Run("equal specificity: the earlier rule wins", () =>
        {
            var t = Parse(@"{ ""rules"": [
                { ""who"": ""tier:boss"", ""gesture"": 2126111680215882670, ""action"": ""7"" },
                { ""who"": ""tier:boss"", ""gesture"": 2126111680215882670, ""action"": ""8"" } ] }");
            Equal(7L, GestureReactions.Match(t, Bestial, Boss, null, "Boss").Actions[0]);
        });
        Run("a who list mixes keys; each minion uses its most specific one", () =>
        {
            var t = Parse(@"{ ""rules"": [
                { ""who"": [""tier:elite"", ""2598229157892424643""], ""gesture"": ""2126111680215882670"", ""action"": ""9"" },
                { ""who"": ""tier:normal"", ""gesture"": ""2126111680215882670"", ""action"": ""10"" } ] }");
            Equal(9L, GestureReactions.Match(t, Bestial, Wildling, null, "Normal").Actions[0]);   // GUID beats the tier rule
            Equal(9L, GestureReactions.Match(t, Bestial, 42, null, "Elite").Actions[0]);
            Equal(10L, GestureReactions.Match(t, Bestial, 42, null, "Normal").Actions[0]);
            Assert(GestureReactions.Match(t, Bestial, 42, null, "Giant") == null, "no rule for a giant");
        });
        Run("profile rules match nothing while the minion has no profile (T-013 not merged)", () =>
        {
            var t = Parse(@"{ ""rules"": [ { ""who"": ""profile:warrick"", ""gesture"": ""2126111680215882670"", ""action"": ""3"" } ] }");
            Assert(t.UsesProfiles, "UsesProfiles");
            Assert(GestureReactions.Match(t, Bestial, Boss, null, "Boss") == null, "null profile");
            Assert(GestureReactions.Match(t, Bestial, Boss, "", "Boss") == null, "empty profile");
            Assert(GestureReactions.Match(t, Bestial, Boss, "WARRICK", "Boss") != null, "case-insensitive profile");
        });

        // ---- cooldown ----
        Run("cooldown is per rule seconds in 16.16 sim time; 0 never blocks; a reset clock never blocks", () =>
        {
            Assert(!GestureReactions.CooldownElapsed(0, (3L << 16) - 1, 3), "just before 3 s");
            Assert(GestureReactions.CooldownElapsed(0, 3L << 16, 3), "exactly 3 s");
            Assert(GestureReactions.CooldownElapsed(10L << 16, 10L << 16, 0), "0 s");
            Assert(GestureReactions.CooldownElapsed(50L << 16, 1L << 16, 3), "clock went backwards");
            Assert(!GestureReactions.CooldownElapsed(0, 599L << 16, 600), "600 s cap still counts");
        });

        // ---- pick ----
        Run("pick first always returns 0; single action always 0", () =>
        {
            for (int i = 0; i < 20; ++i)
            {
                Equal(0, GestureReactions.PickIndex(ReactionPick.First, 3, (ulong)i, i * 1000L, i));
                Equal(0, GestureReactions.PickIndex(ReactionPick.Random, 1, (ulong)i, i * 1000L, i));
                Equal(0, GestureReactions.PickIndex(ReactionPick.Cycle, 1, (ulong)i, i * 1000L, i));
            }
        });
        Run("pick cycle walks the list in order and wraps", () =>
        {
            var got = Enumerable.Range(0, 7).Select(n => GestureReactions.PickIndex(ReactionPick.Cycle, 3, 99, 0, n)).ToArray();
            Assert(got.SequenceEqual(new[] { 0, 1, 2, 0, 1, 2, 0 }), string.Join(",", got));
        });
        Run("pick random stays in range, is repeatable for the same input and uses every action", () =>
        {
            var seen = new bool[3];
            for (long t = 0; t < 200; ++t)
            {
                int i = GestureReactions.PickIndex(ReactionPick.Random, 3, 9223372084099418004UL, t << 16, 0);
                Assert(i >= 0 && i < 3, "range");
                Equal(i, GestureReactions.PickIndex(ReactionPick.Random, 3, 9223372084099418004UL, t << 16, 5));
                seen[i] = true;
            }
            Assert(seen.All(x => x), "every action picked at least once in 200 presses");
        });
        Run("pick, cooldown, mode and name parse", () =>
        {
            var t = Parse(@"{ ""version"": 1, ""rules"": [ { ""name"": "" boss-mix "", ""who"": ""tier:boss"", ""gesture"": ""2126111680215882670"",
                ""action"": [""4386907888524794362"", 1578638975510328898, ""2630019745959013014""], ""pick"": ""Cycle"", ""cooldown"": 0, ""mode"": ""force"" }, ] }");
            Equal(0, t.Errors.Length);
            var r = t.Rules[0];
            Equal("boss-mix", r.Name);
            Equal("#1(boss-mix)", r.Label);
            Assert(r.Actions.SequenceEqual(new[] { DelayedAoe, OverheadAoe, JumpSlam }), "three actions");
            Equal(ReactionPick.Cycle, r.Pick);
            Equal(0, r.CooldownSeconds);
        });

        // ---- inputs that must be rejected ----
        foreach (var (name, rule, why) in new[]
        {
            ("missing who", @"{ ""gesture"": ""1"", ""action"": ""2"" }", "missing who"),
            ("empty who list", @"{ ""who"": [], ""gesture"": ""1"", ""action"": ""2"" }", "who is empty"),
            ("unknown who form", @"{ ""who"": ""warrick"", ""gesture"": ""1"", ""action"": ""2"" }", "who \"warrick\""),
            ("negative NPC GUID", @"{ ""who"": ""-5"", ""gesture"": ""1"", ""action"": ""2"" }", "who \"-5\""),
            ("empty tier", @"{ ""who"": ""tier:"", ""gesture"": ""1"", ""action"": ""2"" }", "empty tier"),
            ("empty profile", @"{ ""who"": ""profile: "", ""gesture"": ""1"", ""action"": ""2"" }", "empty profile"),
            ("who is an object", @"{ ""who"": {}, ""gesture"": ""1"", ""action"": ""2"" }", "who:"),
            ("missing gesture", @"{ ""who"": ""*"", ""action"": ""2"" }", "missing gesture"),
            ("zero gesture", @"{ ""who"": ""*"", ""gesture"": ""0"", ""action"": ""2"" }", "gesture must"),
            ("keyword gesture", @"{ ""who"": ""*"", ""gesture"": ""roar"", ""action"": ""2"" }", "gesture must"),
            ("fractional gesture", @"{ ""who"": ""*"", ""gesture"": 1.5, ""action"": ""2"" }", "gesture must"),
            ("missing action", @"{ ""who"": ""*"", ""gesture"": ""1"" }", "missing action"),
            ("empty action list", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": [] }", "action is empty"),
            ("bad action in list", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": [""2"", ""x""] }", "action \"x\""),
            ("too many actions", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": [" + string.Join(",", Enumerable.Range(1, 17)) + "] }", "more than 16"),
            ("unknown pick", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"", ""pick"": ""best"" }", "pick must"),
            ("negative cooldown", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"", ""cooldown"": -1 }", "cooldown must"),
            ("fractional cooldown", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"", ""cooldown"": 1.5 }", "cooldown must"),
            ("cooldown over cap", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"", ""cooldown"": 601 }", "cooldown must"),
            ("cooldown as string", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"", ""cooldown"": ""3"" }", "cooldown must"),
            ("prefer not implemented", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"", ""mode"": ""prefer"" }", "prefer is not implemented"),
            ("unknown mode", @"{ ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"", ""mode"": ""gentle"" }", "mode must"),
            ("typo key", @"{ ""who"": ""*"", ""gestrue"": ""1"", ""action"": ""2"" }", "unknown key \"gestrue\""),
            ("non-string name", @"{ ""name"": 5, ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"" }", "name must"),
            ("rule is not an object", @"""x""", "must be an object"),
            // Review of PR #21: an unpaired surrogate escape parses as JSON but GetString() throws, which used to drop the whole file.
            ("unpaired surrogate in name", @"{ ""name"": ""\uD800"", ""who"": ""*"", ""gesture"": ""1"", ""action"": ""2"" }", "invalid text"),
            ("unpaired surrogate in who", @"{ ""who"": ""\uDC00"", ""gesture"": ""1"", ""action"": ""2"" }", "invalid text"),
        })
            Run("rejects " + name + ", keeps the valid rule next to it", () =>
            {
                var t = Parse(@"{ ""rules"": [ " + rule + @", { ""who"": ""*"", ""gesture"": ""9"", ""action"": ""9"" } ] }");
                Equal(1, t.Errors.Length);
                Assert(t.Errors[0].StartsWith("rule #1: ") && t.Errors[0].Contains(why), "error text: " + t.Errors[0]);
                Equal(1, t.Rules.Length);
                Equal(2, t.Rules[0].Index);
                Assert(!t.HasGesture(1), "rejected rule must not react");
            });
        foreach (var (name, json, why) in new[]
        {
            ("broken JSON", @"{ ""rules"": [ ", "not valid JSON"),
            ("top-level array", @"[ ]", "top level"),
            ("no rules", @"{ ""version"": 1 }", "missing \"rules\""),
            ("rules not an array", @"{ ""rules"": {} }", "missing \"rules\""),
            ("version 2", @"{ ""version"": 2, ""rules"": [] }", "unsupported version"),
            ("version as string", @"{ ""version"": ""1"", ""rules"": [] }", "unsupported version"),
            ("empty file", "", "not valid JSON"),
        })
            Run("whole file rejected: " + name, () =>
            {
                var t = GestureReactions.Parse(json, out string error);
                Assert(t == null, "table should be null");
                Assert(error != null && error.Contains(why), "file error: " + error);
            });
        Run("comments and trailing commas are allowed", () =>
        {
            var t = Parse("// header\n{ /* x */ \"rules\": [ { \"who\": \"*\", \"gesture\": \"1\", \"action\": \"2\", }, ], }");
            Equal(1, t.Rules.Length);
        });
        Run("an empty rules array loads and reacts to nothing", () =>
        {
            var t = Parse(@"{ ""rules"": [] }");
            Equal(0, t.Rules.Length);
            Assert(!t.HasGesture(Bestial) && GestureReactions.Match(t, Bestial, Boss, null, "Boss") == null, "nothing reacts");
        });
        Run("GUID text: plain positive decimal only", () =>
        {
            Assert(GestureReactions.TryGuid(" 2126111680215882670 ", out long g) && g == Bestial, "trimmed");
            Assert(!GestureReactions.TryGuid("+5", out _) && !GestureReactions.TryGuid("0", out _) && !GestureReactions.TryGuid("1e5", out _) &&
                   !GestureReactions.TryGuid("0x10", out _) && !GestureReactions.TryGuid("99999999999999999999", out _) && !GestureReactions.TryGuid(null, out _),
                   "rejects sign, zero, exponent, hex, overflow, null");
        });


        // ---- T-032 co-op sync safe mode ----
        Run("T-032 mode: auto is safe only when the session is not offline; unknown counts as online", () =>
        {
            Equal(CoopSyncMode.Auto, CoopSyncPolicy.ParseMode(null));
            Equal(CoopSyncMode.Auto, CoopSyncPolicy.ParseMode("  AUTO "));
            Equal(CoopSyncMode.Auto, CoopSyncPolicy.ParseMode("typo"));
            Equal(CoopSyncMode.On, CoopSyncPolicy.ParseMode("On"));
            Equal(CoopSyncMode.Off, CoopSyncPolicy.ParseMode(" off"));
            Assert(!CoopSyncPolicy.Safe(CoopSyncMode.Auto, true), "auto + offline session must keep the offline behaviour");
            Assert(CoopSyncPolicy.Safe(CoopSyncMode.Auto, false), "auto + online session must be safe");
            Assert(CoopSyncPolicy.Safe(CoopSyncMode.Auto, null), "auto + unreadable flag must be safe");
            Assert(CoopSyncPolicy.Safe(CoopSyncMode.On, true) && CoopSyncPolicy.Safe(CoopSyncMode.On, false), "on is always safe");
            Assert(!CoopSyncPolicy.Safe(CoopSyncMode.Off, false) && !CoopSyncPolicy.Safe(CoopSyncMode.Off, null), "off is never safe");
            Assert(CoopSyncPolicy.SafeWhileUndecided(CoopSyncMode.Auto) && CoopSyncPolicy.SafeWhileUndecided(CoopSyncMode.On) &&
                   !CoopSyncPolicy.SafeWhileUndecided(CoopSyncMode.Off), "before the first verified frame only off writes");
        });
        Run("T-032 features: nothing that reads the local player or state outside the frame survives safe mode", () =>
        {
            var all = (CoopFeature[])Enum.GetValues(typeof(CoopFeature));
            Equal(18, all.Length);
            foreach (var feature in all)
            {
                Assert(!CoopSyncPolicy.Allows(feature, true, offline: false), feature + " must be off online in safe mode");
                Assert(CoopSyncPolicy.Allows(feature, false, offline: true), feature + " must stay on offline");
            }
        });
        Run("T-032 shop rows: left out only when the session is known to be online, or with coop_sync = on", () =>
        {
            Assert(CoopSyncPolicy.ShopRows(CoopSyncMode.Auto, true), "offline world keeps the rows");
            Assert(CoopSyncPolicy.ShopRows(CoopSyncMode.Auto, null), "unreadable flag keeps the offline behaviour");
            Assert(!CoopSyncPolicy.ShopRows(CoopSyncMode.Auto, false), "online world gets no rows");
            Assert(!CoopSyncPolicy.ShopRows(CoopSyncMode.On, true) && !CoopSyncPolicy.ShopRows(CoopSyncMode.On, null), "on never adds rows");
            Assert(CoopSyncPolicy.ShopRows(CoopSyncMode.Off, false) && CoopSyncPolicy.ShopRows(CoopSyncMode.Off, null), "off always adds rows");
        });
        Run("T-032 stuck hold: near the owner always; in range only while not following", () =>
        {
            Assert(CoopSyncPolicy.HoldsStuck(following: true, withinRange: false, near: true), "near + following");
            Assert(CoopSyncPolicy.HoldsStuck(following: false, withinRange: true, near: false), "in range, has a target");
            Assert(!CoopSyncPolicy.HoldsStuck(following: true, withinRange: true, near: false), "a following minion that is stuck must get the shipped teleport");
            Assert(!CoopSyncPolicy.HoldsStuck(following: false, withinRange: false, near: false), "out of range");
            // Same answers as the offline rule with no timer and no hit record (stuck=offfollow, cap spent).
            foreach (bool following in new[] { false, true })
                foreach (bool withinRange in new[] { false, true })
                    foreach (bool near in new[] { false, true })
                        Equal(NecromancyPolicy.ShouldHoldStuckTeleport(following, withinRange, near, long.MaxValue, 0, 0, null),
                              CoopSyncPolicy.HoldsStuck(following, withinRange, near));
        });
        Run("T-106 rise simulation needs a confirmed offline game regardless of safe mode", () =>
        {
            foreach (bool safe in new[] { false, true })
                foreach (bool? offline in new bool?[] { false, null, true })
                    Equal(offline == true, CoopSyncPolicy.Allows(CoopFeature.GroundRiseSim, safe, offline));
        });
        Run("T-106 forced gesture reactions never use peer-local cooldowns in safe mode", () =>
        {
            foreach (bool? offline in new bool?[] { false, null, true })
                foreach (bool safe in new[] { false, true })
                    Equal(!safe, CoopSyncPolicy.Allows(CoopFeature.GestureReaction, safe, offline));
        });
        Run("T-118 summon replacement follows the co-op safety decision", () =>
        {
            foreach (var (mode, offline, allow) in new (CoopSyncMode, bool?, bool)[]
            {
                (CoopSyncMode.Auto, true, true), (CoopSyncMode.Auto, false, false), (CoopSyncMode.Auto, null, false),
                (CoopSyncMode.On, true, false), (CoopSyncMode.Off, false, true),
            })
                Equal(allow, CoopSyncPolicy.Allows(CoopFeature.SummonNpcReplacement, CoopSyncPolicy.Safe(mode, offline), offline));
        });
        Run("T-106 config digest distinguishes each rise setting", () =>
        {
            ulong Digest(bool enabled, bool pause, float seconds) => CoopSyncPolicy.Digest(CoopSyncPolicy.RiseSettings(enabled, pause, seconds));
            ulong baseline = Digest(true, true, 1f);
            Assert(baseline != Digest(false, true, 1f) && baseline != Digest(true, false, 1f) && baseline != Digest(true, true, 1.01f), "rise settings missing from digest");
        });
        Run("T-032 fingerprint: order of iteration does not matter, any changed value does", () =>
        {
            long a = unchecked((long)0x8000000100000005UL), b = unchecked((long)0x8000000100000002UL);
            var one = new System.Collections.Generic.List<long[]> { new[] { a, 1L, 2L }, new[] { b, 3L, 4L } };
            var two = new System.Collections.Generic.List<long[]> { new[] { b, 3L, 4L }, new[] { a, 1L, 2L } };
            ulong h1 = CoopSyncPolicy.Fingerprint(one), h2 = CoopSyncPolicy.Fingerprint(two);
            Equal(h1, h2);
            Assert(one[0][0] == b, "rows are sorted by entity as unsigned (flag bit 63 set on both)");
            var moved = new System.Collections.Generic.List<long[]> { new[] { a, 1L, 2L }, new[] { b, 3L, 5L } };
            Assert(CoopSyncPolicy.Fingerprint(moved) != h1, "one changed value must change the hash");
            var fewer = new System.Collections.Generic.List<long[]> { new[] { a, 1L, 2L } };
            Assert(CoopSyncPolicy.Fingerprint(fewer) != h1, "a missing minion must change the hash");
            var empty = new System.Collections.Generic.List<long[]>();
            Equal(CoopSyncPolicy.Mix(CoopSyncPolicy.FingerprintSeed, 0), CoopSyncPolicy.Fingerprint(empty));
            // Split rows must not collide with one joined row.
            var joined = new System.Collections.Generic.List<long[]> { new[] { a, 1L, 2L, b, 3L, 4L } };
            Assert(CoopSyncPolicy.Fingerprint(joined) != h1, "row boundaries are part of the hash");
            // Known answers pin the algorithm: FNV-1a 64, eight bytes per value / two per code unit, low byte first.
            Equal(0x89CD31291D2AEFA4UL, CoopSyncPolicy.Mix(CoopSyncPolicy.FingerprintSeed, 1));
            Equal(0x089BE207B544F1E4UL, CoopSyncPolicy.Digest("a"));
        });
        Run("T-032 fingerprint cadence and config digest", () =>
        {
            Assert(CoopSyncPolicy.FingerprintDue(300, 300) && CoopSyncPolicy.FingerprintDue(600, 300), "every 300 verified frames");
            Assert(!CoopSyncPolicy.FingerprintDue(0, 300) && !CoopSyncPolicy.FingerprintDue(301, 300) && !CoopSyncPolicy.FingerprintDue(300, 0), "not at frame 0, off the grid, or with interval 0");
            Equal(CoopSyncPolicy.Digest("0.25.0|x"), CoopSyncPolicy.Digest("0.25.0|x"));
            Assert(CoopSyncPolicy.Digest("0.25.0|x") != CoopSyncPolicy.Digest("0.25.0|y"), "one changed character");
            Assert(CoopSyncPolicy.Digest("ab") != CoopSyncPolicy.Digest("ba"), "order matters");
            Assert(CoopSyncPolicy.Digest("\u0100") != CoopSyncPolicy.Digest("\u0001"), "high byte of a code unit is hashed");
            Equal(CoopSyncPolicy.FingerprintSeed, CoopSyncPolicy.Digest(""));
            Equal(CoopSyncPolicy.FingerprintSeed, CoopSyncPolicy.Digest(null));
        });

        Console.WriteLine(_failures == 0 ? $"PASS: {_tests}/{_tests} reaction tests" : $"FAIL: {_failures} of {_tests} reaction tests");
        return _failures == 0 ? 0 : 1;
    }

    private static ReactionTable Parse(string json)
    {
        var t = GestureReactions.Parse(json, out string error);
        if (t == null) throw new Exception("file rejected: " + error);
        return t;
    }

    private static void Run(string name, Action body)
    {
        ++_tests;
        try { body(); Console.WriteLine("PASS: " + name); }
        catch (Exception e) { ++_failures; Console.WriteLine("FAIL: " + name + " -- " + e.Message); }
    }

    private static void Assert(bool ok, string what) { if (!ok) throw new Exception(what); }
    private static void Equal<T>(T expected, T actual)
    {
        if (!Equals(expected, actual)) throw new Exception("expected " + expected + ", got " + actual);
    }
}
