using System;
using System.IO;
using System.Text.RegularExpressions;

namespace WorldExtras
{
    internal static class WorldExtrasBuildGuard
    {
        // Read-only public build guard (no file hashing per project convention).
        public static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the game directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the Steam library.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest appmanifest_1371980.acf not found.");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != WorldExtrasPolicy.ExpectedSteamBuildId)
                throw new InvalidOperationException(
                    "NRFWWorldExtras requires Steam build " + WorldExtrasPolicy.ExpectedSteamBuildId +
                    " (found " + (build.Success ? build.Groups[1].Value : "unknown") + ").");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), WorldExtrasPolicy.ExpectedGameAssemblySize);
            VerifySize(
                Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                WorldExtrasPolicy.ExpectedGlobalMetadataSize);

            log("build guard passed: Steam=" + WorldExtrasPolicy.ExpectedSteamBuildId + "; game binary sizes match");
        }

        private static void VerifySize(string path, long expected)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file: " + Path.GetFileName(path));
            long actual = new FileInfo(path).Length;
            if (actual != expected)
                throw new InvalidOperationException(
                    "Unexpected file size for build " + WorldExtrasPolicy.ExpectedSteamBuildId +
                    ": " + Path.GetFileName(path) + " (" + actual + " != " + expected + ")");
        }
    }
}
