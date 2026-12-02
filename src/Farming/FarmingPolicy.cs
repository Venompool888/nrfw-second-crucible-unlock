using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Farming
{
    internal sealed record CropSpec(
        string Key,
        long CropGuid,
        long SeedGuid,
        long HarvestedItemGuid,
        long HarvestActionGuid,
        bool DestroyedWhenHarvested,
        int HarvestQuantity);

    internal sealed record SeedSpec(
        string Key,
        long SeedGuid,
        long CropGuid,
        string NameEn,
        string NameZh,
        int ShopStackCount,
        bool InStarterPack);

    internal sealed record CustomToolSpec(
        string Key,
        long ItemGuid,
        long ItemDataGuid,
        int ToolType,
        int FarmToolType,
        long UseActionGuid,
        bool IsWateringCan,
        string PrefabGuidHex,
        int BaseItemValue,
        string NameZh,
        string NameEn,
        string DescZh,
        string DescEn);

    internal sealed record HookSpec(string Type, string Method, string Return, string[] Args);

    internal sealed record LayoutFieldSpec(string Type, string Field, string FieldType, int Offset);

    internal readonly record struct TileOffset(double X, double Z);

    // Pure managed policy, GUID catalog, state machines and audit specs.
    // Zero game-assembly references so unit tests and PE hook audits compile this file standalone.
    internal static class FarmingPolicy
    {
        internal const string Version = "0.1.0-combo.20261203-1";
        internal const string SteamBuildId = "22928553";
        internal const long ExpectedGameAssemblySize = 217805824L;
        internal const long ExpectedGlobalMetadataSize = 31206504L;
        internal const long ExpectedQdbSize = 553621468L;

        internal const double MenuHookDelaySeconds = 8.0;
        internal const int GrantSettleFrames = 30;
        internal const double DefaultPatchSize = 1.25; // FarmableGroundData.PatchSize raw=81920 (1.25m)
        internal const long PatchSizeRaw = 81920L;
        internal const int FarmableTileNativeSize = 32;

        // Growth multiplier configuration bounds.
        internal const float DefaultGrowthMultiplier = 12.0f;
        internal const float MinGrowthMultiplier = 0.1f;
        internal const float MaxGrowthMultiplier = 100.0f;

        // Dynamic farm plot grid and spawn placement bounds.
        internal const int DefaultGridWidth = 3;
        internal const int DefaultGridHeight = 3;
        internal const int MinGridDimension = 1;
        internal const int MaxGridDimension = 6;
        internal const float DefaultSpawnDistance = 2.2f;
        internal const float MinSpawnDistance = 1.0f;
        internal const float MaxSpawnDistance = 5.0f;
        internal const double HotkeyCooldownSeconds = 0.75;
        internal const int DefaultHotkeyVk = 0x78; // VK_F9
        internal const string DefaultHotkeyName = "F9";

        // Watering can tuning (16.16 FP: 0.15 = 9830 -> ~6-7 uses per fill).
        internal const double WateringCanDrainRate = 0.15;
        internal const long WateringCanDrainRateRaw = 9830L;
        internal const long FullWaterLevelRaw = 65536L; // 1.0

        // Shipped public 22928553 core farming asset GUIDs.
        internal const long FarmableGroundDataGuid = 3681250894659093559L;
        internal const long FarmingPlayerControllerPluginGuid = 4076032341812488310L;
        internal const long HoeToolUseActionGuid = 3028569114936398263L;
        internal const long WateringCanToolUseActionGuid = 3077871862536678353L;
        internal const long RefillWateringCanActionGuid = 716535547590546557L;
        internal const long RefillWateringCanFromWellActionGuid = 4490053793655400499L;
        internal const long GenericPlantSeedActionGuid = 1601509685391136010L;

        // Shipped tool & vendor template GUIDs (public 22928553).
        internal const long CopperShovelTemplateGuid = 4035307286508899593L;
        internal const long IlariaLevel1StockTableGuid = 924711130397017698L;

        // Private high-range GUID namespace for T-052 ("T052" = 0x54303532), disjoint from QDB and Necromancy ("T015").
        internal const long FarmHoeItemGuid = unchecked((long)0xC000543035320001UL);
        internal const long FarmHoeItemDataGuid = unchecked((long)0x8000543035320001UL);
        internal const long WateringCanItemGuid = unchecked((long)0xC000543035320002UL);
        internal const long WateringCanItemDataGuid = unchecked((long)0x8000543035320002UL);
        internal const long DynamicPlotInstanceGuidBase = unchecked((long)0xC000543035321000UL);

        // Native 3D pooled prefab GUIDs verified from public 22928553 catalog.bin:
        //   oakHoeView.prefab            -> pooled_prefab_2df5e7c4336ca1d4e94af9e3cef40c8e
        //   copperWateringCanView.prefab -> pooled_prefab_cd45343e3d0ee09489bf6aea4c7ee8ce
        internal const string OakHoePrefabGuidHex = "2df5e7c4336ca1d4e94af9e3cef40c8e";
        internal const string CopperWateringCanPrefabGuidHex = "cd45343e3d0ee09489bf6aea4c7ee8ce";

        // Native Quantum.ToolType enum values.
        internal const int ToolTypeWateringCan = 5;
        internal const int ToolTypeHoe = 6;

        // Native Quantum.FarmToolActionData.FarmToolType enum values.
        internal const int FarmToolTypeHoe = 0;
        internal const int FarmToolTypeWateringCan = 1;

        // Shipped 3 complete FarmableCropData assets (public 22928553).
        internal static readonly CropSpec[] Crops =
        {
            new("potato",  168769785301093827L,  4109545366385834228L, 2021943158973951263L, 3801414583704560029L, true,  1),
            new("pumpkin", 1039734210499726332L, 2223889119900593937L, 110107915982329224L,  4379683489645026913L, true,  1),
            new("tomato",  2728830018163559273L, 3658321490344495415L, 4122645235203468911L, 1378937251530856098L, false, 3),
        };

        // All 11 shipped native SeedItemData assets in public 22928553 (real vanilla GUIDs, safe on plugin uninstall).
        internal static readonly SeedSpec[] Seeds =
        {
            new("apple_tree",        4554939865028621230L, 2728830018163559273L, "Apple Tree Seeds",        "苹果树种子",   5, false),
            new("blueberries",       2329741840121479842L, 2728830018163559273L, "Blueberries Seeds",       "蓝莓种子",     5, false),
            new("firebrand_berries", 1318771978658597042L, 2728830018163559273L, "Firebrand Berries Seeds", "火烛果种子",   5, false),
            new("artemisia_herb",    783788605833309463L,  2728830018163559273L, "Artemisia Herb Seeds",    "青蒿种子",     5, false),
            new("dracaena_herb",     3471543971198945429L, 2728830018163559273L, "Dracaena Herb Seeds",     "龙血树草种子", 5, false),
            new("lithops_herb",      1964153466092664296L, 2728830018163559273L, "Lithops Herb Seeds",      "生石花草种子", 5, false),
            new("corn",              2159492327057253177L, 2728830018163559273L, "Corn Seeds",              "玉米种子",     5, false),
            new("mushroom_spores",   2395085955379544213L, 2728830018163559273L, "Mushroom Spores",         "蘑菇孢子",     5, false),
            new("potato",            4109545366385834228L, 168769785301093827L,  "Potato Seeds",            "土豆种子",     5, true),
            new("pumpkin",           2223889119900593937L, 1039734210499726332L, "Pumpkin Seeds",           "南瓜种子",     5, true),
            new("tomato",            3658321490344495415L, 2728830018163559273L, "Tomato Seeds",            "西红柿种子",   5, true),
        };

        // Custom runtime-registered farming tools (uninstall notice: drop or back up save before uninstalling plugin).
        internal static readonly CustomToolSpec[] CustomTools =
        {
            new(
                "farm_hoe",
                FarmHoeItemGuid,
                FarmHoeItemDataGuid,
                ToolTypeHoe,
                FarmToolTypeHoe,
                HoeToolUseActionGuid,
                false,
                OakHoePrefabGuidHex,
                25,
                "农用锄头",
                "Farm Hoe",
                "用于开垦农田地块的橡木农用锄头。按 F9 在脚前生成农田后使用。注意：卸载 NRFWFarming 插件前请先丢弃自定义工具或备份存档。",
                "An oak farming hoe for tilling farmable plots (press F9 to place a plot). Note: drop custom tools or back up your save before uninstalling NRFWFarming."),
            new(
                "watering_can",
                WateringCanItemGuid,
                WateringCanItemDataGuid,
                ToolTypeWateringCan,
                FarmToolTypeWateringCan,
                WateringCanToolUseActionGuid,
                true,
                CopperWateringCanPrefabGuidHex,
                30,
                "农用水壶",
                "Watering Can",
                "用于浇灌农田作物的铜制水壶，可在水边或水井补充清水。注意：卸载 NRFWFarming 插件前请先丢弃自定义工具或备份存档。",
                "A copper watering can for hydrating farm plots; refill at water sources or wells. Note: drop custom tools or back up your save before uninstalling NRFWFarming."),
        };

        // Grinnich (Sacrament general/tool merchant) stock tables & restock activities across all 6 levels (public 22928553).
        // Each level table has AdditionalTables=[], so updating L1..L6 covers every upgrade tier cleanly once.
        internal static readonly (int Level, long TableGuid)[] GrinnichStockTables =
        {
            (1, 4377943092259515469L),
            (2, 4538841014552852766L),
            (3, 2863987311284229484L),
            (4, 2619933413539950311L),
            (5, 1581576023764829110L),
            (6, 3718149652326582192L),
        };

        internal static readonly (int Level, long ActivityGuid)[] GrinnichRestockActivities =
        {
            (1, 467186094111553660L),
            (2, 2880604105648708459L),
            (3, 650611525442376422L),
            (4, 2584503700021216834L),
            (5, 3400552858713417213L),
            (6, 3362917886696793529L),
        };

        // Reference stripped GUIDs documented for public 22928553 (verified disjoint from all farming assets).
        internal static readonly long[] KnownStrippedGuids =
        {
            1058171437415247066L, // boleinPolearm
        };

        internal static bool IsCustomToolGuid(long guid) =>
            guid == FarmHoeItemGuid || guid == WateringCanItemGuid;

        internal static CustomToolSpec FindCustomTool(long guid)
        {
            for (int i = 0; i < CustomTools.Length; ++i)
                if (CustomTools[i].ItemGuid == guid) return CustomTools[i];
            return null;
        }

        internal static bool IsKnownSeedGuid(long guid)
        {
            for (int i = 0; i < Seeds.Length; ++i)
                if (Seeds[i].SeedGuid == guid) return true;
            return false;
        }

        internal static bool IsKnownCropGuid(long guid)
        {
            for (int i = 0; i < Crops.Length; ++i)
                if (Crops[i].CropGuid == guid) return true;
            return false;
        }

        internal static float ClampGrowthMultiplier(float value) =>
            float.IsNaN(value) || float.IsInfinity(value)
                ? DefaultGrowthMultiplier
                : Math.Clamp(value, MinGrowthMultiplier, MaxGrowthMultiplier);

        internal static long GrowthMultiplierToFpRaw(float multiplier) =>
            (long)Math.Round(ClampGrowthMultiplier(multiplier) * 65536.0);

        internal static int ClampGridDimension(int value) =>
            Math.Clamp(value, MinGridDimension, MaxGridDimension);

        internal static float ClampSpawnDistance(float value) =>
            float.IsNaN(value) || float.IsInfinity(value)
                ? DefaultSpawnDistance
                : Math.Clamp(value, MinSpawnDistance, MaxSpawnDistance);

        // Centered grid offsets in local XZ space matching FarmableGroundData.PatchSize.
        internal static TileOffset[] BuildTileOffsets(int width, int height, double patchSize = DefaultPatchSize)
        {
            int w = ClampGridDimension(width);
            int h = ClampGridDimension(height);
            double step = double.IsNaN(patchSize) || double.IsInfinity(patchSize) || patchSize <= 0.1
                ? DefaultPatchSize
                : patchSize;
            var tiles = new TileOffset[w * h];
            double halfW = (w - 1) * 0.5;
            double halfH = (h - 1) * 0.5;
            int idx = 0;
            for (int z = 0; z < h; ++z)
            {
                for (int x = 0; x < w; ++x)
                {
                    tiles[idx++] = new TileOffset((x - halfW) * step, (z - halfH) * step);
                }
            }
            return tiles;
        }

        internal static bool CanSpawnPlotNow(bool singleplayerOnly, bool? isOffline, bool? inCrucible, bool? inCombat, bool hasHero)
        {
            if (!hasHero) return false;
            if (singleplayerOnly && isOffline != true) return false;
            if (inCrucible != false || inCombat != false) return false;
            return true;
        }

        internal static int ParseHotkeyVk(string text)
        {
            string s = (text ?? "").Trim();
            if (s.Length == 0) return DefaultHotkeyVk;
            if (s.Length >= 2 && (s[0] == 'F' || s[0] == 'f') &&
                int.TryParse(s.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fnum) &&
                fnum >= 1 && fnum <= 12)
                return 0x70 + (fnum - 1);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex) &&
                hex > 0 && hex <= 0xFE)
                return hex;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dec) &&
                dec > 0 && dec <= 0xFE)
                return dec;
            return DefaultHotkeyVk;
        }

        // Converts a 32-char catalog.bin pooled_prefab_<hex> string into Unity/Moon SerializableGuid (m_data1, m_data2),
        // matching standard .NET Guid byte layout (verified byte-for-byte against shipped copperShovel).
        internal static bool TryParsePooledPrefabGuid(string hex32, out ulong data1, out ulong data2)
        {
            data1 = 0;
            data2 = 0;
            if (string.IsNullOrWhiteSpace(hex32) || !Guid.TryParseExact(hex32.Trim(), "N", out Guid g))
                return false;
            byte[] bytes = g.ToByteArray();
            data1 = BitConverter.ToUInt64(bytes, 0);
            data2 = BitConverter.ToUInt64(bytes, 8);
            return data1 != 0 || data2 != 0;
        }

        internal static bool ShouldGrantStarterPack(string targetCharacter, string currentCharacter, string grantedList)
        {
            string target = (targetCharacter ?? "").Trim();
            string current = (currentCharacter ?? "").Trim();
            if (target.Length == 0 || current.Length == 0) return false;
            if (!string.Equals(target, current, StringComparison.OrdinalIgnoreCase)) return false;
            return !HasGrantedCharacter(grantedList, current);
        }

        internal static bool HasGrantedCharacter(string grantedList, string character)
        {
            string needle = (character ?? "").Trim();
            if (needle.Length == 0) return false;
            foreach (string token in (grantedList ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (string.Equals(token, needle, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static string AddGrantedCharacter(string grantedList, string character)
        {
            string name = (character ?? "").Trim();
            if (name.Length == 0 || HasGrantedCharacter(grantedList, name)) return (grantedList ?? "").Trim();
            var list = (grantedList ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            list.Add(name);
            return string.Join(",", list);
        }

        // All Harmony hooks installed by NRFWFarming. Audited by tools/FarmingHookAudit against vendor/generated.
        internal static readonly HookSpec[] Hooks =
        {
            new("Il2CppQuantum.SystemSetup", "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" }),
            new("Il2CppQuantum.InitializeContentSystem", "OnInit", "System.Void",
                new[] { "Il2CppQuantum.Frame" }),
            new("Il2CppQuantum.EndOfFrameSystem", "Update", "System.Void",
                new[] { "Il2CppQuantum.Frame" }),
            new("Il2CppQuantum.FarmableGroundData", "OnUpdateEntityInstance", "System.Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppPhoton.Deterministic.FP", "Il2CppQuantum.EntityRef" }),
            new("Il2Cpp.HeroItemDataAsset", "GetName", "System.String", Array.Empty<string>()),
            new("Il2Cpp.HeroItemDataAsset", "GetDescription", "System.String", Array.Empty<string>()),
        };

        // Additional readback / rollback APIs used by the T-109 production paths.
        internal static readonly (string Type, string Name, string Result, bool Static, string[] Args)[] RuntimeCalls =
        {
            ("Frame", "Destroy", "DestroyResult", false, new[]{"EntityRef"}),
            ("Core.FrameBase", "Exists", "System.Boolean", false, new[]{"EntityRef"}),
            ("AiUtils", "ExistsAlive", "System.Boolean", true, new[]{"Frame", "EntityRef"}),
            ("EntityRefExtensions", "ExistsAndNotPendingDestruction", "System.Boolean", true, new[]{"EntityRef", "Frame"}),
            ("LinkedEntityInstanceDataRef", "Get", "LinkedEntityInstanceData", false, new[]{"Frame"}),
            ("InstanceDataStorageSystem", "get_m_storageLinkedEntityInstanceData", "InstanceDataStorageSystem+Storage`1<Il2CppQuantum.LinkedEntityInstanceData>", false, Array.Empty<string>()),
            ("InstanceDataStorageSystem", "get_m_storageEntityData", "InstanceDataStorageSystem+Storage`1<Il2CppQuantum.EntityData>", false, Array.Empty<string>()),
            ("InstanceDataStorageSystem+Storage`1", "get_m_storage", "Il2CppSystem.Collections.Generic.List`1<!0>", false, Array.Empty<string>()),
            ("Il2CppSystem.Collections.Generic.List`1", "RemoveAt", "System.Void", false, new[]{"System.Int32"}),
            ("Il2CppSystem.Collections.Generic.Dictionary`2", "Add", "System.Void", false, new[]{"!0", "!1"}),
            ("Il2CppSystem.Collections.Generic.Dictionary`2", "Remove", "System.Boolean", false, new[]{"!0"}),
            ("DynamicAssetDB", "DisposeAsset", "System.Boolean", false, new[]{"AssetGuid"}),
            ("ItemDataRef", "Get", "ItemData", false, new[]{"Frame"}),
            ("CommodityDataRef", "Get", "CommodityData", false, new[]{"Frame"}),
            ("EquipmentDataRef", "Get", "EquipmentData", false, new[]{"Frame"}),
            ("RewardVendorTableData", "get_AdditionalTables", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<Il2CppQuantum.AssetRefRewardVendorTableData>", false, Array.Empty<string>()),
        };

        // Native struct field offsets verified by tools/FarmingHookAudit.
        internal static readonly LayoutFieldSpec[] LayoutFields =
        {
            new("Il2CppQuantum.FarmableGroundComponent", "TilesLength", "System.Int32", 0x00),
            new("Il2CppQuantum.FarmableGroundComponent", "TilesMemory", "Il2CppQuantum.Ptr", 0x04),
            new("Il2CppQuantum.FarmableGroundComponent", "GrowthRateMultiplier", "Il2CppPhoton.Deterministic.FP", 0x08),
            new("Il2CppQuantum.FarmableGroundComponent", "LastUpdatedTimestamp", "Il2CppPhoton.Deterministic.FP", 0x10),
            new("Il2CppQuantum.FarmableTile", "State", "Il2CppQuantum.FarmableTileState", 0x00),
            new("Il2CppQuantum.FarmableTile", "CropData", "Il2CppQuantum.AssetRefFarmableCropData", 0x08),
            new("Il2CppQuantum.FarmableTile", "StateTimer", "Il2CppPhoton.Deterministic.FP", 0x10),
            new("Il2CppQuantum.FarmableTile", "WaterLevel", "Il2CppPhoton.Deterministic.FP", 0x18),
            new("Il2CppQuantum.HeroToolComponent", "FarmTileIndex", "System.Int32", 0x00),
            new("Il2CppQuantum.HeroToolComponent", "FarmingModeActive", "Il2CppQuantum.QBoolean", 0x04),
            new("Il2CppQuantum.HeroToolComponent", "ActiveToolInteractable", "Il2CppQuantum.EntityRef", 0x08),
            new("Il2CppQuantum.HeroToolComponent", "WateringCanWaterFillPercentage", "Il2CppPhoton.Deterministic.FP", 0x10),
            new("Il2CppQuantum.AssetRefRewardVendorTableData", "Id", "Il2CppQuantum.AssetGuid", 0x00),
            new("Il2CppQuantum.LinkedEntityComponent", "DataIndex", "Il2CppQuantum.LinkedEntityInstanceDataRef", 0x00),
            new("Il2CppQuantum.LinkedEntityComponent", "Id", "System.Int64", 0x08),
            new("Il2CppQuantum.InteractableComponent", "IsInteractable", "Il2CppQuantum.QBoolean", 0x00),
            new("Il2CppQuantum.InteractableComponent", "TriggerZoneRef", "Il2CppQuantum.EntityRef", 0x10),
            new("Il2CppQuantum.TransformComponent", "RawPosition", "Il2CppPhoton.Deterministic.FPVector3", 0x08),
            new("Il2CppQuantum.ItemType", "ToolType", "Il2CppQuantum.ToolType", 0x28),
            new("Il2CppQuantum.AssetGuid", "Value", "System.Int64", 0x00),
            new("Il2CppMoon.SerializableGuid", "m_data1", "System.UInt64", 0x00),
            new("Il2CppMoon.SerializableGuid", "m_data2", "System.UInt64", 0x08),
            new("Il2CppPhoton.Deterministic.FP", "RawValue", "System.Int64", 0x00),
        };
    }

    // Focus-gated rising-edge detector with cooldown for the farm-plot spawn hotkey.
    internal sealed class HotkeyEdgeDetector
    {
        private bool _wasDown;
        private double _lastTriggerTime = double.NegativeInfinity;
        private readonly double _cooldownSeconds;

        internal HotkeyEdgeDetector(double cooldownSeconds = FarmingPolicy.HotkeyCooldownSeconds)
        {
            _cooldownSeconds = cooldownSeconds < 0 ? 0 : cooldownSeconds;
        }

        internal bool Update(bool windowFocused, bool keyDown, double nowSeconds)
        {
            if (!windowFocused)
            {
                _wasDown = false;
                return false;
            }
            bool rising = keyDown && !_wasDown;
            _wasDown = keyDown;
            if (!rising) return false;
            if (nowSeconds - _lastTriggerTime < _cooldownSeconds) return false;
            _lastTriggerTime = nowSeconds;
            return true;
        }

        internal void Reset()
        {
            _wasDown = false;
            _lastTriggerTime = double.NegativeInfinity;
        }
    }
}
