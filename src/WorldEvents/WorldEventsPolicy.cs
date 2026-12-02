using System;
using System.Collections.Generic;

namespace WorldEvents
{
    internal enum ClockJumpTarget
    {
        Dawn = 0,
        Noon = 1,
        Dusk = 2,
        Midnight = 3,
    }

    internal enum WeatherPresetKind
    {
        RegionDefault = 0,
        DirectWeather = 1,
        QdbTimeOfDayPreset = 2,
    }

    internal readonly struct WeatherPresetDefinition
    {
        public readonly string Id;
        public readonly string DisplayName;
        public readonly WeatherPresetKind Kind;
        public readonly int WeatherTypeValue;
        public readonly long QdbAssetGuid;
        public readonly float WindStrength;
        public readonly float Fogginess;
        public readonly float Precipitation;
        public readonly float CloudCover;
        public readonly float Thunderness;
        public readonly float Plagued;
        public readonly float Temperature;

        public WeatherPresetDefinition(
            string id,
            string displayName,
            WeatherPresetKind kind,
            int weatherTypeValue,
            long qdbAssetGuid,
            float windStrength,
            float fogginess,
            float precipitation,
            float cloudCover,
            float thunderness,
            float plagued,
            float temperature)
        {
            Id = id;
            DisplayName = displayName;
            Kind = kind;
            WeatherTypeValue = weatherTypeValue;
            QdbAssetGuid = qdbAssetGuid;
            WindStrength = windStrength;
            Fogginess = fogginess;
            Precipitation = precipitation;
            CloudCover = cloudCover;
            Thunderness = thunderness;
            Plagued = plagued;
            Temperature = temperature;
        }
    }

    internal readonly struct AmbienceStateReference
    {
        public readonly string Key;
        public readonly string Label;
        public readonly long AssetGuid;

        public AmbienceStateReference(string key, string label, long assetGuid)
        {
            Key = key;
            Label = label;
            AssetGuid = assetGuid;
        }
    }

    internal readonly struct HookSpec
    {
        public readonly string Assembly;
        public readonly string Type;
        public readonly string Method;
        public readonly string Return;
        public readonly string[] Args;
        public readonly string CallbackType;
        public readonly string Callback;
        public readonly bool IsPrefix;

        public HookSpec(
            string assembly,
            string type,
            string method,
            string ret,
            string[] args,
            string callbackType,
            string callback,
            bool isPrefix)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            Return = ret;
            Args = args;
            CallbackType = callbackType;
            Callback = callback;
            IsPrefix = isPrefix;
        }
    }

    internal sealed class WorldEventsConfig
    {
        public bool EnableDirector = WorldEventsPolicy.DefaultEnableDirector;
        public bool PanelOpenOnStart = WorldEventsPolicy.DefaultPanelOpenOnStart;
        public bool DifficultyOverrideEnabled = WorldEventsPolicy.DefaultDifficultyOverrideEnabled;
        public int RealmDifficulty = WorldEventsPolicy.DefaultRealmDifficulty;
        public float XpMultiplier = WorldEventsPolicy.DefaultXpMultiplier;
        public float LootCountMultiplier = WorldEventsPolicy.DefaultLootCountMultiplier;
        public string EventSpawnTags = WorldEventsPolicy.DefaultEventSpawnTags;
        public float TimeSpeedMultiplier = WorldEventsPolicy.DefaultTimeSpeedMultiplier;
        public bool FreezeTime = WorldEventsPolicy.DefaultFreezeTime;
        public bool WeatherOverrideEnabled = WorldEventsPolicy.DefaultWeatherOverrideEnabled;
        public string WeatherPresetId = WorldEventsPolicy.DefaultWeatherPresetId;
        public bool EnableDeathItemDrop = WorldEventsPolicy.DefaultEnableDeathItemDrop;
        public bool DestroyBrokenTools = WorldEventsPolicy.DefaultDestroyBrokenTools;
        public bool DisableHitReactions = WorldEventsPolicy.DefaultDisableHitReactions;
        public bool AllowNegativeStamina = WorldEventsPolicy.DefaultAllowNegativeStamina;

        public WorldEventsConfig Clone() => (WorldEventsConfig)MemberwiseClone();

        public void Normalize()
        {
            RealmDifficulty = WorldEventsPolicy.ClampRealmDifficulty(RealmDifficulty);
            XpMultiplier = WorldEventsPolicy.ClampMultiplier(XpMultiplier);
            LootCountMultiplier = WorldEventsPolicy.ClampMultiplier(LootCountMultiplier);
            EventSpawnTags = WorldEventsPolicy.NormalizeTagString(EventSpawnTags);
            TimeSpeedMultiplier = WorldEventsPolicy.ClampTimeSpeedMultiplier(TimeSpeedMultiplier);
            WeatherPresetId = WorldEventsPolicy.NormalizeWeatherPresetId(WeatherPresetId);
        }

        public void ResetToVanilla()
        {
            DifficultyOverrideEnabled = WorldEventsPolicy.DefaultDifficultyOverrideEnabled;
            RealmDifficulty = WorldEventsPolicy.DefaultRealmDifficulty;
            XpMultiplier = WorldEventsPolicy.DefaultXpMultiplier;
            LootCountMultiplier = WorldEventsPolicy.DefaultLootCountMultiplier;
            EventSpawnTags = WorldEventsPolicy.DefaultEventSpawnTags;
            TimeSpeedMultiplier = WorldEventsPolicy.DefaultTimeSpeedMultiplier;
            FreezeTime = WorldEventsPolicy.DefaultFreezeTime;
            WeatherOverrideEnabled = WorldEventsPolicy.DefaultWeatherOverrideEnabled;
            WeatherPresetId = WorldEventsPolicy.DefaultWeatherPresetId;
            EnableDeathItemDrop = WorldEventsPolicy.DefaultEnableDeathItemDrop;
            DestroyBrokenTools = WorldEventsPolicy.DefaultDestroyBrokenTools;
            DisableHitReactions = WorldEventsPolicy.DefaultDisableHitReactions;
            AllowNegativeStamina = WorldEventsPolicy.DefaultAllowNegativeStamina;
        }
    }

    // Only editors receive a mutable draft. No caller can mutate the published instance or its tags.
    internal sealed class DirectorSettings
    {
        private readonly WorldEventsConfig _values;
        private readonly string[] _tags;
        internal DirectorSettings(WorldEventsConfig draft)
        {
            _values = draft.Clone();
            _values.Normalize();
            _tags = WorldEventsPolicy.ParseSpawnTags(_values.EventSpawnTags);
            Weather = WorldEventsPolicy.GetWeatherPreset(_values.WeatherPresetId);
        }
        internal WorldEventsConfig Edit() => _values.Clone();
        internal bool EnableDirector => _values.EnableDirector;
        internal bool DifficultyOverrideEnabled => _values.DifficultyOverrideEnabled;
        internal int RealmDifficulty => _values.RealmDifficulty;
        internal float XpMultiplier => _values.XpMultiplier;
        internal float LootCountMultiplier => _values.LootCountMultiplier;
        internal float TimeSpeedMultiplier => _values.TimeSpeedMultiplier;
        internal bool FreezeTime => _values.FreezeTime;
        internal bool WeatherOverrideEnabled => _values.WeatherOverrideEnabled;
        internal readonly WeatherPresetDefinition Weather;
        internal bool EnableDeathItemDrop => _values.EnableDeathItemDrop;
        internal bool DestroyBrokenTools => _values.DestroyBrokenTools;
        internal bool DisableHitReactions => _values.DisableHitReactions;
        internal bool AllowNegativeStamina => _values.AllowNegativeStamina;
        internal string EventSpawnTags => _values.EventSpawnTags;
        internal string WeatherPresetId => Weather.Id;
        internal bool NeedsCalendar(bool offline) => offline && EnableDirector &&
            (TagCount > 0 || !WorldEventsPolicy.IsVanillaMultiplier(XpMultiplier));
        internal bool ReleaseView(long ownerEpoch, DirectorSession live, long postedEpoch) =>
            ownerEpoch != live.Epoch || !live.Offline || !EnableDirector ||
            (postedEpoch == ownerEpoch && !WeatherOverrideEnabled);
        internal int TagCount => _tags.Length;
        internal string Tag(int index) => _tags[index];
        internal bool Matches(string key)
        {
            foreach (var tag in _tags)
                if (key.AsSpan().Trim().Equals(tag.AsSpan(), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    internal sealed record DirectorSession(long Epoch, bool Offline, ulong Hero)
    {
        internal bool Accepts(DirectorSession source) => Offline && Hero != 0 && ReferenceEquals(this, source);
    }

    internal sealed class HookFailures
    {
        private int _consecutive, _total, _suppressed;
        internal bool Disabled => System.Threading.Volatile.Read(ref _consecutive) >= 5;
        internal void Success() { if (_consecutive != 0 && !Disabled) System.Threading.Interlocked.Exchange(ref _consecutive, 0); }
        internal string Fail(string site, Exception error)
        {
            lock (this)
            {
                if (Disabled) return null;
                _consecutive++;
                if (++_total == 1) return $"[world-events] ERROR {site}: {error}";
                _suppressed++;
                if (!Disabled && _suppressed < 60) return null;
                string line = $"[world-events] {(Disabled ? "DISABLED" : "ERROR")} {site} suppressed={_suppressed} total={_total}";
                _suppressed = 0;
                return line;
            }
        }
    }

    internal sealed class HotkeyChordDetector
    {
        private bool _wasChordDown;

        public bool Update(bool windowFocused, bool modifierDown, bool keyDown)
        {
            if (!windowFocused)
            {
                _wasChordDown = false;
                return false;
            }

            bool chordDown = modifierDown && keyDown;
            bool risingEdge = chordDown && !_wasChordDown;
            _wasChordDown = chordDown;
            return risingEdge;
        }

        private bool _awaitRelease;
        public bool StandaloneEdge(bool available, bool modifierDown, bool keyDown)
        {
            if (!available) { _awaitRelease = true; Reset(); return false; }
            if (_awaitRelease && keyDown) return false;
            _awaitRelease = false;
            return Update(true, modifierDown, keyDown);
        }
        public void Reset() => _wasChordDown = false;
    }

    internal sealed class GameFlagToggleGuard
    {
        private readonly int _flagBit;
        private bool _captured;
        private bool _originalEnabled;
        private bool _overrideActive;

        public GameFlagToggleGuard(int flagBit)
        {
            if (flagBit <= 0 || (flagBit & (flagBit - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(flagBit), "Flag bit must be a single positive power of two.");
            _flagBit = flagBit;
        }

        public bool HasCaptured => _captured;
        public bool OriginalEnabled => _originalEnabled;
        public bool OverrideActive => _overrideActive;

        public void ResetSession()
        {
            _captured = false;
            _originalEnabled = false;
            _overrideActive = false;
        }

        public int Apply(int currentFlags, bool wantOverrideEnabled, bool desiredState)
        {
            if (!_captured)
            {
                _originalEnabled = (currentFlags & _flagBit) != 0;
                _captured = true;
            }

            if (wantOverrideEnabled)
            {
                _overrideActive = true;
                return desiredState ? (currentFlags | _flagBit) : (currentFlags & ~_flagBit);
            }

            if (_overrideActive)
            {
                _overrideActive = false;
                return _originalEnabled ? (currentFlags | _flagBit) : (currentFlags & ~_flagBit);
            }

            return currentFlags;
        }
    }

    internal static class WorldEventsPolicy
    {
        public const string Version = "0.1.0-combo.20261203-1";
        public const string PluginName = "NRFW World Events Director";
        public const string PreferenceCategory = "NRFWWorldEvents";
        public const string ExpectedBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;
        public const string VirtualEventKey = "nrfw_world_events_director";

        // Win32 virtual keys: Ctrl + F9 (zero conflict with F8 free camera / Ctrl+F7 / Ctrl+F10 / Ctrl+F11).
        public const int VkControl = 0x11;
        public const int VkF9 = 0x78;

        // Verified Quantum enum values from public build 22928553 metadata.
        public const int RealmDifficultyMin = 0; // EasyPathOfResolve
        public const int RealmDifficultyDefault = 1; // MediumPathOfCinders
        public const int RealmDifficultyMax = 2; // HardPathOfTorment

        public const int TimeOfDayDay = 0;
        public const int TimeOfDayDusk = 16;
        public const int TimeOfDayNight = 64;
        public const int TimeOfDayDawn = 128;

        public const int WeatherClear = 0;
        public const int WeatherOvercast = 1;
        public const int WeatherLightRain = 2;
        public const int WeatherHeavyRain = 3;
        public const int WeatherStorm = 4;
        public const int WeatherThunderStorm = 5;
        public const int WeatherSnow = 6;
        public const int WeatherFog = 7;

        public const int MoonGameFlagDisableHitReactions = 128;
        public const int MoonGameFlagUseRealmDifficultyOverride = 32768;

        // Safe vanilla defaults.
        public const bool DefaultEnableDirector = true;
        public const bool DefaultPanelOpenOnStart = false;
        public const bool DefaultDifficultyOverrideEnabled = false;
        public const int DefaultRealmDifficulty = RealmDifficultyDefault;
        public const float DefaultXpMultiplier = 1.0f;
        public const float DefaultLootCountMultiplier = 1.0f;
        public const string DefaultEventSpawnTags = "";
        public const float DefaultTimeSpeedMultiplier = 1.0f;
        public const bool DefaultFreezeTime = false;
        public const bool DefaultWeatherOverrideEnabled = false;
        public const string DefaultWeatherPresetId = "default";
        public const bool DefaultEnableDeathItemDrop = false;
        public const bool DefaultDestroyBrokenTools = false;
        public const bool DefaultDisableHitReactions = false;
        public const bool DefaultAllowNegativeStamina = false;

        // Clamping bounds.
        public const float MinMultiplier = 0.25f;
        public const float MaxMultiplier = 5.0f;
        public const float MinTimeSpeedMultiplier = 0.0f;
        public const float MaxTimeSpeedMultiplier = 20.0f;

        // Q16.16 fixed-point constants (Quantum Photon.Deterministic.FP).
        public const long FpOneRaw = 65536L;

        // Verified WeatherType + QDB TimeOfDayPresetData presets (public build 22928553).
        public static readonly WeatherPresetDefinition[] WeatherPresets =
        {
            new WeatherPresetDefinition("default", "区域默认 (动态天气)", WeatherPresetKind.RegionDefault, WeatherClear, 0L, 0.2f, 0.0f, 0.0f, 0.2f, 0.0f, 0.0f, 0.5f),

            // 8 verified Quantum.WeatherType states with WeatherManager WeatherSnapshot parameters.
            new WeatherPresetDefinition("weather_clear", "晴朗 Clear", WeatherPresetKind.DirectWeather, WeatherClear, 0L, 0.15f, 0.0f, 0.0f, 0.10f, 0.0f, 0.0f, 0.65f),
            new WeatherPresetDefinition("weather_overcast", "阴天 Overcast", WeatherPresetKind.DirectWeather, WeatherOvercast, 0L, 0.35f, 0.25f, 0.0f, 0.80f, 0.0f, 0.0f, 0.45f),
            new WeatherPresetDefinition("weather_light_rain", "小雨 LightRain", WeatherPresetKind.DirectWeather, WeatherLightRain, 0L, 0.45f, 0.30f, 0.35f, 0.85f, 0.05f, 0.0f, 0.40f),
            new WeatherPresetDefinition("weather_heavy_rain", "暴雨 HeavyRain", WeatherPresetKind.DirectWeather, WeatherHeavyRain, 0L, 0.70f, 0.45f, 0.85f, 0.95f, 0.25f, 0.0f, 0.35f),
            new WeatherPresetDefinition("weather_storm", "风暴 Storm", WeatherPresetKind.DirectWeather, WeatherStorm, 0L, 0.90f, 0.55f, 0.90f, 1.00f, 0.60f, 0.0f, 0.30f),
            new WeatherPresetDefinition("weather_thunderstorm", "雷暴 ThunderStorm", WeatherPresetKind.DirectWeather, WeatherThunderStorm, 0L, 1.00f, 0.50f, 1.00f, 1.00f, 1.00f, 0.0f, 0.28f),
            new WeatherPresetDefinition("weather_snow", "降雪 Snow", WeatherPresetKind.DirectWeather, WeatherSnow, 0L, 0.45f, 0.35f, 0.60f, 0.75f, 0.0f, 0.0f, 0.05f),
            new WeatherPresetDefinition("weather_fog", "浓雾 Fog", WeatherPresetKind.DirectWeather, WeatherFog, 0L, 0.20f, 0.95f, 0.0f, 0.70f, 0.0f, 0.0f, 0.35f),

            // 11 verified QDB TimeOfDayPresetData assets from quantumDatabase.bin (build 22928553).
            new WeatherPresetDefinition("qdb_day_clear", "QDB·晴日 (dayClearSky)", WeatherPresetKind.QdbTimeOfDayPreset, WeatherClear, 185973510299206240L, 0.15f, 0.0f, 0.0f, 0.10f, 0.0f, 0.0f, 0.65f),
            new WeatherPresetDefinition("qdb_day_heavy_rain", "QDB·昼雨 (dayHeavyRain)", WeatherPresetKind.QdbTimeOfDayPreset, WeatherHeavyRain, 1432580992651201032L, 0.70f, 0.45f, 0.85f, 0.95f, 0.25f, 0.0f, 0.35f),
            new WeatherPresetDefinition("qdb_sacrament_night_clear", "QDB·圣城晴夜", WeatherPresetKind.QdbTimeOfDayPreset, WeatherClear, 4394926826653302815L, 0.15f, 0.10f, 0.0f, 0.15f, 0.0f, 0.0f, 0.40f),
            new WeatherPresetDefinition("qdb_night_heavy_rain", "QDB·夜雨 (nightHeavyRain)", WeatherPresetKind.QdbTimeOfDayPreset, WeatherHeavyRain, 1836014723838315129L, 0.75f, 0.50f, 0.90f, 0.95f, 0.30f, 0.0f, 0.30f),
            new WeatherPresetDefinition("qdb_warrick_thunderstorm", "QDB·沃里克雷暴", WeatherPresetKind.QdbTimeOfDayPreset, WeatherThunderStorm, 1286895839223585303L, 1.00f, 0.55f, 1.00f, 1.00f, 1.00f, 0.0f, 0.25f),
            new WeatherPresetDefinition("qdb_coast_night_rain", "QDB·浅滩初夜雨", WeatherPresetKind.QdbTimeOfDayPreset, WeatherHeavyRain, 408343000632637607L, 0.65f, 0.45f, 0.80f, 0.90f, 0.20f, 0.0f, 0.32f),
            new WeatherPresetDefinition("qdb_enter_fortress", "QDB·要塞入口天气", WeatherPresetKind.QdbTimeOfDayPreset, WeatherOvercast, 3774694658093348746L, 0.45f, 0.35f, 0.20f, 0.85f, 0.10f, 0.0f, 0.40f),
            new WeatherPresetDefinition("qdb_fortress_elevator", "QDB·要塞升降梯天气", WeatherPresetKind.QdbTimeOfDayPreset, WeatherLightRain, 2503877228921111170L, 0.50f, 0.40f, 0.40f, 0.85f, 0.15f, 0.0f, 0.38f),
            new WeatherPresetDefinition("qdb_ship_prologue", "QDB·序章航船风暴", WeatherPresetKind.QdbTimeOfDayPreset, WeatherStorm, 3478327455644828940L, 0.95f, 0.50f, 0.95f, 1.00f, 0.75f, 0.0f, 0.28f),
            new WeatherPresetDefinition("qdb_global_default_cycle", "QDB·大世界默认循环", WeatherPresetKind.QdbTimeOfDayPreset, WeatherClear, 3650765409837355063L, 0.20f, 0.05f, 0.0f, 0.25f, 0.0f, 0.0f, 0.55f),
            new WeatherPresetDefinition("qdb_outskirts_dusk", "QDB·郊外黄昏", WeatherPresetKind.QdbTimeOfDayPreset, WeatherOvercast, 762130645075966494L, 0.30f, 0.25f, 0.0f, 0.60f, 0.0f, 0.0f, 0.45f),
        };

        // Verified QDB AmbienceStateDefinitionData baseline GUIDs (build 22928553, read-only reference for diagnostics).
        public static readonly AmbienceStateReference[] VerifiedAmbienceStates =
        {
            new AmbienceStateReference("globalStateDefault", "圣岛默认氛围态", 2637865378046839284L),
            new AmbienceStateReference("globalStateEndgame", "终局世界氛围态", 3310692547413317872L),
            new AmbienceStateReference("marinWoodsDefaultAmbienceState", "玛林森林默认氛围态", 3200105816754708177L),
            new AmbienceStateReference("boonCrucibleStateDefault", "试炼默认氛围态", 1573940258271011687L),
            new AmbienceStateReference("boonCrucibleStateDark", "试炼暗夜氛围态", 1156520404482390229L),
        };

        // Complete Harmony hook registry audited by WorldEventsHookAudit (PE metadata only).
        private const string Q = "Il2CppQuantum.";
        private const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";

        public static readonly HookSpec[] Hooks =
        {
            new HookSpec("Il2Cppmoon.quantum.forsaken", Q + "MoonQuantumGame", "OnDestroy", "Void",
                Array.Empty<string>(), "WorldEventsRuntime", "BeforeGameDestroy", isPrefix: true),
            new HookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "SystemSetup",
                "CreateSystems",
                Arrays + "Il2CppReferenceArray`1<" + Q + "SystemBase>",
                new[] { Q + "RuntimeConfig", Q + "SimulationConfig" },
                "WorldEventsRuntime",
                "AfterCreateSystems",
                isPrefix: false),
            new HookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "GameSystem",
                "Update",
                "Void",
                new[] { Q + "Frame" },
                "WorldEventsRuntime",
                "AfterGameSystemUpdate",
                isPrefix: false),
            new HookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "GameSystem",
                "UpdateTimeOfDay",
                "Void",
                new[] { Q + "Frame" },
                "WorldEventsRuntime",
                "BeforeUpdateTimeOfDay",
                isPrefix: true),
            new HookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "GameSystem",
                "UpdateTimeOfDay",
                "Void",
                new[] { Q + "Frame" },
                "WorldEventsRuntime",
                "AfterUpdateTimeOfDay",
                isPrefix: false),
            new HookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "PayloadsSystem+ExperiencePayloadSystem",
                "ResolveRequest",
                Q + "PayloadResponse",
                new[] { Q + "Frame", Q + "PayloadRequestMeta&", Q + "ExperiencePayloadRequest&" },
                "WorldEventsRuntime",
                "BeforeExperienceResolve",
                isPrefix: true),
            new HookSpec(
                "Il2Cppmoon.quantum.forsaken",
                Q + "LootSystem",
                "GetLootCountModifier",
                "Il2CppPhoton.Deterministic.FP",
                new[] { Q + "Frame", Q + "EntityRef" },
                "WorldEventsRuntime",
                "AfterGetLootCountModifier",
                isPrefix: false),
            new HookSpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.Events.EventCalendarService",
                "GetActiveXpMultiplier",
                "System.Int32",
                new[] { "Il2CppSystem.DateTime" },
                "WorldEventsRuntime",
                "AfterGetActiveXpMultiplier",
                isPrefix: false),
            new HookSpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.Events.EventCalendarService",
                "IsEventActive",
                "System.Boolean",
                new[] { "System.String", "Il2CppSystem.DateTime" },
                "WorldEventsRuntime",
                "AfterIsEventActive",
                isPrefix: false),
            new HookSpec(
                "Il2Cpp__forsaken",
                "Il2Cppframeworks.weather.WeatherManager",
                "Tick",
                "Void",
                new[] { "Il2CppMoon.TheLoop.ViewFrame", Q + "Frame" },
                "WorldEventsRuntime",
                "AfterWeatherManagerTick",
                isPrefix: false),
            new HookSpec(
                "Il2Cpp__forsaken",
                "Il2Cppframeworks.weather.WeatherManager",
                "Dispose",
                "Void",
                new[] { "Il2CppMoon.TheLoop.ViewFrame" },
                "WorldEventsRuntime",
                "BeforeWeatherManagerDispose",
                isPrefix: true),
        };

        public static int ClampRealmDifficulty(int value)
        {
            if (value < RealmDifficultyMin) return RealmDifficultyMin;
            if (value > RealmDifficultyMax) return RealmDifficultyMax;
            return value;
        }

        public static float ClampMultiplier(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return DefaultXpMultiplier;
            if (value < MinMultiplier) return MinMultiplier;
            if (value > MaxMultiplier) return MaxMultiplier;
            return (float)Math.Round(value, 2, MidpointRounding.AwayFromZero);
        }

        public static float ClampTimeSpeedMultiplier(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return DefaultTimeSpeedMultiplier;
            if (value < MinTimeSpeedMultiplier) return MinTimeSpeedMultiplier;
            if (value > MaxTimeSpeedMultiplier) return MaxTimeSpeedMultiplier;
            return (float)Math.Round(value, 2, MidpointRounding.AwayFromZero);
        }

        public static bool IsVanillaMultiplier(float multiplier)
            => Math.Abs(ClampMultiplier(multiplier) - 1.0f) < 0.005f;

        public static bool IsVanillaTimeSpeed(float speedMultiplier, bool freezeTime)
            => !freezeTime && Math.Abs(ClampTimeSpeedMultiplier(speedMultiplier) - 1.0f) < 0.005f;

        public static int ToCalendarIntXpMultiplier(float xpMultiplier)
        {
            float clamped = ClampMultiplier(xpMultiplier);
            int rounded = (int)Math.Round(clamped, MidpointRounding.AwayFromZero);
            if (rounded < 1) return 1;
            if (rounded > 5) return 5;
            return rounded;
        }

        public static long ScaleFixedPointRaw(long rawValue, float multiplier)
        {
            if (rawValue <= 0) return rawValue;
            float clamped = ClampMultiplier(multiplier);
            if (Math.Abs(clamped - 1.0f) < 0.005f) return rawValue;
            double scaled = Math.Round(rawValue * (double)clamped, MidpointRounding.AwayFromZero);
            if (scaled < 1.0) return 1L;
            if (scaled > long.MaxValue) return long.MaxValue;
            return (long)scaled;
        }

        public static long ScaleSpeedFixedPointRaw(long baseRawValue, float speedMultiplier, bool freezeTime)
        {
            if (freezeTime) return 0L;
            float clamped = ClampTimeSpeedMultiplier(speedMultiplier);
            if (clamped <= 0.0001f) return 0L;
            if (Math.Abs(clamped - 1.0f) < 0.005f) return baseRawValue;
            double scaled = Math.Round(baseRawValue * (double)clamped, MidpointRounding.AwayFromZero);
            if (scaled < 0.0) return 0L;
            if (scaled > long.MaxValue) return long.MaxValue;
            return (long)scaled;
        }

        public static double ComputeClockTarget(
            ClockJumpTarget target,
            double dawnStart,
            double dayStart,
            double duskStart,
            double nightStart,
            double range)
        {
            if (double.IsNaN(range) || double.IsInfinity(range) || range <= 0.0001)
            {
                return target switch
                {
                    ClockJumpTarget.Dawn => 0.25,
                    ClockJumpTarget.Noon => 0.50,
                    ClockJumpTarget.Dusk => 0.75,
                    _ => 0.0,
                };
            }

            double nudge = range * 0.02;
            return target switch
            {
                ClockJumpTarget.Dawn => WrapPositive(dawnStart + nudge, range),
                ClockJumpTarget.Noon => WrapMidpoint(dayStart, duskStart, range),
                ClockJumpTarget.Dusk => WrapPositive(duskStart + nudge, range),
                _ => WrapMidpoint(nightStart, dawnStart, range),
            };
        }

        public static string FormatClock24(double currentTime, double range)
        {
            if (double.IsNaN(currentTime) || double.IsInfinity(currentTime) || double.IsNaN(range) || double.IsInfinity(range) || range <= 0.0001)
                return "--:--";

            double wrapped = WrapPositive(currentTime, range);
            double totalMinutes = (wrapped / range) * 24.0 * 60.0;
            int mins = (int)Math.Floor(totalMinutes + 1e-6) % (24 * 60);
            if (mins < 0) mins += 24 * 60;
            return $"{mins / 60:00}:{mins % 60:00}";
        }

        public static string GetDifficultyLabel(int difficulty) => ClampRealmDifficulty(difficulty) switch
        {
            0 => "决意之路 (Easy)",
            2 => "苦难之路 (Hard)",
            _ => "余烬之路 (Medium)",
        };

        public static string GetTimeOfDayLabel(int todValue) => todValue switch
        {
            TimeOfDayDawn => "黎明 Dawn",
            TimeOfDayDay => "白昼 Day",
            TimeOfDayDusk => "黄昏 Dusk",
            TimeOfDayNight => "黑夜 Night",
            _ => $"未知 ({todValue})",
        };

        public static string GetWeatherTypeLabel(int weatherValue) => weatherValue switch
        {
            WeatherClear => "晴朗 Clear",
            WeatherOvercast => "阴天 Overcast",
            WeatherLightRain => "小雨 LightRain",
            WeatherHeavyRain => "暴雨 HeavyRain",
            WeatherStorm => "风暴 Storm",
            WeatherThunderStorm => "雷暴 ThunderStorm",
            WeatherSnow => "降雪 Snow",
            WeatherFog => "浓雾 Fog",
            _ => $"未知 ({weatherValue})",
        };

        public static string NormalizeWeatherPresetId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return DefaultWeatherPresetId;
            string trimmed = id.Trim();
            for (int i = 0; i < WeatherPresets.Length; i++)
            {
                if (string.Equals(WeatherPresets[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                    return WeatherPresets[i].Id;
            }
            return DefaultWeatherPresetId;
        }

        public static WeatherPresetDefinition GetWeatherPreset(string id)
        {
            string normalized = NormalizeWeatherPresetId(id);
            for (int i = 0; i < WeatherPresets.Length; i++)
            {
                if (string.Equals(WeatherPresets[i].Id, normalized, StringComparison.OrdinalIgnoreCase))
                    return WeatherPresets[i];
            }
            return WeatherPresets[0];
        }

        public static string[] ParseSpawnTags(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
            string[] parts = raw.Split(new[] { ',', ';', '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string tag = parts[i].Trim();
                if (tag.Length > 0 && seen.Add(tag))
                    list.Add(tag);
            }
            return list.ToArray();
        }

        public static string NormalizeTagString(string raw)
        {
            string[] tags = ParseSpawnTags(raw);
            return tags.Length == 0 ? string.Empty : string.Join(",", tags);
        }

        public static bool MatchesSpawnTagOrEventKey(string candidateKey, string rawTags)
        {
            if (string.IsNullOrWhiteSpace(candidateKey) || string.IsNullOrWhiteSpace(rawTags))
                return false;
            string key = candidateKey.Trim();
            string[] tags = ParseSpawnTags(rawTags);
            for (int i = 0; i < tags.Length; i++)
            {
                if (string.Equals(tags[i], key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static double WrapPositive(double value, double range)
        {
            double m = value % range;
            return m < 0.0 ? m + range : m;
        }

        private static double WrapMidpoint(double start, double end, double range)
        {
            double s = WrapPositive(start, range);
            double e = WrapPositive(end, range);
            double span = e >= s ? (e - s) : (range - s + e);
            return WrapPositive(s + span * 0.5, range);
        }
    }
}
