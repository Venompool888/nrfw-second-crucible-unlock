using System;
using System.IO;
using System.Text.RegularExpressions;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Read-only build gate for Steam public build 22928553.
    /// Verifies Steam manifest buildid and offline game file sizes without computing file hashes.
    /// </summary>
    internal static class WingedMotherBuildGuard
    {
        public static void Verify(string modsDirectory, Action<string> log)
        {
            string normalizedMods = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modsDirectory));
            string gameRoot = Directory.GetParent(normalizedMods)?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game directory from Mods path.");
            gameRoot = Path.TrimEndingDirectorySeparator(gameRoot);
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest appmanifest_1371980.acf not found.");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != WingedMotherCatalog.ExpectedBuildId)
                throw new InvalidOperationException("NRFWWingedMother requires Steam public build " + WingedMotherCatalog.ExpectedBuildId + ".");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), WingedMotherCatalog.ExpectedGameAssemblySize);
            VerifySize(
                Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                WingedMotherCatalog.ExpectedGlobalMetadataSize);
            VerifySize(
                Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"),
                WingedMotherCatalog.ExpectedQuantumDatabaseSize);

            log?.Invoke("build guard passed: Steam=" + WingedMotherCatalog.ExpectedBuildId + "; offline file sizes match");
        }

        private static void VerifySize(string path, long expectedSize)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file: " + Path.GetFileName(path));
            long actual = new FileInfo(path).Length;
            if (actual != expectedSize)
                throw new InvalidOperationException("Unexpected file size for build " + WingedMotherCatalog.ExpectedBuildId +
                    ": " + Path.GetFileName(path) + " (" + actual + " != " + expectedSize + ")");
        }
    }
}
