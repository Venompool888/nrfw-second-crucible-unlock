using System;
using System.IO;
using System.Text.RegularExpressions;

namespace WorldEvents
{
    internal static class WorldEventsBuildGuard
    {
        // Read-only public build 22928553 guard (no local file hashing).
        public static void Verify(string modsDirectory, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(modsDirectory))
                throw new InvalidOperationException("Cannot resolve mods directory.");

            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Missing Steam appmanifest_1371980.acf for build " + WorldEventsPolicy.ExpectedBuildId + ".");

            string manifest = File.ReadAllText(manifestPath);
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != WorldEventsPolicy.ExpectedBuildId)
                throw new InvalidOperationException("NRFWWorldEvents requires Steam public build " + WorldEventsPolicy.ExpectedBuildId + ".");

            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), WorldEventsPolicy.ExpectedGameAssemblySize);
            VerifySize(
                Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
                WorldEventsPolicy.ExpectedGlobalMetadataSize);

            log?.Invoke("[world-events] build guard passed: Steam=" + WorldEventsPolicy.ExpectedBuildId + "; core binary sizes match (no hash)");
        }

        private static void VerifySize(string path, long expectedSize)
        {
            if (!File.Exists(path))
                throw new InvalidOperationException("Missing expected game file for build " + WorldEventsPolicy.ExpectedBuildId + ": " + Path.GetFileName(path));
            long actualSize = new FileInfo(path).Length;
            if (actualSize != expectedSize)
                throw new InvalidOperationException("Unexpected file size for build " + WorldEventsPolicy.ExpectedBuildId + ": " + Path.GetFileName(path) + " (" + actualSize + " != " + expectedSize + ")");
        }
    }
}
