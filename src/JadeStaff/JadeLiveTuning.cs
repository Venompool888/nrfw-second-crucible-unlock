#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NRFWJadeStaff
{
    // Pure managed IPC contract, presets, validation/clamping, JSON serialization, and combat-feel math
    // for T-190 Live Feel Tuner & Studio Hot-Reload.
    // Zero Unity/IL2CPP dependencies so offline tests (JadeStaffTests) compile and exercise this file directly.

    internal sealed record JadeLiveColliderConfig
    {
        public double DefaultExtentX { get; init; } = JadeStaffPolicy.StaffColliderExtentX;
        public double DefaultExtentY { get; init; } = JadeStaffPolicy.StaffColliderExtentY;
        public double DefaultExtentZ { get; init; } = JadeStaffPolicy.StaffColliderExtentZ;
        public double DefaultOffsetY { get; init; } = JadeStaffPolicy.StaffColliderOffsetY;
        public double ThrustTipExtentX { get; init; } = JadeLiveTuning.DefaultThrustTipExtentX;
        public double ThrustTipExtentY { get; init; } = JadeLiveTuning.DefaultThrustTipExtentY;
        public double ThrustTipExtentZ { get; init; } = JadeLiveTuning.DefaultThrustTipExtentZ;
        public double ThrustTipOffsetY { get; init; } = JadeLiveTuning.DefaultThrustTipOffsetY;

        internal static readonly JadeLiveColliderConfig Default = new();

        internal JadeLiveColliderConfig Sanitize() => new()
        {
            DefaultExtentX = JadeLiveTuning.ClampFinite(DefaultExtentX, JadeLiveTuning.MinColliderExtentXZ, JadeLiveTuning.MaxColliderExtentXZ, JadeStaffPolicy.StaffColliderExtentX),
            DefaultExtentY = JadeLiveTuning.ClampFinite(DefaultExtentY, JadeLiveTuning.MinDefaultColliderExtentY, JadeLiveTuning.MaxDefaultColliderExtentY, JadeStaffPolicy.StaffColliderExtentY),
            DefaultExtentZ = JadeLiveTuning.ClampFinite(DefaultExtentZ, JadeLiveTuning.MinColliderExtentXZ, JadeLiveTuning.MaxColliderExtentXZ, JadeStaffPolicy.StaffColliderExtentZ),
            DefaultOffsetY = JadeLiveTuning.ClampFinite(DefaultOffsetY, JadeLiveTuning.MinColliderOffsetY, JadeLiveTuning.MaxColliderOffsetY, JadeStaffPolicy.StaffColliderOffsetY),
            ThrustTipExtentX = JadeLiveTuning.ClampFinite(ThrustTipExtentX, JadeLiveTuning.MinColliderExtentXZ, JadeLiveTuning.MaxColliderExtentXZ, JadeLiveTuning.DefaultThrustTipExtentX),
            ThrustTipExtentY = JadeLiveTuning.ClampFinite(ThrustTipExtentY, JadeLiveTuning.MinThrustTipExtentY, JadeLiveTuning.MaxThrustTipExtentY, JadeLiveTuning.DefaultThrustTipExtentY),
            ThrustTipExtentZ = JadeLiveTuning.ClampFinite(ThrustTipExtentZ, JadeLiveTuning.MinColliderExtentXZ, JadeLiveTuning.MaxColliderExtentXZ, JadeLiveTuning.DefaultThrustTipExtentZ),
            ThrustTipOffsetY = JadeLiveTuning.ClampFinite(ThrustTipOffsetY, JadeLiveTuning.MinColliderOffsetY, JadeLiveTuning.MaxColliderOffsetY, JadeLiveTuning.DefaultThrustTipOffsetY),
        };
    }

    internal sealed record JadeLiveMovementConfig
    {
        public bool OverrideMovement { get; init; } = false;
        public double RootMotionScale { get; init; } = 1.0;
        public bool DisableOptimalDistance { get; init; } = false;
        public double OptimalDistanceToTarget { get; init; } = JadeLiveTuning.DefaultOptimalDistanceToTarget;
        public bool UseLinearRootMotionStretch { get; init; } = false;
        public double RotateToTargetAngularVelocity { get; init; } = 0.0;

        internal static readonly JadeLiveMovementConfig Default = new();

        internal JadeLiveMovementConfig Sanitize() => new()
        {
            OverrideMovement = OverrideMovement,
            RootMotionScale = JadeLiveTuning.ClampFinite(RootMotionScale, JadeLiveTuning.MinRootMotionScale, JadeLiveTuning.MaxRootMotionScale, 1.0),
            DisableOptimalDistance = DisableOptimalDistance,
            OptimalDistanceToTarget = JadeLiveTuning.ClampFinite(OptimalDistanceToTarget, JadeLiveTuning.MinOptimalDistance, JadeLiveTuning.MaxOptimalDistance, JadeLiveTuning.DefaultOptimalDistanceToTarget),
            UseLinearRootMotionStretch = UseLinearRootMotionStretch,
            RotateToTargetAngularVelocity = JadeLiveTuning.ClampFinite(RotateToTargetAngularVelocity, JadeLiveTuning.MinRotateAngularVelocity, JadeLiveTuning.MaxRotateAngularVelocity, 0.0),
        };
    }

    internal sealed record JadeLiveHitConfig
    {
        public int SubDamageId { get; init; } = 0;
        public int StartFrameOffset { get; init; } = 0;
        public int EndFrameOffset { get; init; } = 0;
        public double KickbackMulti { get; init; } = 1.0;
        public double BasePoiseOffset { get; init; } = 14.0;
        public double BaseStaggerOffset { get; init; } = 7.0;
        public double DamageCompoundingMod { get; init; } = 0.0;
        public bool KnockDown { get; init; } = false;
        public string AttackDirection { get; init; } = JadeLiveTuning.DirRight;
        public string VisualType { get; init; } = JadeLiveTuning.VisCrushLight;
        public bool UseThrustTipCollider { get; init; } = false;

        internal JadeLiveHitConfig Sanitize() => new()
        {
            SubDamageId = Math.Clamp(SubDamageId, 0, 32),
            StartFrameOffset = Math.Clamp(StartFrameOffset, JadeLiveTuning.MinFrameOffset, JadeLiveTuning.MaxFrameOffset),
            EndFrameOffset = Math.Clamp(EndFrameOffset, JadeLiveTuning.MinFrameOffset, JadeLiveTuning.MaxFrameOffset),
            KickbackMulti = JadeLiveTuning.ClampFinite(KickbackMulti, JadeLiveTuning.MinKickbackMulti, JadeLiveTuning.MaxKickbackMulti, 1.0),
            BasePoiseOffset = JadeLiveTuning.ClampFinite(BasePoiseOffset, JadeLiveTuning.MinPoiseOrStagger, JadeLiveTuning.MaxPoiseOrStagger, 14.0),
            BaseStaggerOffset = JadeLiveTuning.ClampFinite(BaseStaggerOffset, JadeLiveTuning.MinPoiseOrStagger, JadeLiveTuning.MaxPoiseOrStagger, 7.0),
            DamageCompoundingMod = JadeLiveTuning.ClampFinite(DamageCompoundingMod, JadeLiveTuning.MinDamageCompoundingMod, JadeLiveTuning.MaxDamageCompoundingMod, 0.0),
            KnockDown = KnockDown,
            AttackDirection = JadeLiveTuning.NormalizeAttackDirection(AttackDirection),
            VisualType = JadeLiveTuning.NormalizeVisualType(VisualType),
            UseThrustTipCollider = UseThrustTipCollider,
        };
    }

    internal sealed record JadeLiveActionConfig
    {
        public double SpeedScale { get; init; } = 1.0;
        public double RmForwardScale { get; init; } = 1.0;
        public bool ClampBackwardRm { get; init; } = false;
        public double ExtraForwardMeters { get; init; } = 0.0;
        // Omitted follows the take's sound. Explicit false is still the original swipe preset.
        [JsonPropertyName("thrustAudio"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? ThrustAudioOverride { get; init; }
        [JsonIgnore]
        public bool ThrustAudio { get => ThrustAudioOverride == true; init => ThrustAudioOverride = value; }
        public JadeLiveMovementConfig? Movement { get; init; } = JadeLiveMovementConfig.Default;
        public JadeLiveHitConfig[]? Hits { get; init; } = null;

        internal static readonly JadeLiveActionConfig Default = new()
        {
            Movement = JadeLiveMovementConfig.Default,
            Hits = null,
        };

        internal JadeLiveActionConfig Sanitize()
        {
            JadeLiveHitConfig[]? sanitizedHits = null;
            if (Hits != null)
            {
                int count = Math.Min(Hits.Length, 16);
                sanitizedHits = new JadeLiveHitConfig[count];
                for (int i = 0; i < count; ++i)
                    sanitizedHits[i] = (Hits[i] ?? new JadeLiveHitConfig { SubDamageId = i }).Sanitize();
            }

            return new JadeLiveActionConfig
            {
                SpeedScale = JadeLiveTuning.ClampFinite(SpeedScale, JadeLiveTuning.MinSpeedScale, JadeLiveTuning.MaxSpeedScale, 1.0),
                RmForwardScale = JadeLiveTuning.ClampFinite(RmForwardScale, JadeLiveTuning.MinRootMotionScale, JadeLiveTuning.MaxRootMotionScale, 1.0),
                ClampBackwardRm = ClampBackwardRm,
                ExtraForwardMeters = JadeLiveTuning.ClampFinite(ExtraForwardMeters, JadeLiveTuning.MinExtraForwardMeters, JadeLiveTuning.MaxExtraForwardMeters, 0.0),
                ThrustAudioOverride = ThrustAudioOverride,
                Movement = (Movement ?? JadeLiveMovementConfig.Default).Sanitize(),
                Hits = sanitizedHits,
            };
        }
    }

    internal sealed record JadeLiveTuningConfig
    {
        public string Format { get; init; } = JadeLiveTuning.FormatLiveTuning;
        public int Revision { get; init; } = 0;
        public bool Enabled { get; init; } = true;
        public int StudioReloadNonce { get; init; } = 0;
        public double GlobalSpeedScale { get; init; } = 1.0;
        public bool RespectCharacterSpeedStats { get; init; } = true;
        public double CharacterSpeedStatWeight { get; init; } = 1.0;
        public double TestSpeedStatBonus { get; init; } = 0.0;
        public JadeLiveColliderConfig? Collider { get; init; } = JadeLiveColliderConfig.Default;
        public Dictionary<string, JadeLiveActionConfig>? Actions { get; init; } = null;

        internal JadeLiveTuningConfig Sanitize()
        {
            var sanitizedActions = new Dictionary<string, JadeLiveActionConfig>(StringComparer.Ordinal);
            if (Actions != null)
            {
                foreach (var kv in Actions)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                    string key = kv.Key.Trim().ToLowerInvariant();
                    if (!JadeLiveTuning.IsKnownActionKey(key)) continue;
                    sanitizedActions[key] = kv.Value.Sanitize();
                }
            }

            return new JadeLiveTuningConfig
            {
                Format = JadeLiveTuning.FormatLiveTuning,
                Revision = Math.Max(0, Revision),
                Enabled = Enabled,
                StudioReloadNonce = Math.Max(0, StudioReloadNonce),
                GlobalSpeedScale = JadeLiveTuning.ClampFinite(GlobalSpeedScale, JadeLiveTuning.MinSpeedScale, JadeLiveTuning.MaxSpeedScale, 1.0),
                RespectCharacterSpeedStats = RespectCharacterSpeedStats,
                CharacterSpeedStatWeight = JadeLiveTuning.ClampFinite(CharacterSpeedStatWeight, JadeLiveTuning.MinSpeedStatWeight, JadeLiveTuning.MaxSpeedStatWeight, 1.0),
                TestSpeedStatBonus = JadeLiveTuning.ClampFinite(TestSpeedStatBonus, JadeLiveTuning.MinTestSpeedStatBonus, JadeLiveTuning.MaxTestSpeedStatBonus, 0.0),
                Collider = (Collider ?? JadeLiveColliderConfig.Default).Sanitize(),
                Actions = sanitizedActions,
            };
        }

        internal bool TryGetAction(string actionKey, out JadeLiveActionConfig action)
        {
            if (Actions != null && !string.IsNullOrWhiteSpace(actionKey) &&
                Actions.TryGetValue(actionKey, out var found) && found != null)
            {
                action = found;
                return true;
            }
            action = JadeLiveActionConfig.Default;
            return false;
        }
    }

    internal sealed record JadeLiveHeroTelemetry
    {
        public double StatSpeed { get; init; } = 1.0;
        public double StatAttackSpeed { get; init; } = 1.0;
        public double StatStartupSpeed { get; init; } = 1.0;
        public double StatRecoverySpeed { get; init; } = 1.0;
        public double StatMovementSpeed { get; init; } = 1.0;
        public double EffectiveSpeedScale { get; init; } = 1.0;
    }

    internal sealed record JadeLiveLastActionTelemetry
    {
        public string ClipId { get; init; } = "";
        public string ActionGuidHex { get; init; } = "";
        public double SpeedScalar { get; init; } = 1.0;
        public double DurationSec { get; init; } = 0.0;
        public double RootDeltaZ { get; init; } = 0.0;
        public int HitWindowCount { get; init; } = 0;
        public string? AppliedAtUtc { get; init; } = null;
    }

    internal sealed record JadeLiveStatusReport
    {
        public string Format { get; init; } = JadeLiveTuning.FormatLiveStatus;
        public string UpdatedUtc { get; init; } = "";
        public string PluginVersion { get; init; } = JadeStaffPolicy.Version;
        public bool WorldReady { get; init; } = false;
        public bool Studio254fLoaded { get; init; } = false;
        public string? Studio254fUpdatedUtc { get; init; } = null;
        public int AppliedRevision { get; init; } = 0;
        public int AppliedStudioNonce { get; init; } = 0;
        public int ApplyCount { get; init; } = 0;
        public bool PendingApply { get; init; } = false;
        public string? LastApplyUtc { get; init; } = null;
        public string? LastError { get; init; } = null;
        public JadeLiveHeroTelemetry Hero { get; init; } = new();
        public JadeLiveLastActionTelemetry? LastAction { get; init; } = null;
    }

    internal static class JadeLiveTuning
    {
        internal const string FormatLiveTuning = "nrfw.jadestaff.live-tuning/1";
        internal const string FormatLiveStatus = "nrfw.jadestaff.live-status/1";
        internal const int MaxConfigBytes = 128 * 1024;

        internal const string PresetBaseline = "baseline";
        internal const string PresetB2ThrustFeel = "b2-thrust-feel";
        internal const string PresetFastAggressive = "fast-aggressive";

        // Canonical distinct action keys (all 14 moves; Plunge Slam & Rune Staff Slam are distinct keys here).
        internal const string KeyJadeB1 = "jade_b1";
        internal const string KeyJadeB2 = "jade_b2";
        internal const string KeyJadeB2124 = "jade_b2124";
        internal const string KeyJadeB2124Kicks = "jade_b2124_kicks";
        internal const string KeyChargeD2 = "jade_charge_d2";
        internal const string KeyRunShadowKick = "jade_run_shadow_kick";
        internal const string KeyRollTrip = "jade_roll_trip";
        internal const string KeyQuickstepStrike = "jade_quickstep_strike";
        internal const string KeyPlungeSlam = "jade_plunge_slam";
        internal const string KeyParry = "jade_parry";
        internal const string KeyRazorRang1 = "jade_razorrang_1";
        internal const string KeyRazorRang2 = "jade_razorrang_2";
        internal const string KeySpinningBo = "jade_spinning_bo";
        internal const string KeyStaffSlam = "jade_staff_slam";

        internal static readonly string[] AllActionKeys =
        {
            KeyJadeB1,
            KeyJadeB2,
            KeyJadeB2124,
            KeyJadeB2124Kicks,
            KeyChargeD2,
            KeyRunShadowKick,
            KeyRollTrip,
            KeyQuickstepStrike,
            KeyPlungeSlam,
            KeyParry,
            KeyRazorRang1,
            KeyRazorRang2,
            KeySpinningBo,
            KeyStaffSlam,
        };

        // Clamping bounds (1:1 shared IPC contract with CerimStudio liveTuningApi.mjs / liveTuning.ts).
        internal const double MinSpeedScale = 0.40;
        internal const double MaxSpeedScale = 2.20;
        internal const double MinSpeedStatWeight = 0.0;
        internal const double MaxSpeedStatWeight = 2.0;
        internal const double MinTestSpeedStatBonus = -0.50;
        internal const double MaxTestSpeedStatBonus = 1.50;
        internal const double MinRootMotionScale = 0.0;
        internal const double MaxRootMotionScale = 3.5;
        internal const double MinExtraForwardMeters = -1.0;
        internal const double MaxExtraForwardMeters = 3.0;
        internal const double MinOptimalDistance = 0.0;
        internal const double MaxOptimalDistance = 4.5;
        internal const double DefaultOptimalDistanceToTarget = 1.65;
        internal const double MinRotateAngularVelocity = 0.0;
        internal const double MaxRotateAngularVelocity = 1440.0;
        internal const int MinFrameOffset = -12;
        internal const int MaxFrameOffset = 12;
        internal const double MinKickbackMulti = 0.0;
        internal const double MaxKickbackMulti = 3.0;
        internal const double MinPoiseOrStagger = 0.0;
        internal const double MaxPoiseOrStagger = 100.0;
        internal const double MinDamageCompoundingMod = -0.9;
        internal const double MaxDamageCompoundingMod = 2.0;

        internal const double MinColliderExtentXZ = 0.05;
        internal const double MaxColliderExtentXZ = 1.0;
        internal const double MinDefaultColliderExtentY = 0.2;
        internal const double MaxDefaultColliderExtentY = 2.5;
        internal const double MinThrustTipExtentY = 0.15;
        internal const double MaxThrustTipExtentY = 1.8;
        internal const double MinColliderOffsetY = -1.5;
        internal const double MaxColliderOffsetY = 1.5;

        internal const double DefaultThrustTipExtentX = 0.22;
        internal const double DefaultThrustTipExtentY = 0.50;
        internal const double DefaultThrustTipExtentZ = 0.22;
        internal const double DefaultThrustTipOffsetY = 0.44;
        internal const double CenteredStaffDefaultOffsetY = -1.42;

        internal const double MinEffectiveRegionSpeed = 0.30;
        internal const double MaxEffectiveRegionSpeed = 3.50;

        // Canonical enum strings (1:1 shared IPC contract).
        internal const string DirRight = "Right";
        internal const string DirLeft = "Left";
        internal const string DirThrust = "Thrust";
        internal const string DirOverhead = "Overhead";
        internal const string DirUpwards = "Upwards";

        internal const string VisCrushLight = "CrushLight";
        internal const string VisCrushHeavy = "CrushHeavy";
        internal const string VisSlashLight = "SlashLight";
        internal const string VisSlashHeavy = "SlashHeavy";

        internal static readonly string[] ValidAttackDirections = { DirRight, DirLeft, DirThrust, DirOverhead, DirUpwards };
        internal static readonly string[] ValidVisualTypes = { VisCrushLight, VisCrushHeavy, VisSlashLight, VisSlashHeavy };

        private static readonly HashSet<string> KnownActionKeySet = new(AllActionKeys, StringComparer.Ordinal);

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };

        private static readonly JadeLiveTuningConfig CachedBaseline = BuildBaselinePreset();

        // ---- File Paths -----------------------------------------------------------------------

        internal static string DirectoryFor(string localAppData) =>
            Path.Combine(localAppData, "NRFW", "JadeStaff");

        internal static string ConfigPathFor(string localAppData) =>
            Path.Combine(DirectoryFor(localAppData), "live-tuning.json");

        internal static string StatusPathFor(string localAppData) =>
            Path.Combine(DirectoryFor(localAppData), "live-status.json");

        // ---- Action Key <-> GUID Mapping (all 14 distinct actions) ----------------------------

        internal static bool IsKnownActionKey(string? key) =>
            !string.IsNullOrEmpty(key) && KnownActionKeySet.Contains(key);

        internal static bool TryGetRuntimeActionKey(long actionGuid, out string actionKey, out bool speedOnly)
        {
            // One pace control for the shared D2 take. Never alias its hit profile in the editor.
            speedOnly = actionGuid == JadeStaffPolicy.ActionChargeEarlyGuid;
            return TryGetActionKeyForGuid(speedOnly ? JadeStaffPolicy.ActionChargeD2Guid : actionGuid, out actionKey);
        }

        internal static bool TryGetActionKeyForGuid(long actionGuid, out string actionKey)
        {
            switch (actionGuid)
            {
                case JadeStaffPolicy.ActionJadeB1Guid: actionKey = KeyJadeB1; return true;
                case JadeStaffPolicy.ActionJadeB2Guid: actionKey = KeyJadeB2; return true;
                case JadeStaffPolicy.ActionJadeB2124Guid: actionKey = KeyJadeB2124; return true;
                case JadeStaffPolicy.ActionJadeB2124KicksGuid: actionKey = KeyJadeB2124Kicks; return true;
                case JadeStaffPolicy.ActionChargeD2Guid: actionKey = KeyChargeD2; return true;
                case JadeStaffPolicy.ActionRunShadowKickGuid: actionKey = KeyRunShadowKick; return true;
                case JadeStaffPolicy.ActionRollTripGuid: actionKey = KeyRollTrip; return true;
                case JadeStaffPolicy.ActionQuickstepStrikeGuid: actionKey = KeyQuickstepStrike; return true;
                case JadeStaffPolicy.ActionPlungeSlamGuid: actionKey = KeyPlungeSlam; return true;
                case JadeStaffPolicy.ActionParryGuid: actionKey = KeyParry; return true;
                case JadeStaffPolicy.ActionRazorRang1Guid: actionKey = KeyRazorRang1; return true;
                case JadeStaffPolicy.ActionRazorRang2Guid: actionKey = KeyRazorRang2; return true;
                case JadeStaffPolicy.ActionRuneSpinningBoGuid: actionKey = KeySpinningBo; return true;
                case JadeStaffPolicy.ActionRuneStaffSlamGuid: actionKey = KeyStaffSlam; return true;
                default: actionKey = ""; return false;
            }
        }

        internal static bool TryGetGuidForActionKey(string? actionKey, out long actionGuid)
        {
            if (string.IsNullOrWhiteSpace(actionKey))
            {
                actionGuid = 0;
                return false;
            }
            switch (actionKey.Trim().ToLowerInvariant())
            {
                case KeyJadeB1: actionGuid = JadeStaffPolicy.ActionJadeB1Guid; return true;
                case KeyJadeB2: actionGuid = JadeStaffPolicy.ActionJadeB2Guid; return true;
                case KeyJadeB2124: actionGuid = JadeStaffPolicy.ActionJadeB2124Guid; return true;
                case KeyJadeB2124Kicks: actionGuid = JadeStaffPolicy.ActionJadeB2124KicksGuid; return true;
                case KeyChargeD2: actionGuid = JadeStaffPolicy.ActionChargeD2Guid; return true;
                case KeyRunShadowKick: actionGuid = JadeStaffPolicy.ActionRunShadowKickGuid; return true;
                case KeyRollTrip: actionGuid = JadeStaffPolicy.ActionRollTripGuid; return true;
                case KeyQuickstepStrike: actionGuid = JadeStaffPolicy.ActionQuickstepStrikeGuid; return true;
                case KeyPlungeSlam: actionGuid = JadeStaffPolicy.ActionPlungeSlamGuid; return true;
                case KeyParry: actionGuid = JadeStaffPolicy.ActionParryGuid; return true;
                case KeyRazorRang1: actionGuid = JadeStaffPolicy.ActionRazorRang1Guid; return true;
                case KeyRazorRang2: actionGuid = JadeStaffPolicy.ActionRazorRang2Guid; return true;
                case KeySpinningBo: actionGuid = JadeStaffPolicy.ActionRuneSpinningBoGuid; return true;
                case KeyStaffSlam: actionGuid = JadeStaffPolicy.ActionRuneStaffSlamGuid; return true;
                default: actionGuid = 0; return false;
            }
        }

        internal static string GetMotionClipIdForActionKey(string actionKey) =>
            string.Equals(actionKey, KeyPlungeSlam, StringComparison.OrdinalIgnoreCase)
                ? JadeStaffPolicy.ClipPlungeSlam
                : actionKey;

        // ---- Enum & Value Normalization -------------------------------------------------------

        internal static double ClampFinite(double value, double min, double max, double fallback) =>
            double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

        internal static string NormalizeAttackDirection(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DirRight;
            string t = raw.Trim();
            for (int i = 0; i < ValidAttackDirections.Length; ++i)
            {
                if (string.Equals(t, ValidAttackDirections[i], StringComparison.OrdinalIgnoreCase))
                    return ValidAttackDirections[i];
            }
            return DirRight;
        }

        internal static string NormalizeVisualType(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return VisCrushLight;
            string t = raw.Trim();
            for (int i = 0; i < ValidVisualTypes.Length; ++i)
            {
                if (string.Equals(t, ValidVisualTypes[i], StringComparison.OrdinalIgnoreCase))
                    return ValidVisualTypes[i];
            }
            return VisCrushLight;
        }

        internal const int AttackDirectionOmnidirectional = 0;
        internal const int AttackDirectionThrust = 1;
        internal const int AttackDirectionLeft = 2;
        internal const int AttackDirectionRight = 3;
        internal const int AttackDirectionOverhead = 4;

        internal static int MapAttackDirectionToInt(string? dir) => NormalizeAttackDirection(dir) switch
        {
            DirThrust => AttackDirectionThrust,
            DirLeft => AttackDirectionLeft,
            DirOverhead => AttackDirectionOverhead,
            DirUpwards => AttackDirectionOverhead, // Il2CppQuantum.AttackDirection has no Upwards member
            _ => AttackDirectionRight,
        };

        internal static bool IsHitEqual(JadeLiveHitConfig? a, JadeLiveHitConfig? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            return a.SubDamageId == b.SubDamageId &&
                   a.StartFrameOffset == b.StartFrameOffset &&
                   a.EndFrameOffset == b.EndFrameOffset &&
                   Math.Abs(a.KickbackMulti - b.KickbackMulti) <= 1e-5 &&
                   Math.Abs(a.BasePoiseOffset - b.BasePoiseOffset) <= 1e-5 &&
                   Math.Abs(a.BaseStaggerOffset - b.BaseStaggerOffset) <= 1e-5 &&
                   Math.Abs(a.DamageCompoundingMod - b.DamageCompoundingMod) <= 1e-5 &&
                   a.KnockDown == b.KnockDown &&
                   string.Equals(NormalizeAttackDirection(a.AttackDirection), NormalizeAttackDirection(b.AttackDirection), StringComparison.Ordinal) &&
                   string.Equals(NormalizeVisualType(a.VisualType), NormalizeVisualType(b.VisualType), StringComparison.Ordinal) &&
                   a.UseThrustTipCollider == b.UseThrustTipCollider;
        }

        internal static bool IsMovementEqual(JadeLiveMovementConfig? a, JadeLiveMovementConfig? b)
        {
            var ma = a ?? JadeLiveMovementConfig.Default;
            var mb = b ?? JadeLiveMovementConfig.Default;
            return ma.OverrideMovement == mb.OverrideMovement &&
                   Math.Abs(ma.RootMotionScale - mb.RootMotionScale) <= 1e-5 &&
                   ma.DisableOptimalDistance == mb.DisableOptimalDistance &&
                   Math.Abs(ma.OptimalDistanceToTarget - mb.OptimalDistanceToTarget) <= 1e-5 &&
                   ma.UseLinearRootMotionStretch == mb.UseLinearRootMotionStretch &&
                   Math.Abs(ma.RotateToTargetAngularVelocity - mb.RotateToTargetAngularVelocity) <= 1e-5;
        }

        internal static bool IsActionUnchangedFromBaseline(string actionKey, JadeLiveActionConfig? actCfg)
        {
            if (actCfg == null) return true;
            if (!CachedBaseline.TryGetAction(actionKey, out var baseAct)) return false;

            if (Math.Abs(actCfg.SpeedScale - baseAct.SpeedScale) > 1e-5 ||
                Math.Abs(actCfg.RmForwardScale - baseAct.RmForwardScale) > 1e-5 ||
                actCfg.ClampBackwardRm != baseAct.ClampBackwardRm ||
                Math.Abs(actCfg.ExtraForwardMeters - baseAct.ExtraForwardMeters) > 1e-5 ||
                actCfg.ThrustAudio != baseAct.ThrustAudio ||
                !IsMovementEqual(actCfg.Movement, baseAct.Movement))
            {
                return false;
            }

            if (actCfg.Hits == null) return true;
            var baseHits = baseAct.Hits ?? Array.Empty<JadeLiveHitConfig>();
            if (actCfg.Hits.Length != baseHits.Length) return false;
            for (int i = 0; i < actCfg.Hits.Length; ++i)
            {
                if (!IsHitEqual(actCfg.Hits[i], baseHits[i]))
                    return false;
            }
            return true;
        }

        internal static bool ShouldApplyLiveHitOverrides(
            string actionKey,
            JadeLiveActionConfig? actCfg,
            JadeLiveHitConfig? liveHit,
            bool isStudioInclusive)
        {
            if (actCfg == null || liveHit == null) return false;
            // Untouched action matching baseline verbatim preserves exact built-in ResolveHitImpactTuning,
            // mobility AttackDirections, and SeismicCrushCascade anti-double-damage caps.
            if (IsActionUnchangedFromBaseline(actionKey, actCfg)) return false;
            if (actionKey == KeyChargeD2 && IsHitEqual(liveHit, GetBaselineHit(actionKey, liveHit.SubDamageId)))
                return false;
            // In non-Studio 4-hit B2124 mode, subDamageId=3 is the full knockdown finisher rather than a legacy
            // 5-hit RightFoot entry; if hit 3 carries legacy RightFoot baseline values, preserve the 4-hit finisher.
            if (!isStudioInclusive &&
                string.Equals(actionKey, KeyJadeB2124, StringComparison.Ordinal) &&
                liveHit.SubDamageId == 3 &&
                !liveHit.KnockDown &&
                Math.Abs(liveHit.DamageCompoundingMod - (-0.55)) <= 1e-5)
            {
                return false;
            }
            return true;
        }

        // The serialized generic hit has Right/26 where D2 registers Overhead/36.
        // Preserve the actual strike when a user only moves the window or changes the collider.
        internal static bool PreserveChargeStrike(string actionKey, JadeLiveHitConfig hit)
        {
            if (actionKey != KeyChargeD2 || GetBaselineHit(actionKey, hit.SubDamageId) is not { } original)
                return false;
            return IsHitEqual(original, hit with
            {
                StartFrameOffset = original.StartFrameOffset,
                EndFrameOffset = original.EndFrameOffset,
                UseThrustTipCollider = original.UseThrustTipCollider,
            });
        }

        internal static bool ShouldPreserveCascadeDamageCap(string actionKey, JadeLiveHitConfig liveHit)
        {
            if (!string.Equals(actionKey, KeyPlungeSlam, StringComparison.Ordinal) &&
                !string.Equals(actionKey, KeyStaffSlam, StringComparison.Ordinal))
                return false;
            var baseHit = GetBaselineHit(actionKey, liveHit.SubDamageId);
            return baseHit != null && Math.Abs(liveHit.DamageCompoundingMod - baseHit.DamageCompoundingMod) <= 1e-5;
        }

        internal static int MapVisualTypeToInt(string? visualType) => NormalizeVisualType(visualType) switch
        {
            VisSlashLight => JadeStaffPolicy.DamageVisualSlashLight,
            VisSlashHeavy => JadeStaffPolicy.DamageVisualSlashHeavy,
            VisCrushHeavy => JadeStaffPolicy.DamageVisualCrushHeavy,
            _ => JadeStaffPolicy.DamageVisualCrushLight,
        };

        internal static string MapIntToVisualType(int damageVisualType) => damageVisualType switch
        {
            JadeStaffPolicy.DamageVisualSlashLight => VisSlashLight,
            JadeStaffPolicy.DamageVisualSlashHeavy => VisSlashHeavy,
            JadeStaffPolicy.DamageVisualCrushHeavy => VisCrushHeavy,
            _ => VisCrushLight,
        };

        internal static bool? B2ThrustAudioOverride(JadeLiveTuningConfig? config) =>
            config is { Enabled: true } && config.TryGetAction(KeyJadeB2, out var b2) ? b2.ThrustAudioOverride : null;

        internal static bool ResolveB2ThrustAudioEnabled(JadeLiveTuningConfig? config) =>
            B2ThrustAudioOverride(config) == true;

        internal static bool CanApplyStudioReloadClips(
            Func<long, bool>? hasRegisteredAction,
            JadeMotionClip[]? clips,
            out string? error)
        {
            error = null;
            if (hasRegisteredAction == null || clips == null || clips.Length == 0)
            {
                error = "Studio 254F reload skipped: invalid session or empty clip set.";
                return false;
            }

            for (int i = 0; i < clips.Length; ++i)
            {
                string? id = clips[i]?.ClipId;
                long requiredGuid = id switch
                {
                    JadeStaffPolicy.ClipJadeB1 => JadeStaffPolicy.ActionJadeB1Guid,
                    JadeStaffPolicy.ClipJadeB2 => JadeStaffPolicy.ActionJadeB2Guid,
                    JadeStaffPolicy.ClipJadeB2124 => JadeStaffPolicy.ActionJadeB2124Guid,
                    JadeStaffPolicy.ClipJadeB2124Kicks => JadeStaffPolicy.ActionJadeB2124KicksGuid,
                    _ => 0L,
                };
                if (requiredGuid != 0L && !hasRegisteredAction(requiredGuid))
                {
                    error = "Studio 254F reload skipped: action for clip '" + id +
                            "' is not registered in this session; re-enter the world to activate 4-stage Studio 254F.";
                    return false;
                }
            }
            return true;
        }

        // ---- Built-in Presets (1:1 synchronized with CerimStudio T-191) -----------------------

        internal static JadeLiveTuningConfig CreatePreset(string? name) => (name ?? "").Trim().ToLowerInvariant() switch
        {
            PresetB2ThrustFeel => CreateB2ThrustFeelPreset(),
            PresetFastAggressive => CreateFastAggressivePreset(),
            _ => CreateBaselinePreset(),
        };

        internal static JadeLiveTuningConfig CreateBaselinePreset() => BuildBaselinePreset();

        internal static JadeLiveHitConfig? GetBaselineHit(string actionKey, int subDamageId)
        {
            if (!CachedBaseline.TryGetAction(actionKey, out var act) || act.Hits == null)
                return null;
            for (int i = 0; i < act.Hits.Length; ++i)
            {
                if (act.Hits[i].SubDamageId == subDamageId)
                    return act.Hits[i];
            }
            return null;
        }

        private static JadeLiveActionConfig ActionFromPolicySpec(JadeActionTimingSpec spec)
        {
            var hits = new JadeLiveHitConfig[spec.HitWindows.Length];
            for (int i = 0; i < spec.HitWindows.Length; ++i)
            {
                var h = spec.HitWindows[i];
                hits[i] = new JadeLiveHitConfig
                {
                    SubDamageId = h.SubDamageId,
                    StartFrameOffset = 0,
                    EndFrameOffset = 0,
                    KickbackMulti = h.KickbackMulti,
                    BasePoiseOffset = h.BasePoiseOffset,
                    BaseStaggerOffset = h.BasePoiseOffset * 0.5,
                    DamageCompoundingMod = h.DamageCompoundingMod,
                    KnockDown = h.KnockDown,
                    AttackDirection = DirRight,
                    VisualType = MapIntToVisualType(h.DamageVisualType),
                    UseThrustTipCollider = false,
                };
            }

            return new JadeLiveActionConfig
            {
                SpeedScale = 1.0,
                RmForwardScale = 1.0,
                ClampBackwardRm = JadeStaffPolicy.DefaultClampBackwardRm(spec.ActionGuid),
                ExtraForwardMeters = JadeStaffPolicy.DefaultExtraForwardMeters(spec.ActionGuid),
                ThrustAudio = false,
                Movement = JadeLiveMovementConfig.Default,
                Hits = hits,
            };
        }

        private static JadeLiveTuningConfig BuildBaselinePreset()
        {
            var b2124Base = JadeStaffPolicy.DefaultB2124Spec;
            // Stage 3 Spin owns the 1st sweep + overhead spin (0..1); Stage 4 Kicks owns 2nd sweep + RightFoot + LeftFoot (0..2).
            // In non-Studio fallback, subDamageId=2..3 have no entry here so ApplyActionHits preserves built-in hits.
            var b2124Hits = new[]
            {
                new JadeLiveHitConfig
                {
                    SubDamageId = 0,
                    KickbackMulti = b2124Base.HitWindows[0].KickbackMulti,
                    BasePoiseOffset = b2124Base.HitWindows[0].BasePoiseOffset,
                    BaseStaggerOffset = b2124Base.HitWindows[0].BasePoiseOffset * 0.5,
                    DamageCompoundingMod = b2124Base.HitWindows[0].DamageCompoundingMod,
                    KnockDown = b2124Base.HitWindows[0].KnockDown,
                    AttackDirection = DirLeft,
                    VisualType = MapIntToVisualType(b2124Base.HitWindows[0].DamageVisualType),
                    UseThrustTipCollider = false,
                },
                new JadeLiveHitConfig
                {
                    SubDamageId = 1,
                    KickbackMulti = b2124Base.HitWindows[1].KickbackMulti,
                    BasePoiseOffset = b2124Base.HitWindows[1].BasePoiseOffset,
                    BaseStaggerOffset = b2124Base.HitWindows[1].BasePoiseOffset * 0.5,
                    DamageCompoundingMod = b2124Base.HitWindows[1].DamageCompoundingMod,
                    KnockDown = b2124Base.HitWindows[1].KnockDown,
                    AttackDirection = DirRight,
                    VisualType = MapIntToVisualType(b2124Base.HitWindows[1].DamageVisualType),
                    UseThrustTipCollider = false,
                },
            };

            var kicksHits = new[]
            {
                new JadeLiveHitConfig
                {
                    SubDamageId = 0,
                    KickbackMulti = 0.35,
                    BasePoiseOffset = 20.0,
                    BaseStaggerOffset = 12.5,
                    DamageCompoundingMod = -0.32,
                    KnockDown = false,
                    AttackDirection = DirLeft,
                    VisualType = VisCrushHeavy,
                    UseThrustTipCollider = false,
                },
                new JadeLiveHitConfig
                {
                    SubDamageId = 1,
                    KickbackMulti = 0.35,
                    BasePoiseOffset = 20.0,
                    BaseStaggerOffset = 12.5,
                    DamageCompoundingMod = -0.55,
                    KnockDown = false,
                    AttackDirection = DirThrust,
                    VisualType = VisCrushLight,
                    UseThrustTipCollider = false,
                },
                new JadeLiveHitConfig
                {
                    SubDamageId = 2,
                    KickbackMulti = 1.45,
                    BasePoiseOffset = 38.0,
                    BaseStaggerOffset = 26.0,
                    DamageCompoundingMod = -0.30,
                    KnockDown = true,
                    AttackDirection = DirOverhead,
                    VisualType = VisCrushHeavy,
                    UseThrustTipCollider = false,
                },
            };

            var actions = new Dictionary<string, JadeLiveActionConfig>(StringComparer.Ordinal)
            {
                [KeyJadeB1] = ActionFromPolicySpec(JadeStaffPolicy.DefaultB1Spec),
                [KeyJadeB2] = ActionFromPolicySpec(JadeStaffPolicy.DefaultB2Spec),
                [KeyJadeB2124] = new JadeLiveActionConfig
                {
                    SpeedScale = 1.0,
                    RmForwardScale = 1.0,
                    ClampBackwardRm = true,
                    ExtraForwardMeters = JadeStaffPolicy.DefaultExtraForwardMeters(JadeStaffPolicy.ActionJadeB2124Guid),
                    ThrustAudio = false,
                    Movement = JadeLiveMovementConfig.Default,
                    Hits = b2124Hits,
                },
                [KeyJadeB2124Kicks] = new JadeLiveActionConfig
                {
                    SpeedScale = 1.0,
                    RmForwardScale = 1.0,
                    ClampBackwardRm = true,
                    ExtraForwardMeters = JadeStaffPolicy.DefaultExtraForwardMeters(JadeStaffPolicy.ActionJadeB2124KicksGuid),
                    ThrustAudio = false,
                    Movement = JadeLiveMovementConfig.Default,
                    Hits = kicksHits,
                },
                [KeyChargeD2] = ActionFromPolicySpec(JadeStaffPolicy.DefaultChargeD2Spec),
                [KeyRunShadowKick] = ActionFromPolicySpec(JadeStaffPolicy.DefaultRunShadowKickSpec),
                [KeyRollTrip] = ActionFromPolicySpec(JadeStaffPolicy.DefaultRollTripSpec),
                [KeyQuickstepStrike] = ActionFromPolicySpec(JadeStaffPolicy.DefaultQuickstepStrikeSpec),
                [KeyPlungeSlam] = ActionFromPolicySpec(JadeStaffPolicy.DefaultPlungeSlamSpec),
                [KeyParry] = ActionFromPolicySpec(JadeStaffPolicy.DefaultParrySpec),
                [KeyRazorRang1] = ActionFromPolicySpec(JadeStaffPolicy.DefaultRazorRang1Spec),
                [KeyRazorRang2] = ActionFromPolicySpec(JadeStaffPolicy.DefaultRazorRang2Spec),
                [KeySpinningBo] = ActionFromPolicySpec(JadeStaffPolicy.DefaultSpinningBoSpec),
                [KeyStaffSlam] = ActionFromPolicySpec(JadeStaffPolicy.DefaultStaffSlamSpec),
            };

            return new JadeLiveTuningConfig
            {
                Format = FormatLiveTuning,
                Revision = 0,
                Enabled = true,
                StudioReloadNonce = 0,
                GlobalSpeedScale = 1.0,
                RespectCharacterSpeedStats = true,
                CharacterSpeedStatWeight = 1.0,
                TestSpeedStatBonus = 0.0,
                Collider = JadeLiveColliderConfig.Default,
                Actions = actions,
            };
        }

        internal static JadeLiveTuningConfig CreateB2ThrustFeelPreset()
        {
            var baseCfg = BuildBaselinePreset();
            var actions = new Dictionary<string, JadeLiveActionConfig>(baseCfg.Actions!, StringComparer.Ordinal);

            actions[KeyJadeB1] = actions[KeyJadeB1] with
            {
                ClampBackwardRm = true,
                ExtraForwardMeters = 0.15,
            };

            actions[KeyJadeB2] = actions[KeyJadeB2] with
            {
                SpeedScale = 1.08,
                RmForwardScale = 1.35,
                ClampBackwardRm = true,
                ExtraForwardMeters = 0.45,
                ThrustAudio = true,
                Movement = new JadeLiveMovementConfig
                {
                    OverrideMovement = true,
                    RootMotionScale = 1.25,
                    DisableOptimalDistance = false,
                    OptimalDistanceToTarget = 1.35,
                    UseLinearRootMotionStretch = true,
                    RotateToTargetAngularVelocity = 540.0,
                },
                Hits = new[]
                {
                    new JadeLiveHitConfig
                    {
                        SubDamageId = 0,
                        KickbackMulti = 0.42,
                        BasePoiseOffset = 10.0,
                        BaseStaggerOffset = 6.0,
                        DamageCompoundingMod = -0.42,
                        KnockDown = false,
                        AttackDirection = DirThrust,
                        VisualType = VisCrushLight,
                        UseThrustTipCollider = true,
                    },
                    new JadeLiveHitConfig
                    {
                        SubDamageId = 1,
                        KickbackMulti = 0.48,
                        BasePoiseOffset = 13.0,
                        BaseStaggerOffset = 7.5,
                        DamageCompoundingMod = -0.40,
                        KnockDown = false,
                        AttackDirection = DirThrust,
                        VisualType = VisCrushLight,
                        UseThrustTipCollider = true,
                    },
                    new JadeLiveHitConfig
                    {
                        SubDamageId = 2,
                        KickbackMulti = 1.20,
                        BasePoiseOffset = 24.0,
                        BaseStaggerOffset = 13.0,
                        DamageCompoundingMod = -0.05,
                        KnockDown = false,
                        AttackDirection = DirThrust,
                        VisualType = VisCrushHeavy,
                        UseThrustTipCollider = true,
                    },
                },
            };

            actions[KeyJadeB2124] = actions[KeyJadeB2124] with
            {
                ClampBackwardRm = true,
                RmForwardScale = 1.10,
            };

            return baseCfg with
            {
                Collider = JadeLiveColliderConfig.Default with { DefaultOffsetY = CenteredStaffDefaultOffsetY },
                Actions = actions,
            };
        }

        internal static JadeLiveTuningConfig CreateFastAggressivePreset()
        {
            var baseCfg = BuildBaselinePreset();
            var actions = new Dictionary<string, JadeLiveActionConfig>(baseCfg.Actions!, StringComparer.Ordinal);

            actions[KeyJadeB1] = actions[KeyJadeB1] with
            {
                SpeedScale = 1.10,
                RmForwardScale = 1.20,
                ClampBackwardRm = true,
                ExtraForwardMeters = 0.25,
            };

            actions[KeyJadeB2] = actions[KeyJadeB2] with
            {
                SpeedScale = 1.15,
                RmForwardScale = 1.45,
                ClampBackwardRm = true,
                ExtraForwardMeters = 0.55,
                ThrustAudio = true,
                Movement = new JadeLiveMovementConfig
                {
                    OverrideMovement = true,
                    RootMotionScale = 1.35,
                    DisableOptimalDistance = false,
                    OptimalDistanceToTarget = 1.25,
                    UseLinearRootMotionStretch = true,
                    RotateToTargetAngularVelocity = 720.0,
                },
                Hits = new[]
                {
                    new JadeLiveHitConfig
                    {
                        SubDamageId = 0,
                        KickbackMulti = 0.35,
                        BasePoiseOffset = 10.0,
                        BaseStaggerOffset = 6.0,
                        DamageCompoundingMod = -0.42,
                        KnockDown = false,
                        AttackDirection = DirThrust,
                        VisualType = VisCrushLight,
                        UseThrustTipCollider = true,
                    },
                    new JadeLiveHitConfig
                    {
                        SubDamageId = 1,
                        KickbackMulti = 0.40,
                        BasePoiseOffset = 13.0,
                        BaseStaggerOffset = 7.5,
                        DamageCompoundingMod = -0.40,
                        KnockDown = false,
                        AttackDirection = DirThrust,
                        VisualType = VisCrushLight,
                        UseThrustTipCollider = true,
                    },
                    new JadeLiveHitConfig
                    {
                        SubDamageId = 2,
                        KickbackMulti = 1.15,
                        BasePoiseOffset = 24.0,
                        BaseStaggerOffset = 13.0,
                        DamageCompoundingMod = -0.05,
                        KnockDown = false,
                        AttackDirection = DirThrust,
                        VisualType = VisCrushHeavy,
                        UseThrustTipCollider = true,
                    },
                },
            };

            actions[KeyJadeB2124] = actions[KeyJadeB2124] with
            {
                SpeedScale = 1.10,
                RmForwardScale = 1.20,
                ClampBackwardRm = true,
                ExtraForwardMeters = 0.45,
            };

            actions[KeyJadeB2124Kicks] = actions[KeyJadeB2124Kicks] with
            {
                SpeedScale = 1.10,
                RmForwardScale = 1.15,
                ClampBackwardRm = true,
            };

            actions[KeyChargeD2] = actions[KeyChargeD2] with
            {
                SpeedScale = 1.12,
                RmForwardScale = 1.20,
                ClampBackwardRm = true,
                ExtraForwardMeters = 0.25,
            };

            actions[KeyQuickstepStrike] = actions[KeyQuickstepStrike] with
            {
                SpeedScale = 1.12,
                RmForwardScale = 1.25,
                ClampBackwardRm = true,
                ExtraForwardMeters = 0.25,
            };

            actions[KeySpinningBo] = actions[KeySpinningBo] with
            {
                SpeedScale = 1.12,
                RmForwardScale = 1.20,
                ClampBackwardRm = true,
            };

            return baseCfg with
            {
                GlobalSpeedScale = 1.18,
                CharacterSpeedStatWeight = 1.25,
                TestSpeedStatBonus = 0.15,
                Collider = JadeLiveColliderConfig.Default with { DefaultOffsetY = CenteredStaffDefaultOffsetY },
                Actions = actions,
            };
        }

        // ---- JSON Parse / Serialize / Atomic File I/O (Fail-Closed) ---------------------------

        internal static string SerializeConfig(JadeLiveTuningConfig config) =>
            JsonSerializer.Serialize(config.Sanitize(), JsonOptions);

        internal static string SerializeStatus(JadeLiveStatusReport status) =>
            JsonSerializer.Serialize(status, JsonOptions);

        internal static bool TryParseConfig(string? json, out JadeLiveTuningConfig? config, out string? error)
        {
            config = null;
            error = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "live-tuning JSON is empty";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(json) > MaxConfigBytes)
            {
                error = "live-tuning JSON exceeds 128KB limit";
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    error = "live-tuning root must be a JSON object";
                    return false;
                }
                if (!doc.RootElement.TryGetProperty("format", out var fmtProp) ||
                    fmtProp.ValueKind != JsonValueKind.String ||
                    !string.Equals(fmtProp.GetString(), FormatLiveTuning, StringComparison.Ordinal))
                {
                    error = "live-tuning format mismatch (expected " + FormatLiveTuning + ")";
                    return false;
                }

                var raw = JsonSerializer.Deserialize<JadeLiveTuningConfig>(json, JsonOptions);
                if (raw == null)
                {
                    error = "live-tuning deserialized to null";
                    return false;
                }

                config = raw.Sanitize();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        internal static bool TryLoadConfigFile(string path, out JadeLiveTuningConfig? config, out string? error) =>
            TryLoadConfigFile(path, out config, out error, out _);

        internal static bool TryLoadConfigFile(
            string path,
            out JadeLiveTuningConfig? config,
            out string? error,
            out bool isTransientIo)
        {
            config = null;
            error = null;
            isTransientIo = false;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    error = "file not found";
                    return false;
                }
                if (info.Length <= 0 || info.Length > MaxConfigBytes)
                {
                    error = "live-tuning file size out of bounds (" + info.Length + " bytes)";
                    return false;
                }

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs, Encoding.UTF8);
                string text = reader.ReadToEnd();
                return TryParseConfig(text, out config, out error);
            }
            catch (IOException ex)
            {
                isTransientIo = true;
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                isTransientIo = true;
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        internal static bool TryParseStatus(string? json, out JadeLiveStatusReport? status, out string? error)
        {
            status = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "live-status JSON is empty";
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    error = "live-status root must be a JSON object";
                    return false;
                }
                if (!doc.RootElement.TryGetProperty("format", out var fmtProp) ||
                    fmtProp.ValueKind != JsonValueKind.String ||
                    !string.Equals(fmtProp.GetString(), FormatLiveStatus, StringComparison.Ordinal))
                {
                    error = "live-status format mismatch";
                    return false;
                }
                status = JsonSerializer.Deserialize<JadeLiveStatusReport>(json, JsonOptions);
                if (status == null)
                {
                    error = "live-status deserialized to null";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        internal static bool TryWriteStatusAtomic(string path, JadeLiveStatusReport status, out string? error)
        {
            error = null;
            string? tmpPath = null;
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                string payload = SerializeStatus(status);
                tmpPath = path + ".tmp." + Environment.ProcessId;
                File.WriteAllText(tmpPath, payload, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tmpPath, path, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                if (!string.IsNullOrEmpty(tmpPath))
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                }
                return false;
            }
        }

        // ---- Pure Math: Root Motion Curve Adjustment ------------------------------------------

        internal static Vec3[] BuildAdjustedRootMotion(
            ReadOnlySpan<Vec3> rawPositions,
            int totalFrames,
            int startupFrames,
            int activeFrames,
            double fallbackRootDeltaZ,
            double fallbackRootPeakY,
            double rmForwardScale,
            bool clampBackwardRm,
            double extraForwardMeters,
            out double totalDeltaZ)
        {
            int frames = Math.Max(1, totalFrames);
            double fwdScale = ClampFinite(rmForwardScale, MinRootMotionScale, MaxRootMotionScale, 1.0);
            double extraFwd = ClampFinite(extraForwardMeters, MinExtraForwardMeters, MaxExtraForwardMeters, 0.0);
            double fbZ = double.IsFinite(fallbackRootDeltaZ) ? fallbackRootDeltaZ : 0.0;
            double fbY = double.IsFinite(fallbackRootPeakY) ? Math.Max(0.0, fallbackRootPeakY) : 0.0;

            bool hasClipRoot = rawPositions.Length > 0;
            Vec3 origin = hasClipRoot && rawPositions[0].IsFinite ? rawPositions[0] : Vec3.Zero;

            var baseX = new double[frames + 1];
            var baseY = new double[frames + 1];
            var baseZ = new double[frames + 1];
            int lungeEnd = Math.Clamp(startupFrames + activeFrames, 1, frames);

            for (int i = 0; i <= frames; ++i)
            {
                if (hasClipRoot)
                {
                    int idx = Math.Clamp(i, 0, rawPositions.Length - 1);
                    Vec3 p = rawPositions[idx];
                    if (p.IsFinite)
                    {
                        baseX[i] = p.X - origin.X;
                        baseY[i] = Math.Max(0.0, p.Y - origin.Y);
                        baseZ[i] = p.Z - origin.Z;
                    }
                }
                else
                {
                    double u = Math.Clamp(i / (double)lungeEnd, 0.0, 1.0);
                    double smooth = u * u * (3.0 - 2.0 * u);
                    baseX[i] = 0.0;
                    baseZ[i] = fbZ * smooth;
                    if (fbY > 0.0 && i >= 75 && i <= 92)
                    {
                        double ju = (i - 75) / 17.0;
                        baseY[i] = fbY * Math.Sin(ju * Math.PI);
                    }
                }
            }

            var result = new Vec3[frames + 1];
            double cumZ = 0.0;
            for (int i = 0; i <= frames; ++i)
            {
                if (i > 0)
                {
                    double dz = baseZ[i] - baseZ[i - 1];
                    double stepZ = dz > 0.0
                        ? dz * fwdScale
                        : (clampBackwardRm ? 0.0 : dz);
                    cumZ += stepZ;
                }

                double lu = Math.Clamp(i / (double)lungeEnd, 0.0, 1.0);
                double hermite = lu * lu * (3.0 - 2.0 * lu);
                double finalZ = cumZ + extraFwd * hermite;

                double fx = double.IsFinite(baseX[i]) ? baseX[i] : 0.0;
                double fy = double.IsFinite(baseY[i]) ? baseY[i] : 0.0;
                double fz = double.IsFinite(finalZ) ? finalZ : 0.0;
                result[i] = new Vec3((float)fx, (float)fy, (float)fz);
            }

            totalDeltaZ = result[frames].Z;
            return result;
        }

        // ---- Pure Math: Hit Window Frame Offsets ----------------------------------------------

        internal static (int StartFrame, int EndFrame) ResolveHitWindowFrames(
            int baseStart,
            int baseEnd,
            int startOffset,
            int endOffset,
            int totalFrames,
            bool isStudioInclusive)
        {
            int maxFrames = Math.Max(2, totalFrames);
            int minGap = isStudioInclusive ? 0 : 1;
            int sOff = Math.Clamp(startOffset, MinFrameOffset, MaxFrameOffset);
            int eOff = Math.Clamp(endOffset, MinFrameOffset, MaxFrameOffset);

            int maxStart = Math.Max(1, maxFrames - 1 - minGap);
            int start = Math.Clamp(baseStart + sOff, 1, maxStart);
            int end = Math.Clamp(baseEnd + eOff, start + minGap, maxFrames - 1);
            return (start, end);
        }

        // ---- Pure Math: Overall Character Speed & Live TimeScaleRegions -----------------------

        /// <summary>
        /// Computes the speed multiplier contributed by character speed stats + test bonus.
        /// Verified against Quantum StatTypeExtension..cctor (0x5E0B9C0):
        /// - StatType.AttackSpeed (72) uses s_speedDerivedClass (BaseValue=1.0, DependentTypes=[StatType.Speed(71)]),
        ///   so AttackSpeed already combines overall Speed + AttackSpeed with Moon's diminishing-returns curve.
        /// - Native ActionData.TimeScale bypasses AttackSpeed whenever ActionData.Segments is cleared.
        /// Therefore we scale strictly from (statAttackSpeed - 1.0) so overall Speed is never double-counted.
        /// </summary>
        internal static double ComputeCharacterSpeedMultiplier(
            double statSpeed,
            double statAttackSpeed,
            bool respectCharacterSpeedStats,
            double characterSpeedStatWeight,
            double testSpeedStatBonus)
        {
            _ = statSpeed;
            double sAtk = double.IsFinite(statAttackSpeed) ? Math.Clamp(statAttackSpeed, 0.1, 5.0) : 1.0;
            double weight = ClampFinite(characterSpeedStatWeight, MinSpeedStatWeight, MaxSpeedStatWeight, 1.0);
            double bonus = ClampFinite(testSpeedStatBonus, MinTestSpeedStatBonus, MaxTestSpeedStatBonus, 0.0);

            double statDelta = respectCharacterSpeedStats ? (sAtk - 1.0) * weight : 0.0;
            return Math.Clamp(1.0 + statDelta + bonus, 0.40, 2.50);
        }

        internal static JadeTimeScaleRegionSpec[] ResolveLiveTimeScaleRegions(
            JadeActionTimingSpec spec,
            JadeMoveFeelSpec feel,
            double globalSpeedScale,
            double actionSpeedScale,
            double characterSpeedExtraMult = 1.0)
        {
            if (spec.ActionGuid == JadeStaffPolicy.ActionChargeHoldGuid)
                return JadeStaffPolicy.ResolveTimeScaleRegions(spec, feel);

            double gScale = ClampFinite(globalSpeedScale, MinSpeedScale, MaxSpeedScale, 1.0);
            double aScale = ClampFinite(actionSpeedScale, MinSpeedScale, MaxSpeedScale, 1.0);
            double cMult = ClampFinite(characterSpeedExtraMult, 0.40, 2.50, 1.0);
            double combined = Math.Clamp(gScale * aScale * cMult, MinEffectiveRegionSpeed, MaxEffectiveRegionSpeed);

            int totalFrames = Math.Max(1, spec.TotalFrames);

            if (spec.Studio != null)
            {
                // Preserve ChargeHold windup wall-clock safety ONLY on Studio B1 opener (capped <= 1.25x);
                // chained Studio B2, Spin, and Kicks scale smoothly without braking.
                if (spec.ActionGuid == JadeStaffPolicy.ActionJadeB1Guid &&
                    totalFrames > JadeStaffPolicy.ChargeHoldBranchFrame + 2 &&
                    combined > JadeStaffPolicy.StudioB1WindupMaxTimeScale + 0.005)
                {
                    double windupScale = Math.Clamp(combined, JadeStaffPolicy.StudioB1WindupMinTimeScale, JadeStaffPolicy.StudioB1WindupMaxTimeScale);
                    return new[]
                    {
                        new JadeTimeScaleRegionSpec(0, JadeStaffPolicy.ChargeHoldBranchFrame, windupScale,
                            JadeStaffPolicy.FPEasingLinear, 0, JadeStaffPolicy.FPEasingLinear, 0),
                        new JadeTimeScaleRegionSpec(JadeStaffPolicy.ChargeHoldBranchFrame, totalFrames, combined,
                            JadeStaffPolicy.FPEasingLinear, 0, JadeStaffPolicy.FPEasingLinear, 0),
                    };
                }

                return new[]
                {
                    new JadeTimeScaleRegionSpec(0, totalFrames, combined,
                        JadeStaffPolicy.FPEasingLinear, 0, JadeStaffPolicy.FPEasingLinear, 0),
                };
            }

            if (feel.TimeScaleRegions != null && feel.TimeScaleRegions.Length > 0)
            {
                var scaled = new JadeTimeScaleRegionSpec[feel.TimeScaleRegions.Length];
                for (int i = 0; i < feel.TimeScaleRegions.Length; ++i)
                {
                    var r = feel.TimeScaleRegions[i];
                    bool isChargeWindup = JadeStaffPolicy.SupportsChargeHold(spec.ActionGuid) &&
                                          r.StartFrame == 0 &&
                                          r.EndFrame <= JadeStaffPolicy.ChargeHoldBranchFrame;
                    bool isLockedOrbitWindow = (spec.ActionGuid == JadeStaffPolicy.ActionRazorRang1Guid && r.StartFrame == 19 && r.EndFrame == 40) ||
                                               (spec.ActionGuid == JadeStaffPolicy.ActionRazorRang2Guid && r.StartFrame == 30 && r.EndFrame == 51);
                    bool isLockedParryWindow = spec.ActionGuid == JadeStaffPolicy.ActionParryGuid && r.StartFrame == 6 && r.EndFrame == 18;

                    double resolvedBase;
                    if (isLockedOrbitWindow || isLockedParryWindow)
                    {
                        resolvedBase = 1.00;
                    }
                    else if (isChargeWindup)
                    {
                        resolvedBase = Math.Clamp(r.BaseLine * combined, JadeStaffPolicy.ChargeWindupMinTimeScale, JadeStaffPolicy.ChargeWindupMaxTimeScale);
                    }
                    else
                    {
                        resolvedBase = Math.Clamp(r.BaseLine * combined, MinEffectiveRegionSpeed, MaxEffectiveRegionSpeed);
                    }

                    int endFrame = i == feel.TimeScaleRegions.Length - 1
                        ? totalFrames
                        : Math.Min(r.EndFrame, totalFrames);
                    scaled[i] = r with
                    {
                        EndFrame = Math.Max(r.StartFrame + 1, endFrame),
                        BaseLine = resolvedBase,
                    };
                }
                return scaled;
            }

            double singleScale = Math.Clamp(feel.CombatSpeedScale * combined, MinEffectiveRegionSpeed, MaxEffectiveRegionSpeed);
            return new[]
            {
                new JadeTimeScaleRegionSpec(0, totalFrames, singleScale,
                    JadeStaffPolicy.FPEasingLinear, 0, JadeStaffPolicy.FPEasingLinear, 0),
            };
        }
    }
}
