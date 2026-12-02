using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(Allies.AlliesMod), "NRFW Allies", Allies.AlliesPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Allies
{
    public sealed partial class AlliesMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private static volatile bool _enabled;
        private static volatile bool _stopping;
        private static readonly object SessionGate = new();
        private static readonly CallbackFaults Faults = new();
        private static bool _buildGuardPassed;
        private static long _lastUiSession;
        private static bool _worldReady;
        private static long _session;
        private static ulong _heroRaw;
        private static int _prefsDirty;

        private static MelonPreferences_Entry<int> _maxAlliesEntry;
        private static MelonPreferences_Entry<int> _maxPetsEntry;
        private static MelonPreferences_Entry<float> _formationRadiusEntry;
        private static MelonPreferences_Entry<float> _teleportDistanceEntry;
        private static MelonPreferences_Entry<bool> _enemyFriendlyFireEntry;

        private static volatile AlliesSettings _settings = new(AlliesPolicy.DefaultMaxAllies, AlliesPolicy.DefaultMaxPets,
            AlliesPolicy.DefaultFormationRadius, AlliesPolicy.DefaultTeleportDistance, false);
        private static int _maxAllies => _settings.MaxAllies;
        private static int _maxPets => _settings.MaxPets;
        private static float _formationRadius => _settings.FormationRadius;
        private static float _teleportDistance => _settings.TeleportDistance;
        private static bool _enemyFriendlyFireEnabled => _settings.Brawl;

        private static HarmonyLib.Harmony _harmony;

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

            var category = MelonPreferences.CreateCategory("NRFWAllies", "NRFW Allies");
            _maxAlliesEntry = category.CreateEntry("max_allies", AlliesPolicy.DefaultMaxAllies,
                description: "Maximum simultaneous combat allies (clamped 1..8, default 3).");
            _maxPetsEntry = category.CreateEntry("max_pets", AlliesPolicy.DefaultMaxPets,
                description: "Maximum simultaneous pet dogs (clamped 1..2, default 1).");
            _formationRadiusEntry = category.CreateEntry("formation_radius", AlliesPolicy.DefaultFormationRadius,
                description: "Formation ring radius in meters around the player (clamped 1.5..6.0).");
            _teleportDistanceEntry = category.CreateEntry("teleport_distance", AlliesPolicy.DefaultTeleportDistance,
                description: "Safe floor-projected teleport distance in meters when an ally falls behind (clamped 10..45).");
            _enemyFriendlyFireEntry = category.CreateEntry("enable_enemy_friendly_fire", false,
                description: "Experimental singleplayer toggle: switch nearby regular enemies to teamDataEnemiesFriendlyFire (default false).");

            lock (SessionGate)
            {
                if (_stopping) { Write("reload refused: previous cleanup pending"); FlushLogs(); return; }
                _settings = new(AlliesPolicy.ClampMaxAllies(_maxAlliesEntry.Value), AlliesPolicy.ClampMaxPets(_maxPetsEntry.Value),
                    AlliesPolicy.ClampFormationRadius(_formationRadiusEntry.Value), AlliesPolicy.ClampTeleportDistance(_teleportDistanceEntry.Value), _enemyFriendlyFireEntry.Value);
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWAllies.log");
            string gitMeta = ReadBuildMetadata();

            _buildGuardPassed = AlliesBuildGuard.TryVerify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, out string guardMsg);
            Write("init version=" + AlliesPolicy.Version + " " + gitMeta + " maxAllies=" + _maxAllies +
                  " brawl=" + _enemyFriendlyFireEnabled + " guard=" + guardMsg);

            if (!_buildGuardPassed)
            {
                _enabled = false;
                PublishUiSnapshot(false, false);
                FlushLogs();
                return;
            }

            _harmony = new HarmonyLib.Harmony("NRFW.Allies");
            try
            {
                PatchPostfix(_harmony, typeof(SystemSetup), "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
                PatchPostfix(_harmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) },
                    nameof(AfterEndOfFrame), typeof(void));
                PatchPostfix(_harmony, typeof(TeamUtils), "AreAllies",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                    nameof(AfterAreAllies), typeof(bool));
                PatchPostfix(_harmony, typeof(EntitySerialization), "DoesSupportSerialization",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    nameof(AfterDoesSupportSerialization), typeof(bool));
                PatchPrefix(_harmony, typeof(EntitySerialization), "PreSerialize",
                    new[] { typeof(Frame), typeof(long), typeof(EntityRef), typeof(EntityData), typeof(BaseEcsPersistentData).MakeByRefType() },
                    nameof(BeforePreSerialize), typeof(bool));

                _enabled = true;
                Write("Harmony hooks installed (5/5)");
            }
            catch (Exception e)
            {
                _harmony.UnpatchSelf();
                _enabled = false;
                Write("DISABLED Harmony install failed: " + e.GetType().Name + ": " + e.Message);
            }

            if (_enabled) InstallDamageProtection();
            PublishUiSnapshot(false, false);
            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            lock (SessionGate)
            {
                _enabled = false;
                _stopping = true;
                _panelVisible = false;
                StopDamageProtection();
                DropRequests("unload");
                FinishStopIfClean();
                if (_stopping) Write("cleanup pending session=" + _session + " owned=" + TrackedSet.Count + " converted=" + ConvertedEnemySet.Count);
            }
            FlushLogs();
        }

        private static void FinishStopIfClean(bool retiredWorld = false)
        {
            if (!_stopping || !TrackedSet.IsEmpty || ConvertedEnemySet.Count != 0) return;
            _harmony?.UnpatchSelf();
            _harmony = null;
            _stopping = false;
            _worldReady = false;
            _heroRaw = 0;
            _sessionState = 0;
            PublishUiSnapshot(false, false);
            Write(retiredWorld ? "unpatched after world retirement" : "cleanup complete session=" + _session + " owned=0 converted=0");
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (_enabled && !Faults.Disabled("update"))
                {
                    long session = _uiSnapshot.Owner.Session;
                    if (_lastUiSession != session)
                    {
                        _lastUiSession = session;
                        _panelToggleDetector.Reset();
                        _panelVisible = _showPrologueCrew = false;
                        _selectedPetIndex = 0;
                    }
                    PollPanelHotkey();
                    if (Interlocked.Exchange(ref _prefsDirty, 0) != 0)
                    {
                        try
                        {
                            _enemyFriendlyFireEntry.Value = _enemyFriendlyFireEnabled;
                            MelonPreferences.Save();
                        }
                        catch { Interlocked.Exchange(ref _prefsDirty, 1); throw; }
                    }
                    Faults.Success("update");
                }
                FlushLogs();
            }
            catch (Exception e) { Error("update", e); }
        }

        public override void OnGUI()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (_enabled && !Faults.Disabled("gui")) DrawAlliesPanel();
                Faults.Success("gui");
            }
            catch (Exception e) { Error("gui", e); }
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfixName, Type returnType)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != returnType)
                throw new MissingMethodException(type.FullName, name);
            var target = typeof(AlliesMod).GetMethod(postfixName, BindingFlags.NonPublic | BindingFlags.Static);
            harmony.Patch(method, postfix: new HarmonyMethod(target));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefixName, Type returnType)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != returnType)
                throw new MissingMethodException(type.FullName, name);
            var target = typeof(AlliesMod).GetMethod(prefixName, BindingFlags.NonPublic | BindingFlags.Static);
            harmony.Patch(method, prefix: new HarmonyMethod(target));
        }

        private static string ReadBuildMetadata()
        {
            string branch = "unknown";
            string commit = "unknown";
            foreach (var attr in typeof(AlliesMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (attr.Key == "GitBranch" && !string.IsNullOrEmpty(attr.Value)) branch = attr.Value;
                if (attr.Key == "GitCommit" && !string.IsNullOrEmpty(attr.Value)) commit = attr.Value;
            }
            return "branch=" + branch + " commit=" + commit;
        }

        private static void Error(string stage, Exception e)
        {
            var line = Faults.Failure(stage, e);
            if (line != null) Write(line);
        }

        private static void Write(string text)
        {
            if (PendingLogs.Count < 512)
                PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + text);
        }

        private static void FlushLogs()
        {
            if (PendingLogs.IsEmpty) return;
            var lines = new List<string>();
            while (lines.Count < 64 && PendingLogs.TryDequeue(out var line))
            {
                lines.Add(line);
                MelonLogger.Msg("[allies] " + line);
            }
            try { File.AppendAllLines(_logPath, lines); } catch { }
        }
    }
}
