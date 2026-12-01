using System;
using System.IO;

namespace PvpArena
{
    /// <summary>
    /// Read-only Steam public build 22928553 gate. Uses manifest buildid and file sizes only; never hashes local files.
    /// </summary>
    internal static class PvpArenaBuildGuard
    {
        public static bool TryVerify(string modsDirectory, out string detail)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(modsDirectory))
                {
                    detail = "Mods directory is empty.";
                    return false;
                }

                string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName;
                if (string.IsNullOrEmpty(gameRoot))
                {
                    detail = "Cannot resolve game root directory.";
                    return false;
                }

                string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName;
                if (string.IsNullOrEmpty(steamApps))
                {
                    detail = "Cannot resolve SteamApps directory.";
                    return false;
                }

                string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
                if (!File.Exists(manifestPath))
                {
                    detail = "Steam manifest missing (expected build " + PvpArenaPolicy.ExpectedSteamBuildId + ").";
                    return false;
                }

                string manifest = File.ReadAllText(manifestPath);
                if (!PvpArenaPolicy.IsExpectedManifestBuild(manifest, out string detectedBuild))
                {
                    detail = "Steam build mismatch: expected=" + PvpArenaPolicy.ExpectedSteamBuildId + ", detected=" + (string.IsNullOrEmpty(detectedBuild) ? "<none>" : detectedBuild);
                    return false;
                }

                string gameAssemblyPath = Path.Combine(gameRoot, "GameAssembly.dll");
                if (!File.Exists(gameAssemblyPath) || new FileInfo(gameAssemblyPath).Length != PvpArenaPolicy.ExpectedGameAssemblySize)
                {
                    long actual = File.Exists(gameAssemblyPath) ? new FileInfo(gameAssemblyPath).Length : -1L;
                    detail = "GameAssembly.dll size mismatch: expected=" + PvpArenaPolicy.ExpectedGameAssemblySize + ", actual=" + actual;
                    return false;
                }

                string metadataPath = Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
                if (!File.Exists(metadataPath) || new FileInfo(metadataPath).Length != PvpArenaPolicy.ExpectedGlobalMetadataSize)
                {
                    long actual = File.Exists(metadataPath) ? new FileInfo(metadataPath).Length : -1L;
                    detail = "global-metadata.dat size mismatch: expected=" + PvpArenaPolicy.ExpectedGlobalMetadataSize + ", actual=" + actual;
                    return false;
                }

                detail = "Steam=" + PvpArenaPolicy.ExpectedSteamBuildId + "; GameAssembly=" + PvpArenaPolicy.ExpectedGameAssemblySize + "B; global-metadata=" + PvpArenaPolicy.ExpectedGlobalMetadataSize + "B";
                return true;
            }
            catch (Exception ex)
            {
                detail = "Build guard exception: " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }
}
