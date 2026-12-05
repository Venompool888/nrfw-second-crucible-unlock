using System;
using System.Globalization;
using UnityEngine;

namespace TownEconomy
{
    // Locked reflection bridge discovered by ExcavationHub (zero compile-time dependency).
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "town_gear";
        public static string TabId => "town_economy";
        public static string TabTitle => "城镇经济与词条";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 10;

        public static string GetStatusSummary()
        {
            if (!TownEconomyMod.IsEnabled)
                return "已禁用 (版本守卫或 Hook 安装失败)";
            return "商贩4级: " + TownEconomyMod.Tier4AppliedCount + "/10"
                + " | 词条: " + TownEconomyMod.EnchantsAppliedCount + "/17"
                + " | 戒指: " + TownEconomyMod.RingsAppliedCount + "/8"
                + " | 炼金台: " + TownEconomyMod.AlchemyBlueprintsAppliedCount + "/3"
                + " | ORCA避障: " + (TownEconomyMod.AvoidanceActiveThisSession ? "开" : "关");
        }

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (string.IsNullOrEmpty(actionId)) return false;
            if (actionId == "toggle_avoidance")
            {
                TownEconomyMod.SetAvoidancePrefNextSession(!TownEconomyMod.AvoidancePrefEnabled);
                return true;
            }
            return false;
        }

        public static void DrawHubContent(float contentWidth)
        {
            GUILayout.Label("【圣城城镇经济与遗落词条】 " + TownEconomyPolicy.Version);
            if (!TownEconomyMod.IsEnabled)
            {
                GUILayout.Label("状态: 插件未启用（详见 UserData/NRFWTownEconomy.log）");
                return;
            }

            string sessionText = TownEconomyMod.SessionSoloState switch
            {
                1 => "单机/离线（已激活全部注入）",
                2 => "联机模式（已自动跳过实时货架改动，防同步异常）",
                _ => "等待进入存档世界...",
            };
            GUILayout.Label("当前会话: " + sessionText);
            GUILayout.Space(6f);

            GUILayout.Label("1) 圣城 10 名商贩 4 级升级与 L4-L6 补货表（空货架保护）");
            GUILayout.Label("   开关: " + (TownEconomyMod.EnableVendorTier4 ? "开启" : "关闭")
                + " | 本局已扩展: " + TownEconomyMod.Tier4AppliedCount + "/" + TownEconomyPolicy.VendorTier4Specs.Length + " 名商贩");
            GUILayout.Label("   涵盖: 达诺斯、铁匠菲尔莫尔、药剂师马克奥斯、厨师戈登、木匠惠特克、裁缝米拉、格林尼奇、埃莉诺、伊拉莉亚、芬利");
            GUILayout.Space(6f);

            GUILayout.Label("2) 17 条未引用独特/事件词条（进入随机附魔池）");
            GUILayout.Label("   开关: " + (TownEconomyMod.EnableUnreferencedEnchants ? "开启" : "关闭")
                + " | 权重倍率: x" + TownEconomyMod.EnchantWeightScale.ToString("0.##", CultureInfo.InvariantCulture)
                + " | 本局生效: " + TownEconomyMod.EnchantsAppliedCount + "/" + TownEconomyPolicy.UnreferencedEnchantSpecs.Length);
            GUILayout.Space(6f);

            GUILayout.Label("3) 8 枚原版高阶遗落戒指/徽章（埃莉诺商店上架 + 旧档自动补货）");
            GUILayout.Label("   开关: " + (TownEconomyMod.EnableUnreleasedRings ? "开启" : "关闭")
                + " | 埃莉诺上架: " + (TownEconomyMod.StockRingsAtEleanor ? "开启" : "关闭")
                + " | 本局生效: " + TownEconomyMod.RingsAppliedCount + "/" + TownEconomyPolicy.UnreleasedRingSpecs.Length);
            GUILayout.Space(6f);

            GUILayout.Label("4) 三档遗落家园炼金台图纸（学徒 / 熟练 / 宗师，马克奥斯上架 + L1-L6 自动补货）");
            GUILayout.Label("   开关: " + (TownEconomyMod.EnableAlchemyTables ? "开启" : "关闭")
                + " | 本局已上架: " + TownEconomyMod.AlchemyBlueprintsAppliedCount + "/" + TownEconomyPolicy.AlchemyTableBlueprints.Length);
            GUILayout.Space(8f);

            GUILayout.Label("5) 实验功能：原生 ORCA/RVO AI 局部避障（默认关闭，仅单机）");
            bool prefOn = TownEconomyMod.AvoidancePrefEnabled;
            GUILayout.Label("   本局状态: " + (TownEconomyMod.AvoidanceActiveThisSession ? "已启用" : "未启用")
                + " | 下次进档偏好: " + (prefOn ? "开启" : "关闭"));
            if (GUILayout.Button(prefOn ? "关闭 ORCA 避障（下次进档生效）" : "开启 ORCA 避障（下次进档生效）"))
                TownEconomyMod.SetAvoidancePrefNextSession(!prefOn);
        }
    }
}
