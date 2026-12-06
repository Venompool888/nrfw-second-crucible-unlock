using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arsenal
{
    /// <summary>
    /// Live-tunable parameters for Light Shield boomerang & ricochet (NRFWBucklerTuning.json).
    /// Pure managed so tests and the web tuning panel share identical defaults, bounds, and sanitization.
    /// </summary>
    internal sealed class BucklerTuning
    {
        internal static readonly BucklerTuning Default = new();

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true,
        };

        [JsonPropertyName("ricochetEnabled")]
        public bool RicochetEnabled { get; set; } = true;

        [JsonPropertyName("maxBounces")]
        public int MaxBounces { get; set; } = 7;

        [JsonPropertyName("maxHitsPerEntity")]
        public int MaxHitsPerEntity { get; set; } = 3;

        [JsonPropertyName("openerScale")]
        public double OpenerScale { get; set; } = 1.20;

        [JsonPropertyName("bounceDecayBase")]
        public double BounceDecayBase { get; set; } = 0.82;

        [JsonPropertyName("bounceDecayFloor")]
        public double BounceDecayFloor { get; set; } = 0.24;

        [JsonPropertyName("distanceFalloffStart")]
        public double DistanceFalloffStart { get; set; } = 2.5;

        [JsonPropertyName("initialDistanceSlope")]
        public double InitialDistanceSlope { get; set; } = 0.085;

        [JsonPropertyName("ricochetDistanceSlope")]
        public double RicochetDistanceSlope { get; set; } = 0.045;

        [JsonPropertyName("bossScale")]
        public double BossScale { get; set; } = 1.00;

        [JsonPropertyName("bossReturnScale")]
        public double BossReturnScale { get; set; } = 0.60;

        [JsonPropertyName("returnSoloScale")]
        public double ReturnSoloScale { get; set; } = 0.75;

        [JsonPropertyName("returnPackScale")]
        public double ReturnPackScale { get; set; } = 0.55;

        [JsonPropertyName("minScale")]
        public double MinScale { get; set; } = 0.25;

        [JsonPropertyName("maxScale")]
        public double MaxScale { get; set; } = 1.35;

        [JsonPropertyName("basePoiseOffset")]
        public double BasePoiseOffset { get; set; } = 12.0;

        [JsonPropertyName("unarmedFallbackBaseDamage")]
        public double UnarmedFallbackBaseDamage { get; set; } = 25.0;

        [JsonPropertyName("outboundStartSpeed")]
        public double OutboundStartSpeed { get; set; } = 42.0;

        [JsonPropertyName("outboundEndSpeed")]
        public double OutboundEndSpeed { get; set; } = 16.0;

        [JsonPropertyName("outboundDecayMeters")]
        public double OutboundDecayMeters { get; set; } = 10.5;

        [JsonPropertyName("ricochetSpeed")]
        public double RicochetSpeed { get; set; } = 38.0;

        [JsonPropertyName("ricochetMinSpeed")]
        public double RicochetMinSpeed { get; set; } = 26.0;

        [JsonPropertyName("ricochetBounceSpeedStep")]
        public double RicochetBounceSpeedStep { get; set; } = 3.0;

        [JsonPropertyName("returnStartSpeed")]
        public double ReturnStartSpeed { get; set; } = 28.0;

        [JsonPropertyName("returnSpeed")]
        public double ReturnSpeed { get; set; } = 40.0;

        [JsonPropertyName("searchRadius")]
        public double SearchRadius { get; set; } = 10.0;

        [JsonPropertyName("maxOwnerRadius")]
        public double MaxOwnerRadius { get; set; } = 16.0;

        [JsonPropertyName("logDamageHits")]
        public bool LogDamageHits { get; set; } = false;

        [JsonPropertyName("logAllHeroHits")]
        public bool LogAllHeroHits { get; set; } = false;

        private static double ClampFinite(double value, double min, double max, double fallback) =>
            double.IsNaN(value) || double.IsInfinity(value) ? fallback : Math.Clamp(value, min, max);

        private static int ClampInt(int value, int min, int max) => Math.Clamp(value, min, max);

        internal BucklerTuning Sanitize()
        {
            double minS = ClampFinite(MinScale, 0.10, 2.00, Default.MinScale);
            double maxS = ClampFinite(MaxScale, Math.Max(minS, 0.20), 4.00, Math.Max(minS, Default.MaxScale));
            double outEnd = ClampFinite(OutboundEndSpeed, 8.0, 45.0, Default.OutboundEndSpeed);
            double outStart = ClampFinite(OutboundStartSpeed, Math.Max(outEnd, 12.0), 70.0, Math.Max(outEnd, Default.OutboundStartSpeed));
            double ricMin = ClampFinite(RicochetMinSpeed, 10.0, 50.0, Default.RicochetMinSpeed);
            double ricMax = ClampFinite(RicochetSpeed, Math.Max(ricMin, 12.0), 65.0, Math.Max(ricMin, Default.RicochetSpeed));
            double retStart = ClampFinite(ReturnStartSpeed, 10.0, 55.0, Default.ReturnStartSpeed);
            double retMax = ClampFinite(ReturnSpeed, Math.Max(retStart, 14.0), 70.0, Math.Max(retStart, Default.ReturnSpeed));
            double searchR = ClampFinite(SearchRadius, 3.0, 25.0, Default.SearchRadius);
            double ownerR = ClampFinite(MaxOwnerRadius, searchR, 35.0, Math.Max(searchR, Default.MaxOwnerRadius));

            return new BucklerTuning
            {
                RicochetEnabled = RicochetEnabled,
                MaxBounces = ClampInt(MaxBounces, 0, 15),
                MaxHitsPerEntity = ClampInt(MaxHitsPerEntity, 1, 6),
                OpenerScale = ClampFinite(OpenerScale, 0.30, 3.00, Default.OpenerScale),
                BounceDecayBase = ClampFinite(BounceDecayBase, 0.50, 1.00, Default.BounceDecayBase),
                BounceDecayFloor = ClampFinite(BounceDecayFloor, 0.15, 1.00, Default.BounceDecayFloor),
                DistanceFalloffStart = ClampFinite(DistanceFalloffStart, 0.5, 10.0, Default.DistanceFalloffStart),
                InitialDistanceSlope = ClampFinite(InitialDistanceSlope, 0.0, 0.40, Default.InitialDistanceSlope),
                RicochetDistanceSlope = ClampFinite(RicochetDistanceSlope, 0.0, 0.30, Default.RicochetDistanceSlope),
                BossScale = ClampFinite(BossScale, 0.20, 2.50, Default.BossScale),
                BossReturnScale = ClampFinite(BossReturnScale, 0.15, 2.00, Default.BossReturnScale),
                ReturnSoloScale = ClampFinite(ReturnSoloScale, 0.15, 2.00, Default.ReturnSoloScale),
                ReturnPackScale = ClampFinite(ReturnPackScale, 0.15, 2.00, Default.ReturnPackScale),
                MinScale = minS,
                MaxScale = maxS,
                BasePoiseOffset = ClampFinite(BasePoiseOffset, 2.0, 40.0, Default.BasePoiseOffset),
                UnarmedFallbackBaseDamage = ClampFinite(UnarmedFallbackBaseDamage, 5.0, 200.0, Default.UnarmedFallbackBaseDamage),
                OutboundStartSpeed = outStart,
                OutboundEndSpeed = outEnd,
                OutboundDecayMeters = ClampFinite(OutboundDecayMeters, 3.0, 25.0, Default.OutboundDecayMeters),
                RicochetSpeed = ricMax,
                RicochetMinSpeed = ricMin,
                RicochetBounceSpeedStep = ClampFinite(RicochetBounceSpeedStep, 0.0, 10.0, Default.RicochetBounceSpeedStep),
                ReturnStartSpeed = retStart,
                ReturnSpeed = retMax,
                SearchRadius = searchR,
                MaxOwnerRadius = ownerR,
                LogDamageHits = LogDamageHits,
                LogAllHeroHits = LogAllHeroHits,
            };
        }

        internal static BucklerTuning FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return Default;
            try
            {
                var parsed = JsonSerializer.Deserialize<BucklerTuning>(json, JsonOptions);
                return (parsed ?? Default).Sanitize();
            }
            catch
            {
                return Default;
            }
        }

        internal string ToJson() => JsonSerializer.Serialize(Sanitize(), JsonOptions);
    }

    internal static class ArsenalBucklerTuning
    {
        internal static volatile BucklerTuning Current = BucklerTuning.Default;

        internal static void Apply(BucklerTuning tuning) =>
            Current = (tuning ?? BucklerTuning.Default).Sanitize();

        internal static void ResetToDefault() =>
            Current = BucklerTuning.Default;
    }
}
