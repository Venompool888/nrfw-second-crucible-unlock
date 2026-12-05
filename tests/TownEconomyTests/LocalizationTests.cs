using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TownEconomy;

internal static class LocalizationTests
{
    internal static void RunAll(Action<bool, string> assert)
    {
        TestRingLocalizationCoverage(assert);
        TestModifierLocalizationCoverage(assert);
        TestLocalizationPolicyHelpers(assert);
        TestLocalizationGuidsUnstripped(assert);
    }

    private static void TestRingLocalizationCoverage(Action<bool, string> assert)
    {
        var specs = RingLocalizationCatalog.RingSpecs;
        var rings = TownEconomyPolicy.UnreleasedRingSpecs;
        assert(specs.Length == rings.Length,
            "RingLocalizationCatalog.RingSpecs count must match UnreleasedRingSpecs (" + rings.Length + ")");

        var byGuid = new Dictionary<long, RingLocalizationSpec>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var nameIds = new HashSet<string>(StringComparer.Ordinal);
        var descIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var s in specs)
        {
            assert(s.ItemGuid > 0, s.Key + " ItemGuid must be positive");
            assert(keys.Add(s.Key), "duplicate ring localization key: " + s.Key);
            assert(byGuid.TryAdd(s.ItemGuid, s), "duplicate ring localization GUID: " + s.ItemGuid);
            assert(!string.IsNullOrWhiteSpace(s.NameId) && nameIds.Add(s.NameId), "NameId must be unique non-empty: " + s.Key);
            assert(!string.IsNullOrWhiteSpace(s.DescriptionId) && descIds.Add(s.DescriptionId), "DescriptionId must be unique non-empty: " + s.Key);

            assert(!RingLocalizationCatalog.IsPlaceholderText(s.NameEn), s.Key + " NameEn must be non-empty/non-placeholder");
            assert(!RingLocalizationCatalog.IsPlaceholderText(s.NameZh), s.Key + " NameZh must be non-empty/non-placeholder");
            assert(!RingLocalizationCatalog.IsPlaceholderText(s.DescriptionEn), s.Key + " DescriptionEn must be non-empty/non-placeholder");
            assert(!RingLocalizationCatalog.IsPlaceholderText(s.DescriptionZh), s.Key + " DescriptionZh must be non-empty/non-placeholder");
            assert(!string.Equals(s.NameEn, s.NameZh, StringComparison.Ordinal), s.Key + " NameZh and NameEn should be distinct");
            assert(!string.Equals(s.DescriptionEn, s.DescriptionZh, StringComparison.Ordinal), s.Key + " DescriptionZh and DescriptionEn should be distinct");

            assert(RingLocalizationCatalog.ResolveRingName(s, false) == s.NameZh, s.Key + " ZH name resolution");
            assert(RingLocalizationCatalog.ResolveRingName(s, true) == s.NameEn, s.Key + " EN name resolution");
            assert(RingLocalizationCatalog.ResolveRingDescription(s, false) == s.DescriptionZh, s.Key + " ZH desc resolution");
            assert(RingLocalizationCatalog.ResolveRingDescription(s, true) == s.DescriptionEn, s.Key + " EN desc resolution");
        }

        // Every unreleased ring/medallion in TownEconomyPolicy must have a matching localization spec.
        foreach (var r in rings)
        {
            assert(byGuid.TryGetValue(r.Guid, out var loc), "missing localization spec for ring " + r.Key + " (" + r.Guid + ")");
            assert(loc.Key == r.Key, "key mismatch for ring GUID " + r.Guid + ": expected " + r.Key + ", got " + loc.Key);
        }

        // Specific regression checks for playtest T-085 items.
        var brittle = byGuid[3169469747012599685L];
        assert(brittle.Key == "brittleRing" && !RingLocalizationCatalog.IsPlaceholderText(brittle.NameZh),
            "brittleRing must define non-empty ZH name");
        var fragile = byGuid[4373770882628519412L];
        assert(fragile.Key == "fragileRebirthMedallion" && fragile.DescriptionZh.Contains("5%", StringComparison.Ordinal),
            "fragileRebirthMedallion ZH description must explain lifesteal/medallion effect");
        var permanent = byGuid[3294361336318856785L];
        assert(permanent.Key == "permanentRebirthMedallion" && permanent.SyncFlavourMsg && permanent.DescriptionZh.Contains("5%", StringComparison.Ordinal),
            "permanentRebirthMedallion must sync flavour text and explain lifesteal/medallion effect");
    }

    private static void TestModifierLocalizationCoverage(Action<bool, string> assert)
    {
        var specs = RingLocalizationCatalog.ModifierSpecs;
        assert(specs.Length >= 2, "expected >= 2 modifier localization specs");

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var guids = new HashSet<long>();
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var m in specs)
        {
            assert(m.ModifierGuid > 0, m.Key + " ModifierGuid must be positive");
            assert(keys.Add(m.Key), "duplicate modifier key: " + m.Key);
            assert(guids.Add(m.ModifierGuid), "duplicate modifier GUID: " + m.ModifierGuid);
            assert(!string.IsNullOrWhiteSpace(m.DescriptionId) && ids.Add(m.DescriptionId), "unique DescriptionId required: " + m.Key);
            assert(!RingLocalizationCatalog.IsPlaceholderText(m.DescriptionEn), m.Key + " DescriptionEn must be non-placeholder");
            assert(!RingLocalizationCatalog.IsPlaceholderText(m.DescriptionZh), m.Key + " DescriptionZh must be non-placeholder");
            assert(m.DescriptionEn.Contains("{0}", StringComparison.Ordinal), m.Key + " DescriptionEn must preserve {0} format token");
            assert(m.DescriptionZh.Contains("{0}", StringComparison.Ordinal), m.Key + " DescriptionZh must preserve {0} format token");
            assert(m.OrderOverrides != null && m.OrderOverrides.Contains(0), m.Key + " OrderOverrides must contain 0");
            assert(RingLocalizationCatalog.ResolveModifierDescription(m, false) == m.DescriptionZh, m.Key + " ZH modifier text");
            assert(RingLocalizationCatalog.ResolveModifierDescription(m, true) == m.DescriptionEn, m.Key + " EN modifier text");
        }

        // rebirthMedallionEnchantModifierA (3192894269604249404) & spawnExplosionOnParryModifierA (1636531165342158226) must both be covered.
        assert(guids.Contains(3192894269604249404L), "rebirthMedallionEnchantModifierA must be covered");
        assert(guids.Contains(1636531165342158226L), "spawnExplosionOnParryModifierA must be covered");
    }

    private static void TestLocalizationPolicyHelpers(Action<bool, string> assert)
    {
        // Placeholder detection (positive & negative cases).
        assert(RingLocalizationCatalog.IsPlaceholderText(null), "null is placeholder");
        assert(RingLocalizationCatalog.IsPlaceholderText(""), "empty is placeholder");
        assert(RingLocalizationCatalog.IsPlaceholderText("   "), "whitespace is placeholder");
        assert(RingLocalizationCatalog.IsPlaceholderText("..."), "ASCII ellipsis is placeholder");
        assert(RingLocalizationCatalog.IsPlaceholderText("…"), "Unicode ellipsis is placeholder");
        assert(RingLocalizationCatalog.IsPlaceholderText("MISSING LOCALIZATION"), "MISSING LOCALIZATION is placeholder");
        assert(RingLocalizationCatalog.IsPlaceholderText("brittleRing (Missing Localization)"), "Missing Localization fallback is placeholder");
        assert(!RingLocalizationCatalog.IsPlaceholderText("重生徽章"), "valid ZH text is not placeholder");
        assert(!RingLocalizationCatalog.IsPlaceholderText("Gain {0} [StatLifesteal] <b>Lifesteal</b>"), "valid modifier text is not placeholder");

        // ShouldPatchMessage gating (positive & negative cases).
        assert(RingLocalizationCatalog.ShouldPatchMessage(null, "Rebirth Medallion", "重生徽章"),
            "null Id must trigger patch");
        assert(RingLocalizationCatalog.ShouldPatchMessage("items.gear.rings.x.Description", "…", "..."),
            "ellipsis description must trigger patch");
        assert(RingLocalizationCatalog.ShouldPatchMessage("items.gear.rings.x.Name", "Ring", ""),
            "empty ZH text must trigger patch");
        assert(RingLocalizationCatalog.ShouldPatchMessage(
                "enchantments.spawnExplosionOnDodged.Description",
                "Deal {0} ... on Damage Dodged",
                "成功闪避伤害时...",
                "enchantments.spawnExplosionOnDodged.Description"),
            "broken vanilla ID override must trigger patch");
        assert(!RingLocalizationCatalog.ShouldPatchMessage(
                "items.gear.rings.permanentRebirthMedallion.Name",
                "Rebirth Medallion",
                "重生徽章"),
            "negative case: complete non-placeholder localized message must NOT be overwritten");
    }

    private static void TestLocalizationGuidsUnstripped(Action<bool, string> assert)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "stripped_guids_22928553.json");
        assert(File.Exists(path), "stripped_guids_22928553.json must exist");
        long[] strippedArr = JsonSerializer.Deserialize<long[]>(File.ReadAllText(path)) ?? Array.Empty<long>();
        var stripped = new HashSet<long>(strippedArr);

        long[] locGuids = RingLocalizationCatalog.AllLocalizationCatalogGuids();
        assert(locGuids.Length >= 10, "expected >= 10 localization catalog GUIDs");
        foreach (long g in locGuids)
        {
            assert(g > 0, "localization GUID must be positive: " + g);
            assert(!stripped.Contains(g), "localization GUID must NOT be in StrippedAssetGuidsSet: " + g);
        }
    }
}
