using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Farming
{
    internal static class FarmingBuildGuard
    {
        // Read-only public 22928553 build check (Steam manifest + core file sizes; no local file hashing).
        internal static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the game directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest appmanifest_1371980.acf missing.");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != FarmingPolicy.SteamBuildId)
                throw new InvalidOperationException("NRFWFarming requires Steam public build " + FarmingPolicy.SteamBuildId + ".");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), FarmingPolicy.ExpectedGameAssemblySize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), FarmingPolicy.ExpectedGlobalMetadataSize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"), FarmingPolicy.ExpectedQdbSize);

            log("build guard passed: Steam=" + FarmingPolicy.SteamBuildId + "; core file sizes match");
        }

        private static void VerifySize(string path, long expected)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != expected)
                throw new InvalidOperationException("Unexpected file size for build " + FarmingPolicy.SteamBuildId + ": " + Path.GetFileName(path));
        }

        internal static string ReadBuildMetadata()
        {
            string branch = "unknown", commit = "unknown";
            foreach (var meta in typeof(FarmingBuildGuard).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (meta.Key == "GitBranch" && !string.IsNullOrWhiteSpace(meta.Value)) branch = meta.Value;
                else if (meta.Key == "GitCommit" && !string.IsNullOrWhiteSpace(meta.Value)) commit = meta.Value;
            }
            return FarmingPolicy.Version + " (branch=" + branch + " commit=" + commit + ")";
        }
    }
}
