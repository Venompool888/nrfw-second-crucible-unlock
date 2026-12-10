using System;
using System.Collections.Generic;
using MelonLoader;

namespace EnemyMoves
{
    internal sealed class EnemyMovesConfig
    {
        private readonly Dictionary<EnemyMoveGroup, MelonPreferences_Entry<bool>> _moveGroupEntries = new();

        public MelonPreferences_Entry<bool> Enabled { get; }
        public MelonPreferences_Entry<string> CoopSync { get; }
        public MelonPreferences_Entry<bool> EnableEnemyGrabs { get; }

        public EnemyMovesConfig()
        {
            var category = MelonPreferences.CreateCategory("NRFWEnemyMoves", "NRFW Enemy Moves");

            Enabled = category.CreateEntry(
                "enabled",
                true,
                "启用删减敌人招式与抓取恢复",
                "总开关：是否在世界初始化前注入经完整度审计的 Boss 删减招式与怪物抓取处决（修改后重进世界生效）。");

            CoopSync = category.CreateEntry(
                "coop_sync",
                EnemyMovesPolicy.DefaultCoopMode,
                "联机安全模式 (auto / on / off)",
                "auto = 仅在离线单机生效，切入联机自动还原；on = 始终安全跳过；off = 联机也强制注入（需全员同步相同配置）。");

            foreach (EnemyMoveGroup group in Enum.GetValues(typeof(EnemyMoveGroup)))
            {
                _moveGroupEntries[group] = category.CreateEntry(
                    EnemyMovesPolicy.MoveGroupPreferenceKey(group),
                    true,
                    "删减招式恢复：" + EnemyMovesPolicy.MoveGroupDisplayName(group),
                    "在 InitializeContentSystem.OnInit 注入经完整度审计的删减 Boss 招式（修改后重进世界生效）。");
            }

            EnableEnemyGrabs = category.CreateEntry(
                "enable_enemy_grabs",
                true,
                "恢复 3 条零引用怪物抓取处决",
                "恢复自爆怪抱人自爆、审判者长戟抓取、死潮弯刀冲刺抓取（修改后重进世界生效）。");
        }

        public bool IsMoveGroupEnabled(EnemyMoveGroup group)
            => _moveGroupEntries.TryGetValue(group, out var entry) && entry.Value;

        public IReadOnlyDictionary<EnemyMoveGroup, bool> SnapshotGroups()
        {
            var dict = new Dictionary<EnemyMoveGroup, bool>(_moveGroupEntries.Count);
            foreach (var kv in _moveGroupEntries)
                dict[kv.Key] = kv.Value.Value;
            return dict;
        }
    }
}
