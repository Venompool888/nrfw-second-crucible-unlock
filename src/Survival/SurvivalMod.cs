using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2Cppframeworks.session;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Survival;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(Survival.SurvivalMod), "NRFW Survival Mode", Survival.SurvivalPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Survival
{
    // Unlocks the shipped-but-hidden official hardcore Survival Mode on public build 22928553.
    // Safety first: [NRFWSurvival].enabled defaults to false so normal saves are never altered
    // unless the player explicitly opts in (and optionally restricts to a dedicated test realm).
    public sealed partial class SurvivalMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static MelonPreferences_Entry<bool> _enabledEntry;
        private static MelonPreferences_Entry<string> _realmFilterEntry;
        private static HarmonyLib.Harmony _harmony;
        private static string _logPath;
        private static readonly SurvivalFaultBudget FileBudget = new();
        private static long _nextFileAttempt;
        private static volatile bool _fileDisabled;
        private static bool PollHudHotkey() => Hud.PollToggleHotkey(_settings.HudToggleVk, _generation);
        private static void Unpatch() => _harmony?.UnpatchSelf();

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _installed = false;
            FlushLogs();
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

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWSurvival.log");
            var category = MelonPreferences.CreateCategory("NRFWSurvival", "NRFW Official Hardcore Survival Mode");
            _settings = LoadPreferences(category);
            _hudVisible = _settings.ShowHud;

            string gitBranch = ReadAssemblyMetadata("GitBranch");
            string gitCommit = ReadAssemblyMetadata("GitCommit");
            Write("[nrfw-build] plugin=NRFW Survival Mode version=" + SurvivalPolicy.Version + " line=excavation branch=" + gitBranch + " commit=" + gitCommit +
                  " enabled=" + _settings.Enabled + " realm_filter='" + _settings.SurvivalRealmName + "'");

            try
            {
                BuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _installed = false;
                Write("DISABLED build guard failed: " + e.Message);
                LoggerInstance.Warning("[NRFWSurvival] Disabled: " + e.Message);
                FlushLogs();
                return;
            }

            if (!_settings.Enabled)
            {
                _installed = false;
                string standby = "SAFE STANDBY (enabled = false). Hardcore Survival Mode includes 3 limited respawns, " +
                                 "inventory drop on death, and disabled preplaced bonfires. To opt in: set enabled = true " +
                                 "under [NRFWSurvival] in UserData/MelonPreferences.cfg (optionally set survival_realm_name " +
                                 "to a dedicated test realm and test with a fresh character).";
                Write(standby);
                LoggerInstance.Msg("[NRFWSurvival] " + standby);
                FlushLogs();
                return;
            }

            try
            {
                VerifyNativeLayout();
                InstallHooks();
                _installed = true;
                string ready = "ARMED version=" + SurvivalPolicy.Version + " (offline single-player only; realm_filter='" +
                               (_settings.SurvivalRealmName.Length > 0 ? _settings.SurvivalRealmName : "<any offline realm>") +
                               "'; hunger=" + _settings.EnableHunger + "; starvation_dmg=" + _settings.EnableStarvationDamage +
                               "; limited_respawn=" + _settings.EnableLimitedRespawn + "(" + _settings.MaxRespawnAttempts + ")" +
                               "; drop_inv=" + _settings.DropInventoryOnDeath + "; no_bonfires=" + _settings.DisablePreplacedBonfires +
                               "; danger=" + _settings.EnableDangerProgression + "; factions=" + _settings.EnableFactionProgression +
                               "; quests=" + _settings.EnableQuestProgression + "; F6=toggle HUD). " +
                               "Recommend using a dedicated test realm and test character.";
                Write(ready);
                LoggerInstance.Msg("[NRFWSurvival] " + ready);
            }
            catch (Exception e)
            {
                _installed = false;
                _harmony?.UnpatchSelf();
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
                LoggerInstance.Error("[NRFWSurvival] Disabled (hook install failed): " + e.Message);
            }
            FlushLogs();
        }

        // ---- Hub Bridge Helpers ---------------------------------------------------------

        internal static bool IsInstalled => _installed;
        internal static bool IsSessionActive => _sessionActive;
        internal static bool IsHudVisible => _hudVisible;
        internal static bool HudFaulted { get { lock (Gate) return Disabled("hud"); } }
        internal static SurvivalSettings SettingsSnapshot => _settings;
        internal static bool PrefEnabled => _enabledEntry?.Value ?? _settings.Enabled;
        internal static string PrefRealmFilter => _realmFilterEntry?.Value ?? _settings.SurvivalRealmName;

        internal static SurvivalHudSnapshot GetHudSnapshotCopy()
        {
            lock (Gate) return _hudSnapshot;
        }

        internal static bool SetSurvivalPrefsForNextLaunch(bool enabled, string realmFilter)
        {
            string trimmed = (realmFilter ?? string.Empty).Trim();
            if (_enabledEntry == null || _realmFilterEntry == null) return false;
            var previousEnabled = _enabledEntry.Value;
            var previousFilter = _realmFilterEntry.Value;
            bool saved = SurvivalPolicy.SavePreferences(() =>
            {
                _enabledEntry.Value = enabled;
                _realmFilterEntry.Value = trimmed;
                MelonPreferences.Save();
            }, () =>
            {
                _enabledEntry.Value = previousEnabled;
                _realmFilterEntry.Value = previousFilter;
            }, e => LogError("hub-save-prefs", e));
            if (saved) Write("Hub saved next-launch preferences enabled=" + enabled);
            return saved;
        }

        // ---- Preferences ---------------------------------------------------------------

        private static SurvivalSettings LoadPreferences(MelonPreferences_Category cat)
        {
            _enabledEntry = cat.CreateEntry("enabled", false,
                description: "SAFETY DEFAULT false: set true to opt in to official Hardcore Survival Mode (recommended on a dedicated test realm and test character).");
            _realmFilterEntry = cat.CreateEntry("survival_realm_name", string.Empty,
                description: "Optional case-insensitive realm name filter. When non-empty, survival mode activates ONLY when entering this offline realm.");

            var raw = new SurvivalSettings
            {
                Enabled = _enabledEntry.Value,
                SurvivalRealmName = _realmFilterEntry.Value,
                EnableHunger = cat.CreateEntry("enable_hunger", SurvivalBaseline.ActivateHungerSystem,
                    description: "Enable survival hunger drain (official default: true).").Value,
                EnableStarvationDamage = cat.CreateEntry("enable_starvation_damage", true,
                    description: "Enable HP drain while starving (official default: true).").Value,
                MaxHunger = cat.CreateEntry("max_hunger", SurvivalBaseline.MaxHungerCapacity,
                    description: "Maximum hunger pool (official default: 300).").Value,
                HungerDecayPerSecond = cat.CreateEntry("hunger_decay_per_second", SurvivalBaseline.HungerDecayRate,
                    description: "Base hunger decay per second (official default: 0.5).").Value,
                StarvationThreshold = cat.CreateEntry("starvation_threshold", SurvivalBaseline.StarvationThreshold,
                    description: "Hunger value at or below which starvation warning/damage triggers (official default: 10).").Value,
                StarvationDamagePerSecond = cat.CreateEntry("starvation_damage_per_second", SurvivalBaseline.StarvationDamageRate,
                    description: "Damage per second while starving (official default: 5).").Value,
                CombatHungerMultiplier = cat.CreateEntry("combat_hunger_multiplier", SurvivalBaseline.CombatHungerMultiplier,
                    description: "Additional combat hunger decay multiplier (official default: 0).").Value,
                MovementHungerMultiplier = cat.CreateEntry("movement_hunger_multiplier", SurvivalBaseline.MovementHungerMultiplier,
                    description: "Additional movement hunger decay multiplier (official default: 0).").Value,
                RestingHungerMultiplier = cat.CreateEntry("resting_hunger_multiplier", SurvivalBaseline.RestingHungerMultiplier,
                    description: "Hunger decay multiplier while resting (official default: 0.5).").Value,
                RespawnHungerRefillFraction = cat.CreateEntry("respawn_hunger_refill_fraction", SurvivalBaseline.RespawnHungerRefillFraction,
                    description: "Fraction of max hunger refilled on respawn (official default: 0.25).").Value,
                ActivateTimeOfDayImmediately = cat.CreateEntry("activate_time_of_day_immediately", SurvivalBaseline.ActivateTimeOfDayImmediately,
                    description: "Activate day/night cycle immediately at session start (official default: true).").Value,
                StartTimeOfDay = cat.CreateEntry("start_time_of_day", SurvivalBaseline.StartTimeOfDay,
                    description: "Initial hour of day when immediate time-of-day is active (official default: 5.0).").Value,
                EnablePermadeath = cat.CreateEntry("enable_permadeath", SurvivalBaseline.EnablePermadeath,
                    description: "Enable full permadeath mode flag on SurvivalModeConfig (official default: false).").Value,
                EnableLimitedRespawn = cat.CreateEntry("enable_limited_respawn", SurvivalBaseline.EnableLimitedRespawn,
                    description: "Enable limited respawn tracking (official default: true).").Value,
                MaxRespawnAttempts = cat.CreateEntry("max_respawn_attempts", SurvivalBaseline.MaxRespawnAttempts,
                    description: "Maximum respawn attempts in limited respawn mode (official default: 3).").Value,
                DropInventoryOnDeath = cat.CreateEntry("drop_inventory_on_death", SurvivalBaseline.DropInventoryOnDeath,
                    description: "Drop inventory items into a death bag on death (official default: true).").Value,
                OneChanceDeathBag = cat.CreateEntry("one_chance_death_bag", SurvivalBaseline.OneChanceDeathBag,
                    description: "Death bag vanishes if player dies again before retrieving it (official default: true).").Value,
                DisableWhispers = cat.CreateEntry("disable_whispers", SurvivalBaseline.DisableWhispers,
                    description: "Disable Cerim Whispers in survival mode (official default: false).").Value,
                DisablePreplacedBonfires = cat.CreateEntry("disable_preplaced_bonfires", SurvivalBaseline.DisablePreplacedBonfires,
                    description: "Disable preplaced world bonfires (official default: true).").Value,
                AutoOpenStoryTimelines = cat.CreateEntry("auto_open_story_timelines", SurvivalBaseline.AutoOpenStoryTimelines,
                    description: "Auto-open story timelines in survival mode (official default: false).").Value,
                PlacementPrecision = cat.CreateEntry("placement_precision", SurvivalBaseline.SurvivalPlacementPrecision,
                    description: "Survival placement grid precision (official default: 0.5).").Value,
                EnableDangerProgression = cat.CreateEntry("enable_danger_progression", SurvivalBaseline.ProgressAdjustDanger,
                    description: "Enable dynamic danger level ramp over realm time (official default: true).").Value,
                DangerUpdateSeconds = cat.CreateEntry("danger_update_seconds", SurvivalBaseline.ProgressUpdateSeconds,
                    description: "Seconds between dynamic danger checks (official default: 10).").Value,
                DangerFullRampMinutes = cat.CreateEntry("danger_full_ramp_minutes", SurvivalBaseline.ProgressFullRampMinutes,
                    description: "Minutes for full danger bump ramp (official default: 120).").Value,
                DangerMaxBump = cat.CreateEntry("danger_max_bump", SurvivalBaseline.ProgressMaxDangerBump,
                    description: "Maximum dynamic danger level bump (official default: 3).").Value,
                EnableFactionProgression = cat.CreateEntry("enable_faction_progression", SurvivalBaseline.FactionProgressionEnabled,
                    description: "Enable fogged region enemy faction rotation (official default: true).").Value,
                FactionRotationMinutes = cat.CreateEntry("faction_rotation_minutes", SurvivalBaseline.FactionRotationMinutes,
                    description: "Minutes between enemy faction rotations (official default: 5).").Value,
                FactionRotateOnlyWhenFogged = cat.CreateEntry("faction_rotate_only_when_fogged", SurvivalBaseline.FactionRotateOnlyWhenFogged,
                    description: "Rotate enemy factions only in fogged areas (official default: true).").Value,
                DisableSafeHavens = cat.CreateEntry("disable_safe_havens", SurvivalBaseline.DisableSafeHavensInSurvival,
                    description: "Disable plague safe havens in survival mode (official default: true).").Value,
                EnableQuestProgression = cat.CreateEntry("enable_quest_progression", SurvivalBaseline.EnableQuestStateProgression,
                    description: "Enable automatic story quest progression by average hero level (official default: true).").Value,
                QuantumDebugLogs = cat.CreateEntry("quantum_debug_logs", SurvivalBaseline.QuantumDebugLogs,
                    description: "Enable native Quantum survival debug logs (official default: false).").Value,
                ShowHud = cat.CreateEntry("show_hud", true,
                    description: "Show compact uGUI survival status overlay while in an active survival session.").Value,
                HudToggleVk = cat.CreateEntry("hud_toggle_vk", SurvivalPolicy.DefaultHudToggleVk,
                    description: "Win32 virtual-key code to toggle the survival HUD (default 117 = F6).").Value,
            };
            return raw.CloneSanitized();
        }

        // ---- Hook installation & ABI checks --------------------------------------------

        private static unsafe void VerifyNativeLayout()
        {
            int actualSize = sizeof(SurvivalHungerComponent);
            int offInit = Marshal.OffsetOf<SurvivalHungerComponent>(nameof(SurvivalHungerComponent.IsInitialized)).ToInt32();
            int offAct = Marshal.OffsetOf<SurvivalHungerComponent>(nameof(SurvivalHungerComponent.ActivityMultiplier)).ToInt32();
            int offLast = Marshal.OffsetOf<SurvivalHungerComponent>(nameof(SurvivalHungerComponent.LastUpdateTime)).ToInt32();
            int offMax = Marshal.OffsetOf<SurvivalHungerComponent>(nameof(SurvivalHungerComponent.MaxSurvivalHunger)).ToInt32();
            int offCur = Marshal.OffsetOf<SurvivalHungerComponent>(nameof(SurvivalHungerComponent.SurvivalHunger)).ToInt32();

            if (actualSize != ExpectedHungerComponentSize ||
                offInit != 0x00 || offAct != 0x08 || offLast != 0x10 || offMax != 0x18 || offCur != 0x20)
            {
                throw new InvalidOperationException(
                    "SurvivalHungerComponent ABI mismatch: size=" + actualSize +
                    " offsets=" + offInit + "," + offAct + "," + offLast + "," + offMax + "," + offCur);
            }
        }

        private static void InstallHooks()
        {
            _harmony = new HarmonyLib.Harmony("NRFW.Survival");
            Patch(_harmony, typeof(Session), "DestroyAsync", new[] { typeof(bool) }, nameof(AfterSessionDestroy), typeof(void));
            Patch(_harmony, typeof(Session), "CreateRuntimeConfig",
                new[] { typeof(RealmContents) }, nameof(AfterCreateRuntimeConfig), typeof(RuntimeConfig));
            Patch(_harmony, typeof(SystemSetup), "CreateSystems",
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) }, nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
            Patch(_harmony, typeof(SurvivalModeAPI), "IsSurvivalModeActive",
                Type.EmptyTypes, nameof(AfterIsSurvivalModeActiveNoArg), typeof(bool));
            Patch(_harmony, typeof(SurvivalModeAPI), "IsSurvivalModeActive",
                new[] { typeof(Frame) }, nameof(AfterIsSurvivalModeActiveFrame), typeof(bool));
            Patch(_harmony, typeof(SurvivalModeConfig), "get_Instance", Type.EmptyTypes, nameof(AfterGetSurvivalConfig), typeof(SurvivalModeConfig));
            Patch(_harmony, typeof(EndOfFrameSystem), "Update",
                new[] { typeof(Frame) }, nameof(AfterEndOfFrame), typeof(void));
            Patch(_harmony, typeof(SurvivalHungerSystem), "Quantum_ISignalOnPlayerDied_OnPlayerDied",
                new[] { typeof(Frame), typeof(EntityRef), typeof(Damage), typeof(DamageResponse), typeof(int) },
                nameof(AfterSurvivalPlayerDied), typeof(void));
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type targetType, string methodName, Type[] argTypes, string postfixName, Type returnType)
        {
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo target = targetType.GetMethod(methodName, flags, null, argTypes, null);
            if (target == null || target.ReturnType != returnType)
                throw new MissingMethodException(targetType.FullName, methodName);
            MethodInfo callback = typeof(SurvivalMod).GetMethod(postfixName, BindingFlags.NonPublic | BindingFlags.Static);
            if (callback == null)
                throw new MissingMethodException(typeof(SurvivalMod).FullName, postfixName);
            harmony.Patch(target, postfix: new HarmonyMethod(callback));
        }

        // ---- Logging & Metadata --------------------------------------------------------

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (var attr in typeof(SurvivalMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (string.Equals(attr.Key, key, StringComparison.Ordinal))
                    return attr.Value ?? "unknown";
            }
            return "unknown";
        }

        private static void Write(string line)
        {
            if (_fileDisabled) return;
            PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [NRFWSurvival] " + line);
        }

        private static void FlushLogs()
        {
            if (_fileDisabled || string.IsNullOrEmpty(_logPath) || PendingLogs.IsEmpty || Environment.TickCount64 < _nextFileAttempt) return;
            try
            {
                using (var sw = new StreamWriter(_logPath, append: true))
                    while (PendingLogs.TryDequeue(out string line)) sw.WriteLine(line);
                FileBudget.Success();
            }
            catch (Exception e)
            {
                long now = Environment.TickCount64;
                _nextFileAttempt = now + 10000;
                string diagnostic = FileBudget.Failure("log-file", e, now, 3);
                if (FileBudget.Disabled) { _fileDisabled = true; PendingLogs.Clear(); }
                if (diagnostic != null) MelonLogger.Warning("[NRFWSurvival] " + diagnostic);
            }
        }
    }
}
