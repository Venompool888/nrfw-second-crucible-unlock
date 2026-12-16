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
        private HarmonyLib.Harmony _simHarmony;
        private HarmonyLib.Harmony _viewHarmony;
        private DarakDualBossConfig _config;
        private bool _active;
        private bool _deferredViewHooksPending;
        private static bool _npcMetadataPreloaded;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            DarakDualBossLog.Init(
                MelonLoader.Utils.MelonEnvironment.UserDataDirectory,
                LoggerInstance.Msg,
                LoggerInstance.Warning,
                LoggerInstance.Error);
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
                DarakDualBossLog.Warn("DISABLED by build guard: " + e.Message);
                DarakDualBossLog.Flush();
                return;
            }

            try
            {
                _config = new DarakDualBossConfig();
                _simHarmony = new HarmonyLib.Harmony("NRFW.DarakDualBoss.Sim");
                DarakHeadAiSetup.Install(_simHarmony, _config);
                DarakDualBossRuntime.InstallSimulationHooks(_simHarmony, _config);
                _active = true;
                DarakDualBossLog.Milestone("ready (sim hooks active; view/HUD/audio hooks deferred to first OnUpdate): " + stamp +
                    "; enabled=" + _config.Enabled.Value +
                    "; trueDualBoss=" + _config.TrueDualBoss.Value +
                    "; dualHud=" + _config.EnableDualBossHud.Value +
                    "; poisonPuddle=" + _config.EnablePoisonPuddle.Value +
                    "; headAudio=" + _config.EnableHeadAudio.Value +
                    "; expandedKit=" + _config.EnableExpandedKit.Value);
            }
            catch (Exception e)
            {
                DarakHeadAiSetup.Disable();
                DarakDualBossRuntime.Disable();
                try { _simHarmony?.UnpatchSelf(); } catch (Exception) { }
                _simHarmony = null;
                _active = false;
                DarakDualBossLog.Error("DISABLED sim hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            DarakDualBossLog.Flush();
        }

        public override void OnLateInitializeMelon()
        {
            if (_active)
                _deferredViewHooksPending = true;
        }

        public override void OnUpdate()
        {
            if (!_active) return;
            if (_deferredViewHooksPending)
            {
                _deferredViewHooksPending = false;
                InstallDeferredViewHooks();
            }
            DarakHeadAudio.PumpOnUpdate();
            DarakDualBossLog.Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _active = false;
            _deferredViewHooksPending = false;
            DarakHeadAiSetup.Disable();
            DarakDualBossRuntime.Disable();
            DarakHeadAudio.ShutdownOnMainThread();
            try { _viewHarmony?.UnpatchSelf(); } catch (Exception) { }
            _viewHarmony = null;
            try { _simHarmony?.UnpatchSelf(); } catch (Exception) { }
            _simHarmony = null;
            DarakHeadAiSetup.ResetSession();
            DarakDualBossRuntime.ResetSession();
            DarakHeadAudio.ResetSession();
            DarakDualBossLog.Flush();
        }

        private void InstallDeferredViewHooks()
        {
            PreloadNpcEntityDataMetadata();

            var viewOwner = new HarmonyLib.Harmony("NRFW.DarakDualBoss.Views");
            try
            {
                DarakDualBossRuntime.InstallViewHooks(viewOwner);
                DarakHeadAudio.InstallViewHooks(viewOwner, _config);
                _viewHarmony = viewOwner;
                DarakDualBossLog.Milestone("[mod] deferred view, HUD & 3D audio hooks installed on first OnUpdate");
            }
            catch (Exception e)
            {
                DarakHeadAudio.Disable();
                try { viewOwner.UnpatchSelf(); } catch (Exception) { }
                _viewHarmony = null;
                DarakDualBossLog.Error("deferred view & HUD hook install failed (sim hooks remain active): " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Preloads CLR MethodTables for all 23 NpcEntityData descendants BEFORE Harmony patches
        // virtual NpcEntityData.ShouldShowHealthBar / GenericNpcEntityData.ShouldShowHealthBar,
        // preventing .NET 6 CoreCLR GetMethodDescForSlot 0xC0000005 (T-015/T-162/T-163).
        private static void PreloadNpcEntityDataMetadata()
        {
            if (_npcMetadataPreloaded) return;
            _npcMetadataPreloaded = true;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            Type[] types =
            {
                typeof(Il2CppQuantum.ArenaMasterData),
                typeof(Il2CppQuantum.BaurusData),
                typeof(Il2CppQuantum.BoarData),
                typeof(Il2CppQuantum.ChanningData),
                typeof(Il2CppQuantum.CreepHeartData),
                typeof(Il2CppQuantum.EllsworthData),
                typeof(Il2CppQuantum.ExecutionerData),
                typeof(Il2CppQuantum.ExecutionerShieldData),
                typeof(Il2CppQuantum.ForteseData),
                typeof(Il2CppQuantum.GenericNpcEntityData),
                typeof(Il2CppQuantum.HarolData),
                typeof(Il2CppQuantum.HumanoidEnemyData),
                typeof(Il2CppQuantum.InquisitorData),
                typeof(Il2CppQuantum.MagnusData),
                typeof(Il2CppQuantum.MutantSoldierData),
                typeof(Il2CppQuantum.OdessaData),
                typeof(Il2CppQuantum.PlagueBearData),
                typeof(Il2CppQuantum.SacramentSoldierData),
                typeof(Il2CppQuantum.SirenData),
                typeof(Il2CppQuantum.WatcherData),
                typeof(Il2CppQuantum.WillData),
                typeof(Il2CppQuantum.WinnickData),
                typeof(Il2CppQuantum.WolfData),
            };

            int loaded = 0;
            int totalMethods = 0;
            for (int i = 0; i < types.Length; ++i)
            {
                try
                {
                    totalMethods += types[i].GetMethods(flags).Length;
                    loaded++;
                }
                catch (Exception e)
                {
                    DarakDualBossLog.Warn("[mod] metadata preload warning (" + types[i].Name + "): " + e.GetType().Name + ": " + e.Message);
                }
            }
            DarakDualBossLog.Write("[mod] preloaded NpcEntityData descendant metadata: types=" + loaded + "/" + types.Length + " methods=" + totalMethods);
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
