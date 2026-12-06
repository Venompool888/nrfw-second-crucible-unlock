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
        internal const string EmbeddedIconResourcePrefix = "Necromancy.Icons.";
        internal static string EmbeddedIconResourceName(string iconFile) =>
            string.IsNullOrWhiteSpace(iconFile) ? null : EmbeddedIconResourcePrefix + iconFile;
        // Shipped raiseMinion gives a Boss 0.1 of its health; maintainer asked for lower (2026-11-28).
        internal const double DefaultHealthScale = 0.05, MinHealthScale = 0.01, MaxHealthScale = 1.0;
        internal const string TomeGrantKey = "@tome";   // not a valid rule key, so it cannot clash with a rune grant

        internal static bool ShouldRestoreRaiseCast(long action, BossRuneRule rule) =>
            action == NecromancyPolicy.RaiseMinionAction || action == NecromancyPolicy.ReviveAction ||
            (rule?.Enabled == true && rule.ActionGuid == action && rule.Key != "echo_knight");

        // T-025: Quantum.WeaponClass values a Boss rune fits when boss_runes_any_weapon is on. Every real
        // weapon class; left out: None=0 (shields, lantern and tome are all Class=None), Unarmed=19,
        // Torch=26 (off-hand light), 28 (unassigned). Eleanor's rune screen reads CompatibleClasses
        // directly, so this list is what decides which weapons she offers.
        internal static readonly int[] AnyWeaponClasses = Enumerable.Range(1, 37).Where(c => c != 19 && c != 26 && c != 28).ToArray();

        // T-025: Eleanor's restock stock tables (RewardVendorTableData), public build 22928553.
        // Levels 2 and 3 include level 1's table, so appending to 1, 4, 5 and 6 covers every level once.
        internal static readonly (int Level, long Table)[] EleanorStockTables =
        {
            (1, 2158456436930729744), (4, 1333443564544948874), (5, 114373307671387212), (6, 3395828812775541147),
        };
        // T-025 round 2: Eleanor's restock activities. A RuntimeActivity id is its .activity asset GUID. A restock
        // only runs on her daily reset, so shelves she already holds are topped up once the hero is in the world.
        internal static readonly (int Level, long Activity)[] EleanorRestockActivities =
        {
            (1, 1844235280710717142), (2, 2798529980391566206), (3, 2088651621857980134),
            (4, 529959757935818788), (5, 3300441053311872935), (6, 2603510368564507464),
        };
        // Late hooks wait this long after the first OnUpdate (other mods finish their startup JIT work ~3 s in; the
        // main menu appears ~15 s in) and are never installed once a world simulation has started.
        internal const double MenuHookDelaySeconds = 8;
        // T-025 round 3: the Codex and the Boss tome are plain White items (ItemRarity.White = 0). Gold (3) made the
        // native rune screen treat them as unique weapons and lock every slot.
        internal const int GrantedBookRarity = 0;
        internal static bool ShouldMakeCodexPlain(int rarity) => rarity != GrantedBookRarity;
        // Ilaria's level-1 stock table: its shipped rune rows are unconditional, used as the Conditions template.
        internal const long IlariaLevel1StockTable = 924711130397017698;
        internal const string CodexGrantKey = "@codex";
        // T-030: the Codex comes from the fourth trial's final reward chest, once per character. A separate key,
        // so a character that got the older straight-to-bag Codex (@codex) still finds one in the chest.
        internal const string CodexChestGrantKey = "@codex-chest";
        // CrucibleUnlock's private Broken Vow BossRush playlist (FourthTrialPolicy.PrivatePlaylistGuid). This
        // plugin does not reference CrucibleUnlock; without it the playlist never runs and nothing happens.
        internal const long FourthTrialPlaylistGuid = -611686018427287903L;
        internal static bool IsFourthTrial(long sourcePlaylist) => sourcePlaylist == FourthTrialPlaylistGuid;
        // crucibleFinalRewardLootSourceData: the loot source of the reward room's one special chest.
        internal const long FinalRewardLootSource = 230378855340384223L;
        internal static bool IsFinalRewardChest(System.Collections.Generic.IEnumerable<long> lootSources) =>
            lootSources != null && lootSources.Contains(FinalRewardLootSource);
        internal const bool CodexChestDefault = true;        // codex_in_fourth_trial_chest
        internal const bool CodexAutoGrantDefault = false;   // codex_auto_grant: the older straight-to-bag grant
        internal enum ChestCodexPlacement { Place, LootNotGenerated, NoCharacter, AlreadyTaken, CodexNotReady, RunesNotReady }
        internal static ChestCodexPlacement ChestCodexDecision(bool lootGenerated, string character, string grantedList, bool codexReady, bool runesReady) =>
            !lootGenerated ? ChestCodexPlacement.LootNotGenerated :
            string.IsNullOrWhiteSpace(character) ? ChestCodexPlacement.NoCharacter :
            HasGrant(grantedList, character, CodexChestGrantKey) ? ChestCodexPlacement.AlreadyTaken :
            !codexReady ? ChestCodexPlacement.CodexNotReady :
            !runesReady ? ChestCodexPlacement.RunesNotReady : ChestCodexPlacement.Place;
        // After the Codex was put in the chest: taken once it is no longer in the chest's inventory; a chest that
        // is gone with the Codex still inside (the player left the room) is not recorded.
        internal enum ChestCodexOutcome { Waiting, Taken, LeftBehind }
        internal static ChestCodexOutcome ChestCodexState(bool chestExists, int codexInChest) =>
            !chestExists ? ChestCodexOutcome.LeftBehind : codexInChest > 0 ? ChestCodexOutcome.Waiting : ChestCodexOutcome.Taken;
        internal const string CodexIconFile = "necromancy_codex.png";
        internal const string CodexNameZh = "死灵法典";
        internal const string CodexNameEn = "Necromancy Codex";
        internal const string CodexDescZh = "蕴含死灵召唤之力的副手法典，可驾驭沃里克与回声骑士为你作战。";
        internal const string CodexDescEn = "An off-hand grimoire bound with necromantic power, commanding Warrick and the Echo Knight.";
        internal static readonly string[] CodexDefaultRuneKeys = { "warrick", "echo_knight" };
        internal const string DefaultJson = @"// NRFW Necromancy Boss 召唤符文（T-015，T-024 补全全部 Boss）。修改后重启游戏生效。
// slot (0..255) 决定存档里的 GUID，发放后不得更改或复用；key 是发放记录的一部分。
// npc 是 NpcData GUID（建议用字符串）；max_active 为 1..5；icon 留空则使用原版图标。
// health_scale 为召出 Boss 的血量占原血量的比例（0.01..1，默认 0.05；原版起尸给 Boss 0.1）。
// entrance 配置出场动作：minion_actions 按顺序播放，player_action 可选，按 player_action_seconds 截断。
// minion_delay_seconds 为首招从头播放到重放的等待时间，minion_start_seconds 为首招正式播放的时间轴起点（均为 0..10 秒，默认 0）。
// 缺省时仅回声骑士有内置出场；设 entrance.enabled 为 false 可关闭该符文的出场。
// 文件里缺少的默认符文（key 和 slot 都没被占用）会自动补上；不想要某枚就保留该条并设 ""enabled"": false，不要删除。
[
  {
    ""key"": ""warrick"", ""slot"": 0, ""npc"": ""2680182020363611965"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""warrick.png"", ""name_zh"": ""未归人"", ""name_en"": ""Rune of Warrick"",
    ""desc_zh"": ""他曾经也是个人，家里有个叫西格莉德的妻子。灾疠把他留在了水手寨的门前，再没回去。\n在 8 米内的尸体上召出沃里克为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Warrick from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""echo_knight"", ""slot"": 1, ""npc"": ""790324362694538264"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""echo_knight.png"", ""name_zh"": ""天选冠军"", ""name_en"": ""Rune of the Echo Knight"",
    ""desc_zh"": ""他们接受了试炼，经历了狂暴和沉默。他们没有成为英雄，成了非生非死的怨灵，在密室里猎杀后来的塞利姆。\n在 8 米内的尸体上召出回声骑士为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon the Echo Knight from a corpse within 8 meters to fight for you (maximum 1 active)."",
    ""entrance"": {
      ""enabled"": true, ""player_action"": ""203502697017737707"", ""player_action_seconds"": 2.0,
      ""minion_delay_seconds"": 0, ""minion_start_seconds"": 2.2,
      ""minion_actions"": [""2918908058815642059"", ""2653262915339319819""], ""invincible"": true, ""pause_ai"": true
    }
  },
  {
    ""key"": ""echo_knight_mounted"", ""slot"": 2, ""npc"": ""1477811819341278935"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""echo_knight_mounted.png"", ""name_zh"": ""无尽冲锋"", ""name_en"": ""Rune of Cyvion the Echo Knight (Mounted)"",
    ""desc_zh"": ""怨灵跨上了战马，冲锋的方向还是当年的战场。\n在 8 米内的尸体上召出回声骑士塞维昂（骑马）为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Cyvion the Echo Knight (Mounted) from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""boar_mutated"", ""slot"": 3, ""npc"": ""862371538472989869"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""boar_mutated.png"", ""name_zh"": ""獠牙之舞"", ""name_en"": ""Rune of Tusk"",
    ""desc_zh"": ""看守人最忠诚的仆从。\n在 8 米内的尸体上召出凶牙为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Tusk from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""golden_knight"", ""slot"": 4, ""npc"": ""502304155742368158"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""golden_knight.png"", ""name_zh"": ""盗墓贼的金甲"", ""name_en"": ""Rune of Golden Titan"",
    ""desc_zh"": ""他偷穿了塞利姆人的金甲，灵魂从此被困在盔甲里，在乡间横冲直撞。\n在 8 米内的尸体上召出黄金泰坦为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Golden Titan from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""caretaker"", ""slot"": 5, ""npc"": ""3838432668754408337"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""caretaker.png"", ""name_zh"": ""达沙修士"", ""name_en"": ""Rune of the Caretaker"",
    ""desc_zh"": ""在 8 米内的尸体上召出看守人为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon the Caretaker from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""darak"", ""slot"": 6, ""npc"": ""4166412503582687576"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""darak.png"", ""name_zh"": ""野火的颠覆"", ""name_en"": ""Rune of Falstead Darak"",
    ""desc_zh"": ""「颠覆者」达拉克，带着反抗军像野火一样烧过沼泽地。\n在 8 米内的尸体上召出颠覆者达拉克为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Falstead Darak from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""darak_mutant"", ""slot"": 7, ""npc"": ""3711191055483541011"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""darak_mutant.png"", ""name_zh"": ""阿诺拉之影"", ""name_en"": ""Rune of Falstead Darak (Mutated)"",
    ""desc_zh"": ""“阿诺拉，别走，别离开我！我们还能回马林，还为时不晚！”\n在 8 米内的尸体上召出颠覆者达拉克（变异）为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Falstead Darak (Mutated) from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""executioner"", ""slot"": 8, ""npc"": ""1859337488004007071"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""executioner.png"", ""name_zh"": ""背弃的誓言"", ""name_en"": ""Rune of Broken Vow"",
    ""desc_zh"": ""埃尔德里克，第一个饮下污血并让它屈从于自己的人。试炼夺走了他的死亡，只留下疯狂。\n在 8 米内的尸体上召出背誓人为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Broken Vow from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""ex_guard_mutant"", ""slot"": 9, ""npc"": ""516271641842438504"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""ex_guard_mutant.png"", ""name_zh"": ""为国捐躯"", ""name_en"": ""Rune of Torn Watchman"",
    ""desc_zh"": ""圣城守卫的军官，染了灾疠还想瞒着。等别人发现时，已经只能送他安息。\n在 8 米内的尸体上召出变异瞭望手为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Torn Watchman from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""plague_bear"", ""slot"": 10, ""npc"": ""4609827246441455822"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""plague_bear.png"", ""name_zh"": ""谷地之女"", ""name_en"": ""Rune of the Lost Huntress"",
    ""desc_zh"": ""在 8 米内的尸体上召出失落女猎手为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon the Lost Huntress from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""plagued_leader"", ""slot"": 11, ""npc"": ""560735523336155764"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""plagued_leader.png"", ""name_zh"": ""不光彩的退役"", ""name_en"": ""Rune of Torn Colossus"",
    ""desc_zh"": ""灾疠早已夺去这位守卫军官的灵魂，只剩躯体还在走动。\n在 8 米内的尸体上召出变异巨人为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Torn Colossus from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""plagued_warrick"", ""slot"": 12, ""npc"": ""3633585013080655457"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""plagued_warrick.png"", ""name_zh"": ""染疫憎恶"", ""name_en"": ""Rune of Wallowing Husk"",
    ""desc_zh"": ""一团乱窜的血肉和四肢。它有牙齿，而且异常饥饿。\n在 8 米内的尸体上召出堕落外壳为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Wallowing Husk from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""riven_twins"", ""slot"": 13, ""npc"": ""28886172581790096"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""riven_twins.png"", ""name_zh"": ""血脉折磨"", ""name_en"": ""Rune of the Riven Twins"",
    ""desc_zh"": ""采石场的囚犯说，这对逃犯是「我们当中最坏的」。他们躲在无名山口的塞利姆密室里。\n在 8 米内的尸体上召出分裂双子为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon the Riven Twins from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""spider_bat"", ""slot"": 14, ""npc"": ""1782536985815069009"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""spider_bat.png"", ""name_zh"": ""山门之后"", ""name_en"": ""Rune of the Winged Mother"",
    ""desc_zh"": ""宗教裁判所砸开山门，恶魔从凯伦涌了出来。这是其中最大的一只。\n在 8 米内的尸体上召出飞翼母虫为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon the Winged Mother from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""swamp_giant"", ""slot"": 15, ""npc"": ""3772807866648546688"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""swamp_giant.png"", ""name_zh"": ""骸骨头冠"", ""name_en"": ""Rune of Nith Leviathan"",
    ""desc_zh"": ""沼泽深处的尼斯巨兽。它的头骨是整个尼斯族最宝贵的饰品。\n在 8 米内的尸体上召出尼斯巨魔为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Nith Leviathan from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""winged_brood_big"", ""slot"": 16, ""npc"": ""1200166940266087643"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""winged_brood_big.png"", ""name_zh"": ""灾祸暗涌"", ""name_en"": ""Rune of Bile Wretch"",
    ""desc_zh"": ""山门毁了以后，蝙蝠怪物像潮水一样涌遍全岛。这是其中最狂暴的一只。\n在 8 米内的尸体上召出憎恨恶徒为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Bile Wretch from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""winged_brood_small"", ""slot"": 17, ""npc"": ""250665261655273955"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""winged_brood_small.png"", ""name_zh"": ""猩红掠影"", ""name_en"": ""Rune of Blood Wraith"",
    ""desc_zh"": ""同一群蝙蝠怪物里最敏捷的那只，狂暴不输大个的。\n在 8 米内的尸体上召出血腥幽魂为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Blood Wraith from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""winged_brood_chicken"", ""slot"": 18, ""npc"": ""4007909579431640297"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""winged_brood_chicken.png"", ""name_zh"": ""切肉的造物"", ""name_en"": ""Rune of Winged Broodling"",
    ""desc_zh"": ""据说由神祇所创造，专门用来切割血肉。\n在 8 米内的尸体上召出飞翼幼虫为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Winged Broodling from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""balak_taw_champion"", ""slot"": 19, ""npc"": ""720713689856393981"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""balak_taw_champion.png"", ""name_zh"": ""啄位之战"", ""name_en"": ""Rune of the Unbreakable Egg"",
    ""desc_zh"": ""巴勒陶羽衣部族的树梢王者，谁也没能把这位勇士啄下去。\n在 8 米内的尸体上召出不破之卵为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon the Unbreakable Egg from a corpse within 8 meters to fight for you (maximum 1 active).""
  },
  {
    ""key"": ""lumberjack_giant"", ""slot"": 20, ""npc"": ""2297846317056414033"", ""enabled"": true, ""max_active"": 1, ""health_scale"": 0.05,
    ""icon"": ""lumberjack_giant.png"", ""name_zh"": ""一分为二"", ""name_en"": ""Rune of Serrated Mother"",
    ""desc_zh"": ""收割者女巨人。遇上她的人被一击劈成两半，要两名守卫才抬得回来。\n在 8 米内的尸体上召出齿刃之母为你作战（同时最多 1 个）。"",
    ""desc_en"": ""Summon Serrated Mother from a corpse within 8 meters to fight for you (maximum 1 active).""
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

        // T-024: an older file (e.g. T-015's two runes) still gets every default rune whose key and slot are both unused there,
        // so new Boss runes arrive without deleting the file. The file itself is not rewritten; "enabled": false turns one off.
        internal static BossRuneRule[] WithMissingDefaults(BossRuneRule[] rules, out string[] added)
        {
            var keys = new HashSet<string>(rules.Select(r => r.Key), StringComparer.Ordinal);
            var slots = new HashSet<int>(rules.Select(r => r.Slot));
            var extra = Parse(DefaultJson, out _, out _).Where(d => !keys.Contains(d.Key) && !slots.Contains(d.Slot)).ToArray();
            added = extra.Select(d => d.Key).ToArray();
            return rules.Concat(extra).ToArray();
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

        // Selects the default runes to pre-socket into the Necromancy Codex: prefers Warrick and Echo Knight,
        // and falls back to the first two enabled slots if neither is enabled (so 21 Boss runes never overflow slots).
        internal static string[] SelectCodexRuneKeys(IEnumerable<(string Key, int Slot)> enabled)
        {
            var list = enabled?.OrderBy(r => r.Slot).ToArray() ?? Array.Empty<(string Key, int Slot)>();
            if (list.Length == 0) return Array.Empty<string>();
            var preferred = CodexDefaultRuneKeys
                .Where(k => list.Any(r => string.Equals(r.Key, k, StringComparison.Ordinal)))
                .ToArray();
            if (preferred.Length > 0) return preferred;
            return list.Take(CodexDefaultRuneKeys.Length).Select(r => r.Key).ToArray();
        }
    }
}
