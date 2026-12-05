using System;
using System.Collections.Generic;
using System.Linq;
using Stealth;

// T-046 layer-1 managed unit tests: Module A (InvisibilitySystem / spectre / timeline guard),
// Module B (Sidling / AutoSneaking flags, GroupAlertRadius clamping & policy),
// Module C (full 29-class melee Riposte mapping, zero duplicates, vanilla preservation),
// and co-op safety policy. Includes explicit counterexamples.
internal static class Program
{
    private static int _tests;
    private static int _failures;

    private static int Main()
    {
        // ---- Module A: InvisibilitySystem + spectre grant + empty timeline guard ----------------
        Run("MissingSystems detects absent InvisibilitySystem and avoids duplicate registration", () =>
        {
            Equal(1, StealthPolicy.MissingSystems(Array.Empty<string>()).Length);
            Equal("InvisibilitySystem", StealthPolicy.MissingSystems(new[] { "CorpseMarkerSystem" })[0]);
            Equal(1, StealthPolicy.MissingSystems(null).Length);
            // Counterexample: already registered -> nothing to append
            Equal(0, StealthPolicy.MissingSystems(new[] { "InvisibilitySystem", "EndOfFrameSystem" }).Length);
        });

        Run("spectre grant character matching and one-shot gating", () =>
        {
            Assert(StealthPolicy.ShouldGrantCharacter("TestHeroA", ""), "ungranted target should be eligible");
            Assert(!StealthPolicy.ShouldGrantCharacter("", ""), "empty target never grants");
            Assert(!StealthPolicy.ShouldGrantCharacter("   ", ""), "whitespace target never grants");
            Assert(!StealthPolicy.ShouldGrantCharacter("TestHeroA", "other, testheroa"), "already granted case-insensitive");
            Equal("TestHeroA", StealthPolicy.AddCharacter("", "TestHeroA"));
            Equal("TestHeroA,TestHeroB", StealthPolicy.AddCharacter("TestHeroA", "TestHeroB"));
            Equal("TestHeroA", StealthPolicy.AddCharacter("TestHeroA", "testheroa"));
            Assert(StealthPolicy.IsTargetCharacter("TestHeroA", " testheroa "), "case-insensitive trim match");
            Assert(!StealthPolicy.IsTargetCharacter("", "TestHeroA"), "empty target rejects all characters");
            Assert(!StealthPolicy.IsTargetCharacter("TestHeroA", "TestHeroB"), "mismatched character rejected");

            Assert(StealthPolicy.ShouldAwardSpectre(true, true, true, 0), "valid verified empty-bag hero receives spectre");
            Assert(!StealthPolicy.ShouldAwardSpectre(false, true, true, 0), "not requested");
            Assert(!StealthPolicy.ShouldAwardSpectre(true, false, true, 0), "predicted frame rejected");
            Assert(!StealthPolicy.ShouldAwardSpectre(true, true, false, 0), "invalid hero rejected");
            Assert(!StealthPolicy.ShouldAwardSpectre(true, true, true, 1), "already owned rejected");
        });

        Run("empty timeline guard only blocks non-QBridge InvisibilityActionView when both timelines are null", () =>
        {
            Assert(StealthPolicy.ShouldGuardEmptyTimeline(true, useAsQAction: false, false, false), "empty non-QBridge InvisibilityActionView guarded");
            // Counterexamples:
            Assert(!StealthPolicy.ShouldGuardEmptyTimeline(true, useAsQAction: true, false, false), "QBridge InvisibilityActionView must NOT be blocked so specialBuff plays");
            Assert(!StealthPolicy.ShouldGuardEmptyTimeline(false, useAsQAction: false, false, false), "other TimelineActionView untouched");
            Assert(!StealthPolicy.ShouldGuardEmptyTimeline(true, useAsQAction: false, true, false), "non-null Timeline runs normally");
            Assert(!StealthPolicy.ShouldGuardEmptyTimeline(true, useAsQAction: false, false, true), "non-null EffectiveTimeline runs normally");
            Assert(!StealthPolicy.ShouldGuardEmptyTimeline(true, useAsQAction: true, true, true), "both timelines present runs normally");
        });

        Run("spectre cast delay, Wwise events, cast whoosh timing and smooth fade-in curve", () =>
        {
            // ActivationDelay must exceed 50-frame Startup (54613 raw) so full raise + body sweep finishes before invisibility activates.
            Assert(StealthPolicy.SpectreCastActivationDelayRaw > 54613L, "cast delay covers Startup raise");
            Assert(StealthPolicy.SpectreCastActivationDelayRaw > 32768L, "cast delay extended beyond vanilla 0.5s");
            Assert(StealthPolicy.SpectreCastActivationDelayRaw <= 76458L, "cast delay fits within specialBuff 1.167s window");

            // Wwise Combat bank event IDs must be non-zero and distinct.
            var eventIds = new[]
            {
                StealthPolicy.WwiseEventMagicHealStart,
                StealthPolicy.WwiseEventArmSweepWhoosh,
                StealthPolicy.WwiseEventMagicBlink,
            };
            Assert(eventIds.All(id => id != 0u), "all Wwise event IDs non-zero");
            Equal(3, eventIds.Distinct().Count());

            // Whoosh timing + counterexamples
            Assert(StealthPolicy.ShouldPlayCastWhoosh(true, false, false, false, StealthPolicy.SpectreWhooshDelaySeconds), "whoosh fires at 0.683s");
            Assert(!StealthPolicy.ShouldPlayCastWhoosh(true, false, false, false, 0.682f), "before 0.683s does not fire");
            Assert(!StealthPolicy.ShouldPlayCastWhoosh(false, false, false, false, 1.0f), "inactive cast does not fire");
            Assert(!StealthPolicy.ShouldPlayCastWhoosh(true, true, false, false, 1.0f), "cancelled cast never fires late whoosh");
            Assert(!StealthPolicy.ShouldPlayCastWhoosh(true, false, true, false, 1.0f), "already-played whoosh never fires twice");
            Assert(!StealthPolicy.ShouldPlayCastWhoosh(true, false, false, true, 1.0f), "already-invisible never fires cast whoosh");

            // Smooth fade-in duration clamping
            Equal(StealthPolicy.DefaultSmoothFadeInDuration, StealthPolicy.ClampFadeInDuration(float.NaN));
            Equal(StealthPolicy.MinSmoothFadeInDuration, StealthPolicy.ClampFadeInDuration(0.01f));
            Equal(StealthPolicy.MinSmoothFadeInDuration, StealthPolicy.ClampFadeInDuration(float.NegativeInfinity));
            Equal(StealthPolicy.MaxSmoothFadeInDuration, StealthPolicy.ClampFadeInDuration(5.0f));
            Equal(StealthPolicy.MaxSmoothFadeInDuration, StealthPolicy.ClampFadeInDuration(float.PositiveInfinity));
            Equal(0.38f, StealthPolicy.ClampFadeInDuration(0.38f));

            // Smooth ease-out alpha sweep from 1.0 -> 0.3 (never snaps in 1 frame)
            Equal(1.0f, StealthPolicy.EvaluateFadeInAlpha(0.0f, 0.38f, 1.0f, 0.3f));
            Equal(1.0f, StealthPolicy.EvaluateFadeInAlpha(-0.05f, 0.38f, 1.0f, 0.3f));
            float a1 = StealthPolicy.EvaluateFadeInAlpha(0.05f, 0.38f, 1.0f, 0.3f);
            float a2 = StealthPolicy.EvaluateFadeInAlpha(0.10f, 0.38f, 1.0f, 0.3f);
            float a3 = StealthPolicy.EvaluateFadeInAlpha(0.20f, 0.38f, 1.0f, 0.3f);
            float a4 = StealthPolicy.EvaluateFadeInAlpha(0.30f, 0.38f, 1.0f, 0.3f);
            Assert(a1 < 1.0f && a1 > a2 && a2 > a3 && a3 > a4 && a4 > 0.3f, "strictly monotonic smooth fade-in curve");
            Equal(0.3f, StealthPolicy.EvaluateFadeInAlpha(0.38f, 0.38f, 1.0f, 0.3f));
            Equal(0.3f, StealthPolicy.EvaluateFadeInAlpha(1.0f, 0.38f, 1.0f, 0.3f));
            Assert(StealthPolicy.EvaluateFadeInAlpha(0.05f, 0.0f, 1.0f, 0.3f) > 0.3f, "zero duration clamps to MinSmoothFadeInDuration instead of instant snap");
        });

        // ---- Module B: Sidling / AutoSneaking debug flags + GroupAlertRadius --------------------
        Run("ApplySneakingDebugFlags sets Sidling (0x40) and preserves all unrelated flags", () =>
        {
            const int unrelated = 0x02 | 0x08 | 0x10 | 0x80 | 0x200; // other PluginInstanceDebugFlags bits
            int sidlingOnly = StealthPolicy.ApplySneakingDebugFlags(unrelated, enableSidling: true, enableAutoSneaking: false);
            Equal(unrelated | 0x40, sidlingOnly);
            Assert((sidlingOnly & 0x01) == 0, "AutoSneaking stays off when disabled");

            int both = StealthPolicy.ApplySneakingDebugFlags(unrelated, enableSidling: true, enableAutoSneaking: true);
            Equal(unrelated | 0x40 | 0x01, both);

            // Idempotent when already set
            Equal(both, StealthPolicy.ApplySneakingDebugFlags(both, enableSidling: true, enableAutoSneaking: true));

            // Counterexample: disabling clears only Sidling / AutoSneaking without touching unrelated bits
            int cleared = StealthPolicy.ApplySneakingDebugFlags(both, enableSidling: false, enableAutoSneaking: false);
            Equal(unrelated, cleared);
        });

        Run("ClampGroupAlertRadius handles normal, boundary, negative, NaN and infinite values", () =>
        {
            Equal(8.0f, StealthPolicy.ClampGroupAlertRadius(8.0f));
            Equal(0.0f, StealthPolicy.ClampGroupAlertRadius(0.0f));
            Equal(0.0f, StealthPolicy.ClampGroupAlertRadius(-5.0f));
            Equal(0.0f, StealthPolicy.ClampGroupAlertRadius(float.NegativeInfinity));
            Equal(30.0f, StealthPolicy.ClampGroupAlertRadius(30.0f));
            Equal(30.0f, StealthPolicy.ClampGroupAlertRadius(99.5f));
            Equal(30.0f, StealthPolicy.ClampGroupAlertRadius(float.PositiveInfinity));
            Equal(StealthPolicy.DefaultGroupAlertRadiusMeters, StealthPolicy.ClampGroupAlertRadius(float.NaN));
            Equal(8L << 16, StealthPolicy.MetersToFpRaw(8.0f));
            Equal(0L, StealthPolicy.MetersToFpRaw(0.0f));
        });

        Run("ComputeGroupAlertRadiusRaw raises only 0-radius perceptive combat AI and preserves exceptions", () =>
        {
            long expected8m = 8L << 16;
            Equal(expected8m, StealthPolicy.ComputeGroupAlertRadiusRaw(0, hasAnyPerception: true, isCritter: false, configuredMeters: 8.0f));

            // Counterexamples:
            long vanilla4m = 4L << 16;
            Equal(vanilla4m, StealthPolicy.ComputeGroupAlertRadiusRaw(vanilla4m, hasAnyPerception: true, isCritter: false, configuredMeters: 8.0f));
            Equal(0L, StealthPolicy.ComputeGroupAlertRadiusRaw(0, hasAnyPerception: false, isCritter: false, configuredMeters: 8.0f));
            Equal(0L, StealthPolicy.ComputeGroupAlertRadiusRaw(0, hasAnyPerception: true, isCritter: true, configuredMeters: 8.0f));
            Equal(0L, StealthPolicy.ComputeGroupAlertRadiusRaw(0, hasAnyPerception: true, isCritter: false, configuredMeters: 0.0f));
            Equal(0L, StealthPolicy.ComputeGroupAlertRadiusRaw(0, hasAnyPerception: true, isCritter: false, configuredMeters: -3.0f));
        });

        // ---- Module C: Full melee weapon Riposte mapping ----------------------------------------
        Run("MeleeRiposteClassification covers all 29 melee classes with zero duplicates and partitions WeaponClass cleanly", () =>
        {
            Equal(29, StealthPolicy.MeleeRiposteClassification.Length);
            var meleeSet = new HashSet<int>(StealthPolicy.MeleeRiposteClassification.Select(x => x.WeaponClass));
            Equal(29, meleeSet.Count);

            var excludedSet = new HashSet<int>(StealthPolicy.ExcludedNonMeleeWeaponClasses);
            Equal(8, excludedSet.Count);
            Assert(!meleeSet.Overlaps(excludedSet), "melee and excluded sets must be disjoint");

            // Every defined WeaponClass enum value 0..37 except unassigned 28 must appear in either melee or excluded.
            var allDefined = Enumerable.Range(0, 38).Where(c => c != 28).ToHashSet();
            var union = new HashSet<int>(meleeSet);
            union.UnionWith(excludedSet);
            Assert(allDefined.SetEquals(union), "melee + excluded must equal all 37 defined WeaponClass values");
            Assert(!union.Contains(28), "unassigned enum value 28 must not be mapped");

            // All 8 vanilla Riposte classes must be present in meleeSet.
            foreach (int vanilla in StealthPolicy.VanillaRiposteWeaponClasses)
                Assert(meleeSet.Contains(vanilla), "vanilla weapon class " + vanilla + " present");
        });

        Run("ResolveRiposteAction maps weapon forms to the 5 shipped Riposte actions and rejects non-melee", () =>
        {
            var validSet = new HashSet<long>(StealthPolicy.RequiredRiposteActionGuids);
            Equal(5, validSet.Count);

            // Humanoid vs Bruiser archetype checks
            Equal(StealthPolicy.Riposte1HActionGuid, StealthPolicy.ResolveRiposteAction(false, 7));            // Axe -> 1H
            Equal(StealthPolicy.Riposte1HActionGuid, StealthPolicy.ResolveRiposteAction(true, 23));            // Mace -> 1H
            Equal(StealthPolicy.HumanoidRiposte2HActionGuid, StealthPolicy.ResolveRiposteAction(false, 10));   // Halberd -> Humanoid 2H
            Equal(StealthPolicy.BruiserRiposte2HActionGuid, StealthPolicy.ResolveRiposteAction(true, 13));     // GreatAxe -> Bruiser 2H
            Equal(StealthPolicy.HumanoidRiposteDualActionGuid, StealthPolicy.ResolveRiposteAction(false, 18)); // Gauntlet -> Humanoid Dual
            Equal(StealthPolicy.BruiserRiposteDualActionGuid, StealthPolicy.ResolveRiposteAction(true, 22));   // Dagger -> Bruiser Dual
            Equal(StealthPolicy.HumanoidRiposte2HActionGuid, StealthPolicy.ResolveRiposteAction(false, 34));   // Katana -> 2H
            Equal(StealthPolicy.HumanoidRiposteDualActionGuid, StealthPolicy.ResolveRiposteAction(false, 32)); // Nunchaku -> Dual

            foreach (var entry in StealthPolicy.MeleeRiposteClassification)
            {
                long h = StealthPolicy.ResolveRiposteAction(false, entry.WeaponClass);
                long b = StealthPolicy.ResolveRiposteAction(true, entry.WeaponClass);
                Assert(validSet.Contains(h), "humanoid action valid for class " + entry.WeaponClass);
                Assert(validSet.Contains(b), "bruiser action valid for class " + entry.WeaponClass);
            }

            // Counterexamples: ranged, offhand utility, unassigned, out-of-range classes must return 0
            foreach (int bad in StealthPolicy.ExcludedNonMeleeWeaponClasses.Concat(new[] { -1, 28, 99, 999 }))
            {
                Equal(0L, StealthPolicy.ResolveRiposteAction(false, bad));
                Equal(0L, StealthPolicy.ResolveRiposteAction(true, bad));
            }
        });

        Run("BuildExpandedRipostePairs preserves vanilla 8 pairs, expands to 29 with no duplicates, and is idempotent", () =>
        {
            var vanillaHumanoid = new (int, long)[]
            {
                (0, StealthPolicy.Riposte1HActionGuid),
                (1, StealthPolicy.Riposte1HActionGuid),
                (2, StealthPolicy.Riposte1HActionGuid),
                (4, StealthPolicy.Riposte1HActionGuid),
                (3, StealthPolicy.Riposte1HActionGuid),
                (5, StealthPolicy.Riposte1HActionGuid),
                (17, StealthPolicy.HumanoidRiposteDualActionGuid),
                (14, StealthPolicy.HumanoidRiposte2HActionGuid),
            };
            var vanillaBruiser = new (int, long)[]
            {
                (0, StealthPolicy.Riposte1HActionGuid),
                (1, StealthPolicy.Riposte1HActionGuid),
                (2, StealthPolicy.Riposte1HActionGuid),
                (4, StealthPolicy.Riposte1HActionGuid),
                (3, StealthPolicy.Riposte1HActionGuid),
                (5, StealthPolicy.Riposte1HActionGuid),
                (17, StealthPolicy.BruiserRiposteDualActionGuid),
                (14, StealthPolicy.BruiserRiposte2HActionGuid),
            };

            var expandedH = StealthPolicy.BuildExpandedRipostePairs(false, vanillaHumanoid);
            var expandedB = StealthPolicy.BuildExpandedRipostePairs(true, vanillaBruiser);
            Equal(29, expandedH.Length);
            Equal(29, expandedB.Length);
            Equal(29, expandedH.Select(p => p.WeaponClass).Distinct().Count());
            Equal(29, expandedB.Select(p => p.WeaponClass).Distinct().Count());
            Assert(expandedH.All(p => p.ActionGuid > 0), "no zero action in humanoid");
            Assert(expandedB.All(p => p.ActionGuid > 0), "no zero action in bruiser");

            // First 8 entries must match vanilla order and GUIDs verbatim.
            for (int i = 0; i < vanillaHumanoid.Length; ++i)
            {
                Equal(vanillaHumanoid[i], expandedH[i]);
                Equal(vanillaBruiser[i], expandedB[i]);
            }

            // Idempotent when called on already expanded pairs.
            var rerunH = StealthPolicy.BuildExpandedRipostePairs(false, expandedH);
            Equal(29, rerunH.Length);
            for (int i = 0; i < expandedH.Length; ++i) Equal(expandedH[i], rerunH[i]);

            // Counterexample: malformed input with zero GUID and duplicate class is sanitized cleanly.
            var dirty = new (int, long)[] { (1, 0), (1, StealthPolicy.Riposte1HActionGuid), (1, 99999L) };
            var cleaned = StealthPolicy.BuildExpandedRipostePairs(false, dirty);
            Equal(29, cleaned.Length);
            Equal(StealthPolicy.Riposte1HActionGuid, cleaned.Single(p => p.WeaponClass == 1).ActionGuid);
        });

        // ---- Co-op safety policy ----------------------------------------------------------------
        Run("co-op safety mode matrix and config digest", () =>
        {
            Equal(StealthCoopMode.Auto, StealthPolicy.ParseCoopMode("auto"));
            Equal(StealthCoopMode.Auto, StealthPolicy.ParseCoopMode(""));
            Equal(StealthCoopMode.Auto, StealthPolicy.ParseCoopMode("unknown"));
            Equal(StealthCoopMode.On, StealthPolicy.ParseCoopMode("ON"));
            Equal(StealthCoopMode.On, StealthPolicy.ParseCoopMode("safe"));
            Equal(StealthCoopMode.Off, StealthPolicy.ParseCoopMode("off"));
            Equal(StealthCoopMode.Off, StealthPolicy.ParseCoopMode("false"));

            // Auto: safe when online (false) or unknown (null); normal when offline (true)
            Assert(!StealthPolicy.IsCoopSafe(StealthCoopMode.Auto, true), "auto+offline is normal");
            Assert(StealthPolicy.IsCoopSafe(StealthCoopMode.Auto, false), "auto+online is safe");
            Assert(StealthPolicy.IsCoopSafe(StealthCoopMode.Auto, null), "auto+unknown fails closed to safe");
            Assert(StealthPolicy.IsCoopSafe(StealthCoopMode.On, true), "on+offline is safe");
            Assert(!StealthPolicy.IsCoopSafe(StealthCoopMode.Off, false), "off+online is normal");

            // Shop rows & local writes
            Assert(StealthPolicy.AllowShopRows(StealthCoopMode.Auto, true), "auto+offline allows shop rows");
            Assert(StealthPolicy.AllowShopRows(StealthCoopMode.Auto, null), "auto+unknown allows shop rows at content init");
            Assert(!StealthPolicy.AllowShopRows(StealthCoopMode.Auto, false), "auto+online blocks shop rows");
            Assert(!StealthPolicy.AllowShopRows(StealthCoopMode.On, true), "on blocks shop rows");
            Assert(StealthPolicy.AllowLocalWrites(StealthCoopMode.Auto, true), "auto+offline allows local writes");
            Assert(!StealthPolicy.AllowLocalWrites(StealthCoopMode.Auto, false), "auto+online blocks local writes");
            Assert(!StealthPolicy.AllowLocalWrites(StealthCoopMode.Auto, null), "auto+unknown blocks local writes");

            // Config digest determinism & sensitivity
            ulong d1 = StealthPolicy.Digest("0.1.0-t046.1|True|True|False|8|True");
            ulong d2 = StealthPolicy.Digest("0.1.0-t046.1|True|True|False|8|True");
            ulong d3 = StealthPolicy.Digest("0.1.0-t046.1|True|True|False|12|True");
            Equal(d1, d2);
            Assert(d1 != d3, "digest changes when config changes");
        });

        Run("persistent invisibility handoff, toggle-off gating and Focus drain arithmetic", () =>
        {
            Assert(StealthPolicy.ShouldBeginPersistentInvisibility(true, false), "first invisible tick triggers handoff");
            Assert(!StealthPolicy.ShouldBeginPersistentInvisibility(false, false), "pending delay tick does not handoff");
            Assert(!StealthPolicy.ShouldBeginPersistentInvisibility(true, true), "already persistent does not double-handoff");

            Assert(StealthPolicy.ShouldFinishLayerForPersistent(true), "persistent entity frees Action Layer 1");
            Assert(!StealthPolicy.ShouldFinishLayerForPersistent(false), "non-persistent action runs normally");

            Assert(StealthPolicy.ShouldSkipCleanupForHandoff(true, true), "handoff skips Layer-1 Deactivate cleanup");
            Assert(!StealthPolicy.ShouldSkipCleanupForHandoff(true, false), "subsequent cleanup is not skipped once handoff flag consumed");
            Assert(!StealthPolicy.ShouldSkipCleanupForHandoff(false, true), "non-persistent entity runs cleanup");

            long minDur = 16384L; // 0.25s in Q48.16 FP
            Assert(!StealthPolicy.CanToggleOffPersistent(0L, minDur), "0s < 0.25s blocks immediate toggle-off");
            Assert(!StealthPolicy.CanToggleOffPersistent(16383L, minDur), "just under 0.25s blocks toggle-off");
            Assert(StealthPolicy.CanToggleOffPersistent(16384L, minDur), "exact 0.25s allows toggle-off");
            Assert(StealthPolicy.CanToggleOffPersistent(65536L, minDur), "1.0s allows toggle-off");
            Assert(StealthPolicy.CanToggleOffPersistent(0L, -100L), "negative minDuration treated as 0");

            // 5.0 Focus/s over ~1/60s (~1092 raw) -> ~5460 raw/tick
            long fivePerSec = 5L << 16;
            long dt60Hz = 1092L;
            Equal((5L * dt60Hz), StealthPolicy.ComputeFocusDrainRaw(fivePerSec, dt60Hz));
            // Fractional drain (1.5 Focus/s * 0.5s = 0.75 -> 49152 raw)
            long onePointFive = 98304L;
            long halfSec = 32768L;
            Equal(49152L, StealthPolicy.ComputeFocusDrainRaw(onePointFive, halfSec));
            // Counterexamples for zero/negative
            Equal(0L, StealthPolicy.ComputeFocusDrainRaw(0L, dt60Hz));
            Equal(0L, StealthPolicy.ComputeFocusDrainRaw(-fivePerSec, dt60Hz));
            Equal(0L, StealthPolicy.ComputeFocusDrainRaw(fivePerSec, 0L));
            Equal(0L, StealthPolicy.ComputeFocusDrainRaw(fivePerSec, -dt60Hz));

            Assert(StealthPolicy.HasEnoughFocusForDrain(5460L, 5460L, false), "exact focus pays drain");
            Assert(!StealthPolicy.HasEnoughFocusForDrain(5459L, 5460L, false), "insufficient focus depletes stealth");
            Assert(StealthPolicy.HasEnoughFocusForDrain(0L, 5460L, true), "infinite focus sustains stealth at 0");
            Assert(StealthPolicy.HasEnoughFocusForDrain(0L, 0L, false), "zero drain sustains stealth");
        });

        Run("break-on-damage, break-on-attack flags and visual renderer filtering", () =>
        {
            long minDur = 16384L;
            Assert(StealthPolicy.ShouldBreakOnDamage(true, StealthPolicy.DamageResponseTaken, 1L, 0L, 0L), "taken HP damage breaks");
            Assert(StealthPolicy.ShouldBreakOnDamage(true, StealthPolicy.DamageResponseTaken, 0L, 1L, 0L), "taken poise damage breaks");
            Assert(StealthPolicy.ShouldBreakOnDamage(true, StealthPolicy.DamageResponseTaken, 0L, 0L, 1L), "taken stagger breaks");
            // Counterexamples:
            Assert(!StealthPolicy.ShouldBreakOnDamage(false, StealthPolicy.DamageResponseTaken, 100L, 0L, 0L), "BreakOnDamage=false ignored");
            Assert(!StealthPolicy.ShouldBreakOnDamage(true, 3 /*Blocked*/, 100L, 0L, 0L), "blocked hit ignored");
            Assert(!StealthPolicy.ShouldBreakOnDamage(true, 5 /*Dodged*/, 100L, 0L, 0L), "dodged hit ignored");
            Assert(!StealthPolicy.ShouldBreakOnDamage(true, StealthPolicy.DamageResponseTaken, 0L, 0L, 0L), "zero-effect hit ignored");

            Assert(StealthPolicy.ShouldBreakOnAttack(true, StealthPolicy.HeroFlagExecutingWeaponAttack, minDur, minDur), "light attack breaks");
            Assert(StealthPolicy.ShouldBreakOnAttack(true, StealthPolicy.HeroFlagExecutingWeaponSpecial, 65536L, minDur), "weapon special breaks");
            Assert(StealthPolicy.ShouldBreakOnAttack(true, StealthPolicy.HeroFlagExecutingWeaponChargeAttack, 65536L, minDur), "charge attack breaks");
            Assert(StealthPolicy.ShouldBreakOnAttack(true, StealthPolicy.HeroFlagExecutingRunAttack, 65536L, minDur), "run attack breaks");
            // Counterexamples:
            Assert(!StealthPolicy.ShouldBreakOnAttack(false, StealthPolicy.HeroFlagExecutingWeaponAttack, 65536L, minDur), "BreakOnAttack=false ignored");
            Assert(!StealthPolicy.ShouldBreakOnAttack(true, StealthPolicy.HeroFlagExecutingWeaponAttack, minDur - 1, minDur), "before minDuration ignored");
            Assert(!StealthPolicy.ShouldBreakOnAttack(true, 0x02 | 0x80 | 0x4000, 65536L, minDur), "healing/utility/combat flags do not break");

            Assert(StealthPolicy.IsExcludedVisualRendererType(null), "null type excluded");
            Assert(StealthPolicy.IsExcludedVisualRendererType("ParticleSystemRenderer"), "particles excluded");
            Assert(StealthPolicy.IsExcludedVisualRendererType("TrailRenderer"), "trails excluded");
            Assert(StealthPolicy.IsExcludedVisualRendererType("LineRenderer"), "lines excluded");
            Assert(StealthPolicy.IsExcludedVisualRendererType("VFXRenderer"), "VFX renderer excluded");
            Assert(StealthPolicy.IsExcludedVisualRendererType("BloodDecalRenderer"), "decals excluded");
            Assert(!StealthPolicy.IsExcludedVisualRendererType("SkinnedMeshRenderer"), "skinned armor/body kept");
            Assert(!StealthPolicy.IsExcludedVisualRendererType("MeshRenderer"), "weapon mesh kept");

            Assert(StealthPolicy.ShouldApplyVisualFallback(true, false), "sync ON when sim active and view false");
            Assert(StealthPolicy.ShouldApplyVisualFallback(false, true), "sync OFF when sim inactive and view true");
            Assert(!StealthPolicy.ShouldApplyVisualFallback(true, true), "no redundant ON sync");
            Assert(!StealthPolicy.ShouldApplyVisualFallback(false, false), "no redundant OFF sync");

            Assert(!StealthPolicy.ShouldTriggerVisualFallback(true, false, 0), "grace frame 0 defers to native Quantum event");
            Assert(!StealthPolicy.ShouldTriggerVisualFallback(true, false, StealthPolicy.VisualFallbackGraceFrames - 1), "grace period suppresses double fade");
            Assert(StealthPolicy.ShouldTriggerVisualFallback(true, false, StealthPolicy.VisualFallbackGraceFrames), "ON fallback fires after grace frames");
            Assert(StealthPolicy.ShouldTriggerVisualFallback(false, true, StealthPolicy.VisualFallbackGraceFrames + 1), "OFF fallback fires after grace frames");
            Assert(!StealthPolicy.ShouldTriggerVisualFallback(true, true, StealthPolicy.VisualFallbackGraceFrames + 5), "matched ON state never triggers fallback");
            Assert(!StealthPolicy.ShouldTriggerVisualFallback(false, false, StealthPolicy.VisualFallbackGraceFrames + 5), "matched OFF state never triggers fallback");
        });

        Run("wall sneak undetected mode and 100%-responsive X wall-tap state transitions", () =>
        {
            Equal(WallSneakMode.Undetected, StealthPolicy.ParseWallSneakMode(null));
            Equal(WallSneakMode.Undetected, StealthPolicy.ParseWallSneakMode(""));
            Equal(WallSneakMode.Undetected, StealthPolicy.ParseWallSneakMode("undetected"));
            Equal(WallSneakMode.Undetected, StealthPolicy.ParseWallSneakMode("NATIVE"));
            Equal(WallSneakMode.Always, StealthPolicy.ParseWallSneakMode("", legacyAutoSneaking: true));
            Equal(WallSneakMode.Always, StealthPolicy.ParseWallSneakMode("always"));
            Equal(WallSneakMode.Manual, StealthPolicy.ParseWallSneakMode("manual"));
            Equal(WallSneakMode.Manual, StealthPolicy.ParseWallSneakMode("off", legacyAutoSneaking: true));

            Equal("undetected", StealthPolicy.WallSneakModeText(WallSneakMode.Undetected));
            Equal("always", StealthPolicy.WallSneakModeText(WallSneakMode.Always));
            Equal("manual", StealthPolicy.WallSneakModeText(WallSneakMode.Manual));

            // Undetected mode: auto-stick when not in combat, no attackers, not locked on
            Assert(StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: 0, attackersCount: 0,
                isInvisible: false, hasLockedTarget: false, currentlySidling: false, currentAutoSneaking: false),
                "undetected + unlocked enables AutoSneaking");

            // Spotted in combat or targeted by attackers -> disable AutoSneaking unless invisible
            Assert(!StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: StealthPolicy.HeroFlagSelfInCombat, attackersCount: 0,
                isInvisible: false, hasLockedTarget: false, currentlySidling: false, currentAutoSneaking: true),
                "SelfInCombat disables AutoSneaking when visible");
            Assert(!StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: 0, attackersCount: 1,
                isInvisible: false, hasLockedTarget: false, currentlySidling: false, currentAutoSneaking: true),
                "attackersCount > 0 disables AutoSneaking when visible");
            Assert(!StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: 0, attackersCount: 0,
                isInvisible: false, hasLockedTarget: true, currentlySidling: false, currentAutoSneaking: true),
                "locked target disables AutoSneaking");

            // Invisible bypasses detection, unless locked on
            Assert(StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: StealthPolicy.HeroFlagSelfInCombat, attackersCount: 2,
                isInvisible: true, hasLockedTarget: false, currentlySidling: false, currentAutoSneaking: false),
                "invisible + unlocked re-enables AutoSneaking even with combat/attackers");
            Assert(!StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: 0, attackersCount: 0,
                isInvisible: true, hasLockedTarget: true, currentlySidling: false, currentAutoSneaking: true),
                "locked target blocks AutoSneaking even while invisible");

            // Mid-sidle preserves current AutoSneaking bit to avoid sticky hysteresis jitter
            Assert(StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: StealthPolicy.HeroFlagSelfInCombat, attackersCount: 1,
                isInvisible: false, hasLockedTarget: false, currentlySidling: true, currentAutoSneaking: true),
                "mid-sidle preserves active AutoSneaking");
            Assert(!StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Undetected, sidlingEnabled: true, heroFlags: 0, attackersCount: 0,
                isInvisible: false, hasLockedTarget: false, currentlySidling: true, currentAutoSneaking: false),
                "mid-sidle preserves inactive AutoSneaking");

            // Always / Manual / disabled sidling
            Assert(StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Always, sidlingEnabled: true, heroFlags: StealthPolicy.HeroFlagSelfInCombat, attackersCount: 3,
                isInvisible: false, hasLockedTarget: true, currentlySidling: false, currentAutoSneaking: false),
                "always mode forces AutoSneaking");
            Assert(!StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Manual, sidlingEnabled: true, heroFlags: 0, attackersCount: 0,
                isInvisible: true, hasLockedTarget: false, currentlySidling: false, currentAutoSneaking: true),
                "manual mode keeps AutoSneaking off");
            Assert(!StealthPolicy.ShouldEnableAutoSneaking(
                WallSneakMode.Always, sidlingEnabled: false, heroFlags: 0, attackersCount: 0,
                isInvisible: true, hasLockedTarget: false, currentlySidling: true, currentAutoSneaking: true),
                "sidlingEnabled=false clears AutoSneaking even mid-sidle");

            // Wall-tap (X / Attack) responsiveness across all SneakingState values
            Equal(WallTapAction.QueueTap, StealthPolicy.ShouldTriggerWallTap(true, true, StealthPolicy.SneakingStateStarting));
            Equal(WallTapAction.StartTapNow, StealthPolicy.ShouldTriggerWallTap(true, true, StealthPolicy.SneakingStateIdle));
            Equal(WallTapAction.StartTapNow, StealthPolicy.ShouldTriggerWallTap(true, true, StealthPolicy.SneakingStateMovingLeft));
            Equal(WallTapAction.StartTapNow, StealthPolicy.ShouldTriggerWallTap(true, true, StealthPolicy.SneakingStateMovingRight));
            // Counterexamples: Tap, Exiting, unpressed, disabled, invalid state
            Equal(WallTapAction.None, StealthPolicy.ShouldTriggerWallTap(true, true, StealthPolicy.SneakingStateTap));
            Equal(WallTapAction.None, StealthPolicy.ShouldTriggerWallTap(true, true, StealthPolicy.SneakingStateExiting));
            Equal(WallTapAction.None, StealthPolicy.ShouldTriggerWallTap(true, false, StealthPolicy.SneakingStateIdle));
            Equal(WallTapAction.None, StealthPolicy.ShouldTriggerWallTap(false, true, StealthPolicy.SneakingStateIdle));
            Equal(WallTapAction.None, StealthPolicy.ShouldTriggerWallTap(true, true, 99));
        });

        Run("wall sneak relaxed surface flags and parameter selection", () =>
        {
            const int allRelevant =
                StealthPolicy.MeshTriangleFlagDamageSurface |
                0x04 | // NotEdgeClimbable
                StealthPolicy.MeshTriangleFlagNotSneakable |
                StealthPolicy.MeshTriangleFlagWallClimbable |
                0x80;  // FromInteractable

            int relaxedCleared = StealthPolicy.SanitizeWallSurfaceFlags(allRelevant, relaxedWallsEnabled: true);
            Equal(allRelevant & ~StealthPolicy.MeshTriangleFlagNotSneakable, relaxedCleared);
            Assert((relaxedCleared & StealthPolicy.MeshTriangleFlagNotSneakable) == 0, "NotSneakable bit cleared");
            Assert((relaxedCleared & StealthPolicy.MeshTriangleFlagWallClimbable) != 0, "WallClimbable preserved");
            Assert((relaxedCleared & StealthPolicy.MeshTriangleFlagDamageSurface) != 0, "DamageSurface preserved");

            // Counterexamples: relaxed=false preserves NotSneakable; pure WallClimbable stays intact
            Equal(allRelevant, StealthPolicy.SanitizeWallSurfaceFlags(allRelevant, relaxedWallsEnabled: false));
            Equal(StealthPolicy.MeshTriangleFlagWallClimbable,
                StealthPolicy.SanitizeWallSurfaceFlags(StealthPolicy.MeshTriangleFlagWallClimbable, relaxedWallsEnabled: true));
            Equal(0, StealthPolicy.SanitizeWallSurfaceFlags(StealthPolicy.MeshTriangleFlagNotSneakable, relaxedWallsEnabled: true));

            // Parameter selection & bounds vs vanilla QDB baselines
            Equal(StealthPolicy.RelaxedMinWallHeightRaw, StealthPolicy.SelectWallParamRaw(91750L, StealthPolicy.RelaxedMinWallHeightRaw, true));
            Equal(91750L, StealthPolicy.SelectWallParamRaw(91750L, StealthPolicy.RelaxedMinWallHeightRaw, false));
            Assert(StealthPolicy.RelaxedMinWallHeightRaw > 0 && StealthPolicy.RelaxedMinWallHeightRaw < 91750L, "height relaxed below 1.4m");
            Assert(StealthPolicy.RelaxedWallMinWidthRaw > 0 && StealthPolicy.RelaxedWallMinWidthRaw < 65536L, "width relaxed below 1.0m");
            Assert(StealthPolicy.RelaxedMaxWallDistanceRaw > 32768L, "max distance relaxed above 0.5m");
            Assert(StealthPolicy.RelaxedEnterStickyDelayRaw > 0 && StealthPolicy.RelaxedEnterStickyDelayRaw < 19660L, "enter delay relaxed below 0.3s");
            Assert(StealthPolicy.RelaxedEnterStickyAngleRaw > 2949120L, "enter angle relaxed above 45 deg");
            Assert(StealthPolicy.RelaxedStartDelayRaw > 0 && StealthPolicy.RelaxedStartDelayRaw < 6552L, "start delay relaxed below 0.1s");
            Assert(StealthPolicy.RelaxedStartAngleRaw > 3276800L, "start angle relaxed above 50 deg");
            Assert(StealthPolicy.RelaxedMinWallAngleCosineRaw > 0 && StealthPolicy.RelaxedMinWallAngleCosineRaw < 19660L, "wall cosine relaxed below 0.3");
        });

        Run("auto-sticky sidling surface anchor projection fixes 8-frame stall", () =>
        {
            // 1. 8-frame continuous sidle regression: wall along X-axis at Z=0, normal=(0, +1), WallDistance=0.15m (9830).
            // QuerySneakingSurface is throttled and leaves SneakSurface.point frozen at (0, 0) for 7 frames.
            const long stepPerFrame = 1638L; // ~0.025m/frame (1.5 m/s @ 60Hz)
            const long wallDist = 9830L;     // 0.15m
            const long unitOne = 65536L;     // 1.0
            long pointX = 0L;
            long pointZ = 0L;
            long totalAdvance = 0L;

            for (int frame = 0; frame < 8; frame++)
            {
                long heroX = pointX + stepPerFrame;
                long heroZ = wallDist;
                Assert(StealthPolicy.TryProjectHeroOntoSneakSurface(
                    inAutoStickyMode: true,
                    surfaceValid: true,
                    sneakingState: StealthPolicy.SneakingStateMovingRight,
                    heroXRaw: heroX,
                    heroZRaw: heroZ,
                    pointXRaw: pointX,
                    pointZRaw: pointZ,
                    normalXRaw: 0L,
                    normalZRaw: unitOne,
                    out long projX,
                    out long projZ), $"frame {frame} must project SneakSurface.point forward");

                Equal(heroX, projX);
                Equal(0L, projZ);
                totalAdvance += projX - pointX;
                pointX = projX;
                pointZ = projZ;
            }
            Equal(8L * stepPerFrame, totalAdvance);

            // 2. Diagonal 45-degree wall: normal=(0.7071, 0.7071) -> tangent=(0.7071, -0.7071).
            // Hero at P0 + 0.15m * N + 0.10m * T should project onto P0 + 0.10m * T within < 0.0001m (<= 2 FP units).
            const long diag = 46341L;      // 1/sqrt(2) in Q48.16
            const long lateral = 6554L;    // 0.10m
            long p0X = 655360L;            // 10.0m
            long p0Z = -327680L;           // -5.0m
            long diagHeroX = p0X + StealthPolicy.FpMulRaw(wallDist, diag) + StealthPolicy.FpMulRaw(lateral, diag);
            long diagHeroZ = p0Z + StealthPolicy.FpMulRaw(wallDist, diag) - StealthPolicy.FpMulRaw(lateral, diag);
            Assert(StealthPolicy.TryProjectHeroOntoSneakSurface(
                inAutoStickyMode: true,
                surfaceValid: true,
                sneakingState: StealthPolicy.SneakingStateMovingLeft,
                heroXRaw: diagHeroX,
                heroZRaw: diagHeroZ,
                pointXRaw: p0X,
                pointZRaw: p0Z,
                normalXRaw: diag,
                normalZRaw: diag,
                out long diagProjX,
                out long diagProjZ), "diagonal wall projection succeeds");
            long expectedDiagX = p0X + StealthPolicy.FpMulRaw(lateral, diag);
            long expectedDiagZ = p0Z - StealthPolicy.FpMulRaw(lateral, diag);
            Assert(Math.Abs(diagProjX - expectedDiagX) <= 2, $"diag projX {diagProjX} close to {expectedDiagX}");
            Assert(Math.Abs(diagProjZ - expectedDiagZ) <= 2, $"diag projZ {diagProjZ} close to {expectedDiagZ}");

            // 3. Idempotent when hero is already directly in front of SneakSurface.point
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                inAutoStickyMode: true,
                surfaceValid: true,
                sneakingState: StealthPolicy.SneakingStateMovingRight,
                heroXRaw: 0L,
                heroZRaw: wallDist,
                pointXRaw: 0L,
                pointZRaw: 0L,
                normalXRaw: 0L,
                normalZRaw: unitOne,
                out long idleX,
                out long idleZ), "no-op when already projected");
            Equal(0L, idleX);
            Equal(0L, idleZ);

            // 4. Counterexamples: manual mode, invalid surface, non-moving states, degenerate normals, excessive drift
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                false, true, StealthPolicy.SneakingStateMovingRight, stepPerFrame, wallDist, 0L, 0L, 0L, unitOne, out _, out _),
                "manual mode untouched");
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                true, false, StealthPolicy.SneakingStateMovingRight, stepPerFrame, wallDist, 0L, 0L, 0L, unitOne, out _, out _),
                "invalid surface untouched");
            foreach (int nonMovingState in new[]
            {
                StealthPolicy.SneakingStateStarting,
                StealthPolicy.SneakingStateIdle,
                StealthPolicy.SneakingStateTap,
                StealthPolicy.SneakingStateExiting,
                99,
            })
            {
                Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                    true, true, nonMovingState, stepPerFrame, wallDist, 0L, 0L, 0L, unitOne, out _, out _),
                    $"state {nonMovingState} untouched");
            }
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                true, true, StealthPolicy.SneakingStateMovingRight, stepPerFrame, wallDist, 0L, 0L, 0L, 0L, out _, out _),
                "zero normal rejected");
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                true, true, StealthPolicy.SneakingStateMovingRight, stepPerFrame, wallDist, 0L, 0L, 2L * unitOne, 0L, out _, out _),
                "oversized normal rejected");
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                true, true, StealthPolicy.SneakingStateMovingRight, stepPerFrame, wallDist, 0L, 0L, 13107L, 13107L, out _, out _),
                "sub-unit normal rejected");
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                true, true, StealthPolicy.SneakingStateMovingRight, 2L * unitOne, wallDist, 0L, 0L, 0L, unitOne, out _, out _),
                "excessive component drift rejected");
            Assert(!StealthPolicy.TryProjectHeroOntoSneakSurface(
                true, true, StealthPolicy.SneakingStateMovingRight, 80000L, 80000L, 0L, 0L, 0L, unitOne, out _, out _),
                "excessive squared distance drift rejected");
        });

        Run("version and hook contract table sanity", () =>
        {
            Equal("0.1.2-t136.1", StealthPolicy.Version);
            Equal("22928553", StealthPolicy.TargetBuildId);
            Equal(22, StealthPolicy.Hooks.Length);
            var keys = StealthPolicy.Hooks.Select(h => h.Type + "." + h.Method + "(" + string.Join(",", h.Args) + ")").ToList();
            Equal(keys.Count, keys.Distinct().Count());
        });

        Console.WriteLine($"StealthTests: {_tests - _failures}/{_tests} passed, {_failures} failed");
        return _failures == 0 ? 0 : 1;
    }

    private static void Run(string name, Action body)
    {
        ++_tests;
        try { body(); Console.WriteLine("PASS: " + name); }
        catch (Exception e) { ++_failures; Console.WriteLine("FAIL: " + name + " -> " + e.Message); }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"expected {expected}, got {actual}");
    }
}
