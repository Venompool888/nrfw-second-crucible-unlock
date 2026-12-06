using System;
using System.Collections.Generic;

namespace Nrfw;

internal static class VersionLabel
{
    internal static string Format(string pluginVersion, string commit, bool dirty, string line, bool mixed, bool unsupportedBuild = false, IReadOnlyList<string> slimmedMods = null)
    {
        if (unsupportedBuild) return $"NRFW 公开版 {pluginVersion} · 版本不符，已停用";

        string shortCommit = string.IsNullOrEmpty(commit) ? "unknown"
            : commit.Length > 7 ? commit[..7] : commit;
        string prefix = mixed ? "[混装] " : "";
        string lineName = line == "public" ? "公开版" : line;
        string dirtySuffix = dirty ? " · dirty" : "";
        string testSuffix = pluginVersion.Contains("-t", StringComparison.Ordinal) ||
            pluginVersion.Contains("-combo", StringComparison.Ordinal) ? " · 测试版" : "";
        string slimSuffix = OnlineSlimmingPolicy.FormatSlimmedBadgeSuffix(slimmedMods);
        return $"{prefix}NRFW {lineName} {pluginVersion} · {shortCommit}{dirtySuffix}{testSuffix}{slimSuffix}";
    }
}
