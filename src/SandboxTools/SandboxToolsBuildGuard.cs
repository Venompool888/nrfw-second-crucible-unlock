using System;
using System.IO;

namespace SandboxTools
{
    internal static class SandboxToolsBuildGuard
    {
        // Read-only public build 22928553 guard (path + Steam manifest + file sizes; no local hashing).
        public static void Verify(string modsDirectory, Action<string> log)
        {
            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game directory from Mods path.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");

            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException("Steam manifest not found for build guard.", manifestPath);

            string buildId = SandboxBuildGuardPolicy.ParseSteamBuildId(File.ReadAllText(manifestPath));
            long gameAssemblySize = ReadFileSize(Path.Combine(gameRoot, "GameAssembly.dll"));
            long metadataSize = ReadFileSize(Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"));

            if (!SandboxBuildGuardPolicy.Validate(buildId, gameAssemblySize, metadataSize, out string error))
                throw new InvalidOperationException(error);

            log("build guard passed: Steam=" + buildId + "; GameAssembly=" + gameAssemblySize + "; metadata=" + metadataSize);
        }

        private static long ReadFileSize(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Expected game file missing for build guard.", Path.GetFileName(path));
            return new FileInfo(path).Length;
        }
    }
}
