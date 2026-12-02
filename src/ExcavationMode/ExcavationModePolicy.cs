using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ExcavationMode;

internal sealed record ExcavationConfig(string DataStoreRoot, string ExpectedGameRoot, string OriginalGameRoot);

internal static class ExcavationModePolicy
{
    internal static ExcavationConfig ParseConfig(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("configVersion", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int value) || value != 1)
                return null;

            string dataStoreRoot = ReadPath(root, "dataStoreRoot");
            string expectedGameRoot = ReadPath(root, "expectedGameRoot");
            string originalGameRoot = ReadPath(root, "originalGameRoot");
            if (dataStoreRoot == null || expectedGameRoot == null || originalGameRoot == null ||
                PathsEqual(expectedGameRoot, originalGameRoot)) return null;

            return new ExcavationConfig(dataStoreRoot, expectedGameRoot, originalGameRoot);
        }
        catch (JsonException) { return null; }
        catch (ArgumentException) { return null; }
    }

    private static string ReadPath(JsonElement root, string field) =>
        root.TryGetProperty(field, out var property) && property.ValueKind == JsonValueKind.String
            ? NormalizePath(property.GetString()) : null;

    internal static string NormalizePath(string path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : null;

    internal static bool PathsEqual(string left, string right) =>
        NormalizePath(left) is string normalized &&
        string.Equals(normalized, NormalizePath(right), StringComparison.OrdinalIgnoreCase);

    internal static bool IsWithin(string path, string root)
    {
        path = NormalizePath(path);
        root = NormalizePath(root);
        if (path == null || root == null) return false;
        if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
        if (!Path.EndsInDirectorySeparator(root)) root += Path.DirectorySeparatorChar;
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    internal static string CheckStartupPaths(ExcavationConfig config, string dataPath, string localLow)
    {
        if (config == null) return "invalid config";
        if (IsWithin(dataPath, config.OriginalGameRoot)) return "game is in original root";
        if (!IsWithin(dataPath, config.ExpectedGameRoot) || PathsEqual(dataPath, config.ExpectedGameRoot))
            return "game is outside expected root";
        if (IsWithin(config.DataStoreRoot, localLow)) return "datastore is in LocalLow";
        return null;
    }

    internal static string CheckStartupFiles(bool storeExists, bool seeded, bool csvExists, bool hasReparsePoint = false)
    {
        if (!storeExists) return "datastore missing";
        if (hasReparsePoint) return "datastore contains a reparse point";
        if (!seeded) return "seed marker missing";
        if (!csvExists) return "override CSV missing";
        return null;
    }

    internal static string CheckOverrideCsv(string text, string expectedStore, string dataPath)
    {
        using var reader = new StringReader(text);
        if (reader.ReadLine() != "Path,Configuration,Override")
            return "override CSV header must be Path,Configuration,Override";

        string gamePath = dataPath.Replace('\\', '/') + "/";
        bool hasStore = false, hasOffline = false;
        try
        {
            while (reader.Peek() >= 0)
            {
                if (reader.Peek() is '\r' or '\n' or '#')
                {
                    reader.ReadLine();
                    continue;
                }
                string scope = ReadCsvField(reader);
                if (scope.StartsWith('#'))
                {
                    reader.ReadLine();
                    continue;
                }
                if (reader.Read() != ',') return "override CSV row must contain three columns";
                string key = ReadCsvField(reader);
                if (reader.Read() != ',') return "override CSV row must contain three columns";
                string value = ReadCsvField(reader);
                int end = reader.Read();
                if (end == '\r' && reader.Peek() == '\n') reader.Read();
                if (end is not (-1 or '\r' or '\n')) return "override CSV row must contain three columns";

                if (!gamePath.StartsWith(scope.Replace('\\', '/'), StringComparison.Ordinal)) continue;
                switch (key)
                {
                    case "DataStorePath":
                        if (!PathsEqual(value, expectedStore)) return "override CSV DataStorePath mismatch";
                        hasStore = true;
                        break;
                    case "ForceOfflineMode":
                        if (!bool.TryParse(value, out bool offline) || !offline)
                            return "override CSV ForceOfflineMode must be true";
                        hasOffline = true;
                        break;
                }
            }
        }
        catch (FormatException) { return "override CSV invalid quoting"; }
        catch (ArgumentException) { return "override CSV invalid DataStorePath"; }

        if (!hasStore) return "override CSV missing DataStorePath";
        return hasOffline ? null : "override CSV missing ForceOfflineMode";
    }

    private static string ReadCsvField(StringReader reader)
    {
        var field = new StringBuilder();
        if (reader.Peek() != '"')
        {
            while (reader.Peek() is not (-1 or ',' or '\r' or '\n'))
            {
                int c = reader.Read();
                if (c == '"') throw new FormatException();
                field.Append((char)c);
            }
            return field.ToString();
        }

        reader.Read();
        while (reader.Read() is int c && c != -1)
        {
            if (c == '"')
            {
                int next = reader.Peek();
                if (next is -1 or ',' or '\r' or '\n') return field.ToString();
                if (next != '"') throw new FormatException();
                reader.Read();
            }
            field.Append((char)c);
        }
        throw new FormatException();
    }

    internal static bool? CheckStore(string expectedStore, string actualStore, bool hasReparsePoint) =>
        string.IsNullOrWhiteSpace(actualStore) ? null : !hasReparsePoint && IsWithin(actualStore, expectedStore);

    internal static (string State, string Reason) CheckRuntime(string expectedStore, string actualStore, bool? offline,
        bool hasReparsePoint = false)
    {
        if (hasReparsePoint) return ("failed", "datastore contains a reparse point");
        bool? storeMatches = CheckStore(expectedStore, actualStore, false);
        if (storeMatches == false) return ("failed", "datastore mismatch");
        if (offline == false) return ("failed", "game is online");
        return storeMatches == true && offline == true ? ("ready", "-") : ("pending", "-");
    }
}

internal sealed class ExcavationRuntimeChecks
{
    private long? _firstActiveViewFrame;
    private bool _wasInitialized;
    private long? _missingDirectorySince;
    private int _consecutiveExceptions;

    internal void ObserveViewFrame(long now) => _firstActiveViewFrame ??= now;

    internal bool RecordException() => ++_consecutiveExceptions >= 5;

    internal (string State, string Reason) Check(long now, bool initialized, string expectedStore,
        string actualStore, bool? offline, bool hasReparsePoint)
    {
        var decision = ExcavationModePolicy.CheckRuntime(expectedStore, actualStore, offline, hasReparsePoint);
        _consecutiveExceptions = 0;
        _wasInitialized |= initialized;
        if (decision.State != "pending")
        {
            _missingDirectorySince = null;
            return decision;
        }

        if (!_wasInitialized)
            return _firstActiveViewFrame is long first && now - first >= 600_000 ? ("failed", "timeout") : decision;
        if (!string.IsNullOrWhiteSpace(actualStore)) _missingDirectorySince = null;
        else
        {
            _missingDirectorySince ??= now;
            if (now - _missingDirectorySince.Value >= 300_000) return ("failed", "timeout");
        }
        return decision;
    }
}
