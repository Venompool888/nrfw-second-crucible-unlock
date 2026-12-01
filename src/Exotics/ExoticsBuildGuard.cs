using System;
using System.IO;
using System.Text.RegularExpressions;

namespace NRFWExotics
{
    // Read-only build gate for Steam public build 22928553.
    // Verifies Steam appmanifest buildid and expected binary/QDB file sizes without computing file hashes.
    internal static class ExoticsBuildGuard
    {
        internal static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game root directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest not found for build " + ExoticsPolicy.ExpectedBuildId + ".");

            string manifest = File.ReadAllText(manifestPath);
            Match match = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!match.Success || match.Groups[1].Value != ExoticsPolicy.ExpectedBuildId)
                throw new InvalidOperationException("NRFWExotics requires Steam build " + ExoticsPolicy.ExpectedBuildId + ".");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), ExoticsPolicy.ExpectedGameAssemblyBytes);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), ExoticsPolicy.ExpectedMetadataBytes);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"), ExoticsPolicy.ExpectedQdbBytes);
            log("build guard passed: Steam=" + ExoticsPolicy.ExpectedBuildId + "; binary and QDB sizes match");
        }

        private static void VerifySize(string path, long expected)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != expected)
                throw new InvalidOperationException("Unexpected file size for build " + ExoticsPolicy.ExpectedBuildId + ": " + Path.GetFileName(path));
        }
    }
}
