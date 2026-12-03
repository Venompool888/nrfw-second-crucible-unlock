using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Nrfw;

static void Check(bool pass, string description)
{
    if (!pass) throw new Exception(description);
    Console.WriteLine("PASS: " + description);
}

foreach (var (branch, whenTrue, whenFalse, whenUnknown) in new[]
{
    ("main", "public", "public", "public"),
    ("combo/t041-t062", "public", "public", "public"),
    ("combo/20261202-1", "public", "public", "public"),
    ("combo/public-20261202-1", "public", "public", "public"),
    ("combo/excavation-20261202-1", "excavation", "excavation", "excavation"),
    ("excavation", "excavation", "excavation", "excavation"),
    ("excavation/experiment", "excavation", "excavation", "excavation"),
    ("x/T-123-new", "excavation", "excavation", "excavation"),
    ("t/T-001-x", "excavation", "public", "public"),
    ("feature/experiment", "excavation", "public", "unknown"),
    ("HEAD", "excavation", "public", "unknown"),
    ("", "excavation", "public", "unknown"),
    ("unknown", "excavation", "public", "unknown")
})
{
    foreach (var (history, expected) in new (bool?, string)[] { (true, whenTrue), (false, whenFalse), (null, whenUnknown) })
        Check(NrfwBuildInfo.InferLine(branch, history) == expected, $"branch '{branch}', excavation history {history?.ToString() ?? "unknown"} -> {expected}");
}

// The merge-base is not on local main, but is on origin/main.
Check(NrfwBuildInfo.InferLine("t/T-123-current", false) == "public", "origin/main ancestry keeps the ticket public when local main lags");

var metadata = new Dictionary<string, string>
{
    ["GitBranch"] = "t/T-001-x", ["GitCommit"] = "abcdef0", ["GitDirty"] = "false",
    ["BuildTimeUtc"] = "2026-12-02T01:02:03.0000000Z", ["NrfwLine"] = "public"
};
Check(NrfwBuildInfo.FormatBanner("Test Mod", "1.2.3-t001.2", metadata) ==
    "[nrfw-build] plugin=Test Mod version=1.2.3-t001.2 line=public branch=t/T-001-x commit=abcdef0 dirty=false built=2026-12-02T01:02:03.0000000Z", "banner format");
metadata["GitDirty"] = "true";
Check(NrfwBuildInfo.FormatBanner("Test Mod", "1.2.3", metadata).Contains(" dirty=true "), "dirty banner");
metadata["GitDirty"] = "unknown";
Check(NrfwBuildInfo.FormatBanner("Test Mod", "1.2.3", metadata).Contains(" dirty=unknown "), "unknown dirty banner");

foreach (var (name, plugins) in new (string, (string, string)[])[]
{
    ("public only", new[] { ("A", "public"), ("B", "public") }),
    ("excavation only", new[] { ("A", "excavation") }),
    ("missing metadata", new[] { ("A", "public"), ("B", (string)null), ("C", "unknown") })
})
    Check(NrfwBuildInfo.CheckMixedLines(plugins) == (false, ""), name);
var mixed = NrfwBuildInfo.CheckMixedLines(new[] { ("A", "public"), ("B", "excavation"), ("C", (string)null) });
Check(mixed == (true, "[nrfw-build] WARN: mixed public and excavation plugins: A=public, B=excavation, C=unknown"), "mixed lines and warning text");

foreach (var (version, commit, dirty, line, mixedInstall, expected) in new[]
{
    ("0.11.4", "abcdef0", false, "public", false, "NRFW 公开版 0.11.4 · abcdef0"),
    ("0.11.4-t070.1", "abcdef0123456789abcdef0123456789abcdef01", true, "public", true,
        "[混装] NRFW 公开版 0.11.4-t070.1 · abcdef0 · dirty · 测试版"),
    ("0.11.4-combo.t070.1", "unknown", false, "public", false, "NRFW 公开版 0.11.4-combo.t070.1 · unknown · 测试版"),
    ("0.11.4", "abcdef0", true, "excavation", false, "NRFW excavation 0.11.4 · abcdef0 · dirty"),
    ("0.11.4", "", false, "unknown", false, "NRFW unknown 0.11.4 · unknown"),
    ("0.11.4", (string)null, false, "public", true, "[混装] NRFW 公开版 0.11.4 · unknown")
})
    Check(VersionLabel.Format(version, commit, dirty, line, mixedInstall) == expected, $"version label: {expected}");

// Local verification also audits the three built PEs without loading them.
bool noGit = args.Length > 0 && args[0] == "--no-git";
foreach (string path in noGit ? args[1..] : args)
{
    var built = NrfwBuildInfo.ReadPluginMetadata(path);
    string file = Path.GetFileName(path);
    foreach (string key in metadata.Keys)
        Check(built.Metadata.TryGetValue(key, out string value) && !string.IsNullOrWhiteSpace(value), $"{file}: {key}");
    bool sourceMatches = noGit
        ? built.Metadata["GitBranch"] == "unknown" && built.Metadata["GitCommit"] == "unknown" && built.Version.EndsWith("-dev", StringComparison.Ordinal)
        : built.Metadata["GitBranch"] != "HEAD" && Regex.IsMatch(built.Metadata["GitCommit"], "^[0-9a-f]{7,}$");
    Check(sourceMatches &&
        built.Metadata["GitDirty"] is "true" or "false" or "unknown" &&
        DateTime.TryParseExact(built.Metadata["BuildTimeUtc"], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time) &&
        time.Kind == DateTimeKind.Utc, $"{file}: build metadata values");
    Check(!string.IsNullOrEmpty(built.Name) && !string.IsNullOrEmpty(built.Version), $"{file}: plugin name and informational version");
    Console.WriteLine(NrfwBuildInfo.FormatBanner(built.Name, built.Version, built.Metadata));
}
