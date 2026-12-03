using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(ExcavationHub.ExcavationHubMod), "NRFW Excavation Hub", ExcavationHub.HubPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace ExcavationHub
{
    public sealed partial class ExcavationHubMod : MelonMod
    {
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12;
        private const int VkShift = 0x10;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private static readonly ConcurrentQueue<string> PendingLogs = new ConcurrentQueue<string>();
        private static readonly HubBridgeRegistry Registry = new HubBridgeRegistry();
        private static readonly StrictHotkeyEdgeDetector ToggleDetector = new StrictHotkeyEdgeDetector(HubPolicy.HotkeyCooldownMs);
        private static readonly StrictHotkeyEdgeDetector EscapeDetector = new StrictHotkeyEdgeDetector(180L);
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private static HarmonyLib.Harmony _harmony;
        private static bool _enabled;
        private static string _logPath = "";
        private static HubSettings _settings = HubPolicy.NormalizeSettings(true, HubPolicy.DefaultHotkeyName, false);
        private static MelonPreferences_Entry<bool> _prefEnabled;
        private static MelonPreferences_Entry<string> _prefHotkey;
        private static MelonPreferences_Entry<bool> _prefWelcomeShown;

        // Shared simulation / main-thread state
        private static volatile bool _hubOpen;
        private static volatile bool _hubUiFailed;
        private static long _suppressEscapeUntilTick;
        private static int _offlineState; // 0 = menu/unknown, 1 = offline safe, 2 = online read-only
        private static int _worldEntered; // 0 = not yet in world, 1 = entered world
        private static int _heroLevel;
        private static long _heroRaw;
        private static int _eofTick;
        private static int _eofFirstHit;
        private static int _inputBlockFirstHit;
        private static int _errors;
        private static bool _loggedFirstCapture;

        // Cursor stack
        private static bool _cursorSaved;
        private static bool _prevCursorVisible;
        private static CursorLockMode _prevCursorLock;

        // Welcome toast runtime state
        private static bool _welcomeDismissedSession;
        private static double _welcomeFirstShownSec = -1.0;

        // Lazy re-scan flag
        private static bool _lazyRescanDone;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            string userData = MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
            _logPath = Path.Combine(userData, "NRFWExcavationHub.log");

            var cat = MelonPreferences.CreateCategory(HubPolicy.CategoryId, "NRFW Excavation Hub");
            _prefEnabled = cat.CreateEntry("enabled", true,
                description: "Master switch for NRFW Excavation Hub (F2 unified console & Archaeology Codex).");
            _prefHotkey = cat.CreateEntry("hotkey", HubPolicy.DefaultHotkeyName,
                description: "Master Hub toggle hotkey (default F2, strict !Ctrl && !Alt && !Shift).");
            _prefWelcomeShown = cat.CreateEntry("welcome_shown", false,
                description: "Whether the first-launch F2 welcome toast has been acknowledged.");

            _settings = HubPolicy.NormalizeSettings(_prefEnabled.Value, _prefHotkey.Value, _prefWelcomeShown.Value);
            _welcomeDismissedSession = _settings.WelcomeShown;

            string gitInfo = ReadBuildMetadata();
            Write("initializing " + HubPolicy.Version + " (" + gitInfo + ") hotkey=" + _settings.HotkeyName);

            if (!_settings.Enabled)
            {
                _enabled = false;
                Write("DISABLED by user preference (enabled=false)");
                FlushLogs();
                return;
            }

            try
            {
                PublicBuildGate.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _enabled = false;
                Write("DISABLED by build guard: " + e.Message);
                FlushLogs();
                return;
            }

            _harmony = new HarmonyLib.Harmony("NRFW.ExcavationHub");
            try
            {
                InstallHooks(_harmony);
                ImguiCaptureBridge.Install(Write);
                _enabled = true;
                Write("installed " + HubPolicy.Version + "; hooks=" + HubPolicy.Hooks.Length + "/" + HubPolicy.Hooks.Length +
                      "; codex=" + ArchaeologyCodexCatalog.All.Length + " fragments; hotkey=" + _settings.HotkeyName);
            }
            catch (Exception e)
            {
                try { _harmony.UnpatchSelf(); } catch { }
                _harmony = null;
                _enabled = false;
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
            }

            FlushLogs();
        }

        public override void OnLateInitializeMelon()
        {
            if (!_enabled) return;
            try
            {
                int found = Registry.ScanAssemblies(RegisteredBridgeAssemblies(), Write);
                Write("late-init bridge scan complete: docked=" + Registry.Count + " (new=" + found + ")");
            }
            catch (Exception e)
            {
                RecordError("late-init-scan", e);
            }
            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            _hubUiFailed = false;
            _loggedFirstCapture = false;
            ForceHubClosedAndRestoreInput();
            DestroyHubCanvasUi();
            ImguiCaptureBridge.Uninstall();
            try { Registry.ReleaseAll(); } catch { }

            if (_harmony != null)
            {
                try { _harmony.UnpatchSelf(); } catch { }
                _harmony = null;
            }

            _enabled = false;
            Write("deinitialized");
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (!_enabled) return;

            if (_hubUiFailed)
            {
                if (_hubOpen) ForceHubClosedAndRestoreInput();
                FlushLogs();
                return;
            }

            PollHotkeys();

            if (_hubOpen)
            {
                AssertCursorUnlocked();
            }

            try
            {
                if (_hubOpen)
                {
                    DockedModuleEntry active = ResolveCurrentlySelectedDockedModule();
                    if (active != null && active.HasDrawContent)
                    {
                        bool ok = ImguiCaptureBridge.CaptureDraw(Registry, active, 860f);
                        if (!_loggedFirstCapture && ok && ImguiCaptureBridge.LatestTree?.Root != null &&
                            ImguiCaptureBridge.LatestTree.Root.Children.Count > 0)
                        {
                            _loggedFirstCapture = true;
                            Write("first OnUpdate module capture ready: tab=" + active.TabId +
                                  " topNodes=" + ImguiCaptureBridge.LatestTree.Root.Children.Count);
                        }
                    }
                }
                SyncHubCanvasUi();
            }
            catch (Exception e)
            {
                TripHubUiCircuitBreaker("SyncHubCanvasUi", e);
            }

            FlushLogs();
        }

        public override void OnGUI()
        {
            // Unity 6000 + MelonLoader 0.7.3 does not fire OnGUI(); docked capture runs in OnUpdate().
        }

        // ---- Hook Installation ------------------------------------------------------------------

        private static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            PatchPostfix(
                harmony,
                typeof(SystemSetup),
                "CreateSystems",
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                nameof(AfterCreateSystems),
                typeof(Il2CppReferenceArray<SystemBase>));

            PatchPostfix(
                harmony,
                typeof(EndOfFrameSystem),
                "Update",
                new[] { typeof(Frame) },
                nameof(AfterEndOfFrame));

            PatchPrefix(
                harmony,
                typeof(QuantumLocalInputSource),
                "UpdateQuantumInput",
                new[] { typeof(Frame) },
                nameof(BeforeUpdateQuantumInput));

            PatchPrefix(
                harmony,
                typeof(PlayerControllerView),
                "ProcessIfEscapeMenuToggleIsRequested",
                Type.EmptyTypes,
                nameof(BeforeProcessEscapeMenu));

            PatchPrefix(
                harmony,
                typeof(PlayerControllerView),
                "ProcessIfMenuToggleIsRequested",
                Type.EmptyTypes,
                nameof(BeforeBlockMenuShortcut));

            PatchPrefix(
                harmony,
                typeof(PlayerControllerView),
                "ProcessIfPlayerWantsToOpenChat",
                Type.EmptyTypes,
                nameof(BeforeBlockMenuShortcut));

            PatchPrefix(
                harmony,
                typeof(PlayerControllerView),
                "ProcessIfPlayerWantsToOpenMap",
                new[] { typeof(Frame), typeof(bool) },
                nameof(BeforeBlockMenuShortcut));

            PatchPrefix(
                harmony,
                typeof(PlayerControllerView),
                "ProcessIfPlayerWantsToOpenInventoryScreen",
                Type.EmptyTypes,
                nameof(BeforeBlockMenuShortcut));

            PatchPrefix(
                harmony,
                typeof(PlayerControllerView),
                "ProcessIfPlayerWantsToOpenActivityScreen",
                Type.EmptyTypes,
                nameof(BeforeBlockMenuShortcut));

            PatchPrefix(
                harmony,
                typeof(PlayerControllerView),
                "ProcessIfPlayerWantsToOpenActivitiesHud",
                Type.EmptyTypes,
                nameof(BeforeBlockMenuShortcut));
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string callback, Type returns = null)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo target = type.GetMethod(name, flags, null, args, null);
            if (target == null || target.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);

            MethodInfo hook = typeof(ExcavationHubMod).GetMethod(callback, BindingFlags.NonPublic | BindingFlags.Static);
            if (hook == null)
                throw new MissingMethodException(typeof(ExcavationHubMod).FullName, callback);

            harmony.Patch(target, postfix: new HarmonyMethod(hook));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string callback, Type returns = null)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo target = type.GetMethod(name, flags, null, args, null);
            if (target == null || target.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);

            MethodInfo hook = typeof(ExcavationHubMod).GetMethod(callback, BindingFlags.NonPublic | BindingFlags.Static);
            if (hook == null)
                throw new MissingMethodException(typeof(ExcavationHubMod).FullName, callback);

            harmony.Patch(target, prefix: new HarmonyMethod(hook) { priority = HarmonyLib.Priority.First });
        }

        // ---- Harmony Callbacks ------------------------------------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (!_enabled || __result == null) return;
            Interlocked.Exchange(ref _offlineState, 0);
            Interlocked.Exchange(ref _worldEntered, 0);
            Interlocked.Exchange(ref _heroLevel, 0);
            Interlocked.Exchange(ref _heroRaw, 0L);
            Interlocked.Exchange(ref _eofTick, 0);
            Write("new world simulation session; hub session state reset");
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            try
            {
                if (Interlocked.Exchange(ref _eofFirstHit, 1) == 0)
                    Write("hook FIRST HIT EndOfFrameSystem.Update");

                int tick = Interlocked.Increment(ref _eofTick);
                if (tick > 1 && (tick % 30) != 0) return;

                if (Volatile.Read(ref _offlineState) == 0)
                {
                    bool? offline = null;
                    try
                    {
                        MoonQuantumGame game = __0.Game;
                        if (game != null) offline = game.IsOffline;
                    }
                    catch { }

                    if (offline == null)
                    {
                        try { offline = __0.IsAuthoritativeVerified; }
                        catch { }
                    }

                    if (offline.HasValue)
                    {
                        int state = offline.Value ? 1 : 2;
                        if (Interlocked.CompareExchange(ref _offlineState, state, 0) == 0)
                            Write("session detected: offline=" + offline.Value + " players=" + SafePlayerCount(__0));
                    }
                }

                EntityRef hero = ResolveHero(__0);
                if (hero.IsValid)
                {
                    if (Interlocked.CompareExchange(ref _worldEntered, 1, 0) == 0)
                        Write("world entry detected; local hero bound");

                    try
                    {
                        int level = LevelSystem.GetLevel(__0, hero);
                        if (level > 0) Interlocked.Exchange(ref _heroLevel, level);
                    }
                    catch { }
                }
            }
            catch (Exception e)
            {
                RecordError("AfterEndOfFrame", e);
            }
        }

        private static bool BeforeUpdateQuantumInput(QuantumLocalInputSource __instance, Frame __0)
        {
            if (!_enabled || _hubUiFailed || !_hubOpen) return true;
            try
            {
                if (__instance != null) __instance.Clear();
                if (Interlocked.Exchange(ref _inputBlockFirstHit, 1) == 0)
                    Write("hook FIRST HIT QuantumLocalInputSource.UpdateQuantumInput (blocked while Hub open)");
            }
            catch (Exception e)
            {
                RecordError("BeforeUpdateQuantumInput", e);
            }
            return false;
        }

        private static bool BeforeProcessEscapeMenu()
        {
            if (!_enabled || _hubUiFailed) return true;
            if (_hubOpen) return false;
            return Environment.TickCount64 >= Interlocked.Read(ref _suppressEscapeUntilTick);
        }

        private static bool BeforeBlockMenuShortcut()
        {
            if (!_enabled || _hubUiFailed) return true;
            return !_hubOpen;
        }

        // ---- Hotkeys & Cursor Stack -------------------------------------------------------------

        private static bool IsGameWindowFocused()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return false;
                GetWindowThreadProcessId(hwnd, out uint pid);
                return pid == (uint)Environment.ProcessId;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

        private static void PollHotkeys()
        {
            bool focused = IsGameWindowFocused();
            bool ctrl = focused && IsKeyDown(VkControl);
            bool alt = focused && IsKeyDown(VkMenu);
            bool shift = focused && IsKeyDown(VkShift);
            long nowMs = Clock.ElapsedMilliseconds;

            bool toggleDown = focused && IsKeyDown(_settings.HotkeyVk);
            if (ToggleDetector.Update(toggleDown, ctrl, alt, shift, focused, nowMs))
            {
                SetHubOpen(!_hubOpen, closedByEscape: false);
                return;
            }

            bool escDown = focused && IsKeyDown(HubPolicy.VkEscape);
            if (_hubOpen && EscapeDetector.Update(escDown, ctrl, alt, shift, focused, nowMs))
            {
                SetHubOpen(false, closedByEscape: true);
            }
            else if (!_hubOpen)
            {
                // Keep Escape detector state synced while closed so holding Esc elsewhere won't misfire.
                EscapeDetector.Update(escDown, ctrl, alt, shift, focused, nowMs);
            }
        }

        internal static void SetHubOpen(bool open, bool closedByEscape = false)
        {
            if (open && _hubUiFailed)
            {
                ForceHubClosedAndRestoreInput();
                return;
            }
            if (_hubOpen == open) return;
            _hubOpen = open;

            if (open)
            {
                if (!_lazyRescanDone)
                {
                    _lazyRescanDone = true;
                    try
                    {
                        int added = Registry.ScanAssemblies(RegisteredBridgeAssemblies(), Write);
                        if (added > 0)
                            Write("first-open lazy bridge rescan found " + added + " additional module(s); total=" + Registry.Count);
                    }
                    catch (Exception e)
                    {
                        RecordError("lazy-rescan", e);
                    }
                }

                MarkWelcomeAcknowledged(persist: true);
                SaveAndUnlockCursor();
            }
            else
            {
                if (closedByEscape)
                {
                    Interlocked.Exchange(ref _suppressEscapeUntilTick, Environment.TickCount64 + HubPolicy.EscapeGraceMs);
                }
                RestoreEventSystemMouse();
                RestoreCursorIfSaved();
            }
        }

        private static Assembly[] RegisteredBridgeAssemblies() =>
            MelonBase.RegisteredMelons.Select(melon => melon.MelonAssembly.Assembly).Distinct().ToArray();

        private static void SaveAndUnlockCursor()
        {
            try
            {
                if (!_cursorSaved)
                {
                    _prevCursorVisible = Cursor.visible;
                    _prevCursorLock = Cursor.lockState;
                    _cursorSaved = true;
                }
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
            catch { }
        }

        private static void AssertCursorUnlocked()
        {
            try
            {
                if (!Cursor.visible) Cursor.visible = true;
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            }
            catch { }
        }

        private static void RestoreCursorIfSaved()
        {
            if (!_cursorSaved) return;
            _cursorSaved = false;
            try
            {
                Cursor.visible = _prevCursorVisible;
                Cursor.lockState = _prevCursorLock;
            }
            catch { }
        }

        internal static void MarkWelcomeAcknowledged(bool persist)
        {
            _welcomeDismissedSession = true;
            if (persist && _prefWelcomeShown != null && !_prefWelcomeShown.Value)
            {
                try
                {
                    _prefWelcomeShown.Value = true;
                    MelonPreferences.Save();
                }
                catch { }
            }
        }

        // ---- Simulation & Logging Helpers -------------------------------------------------------

        private static int SafePlayerCount(Frame f)
        {
            try { return f.PlayerCount; } catch { return -1; }
        }

        private static EntityRef ResolveHero(Frame f)
        {
            ulong raw = unchecked((ulong)Interlocked.Read(ref _heroRaw));
            if (raw != 0)
            {
                var captured = new EntityRef { Raw = raw };
                if (captured.IsValid) return captured;
            }

            try
            {
                if (f.PlayerCount > 0)
                {
                    EntityRef hero = f.GetPlayerHero(0);
                    if (hero.IsValid)
                    {
                        Interlocked.Exchange(ref _heroRaw, unchecked((long)hero.Raw));
                        return hero;
                    }
                }
            }
            catch { }

            return default;
        }

        private static string ReadBuildMetadata()
        {
            string branch = "unknown", commit = "unknown";
            try
            {
                foreach (var attr in typeof(ExcavationHubMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                {
                    if (attr.Key == "GitBranch" && !string.IsNullOrEmpty(attr.Value)) branch = attr.Value;
                    else if (attr.Key == "GitCommit" && !string.IsNullOrEmpty(attr.Value)) commit = attr.Value;
                }
            }
            catch { }
            return branch + "@" + commit;
        }

        private static void TripHubUiCircuitBreaker(string stage, Exception e)
        {
            bool firstTrip = !_hubUiFailed;
            _hubUiFailed = true;
            ForceHubClosedAndRestoreInput();
            DestroyHubCanvasUi();
            if (firstTrip)
            {
                Write("CRITICAL [" + stage + "] uGUI circuit-breaker tripped; Hub UI disabled and input restored:\n" + e);
            }
        }

        private static void ForceHubClosedAndRestoreInput()
        {
            _hubOpen = false;
            _welcomeDismissedSession = true;
            RestoreEventSystemMouse();
            RestoreCursorIfSaved();
        }

        private static void RecordError(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _errors);
            if (count <= 8)
                Write("ERROR [" + stage + "]: " + e.GetType().Name + ": " + e.Message);
        }

        internal static void Write(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [NRFWExcavationHub] " + message;
            PendingLogs.Enqueue(line);
            try { MelonLogger.Msg(message); } catch { }
        }

        private static void FlushLogs()
        {
            if (string.IsNullOrEmpty(_logPath) || PendingLogs.IsEmpty) return;
            try
            {
                using var sw = new StreamWriter(_logPath, append: true);
                while (PendingLogs.TryDequeue(out string line))
                {
                    sw.WriteLine(line);
                }
            }
            catch { }
        }
    }
}
