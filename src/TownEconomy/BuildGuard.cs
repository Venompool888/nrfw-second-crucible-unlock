using System;
using System.IO;
using System.Text.RegularExpressions;

namespace TownEconomy
{
    // Read-only version gate for public build 22928553. Checks Steam manifest and key file sizes (never hashes).
    internal static class BuildGuard
    {
        public static bool TryVerify(string modsDirectory, Action<string> log, out string reason)
        {
            reason = "";
            try
            {
                if (string.IsNullOrWhiteSpace(modsDirectory))
                {
                    reason = "Mods directory path is empty.";
                    return false;
                }
                string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName;
                if (string.IsNullOrEmpty(gameRoot))
                {
                    reason = "Cannot resolve the game directory.";
                    return false;
                }
                string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName;
                if (string.IsNullOrEmpty(steamApps))
                {
                    reason = "Cannot resolve the Steam library directory.";
                    return false;
                }
                string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
                if (!File.Exists(manifestPath))
                {
                    reason = "Steam appmanifest_1371980.acf not found.";
                    return false;
                }
                string manifest = File.ReadAllText(manifestPath);
                Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
                if (!build.Success || build.Groups[1].Value != TownEconomyPolicy.ExpectedBuildId)
                {
                    reason = "Requires Steam build " + TownEconomyPolicy.ExpectedBuildId + " (found " + (build.Success ? build.Groups[1].Value : "unknown") + ").";
                    return false;
                }
                if (!CheckSize(Path.Combine(gameRoot, "GameAssembly.dll"), TownEconomyPolicy.ExpectedGameAssemblySize, out reason)) return false;
                if (!CheckSize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), TownEconomyPolicy.ExpectedMetadataSize, out reason)) return false;
                if (!CheckSize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"), TownEconomyPolicy.ExpectedQdbSize, out reason)) return false;
                log("build guard passed: Steam=" + TownEconomyPolicy.ExpectedBuildId + "; GameAssembly/metadata/quantumDatabase sizes match");
                return true;
            }
            catch (Exception e)
            {
                reason = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        private static bool CheckSize(string path, long expected, out string reason)
        {
            reason = "";
            if (!File.Exists(path))
            {
                reason = "Missing expected game file: " + Path.GetFileName(path);
                return false;
            }
            long actual = new FileInfo(path).Length;
            if (actual != expected)
            {
                reason = "Unexpected size for build " + TownEconomyPolicy.ExpectedBuildId + ": " + Path.GetFileName(path) + " (" + actual + " != " + expected + ")";
                return false;
            }
            return true;
        }
    }
}
