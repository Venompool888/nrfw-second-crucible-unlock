using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(Farming.FarmingMod), "NRFW Farming", Farming.FarmingPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Farming
{
    // Restores the shipped-but-inactive Homestead Farming system on public build 22928553:
    //  1. Registers runtime Farm Hoe (GenericToolItemData) and Watering Can (WateringCanToolItemData)
    //     bound to native farming actions and native 3D pooled prefabs.
    //  2. Stocks Grinnich (L1..L6) with the Hoe, Watering Can, and all 11 shipped native SeedItemData
    //     assets, with optional one-time starter pack grant for a configured character.
    //  3. Provides a focus-gated hotkey (default F9) to spawn a tillable FarmableGround plot in front
    //     of the player outside combat/Crucible, with configurable grid size and growth multiplier.
    // Uninstall safety: all 11 native seeds & harvested crops use vanilla GUIDs (safe on uninstall);
    // custom Farm Hoe & Watering Can use private GUIDs -- drop them or back up your save before uninstall.
    public sealed partial class FarmingMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private static bool _enabled;
        private static bool _singleplayerOnly = true;
        private static bool _shopEnabled = true;
        private static bool _useEnglish;
        private static float _growthMultiplier = FarmingPolicy.DefaultGrowthMultiplier;
        private static int _gridWidth = FarmingPolicy.DefaultGridWidth;
        private static int _gridHeight = FarmingPolicy.DefaultGridHeight;
        private static float _spawnDistance = FarmingPolicy.DefaultSpawnDistance;
        private static int _hotkeyVk = FarmingPolicy.DefaultHotkeyVk;
        private static string _hotkeyName = FarmingPolicy.DefaultHotkeyName;

        private static MelonPreferences_Entry<float> _growthMultiplierEntry;
        private static MelonPreferences_Entry<string> _grantCharacterEntry;
        private static MelonPreferences_Entry<string> _grantedCharactersEntry;
        private static string _grantTarget = "";
        private static volatile string _grantedList = "";
        private static int _grantedDirty;
        private static int _pendingStarterPackGrant;
        private static volatile string _lastHubFeedback = "";

        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;

        private static long _heroRaw;
        private static int _errorBudget;

        private static readonly Stopwatch _uptimeClock = Stopwatch.StartNew();
        private static readonly HotkeyEdgeDetector _hotkeyDetector = new(FarmingPolicy.HotkeyCooldownSeconds);
        private static readonly uint _currentPid = (uint)Environment.ProcessId;

        private static HarmonyLib.Harmony _simHarmony;
        private static HarmonyLib.Harmony _textHarmony;
        private static readonly Stopwatch _menuHookClock = new();
        private static volatile bool _worldSimSeen;
        private static bool _textHooked, _textHookSkipLogged;

        // Session state shared between simulation thread and main thread.
        private static volatile FarmingSession _session;
        private static readonly HashSet<IntPtr> InitializedStorages = new();
        private static volatile int _offlineState; // 0 = undecided, 1 = offline, 2 = online
        private static bool _onlineSkipLogged;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _enabled = false;
            Releases.Finish();
            Flush();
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

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWFarming.log");
            var category = MelonPreferences.CreateCategory("NRFWFarming", "NRFW Farming");
            bool cfgEnabled = category.CreateEntry("enabled", true,
                description: "Master switch for NRFW Farming.").Value;
            _singleplayerOnly = category.CreateEntry("singleplayer_only", true,
                description: "Safety guard: skip plot spawning, shop shelf top-up, and starter grants in online sessions.").Value;
            _growthMultiplierEntry = category.CreateEntry("growth_rate_multiplier",
                FarmingPolicy.DefaultGrowthMultiplier,
                description: "Crop growth speed multiplier (0.1..100.0; default 12.0 turns vanilla 4h growth into 20m).");
            _growthMultiplier = FarmingPolicy.ClampGrowthMultiplier(_growthMultiplierEntry.Value);
            _gridWidth = FarmingPolicy.ClampGridDimension(category.CreateEntry("plot_grid_width",
                FarmingPolicy.DefaultGridWidth,
                description: "Number of farm tiles horizontally per spawned plot (1..6, default 3).").Value);
            _gridHeight = FarmingPolicy.ClampGridDimension(category.CreateEntry("plot_grid_height",
                FarmingPolicy.DefaultGridHeight,
                description: "Number of farm tiles vertically per spawned plot (1..6, default 3).").Value);
            _spawnDistance = FarmingPolicy.ClampSpawnDistance(category.CreateEntry("plot_spawn_distance",
                FarmingPolicy.DefaultSpawnDistance,
                description: "Meters in front of the hero where a new farm plot is placed (1.0..5.0, default 2.2).").Value);
            _hotkeyName = (category.CreateEntry("spawn_plot_hotkey", FarmingPolicy.DefaultHotkeyName,
                description: "Hotkey to spawn a FarmableGround plot in front of the hero (F1..F12 or hex VK, default F9).").Value ?? "").Trim();
            _hotkeyVk = FarmingPolicy.ParseHotkeyVk(_hotkeyName);
            _shopEnabled = category.CreateEntry("shop_enabled", true,
                description: "Stock Grinnich (L1..L6) with the Farm Hoe, Watering Can, and all 11 shipped native seeds.").Value;
            _grantCharacterEntry = category.CreateEntry("grant_character", "",
                description: "Optional character name (case-insensitive) to grant a one-time farming starter pack (Hoe + Watering Can + Potato/Pumpkin/Tomato seeds).");
            _grantedCharactersEntry = category.CreateEntry("granted_characters", "",
                description: "Characters already granted the starter farming pack (comma-separated). Remove a name to grant again.");
            string lang = category.CreateEntry("text_language", "zh",
                description: "Custom tool text language: zh or en.").Value;
            _useEnglish = string.Equals(lang?.Trim(), "en", StringComparison.OrdinalIgnoreCase);
            _grantTarget = (_grantCharacterEntry.Value ?? "").Trim();
            _grantedList = _grantedCharactersEntry.Value ?? "";

            Write("starting " + FarmingBuildGuard.ReadBuildMetadata() +
                  "; enabled=" + cfgEnabled +
                  "; singleplayer_only=" + _singleplayerOnly +
                  "; growth_x=" + _growthMultiplier.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; grid=" + _gridWidth + "x" + _gridHeight +
                  "; hotkey=" + (_hotkeyName.Length > 0 ? _hotkeyName : FarmingPolicy.DefaultHotkeyName) + "(0x" + _hotkeyVk.ToString("X2") + ")" +
                  "; shop=" + _shopEnabled);
            Write("UNINSTALL NOTICE: all 11 native seeds & crops use vanilla GUIDs (safe on uninstall). Custom Farm Hoe (0x" +
                  FarmingPolicy.FarmHoeItemGuid.ToString("X16") + ") and Watering Can (0x" +
                  FarmingPolicy.WateringCanItemGuid.ToString("X16") + ") use private GUIDs -- drop them or back up your save before uninstalling NRFWFarming.");

            if (!cfgEnabled)
            {
                Write("DISABLED by MelonPreferences enabled=false");
                Flush();
                return;
            }

            try
            {
                FarmingBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            _simHarmony = new HarmonyLib.Harmony("NRFW.Farming");
            _textHarmony = new HarmonyLib.Harmony("NRFW.Farming.Text");
            try
            {
                PatchPostfix(_simHarmony, typeof(SystemSetup), "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
                PatchPostfix(_simHarmony, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, nameof(AfterContentInit));
                PatchPostfix(_simHarmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) }, nameof(AfterEndOfFrame));
                PatchPrefix(_simHarmony, typeof(FarmableGroundData), "OnUpdateEntityInstance",
                    new[] { typeof(Frame), typeof(Il2CppPhoton.Deterministic.FP), typeof(EntityRef) },
                    nameof(BeforeFarmableGroundUpdate));
                Releases.Bind("Farming", PumpToolViews, () => _session == _toolViewSession ? _session?.Storage ?? IntPtr.Zero : IntPtr.Zero, () => _toolViewContext,
                    visit => { foreach (var v in ToolViews.Values) if (v.Tool.ViewReady) visit(v.Wrapper, v.Rows.Insert); });
                _enabled = true;
                Write("simulation hooks installed (4/4); deferred text hooks will install at main menu");
            }
            catch (Exception e)
            {
                _simHarmony.UnpatchSelf();
                _enabled = false;
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            Nrfw.FrameWriteGate.RetireStock(Write);
            if (Nrfw.ProcessLifetime.IsQuitting)
            {
                Releases.Finish();
                return;
            }
            RetireToolViews();
            Releases.Finish();
            RetirePlotViews();
            Flush();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            CaptureHero();
            TryInstallMenuHooks();
            PumpToolViews();
            PollSpawnHotkey();
            PumpPlotViews();
            SaveGrantedCharacters();
            Flush();
        }

        private static bool IsGameWindowFocused()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == _currentPid;
        }

        private static void PollSpawnHotkey()
        {
            if (ExcavationHubBridge.HubControlled) return;
            try
            {
                bool focused = IsGameWindowFocused();
                bool noModifiers =
                    (GetAsyncKeyState(VK_CONTROL) & 0x8000) == 0 &&
                    (GetAsyncKeyState(VK_MENU) & 0x8000) == 0 &&
                    (GetAsyncKeyState(VK_SHIFT) & 0x8000) == 0;
                bool down = focused && noModifiers && (GetAsyncKeyState(_hotkeyVk) & 0x8000) != 0;
                if (_hotkeyDetector.Update(focused, down, _uptimeClock.Elapsed.TotalSeconds))
                {
                    if (_session == null || Interlocked.Read(ref _heroRaw) == 0)
                    {
                        Write("hotkey pressed but no active world/hero yet");
                        return;
                    }
                    Interlocked.Increment(ref _pendingPlotSpawns);
                    Write("hotkey triggered: queued FarmableGround spawn (" + _gridWidth + "x" + _gridHeight + ")");
                }
            }
            catch (Exception e) { Error("hotkey", e); }
        }

        // Deferred text hooks installed once at the main menu (never during active world simulation),
        // matching the proven Necromancy T-025 safety rule.
        private static void TryInstallMenuHooks()
        {
            if (_textHooked || _textHarmony == null) return;
            if (_worldSimSeen)
            {
                if (!_textHookSkipLogged)
                {
                    _textHookSkipLogged = true;
                    Write("deferred text hooks SKIPPED: world started before main-menu window; tooltips still use cloned ItemNameMsg");
                }
                return;
            }
            if (!_menuHookClock.IsRunning) { _menuHookClock.Start(); return; }
            if (_menuHookClock.Elapsed.TotalSeconds < FarmingPolicy.MenuHookDelaySeconds) return;
            _textHooked = true;
            try
            {
                PatchPostfix(_textHarmony, typeof(HeroItemDataAsset), "GetName", Type.EmptyTypes, nameof(AfterItemGetName), typeof(string));
                PatchPostfix(_textHarmony, typeof(HeroItemDataAsset), "GetDescription", Type.EmptyTypes, nameof(AfterItemGetDescription), typeof(string));
                Write("deferred text hooks installed (2/2) at main menu");
            }
            catch (Exception e)
            {
                Write("deferred text hooks FAILED (tooltips fall back to ItemNameMsg): " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result == null) return;
            _worldSimSeen = true;
            _offlineState = 0;
            _onlineSkipLogged = false;
            Nrfw.FrameWriteGate.RetireStock(Write);
            _session = null;
            InitializedStorages.Clear();
            Interlocked.Exchange(ref _pendingPlotSpawns, 0);
            Interlocked.Exchange(ref _pendingStarterPackGrant, 0);
            _hotkeyDetector.Reset();
            Write("new world simulation detected; session state reset");
        }

        private static void AfterContentInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null) return;
            try
            {
                var storage = __0.InstanceDataStorage ?? throw new InvalidOperationException("InstanceDataStorage missing");
                var manager = __0.Context.ResourceManager ?? throw new InvalidOperationException("ResourceManager missing");
                if (!InitializedStorages.Add(storage.Pointer)) return;

                var session = new FarmingSession { Storage = storage.Pointer, Manager = manager.Pointer };
                RegisterCustomTools(__0, storage, session);
                _session = session;

                // Defer all stock writes until confirmation for this storage.
            }
            catch (Exception e) { Error("content-init", e); }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!_enabled || __0 == null || !__0.IsVerified) return;
                var session = SessionFor(__0);
                if (session == null) return;
                if (!Nrfw.FrameWriteGate.Allows(__0)) return;
                if (_shopEnabled && !session.StockWritten) { StockGrinnichTables(__0, session, true); session.StockWritten = true; }
                bool? offline = DecideOffline(__0);
                if (_singleplayerOnly && offline != true)
                {
                    if (!_onlineSkipLogged)
                    {
                        _onlineSkipLogged = true;
                        Write("singleplayer_only guard: online session detected; skipping dynamic plot spawns, shelf top-up and starter grants");
                    }
                    Interlocked.Exchange(ref _pendingPlotSpawns, 0);
                    return;
                }

                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
                if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(__0, hero).IsValid)
                {
                    session.HeroFrames = 0;
                    return;
                }
                if (session.HeroFrames < FarmingPolicy.GrantSettleFrames)
                {
                    ++session.HeroFrames;
                    return;
                }

                if (_shopEnabled && !session.ShelvesToppedUp && session.ToolsViewReady)
                    TopUpGrinnichShelves(__0, session);

                if (!session.StarterGrantAttempted && session.ToolsViewReady && !string.IsNullOrWhiteSpace(_grantTarget))
                    TryGrantStarterPack(__0, hero, session);

                if (session.ToolsViewReady && Interlocked.Exchange(ref _pendingStarterPackGrant, 0) > 0)
                    GrantStarterPackImmediate(__0, hero, session);

                EnsureInitialWaterFill(__0, hero, session);
                ProcessPendingPlotSpawns(__0, hero, session, offline);
                SnapshotPlotStates(__0, session);
            }
            catch (Exception e) { Error("end-of-frame", e); }
        }

        private static bool? QueryOffline(Frame f)
        {
            try
            {
                var game = f?.Game;
                if (game != null) return game.IsOffline;
            }
            catch (Exception e) { Error("offline-read", e); }
            return null;
        }

        private static bool? DecideOffline(Frame f)
        {
            int state = _offlineState;
            bool? offline = QueryOffline(f);
            if (offline.HasValue && state != (offline.Value ? 1 : 2))
            {
                _offlineState = offline.Value ? 1 : 2;
                Write("session mode offline=" + offline.Value + " frame=" + f.Number);
            }
            return offline;
        }

        private static FarmingSession SessionFor(Frame f)
        {
            var s = _session;
            return s != null && f?.InstanceDataStorage?.Pointer == s.Storage ? s : null;
        }

        private static void CaptureHero()
        {
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid) raw = hero.Raw;
                }
                long prev = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)prev) != raw && raw != 0) Write("hero bound=" + raw);
            }
            catch (Exception e) { Error("capture-hero", e); }
        }

        private static string HeroName(Frame f, EntityRef hero)
        {
            try
            {
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference character))
                    return SavesAPIReferenceExtensions.GetName(character, f) ?? "";
            }
            catch (Exception e) { Error("hero-name", e); }
            return "";
        }

        private static void SaveGrantedCharacters()
        {
            if (Interlocked.Exchange(ref _grantedDirty, 0) == 0 || _grantedCharactersEntry == null) return;
            try
            {
                _grantedCharactersEntry.Value = _grantedList;
                MelonPreferences.Save();
                Write("granted_characters saved");
            }
            catch (Exception e) { Error("save-grants", e); }
        }

        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static AssetGuid MakeGuid(long value) => new() { Value = value };

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns = null)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void))) throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(FarmingMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns = null)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void))) throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(FarmingMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        internal static void Write(string line) =>
            PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [NRFWFarming] " + line);

        private static void Error(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _errorBudget) <= 20)
                Write("ERROR(" + stage + ") " + e.GetType().Name + ": " + e.Message);
        }

        internal static bool IsEnabled => _enabled;
        internal static float GrowthMultiplier => _growthMultiplier;
        internal static int GridWidth => _gridWidth;
        internal static int GridHeight => _gridHeight;
        internal static bool ShopEnabled => _shopEnabled;
        internal static int OfflineState => _offlineState;
        internal static bool HasActiveHero => _session != null && Interlocked.Read(ref _heroRaw) != 0;
        internal static int SpawnedPlotCount => _session?.Plots.Count ?? 0;
        internal static string LastHubFeedback => _lastHubFeedback;

        internal static void SetGrowthMultiplier(float value)
        {
            float clamped = FarmingPolicy.ClampGrowthMultiplier(value);
            if (Math.Abs(clamped - _growthMultiplier) < 0.01f) return;
            _growthMultiplier = clamped;
            if (_growthMultiplierEntry != null)
            {
                _growthMultiplierEntry.Value = clamped;
                try { MelonPreferences.Save(); } catch { }
            }
            _lastHubFeedback = "作物生长倍率已调整为 x" + clamped.ToString("0.#", CultureInfo.InvariantCulture);
            Write("growth_rate_multiplier updated to " + clamped.ToString("0.##", CultureInfo.InvariantCulture));
        }

        internal static bool RequestSpawnPlotFromHub()
        {
            if (!_enabled || _session == null || Interlocked.Read(ref _heroRaw) == 0)
            {
                _lastHubFeedback = "请先进入单机存档并控制角色，再生成农田地块。";
                return false;
            }
            if (_singleplayerOnly && _offlineState == 2)
            {
                _lastHubFeedback = "联机模式下已禁用动态农田生成。";
                return false;
            }
            Interlocked.Increment(ref _pendingPlotSpawns);
            _lastHubFeedback = "已排队在角色前方生成 " + _gridWidth + "x" + _gridHeight + " 农田（非战斗/非试炼内立即落地）。";
            Write("hub requested FarmableGround spawn (" + _gridWidth + "x" + _gridHeight + ")");
            return true;
        }

        internal static bool RequestStarterPackFromHub()
        {
            if (!_enabled || _session == null || Interlocked.Read(ref _heroRaw) == 0)
            {
                _lastHubFeedback = "请先进入单机存档并控制角色，再领取农具体验包。";
                return false;
            }
            if (_singleplayerOnly && _offlineState == 2)
            {
                _lastHubFeedback = "联机模式下已禁用体验包发放。";
                return false;
            }
            Interlocked.Exchange(ref _pendingStarterPackGrant, 1);
            _lastHubFeedback = "已请求发放农用锄头 + 农用水壶 + 土豆/南瓜/西红柿种子各 5 份...";
            Write("hub requested immediate farming starter pack grant");
            return true;
        }

        private static void Flush()
        {
            if (PendingLogs.IsEmpty) return;
            var lines = new List<string>();
            while (PendingLogs.TryDequeue(out string line)) lines.Add(line);
            if (lines.Count == 0) return;
            foreach (string line in lines) MelonLogger.Msg(line);
            try
            {
                if (!string.IsNullOrEmpty(_logPath))
                    File.AppendAllLines(_logPath, lines);
            }
            catch { }
        }
    }
}
