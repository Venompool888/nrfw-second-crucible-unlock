using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using MelonLoader;
using Nrfw;

[assembly: MelonInfo(typeof(EnemyMoves.EnemyMovesMod), EnemyMoves.EnemyMovesMod.PluginName, NrfwPluginVersion.Value, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace EnemyMoves
{
    public sealed class EnemyMovesMod : MelonMod
    {
        internal const string PluginName = "NRFW Enemy Moves";

        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static readonly List<string> FileLogBatch = new();
        private static long _nextLogFlushMs;
        private static string _logPath;
        private static HarmonyLib.Harmony _harmony;
        private static volatile bool _quitting;

        public override void OnInitializeMelon()
        {
            NrfwBuildInfo.LogStartup(PluginName, message => LoggerInstance.Msg(message), message => LoggerInstance.Warning(message));
            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, EnemyMovesPolicy.LogFileName);
            _quitting = false;

            string branch = ReadAssemblyMeta("GitBranch");
            string commit = ReadAssemblyMeta("GitCommit");
            Write("startup version=" + NrfwPluginVersion.Value + " branch=" + branch + " commit=" + commit);

            try
            {
                EnemyMovesBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush(force: true);
                LoggerInstance.Warning("NRFW Enemy Moves disabled (game build mismatch / 已停用，游戏版本不匹配): " + e.Message);
                return;
            }

            var config = new EnemyMovesConfig();
            var harmony = new HarmonyLib.Harmony("NRFW.EnemyMoves");
            _harmony = harmony;
            try
            {
                EnemyMovesRuntime.Install(harmony, config, NrfwPluginVersion.Value, Write);
                Write("ready enabled=" + config.Enabled.Value +
                    " coop_sync=" + EnemyMovesPolicy.CoopModeText(EnemyMovesPolicy.ParseCoopMode(config.CoopSync.Value)) +
                    " enable_enemy_grabs=" + config.EnableEnemyGrabs.Value);
            }
            catch (Exception e)
            {
                try { harmony.UnpatchSelf(); }
                catch (Exception) { }
                _harmony = null;
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
                LoggerInstance.Warning("NRFW Enemy Moves hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            Flush(force: true);
        }

        public override void OnUpdate()
        {
            Flush();
        }

        public override void OnApplicationQuit()
        {
            _quitting = true;
            EnemyMovesRuntime.NotifyApplicationQuit();
            Flush(force: true);
        }

        public override void OnDeinitializeMelon()
        {
            if (_quitting)
            {
                Write("lifetime=process-exit cleanup=managed-only");
                Flush(force: true);
                return;
            }

            EnemyMovesRuntime.UninstallManagedOnly();
            try { _harmony?.UnpatchSelf(); }
            catch (Exception) { }
            _harmony = null;
            Write("lifetime=hot-unload cleanup=unpatched");
            Flush(force: true);
        }

        private static string ReadAssemblyMeta(string key)
        {
            try
            {
                foreach (var attr in typeof(EnemyMovesMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                    if (attr.Key == key && !string.IsNullOrEmpty(attr.Value)) return attr.Value;
            }
            catch (Exception) { }
            return "unknown";
        }

        private static void Write(string text)
        {
            if (PendingLogs.Count < 512)
                PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text);
        }

        private static void Flush(bool force = false)
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            int remaining = force ? PendingLogs.Count : 64;
            while (remaining-- > 0 && PendingLogs.TryDequeue(out string line))
                FileLogBatch.Add(line);
            long now = Environment.TickCount64;
            if (!EnemyMovesPolicy.ShouldFlushLogBatch(FileLogBatch.Count, force, now, _nextLogFlushMs)) return;
            _nextLogFlushMs = now + EnemyMovesPolicy.LogFlushIntervalMs;
            try { File.AppendAllLines(_logPath, FileLogBatch); }
            catch (Exception) { }
            finally { FileLogBatch.Clear(); }
        }
    }
}
