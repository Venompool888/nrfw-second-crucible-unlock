using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TownEconomy;

internal static class RuneIconTests
{
    public static void RunAll(Action<bool, string> assert)
    {
        assert(RuneIconCatalog.ValidateCatalog(out string error), "RuneIconCatalog.ValidateCatalog: " + error);
        assert(RuneIconCatalog.AllSpecs.Length == 18, "expected 18 rune icon specs (11 Shield + 4 *TEMP + 3 Exotics Prototype)");

        var categories = RuneIconCatalog.AllSpecs.GroupBy(s => s.Category).ToDictionary(g => g.Key, g => g.Count());
        assert(categories[RuneIconCategory.Greatshield] == 4, "expected 4 Greatshield icons");
        assert(categories[RuneIconCategory.MediumShield] == 5, "expected 5 MediumShield icons");
        assert(categories[RuneIconCategory.LightShield] == 2, "expected 2 LightShield icons");
        assert(categories[RuneIconCategory.TwoHandedMelee] == 4, "expected 4 TwoHandedMelee (*TEMP) icons");
        assert(categories[RuneIconCategory.PrototypeSpell] == 3, "expected 3 PrototypeSpell icons");

        // All catalog GUIDs (items and actions) are non-stripped, positive, and unique
        var guidList = RuneIconCatalog.AllRuneIconCatalogGuids();
        assert(guidList.Count == RuneIconCatalog.AllSpecs.Length, "AllRuneIconCatalogGuids count mismatch");
        assert(guidList.Distinct().Count() == guidList.Count, "Duplicate GUIDs in AllRuneIconCatalogGuids");

        var actionGuidList = RuneIconCatalog.AllRuneActionIconGuids();
        assert(actionGuidList.Count == RuneIconCatalog.AllSpecs.Length, "AllRuneActionIconGuids count mismatch");
        assert(actionGuidList.Distinct().Count() == actionGuidList.Count, "Duplicate GUIDs in AllRuneActionIconGuids");
        assert(actionGuidList.All(g => g > 0), "All action GUIDs must be positive");
        assert(!guidList.Intersect(actionGuidList).Any(), "Item and Action GUIDs must be disjoint");

        string strippedPath = Path.Combine(AppContext.BaseDirectory, "stripped_guids_22928553.json");
        var stripped = new HashSet<long>(JsonSerializer.Deserialize<long[]>(File.ReadAllText(strippedPath)) ?? Array.Empty<long>());
        foreach (var spec in RuneIconCatalog.AllSpecs)
        {
            assert(!stripped.Contains(spec.RuneGuid), $"RuneIcon spec {spec.Key} GUID {spec.RuneGuid} must not be stripped in build 22928553");
            assert(!stripped.Contains(spec.ActionGuid), $"RuneIcon spec {spec.Key} ActionGuid {spec.ActionGuid} must not be stripped in build 22928553");
        }

        // Lookup positive + negative cases
        assert(RuneIconCatalog.TryGetSpec(4573976572552600279L, out var pushSpec) && pushSpec?.Key == "shield_pushBack", "TryGetSpec shield_pushBack");
        assert(RuneIconCatalog.TryGetSpec(2732087268654029007L, out var protoSpec) && protoSpec?.Category == RuneIconCategory.PrototypeSpell, "TryGetSpec proto_delayedDamageArea");
        assert(!RuneIconCatalog.TryGetSpec(0L, out var zeroSpec) && zeroSpec == null, "TryGetSpec(0) should fail cleanly");
        assert(!RuneIconCatalog.TryGetSpec(-123L, out var negSpec) && negSpec == null, "TryGetSpec(-123) should fail cleanly");

        assert(RuneIconCatalog.TryGetSpecByActionGuid(1856462506922076574L, out var pushActionSpec) && pushActionSpec?.Key == "shield_pushBack", "TryGetSpecByActionGuid shield_pushBack");
        assert(RuneIconCatalog.TryGetSpecByActionGuid(1509863855119400446L, out var throwActionSpec) && throwActionSpec?.Key == "shield_throw", "TryGetSpecByActionGuid shield_throw");
        assert(RuneIconCatalog.TryGetSpecByActionGuid(291517825053101284L, out var protoActionSpec) && protoActionSpec?.Key == "proto_delayedDamageArea", "TryGetSpecByActionGuid proto_delayedDamageArea");
        assert(!RuneIconCatalog.TryGetSpecByActionGuid(0L, out var zeroActionSpec) && zeroActionSpec == null, "TryGetSpecByActionGuid(0) should fail cleanly");
        assert(!RuneIconCatalog.TryGetSpecByActionGuid(-1L, out var negActionSpec) && negActionSpec == null, "TryGetSpecByActionGuid(-1) should fail cleanly");
        assert(!RuneIconCatalog.TryGetSpecByActionGuid(4573976572552600279L, out var itemAsActionSpec) && itemAsActionSpec == null, "TryGetSpecByActionGuid must reject RuneGuid");

        // Regression counterexamples for completion gate: item-only (18, 0) must NOT mark override complete
        assert(!RuneIconCatalog.IsOverrideComplete(18, 0), "item-only completion (18, 0) must NOT be treated as complete");
        assert(!RuneIconCatalog.IsOverrideComplete(0, 18), "action-only completion (0, 18) must NOT be treated as complete");
        assert(!RuneIconCatalog.IsOverrideComplete(18, 17), "partial action completion (18, 17) must NOT be treated as complete");
        assert(RuneIconCatalog.IsOverrideComplete(18, 18), "full item+action completion (18, 18) must be complete");

        // Embedded PNG validation (magic header + 256x256 IHDR dimensions)
        var asm = typeof(RuneIconTests).Assembly;
        byte[] pngMagic = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        foreach (var spec in RuneIconCatalog.AllSpecs)
        {
            using Stream s = asm.GetManifestResourceStream(spec.ResourceName);
            assert(s != null, "Missing embedded PNG resource in test assembly: " + spec.ResourceName);
            byte[] header = new byte[24];
            int read = s!.Read(header, 0, header.Length);
            assert(read == 24, $"Short PNG header for {spec.ResourceName}: {read}");
            assert(header.Take(8).SequenceEqual(pngMagic), $"Invalid PNG magic bytes for {spec.ResourceName}");
            assert(header[12] == (byte)'I' && header[13] == (byte)'H' && header[14] == (byte)'D' && header[15] == (byte)'R',
                $"First PNG chunk must be IHDR for {spec.ResourceName}");

            int width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            int height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            assert(width == 256 && height == 256, $"Expected 256x256 PNG for {spec.ResourceName}, got {width}x{height}");
        }
    }
}
