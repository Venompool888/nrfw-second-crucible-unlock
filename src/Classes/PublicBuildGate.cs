using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Classes
{
    // Read-only public 22928553 build gate. Never computes local file hashes and never mutates game files.
    internal static class PublicBuildGate
    {
        internal const string ExpectedBuildId = "22928553";
        internal const long ExpectedGameAssemblySize = 217805824L;
        internal const long ExpectedGlobalMetadataSize = 31206504L;

        internal static bool TryParseSteamBuildId(string manifestText, out string buildId)
        {
            buildId = "";
            if (string.IsNullOrEmpty(manifestText)) return false;
            Match match = Regex.Match(manifestText, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!match.Success) return false;
            buildId = match.Groups[1].Value;
            return true;
        }

        internal static bool IsSupportedBuild(string buildId, long gameAssemblySize, long globalMetadataSize) =>
            string.Equals(buildId, ExpectedBuildId, StringComparison.Ordinal) &&
            gameAssemblySize == ExpectedGameAssemblySize &&
            globalMetadataSize == ExpectedGlobalMetadataSize;

        internal static void Verify(string modsDirectory, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(modsDirectory))
                throw new InvalidOperationException("Cannot resolve Mods directory for build verification.");

            string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
                ?? throw new InvalidOperationException("Cannot resolve game root directory.");
            string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
                ?? throw new InvalidOperationException("Cannot resolve Steam library directory.");

            string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
            if (!File.Exists(manifestPath))
                throw new InvalidOperationException("Steam manifest appmanifest_1371980.acf was not found.");

            string manifestText = File.ReadAllText(manifestPath);
            if (!TryParseSteamBuildId(manifestText, out string buildId) ||
                !string.Equals(buildId, ExpectedBuildId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "NRFWClasses requires public Steam build " + ExpectedBuildId + " (found '" + buildId + "').");
            }

            string gameAssembly = Path.Combine(gameRoot, "GameAssembly.dll");
            string metadata = Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
            long gaSize = File.Exists(gameAssembly) ? new FileInfo(gameAssembly).Length : -1;
            long mdSize = File.Exists(metadata) ? new FileInfo(metadata).Length : -1;

            if (!IsSupportedBuild(buildId, gaSize, mdSize))
            {
                throw new InvalidOperationException(
                    "Game file sizes do not match public build " + ExpectedBuildId +
                    " (GameAssembly=" + gaSize + ", global-metadata=" + mdSize + ").");
            }

            log?.Invoke("build guard passed: Steam=" + ExpectedBuildId + " (read-only size check, no hash)");
        }
    }
}
