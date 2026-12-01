using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    public enum HiddenBoonGroup
    {
        CoreCombat = 0,
        Revive = 1,
        SkipFloor = 2,
    }

    public sealed class HiddenBoonSpec
    {
        public long Guid { get; }
        public string Name { get; }
        public int Rarity { get; }
        public int BoonType { get; }
        public HiddenBoonGroup Group { get; }
        public long RestoredWeightRaw { get; }
        public long PrerequisiteBoonGuid { get; }
        public string Summary { get; }

        public HiddenBoonSpec(
            long guid,
            string name,
            int rarity,
            int boonType,
            HiddenBoonGroup group,
            long restoredWeightRaw,
            long prerequisiteBoonGuid,
            string summary)
        {
            Guid = guid;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Rarity = rarity;
            BoonType = boonType;
            Group = group;
            RestoredWeightRaw = restoredWeightRaw;
            PrerequisiteBoonGuid = prerequisiteBoonGuid;
            Summary = summary ?? string.Empty;
        }
    }

    // Pure whitelist/blocklist policy for restoring Weight=0 Crucible boons that have
    // verified non-empty runtime payloads in QDB/IL2CPP. Empty NYI/POC shells and
    // bounds-unsafe SetNextRoom/EndRun boons are explicitly blocked.
    public static class HiddenBoonPolicy
    {
        // Standard FP._1 weight used by 173/190 active boons in shipped QDB.
        public const long DefaultRestoredWeightRaw = 65536L;

        public static readonly HiddenBoonSpec[] Whitelist =
        {
            // Core real-logic combat boons (11 requested + 02FlameTrailNYI verified prerequisite of 03PyroclasmNYI)
            new HiddenBoonSpec(2902351326500157471L, "06RunicSacrifice", 2, 0, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "SpecialState=2 SpendHealthInsteadFocus"),
            new HiddenBoonSpec(87699802198556819L, "05VitalTransference", 3, 0, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "StatsConversionFlags=2 Health/Focus swap"),
            new HiddenBoonSpec(2862307193167218664L, "04DarkPact", 2, 1, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "SpecialState=8 SpendAllFocusOnSpecial + StatType=2"),
            new HiddenBoonSpec(1137803178330076320L, "01BerserkerNYI", 3, 3, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "SpecialState=64 OnlyFists + unarmed damage curve"),
            new HiddenBoonSpec(3388892187158920679L, "04SacralShield", 3, 1, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "ActionFlags=8 trigger -> SacralShieldStatusAModifierA"),
            new HiddenBoonSpec(3374141076331586186L, "02FlameTrailNYI", 3, 6, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 1989431564305004017L, "Verified real scaler modifier; prerequisite for 03PyroclasmNYI"),
            new HiddenBoonSpec(4457190777438040766L, "03PyroclasmNYI", 3, 6, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 3374141076331586186L, "DamageTypeFlags=2 trigger -> heat cascade"),
            new HiddenBoonSpec(21303378460571117L, "02UntamedVolleyNYI", 3, 5, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 2450811464304542762L, "DamageTypeFlags=128 trigger -> cascade"),
            new HiddenBoonSpec(2503809686373480556L, "05ElectrifiedNYI", 1, 8, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "Lightning buildup + stat-scaled shield"),
            new HiddenBoonSpec(778376723834535976L, "02CorruptedHeart", 3, 13, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "TargetType=5 damage trigger -> StatType=11 payload"),
            new HiddenBoonSpec(3703123754048556086L, "01RunicSurge", 3, 1, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "StatType=4 (+0.2) + StatType=99 (+0.5)"),
            new HiddenBoonSpec(2701985726094328268L, "01MightOfEchoes", 3, 9, HiddenBoonGroup.CoreCombat, DefaultRestoredWeightRaw, 0L, "CollectedBoonStackingBoonLogic -> StatType=11 scaling"),

            // Verified crash-safe revive boon (ConsumeStackPreventDeathBoonLogic + phoenixRebirthCascadeData)
            new HiddenBoonSpec(2092373439457192521L, "04PhoenixRebirth", 3, 6, HiddenBoonGroup.Revive, DefaultRestoredWeightRaw, 0L, "ConsumeStackPreventDeathBoonLogic + Heat explosion cascade"),

            // Verified bounds-checked skip-floor boons (SkipRoomsBoonLogic::OnInit checks r15d < runtimePlaylist.Count; SupportedInModes=[1])
            new HiddenBoonSpec(2380485671864939854L, "01ChosenFate", 0, 9, HiddenBoonGroup.SkipFloor, DefaultRestoredWeightRaw, 0L, "Skip 1 room (AdvanceToNextFloor, Roguelite only)"),
            new HiddenBoonSpec(3473940042595370686L, "01TamedFate", 1, 9, HiddenBoonGroup.SkipFloor, DefaultRestoredWeightRaw, 0L, "Skip 2 rooms (RoomsToSkip=1 + Advance, Roguelite only)"),
            new HiddenBoonSpec(3773003186928552234L, "01NecessaryCowardice", 2, 9, HiddenBoonGroup.SkipFloor, DefaultRestoredWeightRaw, 0L, "Skip 3 rooms + -15% MaxHP debuff (Roguelite only)"),
            new HiddenBoonSpec(3174344769726881049L, "03MomentOfRespite", 1, 9, HiddenBoonGroup.SkipFloor, DefaultRestoredWeightRaw, 0L, "Skip directly to Checkpoint/Liminus (Roguelite only)"),
            new HiddenBoonSpec(4600527285125664771L, "03Nemesis", 3, 9, HiddenBoonGroup.SkipFloor, DefaultRestoredWeightRaw, 0L, "Skip directly to Echo Knight Boss (Roguelite only)"),
        };

        // Empty NYI/POC shells and unsafe SetNextRoomBoonLogic/EndRunBoonLogic boons: NEVER enable.
        public static readonly long[] ExcludedBoonGuids =
        {
            // Empty NYI modifier shells (Modifiers=[])
            1659269776619311456L, // 01StormcallerNYI
            2455247063737405648L, // 02GlacialArmorNYI
            54723746798135979L,   // 02IndestructibleGearNYI
            1863939797294114655L, // 03ChainLightningNYI
            501134844363987931L,  // 04BallLightningNYI
            2811120199357809035L, // 04LightningRodNYI

            // Empty Charisma / Aura POC shells
            1377297221169990519L, // 01KnightsCharisma
            1427239551421161284L, // 01ChampionsCharisma
            1088135262694188868L, // 01KingsCharisma
            1952785076291541938L, // hellFireAuraPOC
            1591768809050580187L, // iceAuraPOC
            1578122702486822458L, // lightningAuraPOC
            1103718304594769697L, // plagueAuraPOC

            // Unsafe SetNextRoomBoonLogic (unbounded floor index r14d + 1 + rng) / EndRunBoonLogic (premature run end)
            2793907989019758282L, // 03PendingRespite
            3310139721533828091L, // 02ShortRespite
        };

        private static readonly Dictionary<long, HiddenBoonSpec> ByGuid = BuildMap();
        private static readonly HashSet<long> ExcludedSet = new HashSet<long>(ExcludedBoonGuids);

        private static Dictionary<long, HiddenBoonSpec> BuildMap()
        {
            var map = new Dictionary<long, HiddenBoonSpec>(Whitelist.Length);
            foreach (var spec in Whitelist) map.Add(spec.Guid, spec);
            return map;
        }

        public static bool IsExcluded(long boonGuid) => ExcludedSet.Contains(boonGuid);

        public static bool TryGetSpec(long boonGuid, out HiddenBoonSpec spec) => ByGuid.TryGetValue(boonGuid, out spec);

        public static bool ShouldEnableGroup(HiddenBoonGroup group, bool enableHiddenBoons, bool enableSkipFloorBoons) =>
            group switch
            {
                HiddenBoonGroup.CoreCombat => enableHiddenBoons,
                HiddenBoonGroup.Revive => enableHiddenBoons,
                HiddenBoonGroup.SkipFloor => enableSkipFloorBoons,
                _ => false,
            };

        public static bool TryGetRestoredWeightRaw(
            long boonGuid,
            bool enableHiddenBoons,
            bool enableSkipFloorBoons,
            long currentWeightRaw,
            out long restoredWeightRaw)
        {
            restoredWeightRaw = 0L;
            if (boonGuid == 0L || ExcludedSet.Contains(boonGuid)) return false;
            if (!ByGuid.TryGetValue(boonGuid, out var spec)) return false;
            if (!ShouldEnableGroup(spec.Group, enableHiddenBoons, enableSkipFloorBoons)) return false;
            // Only restore boons that are actually disabled (Weight <= 0); never overwrite active weights.
            if (currentWeightRaw > 0L || spec.RestoredWeightRaw <= 0L) return false;
            restoredWeightRaw = spec.RestoredWeightRaw;
            return true;
        }
    }
}
