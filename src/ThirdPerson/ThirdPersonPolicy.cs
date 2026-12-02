using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ThirdPerson
{
    public enum CameraModeKind
    {
        Default = 0,
        Gameplay = 1,
        Debug = 3,
        ThirdPerson = 4,
    }

    public sealed class ThirdPersonSettings
    {
        public bool Enabled { get; }
        public string ToggleKeyName { get; }
        public int ToggleVirtualKey { get; }
        public bool ToggleKeyUsedFallback { get; }
        public float Distance { get; }
        public float HeightOffset { get; }
        public float LookAtHeight { get; }
        public float RightShoulderOffset { get; }
        public float Fov { get; }
        public float MouseSensitivity { get; }
        public bool DisableCurvedWorld { get; }
        public bool DisableDof { get; }
        public bool DisableFaderGroups { get; }
        public int SanitizedFieldCount { get; }

        public ThirdPersonSettings(
            bool enabled,
            string toggleKeyName,
            int toggleVirtualKey,
            bool toggleKeyUsedFallback,
            float distance,
            float heightOffset,
            float lookAtHeight,
            float rightShoulderOffset,
            float fov,
            float mouseSensitivity,
            bool disableCurvedWorld,
            bool disableDof,
            bool disableFaderGroups,
            int sanitizedFieldCount)
        {
            Enabled = enabled;
            ToggleKeyName = toggleKeyName;
            ToggleVirtualKey = toggleVirtualKey;
            ToggleKeyUsedFallback = toggleKeyUsedFallback;
            Distance = distance;
            HeightOffset = heightOffset;
            LookAtHeight = lookAtHeight;
            RightShoulderOffset = rightShoulderOffset;
            Fov = fov;
            MouseSensitivity = mouseSensitivity;
            DisableCurvedWorld = disableCurvedWorld;
            DisableDof = disableDof;
            DisableFaderGroups = disableFaderGroups;
            SanitizedFieldCount = sanitizedFieldCount;
        }
    }

    public readonly struct DerivedConfigProfile
    {
        public float DefaultDistance { get; }
        public float DefaultHeight { get; }
        public float LookAtHeight { get; }
        public float MinDistance { get; }
        public float MaxDistance { get; }
        public float MovementLagSpeed { get; }
        public float HorizontalLagMultiplier { get; }
        public bool UseDirectInput { get; }
        public float RotationLagSpeed { get; }
        public float MouseSensitivityX { get; }
        public float MouseSensitivityY { get; }
        public float GamepadSensitivityX { get; }
        public float GamepadSensitivityY { get; }
        public float MinPitch { get; }
        public float MaxPitch { get; }
        public bool EnableAutoCenter { get; }
        public float AutoCenterDelay { get; }
        public float AutoCenterSpeed { get; }
        public float RecentInputThreshold { get; }
        public float CollisionRadius { get; }
        public float CollisionSmoothTime { get; }
        public float CharacterPositionSmoothSpeed { get; }
        public float CharacterPositionSmoothSpeedTowardCamera { get; }
        public float CharacterRotationSmoothSpeed { get; }
        public float PositionSmoothBlendSpeed { get; }
        public float EdgeViewportThreshold { get; }
        public bool EnableViewportFraming { get; }
        public float ViewportFramingStrength { get; }
        public float TargetingFollowSpeedMultiplier { get; }
        public float TargetingFollowSmoothTime { get; }
        public float HardLockMaxDistance { get; }
        public float SoftLockMaxDistance { get; }
        public float CombatDistance { get; }
        public float CombatHeight { get; }
        public float CombatLookAtHeight { get; }
        public float CombatTransitionSpeed { get; }
        public float LockOnOffsetX { get; }
        public float LockOnOffsetY { get; }
        public float LockOnOffsetZ { get; }
        public bool UseCustomFov { get; }
        public float ThirdPersonFov { get; }
        public bool DisableDof { get; }
        public bool DisableFaderGroups { get; }
        public bool DisableCurvedWorld { get; }
        public float LockOnLookBlendSpeed { get; }
        public float LockOnBlendDuration { get; }

        public DerivedConfigProfile(ThirdPersonSettings settings)
        {
            DefaultDistance = settings.Distance;
            DefaultHeight = settings.HeightOffset;
            LookAtHeight = settings.LookAtHeight;
            MinDistance = MathF.Max(1.0f, MathF.Min(settings.Distance * 0.5f, settings.Distance - 0.5f));
            MaxDistance = MathF.Max(settings.Distance + 2.5f, 8.0f);
            MovementLagSpeed = 12.0f;
            HorizontalLagMultiplier = 1.0f;
            UseDirectInput = true;
            RotationLagSpeed = 18.0f;
            MouseSensitivityX = settings.MouseSensitivity;
            MouseSensitivityY = MathF.Max(0.1f, settings.MouseSensitivity * 0.8f);
            GamepadSensitivityX = 140.0f;
            GamepadSensitivityY = 110.0f;
            MinPitch = -35.0f;
            MaxPitch = 65.0f;
            EnableAutoCenter = false;
            AutoCenterDelay = 2.5f;
            AutoCenterSpeed = 3.0f;
            RecentInputThreshold = 0.25f;
            CollisionRadius = 0.28f;
            CollisionSmoothTime = 0.08f;
            CharacterPositionSmoothSpeed = 14.0f;
            CharacterPositionSmoothSpeedTowardCamera = 10.0f;
            CharacterRotationSmoothSpeed = 12.0f;
            PositionSmoothBlendSpeed = 10.0f;
            EdgeViewportThreshold = 0.15f;
            EnableViewportFraming = true;
            ViewportFramingStrength = 0.35f;
            TargetingFollowSpeedMultiplier = 1.35f;
            TargetingFollowSmoothTime = 0.12f;
            HardLockMaxDistance = 18.0f;
            SoftLockMaxDistance = 12.0f;
            CombatDistance = MathF.Min(MaxDistance, settings.Distance + 0.6f);
            CombatHeight = settings.HeightOffset + 0.15f;
            CombatLookAtHeight = settings.LookAtHeight;
            CombatTransitionSpeed = 6.0f;
            LockOnOffsetX = settings.RightShoulderOffset;
            LockOnOffsetY = 0.25f;
            LockOnOffsetZ = 0.0f;
            UseCustomFov = true;
            ThirdPersonFov = settings.Fov;
            DisableDof = settings.DisableDof;
            DisableFaderGroups = settings.DisableFaderGroups;
            DisableCurvedWorld = settings.DisableCurvedWorld;
            LockOnLookBlendSpeed = 8.0f;
            LockOnBlendDuration = 0.35f;
        }
    }

    public readonly struct ToggleSafetyContext
    {
        public bool PluginEnabled { get; }
        public bool HasCamera { get; }
        public bool IsLocalCamera { get; }
        public bool CameraActiveAndEnabled { get; }
        public bool HasTarget { get; }
        public bool IsMenuOpen { get; }
        public bool IsOverlayBlocking { get; }
        public bool IsInCinematic { get; }
        public float CinematicWeight { get; }
        public CameraModeKind CurrentMode { get; }

        public ToggleSafetyContext(
            bool pluginEnabled,
            bool hasCamera,
            bool isLocalCamera,
            bool cameraActiveAndEnabled,
            bool hasTarget,
            bool isMenuOpen,
            bool isOverlayBlocking,
            bool isInCinematic,
            float cinematicWeight,
            CameraModeKind currentMode)
        {
            PluginEnabled = pluginEnabled;
            HasCamera = hasCamera;
            IsLocalCamera = isLocalCamera;
            CameraActiveAndEnabled = cameraActiveAndEnabled;
            HasTarget = hasTarget;
            IsMenuOpen = isMenuOpen;
            IsOverlayBlocking = isOverlayBlocking;
            IsInCinematic = isInCinematic;
            CinematicWeight = cinematicWeight;
            CurrentMode = currentMode;
        }
    }

    public readonly struct ToggleDecision
    {
        public bool Allowed { get; }
        public CameraModeKind TargetMode { get; }
        public string Reason { get; }

        public ToggleDecision(bool allowed, CameraModeKind targetMode, string reason)
        {
            Allowed = allowed;
            TargetMode = targetMode;
            Reason = reason;
        }
    }

    public readonly struct ShoulderShiftResult
    {
        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public bool Applied { get; }

        public ShoulderShiftResult(float x, float y, float z, bool applied)
        {
            X = x;
            Y = y;
            Z = z;
            Applied = applied;
        }
    }

    public static class ThirdPersonPolicy
    {
        public const string Version = "0.1.0-combo.20261203-1";
        public const string CategoryId = "NRFWThirdPerson";
        public const string ExpectedSteamBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedMetadataSize = 31206504L;

        public const string DefaultToggleKeyName = "F7";
        public const int DefaultToggleVirtualKey = 0x76;
        public const long DefaultToggleCooldownMs = 250L;

        public const float DefaultDistance = 4.2f;
        public const float MinDistanceLimit = 1.5f;
        public const float MaxDistanceLimit = 12.0f;

        public const float DefaultHeightOffset = 1.65f;
        public const float MinHeightOffsetLimit = 0.4f;
        public const float MaxHeightOffsetLimit = 5.0f;

        public const float DefaultLookAtHeight = 1.45f;
        public const float MinLookAtHeightLimit = 0.4f;
        public const float MaxLookAtHeightLimit = 4.0f;

        public const float DefaultRightShoulderOffset = 0.55f;
        public const float MinShoulderOffsetLimit = -2.5f;
        public const float MaxShoulderOffsetLimit = 2.5f;

        public const float DefaultFov = 65.0f;
        public const float MinFovLimit = 35.0f;
        public const float MaxFovLimit = 110.0f;

        public const float DefaultMouseSensitivity = 2.0f;
        public const float MinMouseSensitivityLimit = 0.1f;
        public const float MaxMouseSensitivityLimit = 20.0f;

        public const float CinematicBlockThreshold = 0.05f;
        public const int VkShift = 0x10;
        public const int VkControl = 0x11;
        public const int VkAlt = 0x12;

        // Direct quick-key (F7) must never fire on modifier chords such as Ctrl+F7 (Allies).
        public static bool IsBareHotkeyPressed(bool keyDown, bool ctrlDown, bool altDown, bool shiftDown) =>
            keyDown && !ctrlDown && !altDown && !shiftDown;

        internal static bool KeyConflicts(int vk, string binding, int fallback) =>
            vk == (TryParseVirtualKey(binding, out int key, out _) ? key : fallback);

        public static readonly string[] DefaultCollisionLayerNames =
        {
            "Default",
            "LevelCollision",
            "Solids",
            "LevelCollisionNoFade",
            "Destructible",
            "HousingFloor",
        };

        private static readonly Dictionary<string, (int Vk, string Canonical)> NamedKeys =
            new Dictionary<string, (int, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["F1"] = (0x70, "F1"),
                ["F2"] = (0x71, "F2"),
                ["F3"] = (0x72, "F3"),
                ["F4"] = (0x73, "F4"),
                ["F5"] = (0x74, "F5"),
                ["F6"] = (0x75, "F6"),
                ["F7"] = (0x76, "F7"),
                ["F8"] = (0x77, "F8"),
                ["F9"] = (0x78, "F9"),
                ["F10"] = (0x79, "F10"),
                ["F11"] = (0x7A, "F11"),
                ["F12"] = (0x7B, "F12"),
                ["TAB"] = (0x09, "Tab"),
                ["INSERT"] = (0x2D, "Insert"),
                ["DELETE"] = (0x2E, "Delete"),
                ["HOME"] = (0x24, "Home"),
                ["END"] = (0x23, "End"),
                ["PAGEUP"] = (0x21, "PageUp"),
                ["PAGEDOWN"] = (0x22, "PageDown"),
                ["BACKQUOTE"] = (0xC0, "Backquote"),
                ["TILDE"] = (0xC0, "Backquote"),
                ["OEM3"] = (0xC0, "Backquote"),
                ["NUMPAD0"] = (0x60, "Numpad0"),
                ["NUMPAD1"] = (0x61, "Numpad1"),
                ["NUMPAD2"] = (0x62, "Numpad2"),
                ["NUMPAD3"] = (0x63, "Numpad3"),
                ["NUMPAD4"] = (0x64, "Numpad4"),
                ["NUMPAD5"] = (0x65, "Numpad5"),
                ["NUMPAD6"] = (0x66, "Numpad6"),
                ["NUMPAD7"] = (0x67, "Numpad7"),
                ["NUMPAD8"] = (0x68, "Numpad8"),
                ["NUMPAD9"] = (0x69, "Numpad9"),
            };

        public static bool TryParseVirtualKey(string raw, out int virtualKey, out string canonicalName)
        {
            virtualKey = 0;
            canonicalName = "";
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string trimmed = raw.Trim();
            if (NamedKeys.TryGetValue(trimmed, out var named))
            {
                virtualKey = named.Vk;
                canonicalName = named.Canonical;
                return true;
            }

            if (trimmed.Length == 1)
            {
                char ch = char.ToUpperInvariant(trimmed[0]);
                if (ch >= 'A' && ch <= 'Z')
                {
                    virtualKey = ch;
                    canonicalName = ch.ToString();
                    return true;
                }

                if (ch >= '0' && ch <= '9')
                {
                    virtualKey = ch;
                    canonicalName = ch.ToString();
                    return true;
                }
            }

            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(trimmed.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int hexVk) &&
                hexVk >= 0x08 && hexVk <= 0xFE)
            {
                virtualKey = hexVk;
                canonicalName = "0x" + hexVk.ToString("X2", CultureInfo.InvariantCulture);
                return true;
            }

            return false;
        }

        public static ThirdPersonSettings NormalizeSettings(
            bool enabled,
            string toggleKey,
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
            int sanitized = 0;
            bool keyFallback = false;
            if (!TryParseVirtualKey(toggleKey, out int vk, out string keyName))
            {
                vk = DefaultToggleVirtualKey;
                keyName = DefaultToggleKeyName;
                keyFallback = true;
                sanitized++;
            }

            float normDistance = SanitizeFloat(distance, DefaultDistance, MinDistanceLimit, MaxDistanceLimit, ref sanitized);
            float normHeight = SanitizeFloat(heightOffset, DefaultHeightOffset, MinHeightOffsetLimit, MaxHeightOffsetLimit, ref sanitized);
            float normLookAt = SanitizeFloat(lookAtHeight, DefaultLookAtHeight, MinLookAtHeightLimit, MaxLookAtHeightLimit, ref sanitized);
            float normShoulder = SanitizeFloat(rightShoulderOffset, DefaultRightShoulderOffset, MinShoulderOffsetLimit, MaxShoulderOffsetLimit, ref sanitized);
            float normFov = SanitizeFloat(fov, DefaultFov, MinFovLimit, MaxFovLimit, ref sanitized);
            float normSens = SanitizeFloat(mouseSensitivity, DefaultMouseSensitivity, MinMouseSensitivityLimit, MaxMouseSensitivityLimit, ref sanitized);

            return new ThirdPersonSettings(
                enabled,
                keyName,
                vk,
                keyFallback,
                normDistance,
                normHeight,
                normLookAt,
                normShoulder,
                normFov,
                normSens,
                disableCurvedWorld,
                disableDof,
                disableFaderGroups,
                sanitized);
        }

        public static DerivedConfigProfile BuildConfigProfile(ThirdPersonSettings settings) =>
            new DerivedConfigProfile(settings);

        public static float FallbackPositive(float existing, float fallback) =>
            float.IsFinite(existing) && existing > 0.0001f ? existing : fallback;

        public static ShoulderShiftResult ApplyHorizontalShoulderOffset(
            float posX,
            float posY,
            float posZ,
            float lookX,
            float lookY,
            float lookZ,
            float rightOffset)
        {
            if (!float.IsFinite(posX) || !float.IsFinite(posY) || !float.IsFinite(posZ) ||
                !float.IsFinite(lookX) || !float.IsFinite(lookY) || !float.IsFinite(lookZ) ||
                !float.IsFinite(rightOffset) || MathF.Abs(rightOffset) < 0.001f)
            {
                return new ShoulderShiftResult(posX, posY, posZ, false);
            }

            // Unity left-handed coordinates: Cross(Up(0,1,0), FlatForward(lookX,0,lookZ)) = (lookZ, 0, -lookX).
            float flatSqr = lookX * lookX + lookZ * lookZ;
            if (flatSqr < 1e-6f)
            {
                return new ShoulderShiftResult(posX, posY, posZ, false);
            }

            float invLen = 1.0f / MathF.Sqrt(flatSqr);
            float rightX = lookZ * invLen;
            float rightZ = -lookX * invLen;
            return new ShoulderShiftResult(
                posX + rightX * rightOffset,
                posY,
                posZ + rightZ * rightOffset,
                true);
        }

        private static float SanitizeFloat(float value, float fallback, float min, float max, ref int sanitizedCount)
        {
            if (!float.IsFinite(value))
            {
                sanitizedCount++;
                return fallback;
            }

            if (value < min)
            {
                sanitizedCount++;
                return min;
            }

            if (value > max)
            {
                sanitizedCount++;
                return max;
            }

            return value;
        }
    }

    public sealed class KeyEdgeDetector
    {
        private readonly long _cooldownMs;
        private bool _initialized;
        private bool _wasDown;
        private long _lastTriggerMs = long.MinValue;

        public KeyEdgeDetector(long cooldownMs = ThirdPersonPolicy.DefaultToggleCooldownMs)
        {
            _cooldownMs = cooldownMs < 0 ? 0 : cooldownMs;
        }

        public bool Update(bool isKeyDown, bool isApplicationFocused, long nowMs)
        {
            if (!isApplicationFocused)
            {
                // Suppress triggers while unfocused and avoid firing immediately upon alt-tab with key held.
                _wasDown = isKeyDown;
                _initialized = true;
                return false;
            }

            if (!_initialized)
            {
                _initialized = true;
                _wasDown = isKeyDown;
                return false;
            }

            bool risingEdge = isKeyDown && !_wasDown;
            _wasDown = isKeyDown;
            if (!risingEdge) return false;

            if (_lastTriggerMs != long.MinValue && (nowMs - _lastTriggerMs) < _cooldownMs)
            {
                return false;
            }

            _lastTriggerMs = nowMs;
            return true;
        }

        public void Reset()
        {
            _initialized = false;
            _wasDown = false;
            _lastTriggerMs = long.MinValue;
        }
    }

    internal sealed class FailureBudget
    {
        private volatile int _streak;
        private int _suppressed;
        private long? _last;
        internal bool Disabled => _streak >= 8;
        internal void Success() => _streak = 0;

        internal string Fail(string site, Exception error, long now)
        {
            if (Disabled) return null;
            _streak++;
            if (!_last.HasValue) { _last = now; return site + ": " + error; }
            _suppressed++;
            if (!Disabled && now - _last.Value < 10000) return null;
            string message = (Disabled ? "DISABLED " : "") + site + "; consecutive=" + _streak + "; suppressed=" + _suppressed;
            _last = now;
            _suppressed = 0;
            return message;
        }
    }

    internal static class RequestPolicy
    {
        internal static bool Matches(long issued, long current, ulong hero, ulong actual) =>
            issued > 0 && issued == current && hero != 0 && hero == actual;
        internal static bool CanApprove(long issued, long current, ulong hero, ulong actual, bool verified, bool offline) =>
            verified && offline && Matches(issued, current, hero, actual);
    }

    public static class CameraModeStateMachine
    {
        public static ToggleDecision EvaluateToggle(ToggleSafetyContext context)
        {
            if (!context.PluginEnabled)
                return new ToggleDecision(false, context.CurrentMode, "plugin-disabled");
            if (!context.HasCamera)
                return new ToggleDecision(false, context.CurrentMode, "no-camera");
            if (!context.IsLocalCamera)
                return new ToggleDecision(false, context.CurrentMode, "non-local-camera");
            if (!context.CameraActiveAndEnabled)
                return new ToggleDecision(false, context.CurrentMode, "camera-inactive");
            if (!context.HasTarget)
                return new ToggleDecision(false, context.CurrentMode, "no-hero-target");
            if (context.IsMenuOpen)
                return new ToggleDecision(false, context.CurrentMode, "menu-open");
            if (context.IsOverlayBlocking)
                return new ToggleDecision(false, context.CurrentMode, "overlay-blocking");
            if (context.IsInCinematic || (float.IsFinite(context.CinematicWeight) && context.CinematicWeight > ThirdPersonPolicy.CinematicBlockThreshold))
                return new ToggleDecision(false, context.CurrentMode, "in-cutscene");
            if (context.CurrentMode == CameraModeKind.Debug)
                return new ToggleDecision(false, context.CurrentMode, "in-debug-camera");

            if (context.CurrentMode == CameraModeKind.ThirdPerson)
                return new ToggleDecision(true, CameraModeKind.Gameplay, "exit-third-person");

            return new ToggleDecision(true, CameraModeKind.ThirdPerson, "enter-third-person");
        }

        public static bool ShouldForceSafeExit(ToggleSafetyContext context, out string reason)
        {
            if (context.HasCamera && context.CurrentMode != CameraModeKind.ThirdPerson)
            {
                reason = "";
                return false;
            }

            if (!context.PluginEnabled)
            {
                reason = "plugin-disabled";
                return true;
            }

            if (!context.HasCamera || !context.CameraActiveAndEnabled)
            {
                reason = "camera-lost";
                return true;
            }

            if (!context.HasTarget)
            {
                reason = "hero-target-lost";
                return true;
            }

            reason = "";
            return false;
        }
    }

    public static class BuildGuardPolicy
    {
        private static readonly Regex BuildIdPattern = new Regex("\"buildid\"\\s+\"([0-9]+)\"", RegexOptions.CultureInvariant);

        public static string ParseSteamBuildId(string manifestText)
        {
            if (string.IsNullOrEmpty(manifestText)) return "";
            Match match = BuildIdPattern.Match(manifestText);
            return match.Success ? match.Groups[1].Value : "";
        }

        public static bool Validate(string buildId, long gameAssemblySize, long metadataSize, out string error)
        {
            if (!string.Equals(buildId, ThirdPersonPolicy.ExpectedSteamBuildId, StringComparison.Ordinal))
            {
                error = "Steam build mismatch: expected " + ThirdPersonPolicy.ExpectedSteamBuildId + ", got '" + (buildId ?? "") + "'.";
                return false;
            }

            if (gameAssemblySize != ThirdPersonPolicy.ExpectedGameAssemblySize)
            {
                error = "Unexpected GameAssembly.dll size for build " + ThirdPersonPolicy.ExpectedSteamBuildId + ": " + gameAssemblySize + ".";
                return false;
            }

            if (metadataSize != ThirdPersonPolicy.ExpectedMetadataSize)
            {
                error = "Unexpected global-metadata.dat size for build " + ThirdPersonPolicy.ExpectedSteamBuildId + ": " + metadataSize + ".";
                return false;
            }

            error = "";
            return true;
        }
    }
}
