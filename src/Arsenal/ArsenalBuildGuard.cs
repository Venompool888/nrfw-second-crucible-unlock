using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Arsenal;

// Read-only build gate for Steam public build 22928553.
// Verifies Steam appmanifest buildid and core binary sizes without computing local file hashes.
internal static class ArsenalBuildGuard
{
    private const long ExpectedGameAssemblySize = 217805824L;
    private const long ExpectedGlobalMetadataSize = 31206504L;

    internal static void Verify(string modsDirectory, Action<string> log)
    {
        string gameRoot = Directory.GetParent(Path.GetFullPath(modsDirectory))?.FullName
            ?? throw new InvalidOperationException("Cannot resolve the game directory.");
        string steamApps = Directory.GetParent(gameRoot)?.Parent?.FullName
            ?? throw new InvalidOperationException("Cannot resolve the Steam library directory.");
        string manifestPath = Path.Combine(steamApps, "appmanifest_1371980.acf");
        if (!File.Exists(manifestPath))
        {
            throw new InvalidOperationException("Steam manifest not found: appmanifest_1371980.acf");
        }

        string manifest = File.ReadAllText(manifestPath);
        Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
        if (!build.Success || build.Groups[1].Value != ArsenalCatalog.TargetBuildId)
        {
            throw new InvalidOperationException(
                "NRFWArsenal requires Steam public build " + ArsenalCatalog.TargetBuildId +
                " (found " + (build.Success ? build.Groups[1].Value : "unknown") + ").");
        }

        VerifySize(Path.Combine(gameRoot, "GameAssembly.dll"), ExpectedGameAssemblySize);
        VerifySize(
            Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat"),
            ExpectedGlobalMetadataSize);
        log?.Invoke("build guard passed: Steam=" + ArsenalCatalog.TargetBuildId + "; game binary sizes match");
    }

    private static void VerifySize(string path, long expected)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException("Missing expected game file: " + Path.GetFileName(path));
        }

        long actual = new FileInfo(path).Length;
        if (actual != expected)
        {
            throw new InvalidOperationException(
                "Unexpected size for build " + ArsenalCatalog.TargetBuildId + ": " +
                Path.GetFileName(path) + " (expected " + expected + ", actual " + actual + ")");
        }
    }
}
