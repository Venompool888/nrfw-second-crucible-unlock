using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Il2Cppframeworks.weather;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Events;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;

namespace WorldEvents
{
    internal readonly struct RuntimeTelemetrySnapshot
    {
        public readonly bool HasSimulation;
        public readonly bool IsOffline;
        public readonly int RealmDifficulty;
        public readonly int VanillaRealmDifficulty;
        public readonly string Clock24;
        public readonly string PersistentClock;
        public readonly int TimeOfDayEnum;
        public readonly float TimeSpeed;
        public readonly int WeatherEnum;
        public readonly bool HasWeatherManager;
        public readonly int CalendarEventCount;
        public readonly string RegionName;
        public readonly int ExperienceScaledCount;
        public readonly int LootScaledCount;

        public RuntimeTelemetrySnapshot(
            bool hasSimulation,
            bool isOffline,
            int realmDifficulty,
            int vanillaRealmDifficulty,
            string clock24,
            string persistentClock,
            int timeOfDayEnum,
            float timeSpeed,
            int weatherEnum,
            bool hasWeatherManager,
            int calendarEventCount,
            string regionName,
            int experienceScaledCount,
            int lootScaledCount)
        {
            HasSimulation = hasSimulation;
            IsOffline = isOffline;
            RealmDifficulty = realmDifficulty;
            VanillaRealmDifficulty = vanillaRealmDifficulty;
            Clock24 = clock24;
            PersistentClock = persistentClock;
            TimeOfDayEnum = timeOfDayEnum;
            TimeSpeed = timeSpeed;
            WeatherEnum = weatherEnum;
            HasWeatherManager = hasWeatherManager;
            CalendarEventCount = calendarEventCount;
            RegionName = regionName;
            ExperienceScaledCount = experienceScaledCount;
            LootScaledCount = lootScaledCount;
        }
    }

    internal static unsafe class WorldEventsRuntime
    {
        private static readonly object StateLock = new object();

        private static HarmonyLib.Harmony _harmony;
        private static Action<string> _log;
        private static bool _installed;
        private static bool _enabled;
        private static readonly WorldEventsConfig Config = new WorldEventsConfig();

        // Queued one-shot director actions processed deterministically inside offline Quantum tick.
        private static volatile int _pendingClockJump = -1;
        private static long _pendingQdbPresetGuid;
        private static volatile bool _pendingRestoreRegionDefault;
        private static volatile bool _pendingRestoreDifficulty;
        private static volatile bool _calendarDirty = true;

        // Per-session captured vanilla baselines (reset on every SystemSetup.CreateSystems).
        private static bool _sessionCaptured;
        private static bool _lastSessionOffline;
        private static bool _coOpSuspendLogged;
        private static RealmDifficulty _vanillaDifficulty = RealmDifficulty.MediumPathOfCinders;
        private static bool _difficultyOverrideApplied;
        private static readonly GameFlagToggleGuard DifficultyFlagGuard = new GameFlagToggleGuard(WorldEventsPolicy.MoonGameFlagUseRealmDifficultyOverride);
        private static readonly GameFlagToggleGuard HitReactionFlagGuard = new GameFlagToggleGuard(WorldEventsPolicy.MoonGameFlagDisableHitReactions);

        private static bool _timeBaselineCaptured;
        private static long _vanillaTimeSpeedRaw = WorldEventsPolicy.FpOneRaw;
        private static bool _timeSpeedOverrideApplied;
        private static long _frozenTimeRaw = -1;

        private static WeatherType _vanillaWeather = WeatherType.Clear;
        private static bool _weatherQuantumOverrideApplied;
        private static WeatherManager _weatherManager;
        private static bool _weatherManagerBaselineCaptured;
        private static bool _vanillaAllowCycling = true;
        private static bool _vanillaForceDynamicWeather;
        private static bool _weatherManagerOverrideApplied;

        private static bool _simConfigBaselineCaptured;
        private static bool _vanillaDeathItemDrop;
        private static bool _vanillaDestroyBrokenTools;
        private static bool _vanillaAllowNegativeStamina;
        private static bool _simConfigOverrideApplied;

        // Telemetry for IMGUI display.
        private static RuntimeTelemetrySnapshot _telemetry = new RuntimeTelemetrySnapshot(
            hasSimulation: false,
            isOffline: false,
            realmDifficulty: WorldEventsPolicy.DefaultRealmDifficulty,
            vanillaRealmDifficulty: WorldEventsPolicy.DefaultRealmDifficulty,
            clock24: "--:--",
            persistentClock: "--:--",
            timeOfDayEnum: WorldEventsPolicy.TimeOfDayDay,
            timeSpeed: 1.0f,
            weatherEnum: WorldEventsPolicy.WeatherClear,
            hasWeatherManager: false,
            calendarEventCount: 0,
            regionName: "未知区域",
            experienceScaledCount: 0,
            lootScaledCount: 0);

        private static int _experienceScaledCount;
        private static int _lootScaledCount;
        private static int _telemetryTickCounter;
        private static int _errorLogCount;

        public static bool IsInstalled => _installed;
        public static RuntimeTelemetrySnapshot Telemetry => _telemetry;

        public static WorldEventsConfig SnapshotConfig()
        {
            lock (StateLock)
            {
                return new WorldEventsConfig
                {
                    EnableDirector = Config.EnableDirector,
                    PanelOpenOnStart = Config.PanelOpenOnStart,
                    DifficultyOverrideEnabled = Config.DifficultyOverrideEnabled,
                    RealmDifficulty = Config.RealmDifficulty,
                    XpMultiplier = Config.XpMultiplier,
                    LootCountMultiplier = Config.LootCountMultiplier,
                    EventSpawnTags = Config.EventSpawnTags,
                    TimeSpeedMultiplier = Config.TimeSpeedMultiplier,
                    FreezeTime = Config.FreezeTime,
                    WeatherOverrideEnabled = Config.WeatherOverrideEnabled,
                    WeatherPresetId = Config.WeatherPresetId,
                    EnableDeathItemDrop = Config.EnableDeathItemDrop,
                    DestroyBrokenTools = Config.DestroyBrokenTools,
                    DisableHitReactions = Config.DisableHitReactions,
                    AllowNegativeStamina = Config.AllowNegativeStamina,
                };
            }
        }

        public static void LoadInitialConfig(WorldEventsConfig initial)
        {
            lock (StateLock)
            {
                CopyConfig(initial, Config);
                Config.Normalize();
                _calendarDirty = true;
            }
        }

        public static void UpdateConfig(Action<WorldEventsConfig> mutator)
        {
            if (mutator == null) return;
            lock (StateLock)
            {
                mutator(Config);
                Config.Normalize();
                _calendarDirty = true;
            }
        }

        public static void RequestClockJump(ClockJumpTarget target)
        {
            _pendingClockJump = (int)target;
            Log("[module-b] queued clock jump: " + target);
        }

        public static void RequestApplyWeatherPreset(string presetId)
        {
            WeatherPresetDefinition preset = WorldEventsPolicy.GetWeatherPreset(presetId);
            if (preset.Kind == WeatherPresetKind.RegionDefault)
            {
                RequestRestoreRegionDefault();
                return;
            }

            UpdateConfig(c =>
            {
                c.WeatherPresetId = preset.Id;
                c.WeatherOverrideEnabled = true;
            });

            if (preset.Kind == WeatherPresetKind.QdbTimeOfDayPreset && preset.QdbAssetGuid > 0)
            {
                System.Threading.Interlocked.Exchange(ref _pendingQdbPresetGuid, preset.QdbAssetGuid);
            }

            Log("[module-b] selected weather preset: " + preset.Id + " (kind=" + preset.Kind + ", guid=" + preset.QdbAssetGuid + ")");
        }

        public static void RequestRestoreRegionDefault()
        {
            UpdateConfig(c =>
            {
                c.WeatherOverrideEnabled = false;
                c.WeatherPresetId = WorldEventsPolicy.DefaultWeatherPresetId;
            });
            System.Threading.Interlocked.Exchange(ref _pendingQdbPresetGuid, 0L);
            _pendingRestoreRegionDefault = true;
            Log("[module-b] queued region default weather & ambience restore");
        }

        public static void RequestRestoreVanillaDifficulty()
        {
            UpdateConfig(c =>
            {
                c.DifficultyOverrideEnabled = false;
                c.RealmDifficulty = (int)_vanillaDifficulty;
            });
            _pendingRestoreDifficulty = true;
            Log("[module-a] queued vanilla difficulty restore");
        }

        public static void RequestResetAllToVanilla()
        {
            UpdateConfig(c => c.ResetToVanilla());
            _pendingClockJump = -1;
            System.Threading.Interlocked.Exchange(ref _pendingQdbPresetGuid, 0L);
            _pendingRestoreDifficulty = true;
            _pendingRestoreRegionDefault = true;
            Log("[world-events] queued full reset to vanilla defaults");
        }

        public static bool Install(Action<string> log)
        {
            _log = log;
            _harmony = new HarmonyLib.Harmony("NRFW.WorldEvents");
            try
            {
                Patch(typeof(SystemSetup), nameof(SystemSetup.CreateSystems),
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    postfix: nameof(AfterCreateSystems),
                    returns: typeof(Il2CppReferenceArray<SystemBase>));

                Patch(typeof(GameSystem), nameof(GameSystem.Update),
                    new[] { typeof(Frame) },
                    postfix: nameof(AfterGameSystemUpdate));

                Patch(typeof(GameSystem), nameof(GameSystem.UpdateTimeOfDay),
                    new[] { typeof(Frame) },
                    prefix: nameof(BeforeUpdateTimeOfDay),
                    postfix: nameof(AfterUpdateTimeOfDay));

                Patch(typeof(PayloadsSystem.ExperiencePayloadSystem), nameof(PayloadsSystem.ExperiencePayloadSystem.ResolveRequest),
                    new[] { typeof(Frame), typeof(PayloadRequestMeta).MakeByRefType(), typeof(ExperiencePayloadRequest).MakeByRefType() },
                    prefix: nameof(BeforeExperienceResolve),
                    returns: typeof(PayloadResponse));

                Patch(typeof(LootSystem), nameof(LootSystem.GetLootCountModifier),
                    new[] { typeof(Frame), typeof(EntityRef) },
                    postfix: nameof(AfterGetLootCountModifier),
                    returns: typeof(FP));

                Patch(typeof(EventCalendarService), nameof(EventCalendarService.GetActiveXpMultiplier),
                    new[] { typeof(Il2CppSystem.DateTime) },
                    postfix: nameof(AfterGetActiveXpMultiplier),
                    returns: typeof(int));

                Patch(typeof(EventCalendarService), nameof(EventCalendarService.IsEventActive),
                    new[] { typeof(string), typeof(Il2CppSystem.DateTime) },
                    postfix: nameof(AfterIsEventActive),
                    returns: typeof(bool));

                Patch(typeof(WeatherManager), nameof(WeatherManager.Tick),
                    new[] { typeof(ViewFrame), typeof(Frame) },
                    postfix: nameof(AfterWeatherManagerTick));

                Patch(typeof(WeatherManager), nameof(WeatherManager.Dispose),
                    new[] { typeof(ViewFrame) },
                    prefix: nameof(BeforeWeatherManagerDispose));

                _installed = true;
                _enabled = true;
                Log("[world-events] installed " + WorldEventsPolicy.Hooks.Length + " Harmony hooks cleanly");
                return true;
            }
            catch (Exception e)
            {
                _harmony.UnpatchSelf();
                _installed = false;
                _enabled = false;
                Log("[world-events] DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        public static void Uninstall()
        {
            _enabled = false;
            try
            {
                RemoveVirtualCalendarEvent();
            }
            catch { }

            try
            {
                _harmony?.UnpatchSelf();
            }
            catch { }

            _installed = false;
            _weatherManager = null;
        }

        public static void PumpMainThread()
        {
            if (!_installed || !_enabled) return;

            if (_calendarDirty)
            {
                _calendarDirty = false;
                TrySyncVirtualCalendarEvent();
            }
        }

        private static void Patch(Type targetType, string methodName, Type[] parameterTypes, string prefix = null, string postfix = null, Type returns = null)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo method = targetType.GetMethod(methodName, flags, null, parameterTypes, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(targetType.FullName, methodName);

            HarmonyMethod prefixMethod = prefix == null ? null : new HarmonyMethod(GetCallback(prefix));
            HarmonyMethod postfixMethod = postfix == null ? null : new HarmonyMethod(GetCallback(postfix));
            _harmony.Patch(method, prefix: prefixMethod, postfix: postfixMethod);
        }

        private static MethodInfo GetCallback(string name)
        {
            MethodInfo callback = typeof(WorldEventsRuntime).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
            if (callback == null) throw new MissingMethodException(typeof(WorldEventsRuntime).FullName, name);
            return callback;
        }

        // ---- Harmony Hooks ---------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || __result == null) return;
            ResetSessionBaselines();
            Log("[world-events] new Quantum simulation detected; session baselines reset");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeUpdateTimeOfDay(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || __0 == null) return;
            WorldEventsConfig cfg = SnapshotConfig();
            if (!cfg.EnableDirector) return;
            if (!IsFrameOffline(__0)) return;

            try
            {
                GameData* game = __0.GameComponent;
                if (game == null) return;

                if (!_timeBaselineCaptured)
                {
                    long rawDefault = game->DefaultTimeOfDaySpeedScale.RawValue;
                    if (rawDefault <= 0)
                    {
                        var todCfg = __0.SimulationConfig?.TimeOfDay;
                        if (todCfg != null) rawDefault = todCfg.DefaultTimeOfDaySpeedScale.RawValue;
                    }
                    if (rawDefault <= 0) rawDefault = game->TimeOfDaySpeed.RawValue;
                    if (rawDefault <= 0) rawDefault = WorldEventsPolicy.FpOneRaw;
                    _vanillaTimeSpeedRaw = rawDefault;
                    _timeBaselineCaptured = true;
                }

                if (cfg.FreezeTime || cfg.TimeSpeedMultiplier <= 0.0001f)
                {
                    _frozenTimeRaw = game->TimeOfDay.RawValue;
                    game->TimeOfDaySpeed = new FP { RawValue = 0L };
                    _timeSpeedOverrideApplied = true;
                }
                else if (!WorldEventsPolicy.IsVanillaTimeSpeed(cfg.TimeSpeedMultiplier, false))
                {
                    _frozenTimeRaw = -1;
                    long scaled = WorldEventsPolicy.ScaleSpeedFixedPointRaw(_vanillaTimeSpeedRaw, cfg.TimeSpeedMultiplier, false);
                    game->TimeOfDaySpeed = new FP { RawValue = scaled };
                    _timeSpeedOverrideApplied = true;
                }
                else if (_timeSpeedOverrideApplied)
                {
                    _frozenTimeRaw = -1;
                    game->TimeOfDaySpeed = new FP { RawValue = _vanillaTimeSpeedRaw };
                    _timeSpeedOverrideApplied = false;
                }
            }
            catch (Exception e)
            {
                LogThrottledError("BeforeUpdateTimeOfDay", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateTimeOfDay(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || __0 == null) return;
            if (_frozenTimeRaw < 0) return;
            WorldEventsConfig cfg = SnapshotConfig();
            if (!cfg.EnableDirector || !cfg.FreezeTime || !IsFrameOffline(__0)) return;

            try
            {
                GameData* game = __0.GameComponent;
                if (game != null)
                {
                    game->TimeOfDay = new FP { RawValue = _frozenTimeRaw };
                }
            }
            catch (Exception e)
            {
                LogThrottledError("AfterUpdateTimeOfDay", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGameSystemUpdate(GameSystem __instance, Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || __instance == null || __0 == null) return;

            try
            {
                bool offline = IsFrameOffline(__0);
                _lastSessionOffline = offline;

                GameData* game = __0.GameComponent;
                if (game == null) return;

                if (!offline)
                {
                    RestoreAllQuantumOverridesForNonOffline(__0, game);
                    if (!_coOpSuspendLogged)
                    {
                        _coOpSuspendLogged = true;
                        Log("[world-events] online/multiplayer session detected; runtime Quantum overrides suspended for safety");
                    }
                    if ((++_telemetryTickCounter % 15) == 0) UpdateTelemetry(__0, game, false);
                    return;
                }

                _coOpSuspendLogged = false;
                CaptureSessionBaselines(__0, game);

                WorldEventsConfig cfg = SnapshotConfig();
                if (!cfg.EnableDirector)
                {
                    RestoreAllQuantumOverridesForNonOffline(__0, game);
                    if ((++_telemetryTickCounter % 15) == 0) UpdateTelemetry(__0, game, true);
                    return;
                }

                ApplyDifficultyModule(__0, game, cfg);
                ApplyClockAndWeatherModule(__instance, __0, game, cfg);
                ApplyHardcoreRulesModule(__0, game, cfg);

                if ((++_telemetryTickCounter % 10) == 0)
                {
                    UpdateTelemetry(__0, game, true);
                }
            }
            catch (Exception e)
            {
                LogThrottledError("AfterGameSystemUpdate", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeExperienceResolve(Frame __0, ref ExperiencePayloadRequest __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || __0 == null) return;
            if (!IsFrameOffline(__0)) return;

            WorldEventsConfig cfg = SnapshotConfig();
            if (!cfg.EnableDirector || WorldEventsPolicy.IsVanillaMultiplier(cfg.XpMultiplier)) return;

            long raw = __2.Amount.RawValue;
            if (raw <= 0) return;

            long scaled = WorldEventsPolicy.ScaleFixedPointRaw(raw, cfg.XpMultiplier);
            if (scaled != raw)
            {
                __2.Amount = new FP { RawValue = scaled };
                System.Threading.Interlocked.Increment(ref _experienceScaledCount);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetLootCountModifier(Frame __0, ref FP __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || __0 == null) return;
            if (!IsFrameOffline(__0)) return;

            WorldEventsConfig cfg = SnapshotConfig();
            if (!cfg.EnableDirector || WorldEventsPolicy.IsVanillaMultiplier(cfg.LootCountMultiplier)) return;

            long raw = __result.RawValue;
            if (raw <= 0) return;

            long scaled = WorldEventsPolicy.ScaleFixedPointRaw(raw, cfg.LootCountMultiplier);
            if (scaled != raw)
            {
                __result = new FP { RawValue = scaled };
                System.Threading.Interlocked.Increment(ref _lootScaledCount);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetActiveXpMultiplier(ref int __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || !_lastSessionOffline) return;
            WorldEventsConfig cfg = SnapshotConfig();
            if (!cfg.EnableDirector || WorldEventsPolicy.IsVanillaMultiplier(cfg.XpMultiplier)) return;

            int overrideMult = WorldEventsPolicy.ToCalendarIntXpMultiplier(cfg.XpMultiplier);
            if (overrideMult > __result)
            {
                __result = overrideMult;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterIsEventActive(string __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || !_lastSessionOffline || __result) return;
            WorldEventsConfig cfg = SnapshotConfig();
            if (!cfg.EnableDirector || string.IsNullOrEmpty(cfg.EventSpawnTags)) return;

            if (WorldEventsPolicy.MatchesSpawnTagOrEventKey(__0, cfg.EventSpawnTags))
            {
                __result = true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterWeatherManagerTick(WeatherManager __instance, Frame __1)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_enabled || __instance == null) return;

            try
            {
                _weatherManager = __instance;
                if (!_weatherManagerBaselineCaptured)
                {
                    _vanillaAllowCycling = __instance.AllowCycling;
                    _vanillaForceDynamicWeather = __instance.ForceDynamicWeather;
                    _weatherManagerBaselineCaptured = true;
                }

                bool offline = __1 != null ? IsFrameOffline(__1) : _lastSessionOffline;
                WorldEventsConfig cfg = SnapshotConfig();
                if (!offline || !cfg.EnableDirector || !cfg.WeatherOverrideEnabled)
                {
                    if (_weatherManagerOverrideApplied)
                    {
                        __instance.AllowCycling = _vanillaAllowCycling;
                        __instance.ForceDynamicWeather = _vanillaForceDynamicWeather;
                        _weatherManagerOverrideApplied = false;
                        __instance.UpdateWeatherParameters();
                    }
                    return;
                }

                WeatherPresetDefinition preset = WorldEventsPolicy.GetWeatherPreset(cfg.WeatherPresetId);
                if (preset.Kind == WeatherPresetKind.RegionDefault)
                {
                    if (_weatherManagerOverrideApplied)
                    {
                        __instance.AllowCycling = _vanillaAllowCycling;
                        __instance.ForceDynamicWeather = _vanillaForceDynamicWeather;
                        _weatherManagerOverrideApplied = false;
                        __instance.UpdateWeatherParameters();
                    }
                    return;
                }

                WeatherSnapshot snapshot = __instance.CurrentWeather;
                if (snapshot != null)
                {
                    __instance.AllowCycling = false;
                    __instance.ForceDynamicWeather = false;
                    snapshot.WindStrength = preset.WindStrength;
                    snapshot.Fogginess = preset.Fogginess;
                    snapshot.Precipitation = preset.Precipitation;
                    snapshot.CloudCover = preset.CloudCover;
                    snapshot.Thunderness = preset.Thunderness;
                    snapshot.Plagued = preset.Plagued;
                    snapshot.Temperature = preset.Temperature;
                    _weatherManagerOverrideApplied = true;
                    __instance.UpdateWeatherParameters();
                }
            }
            catch (Exception e)
            {
                LogThrottledError("AfterWeatherManagerTick", e);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeWeatherManagerDispose(WeatherManager __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (ReferenceEquals(_weatherManager, __instance))
            {
                _weatherManager = null;
            }
            _weatherManagerBaselineCaptured = false;
            _weatherManagerOverrideApplied = false;
        }

        // ---- Module Implementations ------------------------------------------------------

        private static void CaptureSessionBaselines(Frame frame, GameData* game)
        {
            if (!_sessionCaptured)
            {
                _vanillaDifficulty = RealmDifficultyAPI.GetRealmDifficulty(frame);
                _vanillaWeather = game->Weather;
                _sessionCaptured = true;
                _calendarDirty = true;
                Log("[world-events] captured offline session baselines: difficulty=" + _vanillaDifficulty + "; weather=" + _vanillaWeather);
            }

            if (!_simConfigBaselineCaptured && frame.SimulationConfig != null)
            {
                var sim = frame.SimulationConfig;
                if (sim.Game != null) _vanillaDeathItemDrop = sim.Game.EnableDeathItemDrop;
                if (sim.FarmableResources != null) _vanillaDestroyBrokenTools = sim.FarmableResources.DestroyBrokenTools;
                if (sim.Stats != null) _vanillaAllowNegativeStamina = sim.Stats.AllowNegativeStamina;
                _simConfigBaselineCaptured = true;
            }
        }

        private static void ApplyDifficultyModule(Frame frame, GameData* game, WorldEventsConfig cfg)
        {
            if (_pendingRestoreDifficulty)
            {
                _pendingRestoreDifficulty = false;
                RestoreDifficulty(frame, game);
                return;
            }

            int updatedFlags = DifficultyFlagGuard.Apply((int)game->Flags, cfg.DifficultyOverrideEnabled, true);
            if (updatedFlags != (int)game->Flags)
            {
                game->Flags = (MoonGameFlags)updatedFlags;
            }

            if (cfg.DifficultyOverrideEnabled)
            {
                RealmDifficulty desired = (RealmDifficulty)WorldEventsPolicy.ClampRealmDifficulty(cfg.RealmDifficulty);
                var userConfig = frame.RuntimeConfig?.User;
                if (userConfig != null && userConfig.RealmDifficultyOverride != desired)
                {
                    userConfig.RealmDifficultyOverride = desired;
                }

                RealmDifficulty current = RealmDifficultyAPI.GetRealmDifficulty(frame);
                if (current != desired)
                {
                    RealmDifficultyAPI.SetRealmDifficulty(frame, desired);
                    Log("[module-a] realm difficulty switched: " + current + " -> " + desired);
                }
                _difficultyOverrideApplied = true;
            }
            else if (_difficultyOverrideApplied)
            {
                RestoreDifficulty(frame, game);
            }
        }

        private static void RestoreDifficulty(Frame frame, GameData* game)
        {
            int restoredFlags = DifficultyFlagGuard.Apply((int)game->Flags, false, false);
            if (restoredFlags != (int)game->Flags)
            {
                game->Flags = (MoonGameFlags)restoredFlags;
            }

            RealmDifficulty current = RealmDifficultyAPI.GetRealmDifficulty(frame);
            if (_sessionCaptured && current != _vanillaDifficulty)
            {
                RealmDifficultyAPI.SetRealmDifficulty(frame, _vanillaDifficulty);
                Log("[module-a] realm difficulty restored to vanilla: " + _vanillaDifficulty);
            }
            _difficultyOverrideApplied = false;
        }

        private static void ApplyClockAndWeatherModule(GameSystem gameSystem, Frame frame, GameData* game, WorldEventsConfig cfg)
        {
            int jumpRaw = System.Threading.Interlocked.Exchange(ref _pendingClockJump, -1);
            if (jumpRaw >= 0 && jumpRaw <= 3)
            {
                ExecuteClockJump(gameSystem, frame, game, (ClockJumpTarget)jumpRaw, cfg.FreezeTime);
            }

            long presetGuid = System.Threading.Interlocked.Exchange(ref _pendingQdbPresetGuid, 0L);
            if (presetGuid > 0)
            {
                TryApplyQdbTimeOfDayPreset(gameSystem, frame, presetGuid);
            }

            if (_pendingRestoreRegionDefault)
            {
                _pendingRestoreRegionDefault = false;
                RestoreWeatherAndRegionAmbience(frame, game);
                return;
            }

            if (cfg.WeatherOverrideEnabled)
            {
                WeatherPresetDefinition preset = WorldEventsPolicy.GetWeatherPreset(cfg.WeatherPresetId);
                if (preset.Kind != WeatherPresetKind.RegionDefault)
                {
                    WeatherType desiredWeather = (WeatherType)preset.WeatherTypeValue;
                    if (game->Weather != desiredWeather)
                    {
                        WeatherType prev = game->Weather;
                        game->Weather = desiredWeather;
                        frame.Signals.WeatherTypeChanged(prev, desiredWeather);
                        Log("[module-b] Quantum weather updated: " + prev + " -> " + desiredWeather);
                    }
                    _weatherQuantumOverrideApplied = true;
                }
            }
            else if (_weatherQuantumOverrideApplied)
            {
                RestoreWeatherAndRegionAmbience(frame, game);
            }
        }

        private static double FpToDouble(FP value) => value.RawValue / 65536.0;

        private static FP DoubleToFp(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return default;
            double clamped = Math.Clamp(value, -32768.0 * 1024.0, 32768.0 * 1024.0);
            return new FP { RawValue = (long)Math.Round(clamped * 65536.0) };
        }

        private static void ExecuteClockJump(GameSystem gameSystem, Frame frame, GameData* game, ClockJumpTarget target, bool freezeTime)
        {
            var todCfg = frame.SimulationConfig?.TimeOfDay;
            double range = FpToDouble(game->TimeOfDayRange);
            if (range <= 0.0001 && todCfg != null) range = FpToDouble(todCfg.DefaultTimeOfDayRange);

            double dawnStart = todCfg != null ? FpToDouble(todCfg.DawnStart) : FpToDouble(gameSystem.EvaluateStartTime(frame, TimeOfDay.Dawn));
            double dayStart = todCfg != null ? FpToDouble(todCfg.DayStart) : FpToDouble(gameSystem.EvaluateStartTime(frame, TimeOfDay.Day));
            double duskStart = todCfg != null ? FpToDouble(todCfg.DuskStart) : FpToDouble(gameSystem.EvaluateStartTime(frame, TimeOfDay.Dusk));
            double nightStart = todCfg != null ? FpToDouble(todCfg.NightStart) : FpToDouble(gameSystem.EvaluateStartTime(frame, TimeOfDay.Night));

            double targetTime = WorldEventsPolicy.ComputeClockTarget(target, dawnStart, dayStart, duskStart, nightStart, range);
            FP targetFp = DoubleToFp(targetTime);
            TimeOfDay oldPhase = game->TimeOfDayType;
            game->TimeOfDay = targetFp;
            TimeOfDay newPhase = GameSystem.EvaluateTimeOfDay(frame, targetFp);
            game->TimeOfDayType = newPhase;
            if (oldPhase != newPhase)
            {
                frame.Signals.TimeOfDayTypeChanged(oldPhase, newPhase);
            }
            if (freezeTime)
            {
                _frozenTimeRaw = targetFp.RawValue;
            }
            Log("[module-b] jumped clock to " + target + " (" + WorldEventsPolicy.FormatClock24(targetTime, range) + ", phase=" + newPhase + ")");
        }

        private static void TryApplyQdbTimeOfDayPreset(GameSystem gameSystem, Frame frame, long presetGuid)
        {
            IAssetResolutionContext resolver = frame.Game?.AssetResolver;
            if (resolver == null)
            {
                Log("[module-b] skipped QDB TimeOfDayPresetData " + presetGuid + ": AssetResolver unavailable");
                return;
            }

            AssetRefTimeOfDayPresetData assetRef = new AssetRefTimeOfDayPresetData(new AssetGuid(presetGuid));
            TimeOfDayPresetData preset = assetRef.Get(resolver);
            if (preset == null)
            {
                Log("[module-b] QDB TimeOfDayPresetData not resolved: " + presetGuid);
                return;
            }

            gameSystem.ApplyTimeOfDayPreset(frame, preset, "NRFWWorldEvents");
            Log("[module-b] applied QDB TimeOfDayPresetData guid=" + presetGuid + " (time=" + preset.Time + ", weather=" + preset.Weather + ")");
        }

        private static void RestoreWeatherAndRegionAmbience(Frame frame, GameData* game)
        {
            if (_sessionCaptured && game->Weather != _vanillaWeather)
            {
                WeatherType prev = game->Weather;
                game->Weather = _vanillaWeather;
                frame.Signals.WeatherTypeChanged(prev, _vanillaWeather);
            }
            _weatherQuantumOverrideApplied = false;

            if (_weatherManager != null && _weatherManagerBaselineCaptured)
            {
                _weatherManager.AllowCycling = _vanillaAllowCycling;
                _weatherManager.ForceDynamicWeather = _vanillaForceDynamicWeather;
                _weatherManagerOverrideApplied = false;
                _weatherManager.UpdateWeatherParameters();
            }

            RuntimeStreamingNode node = TryFindLocalPlayerNode(frame);
            if (node != null)
            {
                AmbienceStateAPI.ForceEvaluateAmbienceState(frame, node);
                Log("[module-b] restored region default weather & forced AmbienceState re-evaluation on node=" + (node.Name ?? "<unnamed>"));
            }
            else
            {
                Log("[module-b] restored region default weather (no active player streaming node found for AmbienceState re-evaluation)");
            }
        }

        private static void ApplyHardcoreRulesModule(Frame frame, GameData* game, WorldEventsConfig cfg)
        {
            var sim = frame.SimulationConfig;
            bool anySimRule = cfg.EnableDeathItemDrop || cfg.DestroyBrokenTools || cfg.AllowNegativeStamina;
            if (sim != null && _simConfigBaselineCaptured)
            {
                if (anySimRule || _simConfigOverrideApplied)
                {
                    if (sim.Game != null)
                        sim.Game.EnableDeathItemDrop = cfg.EnableDeathItemDrop ? true : _vanillaDeathItemDrop;
                    if (sim.FarmableResources != null)
                        sim.FarmableResources.DestroyBrokenTools = cfg.DestroyBrokenTools ? true : _vanillaDestroyBrokenTools;
                    if (sim.Stats != null)
                        sim.Stats.AllowNegativeStamina = cfg.AllowNegativeStamina ? true : _vanillaAllowNegativeStamina;
                    _simConfigOverrideApplied = anySimRule;
                }
            }

            int updatedFlags = HitReactionFlagGuard.Apply((int)game->Flags, cfg.DisableHitReactions, true);
            if (updatedFlags != (int)game->Flags)
            {
                game->Flags = (MoonGameFlags)updatedFlags;
                Log("[module-c] MoonGameFlags.DisableHitReactions=" + ((updatedFlags & WorldEventsPolicy.MoonGameFlagDisableHitReactions) != 0));
            }
        }

        private static void RestoreAllQuantumOverridesForNonOffline(Frame frame, GameData* game)
        {
            if (_difficultyOverrideApplied) RestoreDifficulty(frame, game);

            if (_timeSpeedOverrideApplied && _timeBaselineCaptured)
            {
                game->TimeOfDaySpeed = new FP { RawValue = _vanillaTimeSpeedRaw };
                _timeSpeedOverrideApplied = false;
                _frozenTimeRaw = -1;
            }

            if (_weatherQuantumOverrideApplied && _sessionCaptured)
            {
                WeatherType prev = game->Weather;
                if (prev != _vanillaWeather)
                {
                    game->Weather = _vanillaWeather;
                    frame.Signals.WeatherTypeChanged(prev, _vanillaWeather);
                }
                _weatherQuantumOverrideApplied = false;
            }

            if (_simConfigOverrideApplied && _simConfigBaselineCaptured && frame.SimulationConfig != null)
            {
                var sim = frame.SimulationConfig;
                if (sim.Game != null) sim.Game.EnableDeathItemDrop = _vanillaDeathItemDrop;
                if (sim.FarmableResources != null) sim.FarmableResources.DestroyBrokenTools = _vanillaDestroyBrokenTools;
                if (sim.Stats != null) sim.Stats.AllowNegativeStamina = _vanillaAllowNegativeStamina;
                _simConfigOverrideApplied = false;
            }

            if (HitReactionFlagGuard.OverrideActive)
            {
                int restored = HitReactionFlagGuard.Apply((int)game->Flags, false, false);
                game->Flags = (MoonGameFlags)restored;
            }
        }

        private static void TrySyncVirtualCalendarEvent()
        {
            try
            {
                EventCalendarDatabase db = EventCalendarService.ActiveDatabase;
                if (db == null || db.Events == null) return;

                WorldEventsConfig cfg = SnapshotConfig();
                string[] tags = WorldEventsPolicy.ParseSpawnTags(cfg.EventSpawnTags);
                bool needVirtualEvent = _lastSessionOffline && cfg.EnableDirector &&
                    (!WorldEventsPolicy.IsVanillaMultiplier(cfg.XpMultiplier) || tags.Length > 0);

                var events = db.Events;
                EventCalendarDatabase.ScheduledEvent existing = null;
                int existingIndex = -1;
                for (int i = 0; i < events.Count; i++)
                {
                    var item = events[i];
                    if (item != null && string.Equals(item.Key, WorldEventsPolicy.VirtualEventKey, StringComparison.Ordinal))
                    {
                        existing = item;
                        existingIndex = i;
                        break;
                    }
                }

                if (!needVirtualEvent)
                {
                    if (existingIndex >= 0)
                    {
                        events.RemoveAt(existingIndex);
                    }
                    return;
                }

                if (existing == null)
                {
                    existing = new EventCalendarDatabase.ScheduledEvent();
                    existing.Key = WorldEventsPolicy.VirtualEventKey;
                    existing.Name = "World Director Runtime Event";
                    existing.StartUtc = new EventCalendarDatabase.DateSpec { Year = 2000, Month = 1, Day = 1, Hour = 0, Minute = 0 };
                    existing.EndUtc = new EventCalendarDatabase.DateSpec { Year = 2099, Month = 12, Day = 31, Hour = 23, Minute = 59 };
                    events.Add(existing);
                }

                existing.Enabled = true;
                existing.XpMultiplier = WorldEventsPolicy.ToCalendarIntXpMultiplier(cfg.XpMultiplier);

                var tagList = existing.EnabledSpawnTags;
                if (tagList == null)
                {
                    tagList = new Il2CppSystem.Collections.Generic.List<string>();
                    existing.EnabledSpawnTags = tagList;
                }
                tagList.Clear();
                for (int i = 0; i < tags.Length; i++)
                {
                    tagList.Add(tags[i]);
                }
            }
            catch (Exception e)
            {
                LogThrottledError("TrySyncVirtualCalendarEvent", e);
            }
        }

        private static void RemoveVirtualCalendarEvent()
        {
            EventCalendarDatabase db = EventCalendarService.ActiveDatabase;
            if (db == null || db.Events == null) return;
            var events = db.Events;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                var item = events[i];
                if (item != null && string.Equals(item.Key, WorldEventsPolicy.VirtualEventKey, StringComparison.Ordinal))
                {
                    events.RemoveAt(i);
                }
            }
        }

        private static RuntimeStreamingNode TryFindLocalPlayerNode(Frame frame)
        {
            try
            {
                EntityRef hero = frame.GetPlayerHero((PlayerRef)0);
                if (!hero.IsValid) return null;
                RuntimeStreamingNode chunk = StreamingAPI.GetNodeContainingEntity(frame, hero, StreamingNodeKind.Chunk);
                if (chunk != null) return chunk;
                return StreamingAPI.GetNodeContainingEntity(frame, hero, StreamingNodeKind.Area);
            }
            catch
            {
                return null;
            }
        }

        private static void UpdateTelemetry(Frame frame, GameData* game, bool offline)
        {
            double currentTime = FpToDouble(game->TimeOfDay);
            double range = FpToDouble(game->TimeOfDayRange);
            if (range <= 0.0001 && frame.SimulationConfig?.TimeOfDay != null)
            {
                range = FpToDouble(frame.SimulationConfig.TimeOfDay.DefaultTimeOfDayRange);
            }

            string persistentClock = "--:--";
            try
            {
                FPDateTime pc = TimeAPI.GetCurrentTime(frame);
                persistentClock = $"{pc.Hour:00}:{pc.Minute:00}";
            }
            catch { }

            int calendarCount = 0;
            try
            {
                var db = EventCalendarService.ActiveDatabase;
                if (db != null && db.Events != null) calendarCount = db.Events.Count;
            }
            catch { }

            string regionName = "未知区域";
            RuntimeStreamingNode node = TryFindLocalPlayerNode(frame);
            if (node != null && !string.IsNullOrEmpty(node.Name))
            {
                regionName = node.Name;
            }

            _telemetry = new RuntimeTelemetrySnapshot(
                hasSimulation: true,
                isOffline: offline,
                realmDifficulty: (int)RealmDifficultyAPI.GetRealmDifficulty(frame),
                vanillaRealmDifficulty: (int)_vanillaDifficulty,
                clock24: WorldEventsPolicy.FormatClock24(currentTime, range),
                persistentClock: persistentClock,
                timeOfDayEnum: (int)game->TimeOfDayType,
                timeSpeed: (float)FpToDouble(game->TimeOfDaySpeed),
                weatherEnum: (int)game->Weather,
                hasWeatherManager: _weatherManager != null,
                calendarEventCount: calendarCount,
                regionName: regionName,
                experienceScaledCount: _experienceScaledCount,
                lootScaledCount: _lootScaledCount);
        }

        private static bool IsFrameOffline(Frame frame)
        {
            try
            {
                return frame != null && frame.Game != null && frame.Game.IsOffline;
            }
            catch
            {
                return false;
            }
        }

        private static void ResetSessionBaselines()
        {
            _sessionCaptured = false;
            _lastSessionOffline = false;
            _coOpSuspendLogged = false;
            _difficultyOverrideApplied = false;
            DifficultyFlagGuard.ResetSession();
            HitReactionFlagGuard.ResetSession();

            _timeBaselineCaptured = false;
            _vanillaTimeSpeedRaw = WorldEventsPolicy.FpOneRaw;
            _timeSpeedOverrideApplied = false;
            _frozenTimeRaw = -1;

            _weatherQuantumOverrideApplied = false;
            _simConfigBaselineCaptured = false;
            _simConfigOverrideApplied = false;
            _pendingClockJump = -1;
            System.Threading.Interlocked.Exchange(ref _pendingQdbPresetGuid, 0L);
            _pendingRestoreRegionDefault = false;
            _pendingRestoreDifficulty = false;
            _calendarDirty = true;
        }

        private static void CopyConfig(WorldEventsConfig source, WorldEventsConfig dest)
        {
            if (source == null || dest == null) return;
            dest.EnableDirector = source.EnableDirector;
            dest.PanelOpenOnStart = source.PanelOpenOnStart;
            dest.DifficultyOverrideEnabled = source.DifficultyOverrideEnabled;
            dest.RealmDifficulty = source.RealmDifficulty;
            dest.XpMultiplier = source.XpMultiplier;
            dest.LootCountMultiplier = source.LootCountMultiplier;
            dest.EventSpawnTags = source.EventSpawnTags;
            dest.TimeSpeedMultiplier = source.TimeSpeedMultiplier;
            dest.FreezeTime = source.FreezeTime;
            dest.WeatherOverrideEnabled = source.WeatherOverrideEnabled;
            dest.WeatherPresetId = source.WeatherPresetId;
            dest.EnableDeathItemDrop = source.EnableDeathItemDrop;
            dest.DestroyBrokenTools = source.DestroyBrokenTools;
            dest.DisableHitReactions = source.DisableHitReactions;
            dest.AllowNegativeStamina = source.AllowNegativeStamina;
        }

        private static void Log(string message) => _log?.Invoke(message);

        private static void LogThrottledError(string site, Exception e)
        {
            if (System.Threading.Interlocked.Increment(ref _errorLogCount) <= 12)
            {
                Log("[world-events] ERROR at " + site + ": " + e.GetType().Name + ": " + e.Message);
            }
        }
    }
}
