using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(typeof(NRFW.WingedMother.WingedMotherMod), NRFW.WingedMother.WingedMotherCatalog.PluginName, NRFW.WingedMother.WingedMotherCatalog.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace NRFW.WingedMother
{
    /// <summary>
    /// MelonPreferences-backed configuration for NRFWWingedMother (T-175).
    /// Zero IMGUI, zero F-key panels (complies with T-135).
    /// </summary>
    internal sealed class WingedMotherConfig
    {
        internal static readonly WingedMotherConfig Current = new();

        public bool Enabled { get; private set; } = true;
        public string ChallengeHotkey { get; private set; } = WingedMotherCatalog.DefaultHotkeyName;
        public int ChallengeHotkeyVk { get; private set; } = WingedMotherCatalog.DefaultHotkeyVk;
        public bool AbortRequiresShift { get; private set; } = true;
        public int MaxLiveParasites { get; private set; } = WingedMotherCatalog.DefaultMaxLiveParasites;
        public int EggLaySpawnCount { get; private set; } = WingedMotherCatalog.DefaultEggLaySpawnCount;
        public int ScreamMaxPerCast { get; private set; } = WingedMotherCatalog.DefaultScreamMaxPerCast;
        public float CeilingDropHeight { get; private set; } = WingedMotherCatalog.DefaultCeilingDropHeight;
        public bool EnablePincerGrabFix { get; private set; } = true;
        public bool EnableFrenzyProjectileFix { get; private set; } = true;
        public bool EnableJumpBackRestoration { get; private set; } = true;
        public bool EnableSubstituteAudio { get; private set; } = true;
        public bool EnableParasiteAvatarSwap { get; private set; } = true;
        public int VictoryRewardCopper { get; private set; } = WingedMotherCatalog.DefaultVictoryRewardCopper;
        public float DisengageRadius { get; private set; } = WingedMotherCatalog.DefaultDisengageDistanceMeters;
        public bool ScaleToHeroLevelFloor { get; private set; } = true;
        public bool AllowSacramentSpawn { get; private set; } = false;
        public bool VerboseDiagnostics { get; private set; } = true;
        public string BossDisplayNameOverride { get; private set; } = "";

        internal void LoadFromPreferences()
        {
            var category = MelonPreferences.CreateCategory(
                WingedMotherCatalog.PreferencesCategory,
                "NRFW Winged Mother (T-175)");

            Enabled = category.CreateEntry("Enabled", true,
                description: "Master switch for The Winged Mother Boss restoration plugin.").Value;

            string rawHotkey = category.CreateEntry("ChallengeHotkey", WingedMotherCatalog.DefaultHotkeyName,
                description: "Focus-gated hotkey to start/retry The Winged Mother Boss fight (default F7; bare key = start/retry, Shift+key = abort).").Value;
            var normHotkey = WingedMotherHotkeyPolicy.NormalizeHotkey(rawHotkey);
            ChallengeHotkey = normHotkey.CanonicalName;
            ChallengeHotkeyVk = normHotkey.VirtualKey;
            if (normHotkey.UsedFallback && !string.IsNullOrWhiteSpace(rawHotkey))
                WingedMotherLog.Warn("invalid ChallengeHotkey '" + rawHotkey + "'; using fallback " + ChallengeHotkey);

            AbortRequiresShift = category.CreateEntry("AbortRequiresShift", true,
                description: "When true (default), Shift+ChallengeHotkey aborts/cleans up an active fight; when false, bare ChallengeHotkey aborts if a fight is active.").Value;

            MaxLiveParasites = Math.Clamp(category.CreateEntry("MaxLiveParasites", WingedMotherCatalog.DefaultMaxLiveParasites,
                description: "Maximum simultaneous live Bat Parasites owned by The Winged Mother (0..12, default 3).").Value,
                WingedMotherCatalog.MinMaxLiveParasites, WingedMotherCatalog.MaxMaxLiveParasites);

            EggLaySpawnCount = Math.Clamp(category.CreateEntry("EggLaySpawnCount", WingedMotherCatalog.DefaultEggLaySpawnCount,
                description: "Number of Bat Parasites spawned per abdominal egg-laying detach (0..6, default 1).").Value,
                WingedMotherCatalog.MinPerCastSpawns, WingedMotherCatalog.MaxPerCastSpawns);

            ScreamMaxPerCast = Math.Clamp(category.CreateEntry("ScreamMaxPerCast", WingedMotherCatalog.DefaultScreamMaxPerCast,
                description: "Maximum Bat Parasites dropped per Scream Summon cast (0..6, default 2).").Value,
                WingedMotherCatalog.MinPerCastSpawns, WingedMotherCatalog.MaxPerCastSpawns);

            float rawDrop = category.CreateEntry("CeilingDropHeight", WingedMotherCatalog.DefaultCeilingDropHeight,
                description: "Scream Summon ceiling drop height in meters (clamped safely to 1.5..8.0, default 4.0).").Value;
            CeilingDropHeight = WingedMotherSummonPolicy.ClampSafeCeilingDropHeight(rawDrop, donorKillFallZeroed: true);

            EnablePincerGrabFix = category.CreateEntry("EnablePincerGrabFix", true,
                description: "Enable Pincer Grab completion fix on the private Winged Mother Boss clone.").Value;

            EnableFrenzyProjectileFix = category.CreateEntry("EnableFrenzyProjectileFix", true,
                description: "Enable 360 Frenzy Falling Projectile bug fix on the private Winged Mother Boss clone.").Value;

            EnableJumpBackRestoration = category.CreateEntry("EnableJumpBackRestoration", true,
                description: "Enable Jump Back native action restoration on the private Winged Mother Boss AI.").Value;

            EnableSubstituteAudio = category.CreateEntry("EnableSubstituteAudio", true,
                description: "Enable Character-bank substitute Wwise audio cues for silent Winged Mother animations.").Value;

            EnableParasiteAvatarSwap = category.CreateEntry("EnableParasiteAvatarSwap", true,
                description: "Enable native Bat Parasite 3D avatar swap onto summoned parasite minions.").Value;

            VictoryRewardCopper = Math.Clamp(category.CreateEntry("VictoryRewardCopper", WingedMotherCatalog.DefaultVictoryRewardCopper,
                description: "One-time copper reward settled on verified Boss victory (0..100000, default 500).").Value, 0, 100000);

            float rawDisengage = category.CreateEntry("DisengageRadius", WingedMotherCatalog.DefaultDisengageDistanceMeters,
                description: "Distance in meters beyond which the active encounter disengages and cleans up (15..120, default 45).").Value;
            DisengageRadius = float.IsFinite(rawDisengage)
                ? Math.Clamp(rawDisengage, 15.0f, 120.0f)
                : WingedMotherCatalog.DefaultDisengageDistanceMeters;

            ScaleToHeroLevelFloor = category.CreateEntry("ScaleToHeroLevelFloor", true,
                description: "Floor Winged Mother and Bat Parasite level to max(areaDangerLevel, heroLevel) so low-level zones cannot one-shot the Boss.").Value;

            AllowSacramentSpawn = category.CreateEntry("AllowSacramentSpawn", false,
                description: "Allow spawning The Winged Mother inside Sacrament town (default false to protect Sacrament NPCs and guards from combat interference).").Value;

            VerboseDiagnostics = category.CreateEntry("VerboseDiagnostics", true,
                description: "Emit detailed phase, summon, HUD, view, and audio diagnostics to UserData/NRFWWingedMother.log.").Value;

            BossDisplayNameOverride = (category.CreateEntry("BossDisplayNameOverride", "",
                description: "Optional custom Boss HUD title override. Leave empty to use native localization / default fallback.").Value ?? "").Trim();
        }
    }

    /// <summary>
    /// Excavation-line overlay plugin restoring The Winged Mother (<c>npcSpiderBatBoss</c>) Boss fight,
    /// abdominal egg-laying &amp; scream Bat Parasite summons, native Boss HUD, and substitute Wwise audio.
    /// Offline-only, zero persistent save mutation, zero IMGUI, zero regression on friendly spider_bat rune.
    /// </summary>
    public sealed class WingedMotherMod : MelonMod
    {
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;

        private static readonly Stopwatch UptimeClock = Stopwatch.StartNew();
        private static readonly WingedMotherHotkeyDetector HotkeyDetector = new(WingedMotherCatalog.DefaultHotkeyCooldownSec);
        private static readonly WingedMotherCircuitBreaker HotkeyBreaker = new("hotkey", 5);
        private static readonly uint CurrentPid = (uint)Environment.ProcessId;

        private static HarmonyLib.Harmony _simHarmony;
        private static HarmonyLib.Harmony _viewHarmony;
        private static volatile bool _active;
        private static bool _deferredViewHooksPending;
        private static bool _virtualMetadataPreloaded;
        private static int _unityMainThreadId;
        private static int _pendingHotkeyReset;
        private static bool _hotkeyGateErrorLogged;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _unityMainThreadId = Environment.CurrentManagedThreadId;
            WingedMotherLog.Init(MelonEnvironment.UserDataDirectory);

            string line = ReadAssemblyMetadata("NrfwLine") ?? "excavation";
            string branch = ReadAssemblyMetadata("GitBranch") ?? "unknown";
            string commit = ReadAssemblyMetadata("GitCommit") ?? "unknown";
            string dirtyMeta = ReadAssemblyMetadata("GitDirty");
            string dirty = string.Equals(dirtyMeta, "true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
            string built = ReadAssemblyMetadata("BuildTimeUtc");
            if (string.IsNullOrWhiteSpace(built)) built = "unknown";
            string banner = "[nrfw-build] plugin=" + Info.Name +
                            " version=" + Info.Version +
                            " line=" + line +
                            " branch=" + branch +
                            " commit=" + commit +
                            " dirty=" + dirty +
                            " built=" + built;
            LoggerInstance.Msg(banner);
            WingedMotherLog.Info(banner);

            var cfg = WingedMotherConfig.Current;
            cfg.LoadFromPreferences();
            WingedMotherLog.Info(
                "config: enabled=" + cfg.Enabled +
                " hotkey=" + cfg.ChallengeHotkey + "(0x" + cfg.ChallengeHotkeyVk.ToString("X2", CultureInfo.InvariantCulture) + ")" +
                " abortRequiresShift=" + cfg.AbortRequiresShift +
                " maxParasites=" + cfg.MaxLiveParasites +
                " eggLay=" + cfg.EggLaySpawnCount +
                " screamMax=" + cfg.ScreamMaxPerCast +
                " dropHeight=" + cfg.CeilingDropHeight.ToString("0.##", CultureInfo.InvariantCulture) +
                " pincerFix=" + cfg.EnablePincerGrabFix +
                " frenzyFix=" + cfg.EnableFrenzyProjectileFix +
                " jumpBack=" + cfg.EnableJumpBackRestoration +
                " audio=" + cfg.EnableSubstituteAudio +
                " avatarSwap=" + cfg.EnableParasiteAvatarSwap +
                " rewardCopper=" + cfg.VictoryRewardCopper +
                " disengageRadius=" + cfg.DisengageRadius.ToString("0.#", CultureInfo.InvariantCulture) +
                " scaleToHeroFloor=" + cfg.ScaleToHeroLevelFloor +
                " allowSacramentSpawn=" + cfg.AllowSacramentSpawn +
                " verbose=" + cfg.VerboseDiagnostics +
                " nameOverride='" + cfg.BossDisplayNameOverride + "'");

            if (!cfg.Enabled)
            {
                WingedMotherLog.Info("DISABLED by MelonPreferences Enabled=false");
                WingedMotherLog.Flush();
                return;
            }

            try
            {
                WingedMotherBuildGuard.Verify(MelonEnvironment.ModsDirectory, WingedMotherLog.Info);
            }
            catch (Exception ex)
            {
                WingedMotherLog.Warn("DISABLED build guard failed: " + ex.GetType().Name + ": " + ex.Message);
                WingedMotherLog.Flush();
                return;
            }

            // P29-G-CRITICAL-1 (T-015/T-162/T-163 CoreCLR 0xC0000005 defense):
            // 1. Preload descendant CLR MethodTables BEFORE any Harmony patch touches virtual slots.
            // 2. Install ONLY non-virtual / 0-descendant hooks in OnInitializeMelon(); defer virtual
            //    EntityView / CharacterView / NpcEntityData hooks until first OnUpdate() after all
            //    plugins' OnLateInitializeMelon() JIT preflights (e.g., CrucibleUnlock) have finished.
            PreloadVirtualHookMetadata();

            var simOwner = new HarmonyLib.Harmony("NRFW.WingedMother.Sim");
            try
            {
                WingedMotherAssets.InstallHooks(simOwner);
                WingedMotherSimulation.InstallHooks(simOwner);
                WingedMotherPresentation.InstallHooks(simOwner);

                _simHarmony = simOwner;
                _active = true;
                WingedMotherLog.Info("initialized sim/assets/presentation hooks (view+HUD hooks deferred to first OnUpdate; press " + cfg.ChallengeHotkey + " in offline solo to challenge, Shift+" + cfg.ChallengeHotkey + " to abort)");
            }
            catch (Exception ex)
            {
                _active = false;
                _deferredViewHooksPending = false;
                try { WingedMotherFourthTrialBridge.Detach(); } catch (Exception) { }
                try { WingedMotherViews.UninstallNativeHooks(); } catch (Exception) { }
                try { WingedMotherSimulation.UninstallNativeHooks(); } catch (Exception) { }
                try { _viewHarmony?.UnpatchSelf(); } catch (Exception) { }
                _viewHarmony = null;
                try { simOwner.UnpatchSelf(); } catch (Exception) { }
                _simHarmony = null;
                WingedMotherLog.Error("DISABLED sim hook install failed: " + ex.GetType().Name + ": " + ex.Message);
                LoggerInstance.Warning("[WingedMother] hook install failed; plugin disabled safely: " + ex.Message);
            }

            WingedMotherLog.Flush();
        }

        public override void OnLateInitializeMelon()
        {
            if (_active)
            {
                _deferredViewHooksPending = true;
                WingedMotherFourthTrialBridge.TryAttach();
                WingedMotherLog.Flush();
            }
        }

        public override void OnUpdate()
        {
            if (!_active) return;

            if (_deferredViewHooksPending)
            {
                _deferredViewHooksPending = false;
                if (!InstallDeferredViewAndHudHooks())
                    return;
            }

            try { WingedMotherViews.Pump(); }
            catch (Exception ex) { WingedMotherLog.Error("[views] pump failed: " + ex.GetType().Name + ": " + ex.Message); }

            try { WingedMotherPresentation.Update(); }
            catch (Exception ex) { WingedMotherLog.Error("[presentation] update failed: " + ex.GetType().Name + ": " + ex.Message); }

            PollChallengeHotkey();
            WingedMotherLog.Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _active = false;
            _deferredViewHooksPending = false;
            try { WingedMotherFourthTrialBridge.Detach(); } catch (Exception) { }
            try { WingedMotherViews.UninstallNativeHooks(); } catch (Exception) { }
            try { WingedMotherSimulation.UninstallNativeHooks(); } catch (Exception) { }
            try { _viewHarmony?.UnpatchSelf(); } catch (Exception) { }
            _viewHarmony = null;
            try { _simHarmony?.UnpatchSelf(); } catch (Exception) { }
            _simHarmony = null;
            OnSessionReset();
            WingedMotherLog.Info("deinitialized");
            WingedMotherLog.Flush();
        }

        private bool InstallDeferredViewAndHudHooks()
        {
            PreloadVirtualHookMetadata();

            var viewOwner = new HarmonyLib.Harmony("NRFW.WingedMother.Views");
            try
            {
                WingedMotherViews.InstallHooks(viewOwner);
                WingedMotherBossHud.InstallHooks(viewOwner);
                _viewHarmony = viewOwner;
                WingedMotherLog.Info("[mod] deferred view+HUD hooks installed on first OnUpdate");
                WingedMotherLog.Flush();
                return true;
            }
            catch (Exception ex)
            {
                _active = false;
                _deferredViewHooksPending = false;
                try { WingedMotherFourthTrialBridge.Detach(); } catch (Exception) { }
                try { WingedMotherViews.UninstallNativeHooks(); } catch (Exception) { }
                try { WingedMotherSimulation.UninstallNativeHooks(); } catch (Exception) { }
                try { viewOwner.UnpatchSelf(); } catch (Exception) { }
                _viewHarmony = null;
                try { _simHarmony?.UnpatchSelf(); } catch (Exception) { }
                _simHarmony = null;
                WingedMotherLog.Error("DISABLED deferred view+HUD hook install failed: " + ex.GetType().Name + ": " + ex.Message);
                LoggerInstance.Warning("[WingedMother] deferred view+HUD hook install failed; plugin disabled safely: " + ex.Message);
                WingedMotherLog.Flush();
                return false;
            }
        }

        // Preloads CLR MethodTables for every descendant of our virtual Harmony hook targets
        // (EntityView, CharacterView, NpcEntityData / GenericNpcEntityData) before Harmony
        // detours base vtable slots, preventing .NET 6 CoreCLR GetMethodDescForSlot 0xC0000005.
        private static void PreloadVirtualHookMetadata()
        {
            if (_virtualMetadataPreloaded) return;
            _virtualMetadataPreloaded = true;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            Type[] types =
            {
                // Key EntityView descendants (incl. T-015/T-162/T-163 crash targets)
                typeof(Il2CppMoon.Forsaken.CharacterView),
                typeof(Il2Cpp.PairedActionView),
                typeof(Il2Cpp.WolfPairedActionView),
                typeof(Il2CppMoon.Forsaken.GeneralInteractableView),
                typeof(Il2CppMoon.Forsaken.PlayerControllerView),
                typeof(Il2CppMoon.Forsaken.DefaultEntityView),

                // All 23 CharacterView descendants
                typeof(Il2Cpp.DarakMutantView),
                typeof(Il2CppMoon.Forsaken.BaurusEntityView),
                typeof(Il2CppMoon.Forsaken.BoarView),
                typeof(Il2CppMoon.Forsaken.BossEntityView),
                typeof(Il2CppMoon.Forsaken.CreepHeartView),
                typeof(Il2CppMoon.Forsaken.EllsworthView),
                typeof(Il2CppMoon.Forsaken.ExecutionerShieldView),
                typeof(Il2CppMoon.Forsaken.ExecutionerView),
                typeof(Il2CppMoon.Forsaken.ForteseEntityView),
                typeof(Il2CppMoon.Forsaken.GenericNpcEntityView),
                typeof(Il2CppMoon.Forsaken.HarolEntityView),
                typeof(Il2CppMoon.Forsaken.HeroView),
                typeof(Il2CppMoon.Forsaken.HumanoidEnemyView),
                typeof(Il2CppMoon.Forsaken.HumanoidView),
                typeof(Il2CppMoon.Forsaken.InquisitorEntityView),
                typeof(Il2CppMoon.Forsaken.MagnusEntityView),
                typeof(Il2CppMoon.Forsaken.MutantSoldierView),
                typeof(Il2CppMoon.Forsaken.OdessaView),
                typeof(Il2CppMoon.Forsaken.PlagueBearView),
                typeof(Il2CppMoon.Forsaken.TornCrawlerView),
                typeof(Il2CppMoon.Forsaken.WatcherView),
                typeof(Il2CppMoon.Forsaken.WillEntityView),
                typeof(Il2CppMoon.Forsaken.WinnickEntityView),

                // All 23 NpcEntityData descendants (includes all 3 GenericNpcEntityData descendants)
                typeof(Il2CppQuantum.ArenaMasterData),
                typeof(Il2CppQuantum.BaurusData),
                typeof(Il2CppQuantum.BoarData),
                typeof(Il2CppQuantum.ChanningData),
                typeof(Il2CppQuantum.CreepHeartData),
                typeof(Il2CppQuantum.EllsworthData),
                typeof(Il2CppQuantum.ExecutionerData),
                typeof(Il2CppQuantum.ExecutionerShieldData),
                typeof(Il2CppQuantum.ForteseData),
                typeof(Il2CppQuantum.GenericNpcEntityData),
                typeof(Il2CppQuantum.HarolData),
                typeof(Il2CppQuantum.HumanoidEnemyData),
                typeof(Il2CppQuantum.InquisitorData),
                typeof(Il2CppQuantum.MagnusData),
                typeof(Il2CppQuantum.MutantSoldierData),
                typeof(Il2CppQuantum.OdessaData),
                typeof(Il2CppQuantum.PlagueBearData),
                typeof(Il2CppQuantum.SacramentSoldierData),
                typeof(Il2CppQuantum.SirenData),
                typeof(Il2CppQuantum.WatcherData),
                typeof(Il2CppQuantum.WillData),
                typeof(Il2CppQuantum.WinnickData),
                typeof(Il2CppQuantum.WolfData),
            };

            int loaded = 0;
            int totalMethods = 0;
            for (int i = 0; i < types.Length; ++i)
            {
                try
                {
                    MethodInfo[] methods = types[i].GetMethods(flags);
                    totalMethods += methods.Length;
                    loaded++;
                }
                catch (Exception ex)
                {
                    WingedMotherLog.Warn("[mod] metadata preload warning (" + types[i].Name + "): " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            WingedMotherLog.Info("[mod] preloaded virtual-hook subclass metadata: types=" + loaded + "/" + types.Length + " methods=" + totalMethods);
        }

        /// <summary>
        /// Resets all per-world/per-session runtime state across all 5 subsystems.
        /// Invoked by <see cref="WingedMotherSimulation"/> on <c>SystemSetup.CreateSystems</c>
        /// and on plugin deinitialization.
        /// </summary>
        internal static void OnSessionReset()
        {
            SafeReset("assets", WingedMotherAssets.ResetSession);
            SafeReset("simulation", WingedMotherSimulation.ResetSession);
            SafeReset("views", WingedMotherViews.ResetSession);
            SafeReset("presentation", WingedMotherPresentation.ResetSession);
            SafeReset("boss-hud", WingedMotherBossHud.ResetSession);
            if (Environment.CurrentManagedThreadId == _unityMainThreadId)
            {
                Interlocked.Exchange(ref _pendingHotkeyReset, 0);
                HotkeyDetector.Reset();
                HotkeyBreaker.Reset();
                _hotkeyGateErrorLogged = false;
            }
            else
            {
                Interlocked.Exchange(ref _pendingHotkeyReset, 1);
            }
            WingedMotherLog.Diag("session", "reset complete across all 5 subsystems");
        }

        private static void SafeReset(string scope, Action resetAction)
        {
            try
            {
                resetAction();
            }
            catch (Exception ex)
            {
                WingedMotherLog.Error("[" + scope + "] ResetSession failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static bool IsGameWindowFocused()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == CurrentPid;
        }

        private static bool IsGameplayHotkeyAllowed()
        {
            if (UnityEngine.Time.timeScale <= 0.001f)
                return false;

            try
            {
                var core = Il2CppMoon.Forsaken.Core.Instance;
                if (core == null || core.IsDearImguiTakingInput)
                    return false;

                var input = Il2CppMoon.Forsaken.Core.Revised_Input;
                if (input == null || input.CinematicLock || input.DoingRemap)
                    return false;

                if (!input.GetCategoryActiveState((int)Il2CppMoon.Forsaken.InputActionCategory.Gameplay))
                    return false;

                // Checked after Core/Gameplay gates so PlayerUIService.Instance never lazily allocates on splash/Main Menu.
                var uiMenu = Il2CppMoon.Forsaken.PlayerUIService.Instance?.PlayerMenu;
                if (uiMenu != null && uiMenu.IsOpen)
                    return false;
            }
            catch (Exception ex)
            {
                if (!_hotkeyGateErrorLogged)
                {
                    _hotkeyGateErrorLogged = true;
                    WingedMotherLog.Warn("[hotkey] gameplay UI gate failed closed: " + ex.GetType().Name + ": " + ex.Message);
                }
                return false;
            }

            return true;
        }

        private static void PollChallengeHotkey()
        {
            if (Interlocked.Exchange(ref _pendingHotkeyReset, 0) != 0)
            {
                HotkeyDetector.Reset();
                HotkeyBreaker.Reset();
                _hotkeyGateErrorLogged = false;
            }

            if (HotkeyBreaker.IsTripped) return;

            try
            {
                var cfg = WingedMotherConfig.Current;
                bool windowFocused = IsGameWindowFocused();
                bool rawKeyDown = windowFocused && (GetAsyncKeyState(cfg.ChallengeHotkeyVk) & 0x8000) != 0;

                // Zero idle IL2CPP calls when the challenge key is not pressed; still gate every held/pressed frame.
                bool focused = rawKeyDown
                    ? IsGameplayHotkeyAllowed()
                    : windowFocused;
                bool keyDown = focused && rawKeyDown;
                bool ctrl = keyDown && (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                bool alt = keyDown && (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                bool shift = keyDown && (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

                HotkeyCommand command = HotkeyDetector.Evaluate(
                    focused,
                    keyDown,
                    ctrl,
                    alt,
                    shift,
                    UptimeClock.Elapsed.TotalSeconds);

                if (command == HotkeyCommand.None)
                    return;

                if (command == HotkeyCommand.Abort)
                {
                    WingedMotherLog.Info("[hotkey] Shift+" + cfg.ChallengeHotkey + " pressed -> RequestAbort");
                    WingedMotherSimulation.RequestAbort();
                    return;
                }

                if (command == HotkeyCommand.StartOrRetry)
                {
                    if (!cfg.AbortRequiresShift &&
                        WingedMotherSimulation.TryGetBossHudSnapshot(out _, out _, out bool isActive, out _) &&
                        isActive)
                    {
                        WingedMotherLog.Info("[hotkey] " + cfg.ChallengeHotkey + " pressed (AbortRequiresShift=false, active) -> RequestAbort");
                        WingedMotherSimulation.RequestAbort();
                    }
                    else
                    {
                        WingedMotherLog.Info("[hotkey] " + cfg.ChallengeHotkey + " pressed -> RequestStartOrRetry");
                        WingedMotherSimulation.RequestStartOrRetry();
                    }
                }
            }
            catch (Exception ex)
            {
                HotkeyBreaker.Record("poll", ex);
            }
        }

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (var attr in typeof(WingedMotherMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (string.Equals(attr.Key, key, StringComparison.Ordinal))
                    return attr.Value;
            }
            return null;
        }
    }
}
