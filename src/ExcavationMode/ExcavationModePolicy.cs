using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ExcavationMode;

internal sealed record ExcavationConfig(string DataStoreRoot, string ExpectedGameRoot, string OriginalGameRoot);

// T-074: where the in-game version label is drawn. Pure numbers so the layout is testable without Unity.
internal readonly record struct LabelLayout(float Scale, int FontSize, float X, float Y, float Width, float Height, float Padding);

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

    // ---- T-074: poll cadence -------------------------------------------------------------------------------------------
    // A session that dies during world load lives well under a second, so "pending" is polled fast enough to observe it.
    // "ready" keeps the T-068 cadence. "failed" (or anything else) is terminal and is not polled.
    internal const int PendingPollMs = 250;
    internal const int ReadyPollMs = 2000;
    internal const int StoreRecheckMs = 2000; // filesystem checks (Directory.Exists, reparse points) stay at this cadence

    internal static int PollIntervalMs(string state) => state switch
    {
        "pending" => PendingPollMs,
        "ready" => ReadyPollMs,
        _ => 0,
    };

    // ---- T-074: version label layout -----------------------------------------------------------------------------------
    // The T-068 label was a fixed 12 px font in a 380x20 px strip, which is close to invisible on a 3840x2160 display.
    internal const float LabelReferenceHeight = 1080f;
    internal const float LabelMinScale = 1f;
    internal const float LabelMaxScale = 3f;
    internal const int LabelBaseFontSize = 13;
    internal const float LabelBaseHeight = 22f;

    internal static float LabelScale(int screenHeight) =>
        Math.Clamp(screenHeight / LabelReferenceHeight, LabelMinScale, LabelMaxScale);

    // Deliberately generous: CJK and symbol glyphs count as a full em, everything else as 0.62 em, plus 8% slack.
    internal static float EstimateTextWidth(string text, int fontSize)
    {
        if (string.IsNullOrEmpty(text) || fontSize <= 0) return 0f;
        float em = 0f;
        foreach (char c in text)
        {
            if (c == '\r' || c == '\n') continue;
            em += c == ' ' ? 0.35f : c >= 0x2000 ? 1f : 0.62f;
        }
        return em * fontSize * 1.08f;
    }

    internal static LabelLayout ComputeLabelLayout(int screenWidth, int screenHeight, string text)
    {
        float scale = LabelScale(screenHeight);
        int fontSize = (int)MathF.Round(LabelBaseFontSize * scale);
        float height = MathF.Round(LabelBaseHeight * scale);
        float padding = MathF.Round(6f * scale);
        float margin = MathF.Round(8f * scale);
        float maxWidth = Math.Max(0f, screenWidth - 20f);
        float width = Math.Min(maxWidth, MathF.Ceiling(EstimateTextWidth(text, fontSize) + 2f * padding));
        float x = Math.Max(0f, Math.Min(margin, screenWidth - width - 10f));
        float y = Math.Max(0f, screenHeight - height - margin);
        return new LabelLayout(scale, fontSize, x, y, width, height, padding);
    }
}

internal sealed class ExcavationRuntimeChecks
{
    private long? _firstActiveViewFrame;
    private bool _wasInitialized;
    private long? _missingDirectorySince;
    private int _consecutiveExceptions;
    private long? _firstException;

    // T-074: five in a row AND eight seconds. At the 2000 ms "ready" cadence this is the T-068 rule unchanged (the fifth
    // consecutive failure arrives 8 s after the first); at the 250 ms "pending" cadence it no longer trips after 1.25 s.
    internal const int ExceptionLimit = 5;
    internal const long ExceptionWindowMs = 8000;

    internal void ObserveViewFrame(long now) => _firstActiveViewFrame ??= now;

    internal bool RecordException(long now)
    {
        _firstException ??= now;
        return ++_consecutiveExceptions >= ExceptionLimit && now - _firstException.Value >= ExceptionWindowMs;
    }

    // T-074: reading the Quantum session throws while a session is being created or torn down (GetQtnSession dereferences
    // ViewFrame state that is null then). That means "offline unknown", not a broken mode: it must not count toward the
    // exception rule above, which unloads every overlay.
    internal bool? ReadOffline(Func<bool?> read, out Exception error)
    {
        error = null;
        try { return read?.Invoke(); }
        catch (Exception e)
        {
            error = e;
            return null;
        }
    }

    internal (string State, string Reason) Check(long now, bool initialized, string expectedStore,
        string actualStore, bool? offline, bool hasReparsePoint)
    {
        var decision = ExcavationModePolicy.CheckRuntime(expectedStore, actualStore, offline, hasReparsePoint);
        _consecutiveExceptions = 0;
        _firstException = null;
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
