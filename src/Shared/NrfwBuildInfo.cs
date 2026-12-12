#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Nrfw;

internal static class NrfwBuildInfo
{
    // Keep this rule in sync with Directory.Build.props.
    internal static string InferLine(string branch, bool? hasExcavationHistory)
    {
        if (branch?.StartsWith("combo/excavation-", StringComparison.Ordinal) == true)
            return "excavation";
        if (branch == "main" || branch?.StartsWith("combo/", StringComparison.Ordinal) == true)
            return "public";
        if (branch == "excavation" || branch?.StartsWith("excavation/", StringComparison.Ordinal) == true ||
            branch?.StartsWith("x/", StringComparison.Ordinal) == true)
            return "excavation";
        return hasExcavationHistory switch
        {
            true => "excavation",
            false => "public",
            null => branch?.StartsWith("t/", StringComparison.Ordinal) == true ? "public" : "unknown"
        };
    }

    private static string Value(IReadOnlyDictionary<string, string> metadata, string key) =>
        metadata.TryGetValue(key, out string value) && !string.IsNullOrEmpty(value) ? value : "unknown";

    internal static string FormatBanner(string plugin, string version, IReadOnlyDictionary<string, string> metadata) =>
        $"[nrfw-build] plugin={plugin} version={version} line={Value(metadata, "NrfwLine")} " +
        $"branch={Value(metadata, "GitBranch")} commit={Value(metadata, "GitCommit")} " +
        $"dirty={Value(metadata, "GitDirty")} built={Value(metadata, "BuildTimeUtc")}";

    internal static (bool Mixed, string Warning) CheckMixedLines(IEnumerable<(string Name, string Line)> plugins)
    {
        var entries = plugins.ToArray();
        if (!entries.Any(p => p.Line == "public") || !entries.Any(p => p.Line == "excavation"))
            return (false, "");
        var lines = entries.OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={(string.IsNullOrEmpty(p.Line) ? "unknown" : p.Line)}");
        return (true, "[nrfw-build] WARN: mixed public and excavation plugins: " + string.Join(", ", lines));
    }

    internal static (string Commit, bool Dirty, string Line, bool Mixed) LogStartup(string plugin, Action<string> log, Action<string> warn)
    {
        var assembly = typeof(NrfwBuildInfo).Assembly;
        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value);
        string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        log(FormatBanner(plugin, version, metadata));

        var build = (Commit: Value(metadata, "GitCommit"), Dirty: Value(metadata, "GitDirty") == "true",
            Line: Value(metadata, "NrfwLine"), Mixed: false);
        var plugins = new List<(string, string)> { (plugin, build.Line) };
        string[] files;
        try { files = Directory.GetFiles(Path.GetDirectoryName(assembly.Location), "*.dll"); }
        catch (IOException) { return build; }
        catch (UnauthorizedAccessException) { return build; }
        foreach (string path in files)
        {
            if (string.Equals(path, assembly.Location, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var other = ReadPluginMetadata(path);
                if (other.Name != null || other.Metadata.ContainsKey("NrfwLine"))
                    plugins.Add((other.Name ?? Path.GetFileNameWithoutExtension(path), Value(other.Metadata, "NrfwLine")));
            }
            catch (BadImageFormatException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        var mixed = CheckMixedLines(plugins);
        if (mixed.Mixed) warn(mixed.Warning);
        build.Mixed = mixed.Mixed;
        return build;
    }

    internal static (string Name, string Version, Dictionary<string, string> Metadata) ReadPluginMetadata(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        string plugin = null, version = null;
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) return (plugin, version, values);
        var reader = pe.GetMetadataReader();
        if (!reader.IsAssembly) return (plugin, version, values);
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (parent.Kind != HandleKind.TypeReference) continue;
            var type = reader.GetTypeReference((TypeReferenceHandle)parent);
            string ns = reader.GetString(type.Namespace);
            string name = reader.GetString(type.Name);
            if (ns != "System.Reflection" && ns != "MelonLoader") continue;
            var blob = reader.GetBlobReader(attribute.Value);
            if (blob.ReadUInt16() != 1) continue;
            if (ns == "System.Reflection" && name == "AssemblyMetadataAttribute")
            {
                values[blob.ReadSerializedString()] = blob.ReadSerializedString();
            }
            else if (ns == "System.Reflection" && name == "AssemblyInformationalVersionAttribute")
            {
                version = blob.ReadSerializedString();
            }
            else if (ns == "MelonLoader" && name == "MelonInfoAttribute")
            {
                blob.ReadSerializedString(); // Melon type
                string displayName = blob.ReadSerializedString();
                blob.ReadSerializedString(); // Melon version
                if (blob.ReadSerializedString() == "NRFW research") plugin = displayName;
            }
        }
        return (plugin, version, values);
    }
}
