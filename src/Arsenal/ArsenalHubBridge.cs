using System;
using UnityEngine;

namespace Arsenal
{
    public sealed partial class ArsenalMod
    {
        internal static string BuildHubStatusSummary()
        {
            if (!_enabled) return "未启用或版本校验未通过";
            int totalShop = ArsenalPolicy.GetAllShoppableItems().Count;
            string menuHooks = _menuHooksInstalled ? "符文界面与文本已挂载" : "等待主菜单挂载";
            string shelves = _session != null && _session.ShelvesDone ? "货架已补货" : "待进世界补货";
            return $"82 件原生军械 | 战盾符文={(_config.EnableShieldRunes ? "开" : "关")} | 流血体系={(_config.EnableBleedSystem ? "开" : "关")} | {menuHooks} | {shelves} ({totalShop} 项)";
        }

        internal static void DrawHubPanel(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            GUILayout.Label("<b>未放出军械库、11 枚战盾符文与流血体系 (T-047)</b>", opts);
            GUILayout.Label("状态：" + BuildHubStatusSummary(), opts);
            GUILayout.Label("<color=#9EE493>✓ 存档安全：全部 82 件装备/符文/宝石/炸弹均使用游戏原生 QDB GUID，可随时卸载不坏档。</color>", opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 圣礼城 4 大商人分流清单（离线自动注入补货表 + 同步现存货架）</b>", opts);
            GUILayout.Label("  • <b>艾琳诺 (Eleanor)</b>：11 枚战盾专属符文 + 9 枚即插即用未放出符文 + 7 枚 Lv41 无暇宝石 + 2 种流血尖刺（缺口/斑驳尖刺）+ 解锁 3 条流血附魔词条池。", opts);
            GUILayout.Label("  • <b>菲尔莫 (Fillmore)</b>：4 种元素箭袋 + 7 面高阶战盾 + 4 副拳套 + 1 把双手巨斧 + 6 把弓 + 3 件副手光源。", opts);
            GUILayout.Label("  • <b>米拉与梅里 (Mira & Meri)</b>：6 套完整 4 件套未放出护甲（守誓者/炽天使/审判官/幽影骑士/利爪/塞利姆，共 24 件）+ 2 件独立头饰。", opts);
            GUILayout.Label("  • <b>马尔科斯 (Markos)</b>：鲜血炸弹 x5、毒液炸弹 x5。", opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 11 枚战盾符文分级镶嵌规则（艾琳诺符文台）</b>", opts);
            GUILayout.Label("  • <b>轻盾 (Light Shield)</b>：轻盾猛击、轻盾投掷（2 枚）", opts);
            GUILayout.Label("  • <b>中盾 (Medium Shield)</b>：中盾突进、盾击挥抛、盾影疾冲、盾步闪击、中盾重砸（5 枚）", opts);
            GUILayout.Label("  • <b>大盾 (Great Shield)</b>：大盾震退、重盾冲锋、大盾连砸、大盾三连击（4 枚）", opts);
            GUILayout.Label("  • 当前模式：" + (_config.ShieldRunesAnyShield ? "宽松（任意盾牌通用）" : "严格按轻/中/大盾匹配（可在配置 shield_runes_any_shield 调整）") + "；已屏蔽误标为弓类的兼容项。", opts);
        }
    }

    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "town_gear";
        public static string TabId => "arsenal";
        public static string TabTitle => "未放出军械库";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 20;

        public static string GetStatusSummary() => ArsenalMod.BuildHubStatusSummary();
        public static void DrawHubContent(float contentWidth) => ArsenalMod.DrawHubPanel(contentWidth);
    }
}
