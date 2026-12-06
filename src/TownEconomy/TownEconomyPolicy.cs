using System;
using System.Collections.Generic;
using System.Linq;

namespace TownEconomy
{
    internal enum VendorRestockDecision
    {
        UseNativeLoot = 0,
        FallbackToPreviousTier = 1,
        SkipEmptyShelf = 2,
    }

    internal sealed record VendorTier4Spec(
        string Key,
        long UpgradeDirectorGuid,
        long Level4ActivityGuid,
        long ProjectProgressEventGuid,
        bool HasShopRestock,
        bool ChainFromL3,
        bool HasNonEmptyL4Loot,
        long InteractionControllerGuid,
        long UpgradeBaseActivityGuid,
        long Level3StockTableGuid,
        long[] HighTierRestockActivityGuids,   // L4, L5, L6
        long[] HighTierRestockGeneratorGuids,  // L4, L5, L6
        long[] HighTierStockTableGuids         // L4, L5, L6
    );

    internal sealed record UnreferencedEnchantSpec(
        string Key,
        long Guid,
        long ModifierGuid,
        int VanillaType,
        int TargetType,            // 0=Blue, 1=Purple, 3=Golden
        int TargetItemTypeMask,    // EnchantableItemType bitmask
        long BaseDropFrequencyRaw  // Quantum FP raw (65536 = 1.0)
    );

    internal sealed record UnreleasedRingSpec(
        string Key,
        long Guid,
        int DropLevel,
        int MinBaseItemValue,
        int UniqueRarity,          // 3 = ItemRarity.Gold
        long[] EnchantmentGuids
    );

    internal sealed record AlchemyTableBlueprintSpec(
        string Key,
        long BlueprintGuid,
        long HouseItemGuid,
        int Tier,
        int DropLevel,
        int BaseItemValue,
        string DisplayZh
    );

    internal sealed record AvoidanceSettings(
        bool Enabled,
        int MaxAgents,
        int MaxObstacles,
        int UpdateInterval,
        float TimeHorizon,
        float BoundRadiusScale
    );

    // Pure managed catalog, validation, and policy rules. Zero IL2CPP/Unity dependencies so unit tests compile it standalone.
    internal sealed class RingDefinitions
    {
        private readonly Dictionary<long, long[]> _rows = new();
        internal void Clear() => _rows.Clear();
        internal void Add(long guid, List<long> validated) => _rows.Add(guid, validated.ToArray());
        internal bool TryGet(long guid, out long[] validated) => _rows.TryGetValue(guid, out validated);
    }

    internal static class TownEconomyPolicy
    {
        internal const string Version = "0.1.3-t073.3";
        internal const int MaxSupportedDropLevel = 21;

        internal static int ClampSupportedDropLevel(int dropLevel) =>
            dropLevel > MaxSupportedDropLevel ? MaxSupportedDropLevel : dropLevel;
        internal const string ExpectedBuildId = "22928553";
        internal const long ExpectedGameAssemblySize = 217805824L;
        internal const long ExpectedMetadataSize = 31206504L;
        internal const long ExpectedQdbSize = 553621468L;

        // WorldEvent state bitmask for VendorLevel4 (L1=1, L2=2, L3=4, L4=8 = Level4Complete).
        internal const long Level4WorldEventState = 8L;
        internal const int ExpectedVanillaUpgradeLevels = 3;
        internal const int TargetUpgradeLevels = 4;

        // RewardPhase.ExplicitRequest = 2 (matches L1-L3 vendor restock generators; L4-L6 shipped with TurnIn = 1).
        internal const int ExplicitRequestRewardPhase = 2;

        // Ilaria L1 stock table holds an unconditional row whose ConditionCollection can be reused safely.
        internal const long IlariaLevel1StockTableGuid = 924711130397017698L;

        // Eleanor's root stock table (L1) for static table injection: L2/L3/L4 inherit L1 via AdditionalTables,
        // so injecting only into L1 avoids 2x/3x/4x duplicate ring rows on higher-level restocks.
        internal const long EleanorRootStockTableGuid = 2158456436930729744L;
        internal static readonly long[] EleanorInheritedStockTableGuids =
        {
            3738671504455853270L, // L2 (AdditionalTables -> L1)
            1832707910838892569L, // L3 (AdditionalTables -> L2 -> L1)
            1333443564544948874L, // L4 (chained to L3 -> L2 -> L1 when vendor_tier4 is enabled)
        };

        // Eleanor's L1-L4 restock activities for first-frame solo live-shelf top-up (each shelf is checked via GetItemMatchingCount).
        internal static readonly (int Level, long TableGuid, long RestockActivityGuid)[] EleanorStockLevels =
        {
            (1, 2158456436930729744L, 1844235280710717142L),
            (2, 3738671504455853270L, 2798529980391566206L),
            (3, 1832707910838892569L, 2088651621857980134L),
            (4, 1333443564544948874L, 529959757935818788L),
        };

        // Only return root non-inheriting stock tables for ring injection; never inject into L2/L3 tables that chain from L1.
        internal static long[] ResolveRingInjectionStockTables(bool vendorTier4Chained) =>
            vendorTier4Chained
                ? new[] { EleanorRootStockTableGuid }
                : new[] { EleanorRootStockTableGuid };

        // Markos root stock table (L1): L2/L3 natively inherit L1 and L4/L5/L6 chain from L3 when vendor_tier4 is active.
        internal const long MarkosRootStockTableGuid = 4201541279165130965L;
        internal const long AlchemyCraftingActionGuid = 2754191261426142888L;

        internal static readonly (int Level, long TableGuid, long RestockActivityGuid)[] MarkosStockLevels =
        {
            (1, 4201541279165130965L, 853427148102060143L),
            (2, 1263321533924483835L, 229660141851018141L),
            (3, 876581261621784117L,  47151323018238516L),
            (4, 9573545475503747L,    4280089290189561015L),
            (5, 866736008363476349L,  3501835194268685684L),
            (6, 2085483207321723590L, 3715540555136097543L),
        };

        // 3 unreferenced QDB RecipeItemDataAsset alchemy-table blueprints (stripped=False; all build to real Housing objects).
        internal static readonly AlchemyTableBlueprintSpec[] AlchemyTableBlueprints =
        {
            new("apprenticeAlchemyTable",  678691592239331440L,  828217537596775731L,  1, 1,  105, "学徒炼金台图纸"),
            new("adeptAlchemyTable",       2106024616151593444L, 657506484686478758L,  2, 21, 105, "熟练炼金台图纸"),
            new("grandmasterAlchemyTable", 4273621910780849788L, 1172974065464237442L, 3, 41, 105, "宗师炼金台图纸"),
        };

        internal static long[] ResolveMarkosBlueprintInjectionTables(bool vendorTier4Chained) =>
            vendorTier4Chained
                ? new[] { MarkosRootStockTableGuid }
                : new[] { MarkosRootStockTableGuid, 9573545475503747L, 866736008363476349L, 2085483207321723590L };

        // ---- Module A: 10 Sacrament upgradable vendors (excludes unplaced Willem whose loot Groups=[] and has no VendorLevel4) ----
        internal static readonly VendorTier4Spec[] VendorTier4Specs =
        {
            new(
                Key: "caroline",
                UpgradeDirectorGuid: 1955596370906416610L,
                Level4ActivityGuid: 3481439122597340048L,
                ProjectProgressEventGuid: 4124853514315465557L,
                HasShopRestock: false,
                ChainFromL3: false,
                HasNonEmptyL4Loot: false,
                InteractionControllerGuid: 0L,
                UpgradeBaseActivityGuid: 1164803720719048828L,
                Level3StockTableGuid: 0L,
                HighTierRestockActivityGuids: Array.Empty<long>(),
                HighTierRestockGeneratorGuids: Array.Empty<long>(),
                HighTierStockTableGuids: Array.Empty<long>()),
            new(
                Key: "danos",
                UpgradeDirectorGuid: 3205521042046647422L,
                Level4ActivityGuid: 2434314965682146074L,
                ProjectProgressEventGuid: 1527417278970423770L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 3744884235359159421L,
                UpgradeBaseActivityGuid: 96113564285716485L,
                Level3StockTableGuid: 3254901457601214494L,
                HighTierRestockActivityGuids: new[] { 1494297927531562428L, 4160063670351460734L, 4257229305026581060L },
                HighTierRestockGeneratorGuids: new[] { 4518113407835311028L, 2536694122238237948L, 2462323481109968845L },
                HighTierStockTableGuids: new[] { 3060681462313887571L, 1193522908773150188L, 3300933873748186499L }),
            new(
                Key: "eleanor",
                UpgradeDirectorGuid: 3281233383829772311L,
                Level4ActivityGuid: 2416427153047548699L,
                ProjectProgressEventGuid: 4195290361488401421L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 1115107276188018789L,
                UpgradeBaseActivityGuid: 2951807957910886722L,
                Level3StockTableGuid: 1832707910838892569L,
                HighTierRestockActivityGuids: new[] { 529959757935818788L, 3300441053311872935L, 2603510368564507464L },
                HighTierRestockGeneratorGuids: new[] { 2447128686443073454L, 2583424240354667198L, 2122622510729499198L },
                HighTierStockTableGuids: new[] { 1333443564544948874L, 114373307671387212L, 3395828812775541147L }),
            new(
                Key: "filmore",
                UpgradeDirectorGuid: 3389255032734145090L,
                Level4ActivityGuid: 3230136020769395250L,
                ProjectProgressEventGuid: 3455182778184532968L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 2915993772106587344L,
                UpgradeBaseActivityGuid: 4341792093892050867L,
                Level3StockTableGuid: 2772913147162627790L,
                HighTierRestockActivityGuids: new[] { 649520977185005448L, 3661398497315161345L, 133279115703983241L },
                HighTierRestockGeneratorGuids: new[] { 4002865966089958879L, 1892715958362637897L, 1292324454892641989L },
                HighTierStockTableGuids: new[] { 2314496376026865766L, 95547329690038630L, 1358472453313388265L }),
            new(
                Key: "gordon",
                UpgradeDirectorGuid: 3347885032037773131L,
                Level4ActivityGuid: 2218275329589003672L,
                ProjectProgressEventGuid: 3276508712681611796L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 1907556953831239682L,
                UpgradeBaseActivityGuid: 2148313798419546569L,
                Level3StockTableGuid: 164754090450914452L,
                HighTierRestockActivityGuids: new[] { 279389060985314015L, 2833458938502940436L, 3074528705633048132L },
                HighTierRestockGeneratorGuids: new[] { 2592689405281422889L, 285452382590624957L, 4318176115262044678L },
                HighTierStockTableGuids: new[] { 2921627262609724292L, 2074778773120062959L, 3131458356271162172L }),
            new(
                Key: "grinnich",
                UpgradeDirectorGuid: 2055584993623902384L,
                Level4ActivityGuid: 343538238829624545L,
                ProjectProgressEventGuid: 1097924244363237769L,
                HasShopRestock: true,
                ChainFromL3: false,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 3477259003392909605L,
                UpgradeBaseActivityGuid: 1444851938273898007L,
                Level3StockTableGuid: 2863987311284229484L,
                HighTierRestockActivityGuids: new[] { 2584503700021216834L, 3400552858713417213L, 3362917886696793529L },
                HighTierRestockGeneratorGuids: new[] { 3771093464030260441L, 4348168742471448849L, 2257231141326534762L },
                HighTierStockTableGuids: new[] { 2619933413539950311L, 1581576023764829110L, 3718149652326582192L }),
            new(
                Key: "ilaria",
                UpgradeDirectorGuid: 3078871930996206807L,
                Level4ActivityGuid: 128620864703784275L,
                ProjectProgressEventGuid: 3046814403152551432L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 2533351259736169742L,
                UpgradeBaseActivityGuid: 2921903795751138419L,
                Level3StockTableGuid: 1739697315863183964L,
                HighTierRestockActivityGuids: new[] { 4026704922788950059L, 3343120942649708391L, 3111224123674760732L },
                HighTierRestockGeneratorGuids: new[] { 2905673215996097072L, 1962165780009801701L, 1936927923350061084L },
                HighTierStockTableGuids: new[] { 3038357131672028297L, 1258741766980165540L, 406046611762607204L }),
            new(
                Key: "markos",
                UpgradeDirectorGuid: 1573166617262855874L,
                Level4ActivityGuid: 3902165392501691111L,
                ProjectProgressEventGuid: 2814623793818524947L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 437777802909759103L,
                UpgradeBaseActivityGuid: 439485419535392160L,
                Level3StockTableGuid: 876581261621784117L,
                HighTierRestockActivityGuids: new[] { 4280089290189561015L, 3501835194268685684L, 3715540555136097543L },
                HighTierRestockGeneratorGuids: new[] { 3006405493696284500L, 1406014060928541117L, 3719383248974130780L },
                HighTierStockTableGuids: new[] { 9573545475503747L, 866736008363476349L, 2085483207321723590L }),
            new(
                Key: "miraAndMeri",
                UpgradeDirectorGuid: 4375361118030570335L,
                Level4ActivityGuid: 193616995295757956L,
                ProjectProgressEventGuid: 566470760605707490L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: false, // QDB miraAndMeriLevel4..6LootSourceData have Groups=[] -> falls back safely to L3StockTable
                InteractionControllerGuid: 2635777396440397304L,
                UpgradeBaseActivityGuid: 3352005785333277976L,
                Level3StockTableGuid: 2001550883718706408L,
                HighTierRestockActivityGuids: new[] { 4032094941915055109L, 4385669452165792817L, 4258466389468780681L },
                HighTierRestockGeneratorGuids: new[] { 3432108552135491990L, 3875145740956312345L, 35620827922256602L },
                HighTierStockTableGuids: new[] { 1058393572879376532L, 3234531522379520587L, 218541156741075969L }),
            new(
                Key: "whittacker",
                UpgradeDirectorGuid: 1287460406630194205L,
                Level4ActivityGuid: 3194094232532922417L,
                ProjectProgressEventGuid: 3195505714937783383L,
                HasShopRestock: true,
                ChainFromL3: true,
                HasNonEmptyL4Loot: true,
                InteractionControllerGuid: 902654249014277008L,
                UpgradeBaseActivityGuid: 4323445150684281525L,
                Level3StockTableGuid: 1554494025314721425L,
                HighTierRestockActivityGuids: new[] { 455749227364086869L, 2963014533837345486L, 438071386786991753L },
                HighTierRestockGeneratorGuids: new[] { 3690466405155085638L, 224361616050017458L, 548336371469688886L },
                HighTierStockTableGuids: new[] { 3779280177593190871L, 3752214545427482668L, 3203425181462960011L }),
        };

        // ---- Module B1: 16 verified non-empty unreferenced enchantments (all absent from 4,475 StrippedAssetGuidsSet) ----
        // Note: runStaminaCostRemoved (4126704300374748556) is referenced by vanilla Unique weapon bleedersDelight (Gold/Weapon),
        // so it must NOT be moved to Purple/Pants or it triggers ValidateUniqueEnchantments failure on bleedersDelight.
        // Originally Golden (3) affixes are mapped to Purple (1) when enabled so SelectionSystem includes them in Plagued rolls.
        // EnchantableItemType bitmask: Weapon=2, Bow=4, Body=8, Helm=16, Pants=32, Gloves=64, Ring=128.
        internal static readonly UnreferencedEnchantSpec[] UnreferencedEnchantSpecs =
        {
            new("lightningDamageOverrideAfterSprint",      4202524217464404668L, 1448789356637236310L, 3, 1, 2,  26214L),
            new("coldDamageIncreasedAfterHeatDamageDealt", 2454015680303382151L, 4244219277740522844L, 3, 1, 4,  26214L),
            new("heatDamageIncreasedAfterColdDamageDealt", 969459112879505525L,  251084859423407813L,  3, 1, 4,  26214L),
            new("dealHeatDamageOnParry",                   1287199466995654831L, 4297211126784435954L, 3, 1, 2,  26214L),
            new("dealHeatDamageOnRuneAttack",              3724057530663925297L, 3687153027470185214L, 3, 1, 2,  26214L),
            new("buffSpecialDamageAfterSpecial",           2168856820286024763L, 4408815014207295403L, 3, 1, 2,  26214L),
            new("chanceStaggerDamageOnDamageDealt",        257520282465529409L,  4202983977113463414L, 3, 1, 2,  26214L),
            new("damageIncreasedAgainstBeasts",            847627933010866887L,  3391664161474993501L, 3, 1, 4,  26214L),
            new("explodeOnDeath",                          3167872322749444873L, 3786020348683495318L, 1, 1, 6,  26214L),
            new("endlessClimbing",                         656328195722018974L,  4351697769291865809L, 0, 0, 96, 26214L), // Pants|Gloves
            new("spawnExplosionOnConsumeFood",             2915467168393128678L, 4444963025046238574L, 0, 0, 8,  19661L),
            new("spawnExplosionOnDamageTaken",             1059237938155558378L, 1985677487208035187L, 0, 0, 8,  19661L),
            new("spawnExplosionOnDodged",                  2530267998135102071L, 2726321196775576945L, 0, 0, 32, 19661L),
            new("spawnExplosionOnKill",                    2722225991237613920L, 3320169237640531282L, 0, 0, 2,  19661L),
            new("spawnExplosionOnParry",                   1734570555731060658L, 1636531165342158226L, 0, 0, 64, 19661L),
            new("spawnExplosionOnRuneAttack",              4432353918048495307L, 1852964186761455341L, 0, 0, 16, 19661L),
        };

        internal static bool CompleteDeathDefiance(List<long> accepted) => accepted.Contains(ResurrectionEnchant) && accepted.Contains(2109608512654201310L);
        internal const long ResurrectionEnchant = 1661531910291572730L;
        internal const long ResurrectionModifier = 4351266093128517520L;

        // ---- Module B2: 8 vanilla real-GUID high-tier rings / medallions with Golden (Type=3) QDB enchantments ----
        // Except for ResurrectionEnchant, these are shipped Type=3 (Golden), absent from StrippedAssetGuidsSet, non-empty ModifierData,
        // and disjoint from UnreferencedEnchantSpecs so Module B1 never demotes its Type from 3 to 1.
        internal static readonly UnreleasedRingSpec[] UnreleasedRingSpecs =
        {
            new("brittleRing", 3169469747012599685L, 37, 450, 3, new[]
            {
                4352250772589094353L, // damageIncreasedAtFullHealth (Golden)
                3975442481698060442L, // damageIncreasedAgainstLowHealth (Golden)
                1478738670889393067L, // healthLossOnDamageDealt (Golden)
            }),
            new("deathDefianceRing", 2048977294794254632L, 37, 500, 3, new[]
            {
                ResurrectionEnchant,  // unreferenced event enchant; normalized to Gold/Ring before validation
                2109608512654201310L, // healingIncreased (Golden, Ring)
            }),
            new("chloranthyRing", 4030552121549453804L, 49, 550, 3, new[]
            {
                4126704300374748556L, // runStaminaCostRemoved (Golden)
                3523944895583576333L, // dodgeStaminaCost (Golden)
                2382215682306832277L, // movementSpeedIncreased (Golden)
            }),
            new("ringOfTruth", 278481757417478823L, 49, 600, 3, new[]
            {
                1780272192943354246L, // dealDamageOnParry (Golden)
                2318817657582959080L, // staminaRefillOnParry (Golden)
                678290240872653236L,  // gainFocusOnParry (Golden)
            }),
            new("cerimRing", 173035172883443704L, 61, 650, 3, new[]
            {
                781525658515054458L,  // damageScalesWithCurrentFocus (Golden)
                1704511597917194002L, // gainFocusOnDamageTaken (Golden)
                2177891059001774888L, // gainStaminaOnFocusUse (Golden)
            }),
            new("fragileRebirthMedallion", 4373770882628519412L, 61, 621, 3, new[]
            {
                534260940617735208L,  // rebirthMedallionEnchant (Golden)
                2473415399176050862L, // delayedHealing (Golden, Ring)
            }),
            new("permanentRebirthMedallion", 3294361336318856785L, 61, 725, 3, new[]
            {
                534260940617735208L,  // rebirthMedallionEnchant (Golden)
                2109608512654201310L, // healingIncreased (Golden, Ring)
                1197761804335634687L, // maxHealthIncreased (Golden)
            }),
            new("onyxRing", 2315762371447110771L, 75, 800, 3, new[]
            {
                3898950236653383214L, // lightningDamageIncreased (Golden)
                652244846934901916L,  // attackSpeedIncreasedAfterKill (Golden)
                1314248457088770189L, // normalDamageIncreasedAfterChargedAttack (Golden)
            }),
        };

        // ---- Pure policy functions (unit-tested with positive and negative cases) ----

        // Filter out any loot source whose Groups array is empty (<= 0) so empty shelves never reach loot generation.
        internal static long[] FilterNonEmptyLootSources(IReadOnlyList<(long Guid, int GroupCount)> sources)
        {
            if (sources == null || sources.Count == 0) return Array.Empty<long>();
            var kept = new List<long>(sources.Count);
            var seen = new HashSet<long>();
            for (int i = 0; i < sources.Count; ++i)
            {
                var (guid, groupCount) = sources[i];
                if (guid <= 0 || groupCount <= 0) continue;
                if (seen.Add(guid)) kept.Add(guid);
            }
            return kept.ToArray();
        }

        // Decide how to handle a high-tier vendor stock table after empty loot sources have been stripped.
        internal static VendorRestockDecision EvaluateRestockTableSafety(int nonEmptyLootSourceCount, int directItemCount, long fallbackTableGuid)
        {
            if (nonEmptyLootSourceCount > 0 || directItemCount > 0) return VendorRestockDecision.UseNativeLoot;
            return fallbackTableGuid > 0 ? VendorRestockDecision.FallbackToPreviousTier : VendorRestockDecision.SkipEmptyShelf;
        }

        // Build (TargetRealmTier, LootTier) mappings for high-tier restock generators so Realm Tiers 1..targetTier all resolve.
        internal static (int TargetRealmTier, int LootTier)[] BuildLootTierMappings(int targetTier)
        {
            int clamped = Math.Clamp(targetTier, 1, 6);
            var rows = new (int, int)[clamped];
            for (int realmTier = 1; realmTier <= clamped; ++realmTier)
                rows[realmTier - 1] = (realmTier, clamped);
            return rows;
        }

        // Enchantment drop weight scaling (clamped to [0.05, 5.0], finite, >= 1 raw FP).
        internal static float ClampEnchantWeightScale(float scale) =>
            float.IsNaN(scale) || float.IsInfinity(scale) ? 1.0f : Math.Clamp(scale, 0.05f, 5.0f);

        internal static long ScaleDropFrequencyRaw(long baseRaw, float scale)
        {
            if (baseRaw <= 0) return 0L;
            float s = ClampEnchantWeightScale(scale);
            long scaled = (long)Math.Round(baseRaw * (double)s);
            return Math.Clamp(scaled, 655L, 655360L); // [0.01, 10.0] in Quantum FP
        }

        // Native ValidateUniqueEnchantments checks both rarity match and EnchantableItemType bitmask (Ring = 128).
        internal static bool IsEnchantmentCompatibleWithUniqueRarity(int uniqueRarity, int enchantmentType) =>
            uniqueRarity switch
            {
                1 => enchantmentType == 0,                           // Blue item <- Blue(0)
                2 => enchantmentType == 1 || enchantmentType == 2,   // Purple item <- Purple(1) | PurpleTradeoff(2)
                3 => enchantmentType == 3,                           // Gold item <- Golden(3)
                _ => false,
            };

        internal static int EnsureRingItemTypeMask(int existingMask) => existingMask | 128;

        // Module C: ORCA / LocalAvoidanceSystem parameter clamping.
        internal const bool DefaultAvoidanceEnabled = false;
        internal const int DefaultMaxAgents = 32;
        internal const int DefaultMaxObstacles = 32;
        internal const int DefaultUpdateInterval = 1;
        internal const float DefaultTimeHorizon = 0.5f;
        internal const float DefaultBoundRadiusScale = 1.0f;

        internal static int ClampMaxAgents(int value) => Math.Clamp(value, 4, 128);
        internal static int ClampMaxObstacles(int value) => Math.Clamp(value, 4, 128);
        internal static int ClampUpdateInterval(int value) => Math.Clamp(value, 1, 10);

        internal static float ClampTimeHorizon(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? DefaultTimeHorizon : Math.Clamp(value, 0.1f, 3.0f);

        internal static float ClampBoundRadiusScale(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? DefaultBoundRadiusScale : Math.Clamp(value, 0.5f, 2.0f);

        internal static long FloatToFpRaw(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0L;
            return (long)Math.Round(value * 65536.0);
        }

        internal static AvoidanceSettings SanitizeAvoidance(bool enabled, int maxAgents, int maxObstacles, int updateInterval, float timeHorizon, float boundRadiusScale) =>
            new(
                Enabled: enabled,
                MaxAgents: ClampMaxAgents(maxAgents),
                MaxObstacles: ClampMaxObstacles(maxObstacles),
                UpdateInterval: ClampUpdateInterval(updateInterval),
                TimeHorizon: ClampTimeHorizon(timeHorizon),
                BoundRadiusScale: ClampBoundRadiusScale(boundRadiusScale));

        // Single-player / offline safety gate: never mutate live vendor shelves or inject non-vanilla systems online by default.
        internal static bool AllowsSoloSessionMutation(bool? isOffline, bool allowOnlineOverride = false) =>
            allowOnlineOverride || isOffline == true;

        // Collect all unique GUIDs referenced by this plugin across Modules A & B for offline stripped-set & uniqueness audits.
        internal static long[] AllReferencedCatalogGuids()
        {
            var guids = new HashSet<long>();
            guids.Add(IlariaLevel1StockTableGuid);
            foreach (var (_, tableGuid, actGuid) in EleanorStockLevels)
            {
                guids.Add(tableGuid);
                guids.Add(actGuid);
            }
            foreach (var v in VendorTier4Specs)
            {
                guids.Add(v.UpgradeDirectorGuid);
                guids.Add(v.Level4ActivityGuid);
                guids.Add(v.ProjectProgressEventGuid);
                if (v.InteractionControllerGuid != 0) guids.Add(v.InteractionControllerGuid);
                if (v.UpgradeBaseActivityGuid != 0) guids.Add(v.UpgradeBaseActivityGuid);
                if (v.Level3StockTableGuid != 0) guids.Add(v.Level3StockTableGuid);
                foreach (long g in v.HighTierRestockActivityGuids) guids.Add(g);
                foreach (long g in v.HighTierRestockGeneratorGuids) guids.Add(g);
                foreach (long g in v.HighTierStockTableGuids) guids.Add(g);
            }
            foreach (var e in UnreferencedEnchantSpecs)
            {
                guids.Add(e.Guid);
                guids.Add(e.ModifierGuid);
            }
            foreach (var r in UnreleasedRingSpecs)
            {
                guids.Add(r.Guid);
                foreach (long eg in r.EnchantmentGuids) guids.Add(eg);
            }
            guids.Add(AlchemyCraftingActionGuid);
            foreach (var (_, tableGuid, actGuid) in MarkosStockLevels)
            {
                guids.Add(tableGuid);
                guids.Add(actGuid);
            }
            foreach (var b in AlchemyTableBlueprints)
            {
                guids.Add(b.BlueprintGuid);
                guids.Add(b.HouseItemGuid);
            }
            return guids.OrderBy(x => x).ToArray();
        }
    }
}
