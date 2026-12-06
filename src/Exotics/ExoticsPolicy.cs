using System;
using System.Collections.Generic;
using System.Linq;

namespace NRFWExotics
{
    internal enum ExoticsModule
    {
        ExoticWeapons,
        OffhandPipes,
        SnapTrap,
        PrototypeSpells,
    }

    internal enum ExoticVendorBucket
    {
        Fillmore,
        Markos,
        Eleanor,
    }

    internal sealed record ExoticsConfig(
        bool EnableExoticWeapons = true,
        bool EnableOffhandPipes = true,
        bool EnableSnapTrap = true,
        bool EnablePrototypeSpells = true,
        bool EnableVendorStocking = true,
        bool UseCustomPipePrefabs = true,
        bool UseEnglishText = false,
        bool EnablePlagueWhipSoftPhysics = true,
        bool EnablePlagueWhipInnatePlagueVfx = true,
        bool EnablePlagueWhipTipBonus = true,
        bool EnablePlagueWhipTelemetry = true,
        bool EnableJawGutterRestoration = true,
        bool EnableJawGutterHookshot = true,
        bool EnableJawGutterTentacle = true,
        bool EnableJawGutterReflect = true);

    internal sealed record ExoticHookSpec(string Type, string Method, string Return, string[] Args, bool IsDeferred);

    internal sealed record PipePrefabSpec(string Key, string PrefabName, string GuidHex, ulong Data1, ulong Data2);

    internal sealed record CustomPipeSpec(
        string Key,
        int Slot,
        int BaseAttributes,
        int DropLevel,
        int BaseItemValue,
        long[] SpecialActionGuids,
        long ParryActionGuid,
        string PrefabKey,
        string PrefabGuidHex,
        ulong PrefabGuidData1,
        ulong PrefabGuidData2,
        string NameZh,
        string NameEn,
        string DescZh,
        string DescEn)
    {
        private ulong GuidBase => ExoticsPolicy.GuidSubspaceBase + (ulong)Slot * 0x10UL;
        internal long ItemGuid => unchecked((long)((GuidBase + 1UL) | 0xC000000000000000UL));
        internal long ItemDataGuid => unchecked((long)((GuidBase + 2UL) | 0x8000000000000000UL));
        internal long ArmamentGuid => unchecked((long)((GuidBase + 3UL) | 0xC000000000000000UL));
        internal long SelectionSeedId => unchecked((long)((GuidBase + 4UL) | 0x8000000000000000UL));
        internal long CustomActionSelectionGuid => unchecked((long)((GuidBase + 5UL) | 0xC000000000000000UL));
    }

    internal sealed record PrototypeSpellSpec(
        string Key,
        long RuneItemGuid,
        long ActionGuid,
        bool IsChargedNovaStyle,
        int TargetActionType,
        int TargetActionArchetype,
        int TargetChargeTimeSeconds,
        int TargetChargeLevels,
        int TargetFocusCost,
        string NameZh,
        string NameEn,
        string DescZh,
        string DescEn);

    internal sealed record ShopItemSpec(
        string Key,
        long ItemGuid,
        ExoticsModule Module,
        ExoticVendorBucket Vendor,
        int StackCount = 1,
        bool IsCustomGuid = false);

    internal sealed record TextOverrideSpec(
        long ItemGuid,
        string Key,
        ExoticsModule Module,
        bool AlwaysOverride,
        string NameZh,
        string NameEn,
        string DescZh,
        string DescEn);

    internal sealed record VendorSpec(
        ExoticVendorBucket Bucket,
        string Key,
        (string Label, long TableGuid)[] StockTables,
        (string Label, long ActivityGuid)[] RestockActivities);

    // Pure managed policy & catalog for T-059 (NRFWExotics); zero Unity/IL2CPP dependencies
    // so offline unit tests and PE metadata audits compile this file directly.
    internal static class ExoticsPolicy
    {
        internal const string PluginName = "NRFW Exotics";
        internal const string Version = "0.1.2-t073.4";
        internal const string ExpectedBuildId = "22928553";
        internal const long ExpectedGameAssemblyBytes = 217805824L;
        internal const long ExpectedMetadataBytes = 31206504L;
        internal const long ExpectedQdbBytes = 553621468L;

        // Reserved DynamicExplicit GUID subspace for T-059 ("T059" = 0x54303539),
        // mathematically disjoint from QDB positive GUIDs, Necromancy (T015/T023), and T-049 (T049).
        internal const ulong GuidSubspaceBase = 0x0000543035390000UL;
        internal const int PlagueWhipRuntimeSlot = 10;

        internal static long PlagueWhipRuntimeArmamentGuid =>
            unchecked((long)((GuidSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 3UL) | 0xC000000000000000UL));
        internal static long PlagueWhipRuntimeSelectionSeedId =>
            unchecked((long)((GuidSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 4UL) | 0x8000000000000000UL));
        internal static long PlagueWhipRuntimeActionSelectionGuid =>
            unchecked((long)((GuidSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 5UL) | 0xC000000000000000UL));
        internal static long PlagueWhipRuntimeColliderGuid =>
            unchecked((long)((GuidSubspaceBase + (ulong)PlagueWhipRuntimeSlot * 0x10UL + 6UL) | 0xC000000000000000UL));

        internal const double MenuHookDelaySeconds = 0.0;
        internal const int ShelfSettleFrames = 90;

        internal static bool ShouldCopyDonorList(int targetCount, int donorCount) =>
            targetCount <= 0 && donorCount > 0;

        // ---- Verified IL2CPP enum values (public 22928553) ------------------------------------
        internal const int HandTypeOneHandedMelee = 1;
        internal const int HandTypeOffHandWeapon = 4;

        internal const int WeaponClassStraightSword = 1;
        internal const int WeaponClassOrb = 31;
        internal const int WeaponClassWhip = 33;
        internal const int WeaponClassPipe = 36;

        internal const int WeaponTypeCurvedSword = 19;
        internal const int WeaponTypeOrb = 32;
        internal const int WeaponTypeWhip = 36;
        internal const int WeaponTypeTome = 38;
        internal const int WeaponTypePipe = 39;

        internal const int DamageSchoolCold = 5;
        internal const int DamageSchoolPlague = 7;
        internal const int DamageSchoolPhysical = 9;

        internal const int DamageVisualSlashLight = 2;

        internal const int AttrStrength = 4;
        internal const int AttrDexterity = 8;
        internal const int AttrFaith = 16;
        internal const int AttrIntelligence = 32;
        internal const int AttrStrengthFaith = AttrStrength | AttrFaith;

        internal const int ActionTypeRanged = 4;
        internal const int ActionTypeRangedSpecial = 12;

        internal const int ActionArchetypeNone = 0;
        internal const int ActionArchetypeAoE = 1;
        internal const int ActionArchetypeCombo = 3;
        internal const int ActionArchetypeBasic = 13;

        internal const int ArmamentActionSpecials = 0;
        internal const int ArmamentActionNormalCombos = 1;
        internal const int ArmamentActionParries = 7;

        internal const int ResourceTypeEnergy = 0;
        internal const int ResourceTypeStamina = 1;
        internal const int ResourceTypeFocus = 3;

        internal const int MovesetOrb = 8;
        internal const int MovesetCurvedSword = 5;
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

        // ---- Infrastructure QDB GUIDs (public 22928553) ---------------------------------------
        internal const long BalanceConfigGuid = 2143217352858790467L;
        internal const long IlariaLevel1StockTable = 924711130397017698L;
        internal const long ReleasedHealRuneGuid = 4384702748080131279L;

        // ---- Module A: 3 Shipped Exotic Offhand/Weapon GUIDs (0 StrippedAssetGuidsSet hits) ---
        internal const long JawGutterItemGuid = 991199166842806880L;
        internal const long JawGutterActionsGuid = 1428593222822555516L;
        internal const long JawGutterArmamentGuid = 2040932802520699598L;
        internal const long JawGutterSkill1Guid = 1066877901297556599L;
        internal const long JawGutterSkill2Guid = 832943044956910865L;

        internal const long FrigidSkullItemGuid = 1861471745139984486L;
        internal const long FrigidSkullActionsGuid = 2085217218798014881L;
        internal const long FrigidSkullArmamentGuid = 2607699250459360836L;
        internal const long FrostOrbSkillAirSpearGuid = 857502569468727509L;

        internal const long PlagueWhipItemGuid = 2232192930848503959L;
        internal const long PlagueWhipOriginalPrefabWeaponDataGuid = 1142470683248150510L;
        // Assets/armaments/root/oneHanded/whips/whipA/whipAView.prefab (real HeroWeaponView + 32-bone rigged whipA_MDL; heroPlagueWhipView has mesh=NONE)
        internal const string PlagueWhipPrefabHex = "c1aeb66e0db27cf41904f2f7d43647e5";
        internal const ulong PlagueWhipPrefabData1 = 0x7CF40DB2C1AEB66EUL;
        internal const ulong PlagueWhipPrefabData2 = 0xE54736D4F7F20419UL;
        internal const string PlagueWhipIconResourceName = "NRFWExotics.Icons.plague_whip.png";

        // Verified shipped donors for Module A
        internal const long CurvedSwordsActionsGuid = 182269162239210215L;
        internal const long WakizashisActionsGuid = 1915619474133158127L;
        internal const long BloodRustedSwordItemGuid = 231897934933291761L;
        internal const long BloodRustedSwordArmamentGuid = 2186038249459830461L;
        internal const long CoiledDawnArmamentGuid = 1839859190086992184L;
        internal const long CoiledDawnColliderDataGuid = 4043064614827093459L;
        internal const long WeaponColliderBladeIdGuid = 4388869135888560572L;
        internal const long PlagueSweepActionGuid = 4213524548969913111L;
        internal const long PlagueWhirlActionGuid = 2622455281510889382L;
        internal const long PlagueStrikeActionGuid = 573465965040642173L;
        internal const long PlagueThrowActionGuid = 4447621910083601852L;
        internal const long PlagueRetchActionGuid = 2100057459034896516L;
        internal const long IceDartRuneGuid = 2355168337068596188L;
        internal const long IceDartActionGuid = 87656094926508299L;
        internal const long IceboltRuneGuid = 3649368061764522275L;
        internal const long SmallShieldParryActionGuid = 2429117898545971080L;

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

        // ---- Module B: Shipped Pipe template, smoke action, utility actions & all 8 3D Prefabs -
        internal const long TomeOfHealingItemGuid = 3937520191132810478L;
        internal const long TomeOfHealingActionsGuid = 2820927534275240956L;
        internal const long TomeOfHealingArmamentGuid = 1468002652873386458L;
        internal const long PipesArmamentFilterGuid = 3236412813044631704L;
        internal const long PipeSmokeActionGuid = 3010914373111879939L;

        internal const long ChannelActionGuid = 3168498475003987234L;
        internal const long FocusHaloActionGuid = 3052640379486887359L;
        internal const long HealAuraActionGuid = 3234143192806859133L;
        internal const long HeatEnchantmentActionGuid = 3653424315929794162L;
        internal const long DamageSurgeActionGuid = 4145794659665532877L;
        internal const long BlinkActionGuid = 3269649565334730822L;

        // All 8 shipped Pipe 3D view prefabs verified from public/22928553 Addressables catalog.bin
        internal static readonly PipePrefabSpec[] AllPipePrefabs =
        {
            new("calabashPipe", "calabashPipeView.prefab", "59ed8ad5d4690bf46a20a24beab11348", 0x0BF4D46959ED8AD5UL, 0x4813B1EA4BA2206AUL),
            new("churchwardenPipe", "churchwardenPipeView.prefab", "a569b502ea79b484caae21f4ec0d9ad0", 0xB484EA79A569B502UL, 0xD09A0DECF421AECAUL),
            new("galewortPipe", "galewortPipeView.prefab", "df78e175f6ed7574899b5194552c411a", 0x7574F6EDDF78E175UL, 0x1A412C5594519B89UL),
            new("goldenEmber", "goldenEmberView.prefab", "deaffd7636588044b8ab70c1be74dceb", 0x80443658DEAFFD76UL, 0xEBDC74BEC170ABB8UL),
            new("haneenRone", "haneenRoneView.prefab", "fe1b706fc32f27f458bd7b815ae4a52b", 0x27F4C32FFE1B706FUL, 0x2BA5E45A817BBD58UL),
            new("rangersPipe", "rangersPipeView.prefab", "9493b19ebad1c03438be493bd7b7edf6", 0xC034BAD19493B19EUL, 0xF6EDB7D73B49BE38UL),
            new("slopedViridPipe", "slopedViridPipeView.prefab", "3c836aadf37766b4daba424c060b0e15", 0x66B4F3773C836AADUL, 0x150E0B064C42BADAUL),
            new("stolenWisdom", "stolenWisdomView.prefab", "fbf6f78bafaccb741bda7493a592f8d5", 0xCB74AFACFBF6F78BUL, 0xD5F892A59374DA1BUL),
        };

        // All 8 offhand Pipes built via dynamic WeaponStaticData cloning (uninstall note required!)
        internal static readonly CustomPipeSpec[] CustomPipes =
        {
            new CustomPipeSpec(
                Key: "pipe_stolen_wisdom",
                Slot: 0,
                BaseAttributes: AttrIntelligence,
                DropLevel: 1,
                BaseItemValue: 120,
                SpecialActionGuids: new[] { ChannelActionGuid, FocusHaloActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "stolenWisdom",
                PrefabGuidHex: "fbf6f78bafaccb741bda7493a592f8d5",
                PrefabGuidData1: 0xCB74AFACFBF6F78BUL,
                PrefabGuidData2: 0xD5F892A59374DA1BUL,
                NameZh: "窃智烟斗",
                NameEn: "Stolen Wisdom Pipe",
                DescZh: "雕纹细密的秘术副手烟斗，内置专注引导、专注光环与烟雾重击，适合法系专注循环。",
                DescEn: "An arcane offhand pipe bound with Channel, Focus Halo, and Smoke Smash for rapid Focus recovery."),

            new CustomPipeSpec(
                Key: "pipe_calabash_vitality",
                Slot: 1,
                BaseAttributes: AttrFaith,
                DropLevel: 1,
                BaseItemValue: 125,
                SpecialActionGuids: new[] { HealAuraActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "calabashPipe",
                PrefabGuidHex: "59ed8ad5d4690bf46a20a24beab11348",
                PrefabGuidData1: 0x0BF4D46959ED8AD5UL,
                PrefabGuidData2: 0x4813B1EA4BA2206AUL,
                NameZh: "青藤葫芦烟斗",
                NameEn: "Calabash Vitality Pipe",
                DescZh: "以草药葫芦制成的副手烟斗，可呼出持续治疗灵光，危急时亦能招架反击。",
                DescEn: "A herbalist's calabash offhand pipe channeling Healing Aura and Smoke Smash."),

            new CustomPipeSpec(
                Key: "pipe_golden_ember",
                Slot: 2,
                BaseAttributes: AttrStrengthFaith,
                DropLevel: 11,
                BaseItemValue: 155,
                SpecialActionGuids: new[] { HeatEnchantmentActionGuid, DamageSurgeActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "goldenEmber",
                PrefabGuidHex: "deaffd7636588044b8ab70c1be74dceb",
                PrefabGuidData1: 0x80443658DEAFFD76UL,
                PrefabGuidData2: 0xEBDC74BEC170ABB8UL,
                NameZh: "金烬长烟斗",
                NameEn: "Golden Ember Pipe",
                DescZh: "斗钵常燃金红余烬的副手长烟斗，可为主手武器附火并触发伤害激涌。",
                DescEn: "A smoldering gilded offhand pipe granting Heat Enchantment, Damage Surge, and Smoke Smash."),

            new CustomPipeSpec(
                Key: "pipe_rangers_gale",
                Slot: 3,
                BaseAttributes: AttrDexterity,
                DropLevel: 11,
                BaseItemValue: 150,
                SpecialActionGuids: new[] { BlinkActionGuid, DamageSurgeActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "rangersPipe",
                PrefabGuidHex: "9493b19ebad1c03438be493bd7b7edf6",
                PrefabGuidData1: 0xC034BAD19493B19EUL,
                PrefabGuidData2: 0xF6EDB7D73B49BE38UL,
                NameZh: "游侠迅风烟斗",
                NameEn: "Ranger's Gale Pipe",
                DescZh: "轻巧便携的荒野斥候副手烟斗，内置闪现突进与伤害激涌，兼具高机动与爆发。",
                DescEn: "A nimble scout's offhand pipe infused with Blink phase-step, Damage Surge, and Smoke Smash."),

            new CustomPipeSpec(
                Key: "pipe_churchwarden",
                Slot: 4,
                BaseAttributes: AttrIntelligence,
                DropLevel: 21,
                BaseItemValue: 185,
                SpecialActionGuids: new[] { ChannelActionGuid, FocusHaloActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "churchwardenPipe",
                PrefabGuidHex: "a569b502ea79b484caae21f4ec0d9ad0",
                PrefabGuidData1: 0xB484EA79A569B502UL,
                PrefabGuidData2: 0xD09A0DECF421AECAUL,
                NameZh: "长柄教堂烟斗",
                NameEn: "Churchwarden Pipe",
                DescZh: "圣城修院款式的细长曲柄副手烟斗，适合深渊与高等级秘术循环，附带专注引导与光环。",
                DescEn: "An elongated cloister offhand pipe channeling Focus recovery and Smoke Smash for high-tier casters."),

            new CustomPipeSpec(
                Key: "pipe_galewort",
                Slot: 5,
                BaseAttributes: AttrDexterity,
                DropLevel: 21,
                BaseItemValue: 190,
                SpecialActionGuids: new[] { BlinkActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "galewortPipe",
                PrefabGuidHex: "df78e175f6ed7574899b5194552c411a",
                PrefabGuidData1: 0x7574F6EDDF78E175UL,
                PrefabGuidData2: 0x1A412C5594519B89UL,
                NameZh: "风草长烟斗",
                NameEn: "Galewort Pipe",
                DescZh: "填入风草香叶的高阶游侠副手烟斗，以闪现身法配合烟雾近身招架。",
                DescEn: "An aromatic galewort offhand pipe pairing nimble Blink repositioning with Smoke Smash parries."),

            new CustomPipeSpec(
                Key: "pipe_haneen_rone",
                Slot: 6,
                BaseAttributes: AttrFaith,
                DropLevel: 31,
                BaseItemValue: 215,
                SpecialActionGuids: new[] { HealAuraActionGuid, FocusHaloActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "haneenRone",
                PrefabGuidHex: "fe1b706fc32f27f458bd7b815ae4a52b",
                PrefabGuidData1: 0x27F4C32FFE1B706FUL,
                PrefabGuidData2: 0x2BA5E45A817BBD58UL,
                NameZh: "哈宁符文烟斗",
                NameEn: "Haneen Rone Pipe",
                DescZh: "刻有古礼印记的高阶祈祷烟斗，兼顾团队治疗灵光与专注恢复。",
                DescEn: "An ancient ritual offhand pipe uniting Healing Aura, Focus Halo, and Smoke Smash."),

            new CustomPipeSpec(
                Key: "pipe_sloped_virid",
                Slot: 7,
                BaseAttributes: AttrStrengthFaith,
                DropLevel: 31,
                BaseItemValue: 225,
                SpecialActionGuids: new[] { HeatEnchantmentActionGuid, DamageSurgeActionGuid, PipeSmokeActionGuid },
                ParryActionGuid: SmallShieldParryActionGuid,
                PrefabKey: "slopedViridPipe",
                PrefabGuidHex: "3c836aadf37766b4daba424c060b0e15",
                PrefabGuidData1: 0x66B4F3773C836AADUL,
                PrefabGuidData2: 0x150E0B064C42BADAUL,
                NameZh: "斜颈翠玉烟斗",
                NameEn: "Sloped Virid Pipe",
                DescZh: "翠岩雕琢的斜口高阶战斗烟斗，可催动炽焰附魔、伤害激涌并兼顾贴身招架。",
                DescEn: "A jade-carved slanted battle pipe igniting Heat Enchantment, Damage Surge, and Smoke Smash."),
        };

        // ---- Module C: Snap Trap & 3 Prototype Spells -----------------------------------------
        internal const long SnapTrapItemGuid = 3807259670742831701L;
        internal const long SnapTrapBlueprintGuid = 3692785576509798466L;
        internal const long TrapSnapActionGuid = 1806992754389191559L;
        internal const long PlaceTrapDonorActionGuid = 2861585506962347035L;
        internal const long PlaceTrapQanimGuid = 4067412950103451461L;

        internal static readonly PrototypeSpellSpec[] PrototypeSpells =
        {
            new PrototypeSpellSpec(
                Key: "proto_delayedDamageArea",
                RuneItemGuid: 2732087268654029007L,
                ActionGuid: 291517825053101284L,
                IsChargedNovaStyle: true,
                TargetActionType: ActionTypeRangedSpecial,
                TargetActionArchetype: ActionArchetypeAoE,
                TargetChargeTimeSeconds: 2,
                TargetChargeLevels: 4,
                TargetFocusCost: 75,
                NameZh: "烈焰延迟爆裂",
                NameEn: "Delayed Flame Eruption",
                DescZh: "蓄力在目标区域布下延迟引爆的炽焰法阵，蓄力越久范围与伤害越高（适配长杖／魔杖）。",
                DescEn: "Charge to conjure a delayed flame detonation zone; charging expands radius and damage (Staff / Wand)."),

            new PrototypeSpellSpec(
                Key: "proto_waveBasedSpell",
                RuneItemGuid: 4436657265679010306L,
                ActionGuid: 1883260156094150432L,
                IsChargedNovaStyle: true,
                TargetActionType: ActionTypeRangedSpecial,
                TargetActionArchetype: ActionArchetypeAoE,
                TargetChargeTimeSeconds: 2,
                TargetChargeLevels: 4,
                TargetFocusCost: 75,
                NameZh: "烈焰震荡波",
                NameEn: "Flame Shockwave",
                DescZh: "蓄力释放向外扩散的烈焰震荡波，击倒并灼伤范围内敌人（适配长杖／魔杖）。",
                DescEn: "Charge to unleash an expanding wave of fire that knocks down and burns nearby foes (Staff / Wand)."),

            new PrototypeSpellSpec(
                Key: "proto_shortRangeProjectileSpell",
                RuneItemGuid: 4509037407149065910L,
                ActionGuid: 2990277567306550591L,
                IsChargedNovaStyle: false,
                TargetActionType: ActionTypeRanged,
                TargetActionArchetype: ActionArchetypeBasic,
                TargetChargeTimeSeconds: 0,
                TargetChargeLevels: 0,
                TargetFocusCost: 35,
                NameZh: "短程炽焰弹",
                NameEn: "Short-Range Flame Bolt",
                DescZh: "迅速射出高爆发短程炽焰火镖，命中时灼烧并击退近距敌人（适配长杖／魔杖）。",
                DescEn: "Rapidly fire a high-impact close-range flame bolt that scorches nearby enemies (Staff / Wand)."),
        };

        // ---- BalanceConfigData WeaponType fallback mappings -----------------------------------
        internal static readonly (int TargetWeaponType, int FallbackWeaponType)[] BalanceTypeFallbacks =
        {
            (WeaponTypeOrb, WeaponTypeTome),
            (WeaponTypeWhip, WeaponTypeCurvedSword),
            (WeaponTypePipe, WeaponTypeTome),
        };

        // ---- Localized text overrides for unnamed prototype spells & fallback exotic items ----
        internal static readonly TextOverrideSpec[] TextOverrides =
        {
            new(JawGutterItemGuid, "jawGutter", ExoticsModule.ExoticWeapons, false,
                "下颌钩", "Jaw Gutter",
                "死潮首领的畸变链钩副手，支持飞钩拉怪（对 Boss／巨型敌人改为钩锁突进）、召唤 3D 深海触手拍击、旋链偏转投射物与链钩格挡招架。",
                "The Deadtide leader's hooked offhand: Hookshot Pull (or grapple-dash to Boss/Giant foes), 3D Tentacle Slam, Lasso Spin projectile deflect, and chain block/parry."),
            new(FrigidSkullItemGuid, "frigidSkull", ExoticsModule.ExoticWeapons, false,
                "寒冰头骨", "Frigid Skull",
                "凝结霜寒魔力的副手法球，可施放寒冰气矛与冰镖。",
                "A frostbound offhand orb projecting glacial air spears and ice darts."),
            new(PlagueWhipItemGuid, "plagueWhip", ExoticsModule.ExoticWeapons, true,
                "瘟疫之鞭", "Plague Whip",
                "天生萦绕腐疫的长鞭（32 骨物理甩动），攻击中越接近鞭梢末端伤害越高（最高 1.55 倍），自带远距挥斩连段与疫毒横扫／瘟疫旋风／瘟疫重击特技。",
                "A blighted whip wreathed in innate plague with 32-bone weighted lash physics; deals up to 1.55x damage near the whip tip, featuring sweeping combos and Plague Sweep/Whirl/Strike specials."),
            new(SnapTrapItemGuid, "snapTrap", ExoticsModule.SnapTrap, false,
                "捕兽夹", "Snap Trap",
                "部署在脚下的机械捕兽夹，敌人踩中时触发夹击造成重创。",
                "Deploy a toothed steel snap trap that springs shut on enemies stepping over it."),
            new(2732087268654029007L, "proto_delayedDamageArea", ExoticsModule.PrototypeSpells, true,
                "烈焰延迟爆裂", "Delayed Flame Eruption",
                "蓄力在目标区域布下延迟引爆的炽焰法阵，蓄力越久范围与伤害越高（适配长杖／魔杖）。",
                "Charge to conjure a delayed flame detonation zone; charging expands radius and damage (Staff / Wand)."),
            new(4436657265679010306L, "proto_waveBasedSpell", ExoticsModule.PrototypeSpells, true,
                "烈焰震荡波", "Flame Shockwave",
                "蓄力释放向外扩散的烈焰震荡波，击倒并灼伤范围内敌人（适配长杖／魔杖）。",
                "Charge to unleash an expanding wave of fire that knocks down and burns nearby foes (Staff / Wand)."),
            new(4509037407149065910L, "proto_shortRangeProjectileSpell", ExoticsModule.PrototypeSpells, true,
                "短程炽焰弹", "Short-Range Flame Bolt",
                "迅速射出高爆发短程炽焰火镖，命中时灼烧并击退近距敌人（适配长杖／魔杖）。",
                "Rapidly fire a high-impact close-range flame bolt that scorches nearby enemies (Staff / Wand)."),
        };

        // ---- 3 Sacrament vendors (L1/L4/L5/L6 root tables; L2/L3 inherit L1 without dupes) ----
        internal static readonly VendorSpec[] Vendors =
        {
            new(ExoticVendorBucket.Fillmore, "fillmore",
                new[]
                {
                    ("Early", 2521497767272842950L),
                    ("L1", 2418284848483080240L),
                    ("L4", 2314496376026865766L),
                    ("L5", 95547329690038630L),
                    ("L6", 1358472453313388265L),
                },
                new[]
                {
                    ("Early", 59929708785575250L),
                    ("L1", 113447170936162732L),
                    ("L2", 3557488696656098190L),
                    ("L3", 352965262676778698L),
                    ("L4", 649520977185005448L),
                    ("L5", 3661398497315161345L),
                    ("L6", 133279115703983241L),
                }),
            new(ExoticVendorBucket.Markos, "markos",
                new[]
                {
                    ("L1", 4201541279165130965L),
                    ("L4", 9573545475503747L),
                    ("L5", 866736008363476349L),
                    ("L6", 2085483207321723590L),
                },
                new[]
                {
                    ("L1", 853427148102060143L),
                    ("L2", 229660141851018141L),
                    ("L3", 47151323018238516L),
                    ("L4", 4280089290189561015L),
                    ("L5", 3501835194268685684L),
                    ("L6", 3715540555136097543L),
                }),
            new(ExoticVendorBucket.Eleanor, "eleanor",
                new[]
                {
                    ("L1", 2158456436930729744L),
                    ("L4", 1333443564544948874L),
                    ("L5", 114373307671387212L),
                    ("L6", 3395828812775541147L),
                },
                new[]
                {
                    ("L1", 1844235280710717142L),
                    ("L2", 2798529980391566206L),
                    ("L3", 2088651621857980134L),
                    ("L4", 529959757935818788L),
                    ("L5", 3300441053311872935L),
                    ("L6", 2603510368564507464L),
                }),
        };

        // Exact Harmony hooks installed by NRFWExotics; audited 1:1 against generated IL2CPP assemblies & built DLL.
        internal static readonly ExoticHookSpec[] Hooks =
        {
            new ExoticHookSpec(
                "Il2CppQuantum.SystemSetup", "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" }, IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppQuantum.InitializeContentSystem", "OnInit", "Void",
                new[] { "Il2CppQuantum.Frame" }, IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppQuantum.ArmamentSystem", "OnInit", "Void",
                new[] { "Il2CppQuantum.Frame" }, IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppQuantum.EndOfFrameSystem", "Update", "Void",
                new[] { "Il2CppQuantum.Frame" }, IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppMoon.Forsaken.HeroWeaponView", "OnEquip", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppMoon.Forsaken.HeroWeaponView", "OnUpdate", "Void",
                new[] { "System.Single" }, IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppMoon.Forsaken.HeroWeaponView", "CleanUp", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "LateUpdateTick", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new ExoticHookSpec(
                "Il2Cpp.WeaponEnchantments", "GetActiveDamageSchool", "Il2CppQuantum.DamageSchool",
                new[] { "Il2CppQuantum.Frame" }, IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppMoon.Forsaken.HeroPlagueWhipView", "OnEquip", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppMoon.Forsaken.HeroPlagueWhipView", "OnUpdate", "Void",
                new[] { "System.Single" }, IsDeferred: false),
            new ExoticHookSpec(
                "Il2CppMoon.Forsaken.HeroPlagueWhipView", "OnUnequip", "Void",
                Array.Empty<string>(), IsDeferred: false),
            new ExoticHookSpec(
                "Il2Cpp.HeroItemDataAsset", "GetName", "System.String",
                Array.Empty<string>(), IsDeferred: true),
            new ExoticHookSpec(
                "Il2Cpp.HeroItemDataAsset", "GetDescription", "System.String",
                Array.Empty<string>(), IsDeferred: true),
        };

        // Known custom GUID subspaces from Necromancy (T-015/T-023) & NRFWWeapons (T-049) for zero-collision unit tests.
        internal static readonly long[] KnownNecromancyCodexGuids =
        {
            unchecked((long)0xC000543032330001UL),
            unchecked((long)0x8000543032330003UL),
            unchecked((long)0xC000543032330004UL),
            unchecked((long)0x8000543032330005UL),
        };

        internal const ulong KnownNecromancyT015Base = 0x0000543031350000UL;
        internal const ulong KnownT049WeaponsBase = 0x0000543034390000UL;

        // ---- Pure Policy Helpers --------------------------------------------------------------

        internal static bool IsModuleEnabled(ExoticsModule module, ExoticsConfig cfg)
        {
            if (cfg == null) return false;
            return module switch
            {
                ExoticsModule.ExoticWeapons => cfg.EnableExoticWeapons,
                ExoticsModule.OffhandPipes => cfg.EnableOffhandPipes,
                ExoticsModule.SnapTrap => cfg.EnableSnapTrap,
                ExoticsModule.PrototypeSpells => cfg.EnablePrototypeSpells,
                _ => false,
            };
        }

        internal static IReadOnlyList<ShopItemSpec> GetAllShoppableItems()
        {
            var list = new List<ShopItemSpec>
            {
                new("exotic_jawGutter", JawGutterItemGuid, ExoticsModule.ExoticWeapons, ExoticVendorBucket.Fillmore, 1, false),
                new("exotic_frigidSkull", FrigidSkullItemGuid, ExoticsModule.ExoticWeapons, ExoticVendorBucket.Fillmore, 1, false),
                new("exotic_plagueWhip", PlagueWhipItemGuid, ExoticsModule.ExoticWeapons, ExoticVendorBucket.Fillmore, 1, false),
                new("trap_snapTrap", SnapTrapItemGuid, ExoticsModule.SnapTrap, ExoticVendorBucket.Markos, 5, false),
            };
            foreach (var pipe in CustomPipes)
                list.Add(new ShopItemSpec(pipe.Key, pipe.ItemGuid, ExoticsModule.OffhandPipes, ExoticVendorBucket.Fillmore, 1, true));
            foreach (var spell in PrototypeSpells)
                list.Add(new ShopItemSpec(spell.Key, spell.RuneItemGuid, ExoticsModule.PrototypeSpells, ExoticVendorBucket.Eleanor, 1, false));
            return list;
        }

        internal static HashSet<long> GetAllManagedShopGuids()
        {
            var set = new HashSet<long>();
            foreach (var item in GetAllShoppableItems()) set.Add(item.ItemGuid);
            return set;
        }

        internal static IReadOnlyList<ShopItemSpec> GetVendorItems(
            ExoticVendorBucket bucket,
            ExoticsConfig cfg,
            bool isOffline,
            IReadOnlyCollection<long> readyPipeGuids = null)
        {
            var result = new List<ShopItemSpec>();
            if (cfg == null || !cfg.EnableVendorStocking) return result;
            foreach (var item in GetAllShoppableItems())
            {
                if (item.Vendor != bucket || !IsModuleEnabled(item.Module, cfg)) continue;
                if (item.ItemGuid == JawGutterItemGuid && !cfg.EnableJawGutterRestoration) continue;
                // Custom-GUID pipes are offline-only in vendor tables to avoid multiplayer desync.
                if (item.IsCustomGuid)
                {
                    if (!isOffline) continue;
                    if (readyPipeGuids != null && !readyPipeGuids.Contains(item.ItemGuid)) continue;
                }
                result.Add(item);
            }
            return result;
        }

        internal static bool TryGetTextOverride(long itemGuid, ExoticsConfig cfg, out string name, out string desc, out bool alwaysOverride)
        {
            name = null;
            desc = null;
            alwaysOverride = false;
            if (cfg == null) return false;

            foreach (var pipe in CustomPipes)
            {
                if (pipe.ItemGuid == itemGuid)
                {
                    if (!cfg.EnableOffhandPipes) return false;
                    name = cfg.UseEnglishText ? pipe.NameEn : pipe.NameZh;
                    desc = cfg.UseEnglishText ? pipe.DescEn : pipe.DescZh;
                    alwaysOverride = true;
                    return true;
                }
            }

            foreach (var ov in TextOverrides)
            {
                if (ov.ItemGuid == itemGuid)
                {
                    if (!IsModuleEnabled(ov.Module, cfg)) return false;
                    name = cfg.UseEnglishText ? ov.NameEn : ov.NameZh;
                    desc = cfg.UseEnglishText ? ov.DescEn : ov.DescZh;
                    alwaysOverride = ov.AlwaysOverride;
                    return true;
                }
            }

            return false;
        }

        internal static IReadOnlyList<TextOverrideSpec> GetEnabledNameMsgTargets(ExoticsConfig cfg)
        {
            var list = new List<TextOverrideSpec>();
            if (cfg == null) return list;
            foreach (var ov in TextOverrides)
            {
                if (IsModuleEnabled(ov.Module, cfg))
                    list.Add(ov);
            }
            return list;
        }

        internal static (ulong Data1, ulong Data2) ParseUnityPrefabGuid(string hex32)
        {
            if (string.IsNullOrWhiteSpace(hex32) || hex32.Trim().Length != 32)
                throw new ArgumentException("Expected 32-hex Unity GUID", nameof(hex32));
            var guid = Guid.ParseExact(hex32.Trim(), "N");
            byte[] bytes = guid.ToByteArray();
            return (BitConverter.ToUInt64(bytes, 0), BitConverter.ToUInt64(bytes, 8));
        }

        internal static long FocusAmountToFpRaw(int focusAmount)
        {
            if (focusAmount <= 0 || focusAmount > 500)
                throw new ArgumentOutOfRangeException(nameof(focusAmount), "Focus cost must be in 1..500.");
            return (long)focusAmount << 16;
        }

        internal static long SecondsToFpRaw(int seconds)
        {
            if (seconds < 0 || seconds > 30)
                throw new ArgumentOutOfRangeException(nameof(seconds), "Seconds must be in 0..30.");
            return (long)seconds << 16;
        }

        internal static bool ValidatePrototypeSpellSpec(PrototypeSpellSpec spec)
        {
            if (spec == null || spec.RuneItemGuid <= 0 || spec.ActionGuid <= 0) return false;
            if (spec.TargetFocusCost <= 0 || spec.TargetFocusCost > 200) return false;
            if (spec.TargetActionArchetype == ActionArchetypeNone) return false;
            if (spec.IsChargedNovaStyle)
            {
                return spec.TargetActionType == ActionTypeRangedSpecial &&
                       spec.TargetActionArchetype == ActionArchetypeAoE &&
                       spec.TargetChargeTimeSeconds == 2 &&
                       spec.TargetChargeLevels == 4;
            }
            return spec.TargetActionType == ActionTypeRanged &&
                   spec.TargetActionArchetype == ActionArchetypeBasic &&
                   spec.TargetChargeTimeSeconds == 0 &&
                   spec.TargetChargeLevels == 0;
        }

        internal static bool ShouldAddOrbCompatibility(IReadOnlyList<int> compatibleClasses)
        {
            if (compatibleClasses == null || compatibleClasses.Count == 0) return false;
            bool hasMagic = false;
            for (int i = 0; i < compatibleClasses.Count; ++i)
            {
                int c = compatibleClasses[i];
                if (c == WeaponClassOrb) return false;
                if (c == 24 || c == 25) hasMagic = true; // Staff / Wand
            }
            return hasMagic;
        }

        internal static bool IsPlagueWhipView(long weaponDataGuid, string viewName) =>
            weaponDataGuid == PlagueWhipItemGuid ||
            weaponDataGuid == PlagueWhipOriginalPrefabWeaponDataGuid ||
            (!string.IsNullOrEmpty(viewName) && viewName.IndexOf("whipAView", StringComparison.OrdinalIgnoreCase) >= 0);

        internal static bool ShouldAddWhipRuneCompatibility(IReadOnlyList<int> compatibleClasses)
        {
            if (compatibleClasses == null || compatibleClasses.Count == 0) return false;
            for (int i = 0; i < compatibleClasses.Count; ++i)
            {
                if (compatibleClasses[i] == WeaponClassWhip) return false;
            }
            return true;
        }

        internal static bool ShouldAddWhipRiposteFinisher(IReadOnlyList<int> finisherClasses)
        {
            if (finisherClasses == null || finisherClasses.Count == 0) return false;
            bool hasSword = false;
            for (int i = 0; i < finisherClasses.Count; ++i)
            {
                int c = finisherClasses[i];
                if (c == WeaponClassWhip) return false;
                if (c == WeaponClassStraightSword) hasSword = true;
            }
            return hasSword;
        }

        internal static bool ShouldScaleWhipBladeCollider(long colliderIdGuid) =>
            colliderIdGuid == WeaponColliderBladeIdGuid;

        internal static float ComputeWhipEnchantmentLocalCenterY(float segmentLength) =>
            segmentLength * 0.5f;

        internal static float ComputeWhipEnchantmentScaleY(float segmentLength, float verticalOffset) =>
            MathF.Max(0.25f, segmentLength + verticalOffset);

        internal static bool ShouldApplyInnatePlagueVisual(int currentDamageSchool) =>
            currentDamageSchool == 0 || currentDamageSchool == DamageSchoolPhysical;

        internal static float ComputePlagueWhipTipMultiplier(float distanceMeters)
        {
            if (!float.IsFinite(distanceMeters) || distanceMeters < 0f)
                return 1.0f;
            float span = PlagueWhipTipMaxDist - PlagueWhipTipMinDist;
            if (span <= 1e-4f)
                return 1.0f;
            float t = Math.Clamp((distanceMeters - PlagueWhipTipMinDist) / span, 0f, 1f);
            return PlagueWhipTipMinMult + (PlagueWhipTipMaxMult - PlagueWhipTipMinMult) * t;
        }

        internal static long ScaleFpDamageRaw(long rawAmount, float multiplier)
        {
            if (rawAmount <= 0L || !float.IsFinite(multiplier) || multiplier <= 0f)
                return rawAmount;
            double scaled = Math.Round(rawAmount * (double)multiplier);
            const long minRaw = 1L << 16;
            const long maxRaw = (long)int.MaxValue << 16;
            if (!double.IsFinite(scaled))
                return rawAmount;
            if (scaled < minRaw) return minRaw;
            if (scaled > maxRaw) return maxRaw;
            return (long)scaled;
        }

        internal static bool ShouldApplyWhipTipBonus(
            int damageFlags,
            bool hasWeaponProxy,
            long weaponGuid,
            bool hasHeroProxy,
            bool isProjectileOrCascade)
        {
            if (!hasWeaponProxy || weaponGuid != PlagueWhipItemGuid || !hasHeroProxy || isProjectileOrCascade)
                return false;
            const int excludedFlags = DamageFlagContinuous | DamageFlagRangedAction | DamageFlagBackstab;
            return (damageFlags & excludedFlags) == 0;
        }
    }
}
