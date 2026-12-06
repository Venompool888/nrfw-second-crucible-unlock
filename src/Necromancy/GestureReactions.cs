using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Necromancy
{
    // T-014: "which summon x which gesture -> which move". Pure data and decisions, no game types, so the offline
    // tests (tests/NecromancyReactionTests) and the metadata audit can compile this file alone.
    internal enum ReactionPick { First, Random, Cycle }

    internal sealed class ReactionRule
    {
        internal int Index;              // 1-based position in the file, used in logs and as the cycle key
        internal string Name = "";
        internal string Who = "";        // original who text, for logs
        internal long[] Npcs = Array.Empty<long>();
        internal string[] Profiles = Array.Empty<string>();
        internal string[] Tiers = Array.Empty<string>();
        internal bool Any;
        internal long Gesture;
        internal long[] Actions = Array.Empty<long>();
        internal ReactionPick Pick = ReactionPick.First;
        internal int CooldownSeconds = GestureReactions.DefaultCooldownSeconds;

        internal string Label => "#" + Index + (Name.Length > 0 ? "(" + Name + ")" : "");
    }

    internal sealed class ReactionTable
    {
        internal readonly ReactionRule[] Rules;
        internal readonly string[] Errors;   // rejected rules, one line each; the rest of the table still loads

        internal ReactionTable(ReactionRule[] rules, string[] errors) { Rules = rules; Errors = errors; }

        internal bool HasGesture(long gesture)
        {
            if (gesture <= 0) return false;
            foreach (var r in Rules) if (r.Gesture == gesture) return true;
            return false;
        }

        internal bool UsesProfiles
        {
            get { foreach (var r in Rules) if (r.Profiles.Length > 0) return true; return false; }
        }
    }

    internal static class GestureReactions
    {
        internal const string FileName = "NRFWNecromancyReactions.json";
        internal const int DefaultCooldownSeconds = 3;   // T-012's per-minion cooldown
        internal const int MaxCooldownSeconds = 600;
        internal const int MaxActionsPerRule = 16;
        internal const int MaxRules = 256;

        // T-161 (port T-139): Broken Vow Salute gesture binding (detach shield, or re-attach when the shield minion is still alive).
        internal const long ExecutionerNpc = 1859337488004007071L;             // npcExecutioner (背誓人)
        internal const long SaluteGesture = 1098964258206622719L;              // saluteGestureData (敬礼)
        internal const long ExecutionerShieldDetachAction = 456445854451197738L; // executionerShieldDetachData
        internal const long ExecutionerShieldAttachAction = 1414437477950141257L; // executionerShieldAttachData

        internal static long ResolveExecutionerShieldAction(long actionGuid, bool hasAliveChildMinion) =>
            actionGuid == ExecutionerShieldDetachAction && hasAliveChildMinion
                ? ExecutionerShieldAttachAction
                : actionGuid;

        // who keys, most specific first. A rule matches a minion with its most specific key that fits.
        internal const int SpecNpc = 3, SpecProfile = 2, SpecTier = 1, SpecAny = 0, NoMatch = -1;

        // Enemy tiers as RaiseMinionActionData scales them (HealthMultiplierBoss/Giant/Elite/Normal). The runtime value
        // is NpcData.EnemyType.ToString(), compared case-insensitively; reaction logs print it for every minion.
        internal static readonly string[] KnownTiers = { "boss", "giant", "elite", "normal" };

        internal static int Specificity(ReactionRule rule, long npc, string profile, string tier)
        {
            if (npc > 0 && Array.IndexOf(rule.Npcs, npc) >= 0) return SpecNpc;
            if (!string.IsNullOrEmpty(profile) && ContainsIgnoreCase(rule.Profiles, profile)) return SpecProfile;
            if (!string.IsNullOrEmpty(tier) && ContainsIgnoreCase(rule.Tiers, tier)) return SpecTier;
            return rule.Any ? SpecAny : NoMatch;
        }

        // Most specific rule for this gesture and minion; ties go to the rule that comes first in the file. Null = the
        // minion does not react.
        internal static ReactionRule Match(ReactionTable table, long gesture, long npc, string profile, string tier)
        {
            if (table == null || gesture <= 0) return null;
            ReactionRule best = null;
            int bestSpec = NoMatch;
            foreach (var rule in table.Rules)
            {
                if (rule.Gesture != gesture) continue;
                int spec = Specificity(rule, npc, profile, tier);
                if (spec > bestSpec) { best = rule; bestSpec = spec; }
            }
            return best;
        }

        // FP raw values are 16.16 fixed point. 0 s never blocks; a clock that went backwards (new session) never blocks.
        internal static bool CooldownElapsed(long lastRaw, long nowRaw, int seconds) =>
            seconds <= 0 || nowRaw < lastRaw || nowRaw - lastRaw >= (long)seconds << 16;

        // Index into rule.Actions. random is a hash of (minion, sim time): no game RNG is touched, so the simulation
        // state is unchanged. cycle uses the caller's per-(minion, rule) counter.
        internal static int PickIndex(ReactionPick pick, int count, ulong minion, long nowRaw, int cycleCount)
        {
            if (count <= 1) return 0;
            switch (pick)
            {
                case ReactionPick.Cycle: return (int)((uint)cycleCount % (uint)count);
                case ReactionPick.Random: return (int)(Mix(minion ^ unchecked((ulong)nowRaw)) % (ulong)count);
                default: return 0;
            }
        }

        private static ulong Mix(ulong z)
        {
            z = unchecked(z + 0x9E3779B97F4A7C15UL);
            z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
            return z ^ (z >> 31);
        }

        // ---- default table -----------------------------------------------------------------

        // Built-in table when the file cannot be read: the same rules as a freshly written file (T-012's Warrick rule first,
        // then T-024's per-Boss rules). T-012's single rule only if that text ever failed to parse.
        internal static ReactionTable Default(long gesture, long action) => Parse(DefaultJson(gesture, action), out _) ?? new(new[]
        {
            new ReactionRule
            {
                Index = 1, Name = "warrick-bestial-power", Who = NecromancyPolicy.WarrickBossNpc + "," + NecromancyPolicy.WarrickEnemyNpc,
                Npcs = new[] { NecromancyPolicy.WarrickBossNpc, NecromancyPolicy.WarrickEnemyNpc },
                Gesture = gesture, Actions = new[] { action },
            },
        }, Array.Empty<string>());

        // GUIDs from the old roar_gesture / roar_action settings when they are GUIDs; otherwise the T-012 defaults.
        internal static long SeedGuid(string setting, string fallback)
        {
            long? g = NecromancyPolicy.RoarAssetGuid(setting);
            return g is long v && v > 0 ? v : long.Parse(fallback, CultureInfo.InvariantCulture);
        }

        // T-024: the other Boss rules after T-012's Warrick rule. Same three gestures for every Boss: bestialPower = signature move,
        // fisticuffs = cycle of three ordinary attacks, comeHere = taunt (or a gap closer). Only moves from each NpcData's own AI table.
        internal const string BossRulesJson = @"    {
      // 沃里克 fisticuffs：下劈短震波 mutantSoldierAttackOverheadShortAOEData
      ""name"": ""warrick-fisticuffs"",
      ""who"": [""2680182020363611965"", ""670058593051072033""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""1578638975510328898""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 沃里克「过来」：嘲讽 mutantSoldierTauntGrowlData
      ""name"": ""warrick-come-here-taunt"",
      ""who"": [""2680182020363611965"", ""670058593051072033""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""2599707175916694820""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 回声骑士凶残之力：二阶段 Ability B
      ""name"": ""echo-knight-bestial-power"",
      ""who"": [""790324362694538264"", ""3396401964116667469""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""1474956333765437885""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 回声骑士 fisticuffs 轮流：三连横扫 / 前冲 / 背后攻击
      ""name"": ""echo-knight-fisticuffs-cycle"",
      ""who"": [""790324362694538264"", ""3396401964116667469""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""2908228002438339425"", ""2814110073010214213"", ""2209306885487320688""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 回声骑士「过来」：嘲讽 echoKnightTauntData
      ""name"": ""echo-knight-come-here-taunt"",
      ""who"": [""790324362694538264"", ""3396401964116667469""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""2653262915339319819""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 回声骑士塞维昂（骑马）凶残之力：echoKnightMountedAttackHAttackData
      ""name"": ""echo-knight-mounted-bestial-power"",
      ""who"": [""1477811819341278935"", ""2738765933688267767""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""3330710524682138113""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 回声骑士塞维昂（骑马） fisticuffs 轮流：echoKnightMountedAttackBAttackData / echoKnightMountedAttackDAttackData / echoKnightMountedAttackIAttackData
      ""name"": ""echo-knight-mounted-fisticuffs-cycle"",
      ""who"": [""1477811819341278935"", ""2738765933688267767""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""1678126179399710284"", ""376640233826081263"", ""1510855384059333266""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 回声骑士塞维昂（骑马）「过来」：echoKnightMountedTauntAData
      ""name"": ""echo-knight-mounted-come-here"",
      ""who"": [""1477811819341278935"", ""2738765933688267767""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""556892346899452218""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 凶牙凶残之力：boarMutatedAttackHAttackData
      ""name"": ""boar-mutated-bestial-power"",
      ""who"": [""862371538472989869"", ""4141079327784008269""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""2742352763019362031""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 凶牙 fisticuffs 轮流：boarMutatedAttackAAttackSTARTData / boarMutatedAttackCAttackData / boarMutatedAttackDAttackData
      ""name"": ""boar-mutated-fisticuffs-cycle"",
      ""who"": [""862371538472989869"", ""4141079327784008269""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""78338457550092628"", ""3214106441121170206"", ""168999765802654522""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 凶牙「过来」：boarMutatedTauntData
      ""name"": ""boar-mutated-come-here"",
      ""who"": [""862371538472989869"", ""4141079327784008269""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""4437030628874552569""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 黄金泰坦凶残之力：bruteGoldenKnightJumpAttackData
      ""name"": ""golden-knight-bestial-power"",
      ""who"": [""502304155742368158""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""4563757755951129464""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 黄金泰坦 fisticuffs 轮流：swampGiantKickAttackData / swampGiantSwipeAttackData / swampGiantWideSlamData
      ""name"": ""golden-knight-fisticuffs-cycle"",
      ""who"": [""502304155742368158""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""721609234534142934"", ""782361347813070166"", ""993652995813804781""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 黄金泰坦「过来」：prisonerBruteTauntData
      ""name"": ""golden-knight-come-here"",
      ""who"": [""502304155742368158""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""2367677923289416380""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 看守人凶残之力：careTakerMeleeULTAttackData
      ""name"": ""caretaker-bestial-power"",
      ""who"": [""3838432668754408337"", ""226253829310740420""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""2591620017117477565""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 看守人 fisticuffs 轮流：careTakerAttackBVar1AttackData / careTakerRangedSpearAttackData / careTakerMeleeAggressiveAttack2Data
      ""name"": ""caretaker-fisticuffs-cycle"",
      ""who"": [""3838432668754408337"", ""226253829310740420""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""3294458358906887820"", ""17470853251873356"", ""1420918976381614647""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 看守人「过来」：careTakerRangedSpearAttackData（没有嘲讽，用普通攻击）
      ""name"": ""caretaker-come-here"",
      ""who"": [""3838432668754408337"", ""226253829310740420""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""17470853251873356""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 颠覆者达拉克凶残之力：executionerDelayedAttackData
      ""name"": ""darak-bestial-power"",
      ""who"": [""4166412503582687576"", ""2548682731876749065"", ""606612741590409033""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""2294345007310591006""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 颠覆者达拉克 fisticuffs 轮流：executionerKick / executionerShieldAttack / executionerSwordComboAAttackAData
      ""name"": ""darak-fisticuffs-cycle"",
      ""who"": [""4166412503582687576"", ""2548682731876749065"", ""606612741590409033""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""2353964056617541049"", ""1929783727084367625"", ""1437714001946291739""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 颠覆者达拉克「过来」：darakTaunt
      ""name"": ""darak-come-here"",
      ""who"": [""4166412503582687576"", ""2548682731876749065"", ""606612741590409033""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""4087200344671401577""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 颠覆者达拉克（变异）凶残之力：darakMutantBurrowAoEAttackData
      ""name"": ""darak-mutant-bestial-power"",
      ""who"": [""3711191055483541011"", ""1224234026857907349""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""4431415237083293205""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 颠覆者达拉克（变异） fisticuffs 轮流：darakMutantFanSlamAttackData / darakMutantPotShotAttackData / darakMutantThrustAttackData
      ""name"": ""darak-mutant-fisticuffs-cycle"",
      ""who"": [""3711191055483541011"", ""1224234026857907349""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""2989022521730199783"", ""740461826271644184"", ""4208534601512120577""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 颠覆者达拉克（变异）「过来」：darakMutantLeapAttackData
      ""name"": ""darak-mutant-come-here"",
      ""who"": [""3711191055483541011"", ""1224234026857907349""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""4515534079262293995""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 背誓人凶残之力：executionerShieldAOEAttack
      ""name"": ""executioner-bestial-power"",
      ""who"": [""1859337488004007071""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""2433196029307381718""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 背誓人 fisticuffs 轮流：executionerRetimedKick / executionerRetimedSpinAttackBackwardsData / executionerRetimedSwordComboAttackData
      ""name"": ""executioner-fisticuffs-cycle"",
      ""who"": [""1859337488004007071""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""1783737157397681255"", ""3939946759371021084"", ""1458274227079559522""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 背誓人「过来」：executionerMeleeRunAttack
      ""name"": ""executioner-come-here"",
      ""who"": [""1859337488004007071""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""1565993152075053209""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 背誓人「敬礼」：放下小盾怪物 executionerShieldDetachData（小盾存活时再次敬礼改放 executionerShieldAttachData 装回）
      ""name"": ""executioner-salute-shield-detach"",
      ""who"": [""1859337488004007071""],
      ""gesture"": ""1098964258206622719"",
      ""action"": [""456445854451197738""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 变异瞭望手凶残之力：mutantSoldierAttack360ForwardData
      ""name"": ""ex-guard-mutant-bestial-power"",
      ""who"": [""516271641842438504"", ""1599542291502781369""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""275675078445978711""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 变异瞭望手 fisticuffs 轮流：mutantSoldierAttackOverheadShortData / mutantSoldierAttackSlashAData / mutantSoldierAttackStabData
      ""name"": ""ex-guard-mutant-fisticuffs-cycle"",
      ""who"": [""516271641842438504"", ""1599542291502781369""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""4409774158410383264"", ""1405736869745426780"", ""3299406226319704618""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 变异瞭望手「过来」：mutantSoldierTauntGrowlData
      ""name"": ""ex-guard-mutant-come-here"",
      ""who"": [""516271641842438504"", ""1599542291502781369""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""2599707175916694820""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 失落女猎手凶残之力：plagueBear2swipesAndAOEAttackData
      ""name"": ""plague-bear-bestial-power"",
      ""who"": [""4609827246441455822"", ""4012468409708932202"", ""26884799817207465""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""4486227280117809127""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 失落女猎手 fisticuffs 轮流：plagueBear3BiteComboAttackData / plagueBearPawSlashAttackData / plagueBearSingleStompAttackData
      ""name"": ""plague-bear-fisticuffs-cycle"",
      ""who"": [""4609827246441455822"", ""4012468409708932202"", ""26884799817207465""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""972844943133110546"", ""3143822763331403243"", ""1525640757811490383""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 失落女猎手「过来」：plagueBearGapCloserAttackData
      ""name"": ""plague-bear-come-here"",
      ""who"": [""4609827246441455822"", ""4012468409708932202"", ""26884799817207465""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""2398488195880415653""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 变异巨人凶残之力：plaguedLeaderCCWSpinAttackData
      ""name"": ""plagued-leader-bestial-power"",
      ""who"": [""560735523336155764"", ""3105414258913468684"", ""2855491231924840801"", ""4088766867628716804""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""2522477113008065336""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 变异巨人 fisticuffs 轮流：plaguedLeaderCWSpinAttackData / plaguedLeaderThrustAttackData / plaguedLeaderThrustFastAttackData
      ""name"": ""plagued-leader-fisticuffs-cycle"",
      ""who"": [""560735523336155764"", ""3105414258913468684"", ""2855491231924840801"", ""4088766867628716804""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""2563019226186200094"", ""1409978525134091676"", ""3853483896776153524""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 变异巨人「过来」：plaguedLeaderShieldRushAttackData
      ""name"": ""plagued-leader-come-here"",
      ""who"": [""560735523336155764"", ""3105414258913468684"", ""2855491231924840801"", ""4088766867628716804""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""1886967718903485612""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 堕落外壳凶残之力：mutantSoldierAttackLeapData
      ""name"": ""plagued-warrick-bestial-power"",
      ""who"": [""3633585013080655457""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""2591609858920008649""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 堕落外壳 fisticuffs 轮流：mutantSoldierAttackOverheadData / mutantSoldierAttackQuickSlashesData / mutantSoldierAttackStabData
      ""name"": ""plagued-warrick-fisticuffs-cycle"",
      ""who"": [""3633585013080655457""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""198009363792968272"", ""2606844618889082057"", ""3299406226319704618""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 堕落外壳「过来」：mutantSoldierTauntRoarData
      ""name"": ""plagued-warrick-come-here"",
      ""who"": [""3633585013080655457""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""1053738360981822980""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 分裂双子凶残之力：rivenTwinsPlagueSplashData
      ""name"": ""riven-twins-bestial-power"",
      ""who"": [""28886172581790096"", ""3508215469110425072""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""4490584896833203622""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 分裂双子 fisticuffs 轮流：rivenTwinsKickAttackData / rivenTwinsSwipeAttackData / rivenTwinsWideSlamData
      ""name"": ""riven-twins-fisticuffs-cycle"",
      ""who"": [""28886172581790096"", ""3508215469110425072""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""223081253580942293"", ""559405197174906178"", ""2927389785869725319""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 分裂双子「过来」：rivenTwinsTauntData
      ""name"": ""riven-twins-come-here"",
      ""who"": [""28886172581790096"", ""3508215469110425072""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""1526033637038763094""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 飞翼母虫凶残之力：spiderBatWingSlamAOEAttackData
      ""name"": ""spider-bat-bestial-power"",
      ""who"": [""1782536985815069009""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""3740804036365091952""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 飞翼母虫 fisticuffs 轮流：spiderBatClawSwipeRightAttackData / spiderBatLungeAndBiteAttackData / spiderBatVerticalClawSlapAttackData
      ""name"": ""spider-bat-fisticuffs-cycle"",
      ""who"": [""1782536985815069009""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""745587899467888719"", ""794392580857765749"", ""1772830737890019813""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 飞翼母虫「过来」：spiderBatScreamAttackData
      ""name"": ""spider-bat-come-here"",
      ""who"": [""1782536985815069009""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""3012697206780692174""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 尼斯巨魔凶残之力：swampGiantWideSlamComboData
      ""name"": ""swamp-giant-bestial-power"",
      ""who"": [""3772807866648546688""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""3754485609438543485""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 尼斯巨魔 fisticuffs 轮流：swampGiantKickAttackData / swampGiantSlamAttackData / swampGiantSwipeAttackData
      ""name"": ""swamp-giant-fisticuffs-cycle"",
      ""who"": [""3772807866648546688""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""721609234534142934"", ""2652156927512819048"", ""782361347813070166""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 尼斯巨魔「过来」：swampGiantSlamAttackData（没有嘲讽，用普通攻击）
      ""name"": ""swamp-giant-come-here"",
      ""who"": [""3772807866648546688""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""2652156927512819048""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 憎恨恶徒凶残之力：chickenBatSlamData
      ""name"": ""winged-brood-big-bestial-power"",
      ""who"": [""1200166940266087643"", ""4223985262253167020""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""4064947395876891487""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 憎恨恶徒 fisticuffs 轮流：chickenBat3HitComboAdvancedStartData / chickenBatSingleLegKickAdvancedData / chickenBatSwipeRAdvancedData
      ""name"": ""winged-brood-big-fisticuffs-cycle"",
      ""who"": [""1200166940266087643"", ""4223985262253167020""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""4162580569499708744"", ""2077391247948874616"", ""173333227173320089""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 憎恨恶徒「过来」：chickenBatTauntScream
      ""name"": ""winged-brood-big-come-here"",
      ""who"": [""1200166940266087643"", ""4223985262253167020""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""4180225410400851684""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 血腥幽魂凶残之力：chickenBatDropAttackAdvancedData
      ""name"": ""winged-brood-small-bestial-power"",
      ""who"": [""250665261655273955"", ""4435584922210638885"", ""2580689295340742114""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""3649614812621788449""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 血腥幽魂 fisticuffs 轮流：chickenBatBackAttackData / chickenBatBiteAdvancedData / chickenBatSingleLegKickAdvancedData
      ""name"": ""winged-brood-small-fisticuffs-cycle"",
      ""who"": [""250665261655273955"", ""4435584922210638885"", ""2580689295340742114""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""2262447208311675762"", ""2939498781888355461"", ""2077391247948874616""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 血腥幽魂「过来」：chickenBatTauntScream
      ""name"": ""winged-brood-small-come-here"",
      ""who"": [""250665261655273955"", ""4435584922210638885"", ""2580689295340742114""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""4180225410400851684""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 飞翼幼虫凶残之力：chickenBatDropAttackData
      ""name"": ""winged-brood-chicken-bestial-power"",
      ""who"": [""4007909579431640297"", ""2363163903645806430"", ""4580368954243740431"", ""4306721280068359002""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""500945742634555537""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 飞翼幼虫 fisticuffs 轮流：chickenBatBiteAttackData / chickenBatSingleLegKickData / chickenBatSwipeRAttackData
      ""name"": ""winged-brood-chicken-fisticuffs-cycle"",
      ""who"": [""4007909579431640297"", ""2363163903645806430"", ""4580368954243740431"", ""4306721280068359002""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""1541038262900911044"", ""1846540201283193385"", ""4410301131251317606""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 飞翼幼虫「过来」：chickenBatTauntScream
      ""name"": ""winged-brood-chicken-come-here"",
      ""who"": [""4007909579431640297"", ""2363163903645806430"", ""4580368954243740431"", ""4306721280068359002""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""4180225410400851684""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 不破之卵凶残之力：balakTawBruiserChampionJumpAoESlamActionData
      ""name"": ""balak-taw-champion-bestial-power"",
      ""who"": [""720713689856393981"", ""1874155247955940563""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""1790584737084974105""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 不破之卵 fisticuffs 轮流：wpnBalakTawChampionHammerAttackAData / wpnBalakTawChampionHammerAttackBData / wpnBalakTawChampionAxeAttackCData
      ""name"": ""balak-taw-champion-fisticuffs-cycle"",
      ""who"": [""720713689856393981"", ""1874155247955940563""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""2711629055155117308"", ""1827665617555756457"", ""2856452298438604858""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 不破之卵「过来」：balakTawBruiserGreatHammerTauntActionData
      ""name"": ""balak-taw-champion-come-here"",
      ""who"": [""720713689856393981"", ""1874155247955940563""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""742089578604005056""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 齿刃之母凶残之力：lumberjackGiantFemalePlagueSplashData
      ""name"": ""lumberjack-giant-bestial-power"",
      ""who"": [""2297846317056414033""],
      ""gesture"": ""2126111680215882670"",
      ""action"": [""741019302620081214""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 齿刃之母 fisticuffs 轮流：lumberjackGiantHorizontalComboData / lumberjackGiantKickAttackData / lumberjackGiantThrustAttackData
      ""name"": ""lumberjack-giant-fisticuffs-cycle"",
      ""who"": [""2297846317056414033""],
      ""gesture"": ""1770795828947168763"",
      ""action"": [""3172297239832924782"", ""383980521036458720"", ""1592644380292168829""],
      ""pick"": ""cycle"",
      ""cooldown"": 3,
      ""mode"": ""force""
    },
    {
      // 齿刃之母「过来」：lumberjackGiantTauntActionData
      ""name"": ""lumberjack-giant-come-here"",
      ""who"": [""2297846317056414033""],
      ""gesture"": ""2294983198120055393"",
      ""action"": [""3094760022309420973""],
      ""pick"": ""first"",
      ""cooldown"": 3,
      ""mode"": ""force""
    }
";

        internal static string DefaultJson(long gesture, long action)
        {
            var sb = new StringBuilder();
            sb.Append("// NRFW Necromancy 表情反应表（T-014）。改完存盘，下次进游戏或读档时生效。\n");
            sb.Append("// 发表情时，你召出的每只随从各自找一条最具体的规则，放规则里的招；没有规则的随从不受影响。\n");
            sb.Append("//\n");
            sb.Append("// 每条规则：\n");
            sb.Append("//   who      匹配哪些随从，可写一个或一组，优先级从高到低：\n");
            sb.Append("//              \"2680182020363611965\"  NPC 资产 GUID（十进制）\n");
            sb.Append("//              \"profile:warrick\"      T-013 的召唤物配置名（T-013 合入前不会匹配）\n");
            sb.Append("//              \"tier:boss\"            敌人档位 boss / giant / elite / normal\n");
            sb.Append("//              \"*\"                    任何随从\n");
            sb.Append("//   gesture  表情资产 GUID。已知：凶残之力 bestialPower = 2126111680215882670，\n");
            sb.Append("//            fisticuffs = 1770795828947168763，敬礼 salute = 1098964258206622719。不知道 GUID 时随便做个表情，日志会写出 gesture GUID=…\n");
            sb.Append("//   action   动作（ActionData）GUID，一个或一组（最多 16 个）。招式生成的震波实体不是动作，填了日志会报实际类型。\n");
            sb.Append("//   pick     有多个 action 时怎么选：first（默认）/ random / cycle（轮流）\n");
            sb.Append("//   cooldown 每只随从的冷却秒数，默认 3，0 = 不冷却，最多 600\n");
            sb.Append("//   mode     force（默认，立即打断当前动作执行）。prefer 还没做。\n");
            sb.Append("//   name     可选，日志里显示的名字\n");
            sb.Append("//\n");
            sb.Append("// GUID 请写成带引号的字符串，避免编辑器把大整数改掉。写错的规则会被跳过并在 NRFWNecromancy.log 里写原因。\n");
            sb.Append("// 删掉这个文件，插件会按 MelonPreferences.cfg 里的 roar_gesture / roar_action 重新生成默认表。\n");
            sb.Append("{\n");
            sb.Append("  \"version\": 1,\n");
            sb.Append("  \"rules\": [\n");
            sb.Append("    {\n");
            sb.Append("      \"name\": \"warrick-bestial-power\",\n");
            sb.Append("      // 沃里克（Boss 版 npcWarrickBoss、巨型版 npcWarrickEnemy）\n");
            sb.Append("      \"who\": [\"" + NecromancyPolicy.WarrickBossNpc + "\", \"" + NecromancyPolicy.WarrickEnemyNpc + "\"],\n");
            sb.Append("      \"gesture\": \"" + gesture.ToString(CultureInfo.InvariantCulture) + "\",\n");
            sb.Append("      // 4386907888524794362 = 延迟范围攻击 mutantSoldierAttackDelayedAOEData；\n");
            sb.Append("      // 1578638975510328898 = 下劈短震波，2630019745959013014 = 跳劈（快）\n");
            sb.Append("      \"action\": [\"" + action.ToString(CultureInfo.InvariantCulture) + "\"],\n");
            sb.Append("      \"pick\": \"first\",\n");
            sb.Append("      \"cooldown\": 3,\n");
            sb.Append("      \"mode\": \"force\"\n");
            sb.Append("    },\n");
            sb.Append(BossRulesJson);
            sb.Append("  ]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        // Supplements missing built-in rules in memory when an existing non-empty file predates newer default bindings
        // (such as T-161 / T-139's executioner-salute-shield-detach). An intentionally emptied rules array ("rules": []) stays empty.
        internal static ReactionTable WithMissingDefaults(ReactionTable loaded, ReactionTable defaults, out string[] added)
        {
            if (loaded == null || defaults == null || loaded.Rules.Length == 0)
            {
                added = Array.Empty<string>();
                return loaded;
            }
            var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in loaded.Rules)
                if (!string.IsNullOrEmpty(r.Name)) existingNames.Add(r.Name);

            var merged = new List<ReactionRule>(loaded.Rules);
            var addedList = new List<string>();
            foreach (var d in defaults.Rules)
            {
                if (!string.IsNullOrEmpty(d.Name) && existingNames.Contains(d.Name)) continue;
                if (d.Npcs.Length > 0)
                {
                    bool allCovered = true;
                    foreach (long npc in d.Npcs)
                    {
                        if (Match(loaded, d.Gesture, npc, null, null) == null) { allCovered = false; break; }
                    }
                    if (allCovered) continue;
                }
                var copy = new ReactionRule
                {
                    Index = merged.Count + 1,
                    Name = d.Name,
                    Who = d.Who,
                    Npcs = d.Npcs,
                    Profiles = d.Profiles,
                    Tiers = d.Tiers,
                    Any = d.Any,
                    Gesture = d.Gesture,
                    Actions = d.Actions,
                    Pick = d.Pick,
                    CooldownSeconds = d.CooldownSeconds,
                };
                merged.Add(copy);
                if (!string.IsNullOrEmpty(copy.Name)) existingNames.Add(copy.Name);
                addedList.Add(copy.Name.Length > 0 ? copy.Name : copy.Label);
            }
            added = addedList.ToArray();
            return addedList.Count == 0 ? loaded : new ReactionTable(merged.ToArray(), loaded.Errors);
        }

        // ---- parsing ------------------------------------------------------------------------

        private static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        private static readonly HashSet<string> RuleKeys = new(StringComparer.Ordinal)
            { "name", "who", "gesture", "action", "pick", "cooldown", "mode" };

        // Null with fileError set: the file as a whole is unusable (bad JSON, no rules array, wrong version).
        // Otherwise a table of the valid rules; each rejected rule has one line in Errors.
        internal static ReactionTable Parse(string json, out string fileError)
        {
            fileError = null;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json ?? "", Options); }
            catch (JsonException e) { fileError = "not valid JSON: " + e.Message; return null; }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { fileError = "top level must be an object with \"rules\""; return null; }
                if (root.TryGetProperty("version", out var ver) && !(ver.ValueKind == JsonValueKind.Number && ver.TryGetInt32(out int v) && v == 1))
                { fileError = "unsupported version (expected 1)"; return null; }
                if (!root.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array)
                { fileError = "missing \"rules\" array"; return null; }

                var ok = new List<ReactionRule>();
                var errors = new List<string>();
                int index = 0;
                foreach (var item in rules.EnumerateArray())
                {
                    ++index;
                    if (index > MaxRules) { errors.Add("rules after #" + MaxRules + " ignored"); break; }
                    ReactionRule rule;
                    string error;
                    // An unpaired surrogate escape (e.g. "\uD800") is valid JSON but GetString() throws; reject just this rule.
                    try { rule = ParseRule(item, index, out error); }
                    catch (InvalidOperationException ex) { rule = null; error = "invalid text: " + ex.Message; }
                    if (rule != null) ok.Add(rule); else errors.Add("rule #" + index + ": " + error);
                }
                return new ReactionTable(ok.ToArray(), errors.ToArray());
            }
        }

        private static ReactionRule ParseRule(JsonElement e, int index, out string error)
        {
            error = null;
            if (e.ValueKind != JsonValueKind.Object) { error = "must be an object"; return null; }
            foreach (var p in e.EnumerateObject())
                if (!RuleKeys.Contains(p.Name)) { error = "unknown key \"" + p.Name + "\""; return null; }

            var rule = new ReactionRule { Index = index };
            if (e.TryGetProperty("name", out var name))
            {
                if (name.ValueKind != JsonValueKind.String) { error = "name must be a string"; return null; }
                rule.Name = (name.GetString() ?? "").Trim();
            }

            if (!e.TryGetProperty("who", out var who)) { error = "missing who"; return null; }
            var whoItems = StringList(who, out error);
            if (whoItems == null) { error = "who: " + error; return null; }
            if (whoItems.Count == 0) { error = "who is empty"; return null; }
            var npcs = new List<long>(); var profiles = new List<string>(); var tiers = new List<string>();
            foreach (string raw in whoItems)
            {
                string w = raw.Trim();
                if (w == "*") { rule.Any = true; continue; }
                if (w.StartsWith("tier:", StringComparison.OrdinalIgnoreCase))
                {
                    string t = w.Substring(5).Trim();
                    if (t.Length == 0) { error = "who \"" + w + "\": empty tier"; return null; }
                    tiers.Add(t); continue;
                }
                if (w.StartsWith("profile:", StringComparison.OrdinalIgnoreCase))
                {
                    string pr = w.Substring(8).Trim();
                    if (pr.Length == 0) { error = "who \"" + w + "\": empty profile name"; return null; }
                    profiles.Add(pr); continue;
                }
                if (TryGuid(w, out long npc)) { npcs.Add(npc); continue; }
                error = "who \"" + w + "\": expected an NPC GUID, \"tier:…\", \"profile:…\" or \"*\"";
                return null;
            }
            rule.Npcs = npcs.ToArray(); rule.Profiles = profiles.ToArray(); rule.Tiers = tiers.ToArray();
            rule.Who = string.Join(",", whoItems);

            if (!e.TryGetProperty("gesture", out var gesture)) { error = "missing gesture"; return null; }
            if (!TryGuid(gesture, out rule.Gesture)) { error = "gesture must be a positive decimal GUID"; return null; }

            if (!e.TryGetProperty("action", out var action)) { error = "missing action"; return null; }
            var actionItems = StringList(action, out error);
            if (actionItems == null) { error = "action: " + error; return null; }
            if (actionItems.Count == 0) { error = "action is empty"; return null; }
            if (actionItems.Count > MaxActionsPerRule) { error = "more than " + MaxActionsPerRule + " actions"; return null; }
            var actions = new long[actionItems.Count];
            for (int i = 0; i < actions.Length; ++i)
                if (!TryGuid(actionItems[i], out actions[i])) { error = "action \"" + actionItems[i] + "\" is not a positive decimal GUID"; return null; }
            rule.Actions = actions;

            if (e.TryGetProperty("pick", out var pick))
            {
                string pk = pick.ValueKind == JsonValueKind.String ? (pick.GetString() ?? "").Trim().ToLowerInvariant() : null;
                switch (pk)
                {
                    case "first": rule.Pick = ReactionPick.First; break;
                    case "random": rule.Pick = ReactionPick.Random; break;
                    case "cycle": rule.Pick = ReactionPick.Cycle; break;
                    default: error = "pick must be first, random or cycle"; return null;
                }
            }

            if (e.TryGetProperty("cooldown", out var cd))
            {
                if (cd.ValueKind != JsonValueKind.Number || !cd.TryGetDouble(out double s) || double.IsNaN(s) || s < 0 || s > MaxCooldownSeconds ||
                    Math.Floor(s) != s)
                { error = "cooldown must be a whole number of seconds from 0 to " + MaxCooldownSeconds; return null; }
                rule.CooldownSeconds = (int)s;
            }

            if (e.TryGetProperty("mode", out var mode))
            {
                string m = mode.ValueKind == JsonValueKind.String ? (mode.GetString() ?? "").Trim().ToLowerInvariant() : null;
                if (m == "prefer") { error = "mode prefer is not implemented yet (T-014 stage 4); use force"; return null; }
                if (m != "force") { error = "mode must be force"; return null; }
            }
            return rule;
        }

        // A string, a number, or an array of them.
        private static List<string> StringList(JsonElement e, out string error)
        {
            error = null;
            var list = new List<string>();
            if (e.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in e.EnumerateArray())
                {
                    string s = Scalar(item);
                    if (s == null) { error = "array items must be strings or numbers"; return null; }
                    list.Add(s);
                }
                return list;
            }
            string one = Scalar(e);
            if (one == null) { error = "must be a string, a number or an array"; return null; }
            list.Add(one);
            return list;
        }

        private static string Scalar(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.GetRawText(),
            _ => null,
        };

        private static bool TryGuid(JsonElement e, out long guid)
        {
            guid = 0;
            string s = Scalar(e);
            return s != null && TryGuid(s, out guid);
        }

        internal static bool TryGuid(string s, out long guid) =>
            long.TryParse((s ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out guid) && guid > 0;

        private static bool ContainsIgnoreCase(string[] items, string value)
        {
            foreach (string s in items) if (string.Equals(s, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
