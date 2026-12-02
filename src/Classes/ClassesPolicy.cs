using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Classes
{
    internal sealed record HookSpec(string Type, string Method, string Return, string[] Args);

    internal readonly record struct StatClamp(double Min, double Max, int DefaultModType);

    internal readonly record struct StatEffectSpec(int StatType, int ModificationType, double PerRankValue, string LabelZh);

    internal readonly record struct ResolvedStatEffect(int StatType, int ModificationType, double Value, long FpRaw, string LabelZh);

    internal sealed class ActiveBuildSnapshot
    {
        internal static readonly ActiveBuildSnapshot Empty = new(0, "", "", 0, new[] { 0, 0, 0 }, Array.Empty<ResolvedStatEffect>());

        internal int ClassEnumId { get; }
        internal string ClassNameEn { get; }
        internal string ClassNameZh { get; }
        internal int AvailablePoints { get; }
        private readonly int[] _ranks;
        private readonly ResolvedStatEffect[] _effects;
        internal ReadOnlySpan<int> TraitRanks => _ranks;
        internal ReadOnlySpan<ResolvedStatEffect> Effects => _effects;

        internal ActiveBuildSnapshot(int classEnumId, string classNameEn, string classNameZh,
            int availablePoints, int[] traitRanks, ResolvedStatEffect[] effects)
        {
            ClassEnumId = classEnumId;
            ClassNameEn = classNameEn ?? "";
            ClassNameZh = classNameZh ?? "";
            AvailablePoints = availablePoints;
            _ranks = traitRanks == null ? new int[3] : (int[])traitRanks.Clone();
            _effects = effects == null ? Array.Empty<ResolvedStatEffect>() : (ResolvedStatEffect[])effects.Clone();
        }

        internal bool HasActiveEffects => ClassEnumId > 0 && Effects.Length > 0;
    }

    internal sealed class CharacterClassProfile
    {
        [JsonPropertyName("selected_class_id")]
        public int SelectedClassId { get; set; }

        [JsonPropertyName("trait_ranks")]
        public int[] TraitRanks { get; set; } = new[] { 0, 0, 0 };

        [JsonPropertyName("saved_builds")]
        public Dictionary<string, int[]> SavedBuilds { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed class ProfileStore
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; set; } = 1;

        [JsonPropertyName("profiles")]
        public Dictionary<string, CharacterClassProfile> Profiles { get; set; } = new(StringComparer.Ordinal);
    }

    // Pure edge detector for Ctrl+F6 with Win32 window focus gating and modifier isolation.
    internal struct ComboKeyState
    {
        private bool _wasComboPressed;
        private bool _waitForRelease;

        internal bool Update(bool windowFocused, bool ctrlDown, bool triggerKeyDown, bool altDown, bool shiftDown)
        {
            if (!windowFocused)
            {
                _wasComboPressed = false;
                _waitForRelease = true;
                return false;
            }

            if (_waitForRelease)
            {
                if (!triggerKeyDown || !ctrlDown) _waitForRelease = false;
                return false;
            }
            bool comboNow = ctrlDown && triggerKeyDown && !altDown && !shiftDown;
            bool fired = comboNow && !_wasComboPressed;
            _wasComboPressed = comboNow;
            return fired;
        }

        internal void Reset() => _wasComboPressed = false;
    }

    // Pure logic, balance clamps, persistence, and verified hook metadata (zero Unity/IL2CPP dependencies).
    internal static class ClassesPolicy
    {
        internal const string Version = "0.1.0-combo.20261203-1";
        internal const string ProfileFileName = "NRFWClasses_profiles.json";
        internal const string DefaultProfileKey = "slot_default";

        internal const int PointsPerLevels = 3;
        internal const int MaxTotalPoints = 10;
        internal const int TraitSlotCount = 3;
        internal static readonly int[] TraitSlotMaxRanks = { 4, 3, 3 };

        // StatModificationType enum values (verified in Il2Cppmoon.quantum.forsaken.dll)
        internal const int ModBase = 0;
        internal const int ModPercentage = 1;
        internal const int ModCompoundingPercentage = 2;

        // Verified StatType enum values (Il2CppQuantum.StatType)
        internal const int StatMaxHealth = 0;
        internal const int StatMaxStamina = 1;
        internal const int StatMaxFocus = 2;
        internal const int StatPhysicalArmor = 3;
        internal const int StatFocusCost = 4;
        internal const int StatLifesteal = 5;
        internal const int StatEquipmentLoad = 6;
        internal const int StatPoiseDamage = 12;
        internal const int StatCriticalDamage = 21;
        internal const int StatCriticalDamageChance = 23;
        internal const int StatOverallDamageDealt = 30;
        internal const int StatStaminaCost = 31;
        internal const int StatHealthRegen = 32;
        internal const int StatDamageTaken = 33;
        internal const int StatFireDamage = 34;
        internal const int StatIceDamage = 35;
        internal const int StatElementalArmor = 36;
        internal const int StatStaminaRegen = 41;
        internal const int StatHealing = 43;
        internal const int StatMovementSpeed = 45;
        internal const int StatFocusRegen = 46;
        internal const int StatFocusGain = 47;
        internal const int StatPoiseDefense = 55;
        internal const int StatLightningDamage = 58;
        internal const int StatPlagueDamage = 59;
        internal const int StatPhysicalDamage = 61;
        internal const int StatAllElementalDamage = 63;
        internal const int StatAttackSpeed = 72;
        internal const int StatRuneDamage = 99;
        internal const int StatArmor = 108;
        internal const int StatArmorPenetration = 110;

        // Hard balance clamps per StatType (empirically matched to QDB StatModificationType scales).
        internal static readonly IReadOnlyDictionary<int, StatClamp> StatClamps = new Dictionary<int, StatClamp>
        {
            [StatMaxHealth] = new(0.0, 0.30, ModPercentage),
            [StatMaxStamina] = new(0.0, 0.30, ModPercentage),
            [StatMaxFocus] = new(0.0, 0.35, ModPercentage),
            [StatPhysicalArmor] = new(0.0, 0.30, ModPercentage),
            [StatFocusCost] = new(-0.20, 0.0, ModPercentage),
            [StatLifesteal] = new(0.0, 0.10, ModBase),
            [StatEquipmentLoad] = new(0.0, 0.30, ModPercentage),
            [StatPoiseDamage] = new(0.0, 0.30, ModPercentage),
            [StatCriticalDamage] = new(0.0, 0.35, ModBase),
            [StatCriticalDamageChance] = new(0.0, 0.15, ModBase),
            [StatOverallDamageDealt] = new(0.0, 0.20, ModPercentage),
            [StatStaminaCost] = new(-0.20, 0.0, ModPercentage),
            [StatHealthRegen] = new(0.0, 4.0, ModBase),
            [StatDamageTaken] = new(-0.15, 0.0, ModPercentage),
            [StatFireDamage] = new(0.0, 0.30, ModPercentage),
            [StatIceDamage] = new(0.0, 0.30, ModPercentage),
            [StatElementalArmor] = new(0.0, 0.30, ModPercentage),
            [StatStaminaRegen] = new(0.0, 0.30, ModPercentage),
            [StatHealing] = new(0.0, 0.30, ModPercentage),
            [StatMovementSpeed] = new(0.0, 0.15, ModPercentage),
            [StatFocusRegen] = new(0.0, 2.0, ModBase),
            [StatFocusGain] = new(0.0, 0.30, ModPercentage),
            [StatPoiseDefense] = new(0.0, 10.0, ModBase),
            [StatLightningDamage] = new(0.0, 0.30, ModPercentage),
            [StatPlagueDamage] = new(0.0, 0.30, ModPercentage),
            [StatPhysicalDamage] = new(0.0, 0.25, ModPercentage),
            [StatAllElementalDamage] = new(0.0, 0.25, ModPercentage),
            [StatAttackSpeed] = new(0.0, 0.15, ModPercentage),
            [StatRuneDamage] = new(0.0, 0.25, ModPercentage),
            [StatArmor] = new(0.0, 0.25, ModPercentage),
            [StatArmorPenetration] = new(0.0, 0.20, ModBase),
        };

        // Exact Harmony hooks verified by ClassesHookAudit. Zero ClassAPI / ClassSystem dead-stub hooks.
        internal static readonly HookSpec[] Hooks =
        {
            new("Il2CppQuantum.SystemSetup", "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" }),
            new("Il2CppQuantum.EndOfFrameSystem", "Update", "Void",
                new[] { "Il2CppQuantum.Frame" }),
            new("Il2CppQuantum.StatsSystem", "ExtractStats", "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.AttributeComponent*", "Il2CppQuantum.StatsComponent*" }),
            new("Il2CppMoon.Forsaken.CharacterClassScreenMain", "Show", "Void",
                Array.Empty<string>()),
        };

        internal static bool ShouldApplySimulation(bool? isOffline) => isOffline == true;

        internal readonly record struct SaveSlot(ulong Low, ulong High)
        {
            internal string Key => this == default ? null : "save_" + Convert.ToBase64String(
                new Guid((int)Low, (short)(Low >> 32), (short)(Low >> 48), BitConverter.GetBytes(High)).ToByteArray());
        }

        internal sealed class FailureBudget
        {
            private int _streak, _suppressed;
            private long? _next;
            internal volatile bool Disabled;
            internal void Success() => _streak = 0;
            internal (bool Stack, int Summary, bool Tripped) Failure(long now)
            {
                if (Disabled) return default;
                bool first = !_next.HasValue;
                if (!first) _suppressed++;
                Disabled = ++_streak == 5;
                if (first || now >= _next || Disabled)
                {
                    _next = now + 10000;
                    int count = _suppressed;
                    _suppressed = 0;
                    return (first, count, Disabled);
                }
                return default;
            }
        }

        internal const int NativeStatsBytes = 8 + 0x76 * 24;
        internal static bool ValidStatsSize(int bytes) => bytes == NativeStatsBytes;
        internal static bool CanEdit(bool ready, object seen, object current, bool saveDisabled, bool statsDisabled) =>
            ready && seen != null && ReferenceEquals(seen, current) && !saveDisabled && !statsDisabled;

        internal static bool CanBind(bool verified, bool? offline, int players) =>
            verified && ShouldApplySimulation(offline) && players == 1;

        internal static int AvailablePointsForLevel(int level)
        {
            if (level <= 0) return 0;
            return Math.Clamp(level / PointsPerLevels, 0, MaxTotalPoints);
        }

        internal static int SpentPoints(ReadOnlySpan<int> ranks)
        {
            int total = 0;
            int len = Math.Min(ranks.Length, TraitSlotCount);
            for (int i = 0; i < len; ++i)
                if (ranks[i] > 0) total += ranks[i];
            return total;
        }

        internal static int[] NormalizeRanks(int[] ranks, int availablePoints)
        {
            int budget = Math.Clamp(availablePoints, 0, MaxTotalPoints);
            int[] clean = new int[TraitSlotCount];
            if (ranks == null) return clean;
            int used = 0;
            for (int i = 0; i < TraitSlotCount; ++i)
            {
                int raw = i < ranks.Length ? ranks[i] : 0;
                int clamped = Math.Clamp(raw, 0, TraitSlotMaxRanks[i]);
                int remaining = budget - used;
                if (clamped > remaining) clamped = remaining;
                clean[i] = clamped;
                used += clamped;
            }
            return clean;
        }

        internal static bool TryAdjustTraitRank(int[] currentRanks, int slotIndex, int delta, int availablePoints, out int[] updatedRanks)
        {
            updatedRanks = NormalizeRanks(currentRanks, availablePoints);
            if (slotIndex < 0 || slotIndex >= TraitSlotCount || (delta != 1 && delta != -1))
                return false;

            int budget = Math.Clamp(availablePoints, 0, MaxTotalPoints);
            int current = updatedRanks[slotIndex];
            int next = current + delta;
            if (next < 0 || next > TraitSlotMaxRanks[slotIndex])
                return false;

            int spent = SpentPoints(updatedRanks);
            if (delta > 0 && spent + delta > budget)
                return false;

            updatedRanks[slotIndex] = next;
            return true;
        }

        internal static int[] RespecRanks() => new[] { 0, 0, 0 };

        internal static double ClampStatValue(int statType, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0.0;
            if (!StatClamps.TryGetValue(statType, out var clamp)) return 0.0;
            return Math.Clamp(value, clamp.Min, clamp.Max);
        }

        internal static long ToFpRaw(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0L;
            return (long)Math.Round(value * 65536.0, MidpointRounding.AwayFromZero);
        }

        // Anonymous stable 64-bit FNV-1a slot key (keeps raw character names out of JSON and logs; never hashes files).
        internal static string ComputeProfileKey(string rawCharacterName)
        {
            string normalized = (rawCharacterName ?? "").Trim();
            if (normalized.Length == 0) return DefaultProfileKey;
            byte[] bytes = Encoding.UTF8.GetBytes(normalized.ToLowerInvariant());
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < bytes.Length; ++i)
            {
                hash ^= bytes[i];
                hash *= 1099511628211UL;
            }
            return "slot_" + hash.ToString("X16", CultureInfo.InvariantCulture);
        }

        internal static ActiveBuildSnapshot ResolveBuild(int classEnumId, int[] traitRanks, int heroLevel)
        {
            int available = AvailablePointsForLevel(heroLevel);
            if (!ClassesCatalog.TryGetClass(classEnumId, out var def))
                return new ActiveBuildSnapshot(0, "", "", available, new[] { 0, 0, 0 }, Array.Empty<ResolvedStatEffect>());

            int[] cleanRanks = NormalizeRanks(traitRanks, available);
            var totals = new Dictionary<(int StatType, int ModType), (double Value, string Label)>();

            void Accumulate(StatEffectSpec spec, double amount)
            {
                if (Math.Abs(amount) < 1e-9) return;
                var key = (spec.StatType, spec.ModificationType);
                if (totals.TryGetValue(key, out var existing))
                    totals[key] = (existing.Value + amount, existing.Label);
                else
                    totals[key] = (amount, spec.LabelZh);
            }

            // Always apply class innate mastery when class is selected.
            Accumulate(def.InnateEffect, def.InnateEffect.PerRankValue);

            // Apply all 3 trait slots according to invested ranks.
            for (int slot = 0; slot < TraitSlotCount; ++slot)
            {
                int rank = cleanRanks[slot];
                if (rank <= 0) continue;
                var trait = def.Traits[slot];
                for (int e = 0; e < trait.Effects.Length; ++e)
                {
                    var eff = trait.Effects[e];
                    Accumulate(eff, eff.PerRankValue * rank);
                }
            }

            var resolved = new List<ResolvedStatEffect>(totals.Count);
            foreach (var kv in totals)
            {
                double clamped = ClampStatValue(kv.Key.StatType, kv.Value.Value);
                long fpRaw = ToFpRaw(clamped);
                if (fpRaw == 0) continue;
                resolved.Add(new ResolvedStatEffect(kv.Key.StatType, kv.Key.ModType, clamped, fpRaw, kv.Value.Label));
            }
            resolved.Sort(static (a, b) => a.StatType != b.StatType ? a.StatType.CompareTo(b.StatType) : a.ModificationType.CompareTo(b.ModificationType));

            return new ActiveBuildSnapshot(def.EnumId, def.NameEn, def.NameZh, available, cleanRanks, resolved.ToArray());
        }

        internal static string FormatStatDelta(int statType, int modType, double value)
        {
            string sign = value >= 0 ? "+" : "";
            // Flat common stats displayed as direct numbers; fractional Base stats (crit/lifesteal/pen) and Percentage stats displayed as %.
            bool isFlat = modType == ModBase && (statType == StatHealthRegen || statType == StatFocusRegen || statType == StatPoiseDefense);
            if (isFlat)
                return sign + value.ToString("0.##", CultureInfo.InvariantCulture);
            return sign + (value * 100.0).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        internal static CharacterClassProfile GetOrCreateProfile(ProfileStore store, string profileKey)
        {
            store ??= new ProfileStore();
            store.Profiles ??= new Dictionary<string, CharacterClassProfile>(StringComparer.Ordinal);
            string key = string.IsNullOrWhiteSpace(profileKey) ? DefaultProfileKey : profileKey;
            if (!store.Profiles.TryGetValue(key, out var profile) || profile == null)
            {
                profile = new CharacterClassProfile();
                store.Profiles[key] = profile;
            }
            SanitizeProfile(profile);
            return profile;
        }

        internal static void SwitchClass(CharacterClassProfile profile, int newClassId, int heroLevel)
        {
            if (profile == null) return;
            SanitizeProfile(profile);
            if (profile.SelectedClassId > 0 && ClassesCatalog.TryGetClass(profile.SelectedClassId, out _))
            {
                profile.SavedBuilds[profile.SelectedClassId.ToString(CultureInfo.InvariantCulture)] =
                    NormalizeRanks(profile.TraitRanks, MaxTotalPoints);
            }

            if (newClassId <= 0 || !ClassesCatalog.TryGetClass(newClassId, out _))
            {
                profile.SelectedClassId = 0;
                profile.TraitRanks = RespecRanks();
                return;
            }

            profile.SelectedClassId = newClassId;
            string key = newClassId.ToString(CultureInfo.InvariantCulture);
            int available = AvailablePointsForLevel(heroLevel);
            if (profile.SavedBuilds.TryGetValue(key, out var restored))
                profile.TraitRanks = NormalizeRanks(restored, available);
            else
                profile.TraitRanks = RespecRanks();
        }

        internal static void SanitizeProfile(CharacterClassProfile profile)
        {
            if (profile == null) return;
            profile.SavedBuilds ??= new Dictionary<string, int[]>(StringComparer.Ordinal);
            if (profile.SelectedClassId != 0 && !ClassesCatalog.TryGetClass(profile.SelectedClassId, out _))
            {
                profile.SelectedClassId = 0;
                profile.TraitRanks = RespecRanks();
            }
            else
            {
                profile.TraitRanks = NormalizeRanks(profile.TraitRanks, MaxTotalPoints);
            }

            var cleanBuilds = new Dictionary<string, int[]>(StringComparer.Ordinal);
            foreach (var kv in profile.SavedBuilds)
            {
                if (int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cid) &&
                    ClassesCatalog.TryGetClass(cid, out _))
                {
                    cleanBuilds[kv.Key] = NormalizeRanks(kv.Value, MaxTotalPoints);
                }
            }
            profile.SavedBuilds = cleanBuilds;
        }

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };

        internal static string SerializeStore(ProfileStore store)
        {
            store ??= new ProfileStore();
            store.SchemaVersion = 1;
            store.Profiles ??= new Dictionary<string, CharacterClassProfile>(StringComparer.Ordinal);
            foreach (var profile in store.Profiles.Values) SanitizeProfile(profile);
            return JsonSerializer.Serialize(store, JsonOptions);
        }

        internal static ProfileStore DeserializeStore(string json, out bool recoveredFromError)
        {
            recoveredFromError = false;
            if (string.IsNullOrWhiteSpace(json)) return new ProfileStore();
            try
            {
                var parsed = JsonSerializer.Deserialize<ProfileStore>(json, JsonOptions);
                if (parsed == null)
                {
                    recoveredFromError = true;
                    return new ProfileStore();
                }
                parsed.SchemaVersion = 1;
                parsed.Profiles ??= new Dictionary<string, CharacterClassProfile>(StringComparer.Ordinal);
                var clean = new Dictionary<string, CharacterClassProfile>(StringComparer.Ordinal);
                foreach (var kv in parsed.Profiles)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                    SanitizeProfile(kv.Value);
                    clean[kv.Key] = kv.Value;
                }
                parsed.Profiles = clean;
                return parsed;
            }
            catch
            {
                recoveredFromError = true;
                return new ProfileStore();
            }
        }
    }
}
