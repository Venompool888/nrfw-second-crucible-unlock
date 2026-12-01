using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace BossRematch
{
    /// <summary>
    /// Ctrl+F8 IMGUI panel for toggling overworld Boss rematches, triggering in-place resets,
    /// and inspecting/toggling Module B (deleted Boss moves) and Module C (enemy grabs).
    /// Uses Win32 GetAsyncKeyState edge detection to avoid extra Unity Input module dependencies.
    /// </summary>
    internal sealed class RematchUi
    {
        private const int VkControl = 0x11;
        private const int VkF8 = 0x77;

        private readonly BossRematchConfig _config;
        private readonly string _buildStamp;
        private bool _visible;
        private bool _hotkeyHeld;
        private Vector2 _scroll = Vector2.zero;
        private string _statusBanner = "";

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        public RematchUi(BossRematchConfig config, string buildStamp)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _buildStamp = buildStamp ?? BossRematchPolicy.Version;
        }

        public void PollHotkey()
        {
            bool ctrl = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
            bool f8 = (GetAsyncKeyState(VkF8) & 0x8000) != 0;
            bool chord = ctrl && f8;
            if (chord && !_hotkeyHeld)
            {
                _visible = !_visible;
                BossRematchLog.Write("[ui] panel toggled visible=" + _visible);
            }
            _hotkeyHeld = chord;
        }

        public void Draw()
        {
            if (!_visible) return;

            float width = Math.Min(640f, Screen.width - 40f);
            float height = Math.Min(680f, Screen.height - 40f);
            Rect box = new Rect(20f, 20f, width, height);

            GUI.Box(box, "NRFW Boss Rematch (" + _buildStamp + ")  [Ctrl+F8 关闭]");

            Rect inner = new Rect(box.x + 12f, box.y + 28f, box.width - 24f, box.height - 40f);
            GUILayout.BeginArea(inner);

            string spText = BossRematchRuntime.IsMultiplayerBlockedNow
                ? "多人联机检测到：运行期重战已自动停用（防失步保护）"
                : BossRematchRuntime.IsSinglePlayerAllowedNow
                    ? "单机模式已确认 | 已加载 Boss 战区: " + BossRematchRuntime.LoadedDirectorCount
                    : "等待进入单机世界帧验证...";
            GUILayout.Label(spText);
            if (!string.IsNullOrEmpty(_statusBanner))
                GUILayout.Label("提示: " + _statusBanner);

            GUILayout.Space(6f);

            // Global auto-rematch row
            GUILayout.BeginHorizontal();
            bool autoAll = _config.AutoRematchAll.Value;
            bool nextAutoAll = GUILayout.Toggle(autoAll, " 自动重战全部大世界 Boss（冷却 " +
                BossRematchPolicy.ClampCooldownSeconds(_config.RematchCooldownSeconds.Value) + "s，不改动主线存档）");
            if (nextAutoAll != autoAll)
            {
                _config.SetAutoRematchAll(nextAutoAll);
                _statusBanner = nextAutoAll ? "已开启全部大世界 Boss 自动重战" : "已关闭全局自动重战";
            }
            if (GUILayout.Button("重置全部已加载战区", GUILayout.Width(150f)))
            {
                int n = BossRematchRuntime.RequestManualResetAllLoaded(force: true);
                _statusBanner = n > 0 ? "已排入原地重置战区数: " + n : "当前未检测到已加载的 Boss 战区或非单机";
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            _scroll = GUILayout.BeginScrollView(_scroll);

            GUILayout.Label("=== 模块 A：大世界主线 Boss 原地重战（10 位） ===");
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-5);
            foreach (var boss in BossRematchPolicy.OverworldBosses)
            {
                var st = BossRematchRuntime.GetStatus(boss.Key);
                bool loaded = st != null && (st.DirectorLoaded || st.SpawnerLoaded) && st.LastSeenUtc >= cutoff;
                string stateText = !loaded ? "未加载" : FormatState(st.BattleState);

                GUILayout.BeginHorizontal();
                bool cur = _config.IsBossToggleOn(boss.Key);
                bool next = GUILayout.Toggle(cur, " " + boss.DisplayName + " [" + stateText + "]");
                if (next != cur)
                {
                    _config.SetBossToggle(boss.Key, next);
                    _statusBanner = boss.DisplayName + (next ? " 已开启重战" : " 已关闭重战");
                }

                if (GUILayout.Button("原地重置", GUILayout.Width(84f)))
                {
                    bool ok = BossRematchRuntime.RequestManualReset(boss.Key, force: false);
                    _statusBanner = ok ? "已请求原地重置: " + boss.DisplayName : "重置请求未接受（需单机模式）";
                }
                if (GUILayout.Button("强制刷新", GUILayout.Width(84f)))
                {
                    bool ok = BossRematchRuntime.RequestManualReset(boss.Key, force: true);
                    _statusBanner = ok ? "已请求强制刷新: " + boss.DisplayName : "强制刷新未接受（需单机模式）";
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(10f);
            GUILayout.Label("=== 模块 B：删减 Boss 招式恢复（已注入 " + MoveInjectionRuntime.LastInjectedBossMoves + " 条，修改后重进世界生效） ===");
            foreach (BossMoveGroup grp in Enum.GetValues(typeof(BossMoveGroup)))
            {
                bool cur = _config.IsMoveGroupEnabled(grp);
                bool next = GUILayout.Toggle(cur, " " + BossRematchPolicy.MoveGroupDisplayName(grp));
                if (next != cur)
                {
                    _config.SetMoveGroupEnabled(grp, next);
                    _statusBanner = BossRematchPolicy.MoveGroupDisplayName(grp) + " 招式开关已保存（重进世界生效）";
                }
            }

            GUILayout.Space(8f);
            GUILayout.Label("=== 模块 C：零引用怪物抓取处决（已注入 " + MoveInjectionRuntime.LastInjectedEnemyGrabs + " 条，修改后重进世界生效） ===");
            bool grabs = _config.EnableEnemyGrabs.Value;
            bool nextGrabs = GUILayout.Toggle(grabs, " 启用自爆怪 / 长戟审判者 / 死潮弯刀抓取处决 (enable_enemy_grabs)");
            if (nextGrabs != grabs)
            {
                _config.SetEnemyGrabsEnabled(nextGrabs);
                _statusBanner = "enable_enemy_grabs=" + nextGrabs + "（重进世界生效）";
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private static string FormatState(int state) => state switch
        {
            BossRematchPolicy.BossStateUnavailable => "不可用/已击败",
            BossRematchPolicy.BossStateInactive => "待战",
            BossRematchPolicy.BossStatePending => "战斗中",
            BossRematchPolicy.BossStateReseting => "重置中",
            BossRematchPolicy.BossStateDefeated => "已击败",
            _ => "状态" + state,
        };
    }
}
