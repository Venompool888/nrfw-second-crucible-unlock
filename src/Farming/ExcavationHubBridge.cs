using System;
using System.Globalization;
using UnityEngine;

namespace Farming
{
    // Locked reflection bridge discovered by ExcavationHub (zero compile-time dependency).
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "farming_housing";
        public static string TabId => "farming";
        public static string TabTitle => "农耕与种植";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 10;

        public static string GetStatusSummary()
        {
            if (!FarmingMod.IsEnabled)
                return "已禁用 (配置关闭或版本守卫拦截)";
            return "地块: " + FarmingMod.SpawnedPlotCount
                + " | 生长倍率: x" + FarmingMod.GrowthMultiplier.ToString("0.#", CultureInfo.InvariantCulture)
                + " | 格林尼奇供货: " + (FarmingMod.ShopEnabled ? "开" : "关");
        }

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (!FarmingMod.IsEnabled || string.IsNullOrEmpty(actionId)) return false;
            return actionId switch
            {
                "spawn_plot" => FarmingMod.RequestSpawnPlotFromHub(),
                "grant_starter" => FarmingMod.RequestStarterPackFromHub(),
                "growth_1x" => SetGrowthAndReturn(1f),
                "growth_12x" => SetGrowthAndReturn(12f),
                "growth_60x" => SetGrowthAndReturn(60f),
                _ => false,
            };
        }

        private static bool SetGrowthAndReturn(float mult)
        {
            FarmingMod.SetGrowthMultiplier(mult);
            return true;
        }

        public static void DrawHubContent(float contentWidth)
        {
            GUILayout.Label("【家园农耕与种植】 " + FarmingPolicy.Version);
            if (!FarmingMod.IsEnabled)
            {
                GUILayout.Label("状态: 农耕玩法未启用（关闭玩法时保留旧物品定义；详见 UserData/NRFWFarming.log）");
                return;
            }

            string sessionText = FarmingMod.OfflineState switch
            {
                1 => FarmingMod.HasActiveHero ? "单机就绪（已绑定主角）" : "单机（等待主角进入）",
                2 => "联机模式（已禁用动态地块与发包）",
                _ => "等待进入世界...",
            };
            GUILayout.Label("状态: " + sessionText + " | 本局已生成地块: " + FarmingMod.SpawnedPlotCount
                + " (" + FarmingMod.GridWidth + "x" + FarmingMod.GridHeight + ")");
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("在脚前生成农田地块 (" + FarmingMod.GridWidth + "x" + FarmingMod.GridHeight + ")"))
                FarmingMod.RequestSpawnPlotFromHub();
            if (GUILayout.Button("一键领取农具与种子体验包"))
                FarmingMod.RequestStarterPackFromHub();
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(FarmingMod.LastHubFeedback))
                GUILayout.Label("提示: " + FarmingMod.LastHubFeedback);

            GUILayout.Space(8f);
            float currentMult = FarmingMod.GrowthMultiplier;
            float minutes = 240f / Math.Max(0.1f, currentMult);
            GUILayout.Label("作物生长倍率: x" + currentMult.ToString("0.#", CultureInfo.InvariantCulture)
                + "（原版 4 小时 -> 约 " + minutes.ToString("0.#", CultureInfo.InvariantCulture) + " 分钟）");
            float nextMult = GUILayout.HorizontalSlider(currentMult, FarmingPolicy.MinGrowthMultiplier, FarmingPolicy.MaxGrowthMultiplier);
            if (Math.Abs(nextMult - currentMult) >= 0.25f)
                FarmingMod.SetGrowthMultiplier((float)Math.Round(nextMult, 1));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1x (原版)")) FarmingMod.SetGrowthMultiplier(1f);
            if (GUILayout.Button("12x (默认)")) FarmingMod.SetGrowthMultiplier(12f);
            if (GUILayout.Button("30x")) FarmingMod.SetGrowthMultiplier(30f);
            if (GUILayout.Button("60x")) FarmingMod.SetGrowthMultiplier(60f);
            if (GUILayout.Button("100x (极速)")) FarmingMod.SetGrowthMultiplier(100f);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            GUILayout.Label("商店入口: 圣城杂货商【格林尼奇】L1-L6 全档已上架农用锄头、农用水壶及全部 11 种原版种子。");
            GUILayout.Label("作物说明: 公测 22928553 内置 3 种完整 3D 作物（土豆、南瓜、西红柿）；其余 8 种原版种子在原版数据中共用西红柿生长表现。");
            GUILayout.Label("安全提示: 动态农田不写入世界存档。11 种种子/作物均为原版 GUID；但自定义锄头与水壶使用私有 GUID，货架、仓库也可能引用它们。停用玩法可保留插件并关闭 enabled；卸载前请成对备份角色和世界。");
        }
    }
}
