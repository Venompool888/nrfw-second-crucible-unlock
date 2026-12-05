using System;
using System.Collections.Generic;
using System.Linq;

namespace NRFWWeapons
{
    internal enum WeaponFamily
    {
        Nunchaku = 0,
        Crossbow = 1,
        Katana = 2,
    }

    internal sealed record WeaponHookSpec(string Type, string Method, string Return, string[] Args, bool IsDeferred);

    internal sealed record WeaponActionOverride(int ArmamentActionType, long[] ActionGuids);

    internal sealed record CustomActionTimelineSpec(
        long BaseActionGuid,
        long ClonedActionGuid,
        string PathSuffix,
        int FrameCount,
        double DurationSeconds,
        double ActiveStartSeconds,
        double RecoveryStartSeconds,
        double ColliderStartSeconds,
        double ColliderEndSeconds,
        bool IncludeLeftHandCollider,
        double QueueWindowStartSeconds,
        double NextAttackWindowStartSeconds,
        double MovementInterruptStartSeconds);

    internal sealed record CustomWeaponSpec(
        string Key,
        int Slot,
        WeaponFamily Family,
        int WeaponClass,
        int WeaponType,
        int HandType,
        int MovesetLabel,
        int BaseAttributes,
        int DropLevel,
        int BaseItemValue,
        double DamageMultiplier,
        double StaminaMultiplier,
        long TemplateWeaponGuid,
        long TemplateArmamentGuid,
        long BaseActionSelectionGuid,
        bool CloneActionSelection,
        WeaponActionOverride[] ActionOverrides,
        string PrefabGuidHex,
        ulong PrefabGuidData1,
        ulong PrefabGuidData2,
        string NameZh,
        string NameEn,
        string DescZh,
        string DescEn)
    {
        // Reserved DynamicExplicit GUID subspace for T-049 ("T049" = 0x54303439), disjoint from QDB and Necromancy (T015/T023).
        private ulong GuidBase => WeaponsPolicy.GuidSubspaceBase + (ulong)Slot * 0x10UL;
        internal long ItemGuid => unchecked((long)((GuidBase + 1UL) | 0xC000000000000000UL));
        internal long ItemDataGuid => unchecked((long)((GuidBase + 2UL) | 0x8000000000000000UL));
        internal long ArmamentGuid => unchecked((long)((GuidBase + 3UL) | 0xC000000000000000UL));
        internal long SelectionSeedId => unchecked((long)((GuidBase + 4UL) | 0x8000000000000000UL));
        internal long CustomActionSelectionGuid => unchecked((long)((GuidBase + 5UL) | 0xC000000000000000UL));
        internal long EffectiveActionSelectionGuid => CloneActionSelection ? CustomActionSelectionGuid : BaseActionSelectionGuid;
    }

    // Pure managed policy and constants; zero Unity/IL2CPP dependencies so offline tests and PE audits compile this file alone.
    internal static class WeaponsPolicy
    {
        internal const string Version = "0.1.1-t133.1";
        internal const string ExpectedBuildId = "22928553";
        internal const long ExpectedGameAssemblyBytes = 217805824L;
        internal const long ExpectedMetadataBytes = 31206504L;
        internal const long ExpectedQdbBytes = 553621468L;

        internal const ulong GuidSubspaceBase = 0x0000543034390000UL;
        internal const double MenuHookDelaySeconds = 0.0;
        internal const int GrantSettleFrames = 90;
        internal const int GrantedWeaponRarity = 0; // ItemRarity.White

        internal const float DefaultDamageScale = 1.0f;
        internal const float MinDamageScale = 0.5f;
        internal const float MaxDamageScale = 2.0f;

        // Public 22928553 BalanceConfigData & Ilaria L1 unconditional vendor row template.
        internal const long BalanceConfigGuid = 2143217352858790467L;
        internal const long IlariaLevel1StockTable = 924711130397017698L;

        // Shipped weapon templates (public 22928553, ThomasApproved=true, verified in QDB).
        internal const long TemplateChippedDaggersGuid = 1029814847506162097L;
        internal const long TemplateChippedDaggersArmamentGuid = 3014248979129772201L;
        internal const long TemplateChippedDaggersColliderGuid = 4300916674396351440L;
        internal const long RightBladeColliderIdGuid = 4388869135888560572L;
        internal const long LeftBladeColliderIdGuid = 2411375789850285290L;
        internal const long TemplateShortBowGuid = 4501034379633562415L;
        internal const long TemplateShortBowArmamentGuid = 580069477526558950L;
        internal const long TemplateDivineScimitarGuid = 4038138760236720226L;
        internal const long TemplateDivineScimitarArmamentGuid = 3619224034813200547L;

        // Shipped native ActionSelectionData assets (public 22928553).
        internal const long NunchucksActionsGuid = 4241969146825480630L;
        internal const long CrossbowssActionsGuid = 4396965707126032317L;
        internal const long WakizashisActionsGuid = 1915619474133158127L;

        // Native ArmamentActionType enum values.
        internal const int ActionTypeSpecials = 0;
        internal const int ActionTypeNormalCombos = 1;
        internal const int ActionTypeRunCombos = 2;
        internal const int ActionTypeQuickstepCombos = 3;
        internal const int ActionTypeRollCombos = 4;
        internal const int ActionTypeKnockdowns = 5;
        internal const int ActionTypePlungeAttacks = 6;
        internal const int ActionTypeParries = 7;

        // Public 22928553 QDB native Nunchaku ArmamentFilter, FinisherWeaponConfig (Riposte) & DropLevel threshold.
        internal const int MinElementalTraitDropLevel = 4; // QDB elemental traits (fire/ice/lightning/plagueDamageOverride) require DropLevel >= 4.
        internal const long OfficialWorldLutGuid = 8265928748392077239L;
        internal const long NunchucksArmamentFilterGuid = 232652584756839709L;
        internal const long HumanoidRiposteFinisherConfigGuid = 1329251254093988863L;
        internal const long BruiserRiposteFinisherConfigGuid = 2304334566342820840L;
        internal static readonly long[] RiposteFinisherConfigGuids =
        {
            HumanoidRiposteFinisherConfigGuid,
            BruiserRiposteFinisherConfigGuid,
        };

        // Native WeaponClass / WeaponType / HandType / MovesetLabel / AttributeMask / DamageVisualType integer values.
        internal const int WeaponClassDoubleDagger = 17;
        internal const int WeaponClassBow = 20;
        internal const int WeaponClassGreatbow = 21;
        internal const int WeaponClassCrossbow = 30;
        internal const int WeaponClassNunchaku = 32;
        internal const int WeaponClassKatana = 34;

        internal const int DamageVisualTypePierce = 1;
        internal const int DamageVisualTypeSlashLight = 2;
        internal const int DamageVisualTypeCrushLight = 4;

        internal const int WeaponTypeDoubleDagger = 30;
        internal const int WeaponTypeGreatBow = 26;
        internal const int WeaponTypeCurvedGreatsword = 24;
        internal const int WeaponTypeCrossbow = 23;
        internal const int WeaponTypeNunchaku = 34;
        internal const int WeaponTypeKatana = 37;

        internal const int HandTypeTwoHandedMelee = 2;
        internal const int HandTypeRangedMainHand = 5;

        internal const int MovesetKatana = 6;
        internal const int MovesetHandToHand = 11;
        internal const int MovesetCrossbow = 14;

        internal const int AttrStrength = 4;
        internal const int AttrDexterity = 8;
        internal const int AttrStrengthDexterity = 12;

        // ---- Verified native Nunchaku actions (9 total) ----
        internal const long NunchuckAttackA1 = 1726228324004910629L;
        internal const long NunchuckAttackB1 = 3839209274264759487L;
        internal const long NunchuckAttackC1 = 3126051294307045458L;
        internal const long NunchuckAttackD1 = 3532398397317808146L;
        internal const long NunchuckRoll = 3208179112555823044L;
        internal const long NunchuckRollAttackA = 3823363275440246258L;
        internal const long NunchuckRunAttackA = 1864856737950289261L;
        internal const long NunchuckWhirlwind = 447342414696793214L;
        internal const long NunchuckDoubleStrike = 1728973463402988267L;

        // ---- T-083 Nunchaku cloned collider & repaired action timelines (DynamicExplicit, disjoint from QDB/weapon slots/Necromancy) ----
        internal const long NunchakuColliderGuid = unchecked((long)(0x0000543034390100UL | 0xC000000000000000UL));
        internal const long ClonedNunchuckAttackA1 = unchecked((long)(0x0000543034390101UL | 0xC000000000000000UL));
        internal const long ClonedNunchuckAttackB1 = unchecked((long)(0x0000543034390102UL | 0xC000000000000000UL));
        internal const long ClonedNunchuckRollAttackA = unchecked((long)(0x0000543034390103UL | 0xC000000000000000UL));
        internal const long ClonedNunchuckDoubleStrike = unchecked((long)(0x0000543034390104UL | 0xC000000000000000UL));
        internal const long ClonedNunchuckWhirlwind = unchecked((long)(0x0000543034390105UL | 0xC000000000000000UL));
        internal const long ClonedNunchuckRoll = unchecked((long)(0x0000543034390106UL | 0xC000000000000000UL));

        // Collider bounds matching outward-shifted ironwhipChainsView mesh (grip at Y=0, outer stick ends at Y=+1.22).
        internal const double NunchakuColliderExtentX = 0.14;
        internal const double NunchakuColliderExtentY = 0.72;
        internal const double NunchakuColliderExtentZ = 0.14;
        internal const double NunchakuColliderOffsetY = 0.48;

        // View grip anchor & dynamic wrist-whip lag constants for static-mesh ironwhipChainsView.prefab.
        internal const float NunchakuGripOffsetY = 0.49f;
        internal const float NunchakuWhipMaxAngleDeg = 22.0f;
        internal const float NunchakuWhipVelocityGain = 4.2f;
        internal const float NunchakuWhipFollowRate = 18.0f;
        internal const float NunchakuWhipReturnRate = 10.0f;

        internal const int CharacterBoneRightHandSocket = 1000;
        internal const int CharacterBoneLeftHandSocket = 1003;
        internal const int ActionSectionInterruptibleByAll = 2;
        internal const int ActionSectionInterruptibleByMovement = 3;
        internal const int ActionSectionInterruptibleByAction = 4;
        internal const int ActionSectionInterruptibleByNextAttack = 6;
        internal const int ActionSectionAllowActionQueueing = 10;

        // Timings derived directly from QDB .qanim FrameCount (60fps) and hand-bone peak swing telemetry.
        internal static readonly CustomActionTimelineSpec[] NunchakuActionTimelines =
        {
            new CustomActionTimelineSpec(
                NunchuckAttackA1, ClonedNunchuckAttackA1, "NunchakuAttackA1",
                FrameCount: 32, DurationSeconds: 32.0 / 60.0,
                ActiveStartSeconds: 0.1000, RecoveryStartSeconds: 0.4000,
                ColliderStartSeconds: 0.1000, ColliderEndSeconds: 0.3667, IncludeLeftHandCollider: true,
                QueueWindowStartSeconds: 0.1000, NextAttackWindowStartSeconds: 0.3500, MovementInterruptStartSeconds: 0.4333),
            new CustomActionTimelineSpec(
                NunchuckAttackB1, ClonedNunchuckAttackB1, "NunchakuAttackB1",
                FrameCount: 36, DurationSeconds: 36.0 / 60.0,
                ActiveStartSeconds: 0.0500, RecoveryStartSeconds: 0.2167,
                ColliderStartSeconds: 0.0500, ColliderEndSeconds: 0.2167, IncludeLeftHandCollider: true,
                QueueWindowStartSeconds: 0.0833, NextAttackWindowStartSeconds: 0.2000, MovementInterruptStartSeconds: 0.4000),
            new CustomActionTimelineSpec(
                NunchuckRollAttackA, ClonedNunchuckRollAttackA, "NunchakuRollAttackA",
                FrameCount: 80, DurationSeconds: 80.0 / 60.0,
                ActiveStartSeconds: 0.2833, RecoveryStartSeconds: 0.7167,
                ColliderStartSeconds: 0.3000, ColliderEndSeconds: 0.7000, IncludeLeftHandCollider: true,
                QueueWindowStartSeconds: 0.2000, NextAttackWindowStartSeconds: 0.6833, MovementInterruptStartSeconds: 0.8500),
            new CustomActionTimelineSpec(
                NunchuckDoubleStrike, ClonedNunchuckDoubleStrike, "NunchakuDoubleStrike",
                FrameCount: 97, DurationSeconds: 97.0 / 60.0,
                ActiveStartSeconds: 0.0833, RecoveryStartSeconds: 0.6833,
                ColliderStartSeconds: 0.0833, ColliderEndSeconds: 0.6667, IncludeLeftHandCollider: true,
                QueueWindowStartSeconds: 0.1500, NextAttackWindowStartSeconds: 0.6500, MovementInterruptStartSeconds: 0.9000),
            new CustomActionTimelineSpec(
                NunchuckWhirlwind, ClonedNunchuckWhirlwind, "NunchakuWhirlwind",
                FrameCount: 100, DurationSeconds: 100.0 / 60.0,
                ActiveStartSeconds: 0.2667, RecoveryStartSeconds: 0.8667,
                ColliderStartSeconds: 0.2667, ColliderEndSeconds: 0.8500, IncludeLeftHandCollider: true,
                QueueWindowStartSeconds: 0.2000, NextAttackWindowStartSeconds: 0.8333, MovementInterruptStartSeconds: 1.0500),
            new CustomActionTimelineSpec(
                NunchuckRoll, ClonedNunchuckRoll, "NunchakuRoll",
                FrameCount: 90, DurationSeconds: 90.0 / 60.0,
                ActiveStartSeconds: 0.1500, RecoveryStartSeconds: 0.8167,
                ColliderStartSeconds: 0.1500, ColliderEndSeconds: 0.8000, IncludeLeftHandCollider: true,
                QueueWindowStartSeconds: 0.1500, NextAttackWindowStartSeconds: 0.7833, MovementInterruptStartSeconds: 0.9500),
        };

        internal static readonly long[] AllNunchakuActions =
        {
            NunchuckAttackA1, NunchuckAttackB1, NunchuckAttackC1, NunchuckAttackD1,
            NunchuckRoll, NunchuckRollAttackA, NunchuckRunAttackA, NunchuckWhirlwind, NunchuckDoubleStrike,
        };

        // ---- Verified native Crossbow actions (4 total) ----
        internal const long CrossbowAttackA1Sniper = 3675416429875070644L;
        internal const long CrossbowAttackB1Mortar = 1510907019305035194L;
        internal const long CrossbowAttackC1Buckshot = 4291144679372486793L;
        internal const long CrossbowPowershot = 3279326425498720525L;

        internal static readonly long[] AllCrossbowActions =
        {
            CrossbowAttackA1Sniper, CrossbowAttackB1Mortar, CrossbowAttackC1Buckshot, CrossbowPowershot,
        };

        // ---- Verified native Katana actions (18 total: 9 ComboA + 6 ComboB + 3 Run/Roll/Knockdown) ----
        internal const long KatanaAttackA1 = 573082663385534390L;
        internal const long KatanaAttackA1Charge = 44748942495667434L;
        internal const long KatanaAttackA1Windup = 1728636467441369348L;
        internal const long KatanaAttackB1 = 2164124137728531921L;
        internal const long KatanaAttackB1Charge = 1622985881184351375L;
        internal const long KatanaAttackB1Windup = 715083158289170356L;
        internal const long KatanaAttackC1 = 259220008832863075L;
        internal const long KatanaAttackC1Charge = 759024305973072067L;
        internal const long KatanaAttackC1Windup = 2551246871904198865L;
        internal const long KatanaAttackA2 = 3739782659041120221L;
        internal const long KatanaAttackA2Windup = 2774862828290621571L;
        internal const long KatanaAttackB2 = 2798408737567466477L;
        internal const long KatanaAttackC2 = 315707590032425339L;
        internal const long KatanaAttackD2 = 1902970450746297194L;
        internal const long KatanaAttackE2 = 1368789307061241909L;
        internal const long KatanaAttackFromKnockdown = 3266693941986187381L;
        internal const long KatanaRollAttackA1 = 2518234500500815371L;
        internal const long KatanaRunAttackA1 = 37304596126609985L;

        internal static readonly long[] AllKatanaActions =
        {
            KatanaAttackA1, KatanaAttackA1Charge, KatanaAttackA1Windup,
            KatanaAttackB1, KatanaAttackB1Charge, KatanaAttackB1Windup,
            KatanaAttackC1, KatanaAttackC1Charge, KatanaAttackC1Windup,
            KatanaAttackA2, KatanaAttackA2Windup, KatanaAttackB2, KatanaAttackC2, KatanaAttackD2, KatanaAttackE2,
            KatanaAttackFromKnockdown, KatanaRollAttackA1, KatanaRunAttackA1,
        };

        // ---- Fillmore (blacksmith) vendor tables and restock activities (public 22928553) ----
        // L2 includes L1 and L3 includes L2 via AdditionalTables, so appending to Early, L1, L4, L5, L6 covers every level once.
        internal static readonly (string Label, long TableGuid)[] FillmoreStockTables =
        {
            ("Early", 2521497767272842950L),
            ("L1", 2418284848483080240L),
            ("L4", 2314496376026865766L),
            ("L5", 95547329690038630L),
            ("L6", 1358472453313388265L),
        };

        internal static readonly (string Label, long ActivityGuid)[] FillmoreRestockActivities =
        {
            ("Early", 59929708785575250L),
            ("L1", 113447170936162732L),
            ("L2", 3557488696656098190L),
            ("L3", 352965262676778698L),
            ("L4", 649520977185005448L),
            ("L5", 3661398497315161345L),
            ("L6", 133279115703983241L),
        };

        // ---- BalanceConfigData WeaponType fallback mappings ----
        internal static readonly (int TargetWeaponType, int FallbackWeaponType)[] BalanceTypeFallbacks =
        {
            (WeaponTypeNunchaku, WeaponTypeDoubleDagger),
            (WeaponTypeCrossbow, WeaponTypeGreatBow),
            (WeaponTypeKatana, WeaponTypeCurvedGreatsword),
        };

        // ---- All 6 custom weapons (2 per restored class) ----
        internal static readonly CustomWeaponSpec[] Weapons =
        {
            new CustomWeaponSpec(
                Key: "nunchaku_ironwhip",
                Slot: 0,
                Family: WeaponFamily.Nunchaku,
                WeaponClass: WeaponClassNunchaku,
                WeaponType: WeaponTypeNunchaku,
                HandType: HandTypeTwoHandedMelee,
                MovesetLabel: MovesetHandToHand,
                BaseAttributes: AttrStrengthDexterity,
                DropLevel: MinElementalTraitDropLevel,
                BaseItemValue: 115,
                DamageMultiplier: 1.00,
                StaminaMultiplier: 0.90,
                TemplateWeaponGuid: TemplateChippedDaggersGuid,
                TemplateArmamentGuid: TemplateChippedDaggersArmamentGuid,
                BaseActionSelectionGuid: NunchucksActionsGuid,
                CloneActionSelection: true,
                ActionOverrides: new[]
                {
                    new WeaponActionOverride(ActionTypeNormalCombos, new[] { NunchuckAttackA1, NunchuckAttackB1, NunchuckRollAttackA, NunchuckDoubleStrike }),
                    new WeaponActionOverride(ActionTypeRunCombos, new[] { NunchuckRoll }),
                    new WeaponActionOverride(ActionTypeQuickstepCombos, new[] { NunchuckRoll }),
                    new WeaponActionOverride(ActionTypeRollCombos, new[] { NunchuckRollAttackA }),
                },
                PrefabGuidHex: "27889b5d7742360438c318910e8d74fa",
                PrefabGuidData1: 0x3604774227889B5DUL,
                PrefabGuidData2: 0xFA748D0E9118C338UL,
                NameZh: "铁鞭双节棍",
                NameEn: "Ironwhip Nunchaku",
                DescZh: "以精钢锁链相连的双持双节棍，招式疾猛连绵，支持双手通用符文。",
                DescEn: "Dual-wielded iron chain nunchaku with swift four-hit combos. Compatible with two-handed runes."),

            new CustomWeaponSpec(
                Key: "nunchaku_whirlwind",
                Slot: 1,
                Family: WeaponFamily.Nunchaku,
                WeaponClass: WeaponClassNunchaku,
                WeaponType: WeaponTypeNunchaku,
                HandType: HandTypeTwoHandedMelee,
                MovesetLabel: MovesetHandToHand,
                BaseAttributes: AttrDexterity,
                DropLevel: 11,
                BaseItemValue: 165,
                DamageMultiplier: 1.08,
                StaminaMultiplier: 0.95,
                TemplateWeaponGuid: TemplateChippedDaggersGuid,
                TemplateArmamentGuid: TemplateChippedDaggersArmamentGuid,
                BaseActionSelectionGuid: NunchucksActionsGuid,
                CloneActionSelection: true,
                ActionOverrides: new[]
                {
                    new WeaponActionOverride(ActionTypeNormalCombos, new[] { NunchuckAttackA1, NunchuckAttackB1, NunchuckDoubleStrike, NunchuckWhirlwind }),
                    new WeaponActionOverride(ActionTypeRunCombos, new[] { NunchuckRollAttackA }),
                    new WeaponActionOverride(ActionTypeQuickstepCombos, new[] { NunchuckRollAttackA }),
                    new WeaponActionOverride(ActionTypeRollCombos, new[] { NunchuckRoll }),
                },
                PrefabGuidHex: "27889b5d7742360438c318910e8d74fa",
                PrefabGuidData1: 0x3604774227889B5DUL,
                PrefabGuidData2: 0xFA748D0E9118C338UL,
                NameZh: "旋风双节棍",
                NameEn: "Whirlwind Nunchaku",
                DescZh: "融合双连击、旋风扫荡与翻滚突袭的进阶双节棍，攻势如骤雨般连绵不绝。",
                DescEn: "Masterwork nunchaku weaving double strikes, whirlwind sweeps, and rolling rushes into its combo."),

            new CustomWeaponSpec(
                Key: "crossbow_siege",
                Slot: 2,
                Family: WeaponFamily.Crossbow,
                WeaponClass: WeaponClassCrossbow,
                WeaponType: WeaponTypeCrossbow,
                HandType: HandTypeRangedMainHand,
                MovesetLabel: MovesetCrossbow,
                BaseAttributes: AttrStrengthDexterity,
                DropLevel: 1,
                BaseItemValue: 120,
                DamageMultiplier: 1.15,
                StaminaMultiplier: 1.05,
                TemplateWeaponGuid: TemplateShortBowGuid,
                TemplateArmamentGuid: TemplateShortBowArmamentGuid,
                BaseActionSelectionGuid: CrossbowssActionsGuid,
                CloneActionSelection: true,
                ActionOverrides: new[]
                {
                    new WeaponActionOverride(ActionTypeNormalCombos, new[] { CrossbowAttackA1Sniper, CrossbowAttackB1Mortar, CrossbowAttackC1Buckshot }),
                    new WeaponActionOverride(ActionTypeRunCombos, new[] { CrossbowAttackC1Buckshot }),
                    new WeaponActionOverride(ActionTypeQuickstepCombos, new[] { CrossbowAttackC1Buckshot }),
                    new WeaponActionOverride(ActionTypeRollCombos, new[] { CrossbowAttackA1Sniper }),
                },
                PrefabGuidHex: "61ba3d9a89376dd4983317e5a85225e2",
                PrefabGuidData1: 0x6DD4893761BA3D9AUL,
                PrefabGuidData2: 0xE22552A8E5173398UL,
                NameZh: "攻城重弩",
                NameEn: "Siege Crossbow",
                DescZh: "圣城军械库封存的双手重弩，三段射击依次施展狙击、迫击抛射与近距霰弹。",
                DescEn: "A heavy two-handed crossbow cycling between sniper shot, mortar arc, and buckshot spread."),

            new CustomWeaponSpec(
                Key: "crossbow_arbalest",
                Slot: 3,
                Family: WeaponFamily.Crossbow,
                WeaponClass: WeaponClassCrossbow,
                WeaponType: WeaponTypeCrossbow,
                HandType: HandTypeRangedMainHand,
                MovesetLabel: MovesetCrossbow,
                BaseAttributes: AttrDexterity,
                DropLevel: 11,
                BaseItemValue: 180,
                DamageMultiplier: 1.25,
                StaminaMultiplier: 1.15,
                TemplateWeaponGuid: TemplateShortBowGuid,
                TemplateArmamentGuid: TemplateShortBowArmamentGuid,
                BaseActionSelectionGuid: CrossbowssActionsGuid,
                CloneActionSelection: true,
                ActionOverrides: new[]
                {
                    new WeaponActionOverride(ActionTypeNormalCombos, new[] { CrossbowAttackA1Sniper, CrossbowPowershot }),
                    new WeaponActionOverride(ActionTypeRunCombos, new[] { CrossbowAttackB1Mortar }),
                    new WeaponActionOverride(ActionTypeQuickstepCombos, new[] { CrossbowAttackB1Mortar }),
                    new WeaponActionOverride(ActionTypeRollCombos, new[] { CrossbowAttackC1Buckshot }),
                },
                PrefabGuidHex: "bd195f08972a3d740a0f0d0f32a79e3f",
                PrefabGuidData1: 0x3D74972ABD195F08UL,
                PrefabGuidData2: 0x3F9EA7320F0D0F0AUL,
                NameZh: "破甲重弩",
                NameEn: "Arbalest Crossbow",
                DescZh: "精锻钢臂重弩，将高穿透狙击与强力重射融为一体，远程压制力惊人。",
                DescEn: "A steel-limbed arbalest pairing sniper bolts with devastating powershots."),

            new CustomWeaponSpec(
                Key: "katana_sakura",
                Slot: 4,
                Family: WeaponFamily.Katana,
                WeaponClass: WeaponClassKatana,
                WeaponType: WeaponTypeKatana,
                HandType: HandTypeTwoHandedMelee,
                MovesetLabel: MovesetKatana,
                BaseAttributes: AttrDexterity,
                DropLevel: 1,
                BaseItemValue: 135,
                DamageMultiplier: 1.05,
                StaminaMultiplier: 0.90,
                TemplateWeaponGuid: TemplateDivineScimitarGuid,
                TemplateArmamentGuid: TemplateDivineScimitarArmamentGuid,
                BaseActionSelectionGuid: WakizashisActionsGuid,
                CloneActionSelection: true,
                ActionOverrides: new[]
                {
                    new WeaponActionOverride(ActionTypeNormalCombos, new[] { KatanaAttackA2Windup, KatanaAttackA2, KatanaAttackB2, KatanaAttackC2, KatanaAttackD2, KatanaAttackE2 }),
                    new WeaponActionOverride(ActionTypeRunCombos, new[] { KatanaRunAttackA1 }),
                    new WeaponActionOverride(ActionTypeQuickstepCombos, new[] { KatanaRunAttackA1 }),
                    new WeaponActionOverride(ActionTypeRollCombos, new[] { KatanaRollAttackA1 }),
                    new WeaponActionOverride(ActionTypeKnockdowns, new[] { KatanaAttackFromKnockdown }),
                },
                PrefabGuidHex: "4f92c504c931491498f2f10b6c647ecf",
                PrefabGuidData1: 0x4914C9314F92C504UL,
                PrefabGuidData2: 0xCF7E646C0BF1F298UL,
                NameZh: "落樱太刀",
                NameEn: "Sakura Katana",
                DescZh: "刃长而轻灵的双手太刀，起手迅捷，可斩出行云流水的太刀五段连击。",
                DescEn: "A graceful two-handed katana unleashing the complete five-stage flowing slash combo."),

            new CustomWeaponSpec(
                Key: "katana_odachi",
                Slot: 5,
                Family: WeaponFamily.Katana,
                WeaponClass: WeaponClassKatana,
                WeaponType: WeaponTypeKatana,
                HandType: HandTypeTwoHandedMelee,
                MovesetLabel: MovesetKatana,
                BaseAttributes: AttrStrengthDexterity,
                DropLevel: 11,
                BaseItemValue: 190,
                DamageMultiplier: 1.15,
                StaminaMultiplier: 1.00,
                TemplateWeaponGuid: TemplateDivineScimitarGuid,
                TemplateArmamentGuid: TemplateDivineScimitarArmamentGuid,
                BaseActionSelectionGuid: WakizashisActionsGuid,
                CloneActionSelection: false,
                ActionOverrides: Array.Empty<WeaponActionOverride>(),
                PrefabGuidHex: "02c35806629eaf84495ccc1855d64865",
                PrefabGuidData1: 0xAF84629E02C35806UL,
                PrefabGuidData2: 0x6548D65518CC5C49UL,
                NameZh: "绯刃大太刀",
                NameEn: "Crimson Odachi",
                DescZh: "厚重凌厉的双手大太刀，三段居合均可蓄力重斩，兼具爆发与削韧。",
                DescEn: "A heavy two-handed odachi with three chargeable iaido slashes and high poise break."),
        };

        // Exact Harmony hooks installed by NRFWWeapons; audited 1:1 against generated IL2CPP assemblies and built DLL.
        internal static readonly WeaponHookSpec[] Hooks =
        {
            new WeaponHookSpec(
                "Il2CppQuantum.SystemSetup", "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppQuantum.InitializeContentSystem", "OnInit", "Void",
                new[] { "Il2CppQuantum.Frame" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppQuantum.EndOfFrameSystem", "Update", "Void",
                new[] { "Il2CppQuantum.Frame" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppQuantum.PlayerSerialization", "LoadHeroFromPlayerSerializedData", "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.CharacterContents" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2Cpp.HeroItemDataAsset", "GetName", "System.String",
                Array.Empty<string>(), IsDeferred: true),
            new WeaponHookSpec(
                "Il2Cpp.HeroItemDataAsset", "GetDescription", "System.String",
                Array.Empty<string>(), IsDeferred: true),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.HeroWeaponView", "OnEquip", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.HeroWeaponView", "OnUpdate", "Void",
                new[] { "System.Single" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.HeroWeaponView", "CleanUp", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "LateUpdateTick", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppQuantum.ProjectileData", "UpdateReleasedProjectile", "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppPhoton.Deterministic.FP" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppQuantum.ProjectileData", "ShouldMissileStop", "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppQuantum.ActionData", "GetProjectileData", "Il2CppQuantum.ProjectileData",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.ActionProjectileEvent" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.ProjectileView", "OnBoundToEntity", "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.ProjectileView", "OnProjectileReleased", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.ProjectileView", "OnUpdate", "Void",
                new[] { "Il2CppMoon.TheLoop.ViewFrame", "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "System.Single" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.ProjectileView", "OnProjectileStopped", "Void",
                new[] { "Il2CppQuantum.ProjectileStopData" }, IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.ProjectileView", "OnUnboundFromEntity", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new WeaponHookSpec(
                "Il2CppMoon.Forsaken.ProjectileView", "OnReturnedToPool", "Void",
                Array.Empty<string>(), IsDeferred: false),
        };

        // Shield runes whose QDB CompatibleClasses carry stray Bow(20)/Greatbow(21) flags (same QDB bug mitigated in NRFWArsenal).
        internal static readonly HashSet<long> KnownShieldRuneGuids = new()
        {
            4573976572552600279L, // pushBack
            2038304841394432203L, // shieldRush
            324987915660506834L,  // specialMultiHit
            2250504576868932831L, // specialMultiHitThreeHit
            756428970821212210L,  // shieldSmash
            3434208283508554389L, // throw
            181307658755416007L,  // charge
            1932758997301941310L, // shieldThrow
            3584137397152135416L, // specialDash
            1436646249263465568L, // specialDodge
            868539563352394587L,  // specialSlam
        };

        // Known Necromancy custom GUIDs (T-015/T-023) used by offline tests to prove zero collision.
        internal static readonly long[] KnownNecromancyCustomGuids =
        {
            unchecked((long)0xC000543032330001UL),
            unchecked((long)0x8000543032330003UL),
            unchecked((long)0xC000543032330004UL),
            unchecked((long)0x8000543032330005UL),
        };

        internal static float ClampDamageScale(float scale) =>
            float.IsNaN(scale) || float.IsInfinity(scale) ? DefaultDamageScale : Math.Clamp(scale, MinDamageScale, MaxDamageScale);

        internal static long ToFpRaw(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 65536L;
            double clamped = Math.Clamp(value, 0.1, 10.0);
            return (long)Math.Round(clamped * 65536.0);
        }

        internal static double EffectiveDamageMultiplier(CustomWeaponSpec spec, float globalScale) =>
            Math.Clamp((spec?.DamageMultiplier ?? 1.0) * ClampDamageScale(globalScale), 0.25, 4.0);

        internal static bool IsWeaponEnabled(CustomWeaponSpec spec, bool masterEnabled, bool nunchakuEnabled, bool crossbowEnabled, bool katanaEnabled, string enabledKeysCsv)
        {
            if (!masterEnabled || spec == null) return false;
            bool familyOn = spec.Family switch
            {
                WeaponFamily.Nunchaku => nunchakuEnabled,
                WeaponFamily.Crossbow => crossbowEnabled,
                WeaponFamily.Katana => katanaEnabled,
                _ => false,
            };
            if (!familyOn) return false;
            if (string.IsNullOrWhiteSpace(enabledKeysCsv)) return true;
            foreach (string raw in enabledKeysCsv.Split(','))
            {
                if (string.Equals(raw.Trim(), spec.Key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        internal static CustomWeaponSpec[] SelectEnabledWeapons(bool masterEnabled, bool nunchakuEnabled, bool crossbowEnabled, bool katanaEnabled, string enabledKeysCsv) =>
            Weapons.Where(w => IsWeaponEnabled(w, masterEnabled, nunchakuEnabled, crossbowEnabled, katanaEnabled, enabledKeysCsv)).ToArray();

        internal static bool IsTargetCharacter(string configuredCharacter, string actualCharacter) =>
            !string.IsNullOrWhiteSpace(configuredCharacter) &&
            !string.IsNullOrWhiteSpace(actualCharacter) &&
            string.Equals(configuredCharacter.Trim(), actualCharacter.Trim(), StringComparison.OrdinalIgnoreCase);

        internal static bool HasGrant(string grantedCsv, string character, string weaponKey)
        {
            if (string.IsNullOrWhiteSpace(character) || string.IsNullOrWhiteSpace(weaponKey)) return false;
            string token = character.Trim() + ":" + weaponKey.Trim();
            foreach (string entry in (grantedCsv ?? "").Split(','))
            {
                if (string.Equals(entry.Trim(), token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        internal static string AddGrant(string grantedCsv, string character, string weaponKey)
        {
            if (string.IsNullOrWhiteSpace(character) || string.IsNullOrWhiteSpace(weaponKey)) return grantedCsv ?? "";
            if (HasGrant(grantedCsv, character, weaponKey)) return grantedCsv ?? "";
            string token = character.Trim() + ":" + weaponKey.Trim();
            return string.IsNullOrWhiteSpace(grantedCsv) ? token : grantedCsv.Trim().TrimEnd(',') + "," + token;
        }

        internal static (ulong Data1, ulong Data2) ParseUnityPrefabGuid(string hex32)
        {
            if (string.IsNullOrWhiteSpace(hex32) || hex32.Trim().Length != 32)
                throw new ArgumentException("Expected 32-hex Unity GUID", nameof(hex32));
            var guid = Guid.ParseExact(hex32.Trim(), "N");
            byte[] bytes = guid.ToByteArray();
            return (BitConverter.ToUInt64(bytes, 0), BitConverter.ToUInt64(bytes, 8));
        }

        internal static bool IsShieldMisTaggedRune(long runeGuid) =>
            runeGuid != 0L && KnownShieldRuneGuids.Contains(runeGuid);

        internal static bool ShouldAddCrossbowCompatibility(IReadOnlyList<int> compatibleClasses, long runeGuid = 0L)
        {
            if (IsShieldMisTaggedRune(runeGuid)) return false;
            if (compatibleClasses == null || compatibleClasses.Count == 0) return false;
            bool hasBow = false;
            for (int i = 0; i < compatibleClasses.Count; ++i)
            {
                int c = compatibleClasses[i];
                if (c == WeaponClassCrossbow) return false;
                if (c == WeaponClassBow || c == WeaponClassGreatbow) hasBow = true;
            }
            return hasBow;
        }

        // Original shipped-but-unreleased ironwhipChainsView.prefab serialized WeaponData GUID.
        internal const long OriginalIronwhipWeaponDataGuid = 4186359201360208948L;

        internal static bool IsNunchakuItemGuid(long itemGuid)
        {
            foreach (var w in Weapons)
            {
                if (w.Family == WeaponFamily.Nunchaku && w.ItemGuid == itemGuid)
                    return true;
            }
            return false;
        }

        internal static bool IsNunchakuViewWeapon(long weaponGuid, string viewName)
        {
            if (weaponGuid == OriginalIronwhipWeaponDataGuid || IsNunchakuItemGuid(weaponGuid))
                return true;
            return !string.IsNullOrEmpty(viewName) &&
                   viewName.IndexOf("ironwhipChains", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static (int Startup, int Active, int Recovery) ComputeActionSegmentFrames(CustomActionTimelineSpec spec)
        {
            int startFrames = Math.Max(1, (int)Math.Round(spec.ActiveStartSeconds * 60.0));
            int activeFrames = Math.Max(1, (int)Math.Round((spec.RecoveryStartSeconds - spec.ActiveStartSeconds) * 60.0));
            int recoveryFrames = Math.Max(1, spec.FrameCount - startFrames - activeFrames);
            return (startFrames, activeFrames, recoveryFrames);
        }

        internal static double ComputeInterruptibleByAllStartSeconds(CustomActionTimelineSpec spec) =>
            Math.Min(spec.DurationSeconds, Math.Max(spec.MovementInterruptStartSeconds, spec.DurationSeconds - 0.10));

        internal static double ClampWhipAngle(double degrees) =>
            double.IsNaN(degrees) || double.IsInfinity(degrees)
                ? 0.0
                : Math.Clamp(degrees, -NunchakuWhipMaxAngleDeg, NunchakuWhipMaxAngleDeg);

        internal static string GetEmbeddedIconResourceName(CustomWeaponSpec spec) =>
            spec != null && (spec.Family == WeaponFamily.Nunchaku || spec.Family == WeaponFamily.Crossbow)
                ? "NRFWWeapons.Icons." + spec.Key + ".png"
                : null;

        internal static bool IsEligibleForElementalTraits(CustomWeaponSpec spec) =>
            spec != null && spec.DropLevel >= MinElementalTraitDropLevel;

        internal static int ResolveDefaultDamageVisualType(CustomWeaponSpec spec) =>
            spec?.Family == WeaponFamily.Nunchaku ? DamageVisualTypeCrushLight : 0;

        internal static bool ShouldAddNunchakuRiposteFinisher(IReadOnlyList<int> existingClasses)
        {
            if (existingClasses == null || existingClasses.Count == 0) return false;
            bool hasDoubleDagger = false;
            for (int i = 0; i < existingClasses.Count; ++i)
            {
                int c = existingClasses[i];
                if (c == WeaponClassNunchaku) return false;
                if (c == WeaponClassDoubleDagger) hasDoubleDagger = true;
            }
            return hasDoubleDagger;
        }

        internal static float ComputeNunchakuEnchantmentLocalCenterY(float farHandleLength)
        {
            float safeLen = float.IsFinite(farHandleLength) && farHandleLength > 0.15f ? farHandleLength : 0.48f;
            return safeLen * 0.5f;
        }

        internal static float ComputeNunchakuEnchantmentScaleY(float farHandleLength, float verticalSizeOffset)
        {
            float safeLen = float.IsFinite(farHandleLength) && farHandleLength > 0.15f ? farHandleLength : 0.48f;
            float safeOff = float.IsFinite(verticalSizeOffset) ? verticalSizeOffset : 0f;
            return MathF.Max(0.10f, safeLen + safeOff);
        }
    }
}
