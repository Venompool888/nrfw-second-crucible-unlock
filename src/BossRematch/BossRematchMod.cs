using System;
using System.IO;
using System.Reflection;
using MelonLoader;

[assembly: MelonInfo(typeof(BossRematch.BossRematchMod), "NRFW Boss Rematch", BossRematch.BossRematchPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace BossRematch
{
    /// <summary>
    /// Standalone MelonLoader plugin for T-055:
    ///   Module A: Runtime overworld main-story Boss infinite rematch & in-place reset (save-safe, single-player guarded).
    ///   Module B: Restores 11 audited complete deleted Boss moves across 6 Bosses with per-Boss toggles & GUID dedup.
    ///   Module C: Restores 3 zero-reference enemy grab paired actions (Plagued Boomer, Inquisitor Halberd, DeadTide Curved Sword).
    /// </summary>
    public sealed class BossRematchMod : MelonMod
    {
        private static BossRematchMod _self;
        private HarmonyLib.Harmony _harmony;
        private BossRematchConfig _config;
        private RematchUi _ui;
        private bool _active;

        internal static bool IsActive => _self != null && _self._active;
        internal static RematchUi ActiveUi => _self?._ui;
        internal static BossRematchConfig ActiveConfig => _self?._config;

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _active = false;
            BossRematchLog.Flush();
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

            _self = this;
            BossRematchLog.Init(MelonLoader.Utils.MelonEnvironment.UserDataDirectory);
            string branch = ReadAssemblyMetadata("GitBranch") ?? "unknown";
            string commit = ReadAssemblyMetadata("GitCommit") ?? "unknown";
            string stamp = BossRematchPolicy.Version + " (" + branch + "@" + commit + ")";

            BossRematchLog.Write("initializing NRFWBossRematch " + stamp);

            string modsDir = Path.GetDirectoryName(typeof(BossRematchMod).Assembly.Location)
                ?? MelonLoader.Utils.MelonEnvironment.ModsDirectory;
            try
            {
                BuildGuard.Verify(modsDir, BossRematchLog.Write);
            }
            catch (Exception e)
            {
                _active = false;
                BossRematchLog.Write("DISABLED by build guard: " + e.Message);
                BossRematchLog.Flush();
                LoggerInstance.Warning("[NRFWBossRematch] Disabled by build guard: " + e.Message);
                return;
            }

            _config = new BossRematchConfig();
            _harmony = new HarmonyLib.Harmony("NRFW.BossRematch");
            try
            {
                MoveInjectionRuntime.Install(_harmony, _config);
                BossRematchRuntime.Install(_harmony, _config);
                _ui = new RematchUi(_config, stamp);
                _active = true;
                BossRematchLog.Write("ready: " + stamp + "; hotkey=Ctrl+F8; auto_rematch_all=" +
                    _config.AutoRematchAll.Value + "; enable_enemy_grabs=" + _config.EnableEnemyGrabs.Value);
                LoggerInstance.Msg("[NRFWBossRematch] Loaded " + stamp + " (Ctrl+F8 opens panel)");
            }
            catch (Exception e)
            {
                _harmony.UnpatchSelf();
                _active = false;
                BossRematchLog.Write("DISABLED install failed: " + e.GetType().Name + ": " + e.Message);
                LoggerInstance.Error("[NRFWBossRematch] Install failed: " + e.Message);
            }
            BossRematchLog.Flush();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!_active) return;
                if (!Nrfw.HookFaults.Disabled(nameof(OnUpdate))) { _ui?.PollHotkey(); Nrfw.HookFaults.Success(nameof(OnUpdate)); }
            }
            catch (Exception e) { Nrfw.HookFaults.Fail(nameof(OnUpdate), e, BossRematchLog.Write); }
            BossRematchLog.Flush();
        }

        public override void OnGUI()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try { if (_active && !Nrfw.HookFaults.Disabled(nameof(OnGUI))) { _ui?.Draw(); Nrfw.HookFaults.Success(nameof(OnGUI)); } }
            catch (Exception e) { Nrfw.HookFaults.Fail(nameof(OnGUI), e, BossRematchLog.Write); }
        }

        public override void OnDeinitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _active = false;
            BossRematchRuntime.ResetSession();
            _harmony?.UnpatchSelf();
            BossRematchLog.Flush();
        }

        private static string ReadAssemblyMetadata(string key)
        {
            foreach (var attr in typeof(BossRematchMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                if (string.Equals(attr.Key, key, StringComparison.Ordinal))
                    return attr.Value;
            return null;
        }
    }
}
