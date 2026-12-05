using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Necromancy
{
    internal readonly record struct LookColor(float R, float G, float B, float A);

    internal readonly record struct LookVector4(float X, float Y, float Z, float W);

    internal sealed record MinionLookProfile(
        LookColor? Tint,
        LookColor? Overlay,
        LookColor? EffectColor,
        LookColor? Emissive,
        float? EffectAmount,
        float? EffectLocalY,
        float? EffectRimPower,
        float? EffectOpacity,
        LookVector4? EffectMaskLocalY,
        LookVector4? EffectMaskUv,
        LookVector4? EffectMaskUv2,
        float? DitheredAlpha,
        LookColor? SmokeColor,
        float? SmokeRate,
        float? SmokeScale,
        LookColor? WispColor,
        float? WispRate,
        float? WispScale,
        LookColor? DustColor,
        float? DustRate);

    internal sealed record MinionLookConfig(bool Ghost, bool Blood, bool Vfx, float RefreshSeconds,
        MinionLookProfile Raise, MinionLookProfile Revive, MinionLookProfile Boss);

    internal static class MinionLookPolicy
    {
        internal static bool KeepTintOnRemove(bool ghost, bool disabling, bool live, ulong owner, ulong binding, bool confirmed) =>
            ghost && !disabling && live && owner != 0 && owner == binding && confirmed;

        private static readonly MinionLookProfile Raise = new(
            new(0.40f, 0.70f, 0.58f, 1f),
            new(0.02f, 0.12f, 0.07f, 0.48f),
            new(0f, 0f, 0f, 1f),
            null,
            0f,
            null,
            null,
            null,
            null,
            null,
            null,
            0.92f,
            new(0.14f, 0.78f, 0.34f, 0.65f),
            5f,
            0.80f,
            new(2.2f, 26f, 9.5f, 1f),
            3f,
            0.22f,
            new(0.9f, 4.2f, 1.8f, 0.78f),
            6f);

        private static readonly MinionLookProfile Revive = new(
            new(0.36f, 0.60f, 0.66f, 1f),
            new(0.025f, 0.085f, 0.11f, 0.48f),
            new(0f, 0f, 0f, 1f),
            null,
            0f,
            null,
            null,
            null,
            null,
            null,
            null,
            0.92f,
            new(0.20f, 0.46f, 0.54f, 0.58f),
            4.5f,
            0.72f,
            new(2.8f, 12.5f, 15.5f, 1f),
            2.2f,
            0.18f,
            new(0.9f, 2.4f, 2.9f, 0.70f),
            5f);

        private static readonly MinionLookProfile Boss = new(
            new(0.42f, 0.72f, 0.60f, 1f),
            new(0.025f, 0.14f, 0.08f, 0.52f),
            new(0f, 0f, 0f, 1f),
            null,
            0f,
            null,
            null,
            null,
            null,
            null,
            null,
            0.92f,
            new(0.14f, 0.82f, 0.36f, 0.68f),
            6f,
            1.0f,
            new(2.4f, 28f, 10.5f, 1f),
            3.5f,
            0.26f,
            new(1.0f, 4.6f, 2.0f, 0.82f),
            7f);

        internal static readonly MinionLookConfig Default = new(true, false, true, 5, Raise, Revive, Boss);

        internal const string DefaultFileText = @"# Minion appearance: ghost or stock.
look = ghost
# Allow minion blood buildup and static blood decals: off or on.
blood = off
# Skeletal smoke and wisp particles: on or off.
vfx = on
# Seconds between ghost material refreshes (0 disables refresh).
refresh_seconds = 5

# Raise base tint (RGB or RGBA, or none).
raise.tint = 0.4,0.7,0.58,1
# Raise pre-lighting overlay lift (keeps PBR shading without flat paint glow).
raise.overlay = 0.02,0.12,0.07,0.48
# Raise effect glow color (explicitly zeroed to clear stock purple).
raise.effect_color = 0,0,0,1
# Raise emissive color.
raise.emissive = none
# Raise effect strength.
raise.effect_amount = 0
# Raise effect opacity along local Y.
raise.effect_local_y = none
# Raise rim Fresnel power.
raise.effect_rim_power = none
# Raise effect opacity multiplier.
raise.effect_opacity = none
# Raise effect mask local Y range (YMin, YMax, Z, W).
raise.effect_mask_local_y = none
# Raise effect mask UV (ScaleX, ScaleY, SpeedX, SpeedY).
raise.effect_mask_uv = none
# Raise effect secondary mask UV (ScaleX, ScaleY, SpeedX, SpeedY).
raise.effect_mask_uv2 = none
# Raise dithered opacity (1 is opaque).
raise.dithered_alpha = 0.92
# Raise skeletal smoke color / emission rate / scale.
raise.smoke_color = 0.14,0.78,0.34,0.65
raise.smoke_rate = 5
raise.smoke_scale = 0.8
# Raise ghostly wisp embers color / emission rate / scale.
raise.wisp_color = 2.2,26,9.5,1
raise.wisp_rate = 3
raise.wisp_scale = 0.22
# Raise fine necrotic dust color / emission rate.
raise.dust_color = 0.9,4.2,1.8,0.78
raise.dust_rate = 6

# Revive base tint.
revive.tint = 0.36,0.6,0.66,1
# Revive pre-lighting overlay lift (muted dark slate-teal).
revive.overlay = 0.025,0.085,0.11,0.48
# Revive effect glow color.
revive.effect_color = 0,0,0,1
# Revive emissive color.
revive.emissive = none
# Revive effect strength.
revive.effect_amount = 0
# Revive effect opacity along local Y.
revive.effect_local_y = none
# Revive rim Fresnel power.
revive.effect_rim_power = none
# Revive effect opacity multiplier.
revive.effect_opacity = none
# Revive effect mask local Y range.
revive.effect_mask_local_y = none
# Revive effect mask UV.
revive.effect_mask_uv = none
# Revive effect secondary mask UV.
revive.effect_mask_uv2 = none
# Revive dithered opacity (1 is opaque).
revive.dithered_alpha = 0.92
# Revive skeletal smoke color / emission rate / scale.
revive.smoke_color = 0.2,0.46,0.54,0.58
revive.smoke_rate = 4.5
revive.smoke_scale = 0.72
# Revive ghostly wisp embers color / emission rate / scale.
revive.wisp_color = 2.8,12.5,15.5,1
revive.wisp_rate = 2.2
revive.wisp_scale = 0.18
# Revive fine necrotic dust color / emission rate.
revive.dust_color = 0.9,2.4,2.9,0.7
revive.dust_rate = 5

# Boss summon base tint.
boss.tint = 0.42,0.72,0.6,1
# Boss summon pre-lighting overlay lift.
boss.overlay = 0.025,0.14,0.08,0.52
# Boss summon effect glow color.
boss.effect_color = 0,0,0,1
# Boss summon emissive color.
boss.emissive = none
# Boss summon effect strength.
boss.effect_amount = 0
# Boss summon effect opacity along local Y.
boss.effect_local_y = none
# Boss summon rim Fresnel power.
boss.effect_rim_power = none
# Boss summon effect opacity multiplier.
boss.effect_opacity = none
# Boss summon effect mask local Y range.
boss.effect_mask_local_y = none
# Boss summon effect mask UV.
boss.effect_mask_uv = none
# Boss summon effect secondary mask UV.
boss.effect_mask_uv2 = none
# Boss summon dithered opacity (1 is opaque).
boss.dithered_alpha = 0.92
# Boss summon skeletal smoke color / emission rate / scale.
boss.smoke_color = 0.14,0.82,0.36,0.68
boss.smoke_rate = 6
boss.smoke_scale = 1
# Boss summon ghostly wisp embers color / emission rate / scale.
boss.wisp_color = 2.4,28,10.5,1
boss.wisp_rate = 3.5
boss.wisp_scale = 0.26
# Boss summon fine necrotic dust color / emission rate.
boss.dust_color = 1,4.6,2,0.82
boss.dust_rate = 7
";

        internal static string ProfileName(bool isBossAction, bool isReviveAction) => isBossAction ? "boss" : isReviveAction ? "revive" : "raise";

        // T-048: native GibSystem.Init snapshots SkeletonRoot.GetComponentsInChildren<Transform>() into
        // m_allBones the first time the character is hit, which includes VFX clones parented to bones.
        // GibSystem.MarkWound throws NullReferenceException at the first destroyed Transform, on every
        // later melee hit. Returns the m_allBones indices to drop, highest first so RemoveAt is safe:
        // entries owned by the clones about to be destroyed, and entries Unity has already destroyed.
        // T-095 round 2: a VFX clone may be destroyed only after its Transforms were removed from every
        // GibSystem.m_allBones; if that removal failed, the clone must stay alive (deactivated) instead.
        internal static bool MayDestroyVfxAfterGibForget(bool forgotten) => forgotten;

        // T-095 round 3: Object.Destroy only takes effect at the end of the frame. While a doomed clone
        // still hangs on a bone, a first hit later in the same frame runs GibSystem.Init and snapshots its
        // Transforms, which are dead one frame later. So a clone is moved off the skeleton (onto the
        // inactive staging host) before Destroy; if that move failed it stays alive and inactive instead.
        internal static bool MayDestroyVfxClone(bool forgotten, bool detached) => forgotten && detached;

        // T-095 round 4: a parked clone is retried (gib forget + detach) with growing gaps instead of piling
        // up on a pooled skeleton for good. After MaxParkedVfxAttempts it is left parked (alive, inactive,
        // still safe) and no longer tracked; at most MaxParkedVfx clones are tracked at once.
        internal const int MaxParkedVfx = 256;
        internal const int MaxParkedVfxAttempts = 8;
        internal enum ParkedVfxAction { Destroy, Retry, GiveUp }

        internal static int ParkedVfxRetryFrames(int attempts) => 30 << System.Math.Clamp(attempts, 0, 5);

        internal static ParkedVfxAction ParkedVfxNext(bool forgotten, bool detached, int attempts) =>
            MayDestroyVfxClone(forgotten, detached) ? ParkedVfxAction.Destroy
            : attempts >= MaxParkedVfxAttempts ? ParkedVfxAction.GiveUp
            : ParkedVfxAction.Retry;

        internal static List<int> GibBoneRemovals(IReadOnlyList<(IntPtr Pointer, bool Alive)> bones, ISet<IntPtr> owned)
        {
            var removals = new List<int>();
            if (bones == null) return removals;
            for (int i = bones.Count - 1; i >= 0; --i)
            {
                var (pointer, alive) = bones[i];
                if (!alive || pointer == IntPtr.Zero || (owned != null && owned.Contains(pointer))) removals.Add(i);
            }
            return removals;
        }

        // Reciprocal normalization of a bone's lossyScale axis so emitter shapes stay consistent across
        // 0.01 cm rigs, 2x Boss rigs, and mirrored negative bones.
        internal static float NormalizeBoneScale(float boneLossyScale, float boost)
        {
            float abs = MathF.Abs(boneLossyScale);
            if (!float.IsFinite(abs) || abs < 0.001f) return boost;
            float inv = Math.Clamp(boost / abs, 0.01f, 1000f);
            return boneLossyScale < 0f ? -inv : inv;
        }

        internal static (MinionLookConfig Config, IReadOnlyList<string> Warnings) Parse(string text)
        {
            var config = Default;
            var warnings = new List<string>();
            using var reader = new StringReader(text);
            for (int lineNumber = 1; reader.ReadLine() is string line; lineNumber++)
            {
                int comment = line.IndexOf('#');
                if (comment >= 0) line = line[..comment];
                line = line.Trim();
                if (line.Length == 0) continue;
                int equals = line.IndexOf('=');
                string key = (equals < 0 ? line : line[..equals]).Trim().ToLowerInvariant();
                string value = equals < 0 ? "" : line[(equals + 1)..].Trim().ToLowerInvariant();
                switch (key)
                {
                    case "look": config = config with { Ghost = Choice("ghost", "stock", Default.Ghost) }; break;
                    case "blood": config = config with { Blood = Choice("on", "off", Default.Blood) }; break;
                    case "vfx": config = config with { Vfx = Choice("on", "off", Default.Vfx) }; break;
                    case "refresh_seconds": config = config with { RefreshSeconds = Number(0, 600, Default.RefreshSeconds) }; break;
                    default:
                        int dot = key.IndexOf('.');
                        string profile = dot < 0 ? "" : key[..dot];
                        switch (profile)
                        {
                            case "raise": config = config with { Raise = Update(config.Raise, Default.Raise, key[(dot + 1)..]) }; break;
                            case "revive": config = config with { Revive = Update(config.Revive, Default.Revive, key[(dot + 1)..]) }; break;
                            case "boss": config = config with { Boss = Update(config.Boss, Default.Boss, key[(dot + 1)..]) }; break;
                            default: Unknown(); break;
                        }
                        break;
                }

                MinionLookProfile Update(MinionLookProfile current, MinionLookProfile defaults, string property)
                {
                    switch (property)
                    {
                        case "tint": return current with { Tint = Color(defaults.Tint) };
                        case "overlay": return current with { Overlay = Color(defaults.Overlay) };
                        case "effect_color": return current with { EffectColor = Color(defaults.EffectColor) };
                        case "emissive": return current with { Emissive = Color(defaults.Emissive) };
                        case "effect_amount": return current with { EffectAmount = OptionalNumber(0, 4, defaults.EffectAmount) };
                        case "effect_local_y": return current with { EffectLocalY = OptionalNumber(0, 4, defaults.EffectLocalY) };
                        case "effect_rim_power": return current with { EffectRimPower = OptionalNumber(0, 16, defaults.EffectRimPower) };
                        case "effect_opacity": return current with { EffectOpacity = OptionalNumber(0, 4, defaults.EffectOpacity) };
                        case "effect_mask_local_y": return current with { EffectMaskLocalY = Vector4(-100, 100, defaults.EffectMaskLocalY) };
                        case "effect_mask_uv": return current with { EffectMaskUv = Vector4(-64, 64, defaults.EffectMaskUv) };
                        case "effect_mask_uv2": return current with { EffectMaskUv2 = Vector4(-64, 64, defaults.EffectMaskUv2) };
                        case "dithered_alpha": return current with { DitheredAlpha = OptionalNumber(0.05f, 1, defaults.DitheredAlpha) };
                        case "smoke_color": return current with { SmokeColor = Color(defaults.SmokeColor) };
                        case "smoke_rate": return current with { SmokeRate = OptionalNumber(0, 40, defaults.SmokeRate) };
                        case "smoke_scale": return current with { SmokeScale = OptionalNumber(0.1f, 3, defaults.SmokeScale) };
                        case "wisp_color": return current with { WispColor = Color(defaults.WispColor) };
                        case "wisp_rate": return current with { WispRate = OptionalNumber(0, 30, defaults.WispRate) };
                        case "wisp_scale": return current with { WispScale = OptionalNumber(0.02f, 1, defaults.WispScale) };
                        case "dust_color": return current with { DustColor = Color(defaults.DustColor) };
                        case "dust_rate": return current with { DustRate = OptionalNumber(0, 60, defaults.DustRate) };
                        default: Unknown(); return current;
                    }
                }

                void Unknown() => warnings.Add($"line {lineNumber}: unknown key '{key}'");
                T Invalid<T>(T fallback)
                {
                    warnings.Add($"line {lineNumber}: invalid value for '{key}'; using default");
                    return fallback;
                }
                bool Choice(string on, string off, bool fallback) => value == on ? true : value == off ? false : Invalid(fallback);
                float Number(float min, float max, float fallback) =>
                    TryNumber(value, out float number) ? Math.Clamp(number, min, max) : Invalid(fallback);
                float? OptionalNumber(float min, float max, float? fallback) => value == "none" ? null :
                    TryNumber(value, out float number) ? Math.Clamp(number, min, max) : Invalid(fallback);
                LookColor? Color(LookColor? fallback)
                {
                    if (value == "none") return null;
                    string[] parts = value.Split(',');
                    float a = 1;
                    if (parts.Length is not (3 or 4) || !TryNumber(parts[0], out float r) || !TryNumber(parts[1], out float g) ||
                        !TryNumber(parts[2], out float b) || (parts.Length == 4 && !TryNumber(parts[3], out a))) return Invalid(fallback);
                    return new LookColor(Math.Clamp(r, 0, 64), Math.Clamp(g, 0, 64), Math.Clamp(b, 0, 64), Math.Clamp(a, 0, 64));
                }
                LookVector4? Vector4(float min, float max, LookVector4? fallback)
                {
                    if (value == "none") return null;
                    string[] parts = value.Split(',');
                    if (parts.Length != 4 || !TryNumber(parts[0], out float x) || !TryNumber(parts[1], out float y) ||
                        !TryNumber(parts[2], out float z) || !TryNumber(parts[3], out float w)) return Invalid(fallback);
                    return new LookVector4(Math.Clamp(x, min, max), Math.Clamp(y, min, max), Math.Clamp(z, min, max), Math.Clamp(w, min, max));
                }
            }
            return (config, warnings.AsReadOnly());
        }

        private static bool TryNumber(string value, out float number) =>
            float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && float.IsFinite(number);
    }
}
