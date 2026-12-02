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
        private static ConcurrentQueue<string> _results;
        private static HubInputPolicy Ownership = new();
        private static bool _hubOpen => Ownership.State is HubState.Opening or HubState.Open;
        private static bool _hubUiFailed => Ownership.State == HubState.Faulted;
        private static int _worldReset;
        private static IntPtr _lastSession;
        private static int _offlineState; // 0 = menu/unknown, 1 = offline safe, 2 = online read-only
        private static int _worldEntered; // 0 = not yet in world, 1 = entered world
        private static int _heroLevel;
        private static long _heroRaw;
        private static int _eofTick;
        private static int _eofFirstHit;
        private static int _inputBlockFirstHit;
        private static int _errors;

        // Cursor stack
        private static bool _cursorSaved;
        private static bool _prevCursorVisible;
        private static CursorLockMode _prevCursorLock;

        // Welcome toast runtime state
        private static bool _welcomeDismissedSession;
        private static double _welcomeFirstShownSec = -1.0;

        // Lazy re-scan flag
        private static bool _lazyRescanDone;

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _enabled = false;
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
                Ownership = new();
                ImguiCaptureBridge.Report = SetToast;
                Nrfw.Ui.UguiButtonInput.OnError = e => TripHubUiCircuitBreaker("button", e);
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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            try
            {
                int found = Registry.ScanAssemblies(RegisteredBridgeAssemblies(), Write, controlled: false);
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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            ReleaseHub(ReleaseReason.Unload);
            DestroyHubCanvasUi();
            Nrfw.Ui.UguiButtonInput.OnError = null;
            Nrfw.Ui.UguiCanvasHelper.ReleaseResources();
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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;

            try
            {
                if (Interlocked.Exchange(ref _worldReset, 0) != 0) ReleaseHub(ReleaseReason.WorldChanged);
                var fault = Interlocked.Exchange(ref _inputFault, null);
                if (fault != null) TripHubUiCircuitBreaker("input", fault);
                if (_hubUiFailed) { FlushLogs(); return; }
                bool focused = IsGameWindowFocused();
                if (_hubOpen && !focused) ReleaseHub(ReleaseReason.FocusLost);
                if (_hubOpen && CurrentSession() != _lastSession) ReleaseHub(ReleaseReason.WorldChanged);
                PollHotkeys(focused);
                if (_hubOpen) AssertCursorUnlocked();
                SyncHubCanvasUi();
                while (_results != null && _results.TryDequeue(out string result)) { Write("action-result " + result); SetToast(result); }
            }
            catch (Exception e)
            {
                TripHubUiCircuitBreaker("SyncHubCanvasUi", e);
            }

            FlushLogs();
        }

        public override void OnGUI()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || _hubUiFailed || !_hubOpen) return;
            try
            {
                Event ev = Event.current;
                if (ev == null || ev.type != EventType.Repaint) return;

                DockedModuleEntry active = ResolveCurrentlySelectedDockedModule();
                if (active == null || !active.HasDrawContent) return;

                if (!ImguiCaptureBridge.CaptureDraw(Registry, active, 860f)) throw new InvalidOperationException(active.LastError);
            }
            catch (Exception e)
            {
                TripHubUiCircuitBreaker("OnGUI", e);
            }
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

            PatchPostfix(harmony, typeof(QuantumLocalInputSource), "Poll", new[] { typeof(Frame) }, nameof(AfterPoll), typeof(Il2CppQuantum.Input));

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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result == null) return;
            Ownership.Release(ReleaseReason.WorldChanged);
            Interlocked.Exchange(ref _worldReset, 1);
            Interlocked.Exchange(ref _offlineState, 0);
            Interlocked.Exchange(ref _worldEntered, 0);
            Interlocked.Exchange(ref _heroLevel, 0);
            Interlocked.Exchange(ref _heroRaw, 0L);
            Interlocked.Exchange(ref _eofTick, 0);
            Write("new world simulation session; hub session state reset");
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            try
            {
                if (__0 == null || !__0.IsVerified) return;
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
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            if (!Ownership.OwnsInput) return true;
            try
            {
                if (__instance != null) __instance.Clear();
                if (Interlocked.Exchange(ref _inputBlockFirstHit, 1) == 0)
                    Write("hook FIRST HIT QuantumLocalInputSource.UpdateQuantumInput (blocked while Hub open)");
            }
            catch (Exception e)
            {
                Ownership.Release(ReleaseReason.Fault);
                Interlocked.Exchange(ref _inputFault, e);
                return true;
            }
            return false;
        }

        private static int _pollFirstHit;
        private static Exception _inputFault;
        private static void AfterPoll(ref Il2CppQuantum.Input __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!Ownership.OwnsInput) return;
            __result = default;
            if (Interlocked.Exchange(ref _pollFirstHit, 1) == 0)
            {
                try { Write("hook FIRST HIT QuantumLocalInputSource.Poll owner=Hub output=neutral"); }
                catch (Exception e) { Ownership.Release(ReleaseReason.Fault); Interlocked.Exchange(ref _inputFault, e); }
            }
        }

        private static bool BeforeProcessEscapeMenu() {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            return !Ownership.OwnsInput;
        }
        private static bool BeforeBlockMenuShortcut() {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            return !Ownership.OwnsInput;
        }

        // ---- Hotkeys & Cursor Stack -------------------------------------------------------------

        private static IntPtr CurrentSession()
        {
            var session = ViewFrame.Active?.GetQtnSession();
            return session?.GameStarted == true ? session.Pointer : IntPtr.Zero;
        }

        private static void PollHotkeys(bool focused)
        {
            bool ctrl = focused && IsKeyDown(VkControl);
            bool alt = focused && IsKeyDown(VkMenu);
            bool shift = focused && IsKeyDown(VkShift);
            long nowMs = Clock.ElapsedMilliseconds;

            if (_hubOpen && focused && PadCancelPressed()) { ReleaseHub(ReleaseReason.PadCancel); return; }
            bool toggleDown = IsKeyDown(_settings.HotkeyVk);
            if (ToggleDetector.Update(toggleDown, ctrl, alt, shift, focused, nowMs))
            {
                SetHubOpen(!_hubOpen, closedByEscape: false);
                return;
            }

            bool escDown = IsKeyDown(HubPolicy.VkEscape);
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
            if (!open) { ReleaseHub(closedByEscape ? ReleaseReason.Escape : ReleaseReason.Close); return; }
            if (!_enabled || !IsGameWindowFocused() || !Ownership.BeginOpen()) return;
            try
            {
                _lastSession = CurrentSession();
                PadCancelPressed();
                ImguiCaptureBridge.Install(Write);
                if (!_lazyRescanDone)
                {
                    _lazyRescanDone = true;
                    try
                    {
                        int added = Registry.ScanAssemblies(RegisteredBridgeAssemblies(), Write, controlled: false);
                        if (added > 0)
                            Write("first-open lazy bridge rescan found " + added + " additional module(s); total=" + Registry.Count);
                    }
                    catch (Exception e)
                    {
                        RecordError("lazy-rescan", e);
                    }
                }

                SyncHubCanvasUi();
                if (Ownership.State != HubState.Opening) return;
                SelectFirstHubButton();
                SaveAndUnlockCursor();
                Registry.AcquireAll();
                if (!Ownership.CanvasReady()) { ForceHubClosedAndRestoreInput(); return; }
                _results = new();
                AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key, _results);
                MarkWelcomeAcknowledged(persist: true);
                Write("ownership=Hub menu=blocked gameplay=neutral navigation=active modules=" + Registry.Count);
            }
            catch (Exception e) { TripHubUiCircuitBreaker("open", e); }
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
            catch (Exception e) { throw new InvalidOperationException("cursor acquire", e); }
        }

        private static void AssertCursorUnlocked()
        {
            try
            {
                if (!Cursor.visible) Cursor.visible = true;
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            }
            catch (Exception e) { throw new InvalidOperationException("cursor maintain", e); }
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
            catch (Exception e) { RecordError("cursor restore", e); }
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
            bool firstTrip = !_hubUiFailed || stage == "input";
            ReleaseHub(ReleaseReason.Fault);
            DestroyHubCanvasUi();
            if (firstTrip)
            {
                Write("CRITICAL stage=" + stage + " owner=game panels=released retry=next-session error=" + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void ReleaseHub(ReleaseReason reason)
        {
            Ownership.Release(reason);
            ForceHubClosedAndRestoreInput();
            Write("ownership=game reason=" + reason + " menu=pass gameplay=pass panels=released");
        }

        private static void ForceHubClosedAndRestoreInput()
        {
            AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key, null);
            _results = null;
            Registry.ReleaseAll();
            ImguiCaptureBridge.ClearPendingInteractions("");
            _lastCapturedSignature = "";
            _builtCategory = "";
            try { if (_hubModalRoot != null) _hubModalRoot.SetActive(false); }
            catch (Exception ex) { RecordError("hide-modal", ex); DestroyHubCanvasUi(); }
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
