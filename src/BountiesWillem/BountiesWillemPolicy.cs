using System;
using System.Collections.Generic;
using System.Linq;

namespace BountiesWillem
{
    internal sealed record HookSpec(string Type, string Method, string Return, string[] Args, bool Static);

    internal sealed record BountyTargetSpec(
        string AssetName,
        long NpcGuid,
        long AiControllerGuid,
        long ViewDataGuid,
        int EnemyTypeCode,
        bool HasNativeOffHand,
        long FirebombOffHandWeaponGuid);

    internal sealed record BountyHuntSpec(
        string Key,
        string DisplayName,
        string Subtitle,
        string TierLabel,
        int BaseRewardCopper,
        int FirebombBonusCopper,
        BountyTargetSpec[] Targets);

    internal sealed record FirebombWeaponSpec(string AssetName, long WeaponGuid, string RoleHint);

    internal sealed record ComfortGradeSpec(
        int TierIndex,
        string AssetName,
        string DisplayName,
        long GradeGuid,
        int MinComfortScore,
        long RestedBonusGuid,
        int DurationMinutes,
        int MaxHealthBonus,
        int MaxStaminaBonus,
        int MaxFocusBonus);

    internal sealed record ComfortCategorySpec(int CategoryId, string CodeName, string DisplayName);

    internal sealed record ComfortConfigSpec(
        long ConfigGuid,
        int TotalCategories,
        int VarietyBonusPercentPerCategory,
        int VarietyBonusPercentPerUniqueItem,
        int TierBonusPercentPerTierLevel,
        int DuplicateDecayPercent,
        int MaxEffectiveCopiesPerType,
        ComfortGradeSpec[] Grades);

    internal sealed record PlacedFurnitureSample(long ItemGuid, int ComfortValue, int ComfortCategory, int ItemTier);

    internal sealed record ComfortBreakdown(
        int BaseScore,
        int CategoryVarietyBonus,
        int ItemVarietyBonus,
        int TierBonus,
        int FinalComfortScore,
        int ItemsPlaced,
        int UniqueItemTypes,
        int CategoriesFilled,
        int CategoryMask,
        int[] CountsByCategory);

    internal sealed record ComfortInspectorSummary(
        ComfortBreakdown Breakdown,
        ComfortGradeSpec CurrentGrade,
        ComfortGradeSpec NextGrade,
        int PointsToNextGrade,
        bool IsMaxGrade);

    internal enum WillemMode
    {
        SafeShowcaseNpc = 0,
        VisualPrefabOnly = 1,
        DegradedReadOnly = 2,
    }

    internal enum WillemVariant
    {
        SacramentFarmer = 0,
        Sewers = 1,
    }

    internal sealed record ActiveTargetStatus(
        ulong EntityRaw,
        string AssetName,
        long NpcGuid,
        bool Alive,
        double CurrentHealth,
        double MaxHealth);

    // Pure managed policy, catalog, math, and state machines. Zero IL2CPP/Unity dependencies so
    // unit tests and the offline PE metadata hook audit can compile this file standalone.
    internal static class BountiesWillemPolicy
    {
        internal const string Version = "0.1.0-t073.4";
        internal const string TargetBuildId = "22928553";
        internal const long ExpectedGameAssemblyBytes = 217805824L;
        internal const long ExpectedGlobalMetadataBytes = 31206504L;
        internal const long ExpectedQuantumDatabaseBytes = 553621468L;

        internal const double DefaultSpawnCooldownSeconds = 2.0;
        internal const double DefaultSpawnDistanceMeters = 6.0;
        internal const double DefaultDuoSpreadMeters = 2.5;

        // Native component offsets verified against public 22928553 metadata & GameAssembly.dll.
        internal const int TransformRawPositionOffset = 0x08;
        internal const int HeroHouseDataOffset = 0x20;
        internal const int HeroRestedBonusDataOffset = 0x28;
        internal const int NpcAttachmentInteractionControllerOffset = 0x14;
        internal const int NpcAttachmentNpcDataOffset = 0x18;
        internal const int HealthAmountOffset = 0x10;
        internal const int HealthMaxAmountOffset = 0x40;

        // Runtime cross-check: IL2CPP unboxed struct offsets for HealthComponent.m_amount / m_maxAmount
        // must match the verified public 22928553 disassembly (get_Amount=0x10, get_MaxAmount=0x40).
        internal static bool ValidateHealthComponentOffsets(int amountOffset, int maxAmountOffset) =>
            amountOffset == HealthAmountOffset && maxAmountOffset == HealthMaxAmountOffset;

        // ---- Harmony hook manifest (single source of truth for runtime + PE metadata audit) ----
        private const string Q = "Il2CppQuantum.";
        private const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";

        internal static readonly HookSpec[] Hooks =
        {
            new HookSpec(
                Q + "SystemSetup",
                "CreateSystems",
                Arrays + "Il2CppReferenceArray`1<" + Q + "SystemBase>",
                new[] { Q + "RuntimeConfig", Q + "SimulationConfig" },
                Static: true),
            new HookSpec(
                Q + "EndOfFrameSystem",
                "Update",
                "Void",
                new[] { Q + "Frame" },
                Static: false),
            new HookSpec(
                Q + "GameSaveData",
                "StoreEntitySaveData",
                "Void",
                new[] { Q + "Frame", Q + "EntityRef", Q + "AssetGuid" },
                Static: false),
        };

        // ---- Module A: Unreleased Bounty Elites / Bosses & 7 unused Firebomb Enemy Weapons ----
        internal const long NpcBountyReaperHammerGuid = 3417361860364166744L;
        internal const long NpcBountyTheRedKnifeGuid = 3289768531971344072L;
        internal const long NpcRivenTwinsBountyGuid = 2590673275163081814L;
        internal const long NpcDuoBossBruiserGreatAxeGuid = 1413020988300688551L;
        internal const long NpcDuoBossBruiserGreatHammerGuid = 736523815811086453L;
        internal const long NpcBruteFemaleLegacyGuid = 3849849111957931604L;
        internal const long NpcTempEnemyCavesGuid = 2560689218566558532L;

        internal static readonly FirebombWeaponSpec[] UnusedFirebombWeapons =
        {
            new FirebombWeaponSpec("balakTawBruiserGreatHammerFirebombData", 590669685669576272L, "巴勒陶重锤手不可达火焰弹"),
            new FirebombWeaponSpec("balakTawFirebombData", 2752060498194238533L, "巴勒陶远程投掷火焰弹"),
            new FirebombWeaponSpec("bruiserFirebombGreatHammerData", 3406811614490465422L, "巨汉重锤手火焰弹"),
            new FirebombWeaponSpec("enemyBirdPeopleBombBruiserData", 3622964929638005411L, "鸟人巨汉爆弹"),
            new FirebombWeaponSpec("enemyBirdPeopleBombData", 4322274591890193160L, "鸟人投掷爆弹"),
            new FirebombWeaponSpec("enemyDuoBossFirebombBruiserData", 2994312403203459819L, "野蛮双子专配火焰弹"),
            new FirebombWeaponSpec("enemyNithFirebombData", 2153780147211191147L, "尼斯远程火焰弹（三段解锁）"),
        };

        internal static readonly BountyHuntSpec[] BountyHunts =
        {
            new BountyHuntSpec(
                Key: "reaper_hammer",
                DisplayName: "冥使（Reaper Hammer）",
                Subtitle: "瞬移 + 360 旋斩 + 鬼刺 + 魔法投掷",
                TierLabel: "Elite 悬赏",
                BaseRewardCopper: 1500,
                FirebombBonusCopper: 500,
                Targets: new[]
                {
                    new BountyTargetSpec(
                        AssetName: "npcBountyReaperHammer",
                        NpcGuid: NpcBountyReaperHammerGuid,
                        AiControllerGuid: 308458699083970017L,
                        ViewDataGuid: 489828314076955347L,
                        EnemyTypeCode: 2,
                        HasNativeOffHand: false,
                        FirebombOffHandWeaponGuid: 2153780147211191147L)
                }),
            new BountyHuntSpec(
                Key: "red_knife",
                DisplayName: "血红（The Red Knife）",
                Subtitle: "匕首 + 副手弩 + 爆炸陷阱 + 预测射击",
                TierLabel: "Elite 悬赏",
                BaseRewardCopper: 1500,
                FirebombBonusCopper: 0,
                Targets: new[]
                {
                    new BountyTargetSpec(
                        AssetName: "npcBountyTheRedKnife",
                        NpcGuid: NpcBountyTheRedKnifeGuid,
                        AiControllerGuid: 2879697663566292994L,
                        ViewDataGuid: 3282272832855152235L,
                        EnemyTypeCode: 2,
                        HasNativeOffHand: true, // Native offhand is enemyRedDaggerCrossbowData; preserve it!
                        FirebombOffHandWeaponGuid: 0L)
                }),
            new BountyHuntSpec(
                Key: "riven_twins_bounty",
                DisplayName: "三阶段囚犯巨人（Riven Twins Bounty）",
                Subtitle: "Boss 级三阶段 AI，Phase 2/3 解锁 6 招独有动作",
                TierLabel: "Boss 悬赏",
                BaseRewardCopper: 3000,
                FirebombBonusCopper: 0,
                Targets: new[]
                {
                    new BountyTargetSpec(
                        AssetName: "npcRivenTwinsBounty",
                        NpcGuid: NpcRivenTwinsBountyGuid,
                        AiControllerGuid: 201723250153074924L,
                        ViewDataGuid: 0L,
                        EnemyTypeCode: 3,
                        HasNativeOffHand: false, // GenericBossAiControllerData (not HumanoidEnemyAiControllerData)
                        FirebombOffHandWeaponGuid: 0L)
                }),
            new BountyHuntSpec(
                Key: "duo_bruisers",
                DisplayName: "野蛮双子（巨斧 + 巨锤双 Boss）",
                Subtitle: "未投放火附魔巨斧 & 巨锤双子同时迎战",
                TierLabel: "双 Boss 挑战",
                BaseRewardCopper: 3500,
                FirebombBonusCopper: 1000,
                Targets: new[]
                {
                    new BountyTargetSpec(
                        AssetName: "npcDuoBossBruiserGreatAxe",
                        NpcGuid: NpcDuoBossBruiserGreatAxeGuid,
                        AiControllerGuid: 3390744530851208191L,
                        ViewDataGuid: 254098401279748743L,
                        EnemyTypeCode: 1,
                        HasNativeOffHand: false,
                        FirebombOffHandWeaponGuid: 2994312403203459819L),
                    new BountyTargetSpec(
                        AssetName: "npcDuoBossBruiserGreatHammer",
                        NpcGuid: NpcDuoBossBruiserGreatHammerGuid,
                        AiControllerGuid: 4123713361720530637L,
                        ViewDataGuid: 3832356853940790632L,
                        EnemyTypeCode: 1,
                        HasNativeOffHand: false,
                        FirebombOffHandWeaponGuid: 2994312403203459819L)
                }),
            new BountyHuntSpec(
                Key: "brute_female_legacy",
                DisplayName: "沼泽巨妇原型（Brute Female）",
                Subtitle: "早期保留的沼泽巨人 Boss 原型（俯冲猛砸 + 踢打横扫 + 疫毒飞溅）",
                TierLabel: "遗留 Boss 原型",
                BaseRewardCopper: 2500,
                FirebombBonusCopper: 0,
                Targets: new[]
                {
                    new BountyTargetSpec(
                        AssetName: "DONT_USE_npcBruteFemale",
                        NpcGuid: NpcBruteFemaleLegacyGuid,
                        AiControllerGuid: 2406765753239997552L,
                        ViewDataGuid: 0L,
                        EnemyTypeCode: 1,
                        HasNativeOffHand: false, // GenericBossAiControllerDataAsset (non-humanoid)
                        FirebombOffHandWeaponGuid: 0L)
                }),
            new BountyHuntSpec(
                Key: "cave_temp_hammer",
                DisplayName: "洞穴战锤试作兵（Temp Cave Hammer）",
                Subtitle: "无害未引用洞穴重锤人形敌人（可选装配巨汉火焰弹副手）",
                TierLabel: "遗留人形原案",
                BaseRewardCopper: 1200,
                FirebombBonusCopper: 400,
                Targets: new[]
                {
                    new BountyTargetSpec(
                        AssetName: "npcTempEnemyCaves",
                        NpcGuid: NpcTempEnemyCavesGuid,
                        AiControllerGuid: 2196048538720297594L,
                        ViewDataGuid: 2052555454811022408L,
                        EnemyTypeCode: 0,
                        HasNativeOffHand: false,
                        FirebombOffHandWeaponGuid: 3406811614490465422L) // bruiserFirebombGreatHammerData
                }),
        };

        internal static BountyHuntSpec FindHunt(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            for (int i = 0; i < BountyHunts.Length; ++i)
                if (string.Equals(BountyHunts[i].Key, key, StringComparison.OrdinalIgnoreCase))
                    return BountyHunts[i];
            return null;
        }

        internal static bool SupportsFirebombVariant(BountyHuntSpec hunt)
        {
            if (hunt?.Targets == null) return false;
            for (int i = 0; i < hunt.Targets.Length; ++i)
                if (!hunt.Targets[i].HasNativeOffHand && hunt.Targets[i].FirebombOffHandWeaponGuid > 0)
                    return true;
            return false;
        }

        internal static long ResolveFirebombOffHandGuid(BountyTargetSpec target, bool firebombVariantEnabled)
        {
            if (!firebombVariantEnabled || target == null || target.HasNativeOffHand) return 0L;
            return target.FirebombOffHandWeaponGuid > 0 ? target.FirebombOffHandWeaponGuid : 0L;
        }

        internal static int CalculateRewardCopper(BountyHuntSpec hunt, bool firebombVariantEnabled)
        {
            if (hunt == null) return 0;
            int bonus = firebombVariantEnabled && SupportsFirebombVariant(hunt) ? hunt.FirebombBonusCopper : 0;
            return Math.Max(0, hunt.BaseRewardCopper + bonus);
        }

        internal static string FormatCurrency(int copper)
        {
            if (copper <= 0) return "0 铜";
            int gold = copper / 10000;
            int silver = (copper % 10000) / 100;
            int rem = copper % 100;
            var parts = new List<string>(3);
            if (gold > 0) parts.Add(gold + " 金");
            if (silver > 0) parts.Add(silver + " 银");
            if (rem > 0 || parts.Count == 0) parts.Add(rem + " 铜");
            return string.Join(" ", parts);
        }

        // Deterministic spawn offsets relative to hero forward/right plane so duo bosses never overlap.
        internal static (double Dx, double Dz)[] ComputeSpawnOffsets(int targetCount, double distanceMeters, double spreadMeters)
        {
            if (targetCount <= 0) return Array.Empty<(double, double)>();
            double dist = double.IsNaN(distanceMeters) || double.IsInfinity(distanceMeters)
                ? DefaultSpawnDistanceMeters
                : Math.Clamp(distanceMeters, 2.0, 20.0);
            if (targetCount == 1) return new[] { (0.0, dist) };
            double spread = double.IsNaN(spreadMeters) || double.IsInfinity(spreadMeters)
                ? DefaultDuoSpreadMeters
                : Math.Clamp(spreadMeters, 1.0, 8.0);
            var offsets = new (double Dx, double Dz)[targetCount];
            double halfSpan = (targetCount - 1) * 0.5;
            for (int i = 0; i < targetCount; ++i)
                offsets[i] = ((i - halfSpan) * spread, dist);
            return offsets;
        }

        // ---- Module B: 6-tier Housing ComfortConfig & exact native calculation engine ----
        internal const long ComfortConfigGuid = 1312849270673656856L;

        internal static readonly ComfortCategorySpec[] ComfortCategories =
        {
            new ComfortCategorySpec(1, "Bedding", "床铺 Bedding"),
            new ComfortCategorySpec(2, "Seating", "座椅 Seating"),
            new ComfortCategorySpec(3, "Lighting", "照明 Lighting"),
            new ComfortCategorySpec(4, "Storage", "储物 Storage"),
            new ComfortCategorySpec(5, "Decoration", "装饰 Decoration"),
            new ComfortCategorySpec(6, "Table", "桌台 Table"),
            new ComfortCategorySpec(7, "Utility", "实用 Utility"),
            new ComfortCategorySpec(8, "Nature", "绿植 Nature"),
        };

        internal static readonly ComfortGradeSpec[] ComfortGrades =
        {
            new ComfortGradeSpec(0, "bare", "简陋 Bare", 3070893747193740742L, 0, 981979596457399591L, 30, 20, 0, 0),
            new ComfortGradeSpec(1, "basic", "基础 Basic", 3977040986644152996L, 25, 3805920596581040760L, 40, 30, 5, 0),
            new ComfortGradeSpec(2, "comfortable", "舒适 Comfortable", 1860327626860176177L, 50, 3639531088760726388L, 50, 40, 5, 20),
            new ComfortGradeSpec(3, "cozy", "温馨 Cozy", 58147698724047790L, 100, 1950202433770431103L, 60, 50, 10, 25),
            new ComfortGradeSpec(4, "luxurious", "奢华 Luxurious", 3008667524145393398L, 150, 1455610493857368253L, 75, 60, 10, 35),
            new ComfortGradeSpec(5, "opulent", "华贵 Opulent", 639904366296794498L, 250, 3037881097939782712L, 90, 70, 15, 50),
        };

        internal static readonly ComfortConfigSpec VanillaComfortConfig = new ComfortConfigSpec(
            ConfigGuid: ComfortConfigGuid,
            TotalCategories: 8,
            VarietyBonusPercentPerCategory: 5,
            VarietyBonusPercentPerUniqueItem: 1,
            TierBonusPercentPerTierLevel: 1,
            DuplicateDecayPercent: 70,
            MaxEffectiveCopiesPerType: 0,
            Grades: ComfortGrades);

        // Exact pure implementation matching disassembled Quantum.ComfortAPI::CalculateHouseComfort (0x05C86920).
        internal static ComfortBreakdown CalculateComfort(
            IReadOnlyList<PlacedFurnitureSample> items,
            ComfortConfigSpec config = null)
        {
            config ??= VanillaComfortConfig;
            var countsByCategory = new int[ComfortCategories.Length + 1]; // index 1..8
            if (items == null || items.Count == 0)
            {
                return new ComfortBreakdown(0, 0, 0, 0, 0, 0, 0, 0, 0, countsByCategory);
            }

            int baseScore = 0;
            int itemsPlaced = 0;
            int categoryMask = 0;
            var byType = new Dictionary<long, (int PlaceCount, int NextMultPercent, int MaxTier)>();

            for (int i = 0; i < items.Count; ++i)
            {
                var item = items[i];
                if (item == null || item.ComfortValue == 0) continue;

                itemsPlaced++;
                byType.TryGetValue(item.ItemGuid, out var agg);

                bool withinCopyCap = config.MaxEffectiveCopiesPerType <= 0 || agg.PlaceCount < config.MaxEffectiveCopiesPerType;
                if (withinCopyCap)
                {
                    int mult = agg.PlaceCount == 0 ? 100 : agg.NextMultPercent;
                    int contribution = (mult * item.ComfortValue) / 100;
                    if (mult > 0 && contribution == 0 && item.ComfortValue > 0)
                        contribution = 1;
                    baseScore += contribution;
                    agg.NextMultPercent = (mult * config.DuplicateDecayPercent) / 100;
                }

                agg.PlaceCount++;

                if (item.ComfortCategory != 0)
                {
                    uint catIdx = unchecked((uint)(item.ComfortCategory - 1));
                    if (catIdx <= 14)
                        categoryMask |= 1 << item.ComfortCategory;
                    if (item.ComfortCategory >= 1 && item.ComfortCategory <= ComfortCategories.Length)
                        countsByCategory[item.ComfortCategory]++;
                }

                if (item.ItemTier > agg.MaxTier)
                    agg.MaxTier = item.ItemTier;

                byType[item.ItemGuid] = agg;
            }

            int uniqueItemTypes = byType.Count;
            int totalMaxTier = 0;
            foreach (var entry in byType.Values)
                totalMaxTier += entry.MaxTier;

            int categoriesFilled = CountBits(categoryMask);
            int categoryVarietyBonus = (categoriesFilled * config.VarietyBonusPercentPerCategory * baseScore) / 100;
            int itemVarietyBonus = (uniqueItemTypes * config.VarietyBonusPercentPerUniqueItem * baseScore) / 100;
            int tierBonus = (totalMaxTier * config.TierBonusPercentPerTierLevel * baseScore) / 100;
            int finalScore = baseScore + categoryVarietyBonus + itemVarietyBonus + tierBonus;

            return new ComfortBreakdown(
                BaseScore: baseScore,
                CategoryVarietyBonus: categoryVarietyBonus,
                ItemVarietyBonus: itemVarietyBonus,
                TierBonus: tierBonus,
                FinalComfortScore: finalScore,
                ItemsPlaced: itemsPlaced,
                UniqueItemTypes: uniqueItemTypes,
                CategoriesFilled: categoriesFilled,
                CategoryMask: categoryMask,
                CountsByCategory: countsByCategory);
        }

        internal static int CountBits(int mask)
        {
            int count = 0;
            uint v = unchecked((uint)mask);
            while (v != 0)
            {
                v &= v - 1;
                count++;
            }
            return count;
        }

        // Exact pure implementation matching disassembled Quantum.ComfortAPI::GetComfortGrade (0x05C871F0).
        internal static ComfortGradeSpec ResolveComfortGrade(int score, IReadOnlyList<ComfortGradeSpec> grades = null)
        {
            grades ??= ComfortGrades;
            if (grades == null || grades.Count == 0) return null;
            ComfortGradeSpec best = null;
            int bestMin = int.MinValue;
            for (int i = 0; i < grades.Count; ++i)
            {
                var g = grades[i];
                if (g == null) continue;
                if (g.MinComfortScore <= score && g.MinComfortScore > bestMin)
                {
                    bestMin = g.MinComfortScore;
                    best = g;
                }
            }
            return best;
        }

        internal static ComfortGradeSpec ResolveNextComfortGrade(int score, IReadOnlyList<ComfortGradeSpec> grades = null)
        {
            grades ??= ComfortGrades;
            if (grades == null || grades.Count == 0) return null;
            ComfortGradeSpec next = null;
            int nextMin = int.MaxValue;
            for (int i = 0; i < grades.Count; ++i)
            {
                var g = grades[i];
                if (g == null) continue;
                if (g.MinComfortScore > score && g.MinComfortScore < nextMin)
                {
                    nextMin = g.MinComfortScore;
                    next = g;
                }
            }
            return next;
        }

        internal static ComfortGradeSpec FindGradeByRestedBonusGuid(long restedBonusGuid)
        {
            if (restedBonusGuid <= 0) return null;
            for (int i = 0; i < ComfortGrades.Length; ++i)
                if (ComfortGrades[i].RestedBonusGuid == restedBonusGuid)
                    return ComfortGrades[i];
            return null;
        }

        internal static ComfortInspectorSummary BuildComfortSummary(
            IReadOnlyList<PlacedFurnitureSample> items,
            ComfortConfigSpec config = null)
        {
            config ??= VanillaComfortConfig;
            var breakdown = CalculateComfort(items, config);
            var current = ResolveComfortGrade(breakdown.FinalComfortScore, config.Grades);
            var next = ResolveNextComfortGrade(breakdown.FinalComfortScore, config.Grades);
            int delta = next != null ? Math.Max(0, next.MinComfortScore - breakdown.FinalComfortScore) : 0;
            return new ComfortInspectorSummary(breakdown, current, next, delta, next == null && current != null);
        }

        internal static string FormatRestedBonusEffects(ComfortGradeSpec grade)
        {
            if (grade == null) return "无";
            var parts = new List<string>(4) { grade.DurationMinutes + " 分钟" };
            if (grade.MaxHealthBonus > 0) parts.Add("生命 +" + grade.MaxHealthBonus);
            if (grade.MaxStaminaBonus > 0) parts.Add("体力 +" + grade.MaxStaminaBonus);
            if (grade.MaxFocusBonus > 0) parts.Add("专注 +" + grade.MaxFocusBonus);
            return string.Join(" / ", parts);
        }

        // ---- Module C: Farmer Merchant Willem (npcWillem) audited asset manifest & degradation ----
        internal const long NpcWillemGuid = 3714152329710136714L;
        internal const long NpcWillemSewersGuid = 4145681555758573294L;
        internal const long WillemEntityDataGuid = 1548770039086897554L;
        internal const long WillemViewDataGuid = 3391463339937056861L;
        internal const long WillemSewersViewDataGuid = 2021099281045707265L;
        internal const long WillemVendorInteractionGuid = 1947663092093010723L;
        internal const long WillemVendorDataGuid = 880290908807846892L;

        internal const string WillemFarmerPrefabAddress = "pooled_prefab_376673c1b4e4fdf4f9c5ce1c4e598798";
        internal const string WillemSewersPrefabAddress = "pooled_prefab_ece1801228a744b4f88bdab143d65710";

        // Verified stripped in worldlut.StrippedAssetGuidsSet (public 22928553): never invoke Buy vendor flow!
        internal static readonly long[] WillemStrippedVendorActivityGuids =
        {
            1672425703346037864L, // VendorUpgradeActivity
            1134622973343403168L, // VendorRestockLevelActivities[0] (L1)
            3393199392033232067L, // VendorRestockLevelActivities[1] (L2)
            3476255910605877455L, // VendorRestockLevelActivities[2] (L3)
        };

        // Verified present in QDB with Groups=[] (empty stock).
        internal static readonly long[] WillemEmptyLootSourceGuids =
        {
            4349053746478178770L, // willemLevel4LootSourceData
            2229310746232698458L, // willemLevel5LootSourceData
            3748290918728764533L, // willemLevel6LootSourceData
        };

        internal static WillemMode EvaluateWillemMode(
            bool npcAssetAvailable,
            bool viewAssetAvailable,
            bool prefabAddressAvailable)
        {
            if (npcAssetAvailable && viewAssetAvailable)
                return WillemMode.SafeShowcaseNpc;
            if (prefabAddressAvailable)
                return WillemMode.VisualPrefabOnly;
            return WillemMode.DegradedReadOnly;
        }

        internal static long ResolveWillemNpcGuid(WillemVariant variant) =>
            variant == WillemVariant.Sewers ? NpcWillemSewersGuid : NpcWillemGuid;

        internal static long ResolveWillemViewGuid(WillemVariant variant) =>
            variant == WillemVariant.Sewers ? WillemSewersViewDataGuid : WillemViewDataGuid;

        internal static string ResolveWillemPrefabAddress(WillemVariant variant) =>
            variant == WillemVariant.Sewers ? WillemSewersPrefabAddress : WillemFarmerPrefabAddress;

        // ---- GUID integrity & stripped-set check helpers (for tests & audit) ----
        internal static long[] AllActiveCatalogGuids()
        {
            var list = new List<long>();
            foreach (var hunt in BountyHunts)
                foreach (var t in hunt.Targets)
                    list.Add(t.NpcGuid);
            foreach (var w in UnusedFirebombWeapons)
                list.Add(w.WeaponGuid);
            list.Add(ComfortConfigGuid);
            foreach (var g in ComfortGrades)
            {
                list.Add(g.GradeGuid);
                list.Add(g.RestedBonusGuid);
            }
            list.Add(NpcWillemGuid);
            list.Add(NpcWillemSewersGuid);
            list.Add(WillemEntityDataGuid);
            list.Add(WillemViewDataGuid);
            list.Add(WillemSewersViewDataGuid);
            list.Add(WillemVendorDataGuid);
            return list.ToArray();
        }

        internal static bool HasDuplicateGuids(IEnumerable<long> guids, out long duplicate)
        {
            var seen = new HashSet<long>();
            foreach (long g in guids)
            {
                if (!seen.Add(g))
                {
                    duplicate = g;
                    return true;
                }
            }
            duplicate = 0;
            return false;
        }

        internal static bool IsKnownStrippedGuid(long guid)
        {
            for (int i = 0; i < WillemStrippedVendorActivityGuids.Length; ++i)
                if (WillemStrippedVendorActivityGuids[i] == guid)
                    return true;
            return false;
        }
    }

    // Rising-edge detector for Ctrl+F11 (fires once per physical key press, never repeats while held).
    internal sealed class HotkeyEdgeDetector
    {
        private bool _armed = true;

        internal bool Update(bool modifierHeld, bool triggerKeyHeld)
        {
            bool comboDown = modifierHeld && triggerKeyHeld;
            if (!comboDown)
            {
                _armed = true;
                return false;
            }
            if (!_armed) return false;
            _armed = false;
            return true;
        }

        internal void Reset() => _armed = true;
    }

    // Pure action cooldown gate preventing accidental double spawns.
    internal sealed class CooldownGate
    {
        private readonly double _cooldownSeconds;
        private double _lastAllowedTime = double.NegativeInfinity;

        internal CooldownGate(double cooldownSeconds)
        {
            _cooldownSeconds = double.IsNaN(cooldownSeconds) || double.IsInfinity(cooldownSeconds) || cooldownSeconds < 0
                ? 0.0
                : cooldownSeconds;
        }

        internal bool TryAcquire(double nowSeconds)
        {
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds) || nowSeconds < 0)
                return false;
            if (nowSeconds - _lastAllowedTime < _cooldownSeconds)
                return false;
            _lastAllowedTime = nowSeconds;
            return true;
        }

        internal double RemainingSeconds(double nowSeconds)
        {
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds) || nowSeconds < 0)
                return _cooldownSeconds;
            double rem = _cooldownSeconds - (nowSeconds - _lastAllowedTime);
            return rem > 0 ? rem : 0.0;
        }

        internal void Reset() => _lastAllowedTime = double.NegativeInfinity;
    }

    // Pure managed hunt lifecycle tracker (tracks multi-target survival, kill progress, once-only reward grant).
    internal sealed class ActiveHuntTracker
    {
        internal BountyHuntSpec ActiveHunt { get; private set; }
        internal bool FirebombVariantActive { get; private set; }
        internal bool RewardGranted { get; private set; }
        internal bool Completed { get; private set; }
        internal int TotalTargets => _targets.Count;
        internal int DefeatedCount => _targets.Count(t => !t.Alive);

        private readonly List<ActiveTargetStatus> _targets = new();

        internal IReadOnlyList<ActiveTargetStatus> Targets => _targets;

        internal void Start(BountyHuntSpec hunt, bool firebombVariant, IEnumerable<(ulong EntityRaw, string AssetName, long NpcGuid)> spawned)
        {
            Reset();
            ActiveHunt = hunt ?? throw new ArgumentNullException(nameof(hunt));
            FirebombVariantActive = firebombVariant && BountiesWillemPolicy.SupportsFirebombVariant(hunt);
            foreach (var s in spawned)
            {
                if (s.EntityRaw == 0) continue;
                _targets.Add(new ActiveTargetStatus(s.EntityRaw, s.AssetName, s.NpcGuid, Alive: true, CurrentHealth: 1, MaxHealth: 1));
            }
        }

        // Updates liveness/HP for all tracked targets; returns the reward copper (>0) on the exact tick the hunt finishes.
        internal int UpdateTargets(Func<ulong, (bool Exists, double Hp, double MaxHp)> probe)
        {
            if (ActiveHunt == null || _targets.Count == 0 || Completed) return 0;
            int aliveCount = 0;
            for (int i = 0; i < _targets.Count; ++i)
            {
                var cur = _targets[i];
                if (!cur.Alive) continue;
                var (exists, hp, maxHp) = probe(cur.EntityRaw);
                bool alive = exists && hp > 0.0;
                double clampedMax = maxHp > 0 ? maxHp : Math.Max(1.0, cur.MaxHealth);
                double clampedHp = alive ? Math.Clamp(hp, 0.0, clampedMax) : 0.0;
                _targets[i] = cur with { Alive = alive, CurrentHealth = clampedHp, MaxHealth = clampedMax };
                if (alive) aliveCount++;
            }

            if (aliveCount == 0 && !RewardGranted)
            {
                Completed = true;
                RewardGranted = true;
                return BountiesWillemPolicy.CalculateRewardCopper(ActiveHunt, FirebombVariantActive);
            }
            return 0;
        }

        internal bool ContainsEntity(ulong entityRaw)
        {
            if (entityRaw == 0) return false;
            for (int i = 0; i < _targets.Count; ++i)
                if (_targets[i].EntityRaw == entityRaw)
                    return true;
            return false;
        }

        internal void Reset()
        {
            ActiveHunt = null;
            FirebombVariantActive = false;
            RewardGranted = false;
            Completed = false;
            _targets.Clear();
        }
    }
}
