using System;
using System.IO;
using System.Text.RegularExpressions;

namespace CrucibleUnlock
{
    internal static class BuildGuard
    {
        public const string BuildId = "22928553";
        // Read-only guard. Never update these constants automatically for a new build.
        public static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the game directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the Steam library.");
            string manifest = File.ReadAllText(Path.Combine(steamApps, "appmanifest_1371980.acf"));
            Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!build.Success || build.Groups[1].Value != BuildId)
                throw new InvalidOperationException("Runtime unlock requires Steam build " + BuildId + ".");
            VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), 217805824);
            VerifySize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"), 31206504);
            log("[runtime-unlock] build guard passed: Steam=" + BuildId + "; game file sizes match");
        }

        private static void VerifySize(string path, long expected)
        {
            if (new FileInfo(path).Length != expected)
                throw new InvalidOperationException("Unexpected size for build " + BuildId + ": " + Path.GetFileName(path));
        }

        public static void VerifyEnemyDatabase(string modsDirectory)
        {
            string gameRoot=Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game directory.");
            VerifySize(Path.Combine(gameRoot,"NoRestForTheWicked_Data","StreamingAssets","quantumDatabase.bin"), 553621468);
        }
    }
}
