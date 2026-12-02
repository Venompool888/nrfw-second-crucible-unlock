using System;
using UnityEngine;

namespace WorldExtras
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "town_gear";
        public static string TabId => "world_extras";
        public static string TabTitle => "低语台与物品图鉴";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 60;

        public static string GetStatusSummary()
        {
            string w = WorldExtrasMod.WhisperHookActive
                ? (WhisperUpgradesModule.ConfigPatched ? "低语台L2-4已生效" : "低语台钩子就绪")
                : "低语台未启用";
            string c = WorldExtrasMod.CompendiumHookActive
                ? (ItemCompendiumModule.VerifiedHasItemsTab ? "物品图鉴已激活" : "物品图鉴钩子就绪")
                : "图鉴未启用";
            return $"{w} | {c}";
        }

        public static void DrawHubContent(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            GUILayout.Label("<b>世界系统补完：低语台 L2–L4 升级与物品图鉴 (T-045)</b>", opts);
            GUILayout.Label("状态：" + GetStatusSummary(), opts);
            GUILayout.Label("<color=#9EE493>✓ 存档安全：仅补完离线运行期模拟配置与已有图鉴界面，不写入自定义 GUID。</color>", opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 低语台多级升级（离线模式生效）</b>", opts);
            GUILayout.Label($"  • 配置状态：{(WhisperUpgradesModule.ConfigPatched ? "已注入 L1–L4 特性表与 6 级经验曲线" : "等待进入离线世界")} | 存档等级同步 {WhisperUpgradesModule.LoadSyncedCount} 次 | 献祭升级记录 {WhisperUpgradesModule.ContributedCount} 次", opts);
            GUILayout.Label("  • 保留原版 L1 传送点，恢复 L2（生命/专注回复）、L3（修复装备/体力增益）、L4（伤害增益）全套功能。", opts);
            GUILayout.Label("  • 修复原版 CerimWhisperAPI.AddContributedItem 未回写等级导致无法升级的引擎缺陷。", opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 隐藏物品图鉴分页</b>", opts);
            GUILayout.Label($"  • 物品图鉴分页 (CompendiumCategory.Items)：{(ItemCompendiumModule.VerifiedHasItemsTab ? "已核验激活" : "打开图鉴界面时自动显示")}（激活次数={ItemCompendiumModule.ActivatedItemsCount}）。", opts);
            GUILayout.Label("<color=#B8B2A6>  • [考古说明] 图鉴中的「人物 (Characters)」与「怪物志 (Bestiary)」两个分页在公测 22928553 中缺少 CollectionController（值为 null），属于开发未完工占位项，为防空指针崩溃已保持隐藏。</color>", opts);
        }
    }
}
