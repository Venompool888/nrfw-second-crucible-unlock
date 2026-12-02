using System;
using UnityEngine;

namespace Survival
{
    // Locked reflection bridge discovered by ExcavationHub (zero compile-time dependency).
    public static class ExcavationHubBridge
    {
        private static string _realmFilterDraft;
        private static bool _draftInitialized;
        private static string _lastNotice = string.Empty;

        public static bool HubControlled { get; set; }
        public static string Category => "survival";
        public static string TabId => "survival";
        public static string TabTitle => "硬核生存模式";
        public static string StatusBadge => "EXP";
        public static int SortOrder => 10;

        public static string GetStatusSummary()
        {
            if (SurvivalMod.IsSessionActive)
            {
                var snap = SurvivalMod.GetHudSnapshotCopy();
                return "运行中 | " + SurvivalPolicy.FormatHungerLine(snap) + " | " + SurvivalPolicy.FormatRespawnLine(snap);
            }
            if (SurvivalMod.IsInstalled)
                return "已布防 (等待进入匹配的单机世界)";
            return SurvivalMod.PrefEnabled
                ? "待重启生效 (enabled=true)"
                : "安全待机 (默认关闭，保护主存档)";
        }

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (string.IsNullOrEmpty(actionId)) return false;
            switch (actionId)
            {
                case "toggle_hud":
                    return SurvivalMod.ToggleHudVisible();
                case "enable_next_launch":
                    if (!Save(true, arg ?? SurvivalMod.PrefRealmFilter)) return false;
                    _lastNotice = "已将 [NRFWSurvival].enabled 设为 true，下次启动游戏生效。";
                    return true;
                case "disable_next_launch":
                    if (!Save(false, SurvivalMod.PrefRealmFilter)) return false;
                    _lastNotice = "已将 [NRFWSurvival].enabled 设为 false，下次启动游戏恢复普通模式。";
                    return true;
                default:
                    return false;
            }
        }

        private static bool Save(bool enabled, string filter)
        {
            bool ok = SurvivalMod.SetSurvivalPrefsForNextLaunch(enabled, filter);
            if (!ok) _lastNotice = "配置未保存；请检查插件日志。";
            return ok;
        }

        public static void DrawHubContent(float contentWidth)
        {
            if (!_draftInitialized)
            {
                _realmFilterDraft = SurvivalMod.PrefRealmFilter ?? string.Empty;
                _draftInitialized = true;
            }

            GUILayout.Label("【官方硬核生存模式】 " + SurvivalPolicy.Version + "  [实验 / 默认安全关闭]");

            string stateText = SurvivalMod.IsSessionActive
                ? "当前状态: 已在单机硬核生存会话中运行！"
                : SurvivalMod.IsInstalled
                    ? "当前状态: Hook 已布防，等待进入匹配的单机世界"
                    : "当前状态: 安全待机（未挂接生存 Hook，正常主存档绝对安全）";
            GUILayout.Label(stateText);
            GUILayout.Space(6f);

            if (SurvivalMod.IsSessionActive)
            {
                var snap = SurvivalMod.GetHudSnapshotCopy();
                GUILayout.Label("实时状态: " + SurvivalPolicy.FormatHeaderLine(snap));
                GUILayout.Label("  • " + SurvivalPolicy.FormatHungerLine(snap));
                GUILayout.Label("  • " + SurvivalPolicy.FormatRespawnLine(snap));
                GUILayout.Label("  • " + SurvivalPolicy.FormatDangerLine(snap));
                if (SurvivalMod.HudFaulted) GUILayout.Label("HUD 已停用（连续绘制失败，下个会话重试）；生存模拟继续。");
                else if (GUILayout.Button(SurvivalMod.IsHudVisible ? "隐藏左上角生存 HUD [F6]" : "显示左上角生存 HUD [F6]"))
                    SurvivalMod.ToggleHudVisible();
                GUILayout.Space(8f);
            }

            GUILayout.Label("高风险硬核规则警告（启用前必读）：");
            GUILayout.Label("  • 饥饿系统：随时间消耗饥饿值（默认上限 300），低于阈值持续掉血。");
            GUILayout.Label("  • 有限复活：默认最多 3 次复活，死亡掉落背包袋（未取回再死消失）。");
            GUILayout.Label("  • 世界压迫：禁用野外预置篝火，危险等级与敌方阵营随时间动态升级。");
            GUILayout.Label("  • 建议做法：填写下方【限定测试世界名】后开启，仅用独立测试世界与新角色游玩！");
            GUILayout.Space(8f);

            GUILayout.Label("限定世界名 survival_realm_name（留空=任意单机世界；建议填专用测试世界名）：");
            _realmFilterDraft = GUILayout.TextField(_realmFilterDraft ?? string.Empty);

            bool prefEnabled = SurvivalMod.PrefEnabled;
            GUILayout.Label("当前配置文件开关 [NRFWSurvival].enabled = " + (prefEnabled ? "true (下次启动生效)" : "false (安全待机)"));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(prefEnabled ? "关闭硬核生存（重启生效）" : "启用硬核生存（重启生效）"))
            {
                bool next = !prefEnabled;
                if (Save(next, _realmFilterDraft)) _lastNotice = next
                    ? "已启用硬核生存（enabled=true，限定世界='" + (_realmFilterDraft ?? "").Trim() + "'），请重启游戏后进入测试世界。"
                    : "已关闭硬核生存（enabled=false），下次启动恢复安全待机。";
            }
            if (GUILayout.Button("仅保存世界名过滤", GUILayout.Width(140f)))
            {
                if (Save(prefEnabled, _realmFilterDraft)) _lastNotice = "已保存世界名过滤：'" + (_realmFilterDraft ?? "").Trim() + "'（重启生效）。";
            }
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_lastNotice))
            {
                GUILayout.Space(4f);
                GUILayout.Label("提示: " + _lastNotice);
            }
        }
    }
}
