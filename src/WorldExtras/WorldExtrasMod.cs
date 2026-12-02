using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using MelonLoader;

[assembly: MelonInfo(typeof(WorldExtras.WorldExtrasMod), "NRFW World Extras", WorldExtras.WorldExtrasPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace WorldExtras
{
    public sealed class WorldExtrasMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private HarmonyLib.Harmony _whisperHarmony;
        private HarmonyLib.Harmony _compendiumHarmony;
        internal static bool WhisperHookActive { get; private set; }
        internal static bool CompendiumHookActive { get; private set; }

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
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

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWWorldExtras.log");

            string branch = ReadAssemblyMetadata("GitBranch");
            string commit = ReadAssemblyMetadata("GitCommit");

            var category = MelonPreferences.CreateCategory("NRFWWorldExtras", "NRFW World Extras");
            bool enableWhisperUpgrades = category.CreateEntry(
                "enable_whisper_upgrades",
                true,
                description: "Restore Whisper Bonfire Tier 2-4 multi-tier upgrades (Heal, FocusHeal, RepairGear, StaminaBuff, DamageBuff) in offline play.").Value;
            bool enableItemCompendium = category.CreateEntry(
                "enable_item_compendium",
                true,
                description: "Unlock the hidden Items tab in the Compendium screen (leaves empty Characters/Bestiary placeholders disabled).").Value;

            Write(
                "starting NRFWWorldExtras " + WorldExtrasPolicy.Version +
                " (branch=" + branch + "; commit=" + commit + ")" +
                "; enable_whisper_upgrades=" + enableWhisperUpgrades +
                "; enable_item_compendium=" + enableItemCompendium);

            try
            {
                WorldExtrasBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                LoggerInstance.Warning("[NRFWWorldExtras] DISABLED: " + e.Message);
                Flush();
                return;
            }

            if (enableWhisperUpgrades)
            {
                _whisperHarmony = new HarmonyLib.Harmony("NRFW.WorldExtras.WhisperUpgrades");
                try
                {
                    WhisperUpgradesModule.Install(_whisperHarmony, Write);
                }
                catch (Exception e)
                {
                    _whisperHarmony.UnpatchSelf();
                    _whisperHarmony = null;
                    Write("[whisper] DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
                    LoggerInstance.Error("[NRFWWorldExtras] whisper install failed: " + e.Message);
                }
            }
            else
            {
                Write("[whisper] disabled by preference enable_whisper_upgrades=false");
            }

            if (enableItemCompendium)
            {
                _compendiumHarmony = new HarmonyLib.Harmony("NRFW.WorldExtras.ItemCompendium");
                try
                {
                    ItemCompendiumModule.Install(_compendiumHarmony, Write);
                }
                catch (Exception e)
                {
                    _compendiumHarmony.UnpatchSelf();
                    _compendiumHarmony = null;
                    Write("[compendium] DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
                    LoggerInstance.Error("[NRFWWorldExtras] compendium install failed: " + e.Message);
                }
            }
            else
            {
                Write("[compendium] disabled by preference enable_item_compendium=false");
            }

            WhisperHookActive = _whisperHarmony != null;
            CompendiumHookActive = _compendiumHarmony != null;

            LoggerInstance.Msg(
                "[NRFWWorldExtras] ready v" + WorldExtrasPolicy.Version +
                " (" + branch + "@" + commit + ")" +
                " whisper=" + WhisperHookActive +
                " compendium=" + CompendiumHookActive);
            Flush();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _whisperHarmony?.UnpatchSelf();
            _compendiumHarmony?.UnpatchSelf();
            Flush();
        }

        internal static void Write(string message)
        {
            PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + message);
        }

        private static void Flush()
        {
            if (string.IsNullOrEmpty(_logPath) || PendingLogs.IsEmpty) return;
            var sb = new StringBuilder();
            while (PendingLogs.TryDequeue(out string line))
                sb.AppendLine(line);
            if (sb.Length == 0) return;
            try { File.AppendAllText(_logPath, sb.ToString()); }
            catch { /* Ignore transient file locks on log append. */ }
        }

        private static string ReadAssemblyMetadata(string key)
        {
            var attrs = typeof(WorldExtrasMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
            var found = attrs.FirstOrDefault(a => a.Key == key);
            return string.IsNullOrEmpty(found?.Value) ? "unknown" : found.Value;
        }
    }
}
