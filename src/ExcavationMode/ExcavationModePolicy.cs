using System;
using System.IO;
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

    internal static string CheckStartup(ExcavationConfig config, string dataPath, string localLow,
        bool storeExists, bool seeded, bool csvExists)
    {
        if (config == null) return "invalid config";
        if (IsWithin(dataPath, config.OriginalGameRoot)) return "game is in original root";
        if (!IsWithin(dataPath, config.ExpectedGameRoot) || PathsEqual(dataPath, config.ExpectedGameRoot))
            return "game is outside expected root";
        if (IsWithin(config.DataStoreRoot, localLow)) return "datastore is in LocalLow";
        if (!storeExists) return "datastore missing";
        if (!seeded) return "seed marker missing";
        if (!csvExists) return "override CSV missing";
        return null;
    }

    internal static (string State, string Reason) CheckRuntime(string expectedStore, string actualStore, bool? offline)
    {
        bool storeKnown = !string.IsNullOrWhiteSpace(actualStore);
        if (storeKnown && !IsWithin(actualStore, expectedStore)) return ("failed", "datastore mismatch");
        if (offline == false) return ("failed", "game is online");
        return storeKnown && offline == true ? ("ready", "-") : ("pending", "-");
    }
}
