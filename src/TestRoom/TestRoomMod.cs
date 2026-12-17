using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

[assembly: MelonInfo(typeof(TestRoom.TestRoomMod), TestRoom.TestRoomCatalog.PluginName, TestRoom.TestRoomCatalog.PluginVersion, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace TestRoom
{
    public sealed class TestRoomMod : MelonMod
    {
        private const int VkBack = 0x08;
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static HarmonyLib.Harmony _harmonyGameplay;
        private static HarmonyLib.Harmony _harmonySaveGuard;
        private static TestRoomConfig _config = new();
        private static string _baseDir = "";
        private static string _logPath = "";
        private static string _configPath = "";
        private static volatile bool _enabled;
        private static bool _survivalModeDetected;
        private static bool _emergencyHotkeyHeld;

        internal static bool IsEnabled => _enabled;
        internal static bool IsSurvivalModeActive => _survivalModeDetected;
        internal static TestRoomConfig Config => _config;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(msg => LoggerInstance.Warning(msg)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _baseDir = Path.GetDirectoryName(typeof(TestRoomMod).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            string userData = MelonEnvironment.UserDataDirectory;
            Directory.CreateDirectory(userData);
            _logPath = Path.Combine(userData, "NRFWTestRoom.log");
            _configPath = Path.Combine(userData, "NRFWTestRoom.json");

            LoadOrCreateConfig();
            TestRoomSimulation.SyncConfig(_config, pluginEnabled: false);

            var metadata = typeof(TestRoomMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();
            string ReadMeta(string k) => metadata.FirstOrDefault(a => a.Key == k)?.Value ?? "unknown";
            string banner = $"[nrfw-build] plugin={Info.Name} version={Info.Version} line={ReadMeta("NrfwLine")} " +
                            $"branch={ReadMeta("GitBranch")} commit={ReadMeta("GitCommit")}";
            LoggerInstance.Msg(banner);
            Log(banner);
            Log("[config] enabled=" + _config.Enabled + " host=" + _config.HostChunkId + " preset=" + _config.DefaultPresetId +
                " maxSpawns=" + _config.MaxActiveSpawns + " slowMo=" + _config.EnableExperimentalSlowMo +
                " emergencyExit=" + _config.EmergencyExitEnabled + " allowSurvival=" + _config.AllowSurvivalSession +
                " sanitized=" + _config.SanitizedFieldCount);
            FlushLogs();
        }

        public override void OnLateInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(null)) return;

            _survivalModeDetected = DetectSurvivalModePrefHint();
            if (_survivalModeDetected)
                Warn("[compat] detected 'NRFW Survival Mode' enabled preference; entry will be checked against RuntimeConfig.SurvivalEnabled (AllowSurvivalSession=" + _config.AllowSurvivalSession + ").");

            if (!_config.Enabled)
            {
                TestRoomSimulation.SyncConfig(_config, pluginEnabled: false);
                Log("Plugin disabled (config Enabled=false or invalid JSON); skipping Harmony hooks.");
                FlushLogs();
                return;
            }

            try
            {
                TestRoomBuildGuard.Verify(_baseDir, _config.BuildGuardStrict, Log, Warn);
                InstallHooks();
                _enabled = true;
                TestRoomSimulation.SyncConfig(_config, pluginEnabled: true);
                Log("READY: FastTravel menu entry '" + TestRoomCatalog.MenuEntryDisplayName + "' active.");
            }
            catch (Exception e)
            {
                _harmonyGameplay?.UnpatchSelf();
                _harmonyGameplay = null;
                _harmonySaveGuard?.UnpatchSelf();
                _harmonySaveGuard = null;
                _enabled = false;
                TestRoomSimulation.SyncConfig(_config, pluginEnabled: false);
                Error("DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
            }
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (_enabled)
            {
                TestRoomSimulation.CaptureHeroMainThread();
                PollEmergencyExitHotkey();
                TestRoomViews.PumpMainThread();
            }
            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            try
            {
                _enabled = false;
                TestRoomSimulation.SyncConfig(_config, pluginEnabled: false);
                TestRoomMenuHook.RemoveVirtualEntriesOnDisable();

                // R4-P0-01, R5-P0-01 & R6-P0-02: Single authoritative shutdown gate — unpatch gameplay first, wait for drain,
                // keep shutdown terminal, and ONLY then authorize unpatching save-guard if drained AND empty (never in finally!).
                TestRoomSimulation.BeginShutdown();
                _harmonyGameplay?.UnpatchSelf();
                _harmonyGameplay = null;

                bool drained = TestRoomSimulation.WaitForIdleSimTick(250);
                TestRoomMenuHook.ResetSession();
                if (drained)
                    TestRoomSimulation.ShutdownSession("DeinitializeMelon");

                if (ShutdownSaveGuardPolicy.TryAuthorizeSaveGuardUnpatch(
                        () => drained,
                        () => TestRoomSimulation.IsSaveGuardSafeToUnpatch))
                {
                    _harmonySaveGuard?.UnpatchSelf();
                    _harmonySaveGuard = null;
                }
                else
                {
                    Warn("[shutdown] retaining GameSaveData save-guard patch because sim drain timed out (drained=" + drained + ") or unretired entities remain.");
                }
                TestRoomViews.ShutdownMainThread();
            }
            catch (Exception e)
            {
                Warn("Deinitialize error: " + e.Message);
            }
            finally
            {
                _enabled = false;
                _harmonyGameplay?.UnpatchSelf();
                _harmonyGameplay = null;
                FlushLogs();
            }
        }

        private static void PollEmergencyExitHotkey()
        {
            if (!_config.EmergencyExitEnabled || !TestRoomSimulation.ShouldPollEmergencyExit)
            {
                _emergencyHotkeyHeld = false;
                return;
            }

            bool focused = false;
            try { focused = Application.isFocused; } catch { }
            bool combo = focused &&
                         (GetAsyncKeyState(VkControl) & 0x8000) != 0 &&
                         (GetAsyncKeyState(VkShift) & 0x8000) != 0 &&
                         (GetAsyncKeyState(VkBack) & 0x8000) != 0;

            if (combo && !_emergencyHotkeyHeld)
            {
                _emergencyHotkeyHeld = true;
                TestRoomSimulation.RequestEmergencyExit();
            }
            else if (!combo)
            {
                _emergencyHotkeyHeld = false;
            }
        }

        private static bool DetectSurvivalModePrefHint()
        {
            try
            {
                bool loaded = MelonBase.RegisteredMelons.Any(m => m != null && string.Equals(m.Info?.Name, "NRFW Survival Mode", StringComparison.Ordinal));
                if (!loaded) return false;
                // R2-P2-06: Survival declares lowercase "enabled"; conservative true when loaded & unreadable.
                var cat = MelonPreferences.GetCategory("NRFWSurvival");
                var entry = cat?.GetEntry<bool>("enabled");
                return entry == null || entry.Value;
            }
            catch
            {
                return true;
            }
        }

        private static void LoadOrCreateConfig()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    string json = File.ReadAllText(_configPath, Encoding.UTF8);
                    if (!TestRoomPolicy.TryParseConfigJson(json, out TestRoomConfig parsed, out string parseError))
                    {
                        _config = parsed; // Enabled == false (fail closed)
                        Error("[config] malformed UserData/NRFWTestRoom.json; fail-closed disabled: " + parseError);
                        return;
                    }
                    _config = parsed;
                }
                else
                {
                    _config = TestRoomPolicy.NormalizeConfig(new TestRoomConfig());
                    File.WriteAllText(_configPath, TestRoomPolicy.SerializeConfigJson(_config), Encoding.UTF8);
                }
            }
            catch (Exception e)
            {
                _config = TestRoomPolicy.NormalizeConfig(new TestRoomConfig { Enabled = false });
                Error("[config] failed reading config, fail-closed disabled: " + e.Message);
            }
        }

        private static void InstallHooks()
        {
            _harmonyGameplay = new HarmonyLib.Harmony("NRFW.TestRoom");
            _harmonySaveGuard = new HarmonyLib.Harmony("NRFW.TestRoom.SaveGuard");

            Patch(_harmonyGameplay, typeof(FastTravelMenuScreen), nameof(FastTravelMenuScreen.SetupWhisperListCallback),
                new[]
                {
                    typeof(PureId),
                    typeof(Il2CppSystem.Collections.Generic.Dictionary<PureId, bool>),
                    typeof(Il2CppSystem.Collections.Generic.List<AssetRefHouseData>),
                },
                typeof(TestRoomMenuHook), nameof(TestRoomMenuHook.BeforeSetupWhisperListCallback), nameof(TestRoomMenuHook.AfterSetupWhisperListCallback));

            Patch(_harmonyGameplay, typeof(FastTravelMenuScreen), nameof(FastTravelMenuScreen.SetCategory),
                new[] { typeof(long), typeof(bool) },
                typeof(TestRoomMenuHook), nameof(TestRoomMenuHook.BeforeSetCategory), nameof(TestRoomMenuHook.AfterSetCategory));

            Patch(_harmonyGameplay, typeof(FastTravelMenuScreen), nameof(FastTravelMenuScreen.UpdateWhisperPreview),
                new[] { typeof(FastTravelMenuScreen.FastTravelLocationInfo) },
                typeof(TestRoomMenuHook), nameof(TestRoomMenuHook.BeforeUpdateWhisperPreview), null);

            Patch(_harmonyGameplay, typeof(FastTravelMenuScreen), nameof(FastTravelMenuScreen.Teleport),
                new[] { typeof(FastTravelMenuScreen.FastTravelLocationButton) },
                typeof(TestRoomMenuHook), nameof(TestRoomMenuHook.BeforeTeleport), null);

            Patch(_harmonyGameplay, typeof(SystemSetup), nameof(SystemSetup.CreateSystems),
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                typeof(TestRoomSimulation), null, nameof(TestRoomSimulation.AfterCreateSystems));

            Patch(_harmonyGameplay, typeof(EndOfFrameSystem), nameof(EndOfFrameSystem.Update),
                new[] { typeof(Frame) },
                typeof(TestRoomSimulation), null, nameof(TestRoomSimulation.AfterEndOfFrame));

            Patch(_harmonySaveGuard, typeof(GameSaveData), nameof(GameSaveData.StoreEntitySaveData),
                new[] { typeof(Frame), typeof(EntityRef), typeof(AssetGuid) },
                typeof(TestRoomSimulation), nameof(TestRoomSimulation.BeforeStoreEntitySaveData), null);

            Log("[hooks] installed " + TestRoomHookPlan.Hooks.Length + " Harmony patches matching TestRoomHookPlan.");
        }

        private static void Patch(
            HarmonyLib.Harmony harmony,
            Type targetType,
            string targetMethod,
            Type[] args,
            Type hookOwner,
            string prefixName,
            string postfixName)
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            MethodInfo target = AccessTools.Method(targetType, targetMethod, args);
            if (target == null)
                throw new MissingMethodException(targetType.FullName, targetMethod);

            HarmonyMethod prefix = string.IsNullOrEmpty(prefixName) ? null : new HarmonyMethod(ResolveCallback(hookOwner, prefixName, any));
            HarmonyMethod postfix = string.IsNullOrEmpty(postfixName) ? null : new HarmonyMethod(ResolveCallback(hookOwner, postfixName, any));
            harmony.Patch(target, prefix: prefix, postfix: postfix);
        }

        private static MethodInfo ResolveCallback(Type hookOwner, string methodName, BindingFlags flags)
        {
            MethodInfo cb = hookOwner.GetMethod(methodName, flags);
            if (cb == null)
                throw new MissingMethodException(hookOwner.FullName, methodName);
            return cb;
        }

        internal static void Log(string msg)
        {
            string line = DateTime.UtcNow.ToString("O") + " [INFO] " + msg;
            PendingLogs.Enqueue(line);
            try { MelonLogger.Msg(msg); } catch { }
        }

        internal static void Warn(string msg)
        {
            string line = DateTime.UtcNow.ToString("O") + " [WARN] " + msg;
            PendingLogs.Enqueue(line);
            try { MelonLogger.Warning(msg); } catch { }
        }

        internal static void Error(string msg)
        {
            string line = DateTime.UtcNow.ToString("O") + " [ERROR] " + msg;
            PendingLogs.Enqueue(line);
            try { MelonLogger.Error(msg); } catch { }
        }

        private static void FlushLogs()
        {
            if (string.IsNullOrEmpty(_logPath) || PendingLogs.IsEmpty) return;
            try
            {
                var sb = new StringBuilder();
                while (PendingLogs.TryDequeue(out string line))
                    sb.AppendLine(line);
                if (sb.Length > 0)
                    File.AppendAllText(_logPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
