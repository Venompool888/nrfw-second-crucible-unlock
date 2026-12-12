using System;

namespace Arsenal
{
    internal enum ArsenalModule
    {
        ShieldRunes,
        PlugAndPlayRunes,
        WeaponsAndQuivers,
        Armor,
        ClearGems,
        BleedSystem,
        Bombs,
        PlagueWhip,
    }

    internal enum VendorBucket
    {
        Eleanor,
        Fillmore,
        MiraAndMeri,
        Markos,
    }

    internal sealed record ShieldRuneSpec(
        string Key,
        long ItemGuid,
        long ActionGuid,
        int RequiredShieldType,
        string NameZh,
        string NameEn,
        string DescZh,
        string DescEn);

    internal sealed record WeaponColliderWindowSpec(
        int StartFrame,
        int EndFrame,
        int SubDamageId);

    internal sealed record ShieldActionTimelineSpec(
        string Key,
        long ActionGuid,
        long AnimationGuid,
        int TotalFrames,
        int StartupFrames,
        int ActiveFrames,
        int RecoveryFrames,
        int ActiveStartFrame,
        int RecoveryStartFrame,
        int InterruptActionFrame,
        int InterruptAllFrame,
        int QueueingStartFrame,
        WeaponColliderWindowSpec[] ColliderWindows);

    internal sealed record PlugAndPlayRuneSpec(
        string Key,
        long ItemGuid,
        long ActionGuid,
        int[] CompatibleClassesOverride,
        int FocusCostOverride,
        string NameZhOverride,
        string NameEnOverride,
        string DescZhOverride,
        string DescEnOverride);

    internal sealed record ArsenalItemSpec(
        string Key,
        long ItemGuid,
        ArsenalModule Module,
        VendorBucket Vendor,
        int ShopStackCount = 1,
        int ShieldType = 0);

    internal sealed record BleedEnchantmentSpec(
        string Key,
        long EnchantmentGuid,
        int TargetItemTypeMask,
        int DropLevel);

    internal sealed record VendorSpec(
        VendorBucket Bucket,
        string Key,
        (int Level, long TableGuid)[] StockTables,
        (int Level, long ActivityGuid)[] RestockActivities);

    // Pure managed catalog of all verified public/22928553 QDB GUIDs for T-163 (NRFWArsenal public port).
    // Includes 82 Arsenal items + Plague Whip (83rd item); every shipped GUID exists in quantumDatabase.bin
    // and has 0 overlap with StrippedAssetGuidsSet.
    internal static class ArsenalCatalog
    {
        internal const string PluginName = "NRFW Arsenal";
        internal const string TargetBuildId = "22928553";

        // Quantum.ShieldType enum values (verified against Il2Cppmoon.quantum.forsaken.dll).
        internal const int ShieldTypeNone = 0;
        internal const int ShieldTypeLight = 31;
        internal const int ShieldTypeMedium = 33;
        internal const int ShieldTypeGreat = 34;

        // Quantum.WeaponClass enum values.
        internal const int WeaponClassNone = 0;
        internal const int WeaponClassStraightSword = 1;
        internal const int WeaponClassBow = 20;
        internal const int WeaponClassGreatbow = 21;
        internal const int WeaponClassWhip = 33;

        // Quantum.WeaponType enum values.
        internal const int WeaponTypeCurvedSword = 19;
        internal const int WeaponTypeWhip = 36;

        // Quantum.HandType enum values.
        internal const int HandTypeOneHandedMelee = 1;

        // Quantum.DamageSchool & DamageVisualType enum values.
        internal const int DamageSchoolPlague = 7;
        internal const int DamageSchoolPhysical = 9;
        internal const int DamageVisualSlashLight = 2;

        // Quantum.AttributeMask enum values.
        internal const int AttrDexterity = 8;

        // Quantum.EnchantableItemType flags (bitmask).
        internal const int EnchantableWeapon = 2;
        internal const int EnchantableBow = 4;
        internal const int EnchantableGloves = 64;
        internal const int EnchantableRing = 128;
        internal const int EnchantableShield = 256;

        // Shipped unconditional row template (Ilaria L1 stock table).
        internal const long IlariaLevel1StockTable = 924711130397017698L;
        // Shipped Tome of Healing wrapper used as LocalizedMessage template for ItemNameMsg cloning.
        internal const long LocalizedMsgTemplateItemGuid = 3937520191132810478L;
        // Shipped Heal rune fallback order anchor for InventoryHelper.s_hierarchicalItemTypeMap.
        internal const long ReleasedHealRuneGuid = 4384702748080131279L;
        // Shipped BalanceConfigData GUID for WeaponType 36 -> 19 fallback.
        internal const long BalanceConfigGuid = 2143217352858790467L;

        // Reference GUID for shipped bleed infusion modifier (DamageSchool.Bleed = 1, 10s).
        internal const long BleedInfusionModifierGuid = 2148402103238327403L;

        // Greatshield action timeline repair constants (verified against QDB + Quantum enums).
        internal const int ActionFrameRate = 60;
        internal const int CharacterBoneLeftHandWeaponSocket = 1003;
        internal const int CharacterBoneLeftHandShieldSocket = 1006;
        internal const long WeaponColliderImpactGuid = 382900681479956968L;
        internal const long WeaponColliderImpact2mGuid = 2839166351341991137L;
        internal const long SeismicCrushCascadeGuid = 4114976018804110809L;
        internal const long ShieldDefaultWeaponColliderDataGuid = 3633808733950953231L;

        // ---- Plague Whip (2232192930848503959) QDB & Runtime Subspace Constants --------------
        // Reserved DynamicExplicit GUID subspace ("T059" = 0x54303539, slot 10) matching excavation Exotics 0.1.1,
        // mathematically disjoint from QDB positive GUIDs, Necromancy (T015/T023), and Buckler (-4611593452416000087L).
        internal const ulong PlagueWhipSubspaceBase = 0x0000543035390000UL;
        internal const int PlagueWhipRuntimeSlot = 10;

        internal static long PlagueWhipRuntimeArmamentGuid =>
            unchecked((long)((PlagueWhipSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 3UL) | 0xC000000000000000UL));
        internal static long PlagueWhipRuntimeSelectionSeedId =>
            unchecked((long)((PlagueWhipSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 4UL) | 0x8000000000000000UL));
        internal static long PlagueWhipRuntimeActionSelectionGuid =>
            unchecked((long)((PlagueWhipSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 5UL) | 0xC000000000000000UL));
        internal static long PlagueWhipRuntimeColliderGuid =>
            unchecked((long)((PlagueWhipSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 6UL) | 0xC000000000000000UL));

        internal const long PlagueWhipItemGuid = 2232192930848503959L;
        internal const long PlagueWhipOriginalPrefabWeaponDataGuid = 1142470683248150510L;
        internal const string PlagueWhipPrefabHex = "c1aeb66e0db27cf41904f2f7d43647e5";
        internal const ulong PlagueWhipPrefabData1 = 0x7CF40DB2C1AEB66EUL;
        internal const ulong PlagueWhipPrefabData2 = 0xE54736D4F7F20419UL;
        internal const string PlagueWhipIconResourceName = "Arsenal.Icons.plague_whip.png";

        internal const string PlagueWhipNameZh = "瘟疫之鞭";
        internal const string PlagueWhipNameEn = "Plague Whip";
        internal const string PlagueWhipDescZh = "天生萦绕腐疫的长鞭（32 骨物理甩动），攻击中越接近鞭梢末端伤害越高（最高 1.55 倍），自带远距挥斩连段与疫毒横扫／瘟疫旋风／瘟疫重击特技。";
        internal const string PlagueWhipDescEn = "A blighted whip wreathed in innate plague with 32-bone weighted lash physics; deals up to 1.55x damage near the whip tip, featuring sweeping combos and Plague Sweep/Whirl/Strike specials.";

        internal const long WakizashisActionsGuid = 1915619474133158127L;
        internal const long BloodRustedSwordArmamentGuid = 2186038249459830461L;
        internal const long CoiledDawnArmamentGuid = 1839859190086992184L;
        internal const long CoiledDawnColliderDataGuid = 4043064614827093459L;
        internal const long WeaponColliderBladeIdGuid = 4388869135888560572L;
        internal const long PlagueSweepActionGuid = 4213524548969913111L;
        internal const long PlagueWhirlActionGuid = 2622455281510889382L;
        internal const long PlagueStrikeActionGuid = 573465965040642173L;

        internal const int MovesetKatana = 6;
        internal const int PlagueWhipMinDropLevel = 4;
        internal const double PlagueWhipBladeExtentX = 0.12;
        internal const double PlagueWhipBladeExtentY = 1.05;
        internal const double PlagueWhipBladeExtentZ = 0.10;
        internal const double PlagueWhipBladeOffsetY = 1.05;

        // Verified public 22928553 native RVAs & DamageFlags bits (shared via NativeDetourCoordinator).
        internal const int ResolveDamageRva = 0x5C0C170;
        internal const int TryGetProxyOfTypeRva = 0x5DCB8C0;
        internal const int DamageFlagContinuous = 1;
        internal const int DamageFlagRangedAction = 131072;
        internal const int DamageFlagBackstab = 524288;

        // Whip-tip sweet-spot scaling: close hits deal 0.90x, distal whip-tip hits scale up to 1.55x.
        internal const float PlagueWhipTipMinDist = 0.90f;
        internal const float PlagueWhipTipMaxDist = 2.30f;
        internal const float PlagueWhipTipMinMult = 0.90f;
        internal const float PlagueWhipTipMaxMult = 1.55f;

        // 1H plague runes missing WeaponClass.Whip(33) in QDB (plagueThrow already includes 33).
        internal static readonly long[] WhipExtraPlagueRuneGuids =
        {
            2505170993073346572L, // plagueWhirl
            1448350270845819527L, // plagueStrike
            2215298957383522801L, // plagueSwirl
            1107339288305693906L, // plagueDash
        };

        // Shipped riposte finisher configs missing WeaponClass.Whip(33).
        internal static readonly long[] RiposteFinisherConfigGuids =
        {
            1329251254093988863L, // humanoidRiposteFinisherConfig
            2304334566342820840L, // bruiserRiposteFinisherConfig
        };

        // All 35 shipped shield WeaponStaticData GUIDs (32/35 shipped with WeaponCollider=0 null).
        internal static readonly long[] AllShieldWeaponStaticGuids =
        {
            262179132767830823L, 296920656543453729L, 586080465818570705L, 697874673324599069L,
            716007893309524987L, 1003298344721033391L, 1137650830908815361L, 1157695849664966627L,
            1299812619040857079L, 1352881806123255822L, 1427154195462893271L, 1446218637550633515L,
            1632850062690958190L, 1900163309539848596L, 1965415874973144194L, 2115566134291842841L,
            2183389373489760458L, 2367177880487800923L, 2369208980780302270L, 2557665143025044970L,
            2567803373724069960L, 2680065657251126726L, 3000207142235992474L, 3226119047046775701L,
            3241637952516798338L, 3610404380577629883L, 3687313682536072122L, 3827524238523909262L,
            3928386462322281541L, 3932832076605574338L, 3948978609797778990L, 4111953650720264422L,
            4122807307564987065L, 4281688511665377706L, 4482622850218053218L,
        };

        internal static readonly ShieldActionTimelineSpec[] GreatshieldActionTimelines =
        {
            new("shield_pushBack", 1856462506922076574L, 1746919430626196658L,
                TotalFrames: 191, StartupFrames: 28, ActiveFrames: 78, RecoveryFrames: 85,
                ActiveStartFrame: 28, RecoveryStartFrame: 106,
                InterruptActionFrame: 108, InterruptAllFrame: 135, QueueingStartFrame: 28,
                new[]
                {
                    new WeaponColliderWindowSpec(29, 36, 0),
                    new WeaponColliderWindowSpec(91, 103, 1),
                }),
            new("shield_shieldRush", 2419142986628841105L, 467299066396993307L,
                TotalFrames: 190, StartupFrames: 44, ActiveFrames: 91, RecoveryFrames: 55,
                ActiveStartFrame: 44, RecoveryStartFrame: 135,
                InterruptActionFrame: 137, InterruptAllFrame: 152, QueueingStartFrame: 44,
                new[]
                {
                    new WeaponColliderWindowSpec(50, 114, 0),
                    new WeaponColliderWindowSpec(115, 130, 1),
                }),
            new("shield_specialMultiHit", 2700578419439406313L, 3665480330505221805L,
                TotalFrames: 141, StartupFrames: 44, ActiveFrames: 52, RecoveryFrames: 45,
                ActiveStartFrame: 44, RecoveryStartFrame: 96,
                InterruptActionFrame: 98, InterruptAllFrame: 115, QueueingStartFrame: 44,
                new[]
                {
                    new WeaponColliderWindowSpec(44, 55, 0),
                    new WeaponColliderWindowSpec(86, 95, 1),
                }),
            new("shield_specialMultiHitThreeHit", 275304906962451527L, 3859251441562651059L,
                TotalFrames: 208, StartupFrames: 44, ActiveFrames: 115, RecoveryFrames: 49,
                ActiveStartFrame: 44, RecoveryStartFrame: 159,
                InterruptActionFrame: 161, InterruptAllFrame: 178, QueueingStartFrame: 44,
                new[]
                {
                    new WeaponColliderWindowSpec(44, 55, 0),
                    new WeaponColliderWindowSpec(85, 94, 1),
                    new WeaponColliderWindowSpec(136, 157, 2),
                }),
        };

        // ---- Module A1: 11 Shield-exclusive combat runes ---------------------------------------
        internal static readonly ShieldRuneSpec[] ShieldRunes =
        {
            // Great Shields (ShieldType = 34)
            new("shield_pushBack", 4573976572552600279L, 1856462506922076574L, ShieldTypeGreat,
                "大盾震退", "Greatshield Pushback",
                "以大盾猛力前推震退前方敌人（适配大盾）。",
                "Forcefully shove enemies back with a greatshield (Great Shields)."),
            new("shield_shieldRush", 2038304841394432203L, 2419142986628841105L, ShieldTypeGreat,
                "重盾冲锋", "Greatshield Rush",
                "举起大盾向前疾冲撞飞沿途目标（适配大盾）。",
                "Charge forward behind your greatshield to bowl through foes (Great Shields)."),
            new("shield_specialMultiHit", 324987915660506834L, 2700578419439406313L, ShieldTypeGreat,
                "大盾连砸", "Greatshield Barrage",
                "以大盾连续重击压制敌人（适配大盾）。",
                "Deliver consecutive heavy bashes with a greatshield (Great Shields)."),
            new("shield_specialMultiHitThreeHit", 2250504576868932831L, 275304906962451527L, ShieldTypeGreat,
                "大盾三连击", "Greatshield Triple Bash",
                "连续挥出三段大盾猛击粉碎敌阵（适配大盾）。",
                "Unleash a three-hit greatshield bash combo (Great Shields)."),

            // Medium Shields (ShieldType = 33)
            new("shield_charge", 181307658755416007L, 1104661929174562390L, ShieldTypeMedium,
                "中盾突进", "Shield Charge",
                "持盾突进撞击目标并打断其架势（适配中盾）。",
                "Surge forward into a target with your shield (Medium Shields)."),
            new("shield_shieldThrow", 1932758997301941310L, 1926435650713038136L, ShieldTypeMedium,
                "盾击挥抛", "Shield Hurl",
                "以中盾挥出猛烈的短距盾抛冲击（适配中盾）。",
                "Whip your medium shield outward in a forceful close-range strike (Medium Shields)."),
            new("shield_specialDash", 3584137397152135416L, 492988636708932084L, ShieldTypeMedium,
                "盾影疾冲", "Shield Dash",
                "借盾势高速前掠突袭敌人（适配中盾）。",
                "Dash rapidly behind your shield to strike enemies (Medium Shields)."),
            new("shield_specialDodge", 1436646249263465568L, 2437118604898205902L, ShieldTypeMedium,
                "盾步闪击", "Shield Evade",
                "灵巧错步闪避并以盾面反击（适配中盾）。",
                "Evade nimbly and counter with a shield strike (Medium Shields)."),
            new("shield_specialSlam", 868539563352394587L, 3773702639468295871L, ShieldTypeMedium,
                "中盾重砸", "Shield Slam",
                "高举中盾重重砸向地面震慑敌人（适配中盾）。",
                "Slam your medium shield downward with crushing force (Medium Shields)."),

            // Light Shields (ShieldType = 31)
            new("shield_shieldSmash", 756428970821212210L, 2391823368467527496L, ShieldTypeLight,
                "轻盾猛击", "Buckler Smash",
                "以轻盾快速猛击破开敌人防御（适配轻盾）。",
                "Strike swiftly with a light shield to crack enemy guard (Light Shields)."),
            new("shield_throw", 3434208283508554389L, 1509863855119400446L, ShieldTypeLight,
                "轻盾投掷", "Buckler Throw",
                "将轻盾奋力掷出重创目标（适配轻盾）。",
                "Hurl your light shield at enemies (Light Shields)."),
        };

        // ---- Module A2: 9 Plug-and-play unreleased runes -------------------------------------
        internal static readonly PlugAndPlayRuneSpec[] PlugAndPlayRunes =
        {
            new("rune_tremorSlam", 704992378633742206L, 3642079973084434L,
                null, 0, null, null, null, null),
            new("rune_arrow", 3688284295715866992L, 2220987705956115817L,
                new[] { WeaponClassBow, WeaponClassGreatbow }, 0, null, null, null, null),
            new("rune_frostBlade", 3288933328197328961L, 1102237979709974304L,
                null, 50, null, null, null, null),
            new("rune_bolt", 1243783799089942685L, 1964564622580761052L,
                null, 0, null, null, null, null),
            new("rune_curse", 1569928367770892462L, 2463194052022102660L,
                null, 25, null, null, null, null),
            new("rune_doubleSlash", 2521376681474687373L, 2105226859076317425L,
                null, 0, "双重斩击", "Double Slash",
                "挥动双手武器连续发动两段强力斩击。",
                "Unleash two heavy consecutive slashes with a two-handed weapon."),
            new("rune_specialWave", 3876313629377318510L, 1569163669659859075L,
                null, 0, "裂波横扫", "Shockwave Sweep",
                "以双手武器大幅横扫冲击前方敌人。",
                "Sweep a two-handed weapon in a wide arc to stagger foes."),
            new("rune_critBackstab", 959019902052665792L, 2753587733003227854L,
                null, 0, "致命震击", "Crushing Impact",
                "以双手武器发动重击并引发震荡冲击波。",
                "Strike fiercely to trigger a seismic shockwave around the impact."),
            new("rune_specialStompGround", 4341968543321769936L, 1882362422473101894L,
                null, 0, "踏地震击", "Ground Stomp",
                "重踏地面释放范围震荡波击溃周围敌人。",
                "Stomp the ground to unleash an area-of-effect seismic tremor."),
        };

        // ---- Module B + Plague Whip: Unreleased equipment, armor, bombs, clear gems, bleed spikes ----
        internal static readonly ArsenalItemSpec[] EquipmentAndConsumables =
        {
            // 4 Elemental Quivers (Fillmore)
            new("quiver_blasting", 2437682793588033226L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("quiver_blighted", 369631524162198736L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("quiver_freezing", 697114695990615700L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("quiver_shocking", 164368509537994659L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),

            // 7 High-Tier Shields (Fillmore)
            new("shield_wrathsVoice", 697874673324599069L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore, 1, ShieldTypeGreat),
            new("shield_glacialGreatshield", 4122807307564987065L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore, 1, ShieldTypeGreat),
            new("shield_gloriedBarricade", 4281688511665377706L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore, 1, ShieldTypeMedium),
            new("shield_familyCrest", 1446218637550633515L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore, 1, ShieldTypeMedium),
            new("shield_serenity", 1900163309539848596L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore, 1, ShieldTypeGreat),
            new("shield_keepersGrasp", 1157695849664966627L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore, 1, ShieldTypeGreat),
            new("shield_maidensVoyage", 3948978609797778990L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore, 1, ShieldTypeMedium),

            // 4 Gauntlets + 1 Greataxe + 6 Bows + 3 Offhand Lights (Fillmore)
            new("gauntlet_gutterpig", 4396360711727456254L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("gauntlet_swampNail", 609177146449469969L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("gauntlet_emeraldTalons", 3228342987845246761L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("gauntlet_sunsScorn", 1494748677527998372L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("greataxe_cerimsSkyrend", 1821191525510132216L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("bow_answeredPrayer", 3153112072731643007L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("bow_balakTalon", 1023879036496948721L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("bow_fungusStrungBow", 3608165049900514443L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("bow_sirensCall", 3301862767214754735L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("bow_twinedRecurveBow", 2382908920760145906L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("bow_twinklingShortBow", 2676242541433478477L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("light_lantern", 753669731274473924L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("light_morbidWayfinder", 4135857459390749252L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),
            new("light_bloomedBell", 2175551566169429050L, ArsenalModule.WeaponsAndQuivers, VendorBucket.Fillmore),

            // Plague Whip (Fillmore, ported from Exotics T-138)
            new("exotic_plagueWhip", PlagueWhipItemGuid, ArsenalModule.PlagueWhip, VendorBucket.Fillmore),

            // 6 Complete 4-Piece Armor Sets (24) + 2 Loose Pieces (Mira & Meri)
            new("armor_keepersEmbrace", 1188333516646540555L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_keepersEyes", 2328284845543207063L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_keepersTalons", 1617802918115663098L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_keepersStride", 1120808246304454698L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_seraphsRobes", 1975493717011438950L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_seraphsCowl", 2866542183402110397L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_seraphsReach", 4372902881735293814L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_seraphsFeet", 3476775418655080372L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_inquisitorsRobes", 3761829795901306241L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_inquisitorsCowl", 3538142671262090462L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_inquisitorsGrip", 1323772341564248633L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_inquisitorsStance", 2178347366092052770L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_umbralCloak", 2692254679483353768L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_umbralHollow", 4255718530971351077L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_umbralClutch", 1955887721578582981L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_umbralPoise", 2521736987371521467L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_talonShriek", 2749111124382990875L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_talonStare", 1889382569985350128L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_talonGrip", 1785694822378152470L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_talonLeap", 2344580484521625775L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_cerimCloak", 2720326138904017288L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_cerimHood", 1742035060389337145L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_cerimGloves", 423985963383640665L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_cerimLeggings", 1994948675196351336L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_speakersEyes", 3341685082578175076L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),
            new("armor_conjurersHeadWrap", 4125713562494560423L, ArsenalModule.Armor, VendorBucket.MiraAndMeri),

            // 2 Bombs (Markos, stack 5)
            new("bomb_blood", 2421659593751171366L, ArsenalModule.Bombs, VendorBucket.Markos, 5),
            new("bomb_poison", 1325244859787944549L, ArsenalModule.Bombs, VendorBucket.Markos, 5),

            // 7 Lv41 Clear Gems with real enchantments (Eleanor)
            new("gem_clearRuby", 4477757756196945340L, ArsenalModule.ClearGems, VendorBucket.Eleanor),
            new("gem_clearAmethyst", 2248649211323206320L, ArsenalModule.ClearGems, VendorBucket.Eleanor),
            new("gem_clearSapphire", 126400104735597409L, ArsenalModule.ClearGems, VendorBucket.Eleanor),
            new("gem_clearQuartz", 4582487874410437966L, ArsenalModule.ClearGems, VendorBucket.Eleanor),
            new("gem_clearJade", 2959059658305848422L, ArsenalModule.ClearGems, VendorBucket.Eleanor),
            new("gem_clearDiamond", 384318304913998139L, ArsenalModule.ClearGems, VendorBucket.Eleanor),
            new("gem_largeSkull", 1376567887329157542L, ArsenalModule.ClearGems, VendorBucket.Eleanor),

            // Bleed System Gems/Spikes with real bleed enchantments (Eleanor)
            new("bleed_smallSpike", 4080977350168865337L, ArsenalModule.BleedSystem, VendorBucket.Eleanor, 3),
            new("bleed_mediumSpike", 3416366013415042330L, ArsenalModule.BleedSystem, VendorBucket.Eleanor, 3),
        };

        // ---- Bleed System Enchantments unlocked into Eleanor's enchantment roll pool ---------
        internal static readonly BleedEnchantmentSpec[] BleedEnchantments =
        {
            new("bleedDamageOverride", 4154808074297318252L, EnchantableWeapon | EnchantableBow, 1),
            new("dealBleedDamageWhileBlocking", 742416911401832078L, EnchantableShield, 1),
            new("lifestealIncreasedAgainstBleeding", 1375090701219126801L, EnchantableGloves | EnchantableWeapon | EnchantableRing, 1),
        };

        // ---- 4 Sacrament Vendors (L1/L4/L5/L6 stock tables; L2/L3 inherit L1 via AdditionalTables) ----
        internal static readonly VendorSpec[] Vendors =
        {
            new(VendorBucket.Eleanor, "eleanor",
                new[] { (1, 2158456436930729744L), (4, 1333443564544948874L), (5, 114373307671387212L), (6, 3395828812775541147L) },
                new[] { (1, 1844235280710717142L), (2, 2798529980391566206L), (3, 2088651621857980134L), (4, 529959757935818788L), (5, 3300441053311872935L), (6, 2603510368564507464L) }),
            new(VendorBucket.Fillmore, "fillmore",
                new[] { (1, 2418284848483080240L), (4, 2314496376026865766L), (5, 95547329690038630L), (6, 1358472453313388265L) },
                new[] { (1, 113447170936162732L), (2, 3557488696656098190L), (3, 352965262676778698L), (4, 649520977185005448L), (5, 3661398497315161345L), (6, 133279115703983241L) }),
            new(VendorBucket.MiraAndMeri, "miraAndMeri",
                new[] { (1, 146417259757245415L), (4, 1058393572879376532L), (5, 3234531522379520587L), (6, 218541156741075969L) },
                new[] { (1, 1265679414906168918L), (2, 2493004716341501944L), (3, 1528477479022345234L), (4, 4032094941915055109L), (5, 4385669452165792817L), (6, 4258466389468780681L) }),
            new(VendorBucket.Markos, "markos",
                new[] { (1, 4201541279165130965L), (4, 9573545475503747L), (5, 866736008363476349L), (6, 2085483207321723590L) },
                new[] { (1, 853427148102060143L), (2, 229660141851018141L), (3, 47151323018238516L), (4, 4280089290189561015L), (5, 3501835194268685684L), (6, 3715540555136097543L) }),
        };
    }
}
