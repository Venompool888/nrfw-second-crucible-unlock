using System;
using System.IO;
using System.Text.RegularExpressions;

namespace TestRoom
{
    internal sealed class BuildMismatchException : InvalidOperationException
    {
        public BuildMismatchException(string message) : base(message) { }
    }

    internal static class TestRoomBuildGuard
    {
        public static void Verify(string assemblyDir, bool strict, Action<string> log, Action<string> warn)
        {
            if (string.IsNullOrWhiteSpace(assemblyDir))
            {
                string msg = "[build-guard] plugin base directory unavailable";
                if (strict) throw new InvalidOperationException(msg);
                warn?.Invoke(msg);
                return;
            }

            try
            {
                string gameRoot = Path.GetFullPath(Path.Combine(assemblyDir, ".."));
                string gaPath = Path.Combine(gameRoot, "GameAssembly.dll");
                string metaPath = Path.Combine(gameRoot, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata", "global-metadata.dat");

                bool hasGa = File.Exists(gaPath);
                bool hasMeta = File.Exists(metaPath);

                // Iron Rule compliance: check existence, byte length, and read-only Steam manifest buildid; NEVER compute file hashes.
                long gaBytes = hasGa ? new FileInfo(gaPath).Length : -1L;
                long metaBytes = hasMeta ? new FileInfo(metaPath).Length : -1L;
                string actualBuildId = TryReadSteamBuildId(gameRoot);

                log?.Invoke(
                    "[build-guard] expectedBuild=" + TestRoomCatalog.ExpectedSteamBuildId +
                    " actualBuild=" + (actualBuildId ?? "unavailable") +
                    " strict=" + strict +
                    " gameAssemblyExists=" + hasGa +
                    " gameAssemblyBytes=" + gaBytes +
                    " metadataExists=" + hasMeta +
                    " metadataBytes=" + metaBytes);

                if (string.IsNullOrEmpty(actualBuildId))
                {
                    string missingManifest = "Steam appmanifest_1371980.acf missing or unreadable buildid near " + gameRoot;
                    if (strict) throw new InvalidOperationException(missingManifest);
                    warn?.Invoke("[build-guard] " + missingManifest);
                }
                else if (!string.Equals(actualBuildId, TestRoomCatalog.ExpectedSteamBuildId, StringComparison.Ordinal))
                {
                    string mismatch = $"Steam build mismatch: expected {TestRoomCatalog.ExpectedSteamBuildId}, found {actualBuildId}. Refusing unsafe raw-offset hooks.";
                    throw new BuildMismatchException(mismatch);
                }

                if (strict && (!hasGa || !hasMeta || gaBytes <= 0 || metaBytes <= 0))
                {
                    throw new InvalidOperationException(
                        "Build guard failed in strict mode: GameAssembly.dll or global-metadata.dat missing/empty under " + gameRoot);
                }
            }
            catch (BuildMismatchException)
            {
                // R4-P1-07: Known unsupported builds ALWAYS fail closed regardless of strict flag.
                throw;
            }
            catch (Exception e)
            {
                if (strict) throw;
                warn?.Invoke("[build-guard] non-strict check warning: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static string TryReadSteamBuildId(string gameRoot)
        {
            try
            {
                // <steamapps>/common/NoRestForTheWicked -> <steamapps>/appmanifest_1371980.acf
                DirectoryInfo dir = new DirectoryInfo(gameRoot);
                for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
                {
                    string manifest = Path.Combine(dir.FullName, "appmanifest_1371980.acf");
                    if (File.Exists(manifest))
                    {
                        string text = File.ReadAllText(manifest);
                        var m = Regex.Match(text, "\"buildid\"\\s+\"(\\d+)\"");
                        if (m.Success) return m.Groups[1].Value;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
