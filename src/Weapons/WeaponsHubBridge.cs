using System;
using System.Globalization;
using UnityEngine;

namespace NRFWWeapons
{
    public sealed partial class WeaponsMod
    {
        internal static string BuildHubStatusSummary()
        {
            if (!_enabled) return "未启用或版本校验未通过";
            var session = _session;
            int simCount = session?.Weapons.Count ?? 0;
            int viewCount = WeaponViews.Count;
            string runeTag = !_enableNunchakuFireThrowRune
                ? "关闭"
                : session?.DualThrowRune is { ViewReady: true }
                    ? "就绪"
                    : session?.DualThrowRune != null
                        ? "等待视图"
                        : "待进世界";
            return $"已启用 {_activeSpecs.Length} 把武器 | 模拟就绪 {simCount} | 视图就绪 {viewCount} | 烈火双掷 {runeTag} | 伤害倍率 {_damageScale.ToString("0.##", CultureInfo.InvariantCulture)}x";
        }

        internal static void DrawHubPanel(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            GUILayout.Label("<b>三大未实装武器大类复原 (T-049 · 双节棍 / 重弩 / 太刀)</b>", opts);
            GUILayout.Label("状态：" + BuildHubStatusSummary(), opts);
            GUILayout.Label("获取位置：圣礼城铁匠 <b>菲尔莫 (Fillmore)</b> 商店（离线模式自动补货并同步货架）", opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 6 把复原武器清单（独立 Armament + 原生 3D 模型）</b>", opts);
            var session = _session;
            foreach (var spec in WeaponsPolicy.Weapons)
            {
                bool active = ActiveSpecsByItemGuid.ContainsKey(spec.ItemGuid);
                bool simReady = session != null && session.Weapons.ContainsKey(spec.ItemGuid);
                bool viewReady = WeaponViews.ContainsKey(spec.ItemGuid);
                string tag = !active ? "[配置关闭]" : viewReady ? "[已就绪]" : simReady ? "[等待视图]" : "[待进世界]";
                GUILayout.Label($"  • {spec.NameZh} ({spec.NameEn}) {tag} — {spec.DescZh}", opts);
            }
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 专属自研符文与适配说明</b>", opts);
            string dualThrowStatus = !_enableNunchakuFireThrowRune
                ? "[配置关闭]"
                : session?.DualThrowRune is { ViewReady: true }
                    ? "[已就绪 · 艾琳诺商店可购]"
                    : session?.DualThrowRune != null
                        ? "[等待视图]"
                        : "[待进世界]";
            GUILayout.Label($"  • <b>{NunchakuDualThrowPolicy.RuneNameZh} ({NunchakuDualThrowPolicy.RuneNameEn})</b> {dualThrowStatus} — 双节棍专属（T-133）：{NunchakuDualThrowPolicy.RuneDescZh}", opts);
            GUILayout.Label("  • 双手重弩已扩展兼容艾琳诺商店的弓/长弓类符文（enable_crossbow_bow_runes=" + (_crossbowBowRunes ? "开" : "关") + "）。", opts);
            GUILayout.Label("<color=#F2B84B>⚠ 存档安全提示：本插件 6 把武器及双节棍专属符文使用自定义 DynamicExplicit GUID (0xC00054303439xxxx)。卸载 NRFWWeapons.dll 前，请务必先卸下并丢弃自定义武器与符文，或提前备份存档。</color>", opts);
        }
    }

    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "town_gear";
        public static string TabId => "weapons";
        public static string TabTitle => "三大新武器类";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 30;

        public static string GetStatusSummary() => WeaponsMod.BuildHubStatusSummary();
        public static void DrawHubContent(float contentWidth) => WeaponsMod.DrawHubPanel(contentWidth);
    }
}
