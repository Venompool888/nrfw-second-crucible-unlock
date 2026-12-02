using System;
using System.Globalization;
using UnityEngine;

namespace CrucibleUnlock
{
    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "combat_trials";
        public static string TabId => "crucible";
        public static string TabTitle => "塞利姆试炼扩展";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 10;

        public static string GetStatusSummary()
        {
            var cfg = CrucibleExpansionRuntime.Config;
            string fifth = FifthTrialEntry.Enabled ? "第五试炼开" : "第五试炼关";
            string arena = cfg.EnableArenaF1 ? "ArenaF1开" : "ArenaF1关";
            var keepers = KeepersCouncilRuntime.CurrentSnapshot;
            string council = keepers.State == KeepersCouncilState.Active
                ? $"守誓者激战中(P{keepers.CoordinatorPhase})"
                : (cfg.EnableKeepersCoordinator ? "守誓者议会就绪" : "守誓者议会关");
            return $"试炼 1–5 雕像就绪 | {fifth} | {arena} | {council}";
        }

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (string.IsNullOrEmpty(actionId)) return false;
            if (actionId == "summon_keepers")
                return KeepersCouncilRuntime.RequestSummon();
            if (actionId == "dismiss_keepers")
                return KeepersCouncilRuntime.RequestDismiss();
            return false;
        }

        public static void DrawHubContent(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            var cfg = CrucibleExpansionRuntime.Config;

            GUILayout.Label("<b>塞利姆试炼全解锁与扩展 (CrucibleUnlock 0.11.0-t072.1)</b>", opts);
            GUILayout.Label("状态：" + GetStatusSummary(), opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ 试炼大厅五尊雕像入口（全运行期解锁，不改写主线存档）</b>", opts);
            GUILayout.Label("  • <b>第一试炼</b>：原版塞利姆试炼（已混入隐藏房 ArenaF1 与 18 条实证有效回声）。", opts);
            GUILayout.Label("  • <b>第二试炼</b>：持久解锁与关底 Boss 背誓人完整修复。", opts);
            GUILayout.Label("  • <b>第三试炼</b>：7 房双怪搭配，14 种恢复敌人（内置固定修复）。", opts);
            GUILayout.Label("  • <b>第四试炼</b>：直通背誓人 BossRush 专场与奖励房。", opts);
            GUILayout.Label($"  • <b>第五试炼（BossHorde 7-Boss 车轮战）</b>：{(FifthTrialEntry.Enabled ? "已解锁第五尊雕像" : "已关闭")}；第 7 波背誓人已联动 Boss 血条/中文名/属性修复，并带可重复游玩保护。", opts);
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ T-050 隐藏内容恢复状态</b>", opts);
            GUILayout.Label($"  • <b>隐藏竞技场房 (infiniteDungeonArenaF1)</b>：{(cfg.EnableArenaF1 ? "已启用（FloorType 0 -> 2 Arena）" : "未启用")}", opts);
            GUILayout.Label($"  • <b>13 条实证真逻辑 Weight=0 战斗/复活回声</b>：{(cfg.EnableHiddenBoons ? "已恢复权重" : "未启用")}（严格屏蔽 15 条 NYI/POC 空壳与不安全跳房回声）", opts);
            GUILayout.Label($"  • <b>5 条安全边界 SkipRooms 跳层回声</b>：{(cfg.EnableSkipFloorBoons ? "已恢复权重" : "未启用")}", opts);
            GUILayout.Space(8f);

            KeepersCouncilRuntime.CaptureHeroFromMainThread();
            var snap = KeepersCouncilRuntime.CurrentSnapshot;
            GUILayout.Label("<b>■ [T-072 LIVE] 守誓者三人议会协同 Boss 战（UpdateKeepers, BossBattleType=110）</b>", opts);
            GUILayout.Label($"  • <b>模式门控</b>：配置={(cfg.EnableKeepersCoordinator ? "开" : "关")} | 挖掘模式={(snap.ExcavationReady ? "就绪" : "未就绪")} | 会话={(snap.IsOffline ? "单机离线" : "在线/未入局")} | 协同器资产={(snap.CoordinatorAssetReady ? "已就绪" : "待入局")}", opts);
            GUILayout.Label($"  • <b>遭遇状态</b>：{snap.State} | 协同阶段=Phase {snap.CoordinatorPhase} | {snap.StatusMessage}", opts);

            GUILayout.BeginHorizontal(opts);
            if (GUILayout.Button("召唤守誓者三人议会（3-Boss 协同战）", opts))
                KeepersCouncilRuntime.RequestSummon();
            if (GUILayout.Button("解散当前议会", opts))
                KeepersCouncilRuntime.RequestDismiss();
            GUILayout.EndHorizontal();

            if (snap.Members != null && snap.Members.Length > 0)
            {
                for (int i = 0; i < snap.Members.Length; ++i)
                {
                    var m = snap.Members[i];
                    string hpText = m.Alive
                        ? $"{m.CurrentHp.ToString("0", CultureInfo.InvariantCulture)} / {m.MaxHp.ToString("0", CultureInfo.InvariantCulture)}"
                        : "已击败";
                    GUILayout.Label($"    - {m.DisplayName} (PureId={m.PureId})：{hpText}", opts);
                }
            }
            GUILayout.Space(6f);

            GUILayout.Label($"  • <color=#B8B2A6>悬赏精英「冥使 (ReaperHammer)」与「血红 (TheRedKnife)」</color>：已在「悬赏·舒适度·Willem」标签页实装为独立悬赏遭遇（试炼内未注入）。", opts);
        }
    }
}
