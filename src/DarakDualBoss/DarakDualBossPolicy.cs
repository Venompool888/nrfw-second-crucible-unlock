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
        public long SpeedScaleRaw { get; }
        public long ComboActionGuid { get; }
        public long ComboProbabilityRaw { get; }
        public long ComboTimeoutRaw { get; }
        public long ComboMaxDistanceRaw { get; }
        public int ExtraConditionType { get; }
        public int ExtraConditionPackedBits { get; }
        public long ExtraConditionFp0Raw { get; }
        public long ExtraConditionFp1Raw { get; }
        public int CooldownFlagsInt { get; }

        public bool HasCombo => ComboActionGuid > 0L;
        public bool HasExtraCondition => ExtraConditionType != 0;

        public HeadMoveSpec(
            string debugName,
            long actionGuid,
            long minDistanceRaw,
            long maxDistanceRaw,
            long maxAngleDegRaw,
            long cooldownRaw,
            long weightRaw,
            long speedScaleRaw = DarakDualBossPolicy.FpOne,
            long comboActionGuid = 0L,
            long comboProbabilityRaw = 0L,
            long comboTimeoutRaw = 0L,
            long comboMaxDistanceRaw = 0L,
            int extraConditionType = 0,
            int extraConditionPackedBits = 0,
            long extraConditionFp0Raw = 0L,
            long extraConditionFp1Raw = 0L,
            int cooldownFlagsInt = 0)
        {
            DebugName = debugName;
            ActionGuid = actionGuid;
            MinDistanceRaw = minDistanceRaw;
            MaxDistanceRaw = maxDistanceRaw;
            MaxAngleDegRaw = maxAngleDegRaw;
            CooldownRaw = cooldownRaw;
            WeightRaw = weightRaw;
            SpeedScaleRaw = speedScaleRaw;
            ComboActionGuid = comboActionGuid;
            ComboProbabilityRaw = comboProbabilityRaw;
            ComboTimeoutRaw = comboTimeoutRaw;
            ComboMaxDistanceRaw = comboMaxDistanceRaw;
            ExtraConditionType = extraConditionType;
            ExtraConditionPackedBits = extraConditionPackedBits;
            ExtraConditionFp0Raw = extraConditionFp0Raw;
            ExtraConditionFp1Raw = extraConditionFp1Raw;
            CooldownFlagsInt = cooldownFlagsInt;
        }
    }

    /// <summary>
    /// Pure-managed constants and deterministic policy for T-183 Darak Phase-2 severed-head dual-boss restoration.
    /// Zero Unity or IL2CPP dependencies so every invariant can be verified offline in DarakDualBossTests.
    /// </summary>
    public static class DarakDualBossPolicy
    {
        public const string PluginName = "NRFW Darak Dual Boss";
        public const string Version = "0.1.0-t194.1";
        public const string Line = "excavation";

        // Steam public build 22928553 metadata sizes (read-only gate; no file hashes).
        public const string ExpectedSteamBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;
        public const long ExpectedQuantumDatabaseSize = 553621468L;

        // Verified QDB GUIDs (darakMutantHead core + reactions + combat hazards).
        public const long NpcDarakMutantHeadGuid = 3446874345664778689L;
        public const long DarakMutantHeadEntityDataGuid = 3513222326488923676L;
        public const long DarakMutantHeadMovementDataGuid = 2298095707427644742L;
        public const long DarakMutantHeadGroundMovementGuid = 1834594309650242252L;
        public const long DarakMutantHeadSpawnActionGuid = 2282961971137914121L;
        public const long DarakMutantHeadLeapAttackGuid = 267877945282115981L;
        public const long DarakMutantHeadSwipeAttackGuid = 2140943383552410167L;
        public const long DarakMutantHeadLightHitReactionGuid = 4028819361211046250L;
        public const long DarakMutantHeadMediumHitReactionGuid = 2799392153253769314L;
        public const long DarakMutantHeadHeavyHitReactionGuid = 903386003195285065L;
        public const long DarakMutantHeadDeathReactionGuid = 3616052996108672836L;
        public const long DarakHeadPoisonPuddleGuid = 225826693308041918L;
        public const long PlagueBearLaserPoisonPuddleViewDataGuid = 1585211975892662442L; // polished Plague Boss puddle VFX (6/6 textured)

        // 100%-textured shipped donor hazards/projectiles for expanded tactical kit.
        public const long SpikedSludgeProjectileDataGuid = 3766448274741735532L;
        public const long SpikedSludgeProjectileViewDataGuid = 2932509416740954746L;     // 20/20 visible renderers textured
        public const long TentacleAoeSmallDataGuid = 4368000590842436782L;
        public const long TentacleAoeSmallViewDataGuid = 4236665518916754509L;             // 14/14 active renderers textured
        public const long TentaclePopupEntityDataGuid = 1999764700697118155L;              // Darak ground-spike ambush (0.70s telegraph)
        public const long TentaclePopupViewDataGuid = 2065042340752511473L;                // 100% textured buildup + burst

        public const long DarakMutantCoordinatorGuid = 4509566759746115499L;
        public const long DarakMutantPlagueCoordinatorGuid = 2477050474038556132L;
        public const long NpcDarakMutantGuid = 3711191055483541011L;
        public const long NpcDarakMutantPlagueSystemGuid = 1224234026857907349L;
        public const long DarakMutantEntityDataGuid = 3157231098325887256L;     // darakMutantData (physics/damage-receiver template donor)
        public const long DarakMutantCharCtrlDataGuid = 574415004369790953L;    // darakMutantCharCtrlData (combat CollidersMask = 0xFE4BFF37)
        public const long DarakMutantHeadCharCtrlDataGuid = 4381682650162677348L; // darakMutantHeadCharCtrlData (vanilla spawn-flight CollidersMask = 0x00400800)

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
        public const long PrivateHeadSludgeOrbGuid = unchecked((long)0xC000543138330005UL);
        public const string PrivateHeadSludgeOrbPath = "nrfw/darak_dual_boss/head_sludge_orb";
        public const long PrivateHeadEruptionRingGuid = unchecked((long)0xC000543138330006UL);
        public const string PrivateHeadEruptionRingPath = "nrfw/darak_dual_boss/head_eruption_ring";
        public const long PrivateHeadMovementDataGuid = unchecked((long)0xC000543138330008UL);
        public const string PrivateHeadMovementDataPath = "nrfw/darak_dual_boss/head_movement_data";

        public static readonly long[] AllPrivateDynamicGuids =
        {
            SyntheticHeadControllerGuid,
            PrivateHeadNpcGuid,
            PrivateHeadEntityDataGuid,
            PrivateHeadPoisonPuddleGuid,
            PrivateHeadSludgeOrbGuid,
            PrivateHeadEruptionRingGuid,
            PrivateHeadMovementDataGuid,
        };

        // Il2CppMoon.Forsaken.Language enum values for Boss HUD TMP font matching.
        public const int GameLanguageEnglish = 0;
        public const int GameLanguageTraditionalChinese = 6;
        public const int GameLanguageSimplifiedChinese = 7;
        public const int GameLanguagePolish = 11;

        // Il2CppQuantum.PhysicsColliderType & Character physics layer verified constants.
        public const int PhysicsLayerCharacter = 9;
        public const int PhysicsColliderTypeCylinder = 3;
        public const int PhysicsColliderTypeNone = 6;

        // Il2CppQuantum.DamageSchool / ProjectileMode / ExplodeOnHitFlags / DamageTargetGroup verified enum values.
        public const int DamageSchoolPlague = 7;
        public const int ProjectileModeLinear = 1;
        public const int ExplodeOnHitNone = 0;
        public const int DamageTargetGroupEnemies = 0;

        public const string SeveredHeadBossNameZhHans = "颠覆者达拉克（残躯）";
        public const string SeveredHeadBossNameZhHant = "顛覆者達拉克（殘軀）";
        public const string SeveredHeadBossNameEn = "Falstead Darak (Severed)";

        // Known Darak Phase-2 boss zone IDs.
        public const int SewerDarakZoneGuid = -1786011830;

        // Quantum FP raw constants (1.0 = 65536).
        public const long FpOne = 65536L;
        public const int CondAngle = 100;
        public const int CondDistance = 200;
        public const int CondTargetHealthFrac = 410;
        public const int CondTimeKited = 505;
        public const int CondTimeSinceLastActionEnded = 510;
        public const int CondTimeSinceHitTakenFromEnemy = 520;
        public const int CondTargetPlayerIsHealing = 710;
        // Verified PackedBits encodings from shipped QDB ActionSelectionParams (matching BrokenVowCompleteRepair & BossRematch):
        // bit 0 (1) = min bound (>= Fp0), bit 1 (2) = max bound (<= Fp1), bit 2 (4) = inside-range AND (7 = 0b111).
        public const int CmpAngle = 0;
        public const int CmpGreaterOrEqual = 1;
        public const int CmpLessOrEqual = 2;
        public const int CmpInRange = 7;
        public const int CooldownFlagRangedRetaliation = 4;

        // StatType integer values verified from Il2CppQuantum.StatType.
        public const int StatMaxHealth = 0;
        public const int StatDamage = 11;
        public const int StatPoiseDamage = 12;
        public const int StatBuildupThresholdCoefficient = 50;
        public const int StatPoiseDefense = 55;

        // BossBattleState values verified from Il2CppQuantum.BossBattleState.
        public const int BossStatePending = 2;

        // Verified AiCoordinatorComponent / HealthComponent / AiControllerComponent / ActionComponent layout constants.
        public const int CoordinatorSize = 0x58;
        public const int CoordinatorAgentCapacity = 4;
        public const int MutantAgentIndex = 1;
        public const int HeadAgentIndex = 2;

        // Grace window (verified sim frames) before an encounter with !mutantAlive && !headAlive can be pruned.
        // Prevents Unity view-frame lag or freshly spawned Phase-2 frames from prematurely tearing down the encounter.
        public const int EncounterRemovalGraceFrames = 30;

        // Death audio hold window when both bosses are dead while the head corpse plays darakMutantHeadDeathReactionData
        // (0.000s EvtDeathScreech + 0.650s EvtDeathHeadDrop). Bounded by DeathAudioMaxHoldFrames so cleanup never stalls.
        public const float DeathAudioHoldTimeSec = 0.75f;
        public const int DeathAudioEntryGraceFrames = 6;
        public const int DeathAudioMaxHoldFrames = 90;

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

        // Zero-skating locomotion & snappy orientation tuning:
        // darakMutantHeadView has no walk/crawl clip (CharacterGroundMovementActionView plays a 1-frame deadLoop pose).
        // Keep translational speed = 0 and AcceptanceDist = 100m so BypassDecorator skips MoveToTask and drops into
        // OrientToTask (10 deg bypass / 5 deg acceptance, 380 deg/s cloned MovementData in-place turning), while closing
        // distance exclusively via authentic 1:1 unstretched root-motion LeapAttack (6.30m) and HandSwipe (3.02m).
        public const long HeadMainCombatSpeedRaw = 0L;               // 0.00 m/s (zero ice-skating in deadLoop pose)
        public const long HeadMaxPlanarSpeedRaw = 0L;                // 0.00 m/s preserved on cloned MovementData
        public const long HeadRotationChangeSpeedRaw = 24903680L;    // 380.0 deg/s (raised from shipped 180 deg/s)
        public const long HeadAcceptanceDistRaw = 100L * FpOne;      // 100.0 m (always bypass MoveToTask -> OrientToTask)
        public const long HeadOrientBypassAngleRaw = 10L * FpOne;    // 10.0 deg (donor default 80 deg + curve)
        public const long HeadOrientAcceptanceAngleRaw = 5L * FpOne; // 5.0 deg
        public const long HeadTargetPredictionLookaheadRaw = 19661L; // 0.30 s (leads strafing/rolling players)
        public const long HeadCooldownVariationFracRaw = 7864L;      // 0.12 (down from 0.20)
        public const long HeadVisionRadiusRaw = 3932160L;            // 60.0 m (covers full Sewer / Crucible / World Outbreak arenas)
        public const long HeadVisionAngleRaw = 23592960L;            // 360.0 deg
        public const int HeadRangedRetaliationMinHits = 3;
        public const long HeadRangedRetaliationMaxDistRaw = 45L * FpOne; // 45.0 m

        // Head physics collider, DamageReceiver hitbox, and culling bounds (shipped darakMutantHeadData has None / [] / (0,0,0)).
        public const long HeadCullingBoundsRaw = 3932160L;         // 60.0 m (never culled across large boss arenas)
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

        // Cloned Sludge Spit Orb (PrivateHeadSludgeOrbGuid) tuning.
        public const long HeadSludgeOrbSpeedRaw = (long)(13.5 * FpOne);   // 13.5 m/s (884736)
        public const double HeadSludgeOrbSpeedMetersPerSec = 13.5;
        public const long HeadSludgeOrbGravityRaw = 2L * FpOne;           // 2.0 m/s^2 (131072)
        public const long HeadSludgeOrbLifetimeRaw = 170394L;             // 2.6 s
        public const double RangedSpitStartDistanceMeters = 4.4;
        public const double RangedSpitReleaseMinDistanceMeters = 4.0;
        public const float RangedSpitReleaseTimeSec = 0.55f;
        public const double RangedSpitSpawnHeightMeters = 0.9;
        public const double RangedSpitSpawnForwardMeters = 0.7;

        public static readonly double[] NormalSpitFanAnglesDeg = { -16.0, 0.0, 16.0 };
        public static readonly double[] EnragedSpitFanAnglesDeg = { -28.0, -14.0, 0.0, 14.0, 28.0 };

        // Predictive lead aiming & dual-boss pincer coordination constants.
        public const double MaxTrackedTargetSpeedMetersPerSec = 8.5;
        public const double MinSpitLeadTimeSec = 0.06;
        public const double MaxSpitLeadTimeSec = 0.35;
        public const double MaxSpitLeadOffsetMeters = 2.4;
        public const double TentacleAmbushLeadTimeSec = 0.25;
        public const double MaxTentacleLeadOffsetMeters = 1.6;
        public const double PincerBlindSpotCosThreshold = 0.2588;         // cos(75 deg): target facing away from head
        public const double LongRangeTentacleAmbushMinDistMeters = 7.5;
        public const int LongRangeTentacleAmbushCooldownFrames = 450;     // 7.5s @ 60fps

        // Cloned Eruption Ring (PrivateHeadEruptionRingGuid) & Enrage tuning.
        public const long HeadEruptionAnticipationRaw = 9830L;    // 0.15 s
        public const long HeadEruptionActiveRaw = 22938L;         // 0.35 s
        public const long HeadEruptionDamageRadiusRaw = 209715L;  // 3.20 m
        public const float LeapEruptionTriggerTimeSec = 1.05f;
        public const long DoubleSwipeSpeedScaleRaw = 74711L;      // 1.14x
        public const long PincerLeapSpeedScalarRaw = 73400L;      // 1.12x (flank ambush when player faces mutant)
        public const long EnragedHeadSpeedScalarRaw = 83886L;     // 1.28x
        public const long EnragedMutantSpeedScalarRaw = 72090L;   // 1.10x (survivor enrage when head falls first)
        public const long HeadMaxPursuitDistanceRaw = 60L * FpOne;                // 60.0 m arena-wide leap pursuit cap
        public const double LongRangePursuitDelayClearMinDistMeters = 12.0;       // Clear combat action delay gate when chasing >= 12m
        public const long TimeKitedThresholdRaw = (long)(2.5 * FpOne);            // 2.5 s (163840)
        public const long AntiIdleThresholdRaw = (long)(0.75 * FpOne);            // 0.75 s (49152)
        public const long CounterSwipeHitWindowRaw = (long)(1.2 * FpOne);         // 1.2 s (78643)
        public const long ExecutionTargetHealthFracRaw = 26214L;                  // 0.40 (40% player HP)

        // Expanded 9-pattern arena-wide zero-dead-zone tactical moveset (100% backed by the 2 shipped ActionData GUIDs).
        // Continuous distance coverage from 0m..60m with reactive counter, long-range relentless pursuit, heal-punish,
        // anti-kite, execution, and anti-idle branches.
        public static readonly HeadMoveSpec[] HeadMoves =
        {
            // 0. Double-Swipe Combo (Close 0..4.4m, 65 deg, CD 0.95s, Weight 9, SpeedScale 1.14x)
            new HeadMoveSpec(
                debugName: "DarakHead Double Swipe",
                actionGuid: DarakMutantHeadSwipeAttackGuid,
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(4.4 * FpOne),
                maxAngleDegRaw: 65L * FpOne,
                cooldownRaw: (long)(0.95 * FpOne),
                weightRaw: 9L * FpOne,
                speedScaleRaw: DoubleSwipeSpeedScaleRaw,
                comboActionGuid: DarakMutantHeadSwipeAttackGuid,
                comboProbabilityRaw: (long)(0.70 * FpOne),
                comboTimeoutRaw: (long)(0.25 * FpOne),
                comboMaxDistanceRaw: (long)(4.6 * FpOne)),

            // 1. Reactive Counter-Swipe (Close 0..4.6m, 90 deg, CD 1.4s, Weight 16, TimeSinceHitTakenFromEnemy <= 1.2s)
            new HeadMoveSpec(
                debugName: "DarakHead Counter Swipe",
                actionGuid: DarakMutantHeadSwipeAttackGuid,
                minDistanceRaw: 0L,
                maxDistanceRaw: (long)(4.6 * FpOne),
                maxAngleDegRaw: 90L * FpOne,
                cooldownRaw: (long)(1.4 * FpOne),
                weightRaw: 16L * FpOne,
                speedScaleRaw: DoubleSwipeSpeedScaleRaw,
                comboActionGuid: DarakMutantHeadSwipeAttackGuid,
                comboProbabilityRaw: (long)(0.75 * FpOne),
                comboTimeoutRaw: (long)(0.25 * FpOne),
                comboMaxDistanceRaw: (long)(4.6 * FpOne),
                extraConditionType: CondTimeSinceHitTakenFromEnemy,
                extraConditionPackedBits: CmpLessOrEqual,
                extraConditionFp0Raw: 0L,
                extraConditionFp1Raw: CounterSwipeHitWindowRaw),

            // 2. Plague Leap + Follow-Up Swipe + Eruption Slam (Mid/Long 3.0..60m, 45 deg, CD 1.35s, Weight 9, RangedRetaliation)
            new HeadMoveSpec(
                debugName: "DarakHead Plague Leap Slam",
                actionGuid: DarakMutantHeadLeapAttackGuid,
                minDistanceRaw: 3L * FpOne,
                maxDistanceRaw: HeadMaxPursuitDistanceRaw,
                maxAngleDegRaw: 45L * FpOne,
                cooldownRaw: (long)(1.35 * FpOne),
                weightRaw: 9L * FpOne,
                comboActionGuid: DarakMutantHeadSwipeAttackGuid,
                comboProbabilityRaw: (long)(0.65 * FpOne),
                comboTimeoutRaw: 0L,
                comboMaxDistanceRaw: (long)(4.4 * FpOne),
                cooldownFlagsInt: CooldownFlagRangedRetaliation),

            // 3. Plague Spit Volley (Mid/Long 4.4..36m, 45 deg, CD 2.5s, Weight 8, RangedRetaliation)
            new HeadMoveSpec(
                debugName: "DarakHead Plague Spit Volley",
                actionGuid: DarakMutantHeadSwipeAttackGuid,
                minDistanceRaw: (long)(4.4 * FpOne),
                maxDistanceRaw: 36L * FpOne,
                maxAngleDegRaw: 45L * FpOne,
                cooldownRaw: (long)(2.5 * FpOne),
                weightRaw: 8L * FpOne,
                cooldownFlagsInt: CooldownFlagRangedRetaliation),

            // 4. Heal-Punish Reactive Leap (Mid/Long 3.5..32.0m, 55 deg, CD 1.8s, Weight 18, TargetPlayerIsHealing)
            new HeadMoveSpec(
                debugName: "DarakHead Heal Punish Leap",
                actionGuid: DarakMutantHeadLeapAttackGuid,
                minDistanceRaw: (long)(3.5 * FpOne),
                maxDistanceRaw: 32L * FpOne,
                maxAngleDegRaw: 55L * FpOne,
                cooldownRaw: (long)(1.8 * FpOne),
                weightRaw: 18L * FpOne,
                extraConditionType: CondTargetPlayerIsHealing,
                extraConditionPackedBits: 0,
                extraConditionFp0Raw: 0L,
                extraConditionFp1Raw: 0L),

            // 5. Anti-Kite Reactive Spit (Long 10.0..48m, 55 deg, CD 1.8s, Weight 16, TimeKited >= 2.5s)
            new HeadMoveSpec(
                debugName: "DarakHead Anti Kite Spit",
                actionGuid: DarakMutantHeadSwipeAttackGuid,
                minDistanceRaw: 10L * FpOne,
                maxDistanceRaw: 48L * FpOne,
                maxAngleDegRaw: 55L * FpOne,
                cooldownRaw: (long)(1.8 * FpOne),
                weightRaw: 16L * FpOne,
                extraConditionType: CondTimeKited,
                extraConditionPackedBits: CmpGreaterOrEqual,
                extraConditionFp0Raw: TimeKitedThresholdRaw,
                extraConditionFp1Raw: 0L),

            // 6. Low-HP Execution Leap (Mid/Long 3.0..36.0m, 55 deg, CD 1.5s, Weight 15, TargetHealthFrac <= 0.40)
            new HeadMoveSpec(
                debugName: "DarakHead Execution Leap",
                actionGuid: DarakMutantHeadLeapAttackGuid,
                minDistanceRaw: 3L * FpOne,
                maxDistanceRaw: 36L * FpOne,
                maxAngleDegRaw: 55L * FpOne,
                cooldownRaw: (long)(1.5 * FpOne),
                weightRaw: 15L * FpOne,
                comboActionGuid: DarakMutantHeadSwipeAttackGuid,
                comboProbabilityRaw: (long)(0.75 * FpOne),
                comboTimeoutRaw: 0L,
                comboMaxDistanceRaw: (long)(4.6 * FpOne),
                extraConditionType: CondTargetHealthFrac,
                extraConditionPackedBits: CmpLessOrEqual,
                extraConditionFp0Raw: 0L,
                extraConditionFp1Raw: ExecutionTargetHealthFracRaw),

            // 7. Anti-Idle Pressure Leap (Mid/Long 2.8..60.0m, 90 deg, CD 1.1s, Weight 14, TimeSinceLastActionEnded >= 0.75s)
            new HeadMoveSpec(
                debugName: "DarakHead Pressure Leap",
                actionGuid: DarakMutantHeadLeapAttackGuid,
                minDistanceRaw: (long)(2.8 * FpOne),
                maxDistanceRaw: HeadMaxPursuitDistanceRaw,
                maxAngleDegRaw: 90L * FpOne,
                cooldownRaw: (long)(1.1 * FpOne),
                weightRaw: 14L * FpOne,
                comboActionGuid: DarakMutantHeadSwipeAttackGuid,
                comboProbabilityRaw: (long)(0.65 * FpOne),
                comboTimeoutRaw: 0L,
                comboMaxDistanceRaw: (long)(4.4 * FpOne),
                extraConditionType: CondTimeSinceLastActionEnded,
                extraConditionPackedBits: CmpGreaterOrEqual,
                extraConditionFp0Raw: AntiIdleThresholdRaw,
                extraConditionFp1Raw: 0L),

            // 8. Relentless Long-Range Pursuit Leap (Long 12.0..60.0m, 75 deg, CD 0.85s, Weight 20, RangedRetaliation)
            // Guarantees relentless arena-wide chase via authentic unstretched root-motion leaps whenever target flees >= 12m.
            new HeadMoveSpec(
                debugName: "DarakHead Pursuit Leap",
                actionGuid: DarakMutantHeadLeapAttackGuid,
                minDistanceRaw: 12L * FpOne,
                maxDistanceRaw: HeadMaxPursuitDistanceRaw,
                maxAngleDegRaw: 75L * FpOne,
                cooldownRaw: (long)(0.85 * FpOne),
                weightRaw: 20L * FpOne,
                comboActionGuid: DarakMutantHeadSwipeAttackGuid,
                comboProbabilityRaw: (long)(0.65 * FpOne),
                comboTimeoutRaw: 0L,
                comboMaxDistanceRaw: (long)(4.4 * FpOne),
                cooldownFlagsInt: CooldownFlagRangedRetaliation),
        };

        // Classic 2-move fallback used when enable_expanded_kit = false (no ranged swipes).
        public static readonly HeadMoveSpec[] ClassicHeadMoves =
        {
            new HeadMoveSpec(
                debugName: "DarakHead Leap Attack",
                actionGuid: DarakMutantHeadLeapAttackGuid,
                minDistanceRaw: (long)(3.2 * FpOne),
                maxDistanceRaw: HeadMaxPursuitDistanceRaw,
                maxAngleDegRaw: 45L * FpOne,
                cooldownRaw: (long)(1.8 * FpOne),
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

        public static HeadMoveSpec[] GetActiveHeadMoves(bool enableExpandedKit)
            => enableExpandedKit ? HeadMoves : ClassicHeadMoves;

        public static bool ShouldRemoveEncounter(bool isVerified, int frameNumber, int spawnFrame, bool mutantAlive, bool headAlive)
            => isVerified && !mutantAlive && !headAlive && frameNumber >= spawnFrame + EncounterRemovalGraceFrames;

        public static bool ShouldHoldEncounterForDeathAudio(
            bool headExists,
            long actionGuid,
            float actionTimeSec,
            int frameNumber,
            int bothDeadFrame)
        {
            if (!headExists)
                return false;
            if (bothDeadFrame >= 0 && frameNumber >= bothDeadFrame + DeathAudioMaxHoldFrames)
                return false;
            if (actionGuid == DarakMutantHeadDeathReactionGuid)
                return actionTimeSec < DeathAudioHoldTimeSec;
            if (bothDeadFrame >= 0 && frameNumber < bothDeadFrame + DeathAudioEntryGraceFrames)
                return true;
            return false;
        }

        public static bool ShouldRemoveEncounterBeforePhase2(bool isVerified)
            => isVerified;

        public static double[] GetSpitFanAnglesDeg(bool enraged)
            => enraged ? EnragedSpitFanAnglesDeg : NormalSpitFanAnglesDeg;

        public static bool ShouldLatchRangedSpitAtCastStart(double targetDistanceMeters)
            => targetDistanceMeters >= RangedSpitStartDistanceMeters;

        public static bool ShouldFireRangedSpitVolley(bool rangedCastLatched, double targetDistanceMeters)
            => rangedCastLatched || targetDistanceMeters >= RangedSpitReleaseMinDistanceMeters;

        public static bool ShouldTriggerLeapEruption(int leapLandingNumber, bool enraged)
            => enraged || (leapLandingNumber > 0 && (leapLandingNumber % 2) == 0);

        public static bool ShouldSpawnTentacleAmbushOnLeap(
            bool enraged,
            int leapLandingNumber,
            double targetDistanceMeters,
            int framesSinceLastAmbush)
        {
            if (enraged)
                return true;
            return ShouldTriggerLeapEruption(leapLandingNumber, enraged: false) &&
                   targetDistanceMeters >= LongRangeTentacleAmbushMinDistMeters &&
                   framesSinceLastAmbush >= LongRangeTentacleAmbushCooldownFrames;
        }

        public static bool ShouldClearCombatActionDelayGate(bool headWoken, bool headEnraged, double targetDistanceMeters)
            => !headWoken || headEnraged || targetDistanceMeters >= LongRangePursuitDelayClearMinDistMeters;

        /// <summary>
        /// Deferred combat-physics promotion check (T-194):
        /// During darakMutantHeadSpawnActionData (f=0..296), head must keep vanilla ColliderType=None (6) and
        /// darakMutantHeadCharCtrlData (0x00400800) so the +6.936m RmCurve flight is never blocked.
        /// After the spawn action ends, promote (and re-promote on Quantum rollback) until both
        /// Cylinder collider and DarakMutantCharCtrlData are active.
        /// </summary>
        public static bool NeedsCombatPhysicsPromotion(int currentColliderType, long currentCharCtrlDataGuid)
            => currentColliderType != PhysicsColliderTypeCylinder ||
               currentCharCtrlDataGuid != DarakMutantCharCtrlDataGuid;

        public static long ResolveHeadActionSpeedScalarRaw(bool enraged, bool pincerAmbush = false)
        {
            if (enraged) return EnragedHeadSpeedScalarRaw;
            if (pincerAmbush) return PincerLeapSpeedScalarRaw;
            return FpOne;
        }

        public static long ResolveMutantActionSpeedScalarRaw(bool enraged)
            => enraged ? EnragedMutantSpeedScalarRaw : FpOne;

        public static bool IsTargetBlindSpotPincer(
            double targetForwardX,
            double targetForwardZ,
            double targetX,
            double targetZ,
            double headX,
            double headZ)
        {
            double fwdLen = Math.Sqrt(targetForwardX * targetForwardX + targetForwardZ * targetForwardZ);
            double toHeadX = headX - targetX;
            double toHeadZ = headZ - targetZ;
            double dist = Math.Sqrt(toHeadX * toHeadX + toHeadZ * toHeadZ);
            if (fwdLen < 0.05 || dist < 1.5)
                return false;
            double dot = (targetForwardX * toHeadX + targetForwardZ * toHeadZ) / (fwdLen * dist);
            return dot < PincerBlindSpotCosThreshold;
        }

        public static void ComputePredictiveLeadPoint(
            double targetX,
            double targetZ,
            double velX,
            double velZ,
            double leadTimeSec,
            double maxLeadOffsetMeters,
            out double aimX,
            out double aimZ)
        {
            aimX = targetX;
            aimZ = targetZ;
            if (leadTimeSec <= 0.0 || maxLeadOffsetMeters <= 0.0)
                return;

            double speed = Math.Sqrt(velX * velX + velZ * velZ);
            if (speed < 0.15)
                return;

            double clampedSpeed = Math.Min(speed, MaxTrackedTargetSpeedMetersPerSec);
            double offset = Math.Min(clampedSpeed * leadTimeSec, maxLeadOffsetMeters);
            double scale = offset / speed;
            aimX = targetX + velX * scale;
            aimZ = targetZ + velZ * scale;
        }

        public static double ComputeSpitLeadTimeSec(double distanceMeters)
        {
            if (distanceMeters <= 0.0) return 0.0;
            return Math.Clamp(distanceMeters / HeadSludgeOrbSpeedMetersPerSec, MinSpitLeadTimeSec, MaxSpitLeadTimeSec);
        }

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

        public static bool ShouldExpandBossHudElements(int groupCount, int aliveCount, bool secondGroupActive)
            => aliveCount >= 2 && (groupCount < 2 || !secondGroupActive);

        public static bool ShouldTrimBossHudElements(int groupCount, int aliveCount, bool extraGroupActive)
            => aliveCount > 0 && groupCount > aliveCount && extraGroupActive;

        public static bool ShouldRestoreSingleBossHudOnReset(bool hasActiveEncounter, bool isOwnedMultiStrategy, bool resetPending)
            => !hasActiveEncounter && isOwnedMultiStrategy && resetPending;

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
