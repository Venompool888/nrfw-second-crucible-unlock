using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppMoon.Forsaken;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

[assembly: MelonInfo(typeof(ThirdPerson.ThirdPersonMod), "NRFW Third Person Camera", ThirdPerson.ThirdPersonPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace ThirdPerson
{
    public sealed partial class ThirdPersonMod : MelonMod
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static ThirdPersonMod _self;
        private static HarmonyLib.Harmony _harmony;
        private static ThirdPersonSettings _settings;
        private static readonly KeyEdgeDetector ToggleKeyEdge = new KeyEdgeDetector(ThirdPersonPolicy.DefaultToggleCooldownMs);

        private static ThirdPersonCameraConfig _runtimeConfig;
        private static IntPtr _configuredCameraPtr = IntPtr.Zero;
        private static string _configuredSource = "";
        private static bool _enabled;
        private static bool _trackedThirdPerson;
        private static int _runtimeErrors;
        private static string _baseDirectory = "";
        private static string _logPath = "";

        private MelonPreferences_Entry<bool> _prefEnabled;
        private MelonPreferences_Entry<string> _prefToggleKey;
        private MelonPreferences_Entry<float> _prefDistance;
        private MelonPreferences_Entry<float> _prefHeightOffset;
        private MelonPreferences_Entry<float> _prefLookAtHeight;
        private MelonPreferences_Entry<float> _prefRightShoulderOffset;
        private MelonPreferences_Entry<float> _prefFov;
        private MelonPreferences_Entry<float> _prefMouseSensitivity;
        private MelonPreferences_Entry<bool> _prefDisableCurvedWorld;
        private MelonPreferences_Entry<bool> _prefDisableDof;
        private MelonPreferences_Entry<bool> _prefDisableFaderGroups;

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _enabled = false;
        }

        public override void OnInitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _self = this;
            _baseDirectory = Path.GetDirectoryName(typeof(ThirdPersonMod).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(MelonEnvironment.UserDataDirectory, "NRFWThirdPerson.log");

            var category = MelonPreferences.CreateCategory(ThirdPersonPolicy.CategoryId, "NRFW Third Person Camera");
            _prefEnabled = category.CreateEntry("enabled", true,
                description: "Master switch for official over-the-shoulder third-person camera support.");
            _prefToggleKey = category.CreateEntry("toggle_key", ThirdPersonPolicy.DefaultToggleKeyName,
                description: "Hotkey to toggle Gameplay <-> ThirdPerson camera (e.g. F7, F6, Insert, Home, Backquote, or 0x76).");
            _prefDistance = category.CreateEntry("camera_distance", ThirdPersonPolicy.DefaultDistance,
                description: "Default over-the-shoulder camera distance behind the character (1.5 - 12.0).");
            _prefHeightOffset = category.CreateEntry("height_offset", ThirdPersonPolicy.DefaultHeightOffset,
                description: "Camera vertical height offset above the character root (0.4 - 5.0).");
            _prefLookAtHeight = category.CreateEntry("look_at_height", ThirdPersonPolicy.DefaultLookAtHeight,
                description: "Vertical look-at target height on the character (0.4 - 4.0).");
            _prefRightShoulderOffset = category.CreateEntry("right_shoulder_offset", ThirdPersonPolicy.DefaultRightShoulderOffset,
                description: "Horizontal shoulder offset (+ right shoulder, - left shoulder, 0 centered; -2.5 - 2.5).");
            _prefFov = category.CreateEntry("fov", ThirdPersonPolicy.DefaultFov,
                description: "Custom field of view while in third-person mode (35 - 110).");
            _prefMouseSensitivity = category.CreateEntry("mouse_sensitivity", ThirdPersonPolicy.DefaultMouseSensitivity,
                description: "Mouse orbit sensitivity for third-person camera (0.1 - 20.0).");
            _prefDisableCurvedWorld = category.CreateEntry("disable_curved_world", true,
                description: "Automatically disable Curved World distortion while in third-person mode.");
            _prefDisableDof = category.CreateEntry("disable_dof", true,
                description: "Automatically disable depth-of-field blur while in third-person mode.");
            _prefDisableFaderGroups = category.CreateEntry("disable_fader_groups", true,
                description: "Automatically disable top-down occlusion fader groups while in third-person mode.");

            _settings = ReadNormalizedSettings();
            string branch = ReadAssemblyMetadata("GitBranch");
            string commit = ReadAssemblyMetadata("GitCommit");

            Log("=====================================================");
            Log("NRFWThirdPerson " + ThirdPersonPolicy.Version + " loaded (branch=" + branch + "; commit=" + commit + ")");
            Log("Target Steam build=" + ThirdPersonPolicy.ExpectedSteamBuildId);
            Log("Preferences: enabled=" + _settings.Enabled +
                "; toggle_key=" + _settings.ToggleKeyName + " (VK=0x" + _settings.ToggleVirtualKey.ToString("X2", CultureInfo.InvariantCulture) + ")" +
                "; distance=" + FormatFloat(_settings.Distance) +
                "; height=" + FormatFloat(_settings.HeightOffset) +
                "; look_at=" + FormatFloat(_settings.LookAtHeight) +
                "; right_shoulder=" + FormatFloat(_settings.RightShoulderOffset) +
                "; fov=" + FormatFloat(_settings.Fov) +
                "; mouse_sens=" + FormatFloat(_settings.MouseSensitivity) +
                "; disable_curved_world=" + _settings.DisableCurvedWorld +
                "; disable_dof=" + _settings.DisableDof +
                "; disable_fader_groups=" + _settings.DisableFaderGroups);
            if (_settings.SanitizedFieldCount > 0)
            {
                Warn("Normalized " + _settings.SanitizedFieldCount + " out-of-range or invalid preference value(s); keyFallback=" + _settings.ToggleKeyUsedFallback);
            }
            Log("=====================================================");
        }

        public override void OnLateInitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!Nrfw.ExcavationModeGate.Check(null)) return;

            if (!_settings.Enabled)
            {
                Log("Plugin disabled via MelonPreferences [NRFWThirdPerson].enabled = false; skipping hooks.");
                return;
            }

            try
            {
                ThirdPersonBuildGuard.Verify(_baseDirectory, Log);
                InstallHooks();
                _enabled = true;
                Log("READY: press " + _settings.ToggleKeyName + " in gameplay to toggle Gameplay <-> ThirdPerson.");
            }
            catch (Exception e)
            {
                _harmony?.UnpatchSelf();
                _harmony = null;
                _enabled = false;
                Error("DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (_enabled)
                {
                    PlayerCamera camera = FindLocalPlayerCamera();
                    if (camera != null && camera.Mode == PlayerCameraMode.ThirdPerson)
                    {
                        camera.SetCameraMode(PlayerCameraMode.Gameplay);
                        Log("Deinitialize restored camera mode to Gameplay.");
                    }
                }
            }
            catch (Exception e)
            {
                Warn("Deinitialize camera restore failed: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                _enabled = false;
                _trackedThirdPerson = false;
                _configuredCameraPtr = IntPtr.Zero;
                _configuredSource = "";
                ToggleKeyEdge.Reset();
                _harmony?.UnpatchSelf();
                _harmony = null;
            }
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !_settings.Enabled) return;

            try
            {
                PlayerCamera camera = FindLocalPlayerCamera();
                ToggleSafetyContext ctx = CaptureSafetyContext(camera);

                if (_trackedThirdPerson && CameraModeStateMachine.ShouldForceSafeExit(ctx, out string exitReason))
                {
                    _trackedThirdPerson = false;
                    if (camera != null && camera.Mode == PlayerCameraMode.ThirdPerson)
                    {
                        camera.SetCameraMode(PlayerCameraMode.Gameplay);
                    }
                    Log("auto-exit third-person: reason=" + exitReason + "; hasCamera=" + ctx.HasCamera + "; hasTarget=" + ctx.HasTarget);
                }

                bool rawKeyDown = (GetAsyncKeyState(_settings.ToggleVirtualKey) & 0x8000) != 0;
                bool ctrlDown = (GetAsyncKeyState(ThirdPersonPolicy.VkControl) & 0x8000) != 0;
                bool altDown = (GetAsyncKeyState(ThirdPersonPolicy.VkAlt) & 0x8000) != 0;
                bool shiftDown = (GetAsyncKeyState(ThirdPersonPolicy.VkShift) & 0x8000) != 0;
                bool keyDown = ThirdPersonPolicy.IsBareHotkeyPressed(rawKeyDown, ctrlDown, altDown, shiftDown);
                bool triggered = ToggleKeyEdge.Update(keyDown, Application.isFocused, Environment.TickCount64);
                if (!triggered) return;

                ExecuteCameraToggle(camera, ctx, "hotkey");
            }
            catch (Exception e)
            {
                RecordRuntimeError("OnUpdate", e);
            }
        }

        private static bool ExecuteCameraToggle(PlayerCamera camera, ToggleSafetyContext ctx, string source, out string statusMessage)
        {
            ToggleDecision decision = CameraModeStateMachine.EvaluateToggle(ctx);
            if (!decision.Allowed)
            {
                statusMessage = "切换已跳过：" + decision.Reason + " (mode=" + ctx.CurrentMode + ")";
                Log("toggle skipped (" + source + "): key=" + _settings.ToggleKeyName + "; reason=" + decision.Reason + "; mode=" + ctx.CurrentMode);
                return false;
            }

            if (decision.TargetMode == CameraModeKind.ThirdPerson)
            {
                EnsureThirdPersonConfig(camera, source + "-enter");
                camera.SetCameraMode(PlayerCameraMode.ThirdPerson);
                _trackedThirdPerson = camera.Mode == PlayerCameraMode.ThirdPerson;
                statusMessage = "已切换为越肩第三人称视角";
                Log("toggle applied (" + source + "): " + ctx.CurrentMode + " -> " + camera.Mode + " (reason=" + decision.Reason + ")");
                return true;
            }
            else
            {
                camera.SetCameraMode(PlayerCameraMode.Gameplay);
                _trackedThirdPerson = false;
                statusMessage = "已恢复默认俯视角 (Gameplay)";
                Log("toggle applied (" + source + "): " + ctx.CurrentMode + " -> " + camera.Mode + " (reason=" + decision.Reason + ")");
                return true;
            }
        }

        private static bool ExecuteCameraToggle(PlayerCamera camera, ToggleSafetyContext ctx, string source) =>
            ExecuteCameraToggle(camera, ctx, source, out _);

        private ThirdPersonSettings ReadNormalizedSettings()
        {
            return ThirdPersonPolicy.NormalizeSettings(
                _prefEnabled.Value,
                _prefToggleKey.Value,
                _prefDistance.Value,
                _prefHeightOffset.Value,
                _prefLookAtHeight.Value,
                _prefRightShoulderOffset.Value,
                _prefFov.Value,
                _prefMouseSensitivity.Value,
                _prefDisableCurvedWorld.Value,
                _prefDisableDof.Value,
                _prefDisableFaderGroups.Value);
        }

        private static void InstallHooks()
        {
            _harmony = new HarmonyLib.Harmony("NRFW.ThirdPersonCamera");
            int installed = 0;

            foreach (ThirdPersonHookSpec spec in ThirdPersonHookPlan.Hooks)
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
                Log("hook installed [" + installed + "/" + ThirdPersonHookPlan.Hooks.Length + "]: " +
                    spec.Type + "." + spec.Method + "(" + string.Join(", ", spec.Parameters) + ") -> " + spec.ReturnType +
                    " [prefix=" + (spec.Prefix ?? "-") + ", postfix=" + (spec.Postfix ?? "-") + "]");
            }

            Log("all hooks installed: " + installed + "/" + ThirdPersonHookPlan.Hooks.Length);
        }

        private static MethodInfo ResolveHookTarget(ThirdPersonHookSpec spec)
        {
            Type targetType = spec.Type switch
            {
                "Il2CppMoon.Forsaken.ThirdPersonCameraFeatureToggle" => typeof(ThirdPersonCameraFeatureToggle),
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
            MethodInfo method = typeof(ThirdPersonMod).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
            if (method == null)
            {
                throw new MissingMethodException(typeof(ThirdPersonMod).FullName, name);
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
                "System.Single" => typeof(float),
                "Il2CppMoon.Forsaken.PlayerCameraMode" => typeof(PlayerCameraMode),
                "UnityEngine.Vector3" => typeof(Vector3),
                _ => throw new InvalidOperationException("Unsupported signature type in hook plan: " + name),
            };
        }

        // ---- Harmony callbacks ----------------------------------------------------------

        private static void AfterFeatureToggleIsEnabled(ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (_enabled && _settings.Enabled)
            {
                __result = true;
            }
        }

        private static void BeforeInitializeThirdPersonMode(PlayerCamera __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !_settings.Enabled || __instance == null) return;
            try
            {
                EnsureThirdPersonConfig(__instance, "InitializeThirdPersonMode");
            }
            catch (Exception e)
            {
                RecordRuntimeError("BeforeInitializeThirdPersonMode", e);
            }
        }

        private static void BeforeOnEnterThirdPersonMode(PlayerCamera __instance, bool __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !_settings.Enabled || __instance == null) return;
            try
            {
                EnsureThirdPersonConfig(__instance, "OnEnterThirdPersonMode(forceBehind=" + __0 + ")");
            }
            catch (Exception e)
            {
                RecordRuntimeError("BeforeOnEnterThirdPersonMode", e);
            }
        }

        private static void BeforeSetCameraMode(PlayerCamera __instance, PlayerCameraMode __0, out PlayerCameraMode __state)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) { __state = default; return; }
            __state = __instance != null ? __instance.Mode : PlayerCameraMode.Default;
            if (!_enabled || !_settings.Enabled || __instance == null) return;
            try
            {
                if (__0 == PlayerCameraMode.ThirdPerson)
                {
                    EnsureThirdPersonConfig(__instance, "SetCameraMode(ThirdPerson)");
                }
            }
            catch (Exception e)
            {
                RecordRuntimeError("BeforeSetCameraMode", e);
            }
        }

        private static void AfterSetCameraMode(PlayerCamera __instance, PlayerCameraMode __0, PlayerCameraMode __state)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null) return;
            try
            {
                PlayerCameraMode current = __instance.Mode;
                if (__instance.IsLocalPlayerCamera)
                {
                    _trackedThirdPerson = current == PlayerCameraMode.ThirdPerson;
                }

                if (__state != current || __0 != current)
                {
                    Log("SetCameraMode: requested=" + __0 + "; prev=" + __state + "; current=" + current +
                        "; local=" + __instance.IsLocalPlayerCamera + "; hasConfig=" + (__instance.ThirdPersonConfig != null));
                }
            }
            catch (Exception e)
            {
                RecordRuntimeError("AfterSetCameraMode", e);
            }
        }

        private static void AfterCalculateDesiredThirdPersonTransform(
            PlayerCamera __instance,
            ref Vector3 __0,
            ref Vector3 __1,
            float __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !_settings.Enabled || __instance == null || !__instance.IsLocalPlayerCamera) return;
            if (MathF.Abs(_settings.RightShoulderOffset) < 0.001f) return;

            try
            {
                // During lock-on, ThirdPersonCameraConfig.LockOnOffset already provides lateral framing.
                if (__instance.IsTargetingEnemy()) return;

                ShoulderShiftResult shifted = ThirdPersonPolicy.ApplyHorizontalShoulderOffset(
                    __0.x, __0.y, __0.z,
                    __1.x, __1.y, __1.z,
                    _settings.RightShoulderOffset);
                if (!shifted.Applied) return;

                Vector3 candidate = new Vector3(shifted.X, shifted.Y, shifted.Z);
                Transform target = __instance.Target;
                if (target != null)
                {
                    Vector3 targetPos = target.position;
                    Vector3 orbitCenter = new Vector3(targetPos.x, targetPos.y + _settings.LookAtHeight, targetPos.z);
                    candidate = __instance.ApplyCollisionConstraints(orbitCenter, candidate);
                }

                __0 = candidate;
            }
            catch (Exception e)
            {
                RecordRuntimeError("AfterCalculateDesiredThirdPersonTransform", e);
            }
        }

        private static void AfterOnExitThirdPerson(PlayerCamera __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null) return;
            try
            {
                if (__instance.IsLocalPlayerCamera)
                {
                    _trackedThirdPerson = false;
                }
                Log("OnExitThirdPerson completed: mode=" + __instance.Mode + "; local=" + __instance.IsLocalPlayerCamera);
            }
            catch (Exception e)
            {
                RecordRuntimeError("AfterOnExitThirdPerson", e);
            }
        }

        // ---- Config lookup, creation & synchronization ----------------------------------

        private static void EnsureThirdPersonConfig(PlayerCamera camera, string reason)
        {
            if (camera == null) return;

            ThirdPersonCameraConfig config = camera.ThirdPersonConfig;
            string source;
            bool isFreshRuntime = false;

            if (config != null)
            {
                source = (_runtimeConfig != null && config.Pointer == _runtimeConfig.Pointer)
                    ? "runtime-cached"
                    : "camera-existing";
            }
            else
            {
                ThirdPersonCameraConfig nativeAsset = TryFindNativeConfigAsset();
                if (nativeAsset != null)
                {
                    config = nativeAsset;
                    source = "native-asset(" + (nativeAsset.name ?? "unnamed") + ")";
                }
                else
                {
                    if (_runtimeConfig == null)
                    {
                        _runtimeConfig = ScriptableObject.CreateInstance<ThirdPersonCameraConfig>();
                        _runtimeConfig.name = "NRFWThirdPersonCameraConfig";
                        _runtimeConfig.hideFlags = HideFlags.HideAndDontSave;
                        isFreshRuntime = true;
                    }
                    config = _runtimeConfig;
                    source = isFreshRuntime ? "runtime-created" : "runtime-reused";
                }

                camera.ThirdPersonConfig = config;
            }

            ApplyProfileToConfig(config, _settings, isFreshRuntime);

            if (_configuredCameraPtr != camera.Pointer || _configuredSource != source)
            {
                _configuredCameraPtr = camera.Pointer;
                _configuredSource = source;
                Log("ThirdPersonConfig bound (" + reason + "): source=" + source +
                    "; distance=" + FormatFloat(config.DefaultDistance) +
                    " [" + FormatFloat(config.MinDistance) + ".." + FormatFloat(config.MaxDistance) + "]" +
                    "; height=" + FormatFloat(config.DefaultHeight) +
                    "; lookAt=" + FormatFloat(config.LookAtHeight) +
                    "; shoulderX=" + FormatFloat(_settings.RightShoulderOffset) +
                    "; fov=" + FormatFloat(config.ThirdPersonFOV) +
                    "; mouseSens=(" + FormatFloat(config.MouseSensitivityX) + "," + FormatFloat(config.MouseSensitivityY) + ")" +
                    "; collisionMask=0x" + config.CollisionLayers.value.ToString("X", CultureInfo.InvariantCulture) +
                    "; disableCurvedWorld=" + config.DisableCurvedWorld +
                    "; disableDOF=" + config.DisableDOF +
                    "; disableFaders=" + config.DisableFaderGroups);
            }
        }

        private static ThirdPersonCameraConfig TryFindNativeConfigAsset()
        {
            try
            {
                var found = Resources.FindObjectsOfTypeAll<ThirdPersonCameraConfig>();
                if (found == null) return null;
                for (int i = 0; i < found.Length; i++)
                {
                    ThirdPersonCameraConfig candidate = found[i];
                    if (candidate == null) continue;
                    if (_runtimeConfig != null && candidate.Pointer == _runtimeConfig.Pointer) continue;
                    return candidate;
                }
            }
            catch (Exception e)
            {
                Warn("Resources.FindObjectsOfTypeAll<ThirdPersonCameraConfig> failed: " + e.GetType().Name + ": " + e.Message);
            }
            return null;
        }

        private static void ApplyProfileToConfig(ThirdPersonCameraConfig config, ThirdPersonSettings settings, bool isFreshRuntime)
        {
            DerivedConfigProfile profile = ThirdPersonPolicy.BuildConfigProfile(settings);

            config.EnableThirdPersonCamera = settings.Enabled;
            config.DefaultDistance = profile.DefaultDistance;
            config.DefaultHeight = profile.DefaultHeight;
            config.LookAtHeight = profile.LookAtHeight;
            config.MinDistance = profile.MinDistance;
            config.MaxDistance = profile.MaxDistance;

            config.MouseSensitivityX = profile.MouseSensitivityX;
            config.MouseSensitivityY = profile.MouseSensitivityY;
            config.UseCustomFOV = profile.UseCustomFov;
            config.ThirdPersonFOV = profile.ThirdPersonFov;
            config.DisableDOF = profile.DisableDof;
            config.DisableFaderGroups = profile.DisableFaderGroups;
            config.DisableCurvedWorld = profile.DisableCurvedWorld;

            config.CombatDistance = profile.CombatDistance;
            config.CombatHeight = profile.CombatHeight;
            config.CombatLookAtHeight = profile.CombatLookAtHeight;

            Vector3 existingLockOffset = config.LockOnOffset;
            float lockY = MathF.Abs(existingLockOffset.y) > 0.001f ? existingLockOffset.y : profile.LockOnOffsetY;
            float lockZ = MathF.Abs(existingLockOffset.z) > 0.001f ? existingLockOffset.z : profile.LockOnOffsetZ;
            config.LockOnOffset = new Vector3(profile.LockOnOffsetX, lockY, lockZ);

            // Preserve any valid native ctor/asset values; fill safe defaults when zero or uninitialized.
            config.MovementLagSpeed = ThirdPersonPolicy.FallbackPositive(config.MovementLagSpeed, profile.MovementLagSpeed);
            config.HorizontalLagMultiplier = ThirdPersonPolicy.FallbackPositive(config.HorizontalLagMultiplier, profile.HorizontalLagMultiplier);
            config.RotationLagSpeed = ThirdPersonPolicy.FallbackPositive(config.RotationLagSpeed, profile.RotationLagSpeed);
            config.GamepadSensitivityX = ThirdPersonPolicy.FallbackPositive(config.GamepadSensitivityX, profile.GamepadSensitivityX);
            config.GamepadSensitivityY = ThirdPersonPolicy.FallbackPositive(config.GamepadSensitivityY, profile.GamepadSensitivityY);

            if (isFreshRuntime)
            {
                config.UseDirectInput = profile.UseDirectInput;
                config.EnableAutoCenter = profile.EnableAutoCenter;
                config.EnableViewportFraming = profile.EnableViewportFraming;
            }

            if (MathF.Abs(config.MinPitch) < 0.001f && MathF.Abs(config.MaxPitch) < 0.001f)
            {
                config.MinPitch = profile.MinPitch;
                config.MaxPitch = profile.MaxPitch;
            }

            config.AutoCenterDelay = ThirdPersonPolicy.FallbackPositive(config.AutoCenterDelay, profile.AutoCenterDelay);
            config.AutoCenterSpeed = ThirdPersonPolicy.FallbackPositive(config.AutoCenterSpeed, profile.AutoCenterSpeed);
            config.RecentInputThreshold = ThirdPersonPolicy.FallbackPositive(config.RecentInputThreshold, profile.RecentInputThreshold);

            if (config.CollisionLayers.value == 0)
            {
                LayerMask mask = new LayerMask { value = ResolveDefaultCollisionMask() };
                config.CollisionLayers = mask;
            }

            config.CollisionRadius = ThirdPersonPolicy.FallbackPositive(config.CollisionRadius, profile.CollisionRadius);
            config.CollisionSmoothTime = ThirdPersonPolicy.FallbackPositive(config.CollisionSmoothTime, profile.CollisionSmoothTime);
            config.CharacterPositionSmoothSpeed = ThirdPersonPolicy.FallbackPositive(config.CharacterPositionSmoothSpeed, profile.CharacterPositionSmoothSpeed);
            config.CharacterPositionSmoothSpeedTowardCamera = ThirdPersonPolicy.FallbackPositive(config.CharacterPositionSmoothSpeedTowardCamera, profile.CharacterPositionSmoothSpeedTowardCamera);
            config.CharacterRotationSmoothSpeed = ThirdPersonPolicy.FallbackPositive(config.CharacterRotationSmoothSpeed, profile.CharacterRotationSmoothSpeed);
            config.PositionSmoothBlendSpeed = ThirdPersonPolicy.FallbackPositive(config.PositionSmoothBlendSpeed, profile.PositionSmoothBlendSpeed);
            config.EdgeViewportThreshold = ThirdPersonPolicy.FallbackPositive(config.EdgeViewportThreshold, profile.EdgeViewportThreshold);
            config.ViewportFramingStrength = ThirdPersonPolicy.FallbackPositive(config.ViewportFramingStrength, profile.ViewportFramingStrength);
            config.TargetingFollowSpeedMultiplier = ThirdPersonPolicy.FallbackPositive(config.TargetingFollowSpeedMultiplier, profile.TargetingFollowSpeedMultiplier);
            config.TargetingFollowSmoothTime = ThirdPersonPolicy.FallbackPositive(config.TargetingFollowSmoothTime, profile.TargetingFollowSmoothTime);
            config.ThirdPersonHardLockMaxDistance = ThirdPersonPolicy.FallbackPositive(config.ThirdPersonHardLockMaxDistance, profile.HardLockMaxDistance);
            config.ThirdPersonSoftLockMaxDistance = ThirdPersonPolicy.FallbackPositive(config.ThirdPersonSoftLockMaxDistance, profile.SoftLockMaxDistance);
            config.CombatTransitionSpeed = ThirdPersonPolicy.FallbackPositive(config.CombatTransitionSpeed, profile.CombatTransitionSpeed);
            config.LockOnLookBlendSpeed = ThirdPersonPolicy.FallbackPositive(config.LockOnLookBlendSpeed, profile.LockOnLookBlendSpeed);
            config.LockOnBlendDuration = ThirdPersonPolicy.FallbackPositive(config.LockOnBlendDuration, profile.LockOnBlendDuration);
        }

        private static int ResolveDefaultCollisionMask()
        {
            int mask = 0;
            foreach (string layerName in ThirdPersonPolicy.DefaultCollisionLayerNames)
            {
                int layer = LayerMask.NameToLayer(layerName);
                if (layer >= 0 && layer < 32)
                {
                    mask |= 1 << layer;
                }
            }
            return mask != 0 ? mask : 1;
        }

        // ---- Camera discovery & safety context ------------------------------------------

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

        private static ToggleSafetyContext CaptureSafetyContext(PlayerCamera camera)
        {
            if (camera == null)
            {
                return new ToggleSafetyContext(
                    _enabled && _settings.Enabled,
                    hasCamera: false,
                    isLocalCamera: false,
                    cameraActiveAndEnabled: false,
                    hasTarget: false,
                    isMenuOpen: false,
                    isOverlayBlocking: false,
                    isInCinematic: false,
                    cinematicWeight: 0f,
                    currentMode: CameraModeKind.Default);
            }

            PlayerControllerView controller = camera.m_playerControllerView;
            bool menuOpen = controller != null && controller.Menu != null && controller.Menu.IsOpen;
            bool overlayBlocking = controller != null && controller.OverlayBlockingInput;
            bool inCinematic = controller != null && controller.m_localPlayerInCinematic;

            return new ToggleSafetyContext(
                _enabled && _settings.Enabled,
                hasCamera: camera.Camera != null,
                isLocalCamera: camera.IsLocalPlayerCamera,
                cameraActiveAndEnabled: camera.isActiveAndEnabled,
                hasTarget: camera.Target != null,
                isMenuOpen: menuOpen,
                isOverlayBlocking: overlayBlocking,
                isInCinematic: inCinematic,
                cinematicWeight: camera.CinematicWeight,
                currentMode: (CameraModeKind)(int)camera.Mode);
        }

        // ---- Logging & metadata helpers -------------------------------------------------

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (AssemblyMetadataAttribute attr in typeof(ThirdPersonMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (string.Equals(attr.Key, key, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(attr.Value))
                {
                    return attr.Value;
                }
            }
            return "unknown";
        }

        private static string FormatFloat(float value) =>
            value.ToString("0.##", CultureInfo.InvariantCulture);

        private static void RecordRuntimeError(string stage, Exception e)
        {
            _runtimeErrors++;
            if (_runtimeErrors <= 10 || (_runtimeErrors % 100) == 0)
            {
                Error(stage + " error #" + _runtimeErrors + ": " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void Log(string message)
        {
            string line = "[third-person] " + message;
            _self?.LoggerInstance.Msg(line);
            AppendLog("INFO", line);
        }

        private static void Warn(string message)
        {
            string line = "[third-person] " + message;
            _self?.LoggerInstance.Warning(line);
            AppendLog("WARN", line);
        }

        private static void Error(string message)
        {
            string line = "[third-person] " + message;
            _self?.LoggerInstance.Error(line);
            AppendLog("ERROR", line);
        }

        private static void AppendLog(string level, string message)
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(_logPath, DateTime.UtcNow.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [" + level + "] " + message + Environment.NewLine);
            }
            catch
            {
                // Best-effort diagnostic file only; never impact gameplay.
            }
        }
    }
}
