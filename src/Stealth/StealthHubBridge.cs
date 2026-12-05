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
            string sidle = !_sidlingEnabled ? "贴墙关" : _wallSneakMode switch
            {
                WallSneakMode.Always => "贴墙:始终自动",
                WallSneakMode.Manual => "贴墙:手动互动键",
                _ => "贴墙:未发现自动",
            } + (_sidlingEnabled ? (_relaxedWallSneakEnabled ? "(宽松墙面)" : "(原生墙面)") : "");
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
            GUILayout.Label("<b>潜行刺客完整流派 (T-046 / T-128 / T-130 · 隐身 / 原生贴墙敲墙 / 全武器处决)</b>", opts);
            GUILayout.Label("状态：" + BuildHubStatusSummary(), opts);
            if (!string.IsNullOrEmpty(_hubBanner))
                GUILayout.Label("提示：" + _hubBanner, opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 运行期快捷控制（贴墙模式即时生效，无需重启）</b>", opts);
            GUILayout.BeginHorizontal(opts);
            bool nextSidling = GUILayout.Toggle(_sidlingEnabled, " 启用贴墙潜行与 X 键敲墙 (Sidling 0x40)", opts);
            if (nextSidling != _sidlingEnabled)
            {
                _sidlingEnabled = nextSidling;
                _hubBanner = "贴墙潜行 (Sidling) 已切换为：" + (_sidlingEnabled ? "开" : "关");
            }
            bool nextRelaxed = GUILayout.Toggle(_relaxedWallSneakEnabled, " 放宽可贴墙面判定（支持矮墙/柱子/岩壁/斜靠，保留爬墙与梯子）", opts);
            if (nextRelaxed != _relaxedWallSneakEnabled)
            {
                _relaxedWallSneakEnabled = nextRelaxed;
                _hubBanner = _relaxedWallSneakEnabled
                    ? "已切换为宽松墙面：支持高≥0.85m、宽≥0.35m、非攀爬的普通石墙/矮墙/柱子与 0.12s 快速斜靠"
                    : "已还原为原生严格墙面（高≥1.4m、宽≥1.0m、0.3s 延迟）";
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(opts);
            if (GUILayout.Button((_wallSneakMode == WallSneakMode.Undetected ? "[当前] " : "") + "未发现自动贴墙", GUILayout.Width(145f)))
            {
                _wallSneakMode = WallSneakMode.Undetected;
                _sidlingEnabled = true;
                _hubBanner = "已切换：未被发现（或隐身）且未锁敌时顶墙 0.3s 自动贴墙";
            }
            if (GUILayout.Button((_wallSneakMode == WallSneakMode.Always ? "[当前] " : "") + "始终自动贴墙", GUILayout.Width(135f)))
            {
                _wallSneakMode = WallSneakMode.Always;
                _sidlingEnabled = true;
                _hubBanner = "已切换：战斗/非战斗均顶墙 0.3s 自动贴墙";
            }
            if (GUILayout.Button((_wallSneakMode == WallSneakMode.Manual ? "[当前] " : "") + "手动按互动键", GUILayout.Width(135f)))
            {
                _wallSneakMode = WallSneakMode.Manual;
                _sidlingEnabled = true;
                _hubBanner = "已切换：顶墙推方向时按互动键 (A/E) 手动贴墙";
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(opts);
            if (GUILayout.Button("离线一键领取「幽影隐身」功能符文", GUILayout.Width(250f)))
                RequestHubSpectreGrant();
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 原生操作指引</b>", opts);
            GUILayout.Label("  • <b>贴墙潜行（默认即开，已放宽全墙面）</b>：未进战未被发现（或隐身中）且未锁敌时，推向高≥0.85m、宽≥0.35m 的石墙/矮墙/柱子/岩壁约 <b>0.12 秒</b> 自动贴墙（攀爬崖壁与梯子保持原有交互）；进战后自动关闭防误触，背离墙面推方向即可脱离。", opts);
            GUILayout.Label("  • <b>X 键敲墙引怪</b>：贴墙静止或沿墙左右移动时按 <b>攻击键（手柄 X / 鼠标左键）</b>，立即敲墙并在 0.4 秒后发出 8 米声响吸引附近敌人前来查看。", opts);
            GUILayout.Label("  • <b>幽影隐身符文 (Spectre)</b>：埃莉诺商店购买或上方按钮领取，装入功能符文槽施放（隐身可自由移动、绕背 1.5 倍背刺，再按/攻击/受击破隐）。", opts);
            GUILayout.Label("  • <b>全 29 类近战招架处决 (Riposte)</b>：全近战武器弹反人形与壮汉敌人均可触发处决；战斗 AI 已启用 " + _groupAlertRadiusMeters.ToString("0.#", CultureInfo.InvariantCulture) + "m 群体听觉联防。", opts);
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
