using System;
using System.IO;
using System.Reflection;
using MelonLoader;

[assembly: MelonInfo(typeof(DarakDualBoss.DarakDualBossMod), DarakDualBoss.DarakDualBossPolicy.PluginName, DarakDualBoss.DarakDualBossPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace DarakDualBoss
{
    /// <summary>
    /// Standalone MelonLoader plugin for T-183:
    /// Restores Darak Phase-2 severed head (npcDarakMutantHead) as an active dual-boss combatant
    /// across Sewer, Crucible Floor 4, and Plague Outbreak encounters.
    /// </summary>
    public sealed class DarakDualBossMod : MelonMod
    {
        private HarmonyLib.Harmony _harmony;
        private DarakDualBossConfig _config;
        private bool _active;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            DarakDualBossLog.Init(MelonLoader.Utils.MelonEnvironment.UserDataDirectory);
            string branch = ReadAssemblyMetadata("GitBranch") ?? "unknown";
            string commit = ReadAssemblyMetadata("GitCommit") ?? "unknown";
            string line = ReadAssemblyMetadata("NrfwLine") ?? DarakDualBossPolicy.Line;
            string stamp = DarakDualBossPolicy.Version + " (" + branch + "@" + commit + ")";

            LoggerInstance.Msg("[nrfw-build] plugin=NRFWDarakDualBoss version=" + DarakDualBossPolicy.Version +
                " line=" + line + " commit=" + commit);
            DarakDualBossLog.Write("initializing NRFWDarakDualBoss " + stamp);

            string modsDir = Path.GetDirectoryName(typeof(DarakDualBossMod).Assembly.Location)
                ?? MelonLoader.Utils.MelonEnvironment.ModsDirectory;
            try
            {
                BuildGuard.Verify(modsDir, DarakDualBossLog.Write);
            }
            catch (Exception e)
            {
                _active = false;
                DarakDualBossLog.Write("DISABLED by build guard: " + e.Message);
                DarakDualBossLog.Flush();
                LoggerInstance.Warning("[NRFWDarakDualBoss] Disabled by build guard: " + e.Message);
                return;
            }

            _config = new DarakDualBossConfig();
            _harmony = new HarmonyLib.Harmony("NRFW.DarakDualBoss");
            try
            {
                DarakHeadAiSetup.Install(_harmony, _config);
                DarakDualBossRuntime.Install(_harmony, _config);
                _active = true;
                DarakDualBossLog.Write("ready: " + stamp + "; enabled=" + _config.Enabled.Value +
                    "; trueDualBoss=" + _config.TrueDualBoss.Value +
                    "; dualHud=" + _config.EnableDualBossHud.Value +
                    "; poisonPuddle=" + _config.EnablePoisonPuddle.Value);
                LoggerInstance.Msg("[NRFWDarakDualBoss] Loaded " + stamp);
            }
            catch (Exception e)
            {
                _harmony.UnpatchSelf();
                _active = false;
                DarakDualBossLog.Write("DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
                LoggerInstance.Error("[NRFWDarakDualBoss] Install failed: " + e.Message);
            }
            DarakDualBossLog.Flush();
        }

        public override void OnUpdate()
        {
            if (!_active) return;
            DarakDualBossLog.Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _active = false;
            DarakHeadAiSetup.ResetSession();
            DarakDualBossRuntime.ResetSession();
            _harmony?.UnpatchSelf();
            DarakDualBossLog.Flush();
        }

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (var attr in typeof(DarakDualBossMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                if (string.Equals(attr.Key, key, StringComparison.Ordinal))
                    return attr.Value;
            return null;
        }
    }
}
