using System;
using System.IO;
using System.Text.RegularExpressions;

namespace BountiesWillem
{
    // Read-only Steam public build 22928553 version gate. Never computes local file hashes.
    internal static class BuildGuard
    {
        public static void Verify(string modsDirectory, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(modsDirectory))
                throw new InvalidOperationException("Cannot resolve Mods directory.");

            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game root directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest appmanifest_1371980.acf not found.");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != BountiesWillemPolicy.TargetBuildId)
                throw new InvalidOperationException(
                    "NRFWBountiesWillem requires Steam public build " + BountiesWillemPolicy.TargetBuildId + ".");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), BountiesWillemPolicy.ExpectedGameAssemblyBytes);
            VerifySize(
                Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                BountiesWillemPolicy.ExpectedGlobalMetadataBytes);
            VerifySize(
                Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"),
                BountiesWillemPolicy.ExpectedQuantumDatabaseBytes);

            log?.Invoke("build guard passed: Steam=" + BountiesWillemPolicy.TargetBuildId + "; sizes verified (no hash)");
        }

        private static void VerifySize(string path, long expectedBytes)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file for build " + BountiesWillemPolicy.TargetBuildId + ": " + Path.GetFileName(path));
            long actual = new FileInfo(path).Length;
            if (actual != expectedBytes)
                throw new InvalidOperationException(
                    "Unexpected file size for build " + BountiesWillemPolicy.TargetBuildId + ": " + Path.GetFileName(path) +
                    " (expected " + expectedBytes + ", got " + actual + ")");
        }
    }
}
