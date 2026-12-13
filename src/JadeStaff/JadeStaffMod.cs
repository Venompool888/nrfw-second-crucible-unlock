#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using MelonLoader;

[assembly: MelonInfo(typeof(NRFWJadeStaff.JadeStaffMod), NRFWJadeStaff.JadeStaffPolicy.PluginName, NRFWJadeStaff.JadeStaffPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace NRFWJadeStaff
{
    // T-190: Excavation-line Jade Bo Staff + Razor-Rang Rune weapon plugin.
    // External assets are loaded at runtime from <GameDir>/UserData/JadeStaff/ (fallback %LOCALAPPDATA%/NRFW/JadeStaffAssets/)
    // or an explicit MelonPreferences AssetDir override. No third-party copyrighted assets are stored in this repository.
    public sealed partial class JadeStaffMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string? _logPath;
        private static bool _enabled;
        private static string _skinKey = JadeStaffPolicy.DefaultSkinKey;
        private static string _configuredAssetDir = "";
        private static string? _resolvedAssetDir;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWJadeStaff.log");

            var category = MelonPreferences.CreateCategory("NRFWJadeStaff", "NRFW Jade Staff (Bo Staff & Razor-Rang)");
            bool masterEnabled = category.CreateEntry("enabled", true,
                description: "Master switch for NRFW Jade Staff plugin.").Value;
            string rawSkin = category.CreateEntry("skin", JadeStaffPolicy.DefaultSkinKey,
                description: "External weapon skin preset: classic or emissive.").Value ?? JadeStaffPolicy.DefaultSkinKey;
            _skinKey = JadeStaffPolicy.NormalizeSkinKey(rawSkin);
            _configuredAssetDir = (category.CreateEntry("asset_dir", "",
                description: "Optional override directory for external JadeStaff assets (manifest.json, .jmesh, .jmotion, PNG/WAV). Empty = <GameDir>/UserData/JadeStaff/ then %LOCALAPPDATA%/NRFW/JadeStaffAssets/.").Value ?? "").Trim();

            string branch = ReadAssemblyMeta("GitBranch");
            string commit = ReadAssemblyMeta("GitCommit");
            Write("startup version=" + JadeStaffPolicy.Version + " branch=" + branch + " commit=" + commit +
                  " skin=" + _skinKey + " enabled=" + masterEnabled);

            if (!masterEnabled)
            {
                Write("disabled by [NRFWJadeStaff].enabled=false");
                Flush();
                return;
            }

            try
            {
                JadeStaffBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            string? gameRoot = Directory.GetParent(Path.GetFullPath(MelonLoader.Utils.MelonEnvironment.ModsDirectory))?.FullName;
            string? localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _resolvedAssetDir = JadeAssetPathResolver.ResolveAssetDirectory(_configuredAssetDir, gameRoot, localAppData);
            Write("asset dir resolved=" + (_resolvedAssetDir != null ? "found" : "missing (fallback visuals)"));

            _enabled = true;
            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            Flush();
        }

        public override void OnUpdate()
        {
            if (!_enabled)
            {
                Flush();
                return;
            }

            Flush();
        }

        internal static void Write(string message)
        {
            PendingLogs.Enqueue(DateTime.UtcNow.ToString("HH:mm:ss.fff") + " " + message);
        }

        private static void Flush()
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                using var sw = new StreamWriter(_logPath, append: true);
                while (PendingLogs.TryDequeue(out string? line))
                    sw.WriteLine(line);
            }
            catch
            {
            }
        }

        private static string ReadAssemblyMeta(string key)
        {
            try
            {
                foreach (var attr in typeof(JadeStaffMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                {
                    if (string.Equals(attr.Key, key, StringComparison.Ordinal) && !string.IsNullOrEmpty(attr.Value))
                        return attr.Value;
                }
            }
            catch
            {
            }
            return "unknown";
        }
    }
}
