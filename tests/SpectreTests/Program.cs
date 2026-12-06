using System;
using System.Collections.Generic;
using System.Linq;
using Spectre;

// Pure managed unit tests for NRFWSpectre (zero vendor/game references, includes counterexamples).
internal static class Program
{
    private static int _tests;
    private static int _failures;

    private static int Main()
    {
        Run("MissingSystems detects absent InvisibilitySystem and avoids duplicate registration", () =>
        {
            Equal(1, SpectrePolicy.MissingSystems(Array.Empty<string>()).Length);
            Equal("InvisibilitySystem", SpectrePolicy.MissingSystems(new[] { "CorpseMarkerSystem" })[0]);
            Equal(1, SpectrePolicy.MissingSystems(null).Length);
            // Counterexample: already registered -> nothing to append
            Equal(0, SpectrePolicy.MissingSystems(new[] { "InvisibilitySystem", "EndOfFrameSystem" }).Length);
        });

        Run("persistent invisibility handoff, toggle-off gating and Focus drain arithmetic", () =>
        {
            Assert(SpectrePolicy.ShouldBeginPersistentInvisibility(true, false), "first invisible tick triggers handoff");
            Assert(!SpectrePolicy.ShouldBeginPersistentInvisibility(false, false), "pending delay tick does not handoff");
            Assert(!SpectrePolicy.ShouldBeginPersistentInvisibility(true, true), "already persistent does not double-handoff");

            Assert(SpectrePolicy.ShouldFinishLayerForPersistent(true), "persistent entity frees Action Layer 1");
            Assert(!SpectrePolicy.ShouldFinishLayerForPersistent(false), "non-persistent action runs normally");

            Assert(SpectrePolicy.ShouldSkipCleanupForHandoff(true, true), "handoff skips Layer-1 Deactivate cleanup");
            Assert(!SpectrePolicy.ShouldSkipCleanupForHandoff(true, false), "subsequent cleanup is not skipped once handoff flag consumed");
            Assert(!SpectrePolicy.ShouldSkipCleanupForHandoff(false, true), "non-persistent entity runs cleanup");

            long minDur = 16384L; // 0.25s in Q48.16 FP
            Assert(!SpectrePolicy.CanToggleOffPersistent(0L, minDur), "0s < 0.25s blocks immediate toggle-off");
            Assert(!SpectrePolicy.CanToggleOffPersistent(16383L, minDur), "just under 0.25s blocks toggle-off");
            Assert(SpectrePolicy.CanToggleOffPersistent(16384L, minDur), "exact 0.25s allows toggle-off");
            Assert(SpectrePolicy.CanToggleOffPersistent(65536L, minDur), "1.0s allows toggle-off");
            Assert(SpectrePolicy.CanToggleOffPersistent(0L, -100L), "negative minDuration treated as 0");

            // 5.0 Focus/s over ~1/60s (~1092 raw) -> 5460 raw/tick
            long fivePerSec = 5L << 16;
            long dt60Hz = 1092L;
            Equal(5L * dt60Hz, SpectrePolicy.ComputeFocusDrainRaw(fivePerSec, dt60Hz));
            // Fractional drain (1.5 Focus/s * 0.5s = 0.75 -> 49152 raw)
            Equal(49152L, SpectrePolicy.ComputeFocusDrainRaw(98304L, 32768L));
            // Counterexamples for zero/negative
            Equal(0L, SpectrePolicy.ComputeFocusDrainRaw(0L, dt60Hz));
            Equal(0L, SpectrePolicy.ComputeFocusDrainRaw(-fivePerSec, dt60Hz));
            Equal(0L, SpectrePolicy.ComputeFocusDrainRaw(fivePerSec, 0L));
            Equal(0L, SpectrePolicy.ComputeFocusDrainRaw(fivePerSec, -dt60Hz));

            Assert(SpectrePolicy.HasEnoughFocusForDrain(5460L, 5460L, false), "exact focus pays drain");
            Assert(!SpectrePolicy.HasEnoughFocusForDrain(5459L, 5460L, false), "insufficient focus depletes stealth");
            Assert(SpectrePolicy.HasEnoughFocusForDrain(0L, 5460L, true), "infinite focus sustains stealth at 0");
            Assert(SpectrePolicy.HasEnoughFocusForDrain(0L, 0L, false), "zero drain sustains stealth");
        });

        Run("break-on-damage, break-on-attack flags, renderer filtering and visual grace", () =>
        {
            long minDur = 16384L;
            Assert(SpectrePolicy.ShouldBreakOnDamage(true, SpectrePolicy.DamageResponseTaken, 1L, 0L, 0L), "taken HP damage breaks");
            Assert(SpectrePolicy.ShouldBreakOnDamage(true, SpectrePolicy.DamageResponseTaken, 0L, 1L, 0L), "taken poise damage breaks");
            Assert(SpectrePolicy.ShouldBreakOnDamage(true, SpectrePolicy.DamageResponseTaken, 0L, 0L, 1L), "taken stagger breaks");
            // Counterexamples:
            Assert(!SpectrePolicy.ShouldBreakOnDamage(false, SpectrePolicy.DamageResponseTaken, 100L, 0L, 0L), "BreakOnDamage=false ignored");
            Assert(!SpectrePolicy.ShouldBreakOnDamage(true, 3 /*Blocked*/, 100L, 0L, 0L), "blocked hit ignored");
            Assert(!SpectrePolicy.ShouldBreakOnDamage(true, 5 /*Dodged*/, 100L, 0L, 0L), "dodged hit ignored");
            Assert(!SpectrePolicy.ShouldBreakOnDamage(true, SpectrePolicy.DamageResponseTaken, 0L, 0L, 0L), "zero-effect hit ignored");

            Assert(SpectrePolicy.ShouldBreakOnAttack(true, SpectrePolicy.HeroFlagExecutingWeaponAttack, minDur, minDur), "light attack breaks");
            Assert(SpectrePolicy.ShouldBreakOnAttack(true, SpectrePolicy.HeroFlagExecutingWeaponSpecial, 65536L, minDur), "weapon special breaks");
            Assert(SpectrePolicy.ShouldBreakOnAttack(true, SpectrePolicy.HeroFlagExecutingWeaponChargeAttack, 65536L, minDur), "charge attack breaks");
            Assert(SpectrePolicy.ShouldBreakOnAttack(true, SpectrePolicy.HeroFlagExecutingRunAttack, 65536L, minDur), "run attack breaks");
            // Counterexamples:
            Assert(!SpectrePolicy.ShouldBreakOnAttack(false, SpectrePolicy.HeroFlagExecutingWeaponAttack, 65536L, minDur), "BreakOnAttack=false ignored");
            Assert(!SpectrePolicy.ShouldBreakOnAttack(true, SpectrePolicy.HeroFlagExecutingWeaponAttack, minDur - 1, minDur), "before minDuration ignored");
            Assert(!SpectrePolicy.ShouldBreakOnAttack(true, 0x02 | 0x80 | 0x4000, 65536L, minDur), "healing/utility/combat flags do not break");

            Assert(SpectrePolicy.IsExcludedVisualRendererType(null), "null type excluded");
            Assert(SpectrePolicy.IsExcludedVisualRendererType("ParticleSystemRenderer"), "particles excluded");
            Assert(SpectrePolicy.IsExcludedVisualRendererType("TrailRenderer"), "trails excluded");
            Assert(SpectrePolicy.IsExcludedVisualRendererType("LineRenderer"), "lines excluded");
            Assert(SpectrePolicy.IsExcludedVisualRendererType("VFXRenderer"), "VFX renderer excluded");
            Assert(SpectrePolicy.IsExcludedVisualRendererType("BloodDecalRenderer"), "decals excluded");
            Assert(!SpectrePolicy.IsExcludedVisualRendererType("SkinnedMeshRenderer"), "skinned armor/body kept");
            Assert(!SpectrePolicy.IsExcludedVisualRendererType("MeshRenderer"), "weapon mesh kept");

            Assert(SpectrePolicy.ShouldApplyVisualFallback(true, false), "sync ON when sim active and view false");
            Assert(SpectrePolicy.ShouldApplyVisualFallback(false, true), "sync OFF when sim inactive and view true");
            Assert(!SpectrePolicy.ShouldApplyVisualFallback(true, true), "no redundant ON sync");
            Assert(!SpectrePolicy.ShouldApplyVisualFallback(false, false), "no redundant OFF sync");

            Assert(!SpectrePolicy.ShouldTriggerVisualFallback(true, false, 0), "grace frame 0 defers to native Quantum event");
            Assert(!SpectrePolicy.ShouldTriggerVisualFallback(true, false, SpectrePolicy.VisualFallbackGraceFrames - 1), "grace period suppresses double fade");
            Assert(SpectrePolicy.ShouldTriggerVisualFallback(true, false, SpectrePolicy.VisualFallbackGraceFrames), "ON fallback fires after grace frames");
            Assert(SpectrePolicy.ShouldTriggerVisualFallback(false, true, SpectrePolicy.VisualFallbackGraceFrames + 1), "OFF fallback fires after grace frames");
            Assert(!SpectrePolicy.ShouldTriggerVisualFallback(true, true, SpectrePolicy.VisualFallbackGraceFrames + 5), "matched ON state never triggers fallback");
            Assert(!SpectrePolicy.ShouldTriggerVisualFallback(false, false, SpectrePolicy.VisualFallbackGraceFrames + 5), "matched OFF state never triggers fallback");
        });

        Run("empty timeline guard only blocks non-QBridge InvisibilityActionView when both timelines are null", () =>
        {
            Assert(SpectrePolicy.ShouldGuardEmptyTimeline(true, useAsQAction: false, false, false), "empty non-QBridge InvisibilityActionView guarded");
            // Counterexamples:
            Assert(!SpectrePolicy.ShouldGuardEmptyTimeline(true, useAsQAction: true, false, false), "QBridge InvisibilityActionView must NOT be blocked so specialBuff plays");
            Assert(!SpectrePolicy.ShouldGuardEmptyTimeline(false, useAsQAction: false, false, false), "other TimelineActionView untouched");
            Assert(!SpectrePolicy.ShouldGuardEmptyTimeline(true, useAsQAction: false, true, false), "non-null Timeline runs normally");
            Assert(!SpectrePolicy.ShouldGuardEmptyTimeline(true, useAsQAction: false, false, true), "non-null EffectiveTimeline runs normally");
            Assert(!SpectrePolicy.ShouldGuardEmptyTimeline(true, useAsQAction: true, true, true), "both timelines present runs normally");
        });

        Run("spectre cast delay, Wwise events, cast whoosh timing and smooth fade-in curve", () =>
        {
            // ActivationDelay must exceed 50-frame Startup (54613 raw) so full raise + body sweep finishes before invisibility activates.
            Assert(SpectrePolicy.SpectreCastActivationDelayRaw > 54613L, "cast delay covers Startup raise");
            Assert(SpectrePolicy.SpectreCastActivationDelayRaw > 32768L, "cast delay extended beyond vanilla 0.5s");
            Assert(SpectrePolicy.SpectreCastActivationDelayRaw <= 76458L, "cast delay fits within specialBuff 1.167s window");

            // Wwise Combat bank event IDs must be non-zero and distinct.
            var eventIds = new[]
            {
                SpectrePolicy.WwiseEventMagicHealStart,
                SpectrePolicy.WwiseEventArmSweepWhoosh,
                SpectrePolicy.WwiseEventMagicBlink,
            };
            Assert(eventIds.All(id => id != 0u), "all Wwise event IDs non-zero");
            Equal(3, eventIds.Distinct().Count());

            // Whoosh timing + counterexamples
            Assert(SpectrePolicy.ShouldPlayCastWhoosh(true, false, false, false, SpectrePolicy.SpectreWhooshDelaySeconds), "whoosh fires at 0.683s");
            Assert(!SpectrePolicy.ShouldPlayCastWhoosh(true, false, false, false, 0.682f), "before 0.683s does not fire");
            Assert(!SpectrePolicy.ShouldPlayCastWhoosh(false, false, false, false, 1.0f), "inactive cast does not fire");
            Assert(!SpectrePolicy.ShouldPlayCastWhoosh(true, true, false, false, 1.0f), "cancelled cast never fires late whoosh");
            Assert(!SpectrePolicy.ShouldPlayCastWhoosh(true, false, true, false, 1.0f), "already-played whoosh never fires twice");
            Assert(!SpectrePolicy.ShouldPlayCastWhoosh(true, false, false, true, 1.0f), "already-invisible never fires cast whoosh");

            // Smooth fade-in duration clamping
            Equal(SpectrePolicy.DefaultSmoothFadeInDuration, SpectrePolicy.ClampFadeInDuration(float.NaN));
            Equal(SpectrePolicy.MinSmoothFadeInDuration, SpectrePolicy.ClampFadeInDuration(0.01f));
            Equal(SpectrePolicy.MinSmoothFadeInDuration, SpectrePolicy.ClampFadeInDuration(float.NegativeInfinity));
            Equal(SpectrePolicy.MaxSmoothFadeInDuration, SpectrePolicy.ClampFadeInDuration(5.0f));
            Equal(SpectrePolicy.MaxSmoothFadeInDuration, SpectrePolicy.ClampFadeInDuration(float.PositiveInfinity));
            Equal(0.38f, SpectrePolicy.ClampFadeInDuration(0.38f));

            // Smooth ease-out alpha sweep from 1.0 -> 0.3 (never snaps in 1 frame)
            Equal(1.0f, SpectrePolicy.EvaluateFadeInAlpha(0.0f, 0.38f, 1.0f, 0.3f));
            Equal(1.0f, SpectrePolicy.EvaluateFadeInAlpha(-0.05f, 0.38f, 1.0f, 0.3f));
            float a1 = SpectrePolicy.EvaluateFadeInAlpha(0.05f, 0.38f, 1.0f, 0.3f);
            float a2 = SpectrePolicy.EvaluateFadeInAlpha(0.10f, 0.38f, 1.0f, 0.3f);
            float a3 = SpectrePolicy.EvaluateFadeInAlpha(0.20f, 0.38f, 1.0f, 0.3f);
            float a4 = SpectrePolicy.EvaluateFadeInAlpha(0.30f, 0.38f, 1.0f, 0.3f);
            Assert(a1 < 1.0f && a1 > a2 && a2 > a3 && a3 > a4 && a4 > 0.3f, "strictly monotonic smooth fade-in curve");
            Equal(0.3f, SpectrePolicy.EvaluateFadeInAlpha(0.38f, 0.38f, 1.0f, 0.3f));
            Equal(0.3f, SpectrePolicy.EvaluateFadeInAlpha(1.0f, 0.38f, 1.0f, 0.3f));
            Assert(SpectrePolicy.EvaluateFadeInAlpha(0.05f, 0.0f, 1.0f, 0.3f) > 0.3f, "zero duration clamps to MinSmoothFadeInDuration instead of instant snap");
        });

        Run("co-op determinism gates and per-activity Eleanor shelf delivery", () =>
        {
            Equal(SpectreCoopMode.Auto, SpectrePolicy.ParseCoopMode("auto"));
            Equal(SpectreCoopMode.Auto, SpectrePolicy.ParseCoopMode(""));
            Equal(SpectreCoopMode.Auto, SpectrePolicy.ParseCoopMode("unknown"));
            Equal(SpectreCoopMode.On, SpectrePolicy.ParseCoopMode("ON"));
            Equal(SpectreCoopMode.On, SpectrePolicy.ParseCoopMode("safe"));
            Equal(SpectreCoopMode.Off, SpectrePolicy.ParseCoopMode("off"));
            Equal(SpectreCoopMode.Off, SpectrePolicy.ParseCoopMode("false"));

            // Strict offline-only simulation handoff (even if coop_sync=off, online never runs managed-dict handoff)
            Assert(SpectrePolicy.AllowPersistentHandoff(true), "confirmed offline allows persistent handoff");
            Assert(!SpectrePolicy.AllowPersistentHandoff(false), "online session rejects persistent handoff");
            Assert(!SpectrePolicy.AllowPersistentHandoff(null), "undecided session rejects persistent handoff");

            // Shop rows & local writes
            Assert(!SpectrePolicy.IsCoopSafe(SpectreCoopMode.Auto, true), "auto+offline is normal");
            Assert(SpectrePolicy.IsCoopSafe(SpectreCoopMode.Auto, false), "auto+online is safe");
            Assert(SpectrePolicy.IsCoopSafe(SpectreCoopMode.Auto, null), "auto+unknown fails closed to safe");
            Assert(SpectrePolicy.IsCoopSafe(SpectreCoopMode.On, true), "on+offline is safe");
            Assert(!SpectrePolicy.IsCoopSafe(SpectreCoopMode.Off, false), "off+online is normal");

            Assert(SpectrePolicy.AllowShopRows(SpectreCoopMode.Auto, true), "auto+offline allows shop rows");
            Assert(SpectrePolicy.AllowShopRows(SpectreCoopMode.Auto, null), "auto+unknown allows shop rows at content init");
            Assert(!SpectrePolicy.AllowShopRows(SpectreCoopMode.Auto, false), "auto+online blocks shop rows");
            Assert(!SpectrePolicy.AllowShopRows(SpectreCoopMode.On, true), "on blocks shop rows");
            Assert(SpectrePolicy.AllowLocalWrites(SpectreCoopMode.Auto, true), "auto+offline allows shelf top-up");
            Assert(!SpectrePolicy.AllowLocalWrites(SpectreCoopMode.Auto, false), "auto+online blocks shelf top-up");
            Assert(!SpectrePolicy.AllowLocalWrites(SpectreCoopMode.Auto, null), "auto+unknown blocks shelf top-up");

            // Shelf delivery state machine: once confirmed, a purchase does not re-trigger top-up
            Assert(SpectrePolicy.ShouldCheckShelfActivity(done: false, faults: 0), "fresh shelf activity checked");
            Assert(SpectrePolicy.ShouldCheckShelfActivity(done: false, faults: SpectrePolicy.MaxShelfFaults - 1), "under fault limit checked");
            Assert(!SpectrePolicy.ShouldCheckShelfActivity(done: true, faults: 0), "completed shelf never restocked after purchase");
            Assert(!SpectrePolicy.ShouldCheckShelfActivity(done: false, faults: SpectrePolicy.MaxShelfFaults), "fault-capped shelf skipped");

            Assert(SpectrePolicy.ShouldTopUpShelf(0, 1), "0 < 1 triggers top-up");
            Assert(!SpectrePolicy.ShouldTopUpShelf(1, 1), "1 >= 1 skips top-up");
            Assert(!SpectrePolicy.ShouldTopUpShelf(2, 1), "2 >= 1 skips top-up");
            Assert(!SpectrePolicy.ShouldTopUpShelf(0, 0), "0 wanted never tops up");

            ulong d1 = SpectrePolicy.Digest("0.1.0|True|True");
            ulong d2 = SpectrePolicy.Digest("0.1.0|True|True");
            ulong d3 = SpectrePolicy.Digest("0.1.0|True|False");
            Equal(d1, d2);
            Assert(d1 != d3, "digest changes when config changes");
        });

        Run("Eleanor tables, activities, build constants and hook contract table sanity", () =>
        {
            Equal("22928553", SpectrePolicy.TargetBuildId);
            Equal(3603178977604993781L, SpectrePolicy.SpectreRuneGuid);
            Equal(669495641523879933L, SpectrePolicy.SpectreActionGuid);
            Equal(4, SpectrePolicy.EleanorStockTables.Length);
            Equal(4, SpectrePolicy.EleanorStockTables.Select(t => t.Table).Distinct().Count());
            Equal(6, SpectrePolicy.EleanorRestockActivities.Length);
            Equal(6, SpectrePolicy.EleanorRestockActivities.Select(a => a.Activity).Distinct().Count());
            Equal(16, SpectrePolicy.Hooks.Length);
            var keys = SpectrePolicy.Hooks.Select(h => h.Type + "." + h.Method + "(" + string.Join(",", h.Args) + ")").ToList();
            Equal(keys.Count, keys.Distinct().Count());
        });

        Run("batched file log flush policy and class-pointer check (T-145)", () =>
        {
            Assert(!SpectrePolicy.ShouldFlushLogBatch(0, force: true, 1000, 0), "empty batch never flushes");
            Assert(!SpectrePolicy.ShouldFlushLogBatch(1, force: false, 499, 500), "defers flush before 500 ms interval");
            Assert(SpectrePolicy.ShouldFlushLogBatch(1, force: false, 500, 500), "flushes at 500 ms deadline");
            Assert(SpectrePolicy.ShouldFlushLogBatch(SpectrePolicy.LogFlushBatchThreshold, force: false, 100, 500),
                "flushes early when batch threshold reached");
            Assert(SpectrePolicy.ShouldFlushLogBatch(1, force: true, 100, 500), "forced flush ignores deadline");

            Assert(SpectrePolicy.MatchesClassPointer(new IntPtr(0x1234), new IntPtr(0x1234)), "identical native class pointers match");
            Assert(!SpectrePolicy.MatchesClassPointer(new IntPtr(0x1234), new IntPtr(0x5678)), "different class pointers reject");
            Assert(!SpectrePolicy.MatchesClassPointer(IntPtr.Zero, IntPtr.Zero), "zero class pointer never matches");
        });

        Console.WriteLine($"SpectreTests: {_tests - _failures}/{_tests} passed, {_failures} failed");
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
