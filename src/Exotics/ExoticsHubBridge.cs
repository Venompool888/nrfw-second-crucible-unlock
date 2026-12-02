using System;
using UnityEngine;

namespace NRFWExotics
{
    public sealed partial class ExoticsMod
    {
        internal static string BuildHubStatusSummary()
        {
            if (!_enabled) return "未启用或版本校验未通过";
            var session = _session;
            int pipes = session?.Pipes.Count ?? 0;
            int views = PipeViews.Count;
            string whip = session != null && session.PlagueWhipArmamentReady ? "就绪" : "待进入世界";
            return $"异域武器={(_config.EnableExoticWeapons ? "开" : "关")} | 烟斗={pipes}/{ExoticsPolicy.CustomPipes.Length}(视图{views}) | 瘟疫鞭={whip} | 捕兽夹={(_config.EnableSnapTrap ? "开" : "关")} | 原型法术={(_config.EnablePrototypeSpells ? "开" : "关")}";
        }

        internal static void DrawHubPanel(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            GUILayout.Label("<b>异域副手、实用烟斗、捕兽夹与原型法术 (T-059)</b>", opts);
            GUILayout.Label("状态：" + BuildHubStatusSummary(), opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 模块 A：原生异域武器（存档安全 · 圣礼城菲尔莫出售）</b>", opts);
            GUILayout.Label("  • 下颌钩 (Jaw Gutter)：副手钩爪，修复动作动画并保留原技能判定段。", opts);
            GUILayout.Label("  • 寒冰头骨 (Frigid Skull)：副手冰球，能量消耗已转专注，兼容冰霜符文。", opts);
            GUILayout.Label("  • 瘟疫之鞭 (Plague Whip)：单手瘟疫鞭，动态注册独立 Armament 与疫毒特技。", opts);
            GUILayout.Space(4f);

            GUILayout.Label("<b>■ 模块 B：4 把实用副手烟斗（菲尔莫出售 · 自定义 GUID）</b>", opts);
            GUILayout.Label("  • 窃智烟斗（专注引导/光环） / 青藤葫芦烟斗（持续治疗光环）", opts);
            GUILayout.Label("  • 金烬长烟斗（主手附火/伤害激涌） / 游侠迅风烟斗（闪现/伤害激涌）", opts);
            GUILayout.Label("<color=#F2B84B>⚠ 存档安全提示：4 把副手烟斗使用自定义 DynamicExplicit GUID (0xC00054303539xxxx)。卸载 NRFWExotics 或关闭 enable_offhand_pipes 前，请先卸下并丢弃这 4 把烟斗（模块 A/C 使用原生 GUID，可随时卸载）。</color>", opts);
            GUILayout.Label("  • 考古备注：库内其余 4 个 3D 烟斗模型 (churchwarden/galewort/haneenRone/slopedVirid) 保留为模型档案。", opts);
            GUILayout.Space(4f);

            GUILayout.Label("<b>■ 模块 C：捕兽夹与 3 枚原型烈焰法术（存档安全）</b>", opts);
            GUILayout.Label("  • 捕兽夹 (Snap Trap x5)：圣礼城马尔科斯出售，已补全布置动画。", opts);
            GUILayout.Label("  • 烈焰延迟爆裂 / 烈焰震荡波 / 短程炽焰弹：圣礼城艾琳诺出售（适配长杖/魔杖）。", opts);
        }
    }

    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "town_gear";
        public static string TabId => "exotics";
        public static string TabTitle => "异域副手与烟斗";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 40;

        public static string GetStatusSummary() => ExoticsMod.BuildHubStatusSummary();
        public static void DrawHubContent(float contentWidth) => ExoticsMod.DrawHubPanel(contentWidth);
    }
}
