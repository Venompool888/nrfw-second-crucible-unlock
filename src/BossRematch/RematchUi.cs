using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BossRematch
{
    /// <summary>
    /// Ctrl+F8 standalone IMGUI panel (suppressed automatically when ExcavationHubBridge.HubControlled == true)
    /// and shared Hub content renderer for overworld Boss rematches, deleted Boss moves, and enemy grabs.
    /// Uses reflection-loaded OS CJK font fallback for standalone mode and avoids all stripped GUIStyle setters.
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

        private bool _cjkFontAttempted;
        private UnityEngine.Object _cjkFont;
        private PropertyInfo _skinFontProp;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        public RematchUi(BossRematchConfig config, string buildStamp)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _buildStamp = buildStamp ?? BossRematchPolicy.Version;
        }

        public void PollHotkey()
        {
            if (ExcavationHubBridge.HubControlled)
            {
                _visible = false;
                _hotkeyHeld = false;
                return;
            }
            if (!Application.isFocused)
            {
                _hotkeyHeld = false;
                return;
            }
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
            if (ExcavationHubBridge.HubControlled || !_visible) return;

            EnsureStandaloneCjkFont();
            object prevFont = null;
            bool swappedFont = false;
            try
            {
                if (_cjkFont != null && _skinFontProp != null && GUI.skin != null)
                {
                    prevFont = _skinFontProp.GetValue(GUI.skin);
                    _skinFontProp.SetValue(GUI.skin, _cjkFont);
                    swappedFont = true;
                }

                float width = Math.Min(640f, Screen.width - 40f);
                float height = Math.Min(680f, Screen.height - 40f);
                Rect box = new Rect(20f, 20f, width, height);

                GUI.Box(box, "NRFW Boss Rematch (" + _buildStamp + ")  [Ctrl+F8 关闭]");

                Rect inner = new Rect(box.x + 12f, box.y + 28f, box.width - 24f, box.height - 40f);
                GUILayout.BeginArea(inner);
                DrawBody(inner.width, inHub: false);
                GUILayout.EndArea();
            }
            finally
            {
                if (swappedFont && _skinFontProp != null && GUI.skin != null)
                {
                    try { _skinFontProp.SetValue(GUI.skin, prevFont); } catch { }
                }
            }
        }

        public void DrawBody(float contentWidth, bool inHub)
        {
            var opts = Array.Empty<GUILayoutOption>();
            string spText = BossRematchRuntime.IsMultiplayerBlockedNow
                ? "多人联机检测到：运行期重战已自动停用（防失步保护）"
                : BossRematchRuntime.IsSinglePlayerAllowedNow
                    ? "单机模式已确认 | 已加载 Boss 战区: " + BossRematchRuntime.LoadedDirectorCount
                    : "等待进入单机世界帧验证...";
            GUILayout.Label(spText, opts);
            if (!string.IsNullOrEmpty(_statusBanner))
                GUILayout.Label("提示: " + _statusBanner, opts);

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal(opts);
            bool autoAll = _config.AutoRematchAll.Value;
            bool nextAutoAll = GUILayout.Toggle(autoAll, " 自动重战全部大世界 Boss（冷却 " +
                BossRematchPolicy.ClampCooldownSeconds(_config.RematchCooldownSeconds.Value) + "s，不改动主线存档）", opts);
            if (nextAutoAll != autoAll)
            {
                _config.SetAutoRematchAll(nextAutoAll);
                _statusBanner = nextAutoAll ? "已开启全部大世界 Boss 自动重战" : "已关闭全局自动重战";
            }
            if (GUILayout.Button("重置全部已加载战区", GUILayout.Width(150f)))
            {
                int n = BossRematchRuntime.RequestManualResetAllLoaded(force: true);
                _statusBanner = n > 0 ? "已排入原地重置战区数: " + n : "当前未检测到已加载的 Boss 战区或非单机（可先勾选自动重战再靠近战区）";
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            if (!inHub) _scroll = GUILayout.BeginScrollView(_scroll, opts);

            GUILayout.Label("<b>=== 模块 A：大世界主线 Boss 原地重战（10 位 · 靠近战区或开启自动重战后生效） ===</b>", opts);
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-5);
            foreach (var boss in BossRematchPolicy.OverworldBosses)
            {
                var st = BossRematchRuntime.GetStatus(boss.Key);
                bool loaded = st != null && (st.DirectorLoaded || st.SpawnerLoaded) && st.LastSeenUtc >= cutoff;
                string stateText = !loaded ? "未加载" : FormatState(st.BattleState);

                GUILayout.BeginHorizontal(opts);
                bool cur = _config.IsBossToggleOn(boss.Key);
                bool next = GUILayout.Toggle(cur, " " + boss.DisplayName + " [" + stateText + "]", opts);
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
            GUILayout.Label("<b>=== 模块 B：删减 Boss 招式恢复（已注入 " + MoveInjectionRuntime.LastInjectedBossMoves + " 条，修改开关后重启游戏生效） ===</b>", opts);
            foreach (BossMoveGroup grp in Enum.GetValues(typeof(BossMoveGroup)))
            {
                bool cur = _config.IsMoveGroupEnabled(grp);
                bool next = GUILayout.Toggle(cur, " " + BossRematchPolicy.MoveGroupDisplayName(grp), opts);
                if (next != cur)
                {
                    _config.SetMoveGroupEnabled(grp, next);
                    _statusBanner = BossRematchPolicy.MoveGroupDisplayName(grp) + " 招式开关已保存（重启游戏生效）";
                }
            }

            GUILayout.Space(8f);
            GUILayout.Label("<b>=== 模块 C：零引用怪物抓取处决（已注入 " + MoveInjectionRuntime.LastInjectedEnemyGrabs + " 条，修改开关后重启游戏生效） ===</b>", opts);
            bool grabs = _config.EnableEnemyGrabs.Value;
            bool nextGrabs = GUILayout.Toggle(grabs, " 启用自爆怪 / 长戟审判者 / 死潮弯刀抓取处决 (enable_enemy_grabs)", opts);
            if (nextGrabs != grabs)
            {
                _config.SetEnemyGrabsEnabled(nextGrabs);
                _statusBanner = "enable_enemy_grabs=" + nextGrabs + "（重启游戏生效）";
            }

            if (!inHub) GUILayout.EndScrollView();
        }

        private void EnsureStandaloneCjkFont()
        {
            if (_cjkFontAttempted) return;
            _cjkFontAttempted = true;
            try
            {
                var fontType = Type.GetType("UnityEngine.Font, UnityEngine.TextRenderingModule");
                if (fontType == null) return;
                var factory = fontType.GetMethod(
                    "CreateDynamicFontFromOSFont",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(Il2CppStringArray), typeof(int) },
                    null);
                if (factory == null) return;
                var names = new Il2CppStringArray(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI" });
                var created = factory.Invoke(null, new object[] { names, 14 }) as UnityEngine.Object;
                if (created != null)
                {
                    created.hideFlags = HideFlags.DontSave;
                    _cjkFont = created;
                    _skinFontProp = typeof(GUISkin).GetProperty("font", BindingFlags.Public | BindingFlags.Instance);
                }
            }
            catch
            {
                _cjkFont = null;
            }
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
