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

[assembly: MelonInfo(typeof(BountiesWillem.BountiesWillemMod), "NRFW Bounties & Willem", BountiesWillem.BountiesWillemPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace BountiesWillem
{
    public sealed class BountiesWillemMod : MelonMod
    {
        private static readonly Nrfw.PendingFileLog PendingLogs = new(batch: 64, echo: line => MelonLogger.Msg("[bounties-willem] " + line));

        private static string _logPath;
        private static bool _enabled;
        private static bool _firebombVariantEnabled;
        private static volatile bool _forceComfortRefresh;
        private static volatile bool _isOfflineSession;
        private static long _heroRaw;
        private static int _errors;

        private static MelonPreferences_Entry<bool> _defaultFirebomb;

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

            var harmony = new HarmonyLib.Harmony("NRFW.BountiesWillem");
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
                harmony.UnpatchSelf();
                _enabled = false;
                Write("DISABLED hook install failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            BountyHuntRuntime.ResetSession(Write);
            HousingComfortRuntime.ResetSession();
            WillemShowcaseRuntime.ResetSession();
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;

            CaptureHero();
            WillemShowcaseRuntime.TickOnMainThread(Write);
            FlushLogs();
        }

        // ---- Harmony hooks --------------------------------------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            BountyHuntRuntime.ResetSession(Write);
            HousingComfortRuntime.ResetSession();
            WillemShowcaseRuntime.ResetSession();
            Write("new world simulation detected; runtime state reset");
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null) return;
            try
            {
                bool offline = __0.Game != null && __0.Game.IsOffline;
                _isOfflineSession = offline;

                ulong raw = unchecked((ulong)Interlocked.Read(ref _heroRaw));
                var hero = new EntityRef { Raw = raw };

                BountyHuntRuntime.TickOnFrame(__0, hero, offline, Write);

                bool forceComfort = _forceComfortRefresh;
                if (forceComfort) _forceComfortRefresh = false;
                HousingComfortRuntime.TickOnFrame(__0, hero, forceComfort);

                WillemShowcaseRuntime.TickOnFrame(__0, hero, offline, Write);
            }
            catch (Exception ex)
            {
                RecordError("end-of-frame", ex);
            }
        }

        // Prevent ANY ephemeral bounty target or Willem showcase entity from ever writing into Realm save data.
        private static bool BeforeStoreEntitySaveData(Frame __0, EntityRef __1, AssetGuid __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            if (!_enabled || !__1.IsValid) return true;
            if (BountyHuntRuntime.IsEphemeralEntity(__1.Raw) || WillemShowcaseRuntime.IsTrackedWillemEntity(__1.Raw))
                return false;
            return true;
        }

        // ---- Helpers --------------------------------------------------------------------------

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
                long prev = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)prev) != raw && raw != 0)
                    Write("hero bound=" + raw);
            }
            catch (Exception ex)
            {
                RecordError("capture-hero", ex);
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

        private static void RecordError(string stage, Exception ex)
        {
            if (Interlocked.Increment(ref _errors) <= 5)
                Write(stage + " ERROR " + ex.GetType().Name + ": " + ex.Message);
            if (_errors >= 5 && _enabled)
            {
                _enabled = false;
                Write("disabled after repeated errors; restart required");
            }
        }

        private static void Write(string text)
        {
            PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + text);
        }

        private static void FlushLogs() => PendingLogs.Flush(_logPath);
    }
}
