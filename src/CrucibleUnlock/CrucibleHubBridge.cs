using System;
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
            string boons = (cfg.EnableHiddenBoons ? "13真逻辑" : "0") + "+" + (cfg.EnableSkipFloorBoons ? "5跳层" : "0");
            return $"试炼 1–5 雕像就绪 | {fifth} | {arena} | 隐藏回声={boons}";
        }

        public static void DrawHubContent(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            var cfg = CrucibleExpansionRuntime.Config;

            GUILayout.Label("<b>塞利姆试炼全解锁与 T-050 扩展 (CrucibleUnlock 0.11.0-combo.20261203-1)</b>", opts);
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
            GUILayout.Space(6f);

            GUILayout.Label("<b>■ [考古/占位] 未接入实机遭遇战的系统原型（默认关闭，仅元数据核验）</b>", opts);
            GUILayout.Label($"  • <color=#B8B2A6>[考古/占位] 守誓者 3-Boss 协同器 (KeepersBossAiCoordinatorData, BossBattleType=110)</color>：配置={cfg.EnableKeepersCoordinator}。仅用于动态构造与依赖校验，当前未绑定至任何试炼房间。", opts);
            GUILayout.Label($"  • <color=#B8B2A6>[考古/占位] 悬赏精英「冥使 (ReaperHammer)」与「血红 (TheRedKnife)」</color>：配置={cfg.EnableBountyElitesExpansion}。已核验 QDB 资产完整，试炼内未注入刷怪（实机遭遇请前往「悬赏与威廉」标签页）。", opts);
        }
    }
}
