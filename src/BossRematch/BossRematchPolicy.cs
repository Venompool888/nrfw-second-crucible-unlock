using System;
using System.Collections.Generic;

namespace BossRematch
{
    public enum BossMoveGroup
    {
        BoarMutated = 0,
        PlagueBear = 1,
        Executioner = 2,
        ChickenBat = 3,
        Warrick = 4,
        RivenTwins = 5,
    }

    public enum HostAssetKind
    {
        AiController = 0,
        EnemyWeapon = 1,
    }

    public sealed class OverworldBossSpec
    {
        public string Key { get; }
        public string DisplayName { get; }
        public long PrimaryStrategyGuid { get; }
        public long[] AliasStrategyGuids { get; }
        public int BossBattleType { get; }
        public int ZoneGuid { get; }
        public long[] SpawnerOverrideGuids { get; }
        public long DefeatWorldEventGuid { get; }
        public long DefeatWorldEventState { get; }
        public long DisableQuestStepGuid { get; }

        public OverworldBossSpec(
            string key,
            string displayName,
            long primaryStrategyGuid,
            long[] aliasStrategyGuids,
            int bossBattleType,
            int zoneGuid,
            long[] spawnerOverrideGuids,
            long defeatWorldEventGuid,
            long defeatWorldEventState,
            long disableQuestStepGuid = 0L)
        {
            Key = key;
            DisplayName = displayName;
            PrimaryStrategyGuid = primaryStrategyGuid;
            AliasStrategyGuids = aliasStrategyGuids ?? Array.Empty<long>();
            BossBattleType = bossBattleType;
            ZoneGuid = zoneGuid;
            SpawnerOverrideGuids = spawnerOverrideGuids ?? Array.Empty<long>();
            DefeatWorldEventGuid = defeatWorldEventGuid;
            DefeatWorldEventState = defeatWorldEventState;
            DisableQuestStepGuid = disableQuestStepGuid;
        }
    }

    public sealed class DeletedBossMoveSpec
    {
        public BossMoveGroup Group { get; }
        public string DebugName { get; }
        public long ActionGuid { get; }
        public long ComboFollowUpActionGuid { get; }
        public long[] TargetControllerGuids { get; }
        public int[] TargetGroupIndices { get; }
        public long MinDistanceRaw { get; }
        public long MaxDistanceRaw { get; }
        public long MaxAngleDegRaw { get; }
        public long CooldownRaw { get; }
        public long WeightRaw { get; }

        public DeletedBossMoveSpec(
            BossMoveGroup group,
            string debugName,
            long actionGuid,
            long[] targetControllerGuids,
            int[] targetGroupIndices,
            long minDistanceRaw,
            long maxDistanceRaw,
            long maxAngleDegRaw,
            long cooldownRaw,
            long weightRaw,
            long comboFollowUpActionGuid = 0L)
        {
            Group = group;
            DebugName = debugName;
            ActionGuid = actionGuid;
            ComboFollowUpActionGuid = comboFollowUpActionGuid;
            TargetControllerGuids = targetControllerGuids;
            TargetGroupIndices = targetGroupIndices;
            MinDistanceRaw = minDistanceRaw;
            MaxDistanceRaw = maxDistanceRaw;
            MaxAngleDegRaw = maxAngleDegRaw;
            CooldownRaw = cooldownRaw;
            WeightRaw = weightRaw;
        }
    }

    public sealed class RejectedMoveAuditSpec
    {
        public string BossName { get; }
        public string AssetName { get; }
        public long ActionGuid { get; }
        public string Reason { get; }

        public RejectedMoveAuditSpec(string bossName, string assetName, long actionGuid, string reason)
        {
            BossName = bossName;
            AssetName = assetName;
            ActionGuid = actionGuid;
            Reason = reason;
        }
    }

    public sealed class EnemyGrabSpec
    {
        public string Key { get; }
        public string DebugName { get; }
        public long PairedActionGuid { get; }
        public HostAssetKind HostKind { get; }
        public long HostAssetGuid { get; }
        public int TargetGroupIndex { get; }
        public long MinDistanceRaw { get; }
        public long MaxDistanceRaw { get; }
        public long MaxAngleDegRaw { get; }
        public long CooldownRaw { get; }
        public long WeightRaw { get; }

        public EnemyGrabSpec(
            string key,
            string debugName,
            long pairedActionGuid,
            HostAssetKind hostKind,
            long hostAssetGuid,
            int targetGroupIndex,
            long minDistanceRaw,
            long maxDistanceRaw,
            long maxAngleDegRaw,
            long cooldownRaw,
            long weightRaw)
        {
            Key = key;
            DebugName = debugName;
            PairedActionGuid = pairedActionGuid;
            HostKind = hostKind;
            HostAssetGuid = hostAssetGuid;
            TargetGroupIndex = targetGroupIndex;
            MinDistanceRaw = minDistanceRaw;
            MaxDistanceRaw = maxDistanceRaw;
            MaxAngleDegRaw = maxAngleDegRaw;
            CooldownRaw = cooldownRaw;
            WeightRaw = weightRaw;
        }
    }

    /// <summary>
    /// Pure managed policy and verified public build 22928553 GUID catalog for NRFWBossRematch.
    /// Zero IL2CPP, Unity, or MelonLoader dependencies so every rule is unit-tested offline.
    /// </summary>
    public static class BossRematchPolicy
    {
        public const string Version = "0.1.0-combo.20261203-1";
        public const string ExpectedSteamBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;
        public const long ExpectedQuantumDatabaseSize = 553621468L;

        // Public reference sample for BossBattleResetActivitySystem (verified in QDB).
        public const long BalakTawResetStrategyGuid = 138711127523032342L;
        public const long BalakTawResetActivityGuid = 950142307388159431L;

        // World event assets used by overworld Boss directors.
        public const long BossEncounterStatesWorldEventGuid = 1680808782903340618L;
        public const long BalakTawSideQuestStatesWorldEventGuid = 2067250178179490053L;

        // Quantum FP raw constants (1.0 = 65536).
        public const long FpOne = 65536L;
        public const int CondDistance = 0;
        public const int CondAngle = 1;
        public const int CmpLessOrEqual = 2;
        public const int CmpInRange = 7;

        public const int MinCooldownSeconds = 3;
        public const int MaxCooldownSeconds = 600;
        public const int DefaultCooldownSeconds = 15;

        // BossBattleState integer values verified from IL2CPP metadata.
        public const int BossStateUnavailable = 0;
        public const int BossStateInactive = 1;
        public const int BossStatePending = 2;
        public const int BossStateReseting = 3;
        public const int BossStateDefeated = 4;

        public static readonly OverworldBossSpec[] OverworldBosses =
        {
            new OverworldBossSpec(
                key: "warrick",
                displayName: "沃里克 (Warrick)",
                primaryStrategyGuid: 71944678000728249L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 10,
                zoneGuid: -863923615,
                spawnerOverrideGuids: new[] { 2334977186177059711L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 4L,
                disableQuestStepGuid: 3576308271834163450L),

            new OverworldBossSpec(
                key: "darak_outskirts",
                displayName: "达拉克·郊外 (Darak Outskirts)",
                primaryStrategyGuid: 1324814929607073867L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 20,
                zoneGuid: 1083679094,
                spawnerOverrideGuids: new[] { 3911276759053724453L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 16384L,
                disableQuestStepGuid: 1911867126368586017L),

            new OverworldBossSpec(
                key: "darak_sewer",
                displayName: "变异达拉克·下水道 (Sewer Darak)",
                primaryStrategyGuid: 1856272989380713448L,
                aliasStrategyGuids: new[] { 2588880246539232995L },
                bossBattleType: 21,
                zoneGuid: -1786011830,
                spawnerOverrideGuids: new[] { 3683125912780567530L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 128L,
                disableQuestStepGuid: 1884568070564862722L),

            new OverworldBossSpec(
                key: "riven_twins",
                displayName: "裂隙双子 (Riven Twins)",
                primaryStrategyGuid: 3165564968491659905L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 40,
                zoneGuid: 1189305842,
                spawnerOverrideGuids: new[] { 1094027255610312791L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 4096L),

            new OverworldBossSpec(
                key: "lost_huntress",
                displayName: "失落女猎手 (Lost Huntress)",
                primaryStrategyGuid: 2269303412806068251L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 60,
                zoneGuid: 387618070,
                spawnerOverrideGuids: new[] { 3940267940448712456L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 16L),

            new OverworldBossSpec(
                key: "caretaker",
                displayName: "看守人 (The Caretaker)",
                primaryStrategyGuid: 193589286115033219L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 70,
                zoneGuid: -1413532779,
                spawnerOverrideGuids: new[] { 3319619735685995009L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 512L),

            new OverworldBossSpec(
                key: "balak_taw_champion",
                displayName: "巴勒陶冠军 (Balak Taw Champion)",
                primaryStrategyGuid: 2472823646137024632L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 90,
                zoneGuid: -754681289,
                spawnerOverrideGuids: new[] { 125468782932271751L },
                defeatWorldEventGuid: BalakTawSideQuestStatesWorldEventGuid,
                defeatWorldEventState: 4L),

            new OverworldBossSpec(
                key: "winged_brood",
                displayName: "飞翼幼虫 (Winged Brood)",
                primaryStrategyGuid: 2952180672392441118L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 50,
                zoneGuid: 480458587,
                spawnerOverrideGuids: new[] { 1759096356866435797L, 2011852602781049983L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 2097152L),

            new OverworldBossSpec(
                key: "spider_horse",
                displayName: "织网魔驹 (Spider Horse)",
                primaryStrategyGuid: 2948154980826799008L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 80,
                zoneGuid: -908706334,
                spawnerOverrideGuids: new[] { 3947069413473130638L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 131072L),

            new OverworldBossSpec(
                key: "swamp_giant",
                displayName: "沼泽巨人 (Swamp Giant)",
                primaryStrategyGuid: 1592418448979780238L,
                aliasStrategyGuids: Array.Empty<long>(),
                bossBattleType: 30,
                zoneGuid: -132888070,
                spawnerOverrideGuids: new[] { 1110960100638077083L },
                defeatWorldEventGuid: BossEncounterStatesWorldEventGuid,
                defeatWorldEventState: 1L),
        };

        // Module B: 10 audited complete deleted Boss moves (non-looping, verified hitboxes/spawns/teleport).
        // 22928553 reverse join: NpcData.ControllerDataAssetRef -> EntityDataAssetRef.
        internal static readonly System.Collections.Generic.Dictionary<long, long[]> ReceiverPrototypes = new()
        {
            [2895634703520083434] = new long[] { 2469098057792173322 },
            [1448411717488949595] = new long[] { 2974101788458324728 },
            [3053135812674463754] = new long[] { 2232906608837135418, 3051644529864502207 },
            [3479520837228285190] = new long[] { 3802586458850777048 },
            [2951324610637866988] = new long[] { 4019970076171318397 },
            [389180414294562955] = new long[] { 1081185545027183981, 3844123077131761498 },
            [2167931288036491221] = new long[] { 2092142954582607516 },
            [774827447084699151] = new long[] { 895887519152665893, 3095025603241005266 },
            [3836824886329467157] = new long[] { 598999938441111287 },
            [3789382124569982324] = new long[] { 1937790481213108903 },
            [171747888185563922] = new long[] { 140027468360859047 },
            [4287851429106899768] = new long[] { 4162688844233426683 },
            [1487086897162628551] = new long[] { 1575542604781941664, 3396411001817173654 },
        };

        public static readonly DeletedBossMoveSpec[] DeletedBossMoves =
        {
            // 1. BoarMutated (凶牙): Teleport charge start (auto-follows up into boarMutatedAttackAAttackENDData).
            new DeletedBossMoveSpec(
                BossMoveGroup.BoarMutated,
                "Boar Teleport Charge Start",
                actionGuid: 3930887034832064931L,
                targetControllerGuids: new[] { 2895634703520083434L, 1448411717488949595L },
                targetGroupIndices: new[] { 0, 1 },
                minDistanceRaw: 3 * FpOne,
                maxDistanceRaw: 14 * FpOne,
                maxAngleDegRaw: 120 * FpOne,
                cooldownRaw: 12 * FpOne,
                weightRaw: (long)(1.5 * FpOne)),

            // 2-4. PlagueBear (失落女猎手): Multi poison splash, stomp combo, single bite.
            new DeletedBossMoveSpec(
                BossMoveGroup.PlagueBear,
                "PlagueBear Summon Poison Splash Multi",
                actionGuid: 2112492702733428909L,
                targetControllerGuids: new[] { 3053135812674463754L, 3479520837228285190L },
                targetGroupIndices: new[] { 1 },
                minDistanceRaw: 2 * FpOne,
                maxDistanceRaw: 12 * FpOne,
                maxAngleDegRaw: 140 * FpOne,
                cooldownRaw: 14 * FpOne,
                weightRaw: (long)(1.5 * FpOne)),

            new DeletedBossMoveSpec(
                BossMoveGroup.PlagueBear,
                "PlagueBear Stomp Combo",
                actionGuid: 1548960421427546897L,
                targetControllerGuids: new[] { 3053135812674463754L, 3479520837228285190L },
                targetGroupIndices: new[] { 1 },
                minDistanceRaw: 0L,
                maxDistanceRaw: 6 * FpOne,
                maxAngleDegRaw: 120 * FpOne,
                cooldownRaw: 14 * FpOne,
                weightRaw: (long)(1.3 * FpOne)),

            new DeletedBossMoveSpec(
                BossMoveGroup.PlagueBear,
                "PlagueBear Single Bite",
                actionGuid: 1069534664446977319L,
                targetControllerGuids: new[] { 3053135812674463754L, 3479520837228285190L },
                targetGroupIndices: new[] { 0 },
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(4.5 * FpOne),
                maxAngleDegRaw: 100 * FpOne,
                cooldownRaw: 6 * FpOne,
                weightRaw: (long)(1.4 * FpOne)),

            // 5-7. Executioner Shield (背誓人护盾): Thrown rush + Left/Right swipes (deduplicated against CrucibleUnlock).
            new DeletedBossMoveSpec(
                BossMoveGroup.Executioner,
                "Executioner Shield Being Thrown",
                actionGuid: 845794587819195911L,
                targetControllerGuids: new[] { 2951324610637866988L },
                targetGroupIndices: new[] { 0 },
                minDistanceRaw: 3 * FpOne,
                maxDistanceRaw: 12 * FpOne,
                maxAngleDegRaw: 90 * FpOne,
                cooldownRaw: 8 * FpOne,
                weightRaw: (long)(1.6 * FpOne)),

            new DeletedBossMoveSpec(
                BossMoveGroup.Executioner,
                "Executioner Shield Left Swipe",
                actionGuid: 615924519758048874L,
                targetControllerGuids: new[] { 2951324610637866988L },
                targetGroupIndices: new[] { 0 },
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(4.5 * FpOne),
                maxAngleDegRaw: 160 * FpOne,
                cooldownRaw: (long)(3.5 * FpOne),
                weightRaw: (long)(1.5 * FpOne)),

            new DeletedBossMoveSpec(
                BossMoveGroup.Executioner,
                "Executioner Shield Right Swipe",
                actionGuid: 4178070837463008124L,
                targetControllerGuids: new[] { 2951324610637866988L },
                targetGroupIndices: new[] { 0 },
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(4.5 * FpOne),
                maxAngleDegRaw: 160 * FpOne,
                cooldownRaw: (long)(3.5 * FpOne),
                weightRaw: (long)(1.5 * FpOne)),

            // 8. ChickenBat / Winged Brood (飞翼幼虫): Advanced flying charge chained into follow-up.
            new DeletedBossMoveSpec(
                BossMoveGroup.ChickenBat,
                "ChickenBat Flying Charge Advanced",
                actionGuid: 1419723014610229518L,
                targetControllerGuids: new[] { 389180414294562955L, 2167931288036491221L },
                targetGroupIndices: new[] { 0 },
                minDistanceRaw: 4 * FpOne,
                maxDistanceRaw: 16 * FpOne,
                maxAngleDegRaw: 110 * FpOne,
                cooldownRaw: 12 * FpOne,
                weightRaw: (long)(1.5 * FpOne),
                comboFollowUpActionGuid: 1601313452597030821L),

            // 9. Warrick / MutantSoldier (沃里克): Overhead short AOE (spawns executionerAOEMediumData).
            new DeletedBossMoveSpec(
                BossMoveGroup.Warrick,
                "Warrick Overhead Short AOE",
                actionGuid: 1578638975510328898L,
                targetControllerGuids: new[] { 774827447084699151L, 3836824886329467157L, 3789382124569982324L },
                targetGroupIndices: new[] { 0 },
                minDistanceRaw: 0L,
                maxDistanceRaw: 6 * FpOne,
                maxAngleDegRaw: 120 * FpOne,
                cooldownRaw: 9 * FpOne,
                weightRaw: (long)(1.5 * FpOne)),

            // 10-11. RivenTwins (裂隙双子): Multi plague splash (8x cascade) + Slam attack (2x weapon colliders).
            new DeletedBossMoveSpec(
                BossMoveGroup.RivenTwins,
                "RivenTwins Plague Splash Multi",
                actionGuid: 397759813432382409L,
                targetControllerGuids: new[] { 171747888185563922L, 4287851429106899768L },
                targetGroupIndices: new[] { 2, 3 },
                minDistanceRaw: 2 * FpOne,
                maxDistanceRaw: 12 * FpOne,
                maxAngleDegRaw: 140 * FpOne,
                cooldownRaw: 12 * FpOne,
                weightRaw: (long)(1.5 * FpOne)),

            new DeletedBossMoveSpec(
                BossMoveGroup.RivenTwins,
                "RivenTwins Slam Attack",
                actionGuid: 4609827630949383139L,
                targetControllerGuids: new[] { 171747888185563922L, 4287851429106899768L },
                targetGroupIndices: new[] { 1 },
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(5.5 * FpOne),
                maxAngleDegRaw: 120 * FpOne,
                cooldownRaw: 8 * FpOne,
                weightRaw: (long)(1.5 * FpOne)),
        };

        // Audited unsafe/incomplete moves explicitly rejected from injection.
        public static readonly RejectedMoveAuditSpec[] RejectedMoves =
        {
            new RejectedMoveAuditSpec("BoarMutated", "boarMutatedAttackAAttackENDTeleportData", 4342675607959662850L, "0 hitboxes/teleport; STARTTeleport already auto-follows up into ENDData"),
            new RejectedMoveAuditSpec("Caretaker", "careTakerBlindLoopData", 1187078218914524741L, "IsLoopingAction=true with 0 hitboxes/events; softlock risk"),
            new RejectedMoveAuditSpec("Caretaker", "careTakerTransition2AttackData", 4293370931342524508L, "0 weapon colliders, 0 spawn events, 0 projectiles"),
            new RejectedMoveAuditSpec("Caretaker", "careTakerPacingBreakerData", 1173171308897335033L, "0 weapon colliders, 0 spawn events, 0 projectiles"),
            new RejectedMoveAuditSpec("Caretaker", "careTakerAttackDAttackData", 936950752844653320L, "0 weapon colliders, 0 spawn events, 0 projectiles"),
            new RejectedMoveAuditSpec("DarakMutantHead", "darakMutantHeadLeapAttackData", 267877945282115981L, "npcDarakMutantHead has no AI controller; darakMutant does not use leftHandColliderID"),
            new RejectedMoveAuditSpec("DarakMutantHead", "darakMutantHeadSwipeAttackData", 2140943383552410167L, "npcDarakMutantHead has no AI controller; darakMutant does not use leftHandColliderID"),
        };

        // Module C: 3 zero-reference enemy grab paired actions.
        public static readonly EnemyGrabSpec[] EnemyGrabs =
        {
            new EnemyGrabSpec(
                key: "plagued_boomer_grab",
                debugName: "Plagued Boomer Grab And Explode",
                pairedActionGuid: 1853068194898358548L,
                hostKind: HostAssetKind.AiController,
                hostAssetGuid: 1487086897162628551L,
                targetGroupIndex: 0,
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(2.2 * FpOne),
                maxAngleDegRaw: 80 * FpOne,
                cooldownRaw: 12 * FpOne,
                weightRaw: (long)(1.4 * FpOne)),

            new EnemyGrabSpec(
                key: "inquisitor_halberd_grab",
                debugName: "Inquisitor Halberd Grab",
                pairedActionGuid: 1686603590952391343L,
                hostKind: HostAssetKind.EnemyWeapon,
                hostAssetGuid: 4005849407915979722L,
                targetGroupIndex: 0,
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(2.5 * FpOne),
                maxAngleDegRaw: 45 * FpOne,
                cooldownRaw: 14 * FpOne,
                weightRaw: (long)(1.3 * FpOne)),

            new EnemyGrabSpec(
                key: "deadtide_curved_sword_dash_grab",
                debugName: "DeadTide Curved Sword Dash Grab",
                pairedActionGuid: 2645188470280833217L,
                hostKind: HostAssetKind.EnemyWeapon,
                hostAssetGuid: 4091733801493987324L,
                targetGroupIndex: 0,
                minDistanceRaw: (long)(1.5 * FpOne),
                maxDistanceRaw: (long)(8.5 * FpOne),
                maxAngleDegRaw: 25 * FpOne,
                cooldownRaw: 14 * FpOne,
                weightRaw: (long)(1.3 * FpOne)),
        };

        private static readonly Dictionary<long, OverworldBossSpec> ByStrategyGuid;
        private static readonly Dictionary<long, OverworldBossSpec> BySpawnerOverrideGuid;
        private static readonly Dictionary<string, OverworldBossSpec> ByKey;
        private static readonly HashSet<long> RejectedGuidSet;

        static BossRematchPolicy()
        {
            ByStrategyGuid = new Dictionary<long, OverworldBossSpec>();
            BySpawnerOverrideGuid = new Dictionary<long, OverworldBossSpec>();
            ByKey = new Dictionary<string, OverworldBossSpec>(StringComparer.OrdinalIgnoreCase);
            foreach (var boss in OverworldBosses)
            {
                ByKey[boss.Key] = boss;
                ByStrategyGuid[boss.PrimaryStrategyGuid] = boss;
                foreach (long alias in boss.AliasStrategyGuids)
                    ByStrategyGuid[alias] = boss;
                foreach (long spawnerGuid in boss.SpawnerOverrideGuids)
                    BySpawnerOverrideGuid[spawnerGuid] = boss;
            }

            RejectedGuidSet = new HashSet<long>();
            foreach (var r in RejectedMoves)
                RejectedGuidSet.Add(r.ActionGuid);
        }

        public static bool TryGetBossByKey(string key, out OverworldBossSpec spec)
        {
            if (string.IsNullOrWhiteSpace(key)) { spec = null; return false; }
            return ByKey.TryGetValue(key.Trim(), out spec);
        }

        public static bool TryGetBossByStrategyGuid(long strategyGuid, out OverworldBossSpec spec)
            => ByStrategyGuid.TryGetValue(strategyGuid, out spec);

        public static bool TryGetBossBySpawnerOverrideGuid(long spawnerOverrideGuid, out OverworldBossSpec spec)
            => BySpawnerOverrideGuid.TryGetValue(spawnerOverrideGuid, out spec);

        public static bool IsRejectedMove(long actionGuid)
            => RejectedGuidSet.Contains(actionGuid);

        public static int ClampCooldownSeconds(int seconds)
        {
            if (seconds < MinCooldownSeconds) return MinCooldownSeconds;
            if (seconds > MaxCooldownSeconds) return MaxCooldownSeconds;
            return seconds;
        }

        /// <summary>
        /// Single-player protection: fail-closed when multiplayer peers are connected or session is online.
        /// </summary>
        public static bool IsSinglePlayerAllowed(bool? isOffline, int connectedPlayers)
        {
            if (connectedPlayers < 0 || connectedPlayers > 1) return false;
            if (isOffline.HasValue) return isOffline.Value;
            return false;
        }

        public static bool RequestFresh(long now, long until) => now <= until;

        public static bool PanelChord(bool focused, bool hub, bool held, bool f8, bool ctrl, bool shift, bool alt) =>
            focused && !hub && !held && f8 && ctrl && !shift && !alt;

        public static bool IsBossRematchEnabled(string bossKey, bool autoRematchAll, IReadOnlyCollection<string> enabledKeys)
        {
            if (string.IsNullOrWhiteSpace(bossKey) || !ByKey.ContainsKey(bossKey))
                return false;
            if (autoRematchAll)
                return true;
            if (enabledKeys == null)
                return false;
            foreach (var k in enabledKeys)
                if (string.Equals(k, bossKey, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        public static bool ShouldBypassDefeatCheck(
            long strategyGuid,
            bool singlePlayerAllowed,
            bool autoRematchAll,
            IReadOnlyCollection<string> enabledKeys,
            IReadOnlyCollection<string> pendingResetKeys)
        {
            if (!singlePlayerAllowed) return false;
            if (!TryGetBossByStrategyGuid(strategyGuid, out var spec)) return false;
            if (IsBossRematchEnabled(spec.Key, autoRematchAll, enabledKeys)) return true;
            if (pendingResetKeys != null)
            {
                foreach (var k in pendingResetKeys)
                    if (string.Equals(k, spec.Key, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            return false;
        }

        public static bool ShouldBypassSpawnerConditions(
            long spawnerOverrideGuid,
            bool singlePlayerAllowed,
            bool autoRematchAll,
            IReadOnlyCollection<string> enabledKeys,
            IReadOnlyCollection<string> pendingResetKeys)
        {
            if (!singlePlayerAllowed) return false;
            if (!TryGetBossBySpawnerOverrideGuid(spawnerOverrideGuid, out var spec)) return false;
            if (IsBossRematchEnabled(spec.Key, autoRematchAll, enabledKeys)) return true;
            if (pendingResetKeys != null)
            {
                foreach (var k in pendingResetKeys)
                    if (string.Equals(k, spec.Key, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            return false;
        }

        /// <summary>
        /// Determines whether an auto-rematch should reset a Boss director in place.
        /// Never interrupts an active fight (Pending / Active) or a resetting cycle.
        /// </summary>
        public static bool ShouldAutoResetDirector(
            int battleState,
            bool rematchEnabled,
            bool singlePlayerAllowed,
            double elapsedSecondsSinceDefeated,
            int cooldownSeconds)
        {
            if (!singlePlayerAllowed || !rematchEnabled) return false;
            if (battleState == BossStateUnavailable) return true;
            if (battleState != BossStateDefeated) return false;
            int clamped = ClampCooldownSeconds(cooldownSeconds);
            return elapsedSecondsSinceDefeated >= clamped;
        }

        /// <summary>
        /// Manual reset from Ctrl+F8: allowed in Unavailable/Defeated always; in Inactive/Pending/Reseting only when forced.
        /// </summary>
        public static bool ShouldAllowManualReset(int battleState, bool singlePlayerAllowed, bool force)
        {
            if (!singlePlayerAllowed) return false;
            if (force) return true;
            return battleState == BossStateUnavailable || battleState == BossStateDefeated;
        }

        public static bool ContainsActionGuid(IReadOnlyList<long> existingGuids, long candidateGuid)
        {
            if (existingGuids == null || candidateGuid <= 0L) return false;
            for (int i = 0; i < existingGuids.Count; i++)
                if (existingGuids[i] == candidateGuid) return true;
            return false;
        }

        public static string MoveGroupPreferenceKey(BossMoveGroup group) => group switch
        {
            BossMoveGroup.BoarMutated => "enable_moves_boar",
            BossMoveGroup.PlagueBear => "enable_moves_plague_bear",
            BossMoveGroup.Executioner => "enable_moves_executioner",
            BossMoveGroup.ChickenBat => "enable_moves_chicken_bat",
            BossMoveGroup.Warrick => "enable_moves_warrick",
            BossMoveGroup.RivenTwins => "enable_moves_riven_twins",
            _ => throw new ArgumentOutOfRangeException(nameof(group)),
        };

        public static string MoveGroupDisplayName(BossMoveGroup group) => group switch
        {
            BossMoveGroup.BoarMutated => "凶牙 (BoarMutated)",
            BossMoveGroup.PlagueBear => "失落女猎手 (PlagueBear)",
            BossMoveGroup.Executioner => "背誓人护盾 (Executioner Shield)",
            BossMoveGroup.ChickenBat => "飞翼幼虫 (ChickenBat)",
            BossMoveGroup.Warrick => "沃里克 (Warrick)",
            BossMoveGroup.RivenTwins => "裂隙双子 (RivenTwins)",
            _ => group.ToString(),
        };
    }
}
