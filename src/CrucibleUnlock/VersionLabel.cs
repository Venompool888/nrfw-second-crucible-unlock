using System;

namespace Nrfw;

internal static class VersionLabel
{
    internal static string Format(string pluginVersion, string commit, bool dirty, string line, bool mixed)
    {
        string shortCommit = string.IsNullOrEmpty(commit) ? "unknown"
            : commit.Length > 7 ? commit[..7] : commit;
        string prefix = mixed ? "[混装] " : "";
        string lineName = line == "public" ? "公开版" : line;
        string dirtySuffix = dirty ? " · dirty" : "";
        string testSuffix = pluginVersion.Contains("-t", StringComparison.Ordinal) ||
            pluginVersion.Contains("-combo", StringComparison.Ordinal) ? " · 测试版" : "";
        return $"{prefix}NRFW {lineName} {pluginVersion} · {shortCommit}{dirtySuffix}{testSuffix}";
    }
}
