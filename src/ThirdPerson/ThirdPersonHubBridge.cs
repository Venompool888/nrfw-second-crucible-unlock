using System;
using System.Globalization;
using MelonLoader;
using UnityEngine;
using Il2CppMoon.Forsaken;

namespace ThirdPerson
{
    public sealed partial class ThirdPersonMod
    {
        private static string _hubBanner = "";

        internal static string BuildHubStatusSummary()
        {
            if (!_enabled || !_settings.Enabled) return "未启用";
            string mode = _trackedThirdPerson ? "越肩第三人称中" : "默认俯视角";
            return $"{mode} | 快捷键 {_settings.ToggleKeyName} | 距离 {FormatFloat(_settings.Distance)}m | 肩偏 {FormatFloat(_settings.RightShoulderOffset)} | FOV {FormatFloat(_settings.Fov)}";
        }

        internal static bool TryToggleFromHub()
        {
            if (!_enabled || !_settings.Enabled)
            {
                _hubBanner = "插件未启用";
                return false;
            }
            try
            {
                PlayerCamera camera = FindLocalPlayerCamera();
                ToggleSafetyContext ctx = CaptureSafetyContext(camera);
                bool ok = ExecuteCameraToggle(camera, ctx, "hub", out string msg);
                _hubBanner = msg;
                return ok;
            }
            catch (Exception e)
            {
                _hubBanner = "切换失败：" + e.GetType().Name + ": " + e.Message;
                RecordRuntimeError("HubToggle", e);
                return false;
            }
        }

        private static void ApplyLiveSettings(
            float distance,
            float heightOffset,
            float lookAtHeight,
            float rightShoulderOffset,
            float fov,
            float mouseSensitivity,
            bool disableCurvedWorld,
            bool disableDof,
            bool disableFaderGroups)
        {
            _settings = ThirdPersonPolicy.NormalizeSettings(
                _settings.Enabled,
                _settings.ToggleKeyName,
                distance,
                heightOffset,
                lookAtHeight,
                rightShoulderOffset,
                fov,
                mouseSensitivity,
                disableCurvedWorld,
                disableDof,
                disableFaderGroups);

            try
            {
                PlayerCamera camera = FindLocalPlayerCamera();
                if (camera != null && camera.ThirdPersonConfig != null)
                {
                    ApplyProfileToConfig(camera.ThirdPersonConfig, _settings, isFreshRuntime: false);
                }
                else if (_runtimeConfig != null)
                {
                    ApplyProfileToConfig(_runtimeConfig, _settings, isFreshRuntime: false);
                }
            }
            catch (Exception e)
            {
                RecordRuntimeError("ApplyLiveSettings", e);
            }
        }

        private static void SaveLiveSettingsToPreferences()
        {
            if (_self == null) return;
            _self._prefDistance.Value = _settings.Distance;
            _self._prefHeightOffset.Value = _settings.HeightOffset;
            _self._prefLookAtHeight.Value = _settings.LookAtHeight;
            _self._prefRightShoulderOffset.Value = _settings.RightShoulderOffset;
            _self._prefFov.Value = _settings.Fov;
            _self._prefMouseSensitivity.Value = _settings.MouseSensitivity;
            _self._prefDisableCurvedWorld.Value = _settings.DisableCurvedWorld;
            _self._prefDisableDof.Value = _settings.DisableDof;
            _self._prefDisableFaderGroups.Value = _settings.DisableFaderGroups;
            MelonPreferences.Save();
            _hubBanner = "已保存当前第三人称参数到 MelonPreferences.cfg";
        }

        internal static void DrawHubPanel(float contentWidth)
        {
            var opts = Array.Empty<GUILayoutOption>();
            GUILayout.Label("<b>官方越肩第三人称视角 (T-044 · 实时调参)</b>", opts);
            GUILayout.Label("状态：" + BuildHubStatusSummary(), opts);
            if (!string.IsNullOrEmpty(_hubBanner))
                GUILayout.Label("提示：" + _hubBanner, opts);
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal(opts);
            if (GUILayout.Button(_trackedThirdPerson ? "切换回默认俯视角 (" + _settings.ToggleKeyName + ")" : "进入越肩第三人称 (" + _settings.ToggleKeyName + ")", GUILayout.Width(220f)))
                TryToggleFromHub();
            if (GUILayout.Button("保存当前参数", GUILayout.Width(120f)))
                SaveLiveSettingsToPreferences();
            if (GUILayout.Button("恢复默认参数", GUILayout.Width(120f)))
            {
                ApplyLiveSettings(
                    ThirdPersonPolicy.DefaultDistance,
                    ThirdPersonPolicy.DefaultHeightOffset,
                    ThirdPersonPolicy.DefaultLookAtHeight,
                    ThirdPersonPolicy.DefaultRightShoulderOffset,
                    ThirdPersonPolicy.DefaultFov,
                    ThirdPersonPolicy.DefaultMouseSensitivity,
                    true, true, true);
                _hubBanner = "已恢复推荐越肩参数（实时生效）";
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            float dist = _settings.Distance;
            float height = _settings.HeightOffset;
            float lookAt = _settings.LookAtHeight;
            float shoulder = _settings.RightShoulderOffset;
            float fov = _settings.Fov;
            float sens = _settings.MouseSensitivity;
            bool noCurve = _settings.DisableCurvedWorld;
            bool noDof = _settings.DisableDof;
            bool noFader = _settings.DisableFaderGroups;

            bool changed = false;

            changed |= DrawAdjustRow("相机距离", ref dist, 0.25f, ThirdPersonPolicy.MinDistanceLimit, ThirdPersonPolicy.MaxDistanceLimit, "m");
            changed |= DrawAdjustRow("机位高度", ref height, 0.1f, ThirdPersonPolicy.MinHeightOffsetLimit, ThirdPersonPolicy.MaxHeightOffsetLimit, "m");
            changed |= DrawAdjustRow("注视高度", ref lookAt, 0.1f, ThirdPersonPolicy.MinLookAtHeightLimit, ThirdPersonPolicy.MaxLookAtHeightLimit, "m");
            changed |= DrawAdjustRow("肩部偏移", ref shoulder, 0.15f, ThirdPersonPolicy.MinShoulderOffsetLimit, ThirdPersonPolicy.MaxShoulderOffsetLimit, "m");

            GUILayout.BeginHorizontal(opts);
            GUILayout.Label("快速换肩：", GUILayout.Width(90f));
            if (GUILayout.Button("左肩 (-0.55)", GUILayout.Width(95f))) { shoulder = -0.55f; changed = true; }
            if (GUILayout.Button("居中 (0.0)", GUILayout.Width(95f))) { shoulder = 0f; changed = true; }
            if (GUILayout.Button("右肩 (+0.55)", GUILayout.Width(95f))) { shoulder = 0.55f; changed = true; }
            GUILayout.EndHorizontal();

            changed |= DrawAdjustRow("视场角 FOV", ref fov, 2.5f, ThirdPersonPolicy.MinFovLimit, ThirdPersonPolicy.MaxFovLimit, "°");
            changed |= DrawAdjustRow("鼠标灵敏度", ref sens, 0.25f, ThirdPersonPolicy.MinMouseSensitivityLimit, ThirdPersonPolicy.MaxMouseSensitivityLimit, "");

            GUILayout.Space(4f);
            bool nextCurve = GUILayout.Toggle(noCurve, " 第三人称下自动关闭曲面世界畸变 (DisableCurvedWorld)", opts);
            bool nextDof = GUILayout.Toggle(noDof, " 第三人称下自动关闭景深模糊 (DisableDOF)", opts);
            bool nextFader = GUILayout.Toggle(noFader, " 第三人称下自动关闭俯视遮挡淡出 (DisableFaderGroups)", opts);
            if (nextCurve != noCurve || nextDof != noDof || nextFader != noFader)
            {
                noCurve = nextCurve; noDof = nextDof; noFader = nextFader;
                changed = true;
            }

            if (changed)
            {
                ApplyLiveSettings(dist, height, lookAt, shoulder, fov, sens, noCurve, noDof, noFader);
                _hubBanner = "参数已实时更新（点击「保存当前参数」持久化）";
            }

            GUILayout.Space(4f);
            GUILayout.Label("快捷键说明：仅单独按下 <b>" + _settings.ToggleKeyName + "</b> 时触发（已屏蔽 Ctrl/Alt/Shift 组合键，不与随从面板冲突）。", opts);
        }

        private static bool DrawAdjustRow(string label, ref float value, float step, float min, float max, string unit)
        {
            bool changed = false;
            GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
            GUILayout.Label($"{label}：{value.ToString("0.##", CultureInfo.InvariantCulture)}{unit}", GUILayout.Width(140f));
            if (GUILayout.Button("-", GUILayout.Width(32f))) { value = MathF.Max(min, value - step); changed = true; }
            float slid = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(190f));
            if (MathF.Abs(slid - value) > 0.005f) { value = slid; changed = true; }
            if (GUILayout.Button("+", GUILayout.Width(32f))) { value = MathF.Min(max, value + step); changed = true; }
            GUILayout.EndHorizontal();
            return changed;
        }
    }

    public static class ExcavationHubBridge
    {
        public static bool HubControlled { get; set; }
        public static string Category => "sandbox_world";
        public static string TabId => "third_person";
        public static string TabTitle => "越肩第三人称视角";
        public static string StatusBadge => "LIVE";
        public static int SortOrder => 20;

        public static string GetStatusSummary() => ThirdPersonMod.BuildHubStatusSummary();
        public static void DrawHubContent(float contentWidth) => ThirdPersonMod.DrawHubPanel(contentWidth);

        public static bool TryExecuteAction(string actionId, string arg)
        {
            if (string.Equals(actionId, "toggle", StringComparison.OrdinalIgnoreCase))
                return ThirdPersonMod.TryToggleFromHub();
            return false;
        }
    }
}
