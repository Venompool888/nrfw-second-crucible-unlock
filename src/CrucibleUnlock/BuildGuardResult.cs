using System;
using System.Text.RegularExpressions;

namespace CrucibleUnlock;

internal enum BuildGuardStatus { Ok, WrongBuild, ManifestMissing, FileSizeMismatch }

internal readonly record struct BuildGuardResult(BuildGuardStatus Status, string FoundBuild = null, string File = null);

internal static partial class BuildGuard
{
    public const string BuildId = "22928553";
    private const string ManifestName = "appmanifest_1371980.acf";
    private const string GameAssemblyName = "GameAssembly.dll";
    private const string MetadataName = "global-metadata.dat";

    // Read-only guard. Never update these constants automatically for a new build.
    internal static BuildGuardResult Evaluate(string manifest, Func<long> gameAssemblySize, Func<long> metadataSize)
    {
        if (manifest == null) return new(BuildGuardStatus.ManifestMissing);
        Match build = Regex.Match(manifest, "\"buildid\"\\s+\"([0-9]+)\"");
        string found = build.Success ? build.Groups[1].Value : null;
        if (found != BuildId) return new(BuildGuardStatus.WrongBuild, found);
        if (gameAssemblySize() != 217805824) return new(BuildGuardStatus.FileSizeMismatch, found, GameAssemblyName);
        if (metadataSize() != 31206504) return new(BuildGuardStatus.FileSizeMismatch, found, MetadataName);
        return new(BuildGuardStatus.Ok, found);
    }

    internal static string FormatFailure(BuildGuardResult result)
    {
        var (zh, en) = result.Status switch
        {
            BuildGuardStatus.WrongBuild when result.FoundBuild != null =>
                ($"检测到 Build {result.FoundBuild}", $"detected Build {result.FoundBuild}"),
            BuildGuardStatus.WrongBuild => ("未能读取 Build 号", "could not read the Build ID"),
            BuildGuardStatus.ManifestMissing => ($"找不到 {ManifestName}", $"{ManifestName} is missing"),
            BuildGuardStatus.FileSizeMismatch =>
                ($"检测到 Build {result.FoundBuild}，但 {result.File} 大小不符",
                 $"detected Build {result.FoundBuild}, but {result.File} has an unexpected size"),
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        };
        return $"[build-guard] 需要 Steam Build {BuildId}；{zh}。本 mod 已停用，游戏照常运行。支持的版本见 README。 | " +
            $"Requires Steam Build {BuildId}; {en}. This mod is disabled; the game will continue to run normally. See README for supported versions.";
    }
}

internal sealed class UnsupportedBuildException : Exception
{
    internal BuildGuardResult Result { get; }

    internal UnsupportedBuildException(BuildGuardResult result) : base(BuildGuard.FormatFailure(result)) => Result = result;
}
