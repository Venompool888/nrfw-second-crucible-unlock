using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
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
        private static bool _enabled;
        private static bool _buildGuardPassed;
        private static long _heroRaw;
        private static int _errorCount;
        private static int _prefsDirty;

        private static MelonPreferences_Entry<int> _maxAlliesEntry;
        private static MelonPreferences_Entry<int> _maxPetsEntry;
        private static MelonPreferences_Entry<float> _formationRadiusEntry;
        private static MelonPreferences_Entry<float> _teleportDistanceEntry;
        private static MelonPreferences_Entry<bool> _enemyFriendlyFireEntry;

        private static int _maxAllies = AlliesPolicy.DefaultMaxAllies;
        private static int _maxPets = AlliesPolicy.DefaultMaxPets;
        private static float _formationRadius = AlliesPolicy.DefaultFormationRadius;
        private static float _teleportDistance = AlliesPolicy.DefaultTeleportDistance;
        private static volatile bool _enemyFriendlyFireEnabled;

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

            _maxAllies = AlliesPolicy.ClampMaxAllies(_maxAlliesEntry.Value);
            _maxPets = AlliesPolicy.ClampMaxPets(_maxPetsEntry.Value);
            _formationRadius = AlliesPolicy.ClampFormationRadius(_formationRadiusEntry.Value);
            _teleportDistance = AlliesPolicy.ClampTeleportDistance(_teleportDistanceEntry.Value);
            _enemyFriendlyFireEnabled = _enemyFriendlyFireEntry.Value;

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
            _enabled = false;
            _panelVisible = false;
            StopDamageProtection();
            try { _harmony?.UnpatchSelf(); } catch (Exception) { }
            ResetSimulationSession();
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (_enabled)
            {
                CaptureLocalHero();
                PollPanelHotkey();
                if (Interlocked.Exchange(ref _prefsDirty, 0) != 0)
                {
                    try { MelonPreferences.Save(); } catch (Exception e) { Error("prefs-save", e); }
                }
            }
            FlushLogs();
        }

        public override void OnGUI()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (_enabled) DrawAlliesPanel();
        }

        private static void CaptureLocalHero()
        {
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                long previous = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)previous) != raw && raw != 0)
                    Write("hero bound=" + raw);
            }
            catch (Exception e) { Error("capture-hero", e); }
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
            if (Interlocked.Increment(ref _errorCount) <= 10)
                Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
            if (_errorCount >= 10 && _enabled)
            {
                _enabled = false;
                Write("disabled after repeated errors; restart required");
            }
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
