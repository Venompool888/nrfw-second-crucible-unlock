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
    public sealed class SurvivalMod : MelonMod
    {
        private const int HudSampleIntervalFrames = 15;
        private const int ExpectedHungerComponentSize = 0x28;

        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static readonly object HudLock = new();
        private static readonly Dictionary<string, SystemBase> TrackedSystems = new(StringComparer.Ordinal);
        private static readonly SurvivalHud Hud = new();

        private static SurvivalSettings _settings = SurvivalPolicy.CreateSafeDefaultSettings();
        private static MelonPreferences_Entry<bool> _enabledEntry;
        private static MelonPreferences_Entry<string> _realmFilterEntry;
        private static HarmonyLib.Harmony _harmony;
        private static string _logPath;
        private static volatile bool _installed;
        private static volatile bool _sessionActive;
        private static volatile bool _hudVisible = true;
        private static volatile bool _initializedInFrame;
        private static volatile bool _onlineAbortLogged;
        private static volatile string _sessionRealmName = string.Empty;

        private static long _boundHeroRaw;
        private static int _sessionDeathCount;
        private static int _lastDeathFrame = -1;
        private static int _enableChecks;
        private static int _hungerCompIndex = -1;
        private static int _lastHudSampleFrame = -1000;
        private static int _errors;
        private static SurvivalHudSnapshot _hudSnapshot;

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
            Write("startup version=" + SurvivalPolicy.Version + " branch=" + gitBranch + " commit=" + gitCommit +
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

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _sessionActive = false;
            _installed = false;
            Interlocked.Exchange(ref _boundHeroRaw, 0);
            Hud.ResetHotkey();
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            FlushLogs();
            if (!_installed || !_sessionActive) return;

            if (Hud.PollToggleHotkey(_settings.HudToggleVk))
            {
                _hudVisible = !_hudVisible;
                Write("HUD visibility toggled via hotkey -> " + _hudVisible);
            }
        }

        public override void OnLateUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_sessionActive)
            {
                if (Interlocked.Read(ref _boundHeroRaw) != 0)
                    Interlocked.Exchange(ref _boundHeroRaw, 0);
                return;
            }

            try
            {
                var vf = ViewFrame.Active;
                if (vf == null || vf.IsDisposed || vf.Players.Item2 == null ||
                    !vf.Players.Item2.TryGetBoundHeroEntity(out EntityRef local) || !local.IsValid)
                {
                    if (Interlocked.Read(ref _boundHeroRaw) != 0)
                    {
                        Interlocked.Exchange(ref _boundHeroRaw, 0);
                        PublishHeroUnbound();
                    }
                    return;
                }

                long raw = unchecked((long)local.Raw);
                if (Interlocked.Read(ref _boundHeroRaw) != raw)
                {
                    Interlocked.Exchange(ref _boundHeroRaw, raw);
                    Write("bound local hero entity=" + local.Raw);
                }
            }
            catch (Exception e)
            {
                LogError("late-update", e);
            }
        }

        public override void OnGUI()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_sessionActive || !_hudVisible) return;
            SurvivalHudSnapshot snap;
            lock (HudLock) snap = _hudSnapshot;
            Hud.Draw(snap, _hudVisible, Write);
        }

        // ---- Hub Bridge Helpers ---------------------------------------------------------

        internal static bool IsInstalled => _installed;
        internal static bool IsSessionActive => _sessionActive;
        internal static bool IsHudVisible => _hudVisible;
        internal static SurvivalSettings SettingsSnapshot => _settings;
        internal static bool PrefEnabled => _enabledEntry?.Value ?? _settings.Enabled;
        internal static string PrefRealmFilter => _realmFilterEntry?.Value ?? _settings.SurvivalRealmName;

        internal static SurvivalHudSnapshot GetHudSnapshotCopy()
        {
            lock (HudLock) return _hudSnapshot;
        }

        internal static void ToggleHudVisible()
        {
            _hudVisible = !_hudVisible;
            Write("HUD visibility toggled via Hub -> " + _hudVisible);
        }

        internal static void SetSurvivalPrefsForNextLaunch(bool enabled, string realmFilter)
        {
            string trimmed = (realmFilter ?? string.Empty).Trim();
            if (_enabledEntry != null) _enabledEntry.Value = enabled;
            if (_realmFilterEntry != null) _realmFilterEntry.Value = trimmed;
            try { MelonPreferences.Save(); } catch (Exception e) { LogError("hub-save-prefs", e); }
            Write("Hub updated [NRFWSurvival] enabled=" + enabled + " survival_realm_name='" + trimmed + "' (takes effect on next game launch)");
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
                    description: "Show compact IMGUI survival status overlay while in an active survival session.").Value,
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
            Patch(_harmony, typeof(Session), "CreateRuntimeConfig",
                new[] { typeof(RealmContents) }, nameof(AfterCreateRuntimeConfig), typeof(RuntimeConfig));
            Patch(_harmony, typeof(SystemSetup), "CreateSystems",
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) }, nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
            Patch(_harmony, typeof(SurvivalModeAPI), "IsSurvivalModeActive",
                Type.EmptyTypes, nameof(AfterIsSurvivalModeActiveNoArg), typeof(bool));
            Patch(_harmony, typeof(SurvivalModeAPI), "IsSurvivalModeActive",
                new[] { typeof(Frame) }, nameof(AfterIsSurvivalModeActiveFrame), typeof(bool));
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

        // ---- Harmony Postfixes ---------------------------------------------------------

        private static void AfterCreateRuntimeConfig(Session __instance, RealmContents __0, ref RuntimeConfig __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed) return;
            try
            {
                bool? isOffline = null;
                if (__instance != null)
                {
                    bool offlineFlag = __instance.IsOffline;
                    bool onlineFlag = __instance.IsOnline;
                    isOffline = offlineFlag && !onlineFlag;
                }

                string realmName = __0?.RealmName ?? string.Empty;
                bool active = SurvivalPolicy.ShouldActivateSession(_settings, isOffline, realmName, out string reason);

                ResetSessionState(active, realmName);

                if (!active)
                {
                    Write("session standby: reason=" + reason + " offline=" + (isOffline.HasValue ? isOffline.Value.ToString() : "?") +
                          " realm='" + realmName + "'");
                    return;
                }

                ApplyUnitySurvivalModeConfig(_settings);
                if (__result?.User != null)
                {
                    ApplyRuntimeConfigUserData(__result.User, _settings);
                }

                Write("session ACTIVATED: realm='" + realmName + "' offline=true hunger=" + _settings.EnableHunger +
                      " decay=" + _settings.EffectiveHungerDecayPerSecond.ToString("0.###", CultureInfo.InvariantCulture) +
                      " starvDmg=" + _settings.EffectiveStarvationDamagePerSecond.ToString("0.###", CultureInfo.InvariantCulture) +
                      " respawns=" + (_settings.EnableLimitedRespawn ? _settings.MaxRespawnAttempts.ToString(CultureInfo.InvariantCulture) : "unlimited") +
                      " dropInv=" + _settings.DropInventoryOnDeath + " danger=" + _settings.EnableDangerProgression +
                      " factions=" + _settings.EnableFactionProgression + " quests=" + _settings.EnableQuestProgression);
            }
            catch (Exception e)
            {
                _sessionActive = false;
                LogError("create-runtime-config", e);
            }
        }

        private static void AfterCreateSystems(RuntimeConfig __0, SimulationConfig __1, ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_sessionActive || __result == null) return;
            try
            {
                TrackedSystems.Clear();
                _enableChecks = 0;

                var present = new HashSet<string>(StringComparer.Ordinal);
                foreach (var system in __result)
                    CollectSystems(system, present, 0);

                string[] missing = SurvivalPolicy.FindMissingSystems(present);
                Write("systems scan: total=" + present.Count +
                      " SurvivalHunger=" + present.Contains("SurvivalHungerSystem") +
                      " SurvivalFood=" + present.Contains("SurvivalFoodConsumptionSystem") +
                      " SurvivalSpawnFilter=" + present.Contains("SurvivalSpawnFilterSystem") +
                      " SurvivalProgression=" + present.Contains(SurvivalPolicy.SurvivalProgressionSystemName) +
                      " SurvivalQuestProgression=" + present.Contains(SurvivalPolicy.SurvivalQuestProgressionSystemName));

                if (missing.Length == 0) return;

                var grown = new Il2CppReferenceArray<SystemBase>(__result.Length + missing.Length);
                for (int i = 0; i < __result.Length; ++i)
                    grown[i] = __result[i];

                for (int i = 0; i < missing.Length; ++i)
                {
                    SystemBase created = missing[i] == SurvivalPolicy.SurvivalProgressionSystemName
                        ? (SystemBase)new SurvivalProgressionSystem()
                        : new SurvivalQuestProgressionSystem();
                    grown[__result.Length + i] = created;
                    TrackedSystems[missing[i]] = created;
                }

                __result = grown;
                Write("APPENDED missing survival systems: " + string.Join(", ", missing));
            }
            catch (Exception e)
            {
                LogError("create-systems", e);
            }
        }

        private static void AfterIsSurvivalModeActiveNoArg(ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (_installed && _sessionActive)
                __result = true;
        }

        private static void AfterIsSurvivalModeActiveFrame(Frame __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_sessionActive) return;
            try
            {
                if (__0?.Game != null && !__0.Game.IsOffline)
                    return;
                __result = true;
            }
            catch
            {
                // Keep vanilla return value on unexpected frame state.
            }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_sessionActive || __0 == null || !__0.IsVerified) return;
            try
            {
                // Hard single-player safety guard on the simulation thread.
                if (__0.Game != null && !__0.Game.IsOffline)
                {
                    _sessionActive = false;
                    if (!_onlineAbortLogged)
                    {
                        _onlineAbortLogged = true;
                        Write("ABORTED survival activation in online session to prevent desync.");
                    }
                    return;
                }

                EnsureTrackedSystemsEnabled(__0);

                if (!_initializedInFrame)
                {
                    _initializedInFrame = true;
                    if (__0.RuntimeConfig?.User != null && !__0.RuntimeConfig.User.SurvivalEnabled)
                    {
                        ApplyRuntimeConfigUserData(__0.RuntimeConfig.User, _settings);
                        Write("re-applied RuntimeConfig.User survival parameters on first verified frame=" + __0.Number);
                    }
                    try
                    {
                        SurvivalModeAPI.InitializeSurvivalMode(__0);
                        Write("called SurvivalModeAPI.InitializeSurvivalMode at frame=" + __0.Number);
                    }
                    catch (Exception initEx)
                    {
                        LogError("initialize-survival-mode", initEx);
                    }
                }

                int frameNo = __0.Number;
                if (frameNo - _lastHudSampleFrame >= HudSampleIntervalFrames || frameNo < _lastHudSampleFrame)
                {
                    _lastHudSampleFrame = frameNo;
                    SampleHudTelemetry(__0);
                }
            }
            catch (Exception e)
            {
                LogError("end-of-frame", e);
            }
        }

        private static void AfterSurvivalPlayerDied(Frame __0, EntityRef __1, Damage __2, DamageResponse __3, int __4)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || !_sessionActive || __0 == null || !__0.IsVerified) return;
            try
            {
                if (__0.Game != null && !__0.Game.IsOffline) return;
                if (!__1.IsValid) return;

                long boundRaw = Interlocked.Read(ref _boundHeroRaw);
                if (boundRaw != 0 && unchecked((ulong)boundRaw) != __1.Raw)
                    return;

                int frameNo = __0.Number;
                if (frameNo == _lastDeathFrame) return;
                _lastDeathFrame = frameNo;

                int deaths = Interlocked.Increment(ref _sessionDeathCount);
                int remaining = SurvivalPolicy.RemainingRespawns(_settings.MaxRespawnAttempts, deaths);
                Write("hero died: entity=" + __1.Raw + " frame=" + frameNo + " chunk=" + __4 +
                      " deaths=" + deaths + " remaining_respawns=" +
                      (_settings.EnableLimitedRespawn ? remaining.ToString(CultureInfo.InvariantCulture) : "unlimited"));

                if (_settings.EnableLimitedRespawn && remaining == 0)
                {
                    Write("WARNING: limited respawn attempts exhausted (" + deaths + "/" + _settings.MaxRespawnAttempts + ").");
                }

                SampleHudTelemetry(__0);
            }
            catch (Exception e)
            {
                LogError("on-player-died", e);
            }
        }

        // ---- Simulation & Config helpers -----------------------------------------------

        private static void ResetSessionState(bool active, string realmName)
        {
            _sessionActive = active;
            _sessionRealmName = realmName ?? string.Empty;
            _initializedInFrame = false;
            _onlineAbortLogged = false;
            _enableChecks = 0;
            _lastDeathFrame = -1;
            _lastHudSampleFrame = -1000;
            Interlocked.Exchange(ref _sessionDeathCount, 0);
            Interlocked.Exchange(ref _boundHeroRaw, 0);
            TrackedSystems.Clear();

            lock (HudLock)
            {
                _hudSnapshot = new SurvivalHudSnapshot(
                    sessionActive: active,
                    hasBoundHero: false,
                    hungerEnabled: _settings.EnableHunger,
                    hasHungerComponent: false,
                    hungerInitialized: false,
                    currentHunger: 0f,
                    maxHunger: _settings.MaxHunger,
                    starvationThreshold: _settings.StarvationThreshold,
                    permadeathEnabled: _settings.EnablePermadeath,
                    limitedRespawnEnabled: _settings.EnableLimitedRespawn,
                    maxRespawnAttempts: _settings.MaxRespawnAttempts,
                    deathsUsed: 0,
                    hasDangerInfo: false,
                    currentDangerLevel: 0,
                    baseDangerLevel: 0,
                    maxDangerLevel: 0,
                    regionName: string.Empty,
                    realmName: _sessionRealmName);
            }
        }

        private static void ApplyUnitySurvivalModeConfig(SurvivalSettings s)
        {
            try
            {
                var cfg = SurvivalModeConfig.Instance;
                if (cfg == null)
                {
                    SurvivalModeConfig.Initialize();
                    cfg = SurvivalModeConfig.Instance;
                }
                if (cfg == null)
                {
                    Write("SurvivalModeConfig.Instance is null; relying on RuntimeConfig.User overrides.");
                    return;
                }

                cfg.m_activateHungerSystem = s.EnableHunger;
                cfg.m_hungerDecayRate = s.EffectiveHungerDecayPerSecond;
                cfg.m_maxHungerCapacity = s.MaxHunger;
                cfg.m_starvationThreshold = s.StarvationThreshold;
                cfg.m_starvationDamageRate = s.EffectiveStarvationDamagePerSecond;
                cfg.m_combatHungerMultiplier = s.CombatHungerMultiplier;
                cfg.m_movementHungerMultiplier = s.MovementHungerMultiplier;
                cfg.m_restingHungerMultiplier = s.RestingHungerMultiplier;
                cfg.m_respawnHungerRefillFraction = s.RespawnHungerRefillFraction;
                cfg.m_activateTimeOfDayImmediately = s.ActivateTimeOfDayImmediately;
                cfg.m_startTimeOfDay = s.StartTimeOfDay;
                cfg.m_enablePermadeath = s.EnablePermadeath;
                cfg.m_enableLimitedRespawn = s.EnableLimitedRespawn;
                cfg.m_maxRespawnAttempts = s.MaxRespawnAttempts;
                cfg.m_dropInventoryOnDeath = s.DropInventoryOnDeath;
                cfg.m_oneChanceDeathBag = s.OneChanceDeathBag;
                cfg.m_disableWhispers = s.DisableWhispers;
                cfg.m_disablePreplacedBonfires = s.DisablePreplacedBonfires;
                cfg.m_autoOpenStoryTimelines = s.AutoOpenStoryTimelines;
                cfg.m_survivalPlacementPrecision = s.PlacementPrecision;
                cfg.m_progressAdjustDanger = s.EnableDangerProgression;
                cfg.m_progressUpdateSeconds = s.DangerUpdateSeconds;
                cfg.m_progressFullRampMinutes = s.DangerFullRampMinutes;
                cfg.m_progressMaxDangerBump = s.DangerMaxBump;
                cfg.m_factionProgressionEnabled = s.EnableFactionProgression;
                cfg.m_factionRotationMinutes = s.FactionRotationMinutes;
                cfg.m_factionRotateOnlyWhenFogged = s.FactionRotateOnlyWhenFogged;
                cfg.m_disableSafeHavensInSurvival = s.DisableSafeHavens;
                cfg.m_enableQuestStateProgression = s.EnableQuestProgression;
                cfg.m_quantumDebugLogs = s.QuantumDebugLogs;
            }
            catch (Exception e)
            {
                LogError("apply-unity-config", e);
            }
        }

        private static void ApplyRuntimeConfigUserData(RuntimeConfigUserData user, SurvivalSettings s)
        {
            user.SurvivalEnabled = true;
            user.SurvivalDropInventoryOnDeath = s.DropInventoryOnDeath;
            user.SurvivalOneChanceDeathBag = s.OneChanceDeathBag;
            user.SurvivalRespawnHungerRefillFraction = FP.FromFloat_UNSAFE(s.RespawnHungerRefillFraction);
            user.SurvivalHungerCapacity = FP.FromFloat_UNSAFE(s.MaxHunger);
            user.SurvivalHungerDecayPerSecond = FP.FromFloat_UNSAFE(s.EffectiveHungerDecayPerSecond);
            user.SurvivalCombatMultiplier = FP.FromFloat_UNSAFE(s.CombatHungerMultiplier);
            user.SurvivalMovementMultiplier = FP.FromFloat_UNSAFE(s.MovementHungerMultiplier);
            user.SurvivalRestingMultiplier = FP.FromFloat_UNSAFE(s.RestingHungerMultiplier);
            user.SurvivalStarvationThresholdPoints = FP.FromFloat_UNSAFE(s.StarvationThreshold);
            user.SurvivalStarvationDamagePerSecond = FP.FromFloat_UNSAFE(s.EffectiveStarvationDamagePerSecond);
            user.SurvivalPlacementPrecision = FP.FromFloat_UNSAFE(s.PlacementPrecision);
            user.SurvivalAutoOpenStoryTimelines = s.AutoOpenStoryTimelines;
            user.SurvivalProgressAdjustDanger = s.EnableDangerProgression;
            user.SurvivalProgressUpdateSeconds = s.DangerUpdateSeconds;
            user.SurvivalProgressFullRampMinutes = s.DangerFullRampMinutes;
            user.SurvivalProgressMaxDangerBump = s.DangerMaxBump;
            user.SurvivalFactionProgressionEnabled = s.EnableFactionProgression;
            user.SurvivalFactionRotationMinutes = s.FactionRotationMinutes;
            user.SurvivalFactionRotateOnlyWhenFogged = s.FactionRotateOnlyWhenFogged;
            user.SurvivalDisableSafeHavens = s.DisableSafeHavens;
            user.SurvivalQuestStateProgressionEnabled = s.EnableQuestProgression;
            user.SurvivalDebugLogs = s.QuantumDebugLogs;

            if (s.EnableQuestProgression)
            {
                var thresholds = new Il2CppReferenceArray<SurvivalQuestStateThresholdConfig>(SurvivalBaseline.QuestStateThresholds.Length);
                for (int i = 0; i < SurvivalBaseline.QuestStateThresholds.Length; ++i)
                {
                    var src = SurvivalBaseline.QuestStateThresholds[i];
                    var dst = new SurvivalQuestStateThresholdConfig
                    {
                        QuestAssetId = src.QuestAssetId,
                        MinAverageLevel = src.MinAverageLevel,
                        CompleteQuest = true,
                    };
                    thresholds[i] = dst;
                }
                user.SurvivalQuestStateThresholds = thresholds;
            }
        }

        private static void CollectSystems(SystemBase system, HashSet<string> present, int depth)
        {
            if (system == null || depth > 16) return;
            string name = system.GetIl2CppType().Name;
            present.Add(name);
            if (Array.IndexOf(SurvivalPolicy.RequiredMissingSystems, name) >= 0 && !TrackedSystems.ContainsKey(name))
                TrackedSystems[name] = system;
            var children = system._children;
            if (children != null)
            {
                foreach (var child in children)
                    CollectSystems(child, present, depth + 1);
            }
        }

        private static void EnsureTrackedSystemsEnabled(Frame f)
        {
            if (_enableChecks >= 3) return;
            ++_enableChecks;
            foreach (var pair in TrackedSystems)
            {
                bool on = pair.Value.IsEnabledInHierarchy(f);
                if (!on)
                {
                    pair.Value.Enable(f);
                    Write("ENABLED " + pair.Key + " (was off); now=" + pair.Value.IsEnabledInHierarchy(f));
                }
                else if (_enableChecks == 1)
                {
                    Write(pair.Key + " active in frame hierarchy");
                }
            }
        }

        private static unsafe void SampleHudTelemetry(Frame f)
        {
            long rawHero = Interlocked.Read(ref _boundHeroRaw);
            if (rawHero == 0) return;

            var hero = new EntityRef { Raw = unchecked((ulong)rawHero) };
            if (!hero.IsValid) return;

            bool hasHunger = false;
            bool hungerInit = false;
            float curHunger = 0f;
            float maxHunger = _settings.MaxHunger;

            try
            {
                if (_hungerCompIndex < 0)
                    _hungerCompIndex = ComponentTypeId.GetComponentIndex("SurvivalHungerComponent");

                if (_hungerCompIndex > 0 && f.Has(hero, _hungerCompIndex))
                {
                    var comp = (SurvivalHungerComponent*)f.GetPointer(hero, _hungerCompIndex);
                    if (comp != null)
                    {
                        hasHunger = true;
                        hungerInit = comp->IsInitialized.Value != 0;
                        curHunger = comp->SurvivalHunger.RawValue / 65536.0f;
                        float compMax = comp->MaxSurvivalHunger.RawValue / 65536.0f;
                        if (compMax > 0f) maxHunger = compMax;
                    }
                }
            }
            catch (Exception e)
            {
                LogError("sample-hunger", e);
            }

            bool hasDanger = false;
            int curDanger = 0;
            int baseDanger = 0;
            int maxDanger = 0;
            string regionName = string.Empty;

            try
            {
                var node = StreamingAPI.GetNodeContainingEntity(f, hero, StreamingNodeKind.Chunk)
                           ?? StreamingAPI.GetNodeContainingEntity(f, hero, StreamingNodeKind.Area);
                if (node != null && f.PlagueSystem != null)
                {
                    hasDanger = true;
                    curDanger = f.PlagueSystem.GetDangerLevelForNode(f, node);
                    baseDanger = node.BaseDangerLevel;
                    maxDanger = node.MaxDangerLevel;
                    regionName = node.Name ?? string.Empty;
                }
            }
            catch (Exception e)
            {
                LogError("sample-danger", e);
            }

            int deathsUsed = Volatile.Read(ref _sessionDeathCount);
            var snapshot = new SurvivalHudSnapshot(
                sessionActive: _sessionActive,
                hasBoundHero: true,
                hungerEnabled: _settings.EnableHunger,
                hasHungerComponent: hasHunger,
                hungerInitialized: hungerInit,
                currentHunger: curHunger,
                maxHunger: maxHunger,
                starvationThreshold: _settings.StarvationThreshold,
                permadeathEnabled: _settings.EnablePermadeath,
                limitedRespawnEnabled: _settings.EnableLimitedRespawn,
                maxRespawnAttempts: _settings.MaxRespawnAttempts,
                deathsUsed: deathsUsed,
                hasDangerInfo: hasDanger,
                currentDangerLevel: curDanger,
                baseDangerLevel: baseDanger,
                maxDangerLevel: maxDanger,
                regionName: regionName,
                realmName: _sessionRealmName);

            lock (HudLock) _hudSnapshot = snapshot;
        }

        private static void PublishHeroUnbound()
        {
            lock (HudLock)
            {
                _hudSnapshot = new SurvivalHudSnapshot(
                    sessionActive: _sessionActive,
                    hasBoundHero: false,
                    hungerEnabled: _settings.EnableHunger,
                    hasHungerComponent: false,
                    hungerInitialized: false,
                    currentHunger: 0f,
                    maxHunger: _settings.MaxHunger,
                    starvationThreshold: _settings.StarvationThreshold,
                    permadeathEnabled: _settings.EnablePermadeath,
                    limitedRespawnEnabled: _settings.EnableLimitedRespawn,
                    maxRespawnAttempts: _settings.MaxRespawnAttempts,
                    deathsUsed: Volatile.Read(ref _sessionDeathCount),
                    hasDangerInfo: false,
                    currentDangerLevel: 0,
                    baseDangerLevel: 0,
                    maxDangerLevel: 0,
                    regionName: string.Empty,
                    realmName: _sessionRealmName);
            }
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

        private static void LogError(string scope, Exception e)
        {
            if (Interlocked.Increment(ref _errors) <= 12)
                Write("ERROR [" + scope + "] " + e.GetType().Name + ": " + e.Message);
        }

        private static void Write(string line)
        {
            PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [NRFWSurvival] " + line);
        }

        private static void FlushLogs()
        {
            if (string.IsNullOrEmpty(_logPath) || PendingLogs.IsEmpty) return;
            try
            {
                using var sw = new StreamWriter(_logPath, append: true);
                while (PendingLogs.TryDequeue(out string line))
                    sw.WriteLine(line);
            }
            catch
            {
                // Avoid throwing from diagnostic log flushes.
            }
        }
    }
}
