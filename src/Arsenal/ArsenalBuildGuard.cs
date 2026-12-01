using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Arsenal
{
    // Read-only build gate for public build 22928553. Checks Steam manifest buildid and expected file sizes (no hashes).
    internal static class ArsenalBuildGuard
    {
        internal const string BuildId = ArsenalCatalog.TargetBuildId;
        internal const long GameAssemblySize = 217805824L;
        internal const long GlobalMetadataSize = 31206504L;
        internal const long QuantumDatabaseSize = 553621468L;

        internal static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game root directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");
            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest not found for build " + BuildId + ".");
            string manifest = File.ReadAllText(manifestPath);
            Match match = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!match.Success || match.Groups[1].Value != BuildId)
                throw new InvalidOperationException("NRFWArsenal requires Steam build " + BuildId + ".");
            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), GameAssemblySize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), GlobalMetadataSize);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "StreamingAssets", "quantumDatabase.bin"), QuantumDatabaseSize);
            log("build guard passed: Steam=" + BuildId + "; game binary and QDB sizes match");
        }

        private static void VerifySize(string path, long expected)
        {
            if (!File.Exists(path) || new FileInfo(path).Length != expected)
                throw new InvalidOperationException("Unexpected file size for build " + BuildId + ": " + Path.GetFileName(path));
        }
    }
}
