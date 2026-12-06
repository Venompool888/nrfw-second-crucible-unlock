using System;
using System.Globalization;
using Necromancy;

internal static class Program
{
    private static int _tests, _failures;

    private static int Main()
    {
        CheckVisualLifetime();
        GibBoneTests.Run(Check);
        RendererHandoffTests.Run(Check);
        MaterialBaselineTests.Run(Check);
        ModelChangeTests.Run(Check);
        var raise = new MinionLookProfile(
            new(0.40f, 0.70f, 0.58f, 1f), new(0.02f, 0.12f, 0.07f, 0.48f), new(0f, 0f, 0f, 1f), null,
            0f, null, null, null, null, null, null, 0.92f,
            new(0.14f, 0.78f, 0.34f, 0.65f), 5f, 0.80f,
            new(2.2f, 26f, 9.5f, 1f), 3f, 0.22f,
            new(0.9f, 4.2f, 1.8f, 0.78f), 6f);
        var revive = new MinionLookProfile(
            new(0.36f, 0.60f, 0.66f, 1f), new(0.025f, 0.085f, 0.11f, 0.48f), new(0f, 0f, 0f, 1f), null,
            0f, null, null, null, null, null, null, 0.92f,
            new(0.20f, 0.46f, 0.54f, 0.58f), 4.5f, 0.72f,
            new(2.8f, 12.5f, 15.5f, 1f), 2.2f, 0.18f,
            new(0.9f, 2.4f, 2.9f, 0.70f), 5f);
        var boss = new MinionLookProfile(
            new(0.42f, 0.72f, 0.60f, 1f), new(0.025f, 0.14f, 0.08f, 0.52f), new(0f, 0f, 0f, 1f), null,
            0f, null, null, null, null, null, null, 0.92f,
            new(0.14f, 0.82f, 0.36f, 0.68f), 6f, 1.0f,
            new(2.4f, 28f, 10.5f, 1f), 3.5f, 0.26f,
            new(1.0f, 4.6f, 2.0f, 0.82f), 7f);
        var expected = new MinionLookConfig(true, false, true, 5, raise, revive, boss);
        var (defaults, warnings) = MinionLookPolicy.Parse(MinionLookPolicy.DefaultFileText);
        Check(defaults == expected && warnings.Count == 0, "shipped file parses to all defaults without warnings");
        Check(MinionLookPolicy.Parse("").Config == expected, "empty file uses defaults");

        var (none, noneWarnings) = MinionLookPolicy.Parse("raise.tint=none\nraise.overlay=none\nraise.effect_color=none\nraise.emissive=none\n" +
            "raise.effect_amount=none\nraise.effect_local_y=none\nraise.effect_rim_power=none\nraise.effect_opacity=none\n" +
            "raise.effect_mask_local_y=none\nraise.effect_mask_uv=none\nraise.effect_mask_uv2=none\nraise.dithered_alpha=none\n" +
            "raise.smoke_color=none\nraise.smoke_rate=none\nraise.smoke_scale=none\nraise.wisp_color=none\n" +
            "raise.wisp_rate=none\nraise.wisp_scale=none\nraise.dust_color=none\nraise.dust_rate=none");
        Check(none.Raise == new MinionLookProfile(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null) &&
              none.Revive == revive && noneWarnings.Count == 0,
            "none disables each property, without changing other profiles");
        const string customText = "# comment\n\n LoOk = stock # inline\n BlooD = on\n VfX = off\n REFRESH_SECONDS = 2.5\n" +
            " ReViVe.TiNt = 1.25, 2.5, 3.75\nRevive.Overlay=0.25,0.5,0.75,0.125\nBoss.Emissive=1,2,3,4\nboss.effect_local_y=1.5\n" +
            "RaIsE.EfFeCt_RiM_PoWeR = 3.5\nrevive.EFFECT_OPACITY = 0.65\nboss.effect_mask_local_y = -1.5, 8.25, 0, 0\n" +
            "raise.effect_mask_uv = 0.5, 0.5, -0.04, 0.05\nrevive.effect_mask_uv2 = 0.2, 0.3, 0.01, -0.02\n" +
            "RaIsE.SmOkE_CoLoR = 0.1, 0.4, 0.2\nraise.SMOKE_RATE = 12.5\nraise.smoke_scale = 1.25\n" +
            "revive.WISP_COLOR = 2, 18, 24, 0.8\nrevive.wisp_rate = 6.5\nrevive.wisp_scale = 0.15\n" +
            "boss.DUST_COLOR = 0.2, 0.9, 0.3\nboss.dust_rate = 18";
        var (custom, customWarnings) = MinionLookPolicy.Parse(customText);
        Check(!custom.Ghost && custom.Blood && !custom.Vfx && custom.RefreshSeconds == 2.5f && customWarnings.Count == 0,
            "mixed-case keys, comments and global overrides");
        Check(custom.Revive.Tint == new LookColor(1.25f, 2.5f, 3.75f, 1) && custom.Revive.Overlay == new LookColor(0.25f, 0.5f, 0.75f, 0.125f) &&
              custom.Boss.Emissive == new LookColor(1, 2, 3, 4) && custom.Boss.EffectLocalY == 1.5f &&
              custom.Raise.EffectRimPower == 3.5f && custom.Revive.EffectOpacity == 0.65f &&
              custom.Boss.EffectMaskLocalY == new LookVector4(-1.5f, 8.25f, 0, 0) &&
              custom.Raise.EffectMaskUv == new LookVector4(0.5f, 0.5f, -0.04f, 0.05f) &&
              custom.Revive.EffectMaskUv2 == new LookVector4(0.2f, 0.3f, 0.01f, -0.02f) &&
              custom.Raise.SmokeColor == new LookColor(0.1f, 0.4f, 0.2f, 1) && custom.Raise.SmokeRate == 12.5f && custom.Raise.SmokeScale == 1.25f &&
              custom.Revive.WispColor == new LookColor(2, 18, 24, 0.8f) && custom.Revive.WispRate == 6.5f && custom.Revive.WispScale == 0.15f &&
              custom.Boss.DustColor == new LookColor(0.2f, 0.9f, 0.3f, 1) && custom.Boss.DustRate == 18f,
            "three-component color adds alpha, four-component color keeps it, and extra rim/mask/vfx keys parse");

        var (limits, limitWarnings) = MinionLookPolicy.Parse("refresh_seconds=601\nraise.effect_amount=-1\nrevive.effect_amount=5\n" +
            "raise.effect_local_y=5\nrevive.effect_local_y=-1\nraise.effect_rim_power=-1\nrevive.effect_rim_power=20\n" +
            "raise.effect_opacity=-1\nrevive.effect_opacity=5\nraise.effect_mask_local_y=-200,200,-101,101\n" +
            "raise.effect_mask_uv=-99,99,-65,65\nrevive.effect_mask_uv2=70,-70,64,-64\n" +
            "raise.smoke_rate=-1\nrevive.smoke_rate=99\nraise.smoke_scale=0\nrevive.smoke_scale=10\n" +
            "raise.wisp_rate=-1\nrevive.wisp_rate=50\nraise.wisp_scale=0\nrevive.wisp_scale=5\n" +
            "raise.dust_rate=-1\nrevive.dust_rate=100\n" +
            "raise.dithered_alpha=0\nrevive.dithered_alpha=2\nraise.tint=-1,65,0.5,100\nboss.tint=65,-1,80,-1");
        Check(limits.RefreshSeconds == 600 && MinionLookPolicy.Parse("refresh_seconds=-1").Config.RefreshSeconds == 0 && limitWarnings.Count == 0,
            "refresh clamps to 0–600 without warnings");
        Check(limits.Raise.EffectAmount == 0 && limits.Revive.EffectAmount == 4, "effect amount clamps to 0–4");
        Check(limits.Raise.EffectLocalY == 4 && limits.Revive.EffectLocalY == 0, "local Y clamps to 0–4");
        Check(limits.Raise.EffectRimPower == 0 && limits.Revive.EffectRimPower == 16, "rim power clamps to 0–16");
        Check(limits.Raise.EffectOpacity == 0 && limits.Revive.EffectOpacity == 4, "effect opacity clamps to 0–4");
        Check(limits.Raise.EffectMaskLocalY == new LookVector4(-100, 100, -100, 100), "mask local Y clamps to -100..100");
        Check(limits.Raise.EffectMaskUv == new LookVector4(-64, 64, -64, 64) &&
              limits.Revive.EffectMaskUv2 == new LookVector4(64, -64, 64, -64), "mask UV/UV2 clamp to -64..64");
        Check(limits.Raise.SmokeRate == 0 && limits.Revive.SmokeRate == 40, "smoke rate clamps to 0–40");
        Check(limits.Raise.SmokeScale == 0.1f && limits.Revive.SmokeScale == 3, "smoke scale clamps to 0.1–3");
        Check(limits.Raise.WispRate == 0 && limits.Revive.WispRate == 30, "wisp rate clamps to 0–30");
        Check(limits.Raise.WispScale == 0.02f && limits.Revive.WispScale == 1, "wisp scale clamps to 0.02–1");
        Check(limits.Raise.DustRate == 0 && limits.Revive.DustRate == 60, "dust rate clamps to 0–60");
        Check(limits.Raise.DitheredAlpha == 0.05f && limits.Revive.DitheredAlpha == 1, "dithered alpha clamps to 0.05–1");
        Check(limits.Raise.Tint == new LookColor(0, 64, 0.5f, 64) && limits.Boss.Tint == new LookColor(64, 0, 64, 0), "color clamps RGBA to 0–64");

        foreach (var (key, value) in new[] { ("raise.tint", "1,2"), ("raise.tint", "1,2,3,4,5"), ("raise.tint", "1,xxx,3"),
                     ("raise.tint", "NaN,2,3"), ("raise.emissive", "2,3,Infinity"), ("boss.effect_amount", "false"),
                     ("raise.effect_rim_power", "false"), ("revive.effect_opacity", "NaN"),
                     ("raise.effect_mask_local_y", "1,2,3"), ("revive.effect_mask_uv", "1,2,3,4,5"),
                     ("boss.effect_mask_uv2", "1,xxx,3,4"), ("raise.effect_mask_uv", "1,2,NaN,4"), ("boss.effect_mask_local_y", "1,2,3,Infinity"),
                     ("vfx", "maybe"), ("raise.smoke_color", "1,2"), ("revive.smoke_rate", "NaN"), ("boss.smoke_scale", "bad"),
                     ("raise.wisp_color", "1,2,NaN"), ("revive.wisp_rate", "false"), ("boss.wisp_scale", "Infinity"),
                     ("raise.dust_color", "1,2,3,4,5"), ("revive.dust_rate", "1e99"),
                     ("revive.dithered_alpha", "NaN"), ("raise.effect_local_y", "1e99"), ("refresh_seconds", "none"),
                     ("refresh_seconds", "1,5"), ("look", "purple"), ("blood", "true") })
        {
            var (fallback, errors) = MinionLookPolicy.Parse(key + "=" + value);
            Check(fallback == expected && errors.Count == 1 && errors[0].Contains(key), "invalid value falls back: " + key + "=" + value);
        }
        var (duplicate, duplicateWarnings) = MinionLookPolicy.Parse("raise.effect_amount=2\nraise.effect_amount=bad\nblood=on");
        Check(duplicate.Raise.EffectAmount == 0f && duplicate.Blood && duplicateWarnings.Count == 1, "invalid override resets only that key");
        var (unknown, unknownWarnings) = MinionLookPolicy.Parse("shade=red\nboss.unknown=5");
        Check(unknown == expected && unknownWarnings.Count == 2 && unknownWarnings[0].Contains("shade") && unknownWarnings[1].Contains("boss.unknown"),
            "one warning per unknown key");
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var (german, germanWarnings) = MinionLookPolicy.Parse(customText);
            Check(german == custom && germanWarnings.Count == 0, "de-DE still parses decimal points and comma-separated colors");
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }

        Check(MinionLookPolicy.ProfileName(false, false) == "raise", "ordinary raise profile");
        Check(MinionLookPolicy.ProfileName(false, true) == "revive", "revive profile");
        Check(MinionLookPolicy.ProfileName(true, false) == "boss" && MinionLookPolicy.ProfileName(true, true) == "boss", "boss profile takes precedence");
        Check(MathF.Abs(MinionLookPolicy.NormalizeBoneScale(1f, 1f) - 1f) < 1e-5f &&
              MathF.Abs(MinionLookPolicy.NormalizeBoneScale(1f, 1.3f) - 1.3f) < 1e-5f &&
              MathF.Abs(MinionLookPolicy.NormalizeBoneScale(0.01f, 1.3f) - 130f) < 1e-3f &&
              MathF.Abs(MinionLookPolicy.NormalizeBoneScale(2f, 1f) - 0.5f) < 1e-5f &&
              MathF.Abs(MinionLookPolicy.NormalizeBoneScale(-2f, 1.3f) - (-0.65f)) < 1e-5f &&
              MathF.Abs(MinionLookPolicy.NormalizeBoneScale(0f, 1.3f) - 1.3f) < 1e-5f &&
              MathF.Abs(MinionLookPolicy.NormalizeBoneScale(0.0005f, 1f) - 1f) < 1e-5f &&
              MathF.Abs(MinionLookPolicy.NormalizeBoneScale(float.NaN, 1.3f) - 1.3f) < 1e-5f,
            "bone lossyScale reciprocal normalization handles 1x, Boss 1.3x, 0.01 rigs, mirrored bones, and tiny/NaN guards");
        bool Keep(bool live = true, ulong binding = 17, bool disable = false, bool ghost = true, bool confirmed = true) =>
            MinionLookPolicy.KeepTintOnRemove(ghost, disable, live, 17, binding, confirmed);
        Check(Keep(), "predicted component gap preserves the verified living minion");
        Check(!Keep(disable: true), "disable restores even when the simulation still owns the minion");
        Check(!Keep(binding: 18) && !Keep(binding: 0), "rebound and unbound views never inherit ghost tint");
        Check(!Keep(live: false), "death fade or an inactive view permits cleanup");
        Check(!Keep(confirmed: false), "missing verified tint permission permits cleanup");
        Check(!Keep(ghost: false), "stock appearance keeps its native removal");

        Check(MinionLookPolicy.ModelCheckIntervalMs == 1000 && MinionLookPolicy.ConfigPollIntervalMs == 2000,
            "look model check and config poll intervals widened");
        var baseShader = MinionLookPolicy.ClassifyShaderName("forsaken/baseCharacterStandard");
        Check(baseShader.IsBaseCharacter && !baseShader.IsBloodDecal, "baseCharacter shader classified");
        var bloodShader = MinionLookPolicy.ClassifyShaderName("forsaken/baseDecalDeferredBloodExperimental");
        Check(!bloodShader.IsBaseCharacter && bloodShader.IsBloodDecal, "blood decal shader classified");
        var otherShader = MinionLookPolicy.ClassifyShaderName("Universal Render Pipeline/Lit");
        Check(!otherShader.IsBaseCharacter && !otherShader.IsBloodDecal && otherShader.Name == "Universal Render Pipeline/Lit",
            "unrelated shader classified cleanly");
        var emptyShader = MinionLookPolicy.ClassifyShaderName(null);
        Check(!emptyShader.IsBaseCharacter && !emptyShader.IsBloodDecal && emptyShader.Name == "",
            "null shader name yields empty classification");

        Console.WriteLine($"{_tests - _failures}/{_tests} minion look checks passed.");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string label)
    {
        ++_tests;
        if (!ok) ++_failures;
        Console.WriteLine((ok ? "PASS: " : "FAIL: ") + label);
    }

    private static void CheckVisualLifetime()
    {
        Check(MinionVisualLifetimePolicy.SameBinding(7, 7, 11, 11, 21, 21) &&
              !MinionVisualLifetimePolicy.SameBinding(7, 7, 11, 12, 21, 21) &&
              !MinionVisualLifetimePolicy.SameBinding(7, 8, 11, 11, 21, 21) &&
              !MinionVisualLifetimePolicy.SameBinding(7, 7, 11, 11, 21, 22),
            "attachment latch requires the same entity, view and effect instance");
        Check(MinionVisualLifetimePolicy.Retention(true, false, 9000) == MinionVisualRetention.Confirmed,
            "confirmed minion survives stale formation timestamp and missing stock effect");
        Check(MinionVisualLifetimePolicy.Retention(false, true, 0) == MinionVisualRetention.OrdinaryEntity,
            "confirmed ordinary enemy overrides cached entity and pooled stock effect");
        Check(MinionVisualLifetimePolicy.Retention(null, false, 200) == MinionVisualRetention.Recent,
            "fresh hook can bridge unavailable confirmed frame");
        Check(MinionVisualLifetimePolicy.Retention(null, true, 9000) == MinionVisualRetention.NativeEffect,
            "current live stock effect bridges an unavailable frame");
        Check(MinionVisualLifetimePolicy.Retention(null, false, 9000) == MinionVisualRetention.Expired,
            "stale hook without current effect expires when frame unavailable");
        Check(!MinionVisualLifetimePolicy.MayDestroyOwned(false, true),
            "old owner cannot destroy a component rebound to confirmed minion");
        Check(!MinionVisualLifetimePolicy.MayDestroyOwned(false, null),
            "old owner defers destruction while rebound identity is unknown");
        Check(MinionVisualLifetimePolicy.MayDestroyOwned(false, false) &&
              MinionVisualLifetimePolicy.MayDestroyOwned(true, false),
            "owned effect may be cleaned after confirmed ordinary rebind or expiry");
    }
}
