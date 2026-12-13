using System;

namespace DarakDualBoss
{
    public enum DarakEncounterScope
    {
        Unknown = 0,
        Sewer = 1,
        Crucible = 2,
        PlagueOutbreak = 3,
    }

    public sealed class HeadMoveSpec
    {
        public string DebugName { get; }
        public long ActionGuid { get; }
        public long MinDistanceRaw { get; }
        public long MaxDistanceRaw { get; }
        public long MaxAngleDegRaw { get; }
        public long CooldownRaw { get; }
        public long WeightRaw { get; }

        public HeadMoveSpec(
            string debugName,
            long actionGuid,
            long minDistanceRaw,
            long maxDistanceRaw,
            long maxAngleDegRaw,
            long cooldownRaw,
            long weightRaw)
        {
            DebugName = debugName;
            ActionGuid = actionGuid;
            MinDistanceRaw = minDistanceRaw;
            MaxDistanceRaw = maxDistanceRaw;
            MaxAngleDegRaw = maxAngleDegRaw;
            CooldownRaw = cooldownRaw;
            WeightRaw = weightRaw;
        }
    }

    /// <summary>
    /// Pure-managed constants and deterministic policy for T-183 Darak Phase-2 severed-head dual-boss restoration.
    /// Zero Unity or IL2CPP dependencies so every invariant can be verified offline in DarakDualBossTests.
    /// </summary>
    public static class DarakDualBossPolicy
    {
        public const string PluginName = "NRFW Darak Dual Boss";
        public const string Version = "0.1.0-t183.1";
        public const string Line = "excavation";

        // Steam public build 22928553 metadata sizes (read-only gate; no file hashes).
        public const string ExpectedSteamBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;
        public const long ExpectedQuantumDatabaseSize = 553621468L;

        // Verified QDB GUIDs.
        public const long NpcDarakMutantHeadGuid = 3446874345664778689L;
        public const long DarakMutantHeadEntityDataGuid = 3513222326488923676L;
        public const long DarakMutantHeadMovementDataGuid = 2298095707427644742L;
        public const long DarakMutantHeadSpawnActionGuid = 2282961971137914121L;
        public const long DarakMutantHeadLeapAttackGuid = 267877945282115981L;
        public const long DarakMutantHeadSwipeAttackGuid = 2140943383552410167L;
        public const long DarakHeadPoisonPuddleGuid = 225826693308041918L;
        public const long PlagueBearLaserPoisonPuddleViewDataGuid = 1585211975892662442L; // polished Plague Boss puddle VFX (replaces untextured green-quad darakHeadPoisonPuddleView)

        public const long DarakMutantCoordinatorGuid = 4509566759746115499L;
        public const long DarakMutantPlagueCoordinatorGuid = 2477050474038556132L;
        public const long NpcDarakMutantGuid = 3711191055483541011L;
        public const long NpcDarakMutantPlagueSystemGuid = 1224234026857907349L;
        public const long DarakMutantEntityDataGuid = 3157231098325887256L;     // darakMutantData (physics/damage-receiver template donor)
        public const long DarakMutantCharCtrlDataGuid = 574415004369790953L;    // darakMutantCharCtrlData

        // Donor GenericBossAiControllerData cloned before InitializeContentSystem.OnInit compiles behavior trees.
        public const long TemplateBossControllerGuid = 4391375725033184349L; // darakAiControllerData

        // Private DynamicAssetDB GUIDs: top 2 bits == 3 (AssetGuidType.DynamicExplicit), ASCII 'T183' (0x54313833).
        // Verified non-colliding against QDB assets, stripped_guids_22928553.json, and all other excavation plugins.
        public const ulong DynamicExplicitTypeBits = 3UL;
        public const ulong PrivateGuidPrefixMask = 0xFFFFFFFFFFFF0000UL;
        public const ulong PrivateGuidPrefixValue = 0xC000543138330000UL;
        public const long SyntheticHeadControllerGuid = unchecked((long)0xC000543138330001UL);
        public const string SyntheticHeadControllerPath = "nrfw/darak_dual_boss/head_ai";
        public const long PrivateHeadNpcGuid = unchecked((long)0xC000543138330002UL);
        public const string PrivateHeadNpcPath = "nrfw/darak_dual_boss/npc_darak_mutant_head";
        public const long PrivateHeadEntityDataGuid = unchecked((long)0xC000543138330003UL);
        public const string PrivateHeadEntityDataPath = "nrfw/darak_dual_boss/head_entity_data";
        public const long PrivateHeadPoisonPuddleGuid = unchecked((long)0xC000543138330004UL);
        public const string PrivateHeadPoisonPuddlePath = "nrfw/darak_dual_boss/head_poison_puddle";

        public static readonly long[] AllPrivateDynamicGuids =
        {
            SyntheticHeadControllerGuid,
            PrivateHeadNpcGuid,
            PrivateHeadEntityDataGuid,
            PrivateHeadPoisonPuddleGuid,
        };

        // Il2CppMoon.Forsaken.Language enum values for Boss HUD TMP font matching.
        public const int GameLanguageEnglish = 0;
        public const int GameLanguageTraditionalChinese = 6;
        public const int GameLanguageSimplifiedChinese = 7;
        public const int GameLanguagePolish = 11;

        // Il2CppQuantum.DamageSchool verified value.
        public const int DamageSchoolPlague = 7;

        public const string SeveredHeadBossNameZhHans = "颠覆者达拉克（残躯）";
        public const string SeveredHeadBossNameZhHant = "顛覆者達拉克（殘軀）";
        public const string SeveredHeadBossNameEn = "Falstead Darak (Severed)";

        // Known Darak Phase-2 boss zone IDs.
        public const int SewerDarakZoneGuid = -1786011830;

        // Quantum FP raw constants (1.0 = 65536).
        public const long FpOne = 65536L;
        public const int CondAngle = 100;
        public const int CondDistance = 200;
        public const int CmpAngle = 0;
        public const int CmpLessOrEqual = 2;
        public const int CmpInRange = 3;

        // StatType integer values verified from Il2CppQuantum.StatType.
        public const int StatMaxHealth = 0;
        public const int StatDamage = 11;
        public const int StatPoiseDamage = 12;
        public const int StatBuildupThresholdCoefficient = 50;
        public const int StatPoiseDefense = 55;

        // BossBattleState values verified from Il2CppQuantum.BossBattleState.
        public const int BossStatePending = 2;

        // Verified AiCoordinatorComponent / HealthComponent / AiControllerComponent layout constants.
        public const int CoordinatorSize = 0x58;
        public const int CoordinatorAgentCapacity = 4;
        public const int MutantAgentIndex = 1;
        public const int HeadAgentIndex = 2;

        // Clamping bounds for user preferences.
        public const float MinStatMultiplier = 0.25f;
        public const float MaxHpMultiplier = 5.0f;
        public const float MaxDamageMultiplier = 4.0f;
        public const float DefaultHpMultiplier = 1.0f;
        public const float DefaultDamageMultiplier = 1.0f;

        // Base Boss-grade scaling applied on top of normal-mob darakMutantHeadData.
        public const double NormalHeadHpBaseMultiplier = 4.0;
        public const double PlagueHeadHpBaseMultiplier = 5.0;
        public const double NormalHeadDmgBaseMultiplier = 1.6;
        public const double PlagueHeadDmgBaseMultiplier = 1.8;
        public const double SurvivorEnrageDamageMultiplier = 1.15;
        public const double HeadBuildupThresholdMultiplier = 1.75;
        public const long HeadPoiseDefenseBonusRaw = 65536L;  // +1.0
        public const long HeadPoiseDamageBonusRaw = 22938L;   // +0.35

        // Zero-skating locomotion tuning:
        // darakMutantHeadView has no walk/crawl clip (CharacterGroundMovementActionView plays a 1-frame deadLoop pose).
        // Keep translational speed = 0 and AcceptanceDist = 100m so BypassDecorator skips MoveToTask and drops into
        // OrientToTask (12° bypass / 6° acceptance, 180°/s in-place turning), while closing distance exclusively via
        // authentic 1:1 unstretched root-motion LeapAttack (6.30m hop) and HandSwipe (3.02m lunge).
        public const long HeadMainCombatSpeedRaw = 0L;             // 0.00 m/s (zero ice-skating in deadLoop pose)
        public const long HeadAcceptanceDistRaw = 100L * FpOne;    // 100.0 m (always bypass MoveToTask -> OrientToTask)
        public const long HeadOrientBypassAngleRaw = 12L * FpOne;  // 12.0 deg (donor default 80 deg)
        public const long HeadOrientAcceptanceAngleRaw = 6L * FpOne; // 6.0 deg
        public const long HeadVisionRadiusRaw = 1966080L;          // 30.0 m
        public const long HeadVisionAngleRaw = 23592960L;          // 360.0 deg

        // Head physics collider, DamageReceiver hitbox, and culling bounds (shipped darakMutantHeadData has None / [] / (0,0,0)).
        public const long HeadCullingBoundsRaw = 1966080L;         // 30.0 m (matches darakMutantData)
        public const long HeadColliderRadiusRaw = 49152L;          // 0.75 m
        public const long HeadColliderHeightRaw = 104858L;         // 1.60 m
        public const long HeadDamageReceiverRadiusRaw = 55706L;    // 0.85 m
        public const long HeadDamageReceiverHeightRaw = 104858L;   // 1.60 m

        // Poison puddle spawn window & cloned ContinuousAreaDamageData tuning:
        // Active hit window is 1.008s..1.117s (frames 60.5..67.0); Duration = 2.483s (~149 frames @ 60fps).
        // TerrainCheckHeight follows Quantum convention X < 0 < Y (-2.0m .. +1.0m) for FindFreeSpot & downward raycast.
        public const int LeapPoisonSpawnFrame = 66;
        public const int LeapPoisonUnspawnFrame = 138;
        public const int LeapClipMaxFrame = 148;
        public const float LeapPoisonForwardOffsetMeters = 0.6f;
        public const long HeadPoisonPuddleDamageRadiusRaw = 114688L; // 1.75 m (shipped 0.70 m)
        public const long LeapPoisonTerrainCheckMinYRaw = -131072L;  // -2.0 m
        public const long LeapPoisonTerrainCheckMaxYRaw = 65536L;    // +1.0 m

        public static readonly HeadMoveSpec[] HeadMoves =
        {
            new HeadMoveSpec(
                debugName: "DarakHead Leap Attack",
                actionGuid: DarakMutantHeadLeapAttackGuid,
                minDistanceRaw: (long)(3.2 * FpOne),
                maxDistanceRaw: 30L * FpOne,
                maxAngleDegRaw: 35L * FpOne,
                cooldownRaw: (long)(2.2 * FpOne),
                weightRaw: 6L * FpOne),
            new HeadMoveSpec(
                debugName: "DarakHead Hand Swipe",
                actionGuid: DarakMutantHeadSwipeAttackGuid,
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(3.8 * FpOne),
                maxAngleDegRaw: 55L * FpOne,
                cooldownRaw: (long)(1.6 * FpOne),
                weightRaw: 8L * FpOne),
        };

        public static float ClampHpMultiplier(float value)
            => float.IsNaN(value) || float.IsInfinity(value)
                ? DefaultHpMultiplier
                : Math.Clamp(value, MinStatMultiplier, MaxHpMultiplier);

        public static float ClampDamageMultiplier(float value)
            => float.IsNaN(value) || float.IsInfinity(value)
                ? DefaultDamageMultiplier
                : Math.Clamp(value, MinStatMultiplier, MaxDamageMultiplier);

        public static bool IsDarakCoordinatorGuid(long guid)
            => guid == DarakMutantCoordinatorGuid || guid == DarakMutantPlagueCoordinatorGuid;

        public static bool IsPlagueSystemCoordinator(long guid)
            => guid == DarakMutantPlagueCoordinatorGuid;

        public static DarakEncounterScope ClassifyEncounter(long coordinatorStaticGuid, int zoneGuid, bool isCrucibleRun)
        {
            if (!IsDarakCoordinatorGuid(coordinatorStaticGuid))
                return DarakEncounterScope.Unknown;
            if (isCrucibleRun)
                return DarakEncounterScope.Crucible;
            if (coordinatorStaticGuid == DarakMutantPlagueCoordinatorGuid)
                return DarakEncounterScope.PlagueOutbreak;
            return DarakEncounterScope.Sewer;
        }

        public static bool IsScopeEnabled(
            DarakEncounterScope scope,
            bool enableSewer,
            bool enableCrucible,
            bool enablePlagueOutbreak) => scope switch
        {
            DarakEncounterScope.Sewer => enableSewer,
            DarakEncounterScope.Crucible => enableCrucible,
            DarakEncounterScope.PlagueOutbreak => enablePlagueOutbreak,
            _ => false,
        };

        public static bool IsDynamicExplicitGuid(long guid)
            => ((ulong)guid >> 62) == DynamicExplicitTypeBits;

        public static bool IsPrivateDynamicGuid(long guid)
            => IsDynamicExplicitGuid(guid) && (((ulong)guid & PrivateGuidPrefixMask) == PrivateGuidPrefixValue);

        public static bool ShouldMarkHeadAsMainBossProxy(bool trueDualBoss)
            => trueDualBoss;

        public static bool ShouldUseDualBossHud(bool trueDualBoss, bool enableDualBossHud)
            => trueDualBoss && enableDualBossHud;

        public static int ComputeAliveBossCount(bool mutantAlive, bool headAlive)
            => (mutantAlive ? 1 : 0) + (headAlive ? 1 : 0);

        public static bool ShouldTrimBossHudElements(bool hasCoordinatorRef, int groupCount, int aliveCount, bool extraGroupActive)
            => hasCoordinatorRef && groupCount > aliveCount && extraGroupActive;

        public static bool ShouldIndexEncounterByZone(int zoneGuid)
            => zoneGuid != 0;

        public static bool ShouldBindHeadToCoordinator(bool trueDualBoss, int phase, bool headAlive, bool slot2Empty)
            => trueDualBoss && phase == 2 && headAlive && slot2Empty;

        public static bool ShouldKillSubordinateHead(bool trueDualBoss, int phase, bool mutantAlive, bool headAlive)
            => !trueDualBoss && phase == 2 && !mutantAlive && headAlive;

        public static void ComputeEnrageState(
            bool trueDualBoss,
            bool enrageEnabled,
            bool mutantAlive,
            bool headAlive,
            out bool mutantEnraged,
            out bool headEnraged)
        {
            if (!trueDualBoss || !enrageEnabled)
            {
                mutantEnraged = false;
                headEnraged = false;
                return;
            }
            mutantEnraged = mutantAlive && !headAlive;
            headEnraged = headAlive && !mutantAlive;
        }

        public static long ScaleHeadStatRaw(
            int statType,
            long rawValue,
            float hpMultiplier,
            float damageMultiplier,
            bool enraged,
            bool isPlagueSystem)
        {
            switch (statType)
            {
                case StatMaxHealth:
                {
                    if (rawValue <= 0) return rawValue;
                    double mult = (isPlagueSystem ? PlagueHeadHpBaseMultiplier : NormalHeadHpBaseMultiplier) *
                                  ClampHpMultiplier(hpMultiplier);
                    return Math.Max(1L, (long)Math.Round(rawValue * mult));
                }
                case StatDamage:
                {
                    if (rawValue <= 0) return rawValue;
                    double mult = (isPlagueSystem ? PlagueHeadDmgBaseMultiplier : NormalHeadDmgBaseMultiplier) *
                                  ClampDamageMultiplier(damageMultiplier);
                    if (enraged) mult *= SurvivorEnrageDamageMultiplier;
                    return Math.Max(1L, (long)Math.Round(rawValue * mult));
                }
                case StatPoiseDefense:
                    return rawValue + HeadPoiseDefenseBonusRaw;
                case StatPoiseDamage:
                    return rawValue + HeadPoiseDamageBonusRaw;
                case StatBuildupThresholdCoefficient:
                    return rawValue <= 0 ? rawValue : Math.Max(1L, (long)Math.Round(rawValue * HeadBuildupThresholdMultiplier));
                default:
                    return rawValue;
            }
        }

        public static long ScaleMutantEnrageStatRaw(int statType, long rawValue, bool enraged)
        {
            if (!enraged || statType != StatDamage || rawValue <= 0)
                return rawValue;
            return Math.Max(1L, (long)Math.Round(rawValue * SurvivorEnrageDamageMultiplier));
        }

        public static string ResolveSeveredHeadBossNameForLanguage(int gameLanguage) => gameLanguage switch
        {
            GameLanguageSimplifiedChinese => SeveredHeadBossNameZhHans,
            GameLanguageTraditionalChinese => SeveredHeadBossNameZhHant,
            _ => SeveredHeadBossNameEn,
        };

        public static string ResolveSeveredHeadBossNameForSteamLanguage(string steamLanguage)
        {
            if (string.IsNullOrWhiteSpace(steamLanguage))
                return null;
            if (steamLanguage.Equals("tchinese", StringComparison.OrdinalIgnoreCase))
                return SeveredHeadBossNameZhHant;
            if (steamLanguage.Equals("schinese", StringComparison.OrdinalIgnoreCase))
                return SeveredHeadBossNameZhHans;
            return null;
        }

        public static string ResolveSeveredHeadBossName(string cultureName)
        {
            if (string.IsNullOrEmpty(cultureName))
                return SeveredHeadBossNameEn;
            if (cultureName.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                cultureName.Equals("zh-HK", StringComparison.OrdinalIgnoreCase) ||
                cultureName.Equals("zh-MO", StringComparison.OrdinalIgnoreCase) ||
                cultureName.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
            {
                return SeveredHeadBossNameZhHant;
            }
            if (cultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                return SeveredHeadBossNameZhHans;
            }
            return SeveredHeadBossNameEn;
        }
    }
}
