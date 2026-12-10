using System;
using System.Collections.Generic;

namespace EnemyMoves
{
    internal enum EnemyMoveGroup
    {
        BoarMutated = 0,
        PlagueBear = 1,
        Executioner = 2,
        ChickenBat = 3,
        Warrick = 4,
        RivenTwins = 5,
    }

    internal enum HostAssetKind
    {
        AiController = 0,
        EnemyWeapon = 1,
    }

    internal enum EnemyMovesCoopMode
    {
        Auto = 0,
        On = 1,
        Off = 2,
    }

    internal sealed class DeletedBossMoveSpec
    {
        public EnemyMoveGroup Group { get; }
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
            EnemyMoveGroup group,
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

    internal sealed class RejectedMoveAuditSpec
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

    internal sealed class EnemyGrabSpec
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
    /// Pure managed policy, verified public build 22928553 GUID catalog, ConditionType constants,
    /// co-op gate, and transactional commit helper for NRFWEnemyMoves.
    /// Zero IL2CPP, Unity, or MelonLoader dependencies so every rule is unit-tested offline.
    /// </summary>
    internal static class EnemyMovesPolicy
    {
        internal const string TargetBuildId = "22928553";
        internal const long ExpectedGameAssemblySize = 217805824L;
        internal const long ExpectedGlobalMetadataSize = 31206504L;
        internal const long ExpectedQuantumDatabaseSize = 553621468L;

        // Quantum FP raw constants (Q16.16: 1.0 = 65536).
        internal const long FpOne = 65536L;
        internal const long CooldownVariationRaw = 13107L; // 0.2

        // Il2CppQuantum.AiControl.ConditionType values verified from vendor/generated metadata.
        internal const int CondAngle = 100;
        internal const int CondDistance = 200;
        internal const int CmpLessOrEqual = 2;
        internal const int CmpInRange = 7;

        internal const string DefaultCoopMode = "auto";
        internal const string LogFileName = "NRFWEnemyMoves.log";
        internal const int MaxRuntimeErrors = 3;
        internal const int LogFlushIntervalMs = 250;

        // Module B: 11 audited complete deleted Boss moves (12 action GUIDs across 6 Bosses).
        internal static readonly DeletedBossMoveSpec[] DeletedBossMoves =
        {
            // 1. BoarMutated (凶牙): Teleport charge start (auto-follows up into boarMutatedAttackAAttackENDData).
            new DeletedBossMoveSpec(
                EnemyMoveGroup.BoarMutated,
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
                EnemyMoveGroup.PlagueBear,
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
                EnemyMoveGroup.PlagueBear,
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
                EnemyMoveGroup.PlagueBear,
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
                EnemyMoveGroup.Executioner,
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
                EnemyMoveGroup.Executioner,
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
                EnemyMoveGroup.Executioner,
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
                EnemyMoveGroup.ChickenBat,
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
                EnemyMoveGroup.Warrick,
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
                EnemyMoveGroup.RivenTwins,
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
                EnemyMoveGroup.RivenTwins,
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
        internal static readonly RejectedMoveAuditSpec[] RejectedMoves =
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
        internal static readonly EnemyGrabSpec[] EnemyGrabs =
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

        private static readonly HashSet<long> RejectedGuidSet = BuildRejectedGuidSet();

        private static HashSet<long> BuildRejectedGuidSet()
        {
            var set = new HashSet<long>();
            foreach (var r in RejectedMoves)
                set.Add(r.ActionGuid);
            return set;
        }

        internal static bool IsRejectedMove(long actionGuid) => RejectedGuidSet.Contains(actionGuid);

        internal static bool ContainsActionGuid(IReadOnlyList<long> existingGuids, long candidateGuid)
        {
            if (existingGuids == null || candidateGuid <= 0L) return false;
            for (int i = 0; i < existingGuids.Count; i++)
                if (existingGuids[i] == candidateGuid) return true;
            return false;
        }

        internal static EnemyMovesCoopMode ParseCoopMode(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "on":
                case "true":
                case "safe":
                    return EnemyMovesCoopMode.On;
                case "off":
                case "false":
                    return EnemyMovesCoopMode.Off;
                default:
                    return EnemyMovesCoopMode.Auto;
            }
        }

        internal static string CoopModeText(EnemyMovesCoopMode mode) => mode.ToString().ToLowerInvariant();

        /// <summary>
        /// Fail-closed online gate: in Auto mode, inject only when Frame.Game.IsOffline is confirmed true.
        /// In On mode, never inject (safe fallback). In Off mode, inject even online (all peers must match).
        /// </summary>
        internal static bool AllowInjection(EnemyMovesCoopMode mode, bool? isOffline) => mode switch
        {
            EnemyMovesCoopMode.Auto => isOffline == true,
            EnemyMovesCoopMode.On => false,
            EnemyMovesCoopMode.Off => true,
            _ => false,
        };

        internal static string MoveGroupPreferenceKey(EnemyMoveGroup group) => group switch
        {
            EnemyMoveGroup.BoarMutated => "enable_moves_boar",
            EnemyMoveGroup.PlagueBear => "enable_moves_plague_bear",
            EnemyMoveGroup.Executioner => "enable_moves_executioner",
            EnemyMoveGroup.ChickenBat => "enable_moves_chicken_bat",
            EnemyMoveGroup.Warrick => "enable_moves_warrick",
            EnemyMoveGroup.RivenTwins => "enable_moves_riven_twins",
            _ => throw new ArgumentOutOfRangeException(nameof(group)),
        };

        internal static string MoveGroupDisplayName(EnemyMoveGroup group) => group switch
        {
            EnemyMoveGroup.BoarMutated => "凶牙 (BoarMutated)",
            EnemyMoveGroup.PlagueBear => "失落女猎手 (PlagueBear)",
            EnemyMoveGroup.Executioner => "背誓人护盾 (Executioner Shield)",
            EnemyMoveGroup.ChickenBat => "飞翼幼虫 (ChickenBat)",
            EnemyMoveGroup.Warrick => "沃里克 (Warrick)",
            EnemyMoveGroup.RivenTwins => "裂隙双子 (RivenTwins)",
            _ => group.ToString(),
        };

        internal static void Commit(IReadOnlyList<(Action Apply, Action Undo)> edits)
        {
            if (edits == null || edits.Count == 0) return;
            int applied = 0;
            try
            {
                for (; applied < edits.Count; ++applied)
                    edits[applied].Apply();
            }
            catch
            {
                for (int i = applied - 1; i >= 0; --i)
                    edits[i].Undo();
                throw;
            }
        }

        internal static ulong ComputeConfigDigest(
            string version,
            bool enabled,
            IReadOnlyDictionary<EnemyMoveGroup, bool> groups,
            bool enemyGrabs)
        {
            ulong hash = 14695981039346656037UL;
            hash = MixText(hash, version ?? "");
            hash = MixByte(hash, enabled ? (byte)1 : (byte)0);
            foreach (EnemyMoveGroup group in Enum.GetValues(typeof(EnemyMoveGroup)))
            {
                bool on = groups != null && groups.TryGetValue(group, out bool val) && val;
                hash = MixByte(hash, on ? (byte)1 : (byte)0);
            }
            hash = MixByte(hash, enemyGrabs ? (byte)1 : (byte)0);
            return hash;
        }

        internal static bool ShouldFlushLogBatch(int batchCount, bool force, long nowMs, long nextFlushMs)
        {
            if (batchCount <= 0) return false;
            return force || batchCount >= 64 || nowMs >= nextFlushMs;
        }

        private static ulong MixText(ulong hash, string text)
        {
            foreach (char c in text)
            {
                hash = MixByte(hash, (byte)(c & 0xFF));
                hash = MixByte(hash, (byte)(c >> 8));
            }
            return MixByte(hash, (byte)'|');
        }

        private static ulong MixByte(ulong hash, byte value)
        {
            hash ^= value;
            return unchecked(hash * 1099511628211UL);
        }
    }
}
