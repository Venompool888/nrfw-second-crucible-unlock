using System;
using System.Collections.Generic;
using System.Text;

namespace CrucibleUnlock
{
    // Pure configuration rules for the second-trial boss order. No game types are involved.
    //
    // The native second-trial playlist (TrialRepairPolicy.PlaylistGuid, Build 22928553) has
    // eight entries: seven boss encounters followed by the native reward room. The native
    // generator inserts the checkpoint itself (RespiteRoomRange), so it is not an entry.
    // A verified full run (CHANGELOG 0.8.6) matched this entry order.
    internal static class BossOrderPolicy
    {
        public const int BossSlots = 7;
        public const int TemplateEntryCount = BossSlots + 1;
        public const int RewardFloorType = 4;
        public const string PreferenceKey = "boss_order";

        public static readonly string[] Keys =
        {
            "warrick", "bloated_warrick", "darak", "plagued_darak", "riven_twins", "spider_horse", "executioner",
        };

        public static readonly string[] DisplayNames =
        {
            "沃里克", "堕落外壳", "达拉克", "变异达拉克", "双子", "回声骑士", "背誓人",
        };

        public static string DefaultValue => string.Join(",", Keys);

        private static readonly Dictionary<string, int> Aliases = BuildAliases();

        private static Dictionary<string, int> BuildAliases()
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < Keys.Length; ++i)
            {
                map[Keys[i]] = i;
                map[DisplayNames[i]] = i;
                map[(i + 1).ToString()] = i; // 1-based native position
            }
            map["husk"] = 1; map["wallowing_husk"] = 1; map["bloated"] = 1;
            map["plagued"] = 3;
            map["twins"] = 4;
            map["echo_knight"] = 5;
            map["broken_vow"] = 6; map["brokenvow"] = 6;
            return map;
        }

        public static string Normalize(string token)
        {
            if (token == null) return string.Empty;
            var sb = new StringBuilder(token.Length);
            foreach (char c in token.Trim())
            {
                if (c == '-' || c == ' ' || c == '\t') sb.Append('_');
                else sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Parses a comma separated list of exactly seven boss names into native entry indices.
        /// Returns null and an error message when the value is unusable; callers then keep the
        /// native order. Repeats are allowed but reported through <paramref name="repeated"/>.
        /// </summary>
        public static int[] Parse(string value, out string error, out bool repeated)
        {
            error = null; repeated = false;
            if (string.IsNullOrWhiteSpace(value)) { error = "empty value"; return null; }
            string[] parts = value.Split(new[] { ',', '，', ';', '；', '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            var tokens = new List<string>();
            foreach (string part in parts)
            {
                string n = Normalize(part);
                if (n.Length > 0) tokens.Add(n);
            }
            if (tokens.Count != BossSlots)
            { error = "expected " + BossSlots + " bosses, got " + tokens.Count; return null; }
            var order = new int[BossSlots];
            var seen = new bool[BossSlots];
            for (int i = 0; i < BossSlots; ++i)
            {
                if (!Aliases.TryGetValue(tokens[i], out int index))
                { error = "unknown boss '" + tokens[i] + "' at floor " + (i + 1) + "; allowed: " + string.Join(",", Keys); return null; }
                if (seen[index]) repeated = true;
                seen[index] = true;
                order[i] = index;
            }
            return order;
        }

        public static bool IsNative(int[] order)
        {
            if (order == null || order.Length != BossSlots) return false;
            for (int i = 0; i < BossSlots; ++i) if (order[i] != i) return false;
            return true;
        }

        public static string Describe(int[] order)
        {
            if (order == null) return "(native)";
            var names = new string[order.Length];
            for (int i = 0; i < order.Length; ++i) names[i] = Keys[order[i]];
            return string.Join(",", names);
        }

        // Static extraction of the shipped playlist (tests/ThirdTrialRuntimeTests/SecondPlaylist.json):
        // every boss entry is a fixed BossC floor with exactly one nugget. Twins and Spider Horse
        // nuggets were also observed as those bosses in live logs; the others follow the verified order.
        public const long BossArenaFloorGuid = 402881206395237272L;
        public static readonly long[] NuggetGuids =
        {
            738488087421578882L,   // warrick
            4168046500656966451L,  // bloated_warrick
            1895530167724632230L,  // darak
            4088593489119459626L,  // plagued_darak
            347037536032162506L,   // riven_twins
            4566086479376758879L,  // spider_horse
            494262534656620643L,   // executioner
        };

        /// <summary>
        /// Checks the captured native template and maps each boss slot to its boss by nugget GUID.
        /// Only the exact verified shape is accepted: seven fixed BossC entries, each with one known
        /// nugget and every boss present once, followed by the randomized reward entry.
        /// Returns the native boss index of each slot, or null with a reason.
        /// </summary>
        public static int[] MapTemplate(int count, bool[] randomized, int[] floorTypes, long[] floorGuids, long[][] nuggets, out string reason)
        {
            reason = null;
            if (count != TemplateEntryCount || randomized == null || floorTypes == null || floorGuids == null || nuggets == null ||
                randomized.Length != count || floorTypes.Length != count || floorGuids.Length != count || nuggets.Length != count)
            { reason = "entry count " + count; return null; }
            var slots = new int[BossSlots];
            var seen = new bool[BossSlots];
            for (int i = 0; i < BossSlots; ++i)
            {
                long[] n = nuggets[i];
                if (randomized[i] || floorGuids[i] != BossArenaFloorGuid || n == null || n.Length != 1)
                { reason = "boss slot " + (i + 1) + " randomized=" + randomized[i] + " floor=" + floorGuids[i] + " nuggets=" + (n == null ? -1 : n.Length); return null; }
                int boss = Array.IndexOf(NuggetGuids, n[0]);
                if (boss < 0) { reason = "boss slot " + (i + 1) + " unknown nugget " + n[0]; return null; }
                if (seen[boss]) { reason = "boss slot " + (i + 1) + " duplicate nugget " + n[0]; return null; }
                seen[boss] = true;
                slots[i] = boss;
            }
            if (!randomized[BossSlots] || floorTypes[BossSlots] != RewardFloorType)
            { reason = "reward slot randomized=" + randomized[BossSlots] + " floorType=" + floorTypes[BossSlots]; return null; }
            return slots;
        }

        /// <summary>
        /// For each floor, which native template slot supplies the configured boss's nugget.
        /// Floor structure (FloorType, SpecificFloor) always stays with the floor position.
        /// </summary>
        public static int[] SourceSlots(int[] templateSlots, int[] order)
        {
            if (templateSlots == null || order == null || templateSlots.Length != BossSlots || order.Length != BossSlots) return null;
            var result = new int[BossSlots];
            for (int floor = 0; floor < BossSlots; ++floor)
            {
                int source = Array.IndexOf(templateSlots, order[floor]);
                if (source < 0) return null;
                result[floor] = source;
            }
            return result;
        }
    }
}
