using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace WorldEvents
{
    internal sealed class WorldEventsPanel
    {
        private const int VkShift = 0x10;
        private const int VkAlt = 0x12;

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private readonly uint _currentPid = (uint)Process.GetCurrentProcess().Id;
        private readonly HotkeyChordDetector _hotkey = new HotkeyChordDetector();
        private readonly Action _savePreferences;

        private bool _visible;
        private int _activeTab;
        private Vector2 _scrollPos;
        private string _tagInput = string.Empty;
        private bool _tagInputInitialized;
        private static bool _cjkFontChecked;
        private static object _cjkFontObject;

        public WorldEventsPanel(bool openOnStart, Action savePreferences)
        {
            _visible = openOnStart;
            _savePreferences = savePreferences;
        }

        public bool IsVisible => _visible;

        public void PollHotkey()
        {
            if (ExcavationHubBridge.HubControlled) { _hotkey.StandaloneEdge(false, false, false); return; }
            bool focused = IsGameWindowFocused();
            bool ctrlDown = (GetAsyncKeyState(WorldEventsPolicy.VkControl) & 0x8000) != 0;
            bool altDown = (GetAsyncKeyState(VkAlt) & 0x8000) != 0;
            bool shiftDown = (GetAsyncKeyState(VkShift) & 0x8000) != 0;
            bool f9Down = (GetAsyncKeyState(WorldEventsPolicy.VkF9) & 0x8000) != 0;
            if (_hotkey.StandaloneEdge(focused, ctrlDown && !altDown && !shiftDown, f9Down))
            {
                _visible = !_visible;
            }
        }

        public void OnGUI()
        {
            if (ExcavationHubBridge.HubControlled || !_visible) return;
            EnsureStandaloneCjkFont();
            var skin = GUI.skin;
            var font = _cjkFontObject == null ? null : typeof(GUISkin).GetProperty("font");
            object previous = skin == null ? null : font?.GetValue(skin);
            try
            {
                if (skin != null) font?.SetValue(skin, _cjkFontObject);
                DrawStandalone();
            }
            finally { if (skin != null) font?.SetValue(skin, previous); }
        }

        private void DrawStandalone()
        {

            Rect panelRect = new Rect(20f, 20f, 450f, 560f);
            GUI.Box(panelRect, string.Empty);

            GUILayout.BeginArea(new Rect(panelRect.x + 10f, panelRect.y + 8f, panelRect.width - 20f, panelRect.height - 16f));
            try { DrawContentInternal(standalone: true); }
            finally { GUILayout.EndArea(); }
        }

        public void DrawHubContent(float contentWidth)
        {
            DrawContentInternal(standalone: false);
        }

        private void DrawContentInternal(bool standalone)
        {
            DirectorSettings cfg = WorldEventsRuntime.Settings;
            if (!_tagInputInitialized)
            {
                _tagInput = cfg.EventSpawnTags ?? string.Empty;
                _tagInputInitialized = true;
            }

            RuntimeTelemetrySnapshot t = WorldEventsRuntime.Telemetry;

            GUILayout.BeginVertical();

            // Header
            if (standalone)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("世界导演 World Director (" + WorldEventsPolicy.Version + ")  [Ctrl+F9]");
                if (GUILayout.Button("关闭", GUILayout.Width(52f)))
                {
                    _visible = false;
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label("【世界导演 · 昼夜与天气 · 硬核微调】 " + WorldEventsPolicy.Version);
            }

            string modeBadge = !t.HasSimulation
                ? "状态: 等待进入世界"
                : (t.IsOffline ? "状态: 单机离线 (运行期覆写就绪)" : "状态: 联机会话 (安全锁已暂停覆写)");
            GUILayout.Label(modeBadge);
            GUILayout.Label($"当前: {WorldEventsPolicy.GetDifficultyLabel(t.RealmDifficulty)} | 时钟 {t.Clock24} ({WorldEventsPolicy.GetTimeOfDayLabel(t.TimeOfDayEnum)}) | {WorldEventsPolicy.GetWeatherTypeLabel(t.WeatherEnum)}");

            // Tabs
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_activeTab == 0 ? "[A: 难度与倍率]" : "A: 难度与倍率")) _activeTab = 0;
            if (GUILayout.Button(_activeTab == 1 ? "[B: 昼夜与天气]" : "B: 昼夜与天气")) _activeTab = 1;
            if (GUILayout.Button(_activeTab == 2 ? "[C: 硬核规则]" : "C: 硬核规则")) _activeTab = 2;
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            if (standalone)
            {
                _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.Height(400f));
                DrawSelectedTab(cfg, t);
                GUILayout.EndScrollView();
                GUILayout.FlexibleSpace();
            }
            else
            {
                DrawSelectedTab(cfg, t);
                GUILayout.Space(8f);
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存配置到 MelonPreferences"))
            {
                _savePreferences?.Invoke();
            }
            if (GUILayout.Button("全部恢复原版", GUILayout.Width(110f)))
            {
                WorldEventsRuntime.RequestResetAllToVanilla();
                _tagInput = string.Empty;
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private void DrawSelectedTab(DirectorSettings cfg, RuntimeTelemetrySnapshot t)
        {
            if (_activeTab == 0) DrawModuleA(cfg, t);
            else if (_activeTab == 1) DrawModuleB(cfg, t);
            else DrawModuleC(cfg);
        }

        private static void EnsureStandaloneCjkFont()
        {
            if (!_cjkFontChecked)
            {
                _cjkFontChecked = true;
                try
                {
                    var fontType = Type.GetType("UnityEngine.Font, UnityEngine.TextRenderingModule", false);
                    var createMethod = fontType?.GetMethod(
                        "CreateDynamicFontFromOSFont",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Il2CppStringArray), typeof(int) },
                        null);
                    if (createMethod != null)
                    {
                        var names = new Il2CppStringArray(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI" });
                        _cjkFontObject = createMethod.Invoke(null, new object[] { names, 14 });
                        if (_cjkFontObject is UnityEngine.Object uo)
                            uo.hideFlags = HideFlags.DontSave;
                    }
                }
                catch { }
            }

        }

        private void DrawModuleA(DirectorSettings cfg, RuntimeTelemetrySnapshot t)
        {
            GUILayout.Label("--- 世界难度 (RealmDifficulty) ---");
            bool diffOn = GUILayout.Toggle(cfg.DifficultyOverrideEnabled, "启用运行期世界难度覆写（不改档、不重开）");
            if (diffOn != cfg.DifficultyOverrideEnabled)
            {
                WorldEventsRuntime.UpdateConfig(c => c.DifficultyOverrideEnabled = diffOn);
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(cfg.RealmDifficulty == 0 ? "[决意 Easy]" : "决意 Easy"))
            {
                WorldEventsRuntime.UpdateConfig(c => { c.RealmDifficulty = 0; c.DifficultyOverrideEnabled = true; });
            }
            if (GUILayout.Button(cfg.RealmDifficulty == 1 ? "[余烬 Medium]" : "余烬 Medium"))
            {
                WorldEventsRuntime.UpdateConfig(c => { c.RealmDifficulty = 1; c.DifficultyOverrideEnabled = true; });
            }
            if (GUILayout.Button(cfg.RealmDifficulty == 2 ? "[苦难 Hard]" : "苦难 Hard"))
            {
                WorldEventsRuntime.UpdateConfig(c => { c.RealmDifficulty = 2; c.DifficultyOverrideEnabled = true; });
            }
            GUILayout.EndHorizontal();

            if (GUILayout.Button("恢复世界原版难度 (" + WorldEventsPolicy.GetDifficultyLabel(t.VanillaRealmDifficulty) + ")"))
            {
                WorldEventsRuntime.RequestRestoreVanillaDifficulty();
            }

            GUILayout.Space(8f);
            GUILayout.Label($"--- 官方活动日历倍率 (日历条目: {t.CalendarEventCount}) ---");

            GUILayout.Label($"经验倍率 XP Multiplier: {cfg.XpMultiplier:0.00}x  (已生效 {t.ExperienceScaledCount} 次)");
            float newXp = GUILayout.HorizontalSlider(cfg.XpMultiplier, WorldEventsPolicy.MinMultiplier, WorldEventsPolicy.MaxMultiplier);
            if (Math.Abs(newXp - cfg.XpMultiplier) >= 0.02f)
            {
                WorldEventsRuntime.UpdateConfig(c => c.XpMultiplier = newXp);
            }
            GUILayout.BeginHorizontal();
            DrawXpPresetButton("0.5x", 0.5f);
            DrawXpPresetButton("1.0x 原版", 1.0f);
            DrawXpPresetButton("2.0x", 2.0f);
            DrawXpPresetButton("3.0x", 3.0f);
            DrawXpPresetButton("5.0x", 5.0f);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label($"掉落数量倍率 Loot Count: {cfg.LootCountMultiplier:0.00}x  (已生效 {t.LootScaledCount} 次)");
            float newLoot = GUILayout.HorizontalSlider(cfg.LootCountMultiplier, WorldEventsPolicy.MinMultiplier, WorldEventsPolicy.MaxMultiplier);
            if (Math.Abs(newLoot - cfg.LootCountMultiplier) >= 0.02f)
            {
                WorldEventsRuntime.UpdateConfig(c => c.LootCountMultiplier = newLoot);
            }
            GUILayout.BeginHorizontal();
            DrawLootPresetButton("0.5x", 0.5f);
            DrawLootPresetButton("1.0x 原版", 1.0f);
            DrawLootPresetButton("2.0x", 2.0f);
            DrawLootPresetButton("3.0x", 3.0f);
            DrawLootPresetButton("5.0x", 5.0f);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label("[实验/高级] 活动刷怪标签 / 活动 Key（逗号分隔，空=原版）:");
            GUILayout.Label("说明: 公测 22928553 的 EventCalendarDatabase 为空表（0 条预定活动），上方经验/掉落倍率会通过 Hook 立即生效；下方标签仅为高级透传测试用。");
            _tagInput = GUILayout.TextField(_tagInput ?? string.Empty);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("应用活动标签"))
            {
                string captured = _tagInput;
                WorldEventsRuntime.UpdateConfig(c => c.EventSpawnTags = captured);
                _tagInput = WorldEventsRuntime.Settings.EventSpawnTags;
            }
            if (GUILayout.Button("清空标签", GUILayout.Width(90f)))
            {
                _tagInput = string.Empty;
                WorldEventsRuntime.UpdateConfig(c => c.EventSpawnTags = string.Empty);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawModuleB(DirectorSettings cfg, RuntimeTelemetrySnapshot t)
        {
            GUILayout.Label($"--- 昼夜时钟 (世界时钟 {t.Clock24} | 持久化时钟 {t.PersistentClock}) ---");
            GUILayout.Label($"当前时段: {WorldEventsPolicy.GetTimeOfDayLabel(t.TimeOfDayEnum)} | 当前流速: {t.TimeSpeed:0.00} | 节点: {t.RegionName}");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("黎明 Dawn")) WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dawn);
            if (GUILayout.Button("正午 Noon")) WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Noon);
            if (GUILayout.Button("黄昏 Dusk")) WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dusk);
            if (GUILayout.Button("午夜 Midnight")) WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Midnight);
            GUILayout.EndHorizontal();

            bool freeze = GUILayout.Toggle(cfg.FreezeTime, "冻结昼夜时间流动 (freeze_time)");
            if (freeze != cfg.FreezeTime)
            {
                WorldEventsRuntime.UpdateConfig(c => c.FreezeTime = freeze);
            }

            GUILayout.Label($"时间流速倍率: {cfg.TimeSpeedMultiplier:0.00}x (0=静止, 1=原版, 最高 20x)");
            float newSpeed = GUILayout.HorizontalSlider(cfg.TimeSpeedMultiplier, WorldEventsPolicy.MinTimeSpeedMultiplier, WorldEventsPolicy.MaxTimeSpeedMultiplier);
            if (Math.Abs(newSpeed - cfg.TimeSpeedMultiplier) >= 0.05f)
            {
                WorldEventsRuntime.UpdateConfig(c => c.TimeSpeedMultiplier = newSpeed);
            }
            GUILayout.BeginHorizontal();
            DrawSpeedPresetButton("0x 静止", 0.0f);
            DrawSpeedPresetButton("1x 原版", 1.0f);
            DrawSpeedPresetButton("3x", 3.0f);
            DrawSpeedPresetButton("8x", 8.0f);
            DrawSpeedPresetButton("20x", 20.0f);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            GUILayout.Label($"--- 氛围天气预设 (WeatherManager: {(t.HasWeatherManager ? "在线" : "未就绪")}) ---");
            if (GUILayout.Button("恢复区域默认 (解锁天气 + 重评估 AmbienceState)"))
            {
                WorldEventsRuntime.RequestRestoreRegionDefault();
            }

            GUILayout.Label("直接天气锁 (8 档 WeatherType + WeatherSnapshot):");
            DrawPresetGrid(cfg, WeatherPresetKind.DirectWeather);

            GUILayout.Space(4f);
            GUILayout.Label("已核实 QDB 昼夜天气预设 (11 条 TimeOfDayPresetData):");
            DrawPresetGrid(cfg, WeatherPresetKind.QdbTimeOfDayPreset);
        }

        private void DrawModuleC(DirectorSettings cfg)
        {
            GUILayout.Label("--- 模块化硬核规则微调（全部默认 false，运行期可逆）---");
            GUILayout.Label("无需开启整套硬核生存模式，自由混搭单机挑战规则：");
            GUILayout.Space(6f);

            bool deathDrop = GUILayout.Toggle(cfg.EnableDeathItemDrop, "死亡掉包 (SimulationConfig.Game.EnableDeathItemDrop)");
            if (deathDrop != cfg.EnableDeathItemDrop)
            {
                WorldEventsRuntime.UpdateConfig(c => c.EnableDeathItemDrop = deathDrop);
            }

            bool breakTools = GUILayout.Toggle(cfg.DestroyBrokenTools, "工具耐久归零销毁 (FarmableResources.DestroyBrokenTools)");
            if (breakTools != cfg.DestroyBrokenTools)
            {
                WorldEventsRuntime.UpdateConfig(c => c.DestroyBrokenTools = breakTools);
            }

            bool noHitReact = GUILayout.Toggle(cfg.DisableHitReactions, "禁用受击硬直 (MoonGameFlags.DisableHitReactions=128)");
            if (noHitReact != cfg.DisableHitReactions)
            {
                WorldEventsRuntime.UpdateConfig(c => c.DisableHitReactions = noHitReact);
            }

            bool negStamina = GUILayout.Toggle(cfg.AllowNegativeStamina, "允许负体力透支 (SimulationConfig.Stats.AllowNegativeStamina)");
            if (negStamina != cfg.AllowNegativeStamina)
            {
                WorldEventsRuntime.UpdateConfig(c => c.AllowNegativeStamina = negStamina);
            }

            GUILayout.Space(10f);
            if (GUILayout.Button("关闭全部硬核开关（恢复原版基线）"))
            {
                WorldEventsRuntime.UpdateConfig(c =>
                {
                    c.EnableDeathItemDrop = false;
                    c.DestroyBrokenTools = false;
                    c.DisableHitReactions = false;
                    c.AllowNegativeStamina = false;
                });
            }
        }

        private static void DrawXpPresetButton(string label, float value)
        {
            if (GUILayout.Button(label))
            {
                WorldEventsRuntime.UpdateConfig(c => c.XpMultiplier = value);
            }
        }

        private static void DrawLootPresetButton(string label, float value)
        {
            if (GUILayout.Button(label))
            {
                WorldEventsRuntime.UpdateConfig(c => c.LootCountMultiplier = value);
            }
        }

        private static void DrawSpeedPresetButton(string label, float value)
        {
            if (GUILayout.Button(label))
            {
                WorldEventsRuntime.UpdateConfig(c =>
                {
                    c.TimeSpeedMultiplier = value;
                    c.FreezeTime = value <= 0.0001f;
                });
            }
        }

        private static void DrawPresetGrid(DirectorSettings cfg, WeatherPresetKind kind)
        {
            int col = 0;
            for (int i = 0; i < WorldEventsPolicy.WeatherPresets.Length; i++)
            {
                WeatherPresetDefinition preset = WorldEventsPolicy.WeatherPresets[i];
                if (preset.Kind != kind) continue;

                if (col == 0) GUILayout.BeginHorizontal();
                bool active = cfg.WeatherOverrideEnabled && string.Equals(cfg.WeatherPresetId, preset.Id, StringComparison.OrdinalIgnoreCase);
                string text = active ? ("[" + preset.DisplayName + "]") : preset.DisplayName;
                if (GUILayout.Button(text))
                {
                    WorldEventsRuntime.RequestApplyWeatherPreset(preset.Id);
                }

                col++;
                if (col == 2)
                {
                    GUILayout.EndHorizontal();
                    col = 0;
                }
            }
            if (col != 0) GUILayout.EndHorizontal();
        }

        private bool IsGameWindowFocused()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == _currentPid;
        }
    }
}
