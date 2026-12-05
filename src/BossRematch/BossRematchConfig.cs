using System;
using System.Collections.Generic;
using MelonLoader;

namespace BossRematch
{
    internal sealed class BossRematchConfig
    {
        private readonly MelonPreferences_Category _category;
        private readonly Dictionary<string, MelonPreferences_Entry<bool>> _bossRematchEntries =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<BossMoveGroup, MelonPreferences_Entry<bool>> _moveGroupEntries = new();
        internal sealed record Settings(bool Auto, int Cooldown, IReadOnlyCollection<string> Keys, int Groups, bool Grabs);
        private volatile Settings _current;
        internal Settings Current => _current;

        public MelonPreferences_Entry<bool> AutoRematchAll { get; }
        public MelonPreferences_Entry<int> RematchCooldownSeconds { get; }
        public MelonPreferences_Entry<bool> EnableEnemyGrabs { get; }

        public BossRematchConfig()
        {
            _category = MelonPreferences.CreateCategory("NRFWBossRematch", "NRFW Boss Rematch");

            AutoRematchAll = _category.CreateEntry(
                "auto_rematch_all",
                false,
                "自动重战全部大世界 Boss",
                "单机模式下自动允许全部已登记大世界 Boss 在击败冷却后原地重战；不修改主线存档进度。");

            RematchCooldownSeconds = _category.CreateEntry(
                "rematch_cooldown_seconds",
                BossRematchPolicy.DefaultCooldownSeconds,
                "自动重战冷却秒数",
                "大世界 Boss 被击败后自动重置战区前的冷却时间（3-600 秒）。");

            foreach (var boss in BossRematchPolicy.OverworldBosses)
            {
                _bossRematchEntries[boss.Key] = _category.CreateEntry(
                    "rematch_" + boss.Key,
                    false,
                    "重战开关：" + boss.DisplayName,
                    "勾选后在单机运行期放行该 Boss 战区与刷新条件，不改动主线任务进度。");
            }

            foreach (BossMoveGroup group in Enum.GetValues(typeof(BossMoveGroup)))
            {
                _moveGroupEntries[group] = _category.CreateEntry(
                    BossRematchPolicy.MoveGroupPreferenceKey(group),
                    true,
                    "删减招式恢复：" + BossRematchPolicy.MoveGroupDisplayName(group),
                    "在 InitializeContentSystem.OnInit 注入经完整度审计的删减 Boss 招式（修改后重启游戏生效）。");
            }

            EnableEnemyGrabs = _category.CreateEntry(
                "enable_enemy_grabs",
                true,
                "恢复 3 条零引用怪物抓取处决",
                "恢复自爆怪抱人自爆、审判者长戟抓取、死潮弯刀冲刺抓取（修改后重启游戏生效）。");

            RebuildEnabledBossKeysCache();
        }

        public bool IsBossToggleOn(string bossKey)
            => _bossRematchEntries.TryGetValue(bossKey, out var entry) && entry.Value;

        public void SetBossToggle(string bossKey, bool value)
        {
            if (_bossRematchEntries.TryGetValue(bossKey, out var entry) && entry.Value != value)
            {
                entry.Value = value;
                RebuildEnabledBossKeysCache();
                MelonPreferences.Save();
            }
        }

        public void SetAutoRematchAll(bool value)
        {
            if (AutoRematchAll.Value != value)
            {
                AutoRematchAll.Value = value;
                RebuildEnabledBossKeysCache();
                MelonPreferences.Save();
            }
        }

        public bool IsMoveGroupEnabled(BossMoveGroup group)
            => _moveGroupEntries.TryGetValue(group, out var entry) && entry.Value;

        public void SetMoveGroupEnabled(BossMoveGroup group, bool value)
        {
            if (_moveGroupEntries.TryGetValue(group, out var entry) && entry.Value != value)
            {
                entry.Value = value;
                RebuildEnabledBossKeysCache();
                MelonPreferences.Save();
            }
        }

        public void SetEnemyGrabsEnabled(bool value)
        {
            if (EnableEnemyGrabs.Value != value)
            {
                EnableEnemyGrabs.Value = value;
                RebuildEnabledBossKeysCache();
                MelonPreferences.Save();
            }
        }

        public IReadOnlyCollection<string> SnapshotEnabledBossKeys() => _current.Keys;

        private void RebuildEnabledBossKeysCache()
        {
            var enabled = new List<string>();
            foreach (var kv in _bossRematchEntries)
                if (kv.Value.Value) enabled.Add(kv.Key);
            int groups = 0;
            foreach (var kv in _moveGroupEntries) if (kv.Value.Value) groups |= 1 << (int)kv.Key;
            _current = new(AutoRematchAll.Value, RematchCooldownSeconds.Value, enabled.AsReadOnly(), groups, EnableEnemyGrabs.Value);
        }
    }
}
