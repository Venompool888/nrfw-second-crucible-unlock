using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Survival
{
    internal static class BuildGuard
    {
        public const string BuildId = SurvivalPolicy.PublicBuildId;
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;

        // Read-only public build guard (no local file hashing).
        public static void Verify(string modsDirectory, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(modsDirectory))
                throw new InvalidOperationException("Mods directory path is empty.");
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the game directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Missing Steam appmanifest_1371980.acf for build " + BuildId + ".");
            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != BuildId)
                throw new InvalidOperationException("NRFWSurvival requires Steam public build " + BuildId + " (found " + (build.Success ? build.Groups[1].Value : "unknown") + ").");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), ExpectedGameAssemblySize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), ExpectedGlobalMetadataSize);
            log?.Invoke("build guard passed: Steam=" + BuildId + "; core binary sizes match");
        }

        private static void VerifySize(string path, long expected)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file for build " + BuildId + ": " + Path.GetFileName(path));
            long actual = new FileInfo(path).Length;
            if (actual != expected)
                throw new InvalidOperationException("Unexpected size for build " + BuildId + " (" + Path.GetFileName(path) + "): expected=" + expected + " actual=" + actual);
        }
    }
}
