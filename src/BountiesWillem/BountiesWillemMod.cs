using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(BountiesWillem.BountiesWillemMod), "NRFW Bounties & Willem", BountiesWillem.BountiesWillemPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace BountiesWillem
{
    public sealed partial class BountiesWillemMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static readonly CooldownGate ActionCooldown = new(BountiesWillemPolicy.DefaultSpawnCooldownSeconds);
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private static string _logPath;
        private static volatile bool _enabled;
        private static HarmonyLib.Harmony hooks;
        private static bool _firebombVariantEnabled;
        private static bool _isOfflineSession => Binding.Hero != 0 && Binding.Hero == viewHero;

        private static MelonPreferences_Entry<bool> _defaultFirebomb;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWBountiesWillem.log");

            var cat = MelonPreferences.CreateCategory("NRFWBountiesWillem", "NRFW Bounties, Housing Comfort & Willem");
            _defaultFirebomb = cat.CreateEntry("default_firebomb_variant", false,
                description: "Enable unused firebomb offhand weapon variant by default on compatible bounties.");
            _firebombVariantEnabled = _defaultFirebomb.Value;

            string branch = ReadAssemblyMetadata("GitBranch");
            string commit = ReadAssemblyMetadata("GitCommit");
            Write("startup version=" + BountiesWillemPolicy.Version + " branch=" + branch + " commit=" + commit);

            try
            {
                BuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception ex)
            {
                _enabled = false;
                Write("DISABLED build guard failed: " + ex.Message);
                FlushLogs();
                return;
            }

            lock (Lifecycle)
            {
                if (stopping || hooks != null) { Write("install rejected: previous owner not retired"); FlushLogs(); return; }
            }
            var harmony = hooks = new HarmonyLib.Harmony("NRFW.BountiesWillem." + Guid.NewGuid().ToString("N"));
            try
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
                    nameof(AfterEndOfFrame),
                    typeof(void));
                PatchPrefix(
                    harmony,
                    typeof(GameSaveData),
                    "StoreEntitySaveData",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AssetGuid) },
                    nameof(BeforeStoreEntitySaveData),
                    typeof(void));

                _enabled = true;
                Write("hooks installed=3/3; default_firebomb_variant=" + _firebombVariantEnabled);
            }
            catch (Exception ex)
            {
                RemoveHooks();
                _enabled = false;
                Write("DISABLED hook install failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            StopRuntime();
            FlushLogs();
        }

        public override void OnUpdate()
        {
            try
            {
                lock (Lifecycle)
                {
                    if (_enabled && !MainGate.Disabled)
                    {
                        Guard(ViewGate, "view", CaptureHero);
                        Guard(PreviewGate, "preview", PumpPreview);
                    }
                }
                FlushLogs();
                if (!MainGate.Disabled) MainGate.Success();
            }
            catch (Exception ex) { MainGate.Fail("update", ex, Write); }
        }

        private static void RemoveHooks() { hooks?.UnpatchSelf(); hooks = null; }

        // ---- Helpers --------------------------------------------------------------------------

        private static void PumpPreview() => WillemShowcaseRuntime.TickOnMainThread(_isOfflineSession ? Binding : null, Write);

        // Non-generic asset lookup (avoids unspecialized IL2CPP Frame.FindAsset<T>).
        internal static T FindAsset<T>(Frame frame, long guid) where T : AssetObject
        {
            if (frame == null || guid == 0) return null;
            var ag = new AssetGuid { Value = guid };
            var dyn = frame.DynamicAssetDB?.FindAsset(ag);
            if (dyn != null)
            {
                var castDyn = dyn.TryCast<T>();
                if (castDyn != null) return castDyn;
            }
            return frame.Context?.ResourceManager?.GetAsset(ag)?.TryCast<T>();
        }

        private static void CaptureHero()
        {
            viewHero = 0;
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                viewHero = raw;
                if (viewHero == 0) WillemShowcaseRuntime.InvalidatePreview();
            }
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(
                method,
                postfix: new HarmonyMethod(typeof(BountiesWillemMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(
                method,
                prefix: new HarmonyMethod(typeof(BountiesWillemMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static MethodInfo ResolveMethod(Type type, string name, Type[] args, Type returns)
        {
            var method = type.GetMethod(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                args,
                null);
            if (method == null || method.ReturnType != returns)
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (var attr in typeof(BountiesWillemMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                if (attr.Key == key && !string.IsNullOrEmpty(attr.Value))
                    return attr.Value;
            return "unknown";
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
                MelonLogger.Msg("[bounties-willem] " + line);
            }
            try { File.AppendAllLines(_logPath, lines); } catch { }
        }
    }
}
