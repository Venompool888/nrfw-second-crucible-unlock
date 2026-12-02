using System;
using System.Globalization;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace SandboxTools
{
    public sealed partial class SandboxToolsMod
    {
        private static Rect _windowRect = new Rect(20f, 20f, 380f, 520f);
        private static SandboxTab _activeTab = SandboxTab.CinemaAndCamera;
        private static Vector2 _scenicScrollPos = Vector2.zero;
        private static object _cjkFont;
        private static bool _cjkFontAttempted;
        private static PropertyInfo _skinFontProp;

        private static void EnsureStandaloneCjkFont()
        {
            if (!_cjkFontAttempted)
            {
                _cjkFontAttempted = true;
                try
                {
                    var fontType = Type.GetType("UnityEngine.Font, UnityEngine.TextRenderingModule", false);
                    var createArr = fontType?.GetMethod(
                        "CreateDynamicFontFromOSFont",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Il2CppStringArray), typeof(int) },
                        null);
                    if (createArr != null)
                    {
                        var names = new Il2CppStringArray(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI" });
                        _cjkFont = createArr.Invoke(null, new object[] { names, 14 });
                        if (_cjkFont is UnityEngine.Object uo)
                            uo.hideFlags = HideFlags.DontSave;
                    }
                    _skinFontProp = typeof(GUISkin).GetProperty("font", BindingFlags.Public | BindingFlags.Instance);
                }
                catch { }
            }

            if (_cjkFont != null && _skinFontProp != null && GUI.skin != null)
            {
                try
                {
                    if (!ReferenceEquals(_skinFontProp.GetValue(GUI.skin), _cjkFont))
                        _skinFontProp.SetValue(GUI.skin, _cjkFont);
                }
                catch { }
            }
        }

        private static void DrawSandboxWindow()
        {
            EnsureStandaloneCjkFont();

            // Keep panel inside current screen bounds.
            _windowRect.width = MathF.Min(380f, Screen.width);
            _windowRect.height = MathF.Min(520f, Screen.height);
            float maxX = MathF.Max(0f, Screen.width - _windowRect.width);
            float maxY = MathF.Max(0f, Screen.height - _windowRect.height);
            _windowRect.x = System.Math.Clamp(_windowRect.x, 0f, maxX);
            _windowRect.y = System.Math.Clamp(_windowRect.y, 0f, maxY);

            GUI.Box(_windowRect, "NRFW 沙盒录片工具箱 " + SandboxToolsPolicy.Version + "  [F10 面板 | F11 拍照]");

            var inner = new Rect(_windowRect.x + 10f, _windowRect.y + 24f, _windowRect.width - 20f, _windowRect.height - 34f);
            GUILayout.BeginArea(inner);
            DrawHubContentInternal(isEmbedded: false);

            GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
            if (GUILayout.Button("移动面板→右", Array.Empty<GUILayoutOption>()))
                _windowRect.x = MathF.Max(20f, Screen.width - _windowRect.width - 20f);
            if (GUILayout.Button("移动面板←左", Array.Empty<GUILayoutOption>()))
                _windowRect.x = 20f;
            if (GUILayout.Button("关闭面板 (F10)", Array.Empty<GUILayoutOption>()))
                TogglePanel();
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        internal static void DrawHubContentInternal(bool isEmbedded)
        {
            if (isEmbedded) _lastEmbeddedFrame = Time.frameCount;
            // Top tab bar
            GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
            if (GUILayout.Button(_activeTab == SandboxTab.CinemaAndCamera ? "[录片/镜头]" : "录片/镜头", Array.Empty<GUILayoutOption>()))
                _activeTab = SandboxTab.CinemaAndCamera;
            if (GUILayout.Button(_activeTab == SandboxTab.ScenicTeleport ? "[隐藏景点]" : "隐藏景点", Array.Empty<GUILayoutOption>()))
                _activeTab = SandboxTab.ScenicTeleport;
            if (GUILayout.Button(_activeTab == SandboxTab.DummiesAndSpawner ? "[木桩/刷怪]" : "木桩/刷怪", Array.Empty<GUILayoutOption>()))
                _activeTab = SandboxTab.DummiesAndSpawner;
            GUILayout.EndHorizontal();

            GUILayout.Label("会话：" + _sessionModeSnapshot + " | 坐标：" + _heroPosSummarySnapshot, Array.Empty<GUILayoutOption>());

            switch (_activeTab)
            {
                case SandboxTab.CinemaAndCamera:
                    DrawCinemaAndCameraTab();
                    break;
                case SandboxTab.ScenicTeleport:
                    DrawScenicTeleportTab(isEmbedded);
                    break;
                case SandboxTab.DummiesAndSpawner:
                    DrawDummiesAndSpawnerTab();
                    break;
            }

            GUILayout.Label("状态：" + _statusBanner, Array.Empty<GUILayoutOption>());
        }

        private static void DrawCinemaAndCameraTab()
        {
            GUILayout.Label("── 官方录片与纯净拍照（FootageRecordingAPI）──", Array.Empty<GUILayoutOption>());

            if (GUILayout.Button("一键进入纯净拍照（隐藏 UI/水印/版本号，F11）", Array.Empty<GUILayoutOption>()))
            {
                SetCleanPhotoMode(true, "panel-button");
            }

            GUILayout.Label("画质预设（当前：" + _activeQualityPreset + "）：", Array.Empty<GUILayoutOption>());
            GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
            if (GUILayout.Button("1080p 中", Array.Empty<GUILayoutOption>()))
                ApplyFootageQualityPreset(FootageQualityPresetKind.Medium1080p);
            if (GUILayout.Button("1080p 极致", Array.Empty<GUILayoutOption>()))
                ApplyFootageQualityPreset(FootageQualityPresetKind.UltraQuality1080p);
            if (GUILayout.Button("4K 极致", Array.Empty<GUILayoutOption>()))
                ApplyFootageQualityPreset(FootageQualityPresetKind.UltraQuality4k);
            GUILayout.EndHorizontal();

            if (_hasSavedQualityPreset && GUILayout.Button("还原进入前画质预设", Array.Empty<GUILayoutOption>()))
            {
                ApplyFootageQualityPreset(FootageQualityPresetKind.Original);
            }

            GUILayout.Label("── 官方自由镜头（PlayerCameraMode.Debug = 3）──", Array.Empty<GUILayoutOption>());
            PlayerCamera cam = FindLocalPlayerCamera();
            string modeLabel = cam != null ? cam.Mode.ToString() : "不可用";
            if (GUILayout.Button("切换官方自由视角（当前：" + modeLabel + "）", Array.Empty<GUILayoutOption>()))
            {
                ToggleOfficialDebugCamera();
            }

            GUILayout.Label("── 慢动作时间缩放（0.05x ~ 2.00x，关面板/开菜单自动复原）──", Array.Empty<GUILayoutOption>());
            GUILayout.Label("当前倍速：" + _requestedTimeScale.ToString("0.00", CultureInfo.InvariantCulture) + "x" +
                (_timeScaleOverrideActive ? "（生效中）" : "（原速）"), Array.Empty<GUILayoutOption>());

            float nextScale = GUILayout.HorizontalSlider(
                _requestedTimeScale,
                SandboxToolsPolicy.MinTimeScale,
                SandboxToolsPolicy.MaxTimeScale,
                Array.Empty<GUILayoutOption>());
            if (MathF.Abs(nextScale - _requestedTimeScale) > 0.005f)
            {
                SetRequestedTimeScale(nextScale);
            }

            GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
            if (GUILayout.Button("0.10x", Array.Empty<GUILayoutOption>())) SetRequestedTimeScale(0.10f);
            if (GUILayout.Button("0.25x", Array.Empty<GUILayoutOption>())) SetRequestedTimeScale(0.25f);
            if (GUILayout.Button("0.50x", Array.Empty<GUILayoutOption>())) SetRequestedTimeScale(0.50f);
            if (GUILayout.Button("1.00x 复位", Array.Empty<GUILayoutOption>())) SetRequestedTimeScale(1.00f);
            if (GUILayout.Button("1.50x", Array.Empty<GUILayoutOption>())) SetRequestedTimeScale(1.50f);
            GUILayout.EndHorizontal();
        }

        private static void DrawScenicTeleportTab(bool isEmbedded)
        {
            GUILayout.Label("── 防卡死安全返回（单机实景探索）──", Array.Empty<GUILayoutOption>());
            GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
            if (GUILayout.Button("一键圣礼城安全回城", Array.Empty<GUILayoutOption>()))
            {
                EnqueueTeleportSpot(SandboxToolsPolicy.GetSafeReturnSpot());
            }
            if (GUILayout.Button(_hasOriginSnapshot ? "回到原点" : "回到原点（无记录）", Array.Empty<GUILayoutOption>()))
            {
                EnqueueTeleportOrigin();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("原点记录：" + _originSummarySnapshot, Array.Empty<GUILayoutOption>());

            GUILayout.Label("── 未开放 / 过场独占 / 白模景点清单（含建造师室内与丘陵洞穴 C）──", Array.Empty<GUILayoutOption>());
            if (!isEmbedded)
                _scenicScrollPos = GUILayout.BeginScrollView(_scenicScrollPos, Array.Empty<GUILayoutOption>());
            for (int i = 0; i < SandboxToolsPolicy.ScenicSpots.Length; i++)
            {
                ScenicSpotDefinition spot = SandboxToolsPolicy.ScenicSpots[i];
                string tag = spot.Category switch
                {
                    ScenicSpotCategory.SafeReturn => "[安全] ",
                    ScenicSpotCategory.Unreleased => "[未开放] ",
                    ScenicSpotCategory.Cutscene => "[过场] ",
                    ScenicSpotCategory.Blockout => "[白模] ",
                    _ => "",
                };
                if (GUILayout.Button(tag + spot.DisplayName, Array.Empty<GUILayoutOption>()))
                {
                    EnqueueTeleportSpot(spot);
                }
            }
            if (!isEmbedded)
                GUILayout.EndScrollView();
        }

        private static void DrawDummiesAndSpawnerTab()
        {
            GUILayout.Label("── 训练木桩场 & 隐藏调试商人（不写存档）──", Array.Empty<GUILayoutOption>());
            GUILayout.Label("当前追踪生成体：" + _trackedSpawnCountSnapshot + " / " + _settings.MaxActiveSpawns, Array.Empty<GUILayoutOption>());

            var safe = _presetSafe;
            for (int i = 0; safe != null && i < SandboxToolsPolicy.NpcPresets.Length; i++)
            {
                if (!safe[i]) continue;
                SandboxNpcPreset preset = SandboxToolsPolicy.NpcPresets[i];
                if (GUILayout.Button("前方生成：" + preset.DisplayName + " (" + preset.AssetName + ")", Array.Empty<GUILayoutOption>()))
                {
                    EnqueueSpawnPreset(preset);
                }
            }

            if (GUILayout.Button("一键清理全部已生成实体（" + _trackedSpawnCountSnapshot + "）", Array.Empty<GUILayoutOption>()))
            {
                EnqueueClearTrackedSpawns();
            }

            GUILayout.Label("── 复活官方刷怪选择器与开发菜单 ──", Array.Empty<GUILayoutOption>());
            GUILayout.Label("刷怪命令路由（enable_sandbox_spawner）：" + (_settings.EnableSandboxSpawner ? "已开启" : "已关闭"), Array.Empty<GUILayoutOption>());

            if (GUILayout.Button("打开官方刷怪选择器（EnemySelectionMenu）", Array.Empty<GUILayoutOption>()))
            {
                OpenOfficialMenu("EnemySelection");
            }
            GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
            if (GUILayout.Button("官方 DebugMenu", Array.Empty<GUILayoutOption>()))
            {
                OpenOfficialMenu("DebugMenu");
            }
            if (GUILayout.Button("官方 QuickPlayList", Array.Empty<GUILayoutOption>()))
            {
                OpenOfficialMenu("QuickPlayList");
            }
            GUILayout.EndHorizontal();
        }
    }
}
