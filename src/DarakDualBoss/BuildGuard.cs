using System;
using System.IO;
using System.Text.RegularExpressions;

namespace DarakDualBoss
{
    /// <summary>
    /// Read-only build gate for Steam public build 22928553.
    /// Verifies Steam manifest buildid and offline game file sizes without computing hashes.
    /// </summary>
    internal static class BuildGuard
    {
        public static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game directory from Mods path.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest appmanifest_1371980.acf not found.");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != DarakDualBossPolicy.ExpectedSteamBuildId)
                throw new InvalidOperationException("NRFWDarakDualBoss requires Steam public build " + DarakDualBossPolicy.ExpectedSteamBuildId + ".");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), DarakDualBossPolicy.ExpectedGameAssemblySize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                DarakDualBossPolicy.ExpectedGlobalMetadataSize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"),
                DarakDualBossPolicy.ExpectedQuantumDatabaseSize);

            log?.Invoke("build guard passed: Steam=" + DarakDualBossPolicy.ExpectedSteamBuildId + "; offline file sizes match");
        }

        private static void VerifySize(string path, long expectedSize)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file: " + Path.GetFileName(path));
            long actual = new FileInfo(path).Length;
            if (actual != expectedSize)
                throw new InvalidOperationException("Unexpected file size for build " + DarakDualBossPolicy.ExpectedSteamBuildId +
                    ": " + Path.GetFileName(path) + " (" + actual + " != " + expectedSize + ")");
        }
    }
}
