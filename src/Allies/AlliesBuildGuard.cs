using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Allies
{
    internal static class AlliesBuildGuard
    {
        // Read-only version gate for Steam public build 22928553. No local file hashing.
        public static bool TryVerify(string modsDirectory, out string message)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(modsDirectory))
                {
                    message = "mods directory unavailable";
                    return false;
                }

                string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName;
                if (string.IsNullOrEmpty(gameRoot))
                {
                    message = "cannot resolve game root";
                    return false;
                }

                string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName;
                if (string.IsNullOrEmpty(steamApps))
                {
                    message = "cannot resolve steamapps directory";
                    return false;
                }

                string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
                if (!File.Exists(manifestPath))
                {
                    message = "appmanifest_1371980.acf missing";
                    return false;
                }

                string manifest = File.ReadAllText(manifestPath);
                Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
                if (!build.Success || build.Groups[1].Value != AlliesPolicy.ExpectedSteamBuildId)
                {
                    string actual = build.Success ? build.Groups[1].Value : "unknown";
                    message = "Steam build mismatch: expected " + AlliesPolicy.ExpectedSteamBuildId + ", got " + actual;
                    return false;
                }

                if (!CheckSize(Path.Combine(gameRoot, "GameAssembly.dll"), AlliesPolicy.GameAssemblyExpectedSize, out message))
                    return false;
                if (!CheckSize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                    AlliesPolicy.GlobalMetadataExpectedSize, out message))
                    return false;
                if (!CheckSize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"),
                    AlliesPolicy.QuantumDatabaseExpectedSize, out message))
                    return false;

                message = "build guard passed: Steam=" + AlliesPolicy.ExpectedSteamBuildId + " (size checks ok)";
                return true;
            }
            catch (Exception e)
            {
                message = "build guard exception " + e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        private static bool CheckSize(string path, long expectedSize, out string error)
        {
            if (!File.Exists(path))
            {
                error = "missing file: " + Path.GetFileName(path);
                return false;
            }

            long actual = new FileInfo(path).Length;
            if (actual != expectedSize)
            {
                error = "size mismatch for " + Path.GetFileName(path) + ": expected " + expectedSize + ", got " + actual;
                return false;
            }

            error = null;
            return true;
        }
    }
}
