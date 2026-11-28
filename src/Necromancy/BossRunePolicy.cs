using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Necromancy
{
    internal sealed record BossRuneRule(string Key, int Slot, long Npc, bool Enabled, int MaxActive, string Icon,
        string NameZh, string NameEn, string DescZh, string DescEn, double HealthScale = BossRunePolicy.DefaultHealthScale, BossEntrance Entrance = null)
    {
        // Written to every HealthMultiplier* tier of the cloned raise action (FP, 16.16 fixed point).
        internal long HealthRaw => (long)Math.Round(HealthScale * 65536.0);
        private ulong GuidBase => 0x0000543031350000UL + (ulong)Slot * 0x10;
        internal long ItemGuid => unchecked((long)((GuidBase + 1) | 0xC000000000000000UL));
        internal long ActionGuid => unchecked((long)((GuidBase + 2) | 0xC000000000000000UL));
        internal long ItemDataGuid => unchecked((long)((GuidBase + 3) | 0x8000000000000000UL));
    }

    internal static class BossRunePolicy
    {
        internal const string FileName = "NRFWNecromancyBossRunes.json";
        internal const string IconDirectory = "NRFWNecromancyBossRunes";
        // Shipped raiseMinion gives a Boss 0.1 of its health; maintainer asked for lower (2026-11-28).
        internal const double DefaultHealthScale = 0.05, MinHealthScale = 0.01, MaxHealthScale = 1.0;
        internal const string TomeGrantKey = "@tome";   // not a valid rule key, so it cannot clash with a rune grant
        internal const string CodexGrantKey = "@codex";
        internal const string CodexIconFile = "necromancy_codex.png";
        internal const string CodexNameZh = "死灵法典";
        internal const string CodexNameEn = "Necromancy Codex";
        internal const string CodexDescZh = "蕴含死灵召唤之力的副手法典，可驾驭沃里克与回声骑士为你作战。";
        internal const string CodexDescEn = "An off-hand grimoire bound with necromantic power, commanding Warrick and the Echo Knight.";
        internal const string DefaultJson = @"// NRFW Necromancy Boss 召唤符文（T-015）。修改后重启游戏生效。
// slot (0..255) 决定存档里的 GUID，发放后不得更改或复用；key 是发放记录的一部分。
// npc 是 NpcData GUID（建议用字符串）；max_active 为 1..5；icon 留空则使用原版图标。
// health_scale 为召出 Boss 的血量占原血量的比例（0.01..1，默认 0.05；原版起尸给 Boss 0.1）。
// entrance 配置出场动作：minion_actions 按顺序播放，player_action 可选，按 player_action_seconds 截断。
// minion_delay_seconds 为首招从头播放到重放的等待时间，minion_start_seconds 为首招正式播放的时间轴起点（均为 0..10 秒，默认 0）。
// 缺省时仅回声骑士有内置出场；设 entrance.enabled 为 false 可关闭该符文的出场。
[
  {
    ""key"": ""warrick"", ""slot"": 0, ""npc"": ""2680182020363611965"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""warrick.png"", ""name_zh"": ""沃里克召唤符文"", ""name_en"": ""Rune of Warrick"",
    ""desc_zh"": ""在 8 米内的尸体上召出沃里克为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Warrick from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""echo_knight"", ""slot"": 1, ""npc"": ""790324362694538264"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""echo_knight.png"", ""name_zh"": ""回声骑士召唤符文"", ""name_en"": ""Rune of the Echo Knight"",
    ""desc_zh"": ""在 8 米内的尸体上召出回声骑士为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon the Echo Knight from a corpse within 8 meters to fight for you (maximum 1 active)."",
    ""entrance"": {
      ""enabled"": true, ""player_action"": ""203502697017737707"", ""player_action_seconds"": 2.0,
      ""minion_delay_seconds"": 0, ""minion_start_seconds"": 2.2,
      ""minion_actions"": [""2918908058815642059"", ""2653262915339319819""], ""invincible"": true, ""pause_ai"": true
    }
  }
]
";
        private static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        internal static BossRuneRule[] Parse(string json, out string[] errors, out bool fallback)
        {
            try
            {
                using var document = JsonDocument.Parse(json, Options);
                if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("expected an array of Boss runes");
                var rules = new List<BossRuneRule>();
                var rejected = new List<string>();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                var slots = new HashSet<int>();
                int index = 0;
                foreach (var row in document.RootElement.EnumerateArray())
                {
                    ++index;
                    try
                    {
                        var rule = ReadRule(row);
                        if (keys.Contains(rule.Key)) throw new FormatException("duplicate key '" + rule.Key + "'");
                        if (slots.Contains(rule.Slot)) throw new FormatException("duplicate slot " + rule.Slot);
                        keys.Add(rule.Key);
                        slots.Add(rule.Slot);
                        try { rule = rule with { Entrance = BossEntrancePolicy.Read(row, rule.Npc) }; }
                        catch (FormatException e) { rejected.Add("#" + index + " entrance: " + e.Message); }
                        rules.Add(rule);
                    }
                    catch (FormatException e) { rejected.Add("#" + index + ": " + e.Message); }
                }
                errors = rejected.ToArray();
                fallback = false;
                return rules.ToArray();
            }
            catch (Exception e) when (e is JsonException || e is ArgumentNullException)
            {
                errors = new[] { e.Message };
                fallback = true;
                return Parse(DefaultJson, out _, out _);
            }
        }

        private static BossRuneRule ReadRule(JsonElement row)
        {
            if (row.ValueKind != JsonValueKind.Object) throw new FormatException("expected an object");
            string key = Text(row, "key");
            if (key.Length == 0 || key.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')))
                throw new FormatException("invalid key (expected lowercase letters, digits or underscore)");
            int slot = Integer(row, "slot", 0, 255, -1);
            if (slot < 0) throw new FormatException("missing slot");
            row.TryGetProperty("npc", out var npcValue);
            long npc = 0;
            bool npcOk = npcValue.ValueKind == JsonValueKind.Number ? npcValue.TryGetInt64(out npc) :
                npcValue.ValueKind == JsonValueKind.String && long.TryParse(Text(row, "npc"), NumberStyles.Integer, CultureInfo.InvariantCulture, out npc);
            if (!npcOk || npc <= 0) throw new FormatException("npc must be a positive integer GUID");
            int max = Integer(row, "max_active", 1, 5, 1);
            bool enabled = true;
            if (row.TryGetProperty("enabled", out var value))
            {
                if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
                    throw new FormatException("enabled must be a boolean");
                enabled = value.GetBoolean();
            }
            string icon = Text(row, "icon");
            if (icon.Length > 0 && (!icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || icon.Length == 4 ||
                icon.Any(c => c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0)))
                throw new FormatException("icon must be a PNG filename");
            double health = DefaultHealthScale;
            if (row.TryGetProperty("health_scale", out var scale) &&
                !(scale.ValueKind == JsonValueKind.Number && scale.TryGetDouble(out health) && health >= MinHealthScale && health <= MaxHealthScale))
                throw new FormatException("health_scale must be a number in " + MinHealthScale + ".." + MaxHealthScale);
            return new BossRuneRule(key, slot, npc, enabled, max, icon,
                Text(row, "name_zh"), Text(row, "name_en"), Text(row, "desc_zh"), Text(row, "desc_en"), health);
        }

        private static string Text(JsonElement row, string field)
        {
            if (!row.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null) return "";
            if (value.ValueKind != JsonValueKind.String) throw new FormatException(field + " must be a string");
            try { return value.GetString(); }
            catch (InvalidOperationException e) { throw new FormatException(field + " contains invalid Unicode", e); }
        }

        private static int Integer(JsonElement row, string field, int min, int max, int defaultValue)
        {
            if (!row.TryGetProperty(field, out var value)) return defaultValue;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= min && number <= max) return number;
            throw new FormatException(field + " must be an integer in " + min + ".." + max);
        }

        private static string GrantKey(string character, string key) => (character ?? "").Trim() + ":" + (key ?? "").Trim();
        internal static bool HasGrant(string list, string character, string key) => NecromancyPolicy.ListContains(list, GrantKey(character, key));
        internal static string AddGrant(string list, string character, string key) => NecromancyPolicy.AddCharacter(list, GrantKey(character, key));
        internal static string RemoveGrant(string list, string character, string key) => string.Join(",", (list ?? "").Split(',')
            .Where(s => !string.Equals(s.Trim(), GrantKey(character, key), StringComparison.OrdinalIgnoreCase)));

        internal static bool ShouldGrantCodex(string targetCharacter, string loadedCharacter, string grantedList, bool codexReady, bool allRunesReady) =>
            !string.IsNullOrWhiteSpace(targetCharacter) &&
            NecromancyPolicy.IsTargetCharacter(targetCharacter, loadedCharacter) &&
            codexReady &&
            allRunesReady &&
            !HasGrant(grantedList, loadedCharacter, CodexGrantKey);

        internal static bool ShouldGrantLegacyTome(string targetCharacter, string loadedCharacter, string grantedList, bool codexAvailable, bool allRunesReady) =>
            !codexAvailable &&
            !string.IsNullOrWhiteSpace(targetCharacter) &&
            NecromancyPolicy.IsTargetCharacter(targetCharacter, loadedCharacter) &&
            allRunesReady &&
            !HasGrant(grantedList, loadedCharacter, TomeGrantKey);
    }
}
