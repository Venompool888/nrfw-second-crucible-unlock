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
        float? DitheredAlpha);

    internal sealed record MinionLookConfig(bool Ghost, bool Blood, float RefreshSeconds,
        MinionLookProfile Raise, MinionLookProfile Revive, MinionLookProfile Boss);

    internal static class MinionLookPolicy
    {
        private static readonly LookVector4 DefaultMaskLocalY = new(-2f, 10f, 0f, 0f);
        private static readonly LookVector4 DefaultMaskUv = new(0.25f, 0.25f, 0.03f, 0.12f);
        private static readonly LookVector4 DefaultMaskUv2 = new(0.18f, 0.22f, -0.02f, 0.08f);

        private static readonly MinionLookProfile Raise = new(
            new(0.48f, 0.54f, 0.50f, 1f),
            null,
            new(0.35f, 2.4f, 0.95f, 1f),
            null,
            0.55f,
            0.85f,
            2.2f,
            0.85f,
            DefaultMaskLocalY,
            DefaultMaskUv,
            DefaultMaskUv2,
            0.9f);

        private static readonly MinionLookProfile Revive = new(
            new(0.44f, 0.50f, 0.56f, 1f),
            null,
            new(0.25f, 1.8f, 2.3f, 1f),
            null,
            0.55f,
            0.85f,
            2.2f,
            0.85f,
            DefaultMaskLocalY,
            DefaultMaskUv,
            DefaultMaskUv2,
            0.9f);

        internal static readonly MinionLookConfig Default = new(true, false, 5, Raise, Revive, Raise);

        internal const string DefaultFileText = @"# Minion appearance: ghost or stock.
look = ghost
# Allow minion blood buildup: off or on.
blood = off
# Seconds between ghost material refreshes (0 disables refresh).
refresh_seconds = 5

# Raise base tint (RGB or RGBA, or none).
raise.tint = 0.48,0.54,0.50,1
# Raise overlay color.
raise.overlay = none
# Raise effect glow color (eerie ghostly green rim).
raise.effect_color = 0.35,2.4,0.95,1
# Raise emissive color.
raise.emissive = none
# Raise effect strength.
raise.effect_amount = 0.55
# Raise effect opacity along local Y.
raise.effect_local_y = 0.85
# Raise rim Fresnel power (higher tightens glow to edges).
raise.effect_rim_power = 2.2
# Raise effect opacity multiplier.
raise.effect_opacity = 0.85
# Raise effect mask local Y range (YMin, YMax, Z, W).
raise.effect_mask_local_y = -2,10,0,0
# Raise effect mask UV (ScaleX, ScaleY, SpeedX, SpeedY).
raise.effect_mask_uv = 0.25,0.25,0.03,0.12
# Raise effect secondary mask UV (ScaleX, ScaleY, SpeedX, SpeedY).
raise.effect_mask_uv2 = 0.18,0.22,-0.02,0.08
# Raise dithered opacity (1 is opaque).
raise.dithered_alpha = 0.9

# Revive base tint.
revive.tint = 0.44,0.50,0.56,1
# Revive overlay color.
revive.overlay = none
# Revive effect glow color (cold cyan-green wraith rim).
revive.effect_color = 0.25,1.8,2.3,1
# Revive emissive color.
revive.emissive = none
# Revive effect strength.
revive.effect_amount = 0.55
# Revive effect opacity along local Y.
revive.effect_local_y = 0.85
# Revive rim Fresnel power.
revive.effect_rim_power = 2.2
# Revive effect opacity multiplier.
revive.effect_opacity = 0.85
# Revive effect mask local Y range.
revive.effect_mask_local_y = -2,10,0,0
# Revive effect mask UV.
revive.effect_mask_uv = 0.25,0.25,0.03,0.12
# Revive effect secondary mask UV.
revive.effect_mask_uv2 = 0.18,0.22,-0.02,0.08
# Revive dithered opacity (1 is opaque).
revive.dithered_alpha = 0.9

# Boss summon base tint.
boss.tint = 0.48,0.54,0.50,1
# Boss summon overlay color.
boss.overlay = none
# Boss summon effect glow color.
boss.effect_color = 0.35,2.4,0.95,1
# Boss summon emissive color.
boss.emissive = none
# Boss summon effect strength.
boss.effect_amount = 0.55
# Boss summon effect opacity along local Y.
boss.effect_local_y = 0.85
# Boss summon rim Fresnel power.
boss.effect_rim_power = 2.2
# Boss summon effect opacity multiplier.
boss.effect_opacity = 0.85
# Boss summon effect mask local Y range.
boss.effect_mask_local_y = -2,10,0,0
# Boss summon effect mask UV.
boss.effect_mask_uv = 0.25,0.25,0.03,0.12
# Boss summon effect secondary mask UV.
boss.effect_mask_uv2 = 0.18,0.22,-0.02,0.08
# Boss summon dithered opacity (1 is opaque).
boss.dithered_alpha = 0.9
";

        internal static string ProfileName(bool isBossAction, bool isReviveAction) => isBossAction ? "boss" : isReviveAction ? "revive" : "raise";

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
