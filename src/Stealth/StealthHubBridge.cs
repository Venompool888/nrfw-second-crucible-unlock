using System;
using System.Globalization;
using System.Threading;
using UnityEngine;

namespace Stealth
{
    public sealed partial class StealthMod
    {
        private static string _hubBanner = "";

        internal static string BuildHubStatusSummary()
        {
            if (!_enabled) return "未启用或版本校验未通过";
            string invis = _invisibilityEnabled ? "隐身开" : "隐身关";
            string sidle = _sidlingEnabled ? "贴墙潜行开" : "贴墙潜行关";
            string riposte = _riposteAllMeleeEnabled ? "29类处决开" : "处决关";
            return $"{invis} | {sidle} | 警觉半径 {_groupAlertRadiusMeters.ToString("0.#", CultureInfo.InvariantCulture)}m | {riposte}";
        }

        internal static bool RequestHubSpectreGrant()
        {
            if (!_enabled || !_invisibilityEnabled)
            {
                _hubBanner = "隐身模块未启用";
                return false;
            }
            if (_coopState == 2)
            {
                _hubBanner = "联机安全模式下跳过本地发符文";
                return false;
            }
            if (Interlocked.Read(ref _heroRaw) == 0)
            {
                _hubBanner = "请先进入离线世界等待角色加载";
                return false;
            }
            _hubSpectreGrantQueued = true;
            _hubBanner = "已排入发放「幽影隐身」功能符文（若背包未持有将立即发入背包）";
            Write("hub requested direct spectre rune grant");
            return true;
        }

        internal static void DrawHubPanel(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            GUILayout.Label("<b>潜行刺客完整流派 (T-046 · 隐身 / 贴墙敲墙 / 全武器处决)</b>", opts);
            GUILayout.Label("状态：" + BuildHubStatusSummary(), opts);
            if (!string.IsNullOrEmpty(_hubBanner))
                GUILayout.Label("提示：" + _hubBanner, opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 运行期快捷控制（贴墙与自动潜行即时生效）</b>", opts);
            GUILayout.BeginHorizontal(opts);
            bool nextSidling = GUILayout.Toggle(_sidlingEnabled, " 启用贴墙潜行与敲墙引怪 (Sidling 0x40)", opts);
            if (nextSidling != _sidlingEnabled)
            {
                _sidlingEnabled = nextSidling;
                _hubBanner = "贴墙潜行 (Sidling) 已切换为：" + (_sidlingEnabled ? "开" : "关");
            }
            bool nextAuto = GUILayout.Toggle(_autoSneakingEnabled, " 自动潜行 (AutoSneaking 0x01)", opts);
            if (nextAuto != _autoSneakingEnabled)
            {
                _autoSneakingEnabled = nextAuto;
                _hubBanner = "自动潜行已切换为：" + (_autoSneakingEnabled ? "开" : "关");
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(opts);
            if (GUILayout.Button("离线一键领取「幽影隐身」功能符文", GUILayout.Width(250f)))
                RequestHubSpectreGrant();
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 玩法与获取指引</b>", opts);
            GUILayout.Label("  • <b>幽影隐身符文 (Spectre)</b>：可在圣礼城艾琳诺商店购买，或点击上方按钮直接领取；装入功能符文槽施放即可进入隐身（已挂载 InvisibilitySystem 与视觉淡隐）。", opts);
            GUILayout.Label("  • <b>贴墙潜行与敲墙 (Sidling / Wall-Tap)</b>：靠近掩体墙面潜行可贴墙移动并敲墙制造声响吸引敌人注意。", opts);
            GUILayout.Label("  • <b>全 29 类近战招架处决 (Riposte)</b>：人形与壮汉敌人招架处决表已从原生 8 类扩展至全部 29 类近战武器（含拳套/空手/太刀/双节棍/长鞭等）。", opts);
            GUILayout.Label("  • <b>AI 群体警觉半径</b>：已为战斗 AI 启用 " + _groupAlertRadiusMeters.ToString("0.#", CultureInfo.InvariantCulture) + "m 群体警觉联动（配置文件可调，0 为原版）。", opts);
        }
    }

    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "town_gear";
        public static string TabId => "stealth";
        public static string TabTitle => "潜行刺客流派";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 50;

        public static string GetStatusSummary() => StealthMod.BuildHubStatusSummary();
        public static void DrawHubContent(float contentWidth) => StealthMod.DrawHubPanel(contentWidth);

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (string.Equals(actionId, "grant_spectre", StringComparison.OrdinalIgnoreCase))
                return StealthMod.RequestHubSpectreGrant();
            return false;
        }
    }
}
