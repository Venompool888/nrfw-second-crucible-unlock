#nullable enable
using System;
using System.IO;
using System.Text.RegularExpressions;

namespace NRFWJadeStaff
{
    internal static class JadeStaffBuildGuard
    {
        internal const string BuildId = JadeStaffPolicy.ExpectedBuildId;

        // Read-only guard against Steam public build 22928553. Never calculates file hashes.
        internal static void Verify(string modsDirectory, Action<string>? log)
        {
            if (string.IsNullOrWhiteSpace(modsDirectory))
                throw new InvalidOperationException("Mods directory path is empty.");

            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the game directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the Steam library.");

            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest appmanifest_1371980.acf not found.");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != BuildId)
                throw new InvalidOperationException("NRFWJadeStaff requires Steam public build " + BuildId + ".");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), JadeStaffPolicy.ExpectedGameAssemblyBytes);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                JadeStaffPolicy.ExpectedMetadataBytes);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"),
                JadeStaffPolicy.ExpectedQdbBytes);

            log?.Invoke("build guard passed: Steam=" + BuildId + "; core file sizes match");
        }

        private static void VerifySize(string path, long expected)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file for build " + BuildId + ": " + Path.GetFileName(path));
            long actual = new FileInfo(path).Length;
            if (actual != expected)
                throw new InvalidOperationException("Unexpected size for build " + BuildId + ": " + Path.GetFileName(path) +
                    " (" + actual + " != " + expected + ")");
        }
    }
}
