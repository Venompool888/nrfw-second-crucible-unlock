using System;
using System.IO;
using System.Reflection;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(typeof(WorldEvents.WorldEventsMod), WorldEvents.WorldEventsPolicy.PluginName, WorldEvents.WorldEventsPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace WorldEvents
{
    public sealed class WorldEventsMod : MelonMod
    {
        private MelonPreferences_Entry<bool> _enableDirector;
        private MelonPreferences_Entry<bool> _panelOpenOnStart;
        private MelonPreferences_Entry<bool> _difficultyOverrideEnabled;
        private MelonPreferences_Entry<int> _realmDifficulty;
        private MelonPreferences_Entry<float> _xpMultiplier;
        private MelonPreferences_Entry<float> _lootCountMultiplier;
        private MelonPreferences_Entry<string> _eventSpawnTags;
        private MelonPreferences_Entry<float> _timeSpeedMultiplier;
        private MelonPreferences_Entry<bool> _freezeTime;
        private MelonPreferences_Entry<bool> _weatherOverrideEnabled;
        private MelonPreferences_Entry<string> _weatherPresetId;
        private MelonPreferences_Entry<bool> _enableDeathItemDrop;
        private MelonPreferences_Entry<bool> _destroyBrokenTools;
        private MelonPreferences_Entry<bool> _disableHitReactions;
        private MelonPreferences_Entry<bool> _allowNegativeStamina;

        private WorldEventsPanel _panel;
        private bool _active;
        internal static WorldEventsMod Instance { get; private set; }
        internal bool IsActive => _active;
        internal WorldEventsPanel Panel => _panel;

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _active = false;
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

            Instance = this;
            BindPreferences();
            string branch = ReadAssemblyMetadata("GitBranch");
            string commit = ReadAssemblyMetadata("GitCommit");
            LoggerInstance.Msg($"=====================================================");
            LoggerInstance.Msg($"{WorldEventsPolicy.PluginName} {WorldEventsPolicy.Version} (branch={branch}, commit={commit})");

            string modsDir = Path.GetDirectoryName(typeof(WorldEventsMod).Assembly.Location) ?? MelonEnvironment.ModsDirectory;
            try
            {
                WorldEventsBuildGuard.Verify(modsDir, msg => LoggerInstance.Msg(msg));
            }
            catch (Exception e)
            {
                LoggerInstance.Warning("[world-events] DISABLED by build guard: " + e.Message);
                _active = false;
                return;
            }

            WorldEventsConfig initial = ReadConfigFromPreferences();
            WorldEventsRuntime.LoadInitialConfig(initial);

            if (!WorldEventsRuntime.Install(msg => LoggerInstance.Msg(msg)))
            {
                _active = false;
                return;
            }

            _panel = new WorldEventsPanel(initial.PanelOpenOnStart, SaveRuntimeConfigToPreferences);
            _active = true;
            LoggerInstance.Msg("[world-events] ready; press Ctrl+F9 in-game to toggle World Director panel (all defaults vanilla-safe)");
        }

        public override void OnUpdate()
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_active) return;
                WorldEventsRuntime.PumpMainThread();
                var hotkey = WorldEventsRuntime.Guard(WorldEventsRuntime.Site.Hotkey);
                if (!hotkey.Disabled)
                {
                    try { _panel?.PollHotkey(); hotkey.Success(); }
                    catch (Exception e) { WorldEventsRuntime.Failed(WorldEventsRuntime.Site.Hotkey, e); }
                }
                var save = WorldEventsRuntime.Guard(WorldEventsRuntime.Site.Update);
                if (!save.Disabled && WorldEventsRuntime.TakePreferenceSave()) { SaveRuntimeConfigToPreferences(); save.Success(); }
            }
            catch (Exception e) { WorldEventsRuntime.Failed(WorldEventsRuntime.Site.Update, e); }
        }

        public override void OnGUI()
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                var guard = WorldEventsRuntime.Guard(WorldEventsRuntime.Site.Gui);
                if (!_active || guard.Disabled) return;
                _panel?.OnGUI(); guard.Success();
            }
            catch (Exception e) { WorldEventsRuntime.Failed(WorldEventsRuntime.Site.Gui, e); }
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _active = false;
            WorldEventsRuntime.Uninstall();
        }

        private void BindPreferences()
        {
            var cat = MelonPreferences.CreateCategory(WorldEventsPolicy.PreferenceCategory, WorldEventsPolicy.PluginName);
            _enableDirector = cat.CreateEntry("enable_director", WorldEventsPolicy.DefaultEnableDirector,
                description: "Master enable for NRFWWorldEvents director runtime (all individual overrides default to vanilla).");
            _panelOpenOnStart = cat.CreateEntry("panel_open_on_start", WorldEventsPolicy.DefaultPanelOpenOnStart,
                description: "Open the Ctrl+F9 IMGUI panel automatically on launch (default: false).");
            _difficultyOverrideEnabled = cat.CreateEntry("difficulty_override_enabled", WorldEventsPolicy.DefaultDifficultyOverrideEnabled,
                description: "Module A: enable runtime RealmDifficulty override in offline single-player (default: false).");
            _realmDifficulty = cat.CreateEntry("realm_difficulty", WorldEventsPolicy.DefaultRealmDifficulty,
                description: "Module A: target RealmDifficulty (0=EasyPathOfResolve, 1=MediumPathOfCinders, 2=HardPathOfTorment).");
            _xpMultiplier = cat.CreateEntry("xp_multiplier", WorldEventsPolicy.DefaultXpMultiplier,
                description: "Module A: runtime XP multiplier (0.25..5.0, default: 1.0 vanilla).");
            _lootCountMultiplier = cat.CreateEntry("loot_count_multiplier", WorldEventsPolicy.DefaultLootCountMultiplier,
                description: "Module A: runtime loot count multiplier (0.25..5.0, default: 1.0 vanilla).");
            _eventSpawnTags = cat.CreateEntry("event_spawn_tags", WorldEventsPolicy.DefaultEventSpawnTags,
                description: "Module A: comma-separated runtime EventCalendar spawn tags / event keys (default: empty).");
            _timeSpeedMultiplier = cat.CreateEntry("time_speed_multiplier", WorldEventsPolicy.DefaultTimeSpeedMultiplier,
                description: "Module B: day/night clock speed multiplier (0.0..20.0, default: 1.0 vanilla).");
            _freezeTime = cat.CreateEntry("freeze_time", WorldEventsPolicy.DefaultFreezeTime,
                description: "Module B: freeze in-game time-of-day progression (default: false).");
            _weatherOverrideEnabled = cat.CreateEntry("weather_override_enabled", WorldEventsPolicy.DefaultWeatherOverrideEnabled,
                description: "Module B: lock weather to weather_preset_id (default: false).");
            _weatherPresetId = cat.CreateEntry("weather_preset_id", WorldEventsPolicy.DefaultWeatherPresetId,
                description: "Module B: active weather preset id (default, weather_clear..weather_fog, or qdb_*).");
            _enableDeathItemDrop = cat.CreateEntry("enable_death_item_drop", WorldEventsPolicy.DefaultEnableDeathItemDrop,
                description: "Module C: enable SimulationConfig.Game.EnableDeathItemDrop in offline mode (default: false).");
            _destroyBrokenTools = cat.CreateEntry("destroy_broken_tools", WorldEventsPolicy.DefaultDestroyBrokenTools,
                description: "Module C: enable SimulationConfig.FarmableResources.DestroyBrokenTools in offline mode (default: false).");
            _disableHitReactions = cat.CreateEntry("disable_hit_reactions", WorldEventsPolicy.DefaultDisableHitReactions,
                description: "Module C: toggle MoonGameFlags.DisableHitReactions (128) in offline mode (default: false).");
            _allowNegativeStamina = cat.CreateEntry("allow_negative_stamina", WorldEventsPolicy.DefaultAllowNegativeStamina,
                description: "Module C: enable SimulationConfig.Stats.AllowNegativeStamina in offline mode (default: false).");
        }

        private WorldEventsConfig ReadConfigFromPreferences()
        {
            var cfg = new WorldEventsConfig
            {
                EnableDirector = _enableDirector.Value,
                PanelOpenOnStart = _panelOpenOnStart.Value,
                DifficultyOverrideEnabled = _difficultyOverrideEnabled.Value,
                RealmDifficulty = _realmDifficulty.Value,
                XpMultiplier = _xpMultiplier.Value,
                LootCountMultiplier = _lootCountMultiplier.Value,
                EventSpawnTags = _eventSpawnTags.Value,
                TimeSpeedMultiplier = _timeSpeedMultiplier.Value,
                FreezeTime = _freezeTime.Value,
                WeatherOverrideEnabled = _weatherOverrideEnabled.Value,
                WeatherPresetId = _weatherPresetId.Value,
                EnableDeathItemDrop = _enableDeathItemDrop.Value,
                DestroyBrokenTools = _destroyBrokenTools.Value,
                DisableHitReactions = _disableHitReactions.Value,
                AllowNegativeStamina = _allowNegativeStamina.Value,
            };
            cfg.Normalize();
            return cfg;
        }

        private void SaveRuntimeConfigToPreferences()
        {
            WorldEventsConfig cfg = WorldEventsRuntime.SnapshotConfig();
            _enableDirector.Value = cfg.EnableDirector;
            _panelOpenOnStart.Value = cfg.PanelOpenOnStart;
            _difficultyOverrideEnabled.Value = cfg.DifficultyOverrideEnabled;
            _realmDifficulty.Value = cfg.RealmDifficulty;
            _xpMultiplier.Value = cfg.XpMultiplier;
            _lootCountMultiplier.Value = cfg.LootCountMultiplier;
            _eventSpawnTags.Value = cfg.EventSpawnTags;
            _timeSpeedMultiplier.Value = cfg.TimeSpeedMultiplier;
            _freezeTime.Value = cfg.FreezeTime;
            _weatherOverrideEnabled.Value = cfg.WeatherOverrideEnabled;
            _weatherPresetId.Value = cfg.WeatherPresetId;
            _enableDeathItemDrop.Value = cfg.EnableDeathItemDrop;
            _destroyBrokenTools.Value = cfg.DestroyBrokenTools;
            _disableHitReactions.Value = cfg.DisableHitReactions;
            _allowNegativeStamina.Value = cfg.AllowNegativeStamina;
            MelonPreferences.Save();
            LoggerInstance.Msg("[world-events] preferences saved to [NRFWWorldEvents]");
        }

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (AssemblyMetadataAttribute attr in typeof(WorldEventsMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (string.Equals(attr.Key, key, StringComparison.Ordinal))
                    return string.IsNullOrEmpty(attr.Value) ? "unknown" : attr.Value;
            }
            return "unknown";
        }
    }
}
