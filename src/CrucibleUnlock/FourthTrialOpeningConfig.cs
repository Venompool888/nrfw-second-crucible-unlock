using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrucibleUnlock
{
    public sealed class FlexibleInt64JsonConverter : JsonConverter<long>
    {
        public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
            {
                if (reader.TryGetInt64(out long signed)) return signed;
                if (reader.TryGetUInt64(out ulong unsigned)) return unchecked((long)unsigned);
                throw new JsonException("Invalid Int64 numeric value.");
            }
            if (reader.TokenType == JsonTokenType.String)
            {
                string raw = reader.GetString()?.Trim();
                if (TryParseInt64(raw, out long parsed)) return parsed;
                throw new JsonException("Invalid Int64 string value: " + raw);
            }
            throw new JsonException("Expected number or string for Int64, got " + reader.TokenType);
        }

        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);

        public static bool TryParseInt64(string text, out long value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (ulong.TryParse(s.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong hex))
                {
                    value = unchecked((long)hex);
                    return true;
                }
                return false;
            }
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                return true;
            if (ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong u))
            {
                value = unchecked((long)u);
                return true;
            }
            return false;
        }
    }

    public sealed class FourthTrialMemberConfig
    {
        [JsonPropertyName("profile_key")]
        public string ProfileKey { get; set; } = "";

        [JsonPropertyName("npc_guid")]
        [JsonConverter(typeof(FlexibleInt64JsonConverter))]
        public long NpcGuid { get; set; }

        [JsonPropertyName("fallback_npc_guid")]
        [JsonConverter(typeof(FlexibleInt64JsonConverter))]
        public long FallbackNpcGuid { get; set; }

        [JsonPropertyName("display_name")]
        public string DisplayName { get; set; } = "";

        [JsonPropertyName("display_name_zh")]
        public string DisplayNameZh { get; set; } = "";

        [JsonPropertyName("display_name_en")]
        public string DisplayNameEn { get; set; } = "";

        [JsonPropertyName("use_custom_position")]
        public bool? UseCustomPosition { get; set; }

        [JsonPropertyName("x")]
        public double? X { get; set; }

        [JsonPropertyName("y")]
        public double? Y { get; set; }

        [JsonPropertyName("z")]
        public double? Z { get; set; }

        [JsonPropertyName("facing")]
        public double? Facing { get; set; }

        [JsonPropertyName("health_multiplier")]
        public double HealthMultiplier { get; set; } = 1.0;

        [JsonPropertyName("damage_multiplier")]
        public double DamageMultiplier { get; set; } = 1.0;

        [JsonPropertyName("poise_damage_bonus")]
        public double PoiseDamageBonus { get; set; }

        [JsonPropertyName("poise_defense_bonus")]
        public double PoiseDefenseBonus { get; set; }

        [JsonPropertyName("buildup_threshold_multiplier")]
        public double BuildupThresholdMultiplier { get; set; } = 1.0;
    }

    public sealed class FourthTrialOpeningConfig
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; set; } = FourthTrialOpeningConfigPolicy.CurrentSchemaVersion;

        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; } = true;

        [JsonPropertyName("preset")]
        public string Preset { get; set; } = FourthTrialOpeningConfigPolicy.DefaultExcavationPreset;

        [JsonPropertyName("include_broken_vow")]
        public bool IncludeBrokenVow { get; set; } = true;

        [JsonPropertyName("encounter_id")]
        public string EncounterId { get; set; } = "";

        [JsonPropertyName("donor_floor_guid")]
        [JsonConverter(typeof(FlexibleInt64JsonConverter))]
        public long DonorFloorGuid { get; set; } = FourthTrialOpeningConfigPolicy.BossFloorGuid;

        [JsonPropertyName("donor_nugget_guid")]
        [JsonConverter(typeof(FlexibleInt64JsonConverter))]
        public long DonorNuggetGuid { get; set; } = FourthTrialOpeningConfigPolicy.DarakNuggetGuid;

        [JsonPropertyName("donor_spawner_npc_guid")]
        [JsonConverter(typeof(FlexibleInt64JsonConverter))]
        public long DonorSpawnerNpcGuid { get; set; } = FourthTrialOpeningConfigPolicy.DefaultDonorSpawnerNpcGuid;

        [JsonPropertyName("donor_zone_guid")]
        public int DonorZoneGuid { get; set; } = FourthTrialOpeningConfigPolicy.DefaultDonorZoneGuid;

        [JsonPropertyName("custom_nugget_guid")]
        [JsonConverter(typeof(FlexibleInt64JsonConverter))]
        public long CustomNuggetGuid { get; set; }

        [JsonPropertyName("hud_mode")]
        public string HudMode { get; set; } = "auto";

        [JsonPropertyName("force_is_boss")]
        public bool ForceIsBoss { get; set; } = true;

        [JsonPropertyName("defer_boss_traces_until_all_dead")]
        public bool DeferBossTracesUntilAllDead { get; set; } = true;

        [JsonPropertyName("members")]
        public List<FourthTrialMemberConfig> Members { get; set; } = new List<FourthTrialMemberConfig>();

        [JsonPropertyName("_presets_help")]
        public string PresetsHelp { get; set; } =
            "keepers | broken_vow | warrick | bloated_warrick | darak | plagued_darak | riven_twins | echo_knight | winged_mother | custom";
    }

    public enum FourthTrialRouteKind
    {
        ClassicBrokenVow = 0,
        KeepersCouncil = 1,
        NativeBossNugget = 2,
        CustomBossRoom = 3
    }

    public sealed class FourthTrialResolvedPlan
    {
        public FourthTrialRouteKind RouteKind { get; set; }
        public string PresetKey { get; set; }
        public string EncounterId { get; set; }
        public long OpeningFloorGuid { get; set; }
        public long[] OpeningNuggetGuids { get; set; }
        public bool IncludeBrokenVow { get; set; }
        public string PlaylistPath { get; set; }
        public BossRoomEncounterSpec CustomEncounterSpec { get; set; }

        public int TotalFloorCount =>
            (RouteKind == FourthTrialRouteKind.ClassicBrokenVow ? 0 : 1) +
            (IncludeBrokenVow || RouteKind == FourthTrialRouteKind.ClassicBrokenVow ? 1 : 0) +
            1;
    }

    public static class FourthTrialOpeningConfigPolicy
    {
        public const int CurrentSchemaVersion = 2;
        public const string DefaultExcavationPreset = "winged_mother";
        public const string ConfigFileName = "NRFWFourthTrial.json";
        public const long BossFloorGuid = FourthTrialPolicy.BossFloorGuid;
        public const long ExecutionerNuggetGuid = FourthTrialPolicy.ExecutionerNuggetGuid;

        // Verified Second Trial BossRush nugget GUIDs (Build 22928553).
        public const long WarrickNuggetGuid = 738488087421578882L;
        public const long BloatedWarrickNuggetGuid = 4168046500656966451L;
        public const long DarakNuggetGuid = 1895530167724632230L;
        public const long PlaguedDarakNuggetGuid = 4088593489119459626L;
        public const long RivenTwinsNuggetGuid = 347037536032162506L;
        public const long EchoKnightNuggetGuid = 4566086479376758879L;

        // Verified BossC + darakBossFight donor room constants.
        public const long DefaultDonorSpawnerNpcGuid = 92273670L;
        public const int DefaultDonorZoneGuid = -874381071;

        // Verified Winged Mother (T-175) private DynamicAssetDB and shipped fallback NPC GUIDs.
        public const long WingedMotherPrivateNpcGuid = unchecked((long)0xC000543137350001UL);
        public const long WingedMotherShippedNpcGuid = 1782536985815069009L;

        public const double ArenaCenterX = -3616.5;
        public const double ArenaCenterY = 55.33;
        public const double ArenaCenterZ = -1522.0;
        public const double DefaultFacing = 2.88;
        private const double FpScale = 65536.0;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        public static FourthTrialOpeningConfig CreateDefault(bool defaultToKeepers) => new FourthTrialOpeningConfig
        {
            SchemaVersion = CurrentSchemaVersion,
            Enabled = true,
            Preset = defaultToKeepers ? DefaultExcavationPreset : "broken_vow",
            IncludeBrokenVow = defaultToKeepers,
            EncounterId = "",
            DonorFloorGuid = BossFloorGuid,
            DonorNuggetGuid = DarakNuggetGuid,
            DonorSpawnerNpcGuid = DefaultDonorSpawnerNpcGuid,
            DonorZoneGuid = DefaultDonorZoneGuid,
            CustomNuggetGuid = 0L,
            HudMode = "auto",
            ForceIsBoss = true,
            DeferBossTracesUntilAllDead = true,
            Members = new List<FourthTrialMemberConfig>()
        };

        public static string SerializeDefaultJson(bool defaultToKeepers) =>
            JsonSerializer.Serialize(CreateDefault(defaultToKeepers), JsonOptions) + Environment.NewLine;

        public static bool IsUntouchedLegacyKeepersDefaultJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var parsed = JsonSerializer.Deserialize<FourthTrialOpeningConfig>(json, JsonOptions);
                if (parsed == null) return false;
                return parsed.SchemaVersion == 1 &&
                    parsed.Enabled &&
                    string.Equals(parsed.Preset?.Trim(), "keepers", StringComparison.OrdinalIgnoreCase) &&
                    parsed.IncludeBrokenVow &&
                    string.IsNullOrWhiteSpace(parsed.EncounterId) &&
                    parsed.DonorFloorGuid == BossFloorGuid &&
                    parsed.DonorNuggetGuid == DarakNuggetGuid &&
                    parsed.DonorSpawnerNpcGuid == DefaultDonorSpawnerNpcGuid &&
                    parsed.DonorZoneGuid == DefaultDonorZoneGuid &&
                    parsed.CustomNuggetGuid == 0L &&
                    string.Equals((parsed.HudMode ?? "auto").Trim(), "auto", StringComparison.OrdinalIgnoreCase) &&
                    parsed.ForceIsBoss &&
                    parsed.DeferBossTracesUntilAllDead &&
                    (parsed.Members == null || parsed.Members.Count == 0);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static FourthTrialOpeningConfig ParseJson(string json, bool defaultToKeepers, out string warning)
        {
            warning = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                warning = "empty config JSON; using default preset";
                return CreateDefault(defaultToKeepers);
            }
            try
            {
                var parsed = JsonSerializer.Deserialize<FourthTrialOpeningConfig>(json, JsonOptions);
                if (parsed == null)
                {
                    warning = "null config JSON; using default preset";
                    return CreateDefault(defaultToKeepers);
                }
                NormalizeInPlace(parsed, defaultToKeepers);
                return parsed;
            }
            catch (Exception ex)
            {
                warning = "invalid NRFWFourthTrial.json (" + ex.GetType().Name + ": " + ex.Message + "); using default preset";
                return CreateDefault(defaultToKeepers);
            }
        }

        private static void NormalizeInPlace(FourthTrialOpeningConfig cfg, bool defaultToKeepers)
        {
            if (cfg.SchemaVersion <= 0) cfg.SchemaVersion = CurrentSchemaVersion;
            cfg.Preset = string.IsNullOrWhiteSpace(cfg.Preset)
                ? (defaultToKeepers ? DefaultExcavationPreset : "broken_vow")
                : cfg.Preset.Trim();
            cfg.EncounterId = (cfg.EncounterId ?? "").Trim();
            if (cfg.DonorFloorGuid == 0) cfg.DonorFloorGuid = BossFloorGuid;
            if (cfg.DonorNuggetGuid == 0) cfg.DonorNuggetGuid = DarakNuggetGuid;
            if (cfg.DonorSpawnerNpcGuid == 0) cfg.DonorSpawnerNpcGuid = DefaultDonorSpawnerNpcGuid;
            if (cfg.DonorZoneGuid == 0) cfg.DonorZoneGuid = DefaultDonorZoneGuid;
            cfg.HudMode = string.IsNullOrWhiteSpace(cfg.HudMode) ? "auto" : cfg.HudMode.Trim().ToLowerInvariant();
            if (cfg.Members == null) cfg.Members = new List<FourthTrialMemberConfig>();
            for (int i = 0; i < cfg.Members.Count; ++i)
            {
                var m = cfg.Members[i];
                if (m == null) continue;
                m.ProfileKey = (m.ProfileKey ?? "").Trim();
                m.DisplayName = (m.DisplayName ?? "").Trim();
                m.DisplayNameZh = (m.DisplayNameZh ?? "").Trim();
                m.DisplayNameEn = (m.DisplayNameEn ?? "").Trim();
                m.HealthMultiplier = ClampFinite(m.HealthMultiplier, 0.05, 100.0, 1.0);
                m.DamageMultiplier = ClampFinite(m.DamageMultiplier, 0.05, 100.0, 1.0);
                m.BuildupThresholdMultiplier = ClampFinite(m.BuildupThresholdMultiplier, 0.05, 100.0, 1.0);
                m.PoiseDamageBonus = ClampFinite(m.PoiseDamageBonus, -1000.0, 1000.0, 0.0);
                m.PoiseDefenseBonus = ClampFinite(m.PoiseDefenseBonus, -1000.0, 1000.0, 0.0);
            }
        }

        private static double ClampFinite(double value, double min, double max, double fallback)
        {
            if (!double.IsFinite(value)) return fallback;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static long ToFpRaw(double value) => (long)Math.Round(value * FpScale);

        public static void ComputeDefaultFormation(int index, int total, out long xRaw, out long yRaw, out long zRaw, out long facingRaw)
        {
            double x = ArenaCenterX;
            double z = ArenaCenterZ;
            if (total == 2)
            {
                x = ArenaCenterX + (index == 0 ? -3.0 : 3.0);
            }
            else if (total == 3)
            {
                if (index == 0) { x = ArenaCenterX; z = ArenaCenterZ - 3.0; }
                else if (index == 1) { x = ArenaCenterX - 4.0; z = ArenaCenterZ + 4.0; }
                else { x = ArenaCenterX + 4.0; z = ArenaCenterZ + 4.0; }
            }
            else if (total >= 4)
            {
                double dx = (index % 2 == 0) ? -3.5 : 3.5;
                double dz = (index < 2) ? -3.0 : 3.5;
                x = ArenaCenterX + dx;
                z = ArenaCenterZ + dz;
            }
            xRaw = ToFpRaw(x);
            yRaw = ToFpRaw(ArenaCenterY);
            zRaw = ToFpRaw(z);
            facingRaw = ToFpRaw(DefaultFacing);
        }

        public static FourthTrialResolvedPlan ResolvePlan(
            FourthTrialOpeningConfig config,
            bool isOffline,
            bool keepersAvailable,
            Func<string, FourthTrialOpeningConfig> externalPresetLookup,
            out string note)
        {
            return ResolvePlanInternal(config, isOffline, keepersAvailable, externalPresetLookup, allowExternal: true, out note);
        }

        private static FourthTrialResolvedPlan ResolvePlanInternal(
            FourthTrialOpeningConfig config,
            bool isOffline,
            bool keepersAvailable,
            Func<string, FourthTrialOpeningConfig> externalPresetLookup,
            bool allowExternal,
            out string note)
        {
            note = null;
            if (!isOffline)
            {
                note = "online game forces classic Broken Vow route";
                return BuildClassicPlan("broken_vow");
            }

            if (config == null || !config.Enabled)
            {
                note = keepersAvailable
                    ? "external config disabled; using Keepers + Broken Vow default"
                    : "external config disabled; using classic Broken Vow default";
                return keepersAvailable
                    ? BuildKeepersPlan(includeBrokenVow: true)
                    : BuildClassicPlan("broken_vow");
            }

            string rawPreset = (config.Preset ?? "").Trim().ToLowerInvariant();
            if (rawPreset == "" || rawPreset == "default")
                rawPreset = keepersAvailable ? "keepers" : "broken_vow";

            switch (rawPreset)
            {
                case "broken_vow":
                case "executioner":
                    return BuildClassicPlan("broken_vow");

                case "keepers":
                case "oathkeepers":
                    if (!keepersAvailable)
                    {
                        note = "preset 'keepers' unavailable on this line; falling back to classic broken_vow";
                        return BuildClassicPlan("broken_vow");
                    }
                    return BuildKeepersPlan(config.IncludeBrokenVow);

                case "warrick":
                    return BuildNativeBossPlan("warrick", WarrickNuggetGuid, config.IncludeBrokenVow);

                case "bloated_warrick":
                case "fallen_husk":
                case "husk":
                    return BuildNativeBossPlan("bloated_warrick", BloatedWarrickNuggetGuid, config.IncludeBrokenVow);

                case "darak":
                    return BuildNativeBossPlan("darak", DarakNuggetGuid, config.IncludeBrokenVow);

                case "plagued_darak":
                    return BuildNativeBossPlan("plagued_darak", PlaguedDarakNuggetGuid, config.IncludeBrokenVow);

                case "riven_twins":
                case "twins":
                    return BuildNativeBossPlan("riven_twins", RivenTwinsNuggetGuid, config.IncludeBrokenVow);

                case "echo_knight":
                case "spider_horse":
                    return BuildNativeBossPlan("echo_knight", EchoKnightNuggetGuid, config.IncludeBrokenVow);

                case "winged_mother":
                case "spider_bat_boss":
                    return BuildWingedMotherPlan(config);

                case "custom":
                    return BuildCustomPlan(config, keepersAvailable, out note);

                default:
                    if (allowExternal && externalPresetLookup != null)
                    {
                        FourthTrialOpeningConfig ext = null;
                        try { ext = externalPresetLookup(rawPreset); }
                        catch (Exception ex) { note = "external preset '" + rawPreset + "' threw " + ex.GetType().Name + ": " + ex.Message; }
                        if (ext != null)
                        {
                            ext = CloneWithOverrides(ext, config);
                            if (string.Equals(ext.Preset, rawPreset, StringComparison.OrdinalIgnoreCase))
                                ext.Preset = (ext.Members.Count > 0 || ext.CustomNuggetGuid != 0) ? "custom" : "broken_vow";
                            return ResolvePlanInternal(ext, isOffline, keepersAvailable, null, allowExternal: false, out note);
                        }
                    }
                    note = (note ?? "unknown preset '" + rawPreset + "'") + "; falling back to line default";
                    return keepersAvailable
                        ? BuildKeepersPlan(includeBrokenVow: true)
                        : BuildClassicPlan("broken_vow");
            }
        }

        private static FourthTrialOpeningConfig CloneWithOverrides(FourthTrialOpeningConfig source, FourthTrialOpeningConfig user)
        {
            var clonedMembers = new List<FourthTrialMemberConfig>();
            if (source.Members != null)
            {
                foreach (var m in source.Members)
                {
                    if (m == null) continue;
                    clonedMembers.Add(new FourthTrialMemberConfig
                    {
                        ProfileKey = m.ProfileKey,
                        NpcGuid = m.NpcGuid,
                        FallbackNpcGuid = m.FallbackNpcGuid,
                        DisplayName = m.DisplayName,
                        DisplayNameZh = m.DisplayNameZh,
                        DisplayNameEn = m.DisplayNameEn,
                        UseCustomPosition = m.UseCustomPosition,
                        X = m.X,
                        Y = m.Y,
                        Z = m.Z,
                        Facing = m.Facing,
                        HealthMultiplier = m.HealthMultiplier,
                        DamageMultiplier = m.DamageMultiplier,
                        PoiseDamageBonus = m.PoiseDamageBonus,
                        PoiseDefenseBonus = m.PoiseDefenseBonus,
                        BuildupThresholdMultiplier = m.BuildupThresholdMultiplier
                    });
                }
            }
            var copy = new FourthTrialOpeningConfig
            {
                SchemaVersion = source.SchemaVersion,
                Enabled = source.Enabled,
                Preset = string.IsNullOrWhiteSpace(source.Preset) ? "custom" : source.Preset,
                IncludeBrokenVow = user.IncludeBrokenVow,
                EncounterId = string.IsNullOrWhiteSpace(user.EncounterId) ? source.EncounterId : user.EncounterId,
                DonorFloorGuid = source.DonorFloorGuid,
                DonorNuggetGuid = source.DonorNuggetGuid,
                DonorSpawnerNpcGuid = source.DonorSpawnerNpcGuid,
                DonorZoneGuid = source.DonorZoneGuid,
                CustomNuggetGuid = source.CustomNuggetGuid,
                HudMode = user.HudMode != "auto" ? user.HudMode : source.HudMode,
                ForceIsBoss = source.ForceIsBoss,
                DeferBossTracesUntilAllDead = source.DeferBossTracesUntilAllDead,
                Members = clonedMembers
            };
            NormalizeInPlace(copy, defaultToKeepers: false);
            return copy;
        }

        private static FourthTrialResolvedPlan BuildClassicPlan(string preset) => new FourthTrialResolvedPlan
        {
            RouteKind = FourthTrialRouteKind.ClassicBrokenVow,
            PresetKey = preset,
            EncounterId = "fourth-trial-broken-vow",
            OpeningFloorGuid = BossFloorGuid,
            OpeningNuggetGuids = Array.Empty<long>(),
            IncludeBrokenVow = true,
            PlaylistPath = FourthTrialPolicy.Path
        };

        private static FourthTrialResolvedPlan BuildKeepersPlan(bool includeBrokenVow) => new FourthTrialResolvedPlan
        {
            RouteKind = FourthTrialRouteKind.KeepersCouncil,
            PresetKey = "keepers",
            EncounterId = "fourth-trial-keepers-council",
            OpeningFloorGuid = BossFloorGuid,
            OpeningNuggetGuids = new[] { DarakNuggetGuid },
            IncludeBrokenVow = includeBrokenVow,
            PlaylistPath = includeBrokenVow
                ? "fourth-trial/keepers-broken-vow/playlist"
                : "fourth-trial/custom/keepers/playlist"
        };

        private static FourthTrialResolvedPlan BuildNativeBossPlan(string preset, long nuggetGuid, bool includeBrokenVow)
        {
            bool appendBrokenVow = includeBrokenVow && nuggetGuid != ExecutionerNuggetGuid;
            if (nuggetGuid == ExecutionerNuggetGuid)
                return BuildClassicPlan("broken_vow");

            return new FourthTrialResolvedPlan
            {
                RouteKind = FourthTrialRouteKind.NativeBossNugget,
                PresetKey = preset,
                EncounterId = "fourth-trial-" + SanitizeSlug(preset),
                OpeningFloorGuid = BossFloorGuid,
                OpeningNuggetGuids = new[] { nuggetGuid },
                IncludeBrokenVow = appendBrokenVow,
                PlaylistPath = BuildCustomPath(preset, appendBrokenVow)
            };
        }

        private static FourthTrialResolvedPlan BuildWingedMotherPlan(FourthTrialOpeningConfig config)
        {
            var userMember = config.Members != null && config.Members.Count > 0 ? config.Members[0] : null;
            ComputeDefaultFormation(0, 1, out long defX, out long defY, out long defZ, out long defFacing);

            bool useCustomPos = userMember?.UseCustomPosition ?? true;
            long xRaw = userMember?.X != null ? ToFpRaw(userMember.X.Value) : defX;
            long yRaw = userMember?.Y != null ? ToFpRaw(userMember.Y.Value) : defY;
            long zRaw = userMember?.Z != null ? ToFpRaw(userMember.Z.Value) : defZ;
            long facingRaw = userMember?.Facing != null ? ToFpRaw(userMember.Facing.Value) : defFacing;

            string encounterId = string.IsNullOrWhiteSpace(config.EncounterId)
                ? "fourth-trial-winged-mother"
                : config.EncounterId;

            var member = new BossRoomMemberPlacement
            {
                ProfileKey = userMember != null && !string.IsNullOrWhiteSpace(userMember.ProfileKey) ? userMember.ProfileKey : null,
                NpcGuid = userMember != null && userMember.NpcGuid != 0 ? userMember.NpcGuid : WingedMotherPrivateNpcGuid,
                FallbackNpcGuid = userMember != null && userMember.FallbackNpcGuid != 0 ? userMember.FallbackNpcGuid : WingedMotherShippedNpcGuid,
                DisplayName = !string.IsNullOrWhiteSpace(userMember?.DisplayName) ? userMember.DisplayName : "",
                DisplayNameZh = !string.IsNullOrWhiteSpace(userMember?.DisplayNameZh) ? userMember.DisplayNameZh : "飞翼母虫",
                DisplayNameEn = !string.IsNullOrWhiteSpace(userMember?.DisplayNameEn) ? userMember.DisplayNameEn : "The Winged Mother",
                UseCustomPosition = useCustomPos,
                XRaw = xRaw,
                YRaw = yRaw,
                ZRaw = zRaw,
                FacingRaw = facingRaw,
                HealthMultiplier = userMember?.HealthMultiplier ?? 1.0,
                DamageMultiplier = userMember?.DamageMultiplier ?? 1.0,
                PoiseDamageBonus = userMember?.PoiseDamageBonus ?? 0.0,
                PoiseDefenseBonus = userMember?.PoiseDefenseBonus ?? 0.0,
                BuildupThresholdMultiplier = userMember?.BuildupThresholdMultiplier ?? 1.0
            };

            long floorGuid = config.DonorFloorGuid != 0 ? config.DonorFloorGuid : BossFloorGuid;
            long donorNugget = config.DonorNuggetGuid != 0 ? config.DonorNuggetGuid : DarakNuggetGuid;
            long spawnerGuid = config.DonorSpawnerNpcGuid != 0 ? config.DonorSpawnerNpcGuid : DefaultDonorSpawnerNpcGuid;
            int zoneGuid = config.DonorZoneGuid != 0 ? config.DonorZoneGuid : DefaultDonorZoneGuid;
            bool includeBrokenVow = config.IncludeBrokenVow && !MatchesBrokenVowDonor(donorNugget, spawnerGuid, zoneGuid);

            var spec = new BossRoomEncounterSpec
            {
                Id = encounterId,
                PresetKey = "winged_mother",
                SourcePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid,
                DonorSpawnerNpcGuid = spawnerGuid,
                DonorZoneGuid = zoneGuid,
                WakeMode = BossRoomWakeMode.WakeAllOnPending,
                HudMode = ResolveHudMode(config.HudMode, 1),
                ForceIsBoss = config.ForceIsBoss,
                DeferBossTracesUntilAllDead = config.DeferBossTracesUntilAllDead,
                Members = new[] { member }
            };

            return new FourthTrialResolvedPlan
            {
                RouteKind = FourthTrialRouteKind.CustomBossRoom,
                PresetKey = "winged_mother",
                EncounterId = encounterId,
                OpeningFloorGuid = floorGuid,
                OpeningNuggetGuids = new[] { donorNugget },
                IncludeBrokenVow = includeBrokenVow,
                PlaylistPath = BuildCustomPath("winged-mother", includeBrokenVow),
                CustomEncounterSpec = spec
            };
        }

        private static bool MatchesBrokenVowDonor(long donorNugget, long spawnerGuid, int zoneGuid) =>
            donorNugget == ExecutionerNuggetGuid || spawnerGuid == -214597907L || zoneGuid == 816849203;

        private static FourthTrialResolvedPlan BuildCustomPlan(
            FourthTrialOpeningConfig config,
            bool keepersAvailable,
            out string note)
        {
            note = null;
            if (config.CustomNuggetGuid != 0 && (config.Members == null || config.Members.Count == 0))
                return BuildNativeBossPlan(string.IsNullOrWhiteSpace(config.EncounterId) ? "custom-nugget" : config.EncounterId,
                    config.CustomNuggetGuid, config.IncludeBrokenVow);

            var validMembers = new List<FourthTrialMemberConfig>();
            if (config.Members != null)
            {
                for (int i = 0; i < config.Members.Count && validMembers.Count < BossRoomEncounterPolicy.MainBossCountMax; ++i)
                {
                    var m = config.Members[i];
                    if (m == null) continue;
                    if (string.IsNullOrWhiteSpace(m.ProfileKey) && m.NpcGuid == 0) continue;
                    validMembers.Add(m);
                }
            }

            if (validMembers.Count == 0)
            {
                note = "custom preset has no valid members or custom_nugget_guid; falling back to line default";
                return keepersAvailable
                    ? BuildKeepersPlan(includeBrokenVow: true)
                    : BuildClassicPlan("broken_vow");
            }

            if (config.Members != null && config.Members.Count > BossRoomEncounterPolicy.MainBossCountMax)
                note = "custom members truncated to native max " + BossRoomEncounterPolicy.MainBossCountMax;

            int count = validMembers.Count;
            var placements = new BossRoomMemberPlacement[count];
            for (int i = 0; i < count; ++i)
            {
                var m = validMembers[i];
                ComputeDefaultFormation(i, count, out long defX, out long defY, out long defZ, out long defFacing);
                bool hasAnyCoord = m.X.HasValue || m.Y.HasValue || m.Z.HasValue || m.Facing.HasValue;
                bool useCustomPos = m.UseCustomPosition ?? true;
                placements[i] = new BossRoomMemberPlacement
                {
                    ProfileKey = string.IsNullOrWhiteSpace(m.ProfileKey) ? null : m.ProfileKey,
                    NpcGuid = m.NpcGuid,
                    FallbackNpcGuid = m.FallbackNpcGuid,
                    DisplayName = m.DisplayName,
                    DisplayNameZh = m.DisplayNameZh,
                    DisplayNameEn = m.DisplayNameEn,
                    UseCustomPosition = m.UseCustomPosition.HasValue ? useCustomPos : (useCustomPos || hasAnyCoord),
                    XRaw = m.X.HasValue ? ToFpRaw(m.X.Value) : defX,
                    YRaw = m.Y.HasValue ? ToFpRaw(m.Y.Value) : defY,
                    ZRaw = m.Z.HasValue ? ToFpRaw(m.Z.Value) : defZ,
                    FacingRaw = m.Facing.HasValue ? ToFpRaw(m.Facing.Value) : defFacing,
                    HealthMultiplier = m.HealthMultiplier,
                    DamageMultiplier = m.DamageMultiplier,
                    PoiseDamageBonus = m.PoiseDamageBonus,
                    PoiseDefenseBonus = m.PoiseDefenseBonus,
                    BuildupThresholdMultiplier = m.BuildupThresholdMultiplier
                };
            }

            string encounterId = string.IsNullOrWhiteSpace(config.EncounterId) ? "fourth-trial-custom" : config.EncounterId;
            long floorGuid = config.DonorFloorGuid != 0 ? config.DonorFloorGuid : BossFloorGuid;
            long donorNugget = config.DonorNuggetGuid != 0 ? config.DonorNuggetGuid : DarakNuggetGuid;
            long spawnerGuid = config.DonorSpawnerNpcGuid != 0 ? config.DonorSpawnerNpcGuid : DefaultDonorSpawnerNpcGuid;
            int zoneGuid = config.DonorZoneGuid != 0 ? config.DonorZoneGuid : DefaultDonorZoneGuid;
            bool includeBrokenVow = config.IncludeBrokenVow && !MatchesBrokenVowDonor(donorNugget, spawnerGuid, zoneGuid);
            if (config.IncludeBrokenVow && !includeBrokenVow && string.IsNullOrEmpty(note))
                note = "donor matches Broken Vow room; disabled extra Broken Vow floor to avoid collision";

            var spec = new BossRoomEncounterSpec
            {
                Id = encounterId,
                PresetKey = "custom",
                SourcePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid,
                DonorSpawnerNpcGuid = spawnerGuid,
                DonorZoneGuid = zoneGuid,
                WakeMode = BossRoomWakeMode.WakeAllOnPending,
                HudMode = ResolveHudMode(config.HudMode, count),
                ForceIsBoss = config.ForceIsBoss,
                DeferBossTracesUntilAllDead = config.DeferBossTracesUntilAllDead,
                Members = placements
            };

            return new FourthTrialResolvedPlan
            {
                RouteKind = FourthTrialRouteKind.CustomBossRoom,
                PresetKey = "custom",
                EncounterId = encounterId,
                OpeningFloorGuid = floorGuid,
                OpeningNuggetGuids = new[] { donorNugget },
                IncludeBrokenVow = includeBrokenVow,
                PlaylistPath = BuildCustomPath(encounterId, includeBrokenVow),
                CustomEncounterSpec = spec
            };
        }

        public static BossRoomHudMode ResolveHudMode(string hudMode, int memberCount)
        {
            switch ((hudMode ?? "").Trim().ToLowerInvariant())
            {
                case "single":
                case "single_bar":
                    return BossRoomHudMode.CustomSingleBar;
                case "multi":
                case "multi_bar":
                    return BossRoomHudMode.CustomMultiBar;
                case "native":
                    return BossRoomHudMode.Native;
                case "suppress":
                case "noboss":
                case "none":
                    return BossRoomHudMode.SuppressToNoBoss;
                default:
                    return memberCount > 1 ? BossRoomHudMode.CustomMultiBar : BossRoomHudMode.CustomSingleBar;
            }
        }

        private static string BuildCustomPath(string slug, bool includeBrokenVow) =>
            "fourth-trial/custom/" + SanitizeSlug(slug) + (includeBrokenVow ? "+broken-vow" : "") + "/playlist";

        public static string SanitizeSlug(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "custom";
            var sb = new StringBuilder(input.Length);
            bool lastDash = false;
            foreach (char ch in input.Trim().ToLowerInvariant())
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    lastDash = false;
                }
                else if (!lastDash && sb.Length > 0)
                {
                    sb.Append('-');
                    lastDash = true;
                }
            }
            string s = sb.ToString().Trim('-');
            return string.IsNullOrEmpty(s) ? "custom" : s;
        }
    }
}
