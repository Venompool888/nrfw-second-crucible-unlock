using System;
using System.IO;

namespace CrucibleUnlock
{
    internal static partial class BuildGuard
    {
        public static void Verify(string modsDirectory, Action<string> log)
        {
            var result = Check(modsDirectory);
            if (result.Status != BuildGuardStatus.Ok) throw new UnsupportedBuildException(result);
            log("[runtime-unlock] build guard passed: Steam=" + BuildId + "; game file sizes match");
        }

        internal static BuildGuardResult Check(string modsDirectory)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the game directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve the Steam library.");
            string manifest;
            try { manifest = File.ReadAllText(Path.Combine(steamApps, ManifestName)); }
            catch (FileNotFoundException) { manifest = null; }

            return Evaluate(manifest,
                () => new FileInfo(Path.Combine(gameRoot, GameAssemblyName)).Length,
                () => new FileInfo(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", MetadataName)).Length);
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
