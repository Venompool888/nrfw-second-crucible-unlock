using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

[assembly: MelonInfo(typeof(SandboxTools.SandboxToolsMod), "NRFW Sandbox & Cinema Tools", SandboxTools.SandboxToolsPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace SandboxTools
{
    public sealed partial class SandboxToolsMod : MelonMod
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkMenuAlt = 0x12;

        private static SandboxToolsMod _self;
        private static HarmonyLib.Harmony _harmony;
        private static SandboxSettings _settings;

        private static readonly KeyEdgeDetector PhotoKeyEdge = new KeyEdgeDetector(SandboxToolsPolicy.DefaultHotkeyCooldownMs);
        private static readonly ConcurrentQueue<string> PendingLogLines = new();

        private static bool _enabled;
        private static string _baseDirectory = "";
        private static string _logPath = "";
        private static int _runtimeErrors;

        // Module A runtime state (main thread)
        private static bool _cleanPhotoActive;
        private static bool _hasSavedUiPreset;
        private static FootagePreset _savedUiPreset;
        private static bool _hasSavedQualityPreset;
        private static FootagePreset _savedQualityPreset;
        private static FootageQualityPresetKind _activeQualityPreset = FootageQualityPresetKind.Original;
        private static bool _debugCameraTracked;
        private static float _requestedTimeScale = SandboxToolsPolicy.DefaultTimeScale;
        private static bool _timeScaleOverrideActive;
        private static volatile string _statusBanner = "就绪（按 F11 纯净拍照）";

        // MelonPreferences
        private MelonPreferences_Entry<bool> _prefEnabled;
        private MelonPreferences_Entry<bool> _prefEnableSpawner;
        private MelonPreferences_Entry<string> _prefPanelKey;
        private MelonPreferences_Entry<string> _prefPhotoKey;
        private MelonPreferences_Entry<int> _prefMaxActiveSpawns;
        private MelonPreferences_Entry<float> _prefSpawnDistance;
        private MelonPreferences_Entry<bool> _prefCandidatePreflightOnReady;
        private MelonPreferences_Entry<bool> _prefCandidateSoloEnabled;
        private MelonPreferences_Entry<string> _prefCandidateSoloPreset;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _self = this;
            _baseDirectory = Path.GetDirectoryName(typeof(SandboxToolsMod).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(MelonEnvironment.UserDataDirectory, "NRFWSandboxTools.log");

            var category = MelonPreferences.CreateCategory(SandboxToolsPolicy.CategoryId, "NRFW Sandbox & Cinema Tools");
            _prefEnabled = category.CreateEntry("enabled", true,
                description: "Master switch for NRFW Sandbox & Cinema Tools.");
            _prefEnableSpawner = category.CreateEntry("enable_sandbox_spawner", true,
                description: "Single-player only: intercept official EnemySelectionScreen CheatPlayerCommand (SpawnEnemy) and route to native SpawningAPI.");
            _prefPanelKey = category.CreateEntry("panel_key", SandboxToolsPolicy.DefaultPanelKeyName,
                description: "Hotkey to toggle the compact IMGUI sandbox panel (default F10; avoids F6/F7/F8/F9).");
            _prefPhotoKey = category.CreateEntry("photo_key", SandboxToolsPolicy.DefaultPhotoKeyName,
                description: "Hotkey to toggle clean photo mode via FootageRecordingAPI (default F11).");
            _prefMaxActiveSpawns = category.CreateEntry("max_active_spawns", SandboxToolsPolicy.DefaultMaxActiveSpawns,
                description: "Maximum concurrently tracked sandbox-spawned entities per session (1 - 64).");
            _prefSpawnDistance = category.CreateEntry("spawn_forward_distance", SandboxToolsPolicy.DefaultSpawnDistance,
                description: "Default distance in meters in front of the player when spawning dummies/NPCs (1.5 - 12.0).");
            _prefCandidatePreflightOnReady = category.CreateEntry("candidate_preflight_on_ready", true,
                description: "Read-only: run full-chain candidate preflight once per confirmed-ready offline session (does not spawn).");
            _prefCandidateSoloEnabled = category.CreateEntry("candidate_solo_entry_enabled", true,
                description: "Single-player confirmed-ready only: allow controlled solo candidate sandbox entry (max 1 active).");
            _prefCandidateSoloPreset = category.CreateEntry("candidate_solo_preset", "",
                description: "Optional single-shot candidate key to solo-spawn once per confirmed-ready offline session (empty = disabled).");

            _settings = SandboxToolsPolicy.NormalizeSettings(
                _prefEnabled.Value,
                _prefEnableSpawner.Value,
                _prefPanelKey.Value,
                _prefPhotoKey.Value,
                _prefMaxActiveSpawns.Value,
                _prefSpawnDistance.Value);

            string branch = ReadAssemblyMetadata("GitBranch");
            string commit = ReadAssemblyMetadata("GitCommit");

            Log("=====================================================");
            Log("NRFWSandboxTools " + SandboxToolsPolicy.Version + " loaded (branch=" + branch + "; commit=" + commit + ")");
            Log("Target Steam build=" + SandboxToolsPolicy.ExpectedSteamBuildId);
            Log("Preferences: enabled=" + _settings.Enabled +
                "; enable_sandbox_spawner=" + _settings.EnableSandboxSpawner +
                "; panel_key=" + _settings.PanelKeyName + " (VK=0x" + _settings.PanelVirtualKey.ToString("X2", CultureInfo.InvariantCulture) + ")" +
                "; photo_key=" + _settings.PhotoKeyName + " (VK=0x" + _settings.PhotoVirtualKey.ToString("X2", CultureInfo.InvariantCulture) + ")" +
                "; max_active_spawns=" + _settings.MaxActiveSpawns +
                "; spawn_forward_distance=" + FormatFloat(_settings.SpawnForwardDistance));
            if (_settings.SanitizedFieldCount > 0)
            {
                Warn("Normalized " + _settings.SanitizedFieldCount + " preference value(s); panelFallback=" +
                    _settings.PanelKeyUsedFallback + "; photoFallback=" + _settings.PhotoKeyUsedFallback);
            }
            if (_settings.Enabled)
            {
                PreloadPlayerControllerViewMetadata();
            }
            Log("=====================================================");
            FlushLogs();
        }

        // Preload PlayerControllerView's CLR MethodTable during OnInitializeMelon() before
        // CrucibleUnlock.OnLateInitializeMelon() Harmony-patches virtual slots on parent EntityView.
        // Otherwise first-time type loading on frame 1 crashes .NET 6 CoreCLR at coreclr.dll+0x9685a.
        private static void PreloadPlayerControllerViewMetadata()
        {
            try
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                MethodInfo[] methods = typeof(PlayerControllerView).GetMethods(flags);
                Log("metadata preload: PlayerControllerView ready (methods=" + methods.Length + ")");
            }
            catch (Exception e)
            {
                Warn("metadata preload warning (PlayerControllerView): " + e.GetType().Name + ": " + e.Message);
            }
        }

        public override void OnLateInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(null)) return;

            if (!_settings.Enabled)
            {
                Log("Plugin disabled via MelonPreferences [NRFWSandboxTools].enabled = false; skipping hooks.");
                FlushLogs();
                return;
            }

            try
            {
                SandboxToolsBuildGuard.Verify(_baseDirectory, Log);
                InstallHooks();
                _enabled = true;
                Log("READY: press " + _settings.PhotoKeyName + " for clean photo mode.");
            }
            catch (Exception e)
            {
                _harmony?.UnpatchSelf();
                _harmony = null;
                _enabled = false;
                Error("DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
            }
            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            try
            {
                ResetTimeScaleSafe("deinitialize");
                if (_cleanPhotoActive)
                {
                    SetCleanPhotoMode(false, "deinitialize");
                }
                if (_debugCameraTracked)
                {
                    PlayerCamera cam = FindLocalPlayerCamera();
                    if (cam != null && cam.Mode == PlayerCameraMode.Debug)
                    {
                        cam.SetCameraMode(PlayerCameraMode.Gameplay);
                    }
                    _debugCameraTracked = false;
                }
            }
            catch (Exception e)
            {
                Warn("Deinitialize restore failed: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                _enabled = false;
                PhotoKeyEdge.Reset();
                _harmony?.UnpatchSelf();
                _harmony = null;
                FlushLogs();
            }
        }

        public override void OnUpdate()
        {
            if (!_enabled || !_settings.Enabled) return;

            try
            {
                CaptureHeroMainThread();
                TryWarmCandidateViewCacheMainThread();

                bool focused = Application.isFocused;
                long nowMs = Environment.TickCount64;
                bool anyModifier =
                    ((GetAsyncKeyState(VkControl) & 0x8000) != 0) ||
                    ((GetAsyncKeyState(VkMenuAlt) & 0x8000) != 0) ||
                    ((GetAsyncKeyState(VkShift) & 0x8000) != 0);

                bool photoDown = !anyModifier && (GetAsyncKeyState(_settings.PhotoVirtualKey) & 0x8000) != 0;
                if (PhotoKeyEdge.Update(photoDown, focused, nowMs))
                {
                    SetCleanPhotoMode(!_cleanPhotoActive, "hotkey");
                }

                if (_timeScaleOverrideActive)
                {
                    UpdateTimeScaleSafety();
                }
            }
            catch (Exception e)
            {
                RecordRuntimeError("OnUpdate", e);
            }

            FlushLogs();
        }

        // ---- Harmony installation -------------------------------------------------------

        private static void InstallHooks()
        {
            _harmony = new HarmonyLib.Harmony("NRFW.SandboxTools");
            int installed = 0;

            foreach (SandboxHookSpec spec in SandboxToolsHookPlan.Hooks)
            {
                MethodInfo target = ResolveHookTarget(spec);
                HarmonyMethod prefix = string.IsNullOrEmpty(spec.Prefix)
                    ? null
                    : new HarmonyMethod(ResolveCallback(spec.Prefix));
                HarmonyMethod postfix = string.IsNullOrEmpty(spec.Postfix)
                    ? null
                    : new HarmonyMethod(ResolveCallback(spec.Postfix));

                _harmony.Patch(target, prefix: prefix, postfix: postfix);
                installed++;
                Log("hook installed [" + installed + "/" + SandboxToolsHookPlan.Hooks.Length + "]: " +
                    spec.Type + "." + spec.Method + "(" + string.Join(", ", spec.Parameters) + ") -> " + spec.ReturnType +
                    " [prefix=" + (spec.Prefix ?? "-") + ", postfix=" + (spec.Postfix ?? "-") + "] (" + spec.NativeRvaNote + ")");
            }

            Log("all hooks installed: " + installed + "/" + SandboxToolsHookPlan.Hooks.Length);
        }

        private static MethodInfo ResolveHookTarget(SandboxHookSpec spec)
        {
            Type targetType = spec.Type switch
            {
                "Il2CppQuantum.CommandProcessingSystem" => typeof(CommandProcessingSystem),
                "Il2CppQuantum.EndOfFrameSystem" => typeof(EndOfFrameSystem),
                "Il2CppQuantum.SystemSetup" => typeof(SystemSetup),
                "Il2CppMoon.Forsaken.PlayerCamera" => typeof(PlayerCamera),
                _ => throw new InvalidOperationException("Unsupported hook target type: " + spec.Type),
            };

            Type[] paramTypes = new Type[spec.Parameters.Length];
            for (int i = 0; i < spec.Parameters.Length; i++)
            {
                paramTypes[i] = ResolveRuntimeType(spec.Parameters[i]);
            }

            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                (spec.IsStatic ? BindingFlags.Static : BindingFlags.Instance);
            MethodInfo method = targetType.GetMethod(spec.Method, flags, null, paramTypes, null);
            if (method == null)
            {
                throw new MissingMethodException(spec.Type, spec.Method);
            }

            Type expectedReturn = ResolveRuntimeType(spec.ReturnType);
            if (method.ReturnType != expectedReturn)
            {
                throw new MissingMethodException(spec.Type, spec.Method + " return mismatch: " + method.ReturnType.FullName);
            }

            return method;
        }

        private static MethodInfo ResolveCallback(string name)
        {
            MethodInfo method = typeof(SandboxToolsMod).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
            if (method == null)
            {
                throw new MissingMethodException(typeof(SandboxToolsMod).FullName, name);
            }
            return method;
        }

        private static Type ResolveRuntimeType(string name)
        {
            if (name.EndsWith("&", StringComparison.Ordinal))
            {
                return ResolveRuntimeType(name.Substring(0, name.Length - 1)).MakeByRefType();
            }

            return name switch
            {
                "Void" => typeof(void),
                "System.Boolean" => typeof(bool),
                "System.Int32" => typeof(int),
                "System.Single" => typeof(float),
                "Il2CppQuantum.Frame" => typeof(Frame),
                "Il2CppQuantum.FrameSerializer" => typeof(FrameSerializer),
                "Il2CppQuantum.RuntimeConfig" => typeof(RuntimeConfig),
                "Il2CppQuantum.SimulationConfig" => typeof(SimulationConfig),
                "Il2CppPhoton.Deterministic.BitStream" => typeof(BitStream),
                "Il2CppMoon.Forsaken.PlayerCameraMode" => typeof(PlayerCameraMode),
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppQuantum.SystemBase>" => typeof(Il2CppReferenceArray<SystemBase>),
                _ => throw new InvalidOperationException("Unsupported signature type in hook plan: " + name),
            };
        }

        // ---- Module A: FootageRecordingAPI, Clean Photo, Debug Camera & TimeScale -------

        private static void SetCleanPhotoMode(bool enable, string source)
        {
            try
            {
                if (enable && !_hasSavedUiPreset)
                {
                    _savedUiPreset = FootageRecordingAPI.GetCurrentPreset();
                    _hasSavedUiPreset = true;
                }

                FootagePreset preset = enable ? FootageRecordingAPI.GetCurrentPreset() : (_hasSavedUiPreset ? _savedUiPreset : FootageRecordingAPI.GetCurrentPreset());
                preset.DisableGameUI = enable;
                preset.DisableDebugUI = enable;

                FootageRecordingAPI.SetGameUI(preset);
                FootageRecordingAPI.SetDebugUI(ref preset);
                FootageRecordingAPI.SetWatermarkEnabled(!enable);
                FootageRecordingAPI.SetShowRevision(!enable);
                FootageRecordingAPI.SetShowServerRegion(!enable);

                _cleanPhotoActive = enable;

                SetStatus(enable ? "纯净拍照模式：已开启（按 F11 恢复 UI）" : "纯净拍照模式：已恢复原版 UI");
                Log("clean-photo " + (enable ? "ON" : "OFF") + " (source=" + source + ")");
            }
            catch (Exception e)
            {
                RecordRuntimeError("SetCleanPhotoMode", e);
                SetStatus("纯净拍照切换失败：" + e.Message);
            }
        }

        private static void ApplyFootageQualityPreset(FootageQualityPresetKind kind)
        {
            try
            {
                if (!_hasSavedQualityPreset)
                {
                    _savedQualityPreset = FootageRecordingAPI.GetCurrentPreset();
                    _hasSavedQualityPreset = true;
                }

                FootagePreset target = kind switch
                {
                    FootageQualityPresetKind.Medium1080p => FootageRecordingAPI.Medium1080pPreset,
                    FootageQualityPresetKind.UltraQuality1080p => FootageRecordingAPI.UltraQuality1080pPreset,
                    FootageQualityPresetKind.UltraQuality4k => FootageRecordingAPI.UltraQuality4kPreset,
                    _ => _savedQualityPreset,
                };

                // Preserve current UI visibility flag so switching quality presets doesn't unexpectedly hide game HUD.
                target.DisableGameUI = _cleanPhotoActive;
                target.DisableDebugUI = _cleanPhotoActive;

                FootageRecordingAPI.SetPreset(target);
                _activeQualityPreset = kind;

                SetStatus("画质录片预设已应用：" + kind);
                Log("footage preset applied: " + kind + " (" + target.Width + "x" + target.Height + ", cleanPhoto=" + _cleanPhotoActive + ")");
            }
            catch (Exception e)
            {
                RecordRuntimeError("ApplyFootageQualityPreset", e);
                SetStatus("画质预设应用失败：" + e.Message);
            }
        }

        private static void ToggleOfficialDebugCamera()
        {
            try
            {
                PlayerCamera camera = FindLocalPlayerCamera();
                if (camera == null)
                {
                    SetStatus("未找到本地角色相机，请先进入游戏世界");
                    return;
                }

                if (camera.Mode == PlayerCameraMode.Debug)
                {
                    camera.SetCameraMode(PlayerCameraMode.Gameplay);
                    _debugCameraTracked = false;
                    SetStatus("已切回常规视角（Gameplay）");
                    Log("camera switched: Debug -> Gameplay");
                }
                else
                {
                    if (IsMenuOrCinematicBlocking(camera, out string blockReason))
                    {
                        SetStatus("当前处于 " + blockReason + "，暂不切换自由视角");
                        Log("camera debug skipped: " + blockReason);
                        return;
                    }

                    camera.SetCameraMode(PlayerCameraMode.Debug);
                    _debugCameraTracked = camera.Mode == PlayerCameraMode.Debug;
                    SetStatus(_debugCameraTracked ? "已切入官方自由视角（Debug = 3）" : "自由视角切换未生效（当前=" + camera.Mode + "）");
                    Log("camera switched: -> " + camera.Mode);
                }
            }
            catch (Exception e)
            {
                RecordRuntimeError("ToggleOfficialDebugCamera", e);
                SetStatus("切换官方自由视角失败：" + e.Message);
            }
        }

        private static void SetRequestedTimeScale(float value)
        {
            float clamped = SandboxToolsPolicy.ClampTimeScale(value);
            _requestedTimeScale = clamped;
            if (MathF.Abs(clamped - SandboxToolsPolicy.DefaultTimeScale) < 0.005f)
            {
                ResetTimeScaleSafe("user-reset");
            }
            else
            {
                _timeScaleOverrideActive = true;
                UnityEngine.Time.timeScale = clamped;
                SetStatus("时间缩放：" + clamped.ToString("0.00", CultureInfo.InvariantCulture) + "x");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UpdateTimeScaleSafety()
        {
            if (!_timeScaleOverrideActive) return;

            PlayerCamera camera = FindLocalPlayerCamera();
            bool menuOpen = IsAnyMenuOpen(camera);
            bool overlayBlocking = camera != null && camera.m_playerControllerView != null && camera.m_playerControllerView.OverlayBlockingInput;
            bool inCinematic = camera != null && camera.CinematicWeight > 0.01f;

            TimeScaleEvaluation eval = SandboxToolsPolicy.EvaluateTimeScale(
                _requestedTimeScale,
                false,
                menuOpen,
                overlayBlocking,
                inCinematic);

            if (eval.AutoReset)
            {
                ResetTimeScaleSafe(eval.Reason);
                return;
            }

            if (MathF.Abs(UnityEngine.Time.timeScale - eval.EffectiveScale) > 0.002f)
            {
                UnityEngine.Time.timeScale = eval.EffectiveScale;
            }
        }

        private static void ResetTimeScaleSafe(string reason)
        {
            if (_timeScaleOverrideActive || MathF.Abs(_requestedTimeScale - SandboxToolsPolicy.DefaultTimeScale) > 0.001f)
            {
                _requestedTimeScale = SandboxToolsPolicy.DefaultTimeScale;
                _timeScaleOverrideActive = false;
                try
                {
                    UnityEngine.Time.timeScale = SandboxToolsPolicy.DefaultTimeScale;
                }
                catch { }
                Log("timeScale reset to 1.0 (reason=" + reason + ")");
            }
        }

        // ---- Official Developer Menus ---------------------------------------------------

        private static void OpenOfficialMenu(string menuKind)
        {
            try
            {
                PlayerMenu menu = FindPlayerMenu();
                if (menu == null)
                {
                    SetStatus("未找到 PlayerMenu（请先进入游戏世界）");
                    Log("open menu skipped (" + menuKind + "): PlayerMenu null");
                    return;
                }

                ResetTimeScaleSafe("open-" + menuKind);
                switch (menuKind)
                {
                    case "EnemySelection":
                        menu.OpenEnemySelectionMenu();
                        SetStatus("已打开官方刷怪选择器（单机刷怪路由=" + (_settings.EnableSandboxSpawner ? "开" : "关") + "）");
                        break;
                    case "DebugMenu":
                        menu.OpenDebugMenu();
                        SetStatus("已打开官方调试菜单（DebugMenu）");
                        break;
                    case "QuickPlayList":
                        menu.OpenQuickPlayList();
                        SetStatus("已打开官方快传列表（QuickPlayList）");
                        break;
                }
                Log("opened official menu: " + menuKind);
            }
            catch (Exception e)
            {
                RecordRuntimeError("OpenOfficialMenu:" + menuKind, e);
                SetStatus("打开官方菜单失败：" + e.Message);
            }
        }

        // ---- Camera / Menu helpers ------------------------------------------------------

        private static void AfterSetCameraMode(PlayerCamera __instance, PlayerCameraMode __0)
        {
            if (!_enabled || __instance == null) return;
            try
            {
                if (__instance.IsLocalPlayerCamera)
                {
                    _debugCameraTracked = __instance.Mode == PlayerCameraMode.Debug;
                }
            }
            catch (Exception e)
            {
                RecordRuntimeError("AfterSetCameraMode", e);
            }
        }

        private static PlayerCamera FindLocalPlayerCamera()
        {
            var all = PlayerCamera.All;
            if (all == null) return null;

            PlayerCamera fallback = null;
            int count = all.Count;
            for (int i = 0; i < count; i++)
            {
                PlayerCamera candidate = all[i];
                if (candidate == null || !candidate.isActiveAndEnabled) continue;
                if (candidate.Camera == null) continue;
                if (candidate.IsLocalPlayerCamera) return candidate;
                if (fallback == null) fallback = candidate;
            }
            return fallback;
        }

        private static PlayerMenu FindPlayerMenu()
        {
            PlayerCamera cam = FindLocalPlayerCamera();
            if (cam != null && cam.m_playerControllerView != null && cam.m_playerControllerView.Menu != null)
            {
                return cam.m_playerControllerView.Menu;
            }
            return PlayerUIService.Instance?.PlayerMenu;
        }

        private static bool IsAnyMenuOpen(PlayerCamera camera)
        {
            if (camera != null && camera.m_playerControllerView != null && camera.m_playerControllerView.Menu != null)
            {
                if (camera.m_playerControllerView.Menu.IsOpen) return true;
            }
            PlayerMenu uiMenu = PlayerUIService.Instance?.PlayerMenu;
            return uiMenu != null && uiMenu.IsOpen;
        }

        private static bool IsMenuOrCinematicBlocking(PlayerCamera camera, out string reason)
        {
            if (IsAnyMenuOpen(camera))
            {
                reason = "menu-open";
                return true;
            }
            if (camera != null && camera.m_playerControllerView != null && camera.m_playerControllerView.OverlayBlockingInput)
            {
                reason = "overlay-blocking";
                return true;
            }
            if (camera != null && camera.CinematicWeight > 0.01f)
            {
                reason = "in-cinematic";
                return true;
            }
            reason = "";
            return false;
        }

        // ---- Hub Bridge Helpers ---------------------------------------------------------

        internal static string GetHubStatusSummary()
        {
            if (!_enabled) return "未启用";
            return _sessionModeSnapshot + " | 追踪生成体=" + _trackedSpawnCountSnapshot + " | 景点=" + SandboxToolsPolicy.ScenicSpots.Length + " | 候选单测=" + _candidateSoloSummarySnapshot;
        }

        internal static bool TryExecuteHubAction(string actionId, string arg)
        {
            if (!_enabled || string.IsNullOrWhiteSpace(actionId)) return false;
            string cmd = actionId.Trim().ToLowerInvariant();
            if (cmd == "return_sacrament")
            {
                EnqueueTeleportSpot(SandboxToolsPolicy.GetSafeReturnSpot());
                return true;
            }
            if (cmd == "return_origin")
            {
                EnqueueTeleportOrigin();
                return true;
            }
            if (cmd == "teleport" && !string.IsNullOrWhiteSpace(arg))
            {
                if (SandboxToolsPolicy.TryFindSpot(arg.Trim(), out ScenicSpotDefinition spot))
                {
                    EnqueueTeleportSpot(spot);
                    return true;
                }
                return false;
            }
            if (cmd == "clean_photo")
            {
                SetCleanPhotoMode(!_cleanPhotoActive, "hub");
                return true;
            }
            if (cmd == "candidate_preflight")
            {
                if (string.IsNullOrWhiteSpace(arg) || string.Equals(arg.Trim(), "all", StringComparison.OrdinalIgnoreCase))
                {
                    EnqueueCandidatePreflightAll();
                    return true;
                }
                if (CandidateRegistry.TryGetByKey(arg.Trim(), out CandidateSpec spec))
                {
                    EnqueueCandidatePreflightOne(spec.Key);
                    return true;
                }
                return false;
            }
            if (cmd == "candidate_spawn_solo" && !string.IsNullOrWhiteSpace(arg))
            {
                if (_self?._prefCandidateSoloEnabled?.Value != true) return false;
                if (CandidateRegistry.TryGetByKey(arg.Trim(), out CandidateSpec spec))
                {
                    EnqueueCandidateSoloSpawn(spec.Key);
                    return true;
                }
                return false;
            }
            if (cmd == "candidate_clear_solo")
            {
                EnqueueCandidateSoloClear();
                return true;
            }
            if (cmd == "candidate_status")
            {
                SetStatus("候选沙盒状态：" + _candidateSoloSummarySnapshot);
                return true;
            }
            return false;
        }

        // ---- Logging & Metadata ---------------------------------------------------------

        private static void SetStatus(string text)
        {
            _statusBanner = text ?? "";
        }

        private static string ReadAssemblyMetadata(string key)
        {
            try
            {
                foreach (AssemblyMetadataAttribute attr in typeof(SandboxToolsMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                {
                    if (string.Equals(attr.Key, key, StringComparison.Ordinal) && !string.IsNullOrEmpty(attr.Value))
                    {
                        return attr.Value;
                    }
                }
            }
            catch { }
            return "unknown";
        }

        private static string FormatFloat(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private static void Log(string message)
        {
            string stamped = "[" + DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "] [INFO] " + message;
            PendingLogLines.Enqueue(stamped);
            _self?.LoggerInstance.Msg(message);
        }

        private static void Warn(string message)
        {
            string stamped = "[" + DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "] [WARN] " + message;
            PendingLogLines.Enqueue(stamped);
            _self?.LoggerInstance.Warning(message);
        }

        private static void Error(string message)
        {
            string stamped = "[" + DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "] [ERROR] " + message;
            PendingLogLines.Enqueue(stamped);
            _self?.LoggerInstance.Error(message);
        }

        private static void RecordRuntimeError(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _runtimeErrors);
            if (count <= 10)
            {
                Error(stage + " failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void FlushLogs()
        {
            if (PendingLogLines.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                using var writer = new StreamWriter(_logPath, append: true);
                while (PendingLogLines.TryDequeue(out string line))
                {
                    writer.WriteLine(line);
                }
            }
            catch { }
        }
    }
}
