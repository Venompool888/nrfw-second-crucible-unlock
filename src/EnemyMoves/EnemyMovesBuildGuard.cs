using System;
using System.IO;
using System.Text.RegularExpressions;

namespace EnemyMoves
{
    /// <summary>
    /// Read-only build gate for Steam public build 22928553.
    /// Verifies Steam appmanifest buildid and offline game file sizes without computing local file hashes.
    /// </summary>
    internal static class EnemyMovesBuildGuard
    {
        internal static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game directory from Mods path.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest not found: appmanifest_1371980.acf");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != EnemyMovesPolicy.TargetBuildId)
                throw new InvalidOperationException("NRFWEnemyMoves requires Steam public build " + EnemyMovesPolicy.TargetBuildId +
                    " (found " + (build.Success ? build.Groups[1].Value : "unknown") + ").");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), EnemyMovesPolicy.ExpectedGameAssemblySize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                EnemyMovesPolicy.ExpectedGlobalMetadataSize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"),
                EnemyMovesPolicy.ExpectedQuantumDatabaseSize);

            log?.Invoke("build guard passed: Steam=" + EnemyMovesPolicy.TargetBuildId + "; offline file sizes match");
        }

        private static void VerifySize(string path, long expectedSize)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file: " + Path.GetFileName(path));
            long actual = new FileInfo(path).Length;
            if (actual != expectedSize)
                throw new InvalidOperationException("Unexpected file size for build " + EnemyMovesPolicy.TargetBuildId +
                    ": " + Path.GetFileName(path) + " (" + actual + " != " + expectedSize + ")");
        }
    }
}
