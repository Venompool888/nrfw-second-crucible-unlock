#nullable enable
using System;

namespace NRFWJadeStaff
{
    internal sealed record JadeHookSpec(string Type, string Method, string Return, string[] Args, bool IsDeferred);

    internal static class JadeStaffPolicy
    {
        internal const string PluginName = "NRFW Jade Staff";
        internal const string Version = "0.1.0-t190.1";
        internal const string ExpectedBuildId = "22928553";
        internal const long ExpectedGameAssemblyBytes = 217805824L;
        internal const long ExpectedMetadataBytes = 31206504L;
        internal const long ExpectedQdbBytes = 553621468L;

        // Reserved DynamicExplicit GUID subspace ("T190" = 0x54313930).
        // Disjoint from Necromancy (0x54303135), Weapons (0x54303439), Exotics (0x54303539), and Buckler.
        internal const ulong GuidSubspaceBase = 0x0000543139300000UL;

        internal static long DynamicGuid(int slot, ulong offset) =>
            unchecked((long)((GuidSubspaceBase + (ulong)slot * 0x10UL + offset) | 0xC000000000000000UL));

        internal static long SelectionSeed(int slot, ulong offset) =>
            unchecked((long)((GuidSubspaceBase + (ulong)slot * 0x10UL + offset) | 0x8000000000000000UL));

        internal const string DefaultSkinKey = "classic";
        internal const string EmissiveSkinKey = "emissive";

        // Hook targets registered by JadeStaffMod; audited 1:1 against generated game assemblies
        // and compiled plugin IL by tools/JadeStaffHookAudit.
        internal static readonly JadeHookSpec[] Hooks = Array.Empty<JadeHookSpec>();

        internal static string NormalizeSkinKey(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return DefaultSkinKey;
            return string.Equals(raw.Trim(), EmissiveSkinKey, StringComparison.OrdinalIgnoreCase)
                ? EmissiveSkinKey
                : DefaultSkinKey;
        }
    }
}
