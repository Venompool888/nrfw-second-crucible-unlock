#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NRFWJadeStaff;

internal static class LiveTuningTests
{
    internal static void Run(Action<bool, string> check)
    {
        static bool Near(double a, double b, double eps = 1e-4) => Math.Abs(a - b) <= eps;

        // 1. All 14 distinct action keys <-> GUID bijective mapping
        {
            check(JadeLiveTuning.AllActionKeys.Length == 14, "live tuning has all 14 distinct action keys");
            check(JadeLiveTuning.AllActionKeys.Distinct().Count() == 14, "live tuning action keys are unique");
            var mappedGuids = new HashSet<long>();
            foreach (string key in JadeLiveTuning.AllActionKeys)
            {
                check(JadeLiveTuning.TryGetGuidForActionKey(key, out long guid) && guid != 0,
                    $"live tuning key '{key}' resolves GUID");
                check(JadeLiveTuning.TryGetActionKeyForGuid(guid, out string back) && back == key,
                    $"live tuning GUID round-trips back to '{key}'");
                mappedGuids.Add(guid);
            }
            check(mappedGuids.Count == 14, "all 14 live tuning keys map to 14 unique action GUIDs");
            check(JadeLiveTuning.TryGetActionKeyForGuid(JadeStaffPolicy.ActionJadeB2124KicksGuid, out string kicksKey) &&
                  kicksKey == "jade_b2124_kicks", "Stage 4 Kicks has distinct live tuning key");
            check(JadeLiveTuning.TryGetActionKeyForGuid(JadeStaffPolicy.ActionPlungeSlamGuid, out string plungeKey) &&
                  plungeKey == "jade_plunge_slam", "plunge slam has distinct live tuning key");
            check(JadeLiveTuning.TryGetActionKeyForGuid(JadeStaffPolicy.ActionRuneStaffSlamGuid, out string slamKey) &&
                  slamKey == "jade_staff_slam", "rune staff slam has distinct live tuning key");
            check(JadeLiveTuning.GetMotionClipIdForActionKey("jade_plunge_slam") == JadeStaffPolicy.ClipStaffSlam,
                "plunge slam resolves shared jade_staff_slam motion clip");
        }

        // 2. Built-in presets parity & completeness (baseline, b2-thrust-feel, fast-aggressive)
        {
            var baseline = JadeLiveTuning.CreatePreset(JadeLiveTuning.PresetBaseline);
            var thrust = JadeLiveTuning.CreatePreset(JadeLiveTuning.PresetB2ThrustFeel);
            var fast = JadeLiveTuning.CreatePreset(JadeLiveTuning.PresetFastAggressive);

            foreach (var (name, cfg) in new[] { ("baseline", baseline), ("b2-thrust-feel", thrust), ("fast-aggressive", fast) })
            {
                check(cfg.Format == JadeLiveTuning.FormatLiveTuning, $"{name} format header");
                check(cfg.Enabled, $"{name} enabled default true");
                check(cfg.Actions != null && cfg.Actions.Count == 14, $"{name} defines all 14 actions");
                check(cfg.Collider != null && Near(cfg.Collider.DefaultExtentX, 0.26) && Near(cfg.Collider.DefaultExtentY, 1.42) &&
                      Near(cfg.Collider.DefaultExtentZ, 0.26) && Near(cfg.Collider.ThrustTipExtentY, 0.50) &&
                      Near(cfg.Collider.ThrustTipOffsetY, 0.44), $"{name} staff sweep & thrust-tip collider defaults");
                double expectedDefaultOffsetY = name == "baseline" ? 0.0 : -1.42;
                check(cfg.Collider != null && Near(cfg.Collider.DefaultOffsetY, expectedDefaultOffsetY),
                    $"{name} defaultOffsetY == {expectedDefaultOffsetY}");
                check(cfg.Actions!["jade_b2124"].Hits?.Length == 2, $"{name} jade_b2124 has 2 Studio-254F Spin hits");
                check(cfg.Actions!["jade_b2124_kicks"].Hits?.Length == 3, $"{name} jade_b2124_kicks has 3 Studio-254F sweep+foot hits");
                check(cfg.Actions!["jade_b1"].ClampBackwardRm && cfg.Actions!["jade_b2"].ClampBackwardRm &&
                      cfg.Actions!["jade_b2124"].ClampBackwardRm && cfg.Actions!["jade_b2124_kicks"].ClampBackwardRm,
                    $"{name} enables ClampBackwardRm on all 4 normal combo stages by default");
                check(!cfg.Actions!["jade_run_shadow_kick"].ClampBackwardRm && !cfg.Actions!["jade_parry"].ClampBackwardRm,
                    $"{name} leaves non-normal actions backward RM unclamped");
                if (name == "baseline")
                {
                    check(Near(cfg.Actions!["jade_b1"].ExtraForwardMeters, 0.35) &&
                          Near(cfg.Actions!["jade_b2"].ExtraForwardMeters, 0.40) &&
                          Near(cfg.Actions!["jade_b2124"].ExtraForwardMeters, 0.45) &&
                          Near(cfg.Actions!["jade_b2124_kicks"].ExtraForwardMeters, 0.55) &&
                          Near(cfg.Actions!["jade_roll_trip"].ExtraForwardMeters, 0.55) &&
                          Near(cfg.Actions!["jade_quickstep_strike"].ExtraForwardMeters, 1.10) &&
                          Near(cfg.Actions!["jade_run_shadow_kick"].ExtraForwardMeters, 0.0) &&
                          Near(cfg.Actions!["jade_parry"].ExtraForwardMeters, 0.0),
                        "baseline preset mirrors DefaultExtraForwardMeters (normal 0.35/0.40/0.45/0.55, roll 0.55, quickstep 1.10, run/parry 0.0)");
                }
                check(cfg.Actions!["jade_parry"].Hits?.Length == 0, $"{name} jade_parry has 0 hits");
                check(cfg.Actions!["jade_razorrang_1"].Hits?.Length == 0, $"{name} jade_razorrang_1 has 0 hits");
                check(cfg.Actions!["jade_razorrang_2"].Hits?.Length == 0, $"{name} jade_razorrang_2 has 0 hits");
            }

            // Verify b2-thrust-feel exact numbers
            var tb2 = thrust.Actions!["jade_b2"];
            check(Near(tb2.SpeedScale, 1.08) && Near(tb2.RmForwardScale, 1.35) && tb2.ClampBackwardRm &&
                  Near(tb2.ExtraForwardMeters, 0.45) && tb2.ThrustAudio, "b2-thrust-feel jade_b2 parameters");
            check(tb2.Movement != null && tb2.Movement.OverrideMovement && Near(tb2.Movement.RootMotionScale, 1.25) &&
                  !tb2.Movement.DisableOptimalDistance && Near(tb2.Movement.OptimalDistanceToTarget, 1.35) &&
                  tb2.Movement.UseLinearRootMotionStretch && Near(tb2.Movement.RotateToTargetAngularVelocity, 540.0),
                "b2-thrust-feel jade_b2 movement override");
            check(tb2.Hits != null && tb2.Hits.Length == 3 &&
                  tb2.Hits.All(h => h.AttackDirection == "Thrust" && h.UseThrustTipCollider) &&
                  Near(tb2.Hits[0].KickbackMulti, 0.42) && Near(tb2.Hits[1].KickbackMulti, 0.48) && Near(tb2.Hits[2].KickbackMulti, 1.20),
                "b2-thrust-feel jade_b2 thrust hits + tip collider");
            check(JadeLiveTuning.ResolveB2ThrustAudioEnabled(thrust), "b2-thrust-feel enables B2 thrust audio");
            check(!JadeLiveTuning.ResolveB2ThrustAudioEnabled(baseline), "baseline keeps B2 default audio");
            check(!JadeLiveTuning.ResolveB2ThrustAudioEnabled(thrust with { Enabled = false }), "disabled config disables B2 thrust audio");
            check(JadeLiveTuning.B2ThrustAudioOverride(null) == null &&
                  JadeLiveTuning.B2ThrustAudioOverride(thrust with { Enabled = false }) == null &&
                  JadeLiveTuning.B2ThrustAudioOverride(baseline) == false &&
                  JadeLiveTuning.B2ThrustAudioOverride(thrust) == true,
                  "Unconfigured Studio defaults to thrust while explicit live sweep and thrust selections remain distinct");

            // Verify fast-aggressive exact numbers
            check(Near(fast.GlobalSpeedScale, 1.18) && Near(fast.CharacterSpeedStatWeight, 1.25) && Near(fast.TestSpeedStatBonus, 0.15),
                "fast-aggressive global speed settings");
            check(Near(fast.Actions!["jade_b2"].Hits![0].KickbackMulti, 0.35) &&
                  Near(fast.Actions!["jade_b2"].Hits![1].KickbackMulti, 0.40) &&
                  Near(fast.Actions!["jade_b2"].Hits![2].KickbackMulti, 1.15),
                "fast-aggressive jade_b2 hit kickbacks");
        }

        // 3. JSON round-trip, camelCase contract, clamping & invalid JSON fail-closed
        {
            var preset = JadeLiveTuning.CreateB2ThrustFeelPreset() with { Revision = 7, StudioReloadNonce = 3 };
            const string speedOnly = "{\"format\":\"nrfw.jadestaff.live-tuning/1\",\"enabled\":true,\"actions\":{\"jade_b2\":{\"speedScale\":1.1}}}";
            check(JadeLiveTuning.TryParseConfig(speedOnly, out var speed, out _) && speed != null &&
                JadeLiveTuning.B2ThrustAudioOverride(speed) == null &&
                !JadeLiveTuning.SerializeConfig(speed).Contains("\"thrustAudio\""),
                "A speed-only edit does not silently switch the Studio thrusts to swipes");
            string json = JadeLiveTuning.SerializeConfig(preset);
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                check(root.GetProperty("format").GetString() == "nrfw.jadestaff.live-tuning/1", "camelCase format");
                check(root.GetProperty("revision").GetInt32() == 7, "camelCase revision");
                check(root.GetProperty("studioReloadNonce").GetInt32() == 3, "camelCase studioReloadNonce");
                check(root.GetProperty("globalSpeedScale").GetDouble() == 1.0, "camelCase globalSpeedScale");
                check(root.GetProperty("respectCharacterSpeedStats").GetBoolean(), "camelCase respectCharacterSpeedStats");
                check(root.GetProperty("collider").GetProperty("thrustTipOffsetY").GetDouble() == 0.44, "camelCase collider.thrustTipOffsetY");
                check(root.GetProperty("collider").GetProperty("thrustTipExtentY").GetDouble() == 0.50, "camelCase collider.thrustTipExtentY");
                check(root.GetProperty("collider").GetProperty("defaultOffsetY").GetDouble() == -1.42, "camelCase collider.defaultOffsetY");
                var b2El = root.GetProperty("actions").GetProperty("jade_b2");
                check(b2El.GetProperty("clampBackwardRm").GetBoolean(), "camelCase action.clampBackwardRm");
                check(b2El.GetProperty("movement").GetProperty("useLinearRootMotionStretch").GetBoolean(), "camelCase movement.useLinearRootMotionStretch");
                check(b2El.GetProperty("hits")[0].GetProperty("useThrustTipCollider").GetBoolean(), "camelCase hit.useThrustTipCollider");
            }

            check(JadeLiveTuning.TryParseConfig(json, out var parsed, out var err) && parsed != null && err == null,
                "valid live-tuning JSON round-trips cleanly");
            check(parsed!.Revision == 7 && parsed.StudioReloadNonce == 3 &&
                  parsed.Actions!["jade_b2"].ThrustAudio &&
                  parsed.Actions!["jade_b2"].Hits![0].UseThrustTipCollider,
                "round-tripped values preserved");

            // Out-of-bounds values get clamped cleanly (never throw, never produce NaN)
            string extremeJson = @"{
              ""format"": ""nrfw.jadestaff.live-tuning/1"",
              ""revision"": -5,
              ""studioReloadNonce"": -2,
              ""globalSpeedScale"": 99.0,
              ""characterSpeedStatWeight"": -3.0,
              ""testSpeedStatBonus"": 50.0,
              ""collider"": {
                ""defaultExtentX"": 99.0,
                ""defaultExtentY"": 0.01,
                ""thrustTipExtentY"": 99.0,
                ""thrustTipOffsetY"": -99.0
              },
              ""actions"": {
                ""jade_b2"": {
                  ""speedScale"": 0.01,
                  ""rmForwardScale"": 50.0,
                  ""extraForwardMeters"": -99.0,
                  ""movement"": {
                    ""overrideMovement"": true,
                    ""rootMotionScale"": 99.0,
                    ""optimalDistanceToTarget"": -5.0,
                    ""rotateToTargetAngularVelocity"": 9999.0
                  },
                  ""hits"": [
                    {
                      ""subDamageId"": 0,
                      ""startFrameOffset"": -50,
                      ""endFrameOffset"": 50,
                      ""kickbackMulti"": 99.0,
                      ""basePoiseOffset"": 500.0,
                      ""baseStaggerOffset"": -10.0,
                      ""damageCompoundingMod"": -5.0,
                      ""attackDirection"": ""thrust"",
                      ""visualType"": ""UNKNOWN_VISUAL"",
                      ""useThrustTipCollider"": true
                    }
                  ]
                },
                ""unknown_future_move"": { ""speedScale"": 1.2 }
              }
            }";
            check(JadeLiveTuning.TryParseConfig(extremeJson, out var clamped, out _) && clamped != null,
                "out-of-bounds live-tuning JSON clamps safely");
            check(clamped!.Revision == 0 && clamped.StudioReloadNonce == 0, "negative revision/nonce clamped to 0");
            check(Near(clamped.GlobalSpeedScale, 2.20) && Near(clamped.CharacterSpeedStatWeight, 0.0) &&
                  Near(clamped.TestSpeedStatBonus, 1.50), "global clamps enforced");
            check(Near(clamped.Collider!.DefaultExtentX, 1.0) && Near(clamped.Collider.DefaultExtentY, 0.2) &&
                  Near(clamped.Collider.ThrustTipExtentY, 1.8) && Near(clamped.Collider.ThrustTipOffsetY, -1.5),
                "collider clamps enforced");
            var cb2 = clamped.Actions!["jade_b2"];
            check(!clamped.Actions.ContainsKey("unknown_future_move"), "unknown clipId ignored safely");
            check(Near(cb2.SpeedScale, 0.40) && Near(cb2.RmForwardScale, 3.5) && Near(cb2.ExtraForwardMeters, -1.0),
                "action speed/rm/lunge clamps enforced");
            check(Near(cb2.Movement!.RootMotionScale, 3.5) && Near(cb2.Movement.OptimalDistanceToTarget, 0.0) &&
                  Near(cb2.Movement.RotateToTargetAngularVelocity, 1440.0), "movement clamps enforced");
            var ch0 = cb2.Hits![0];
            check(ch0.StartFrameOffset == -12 && ch0.EndFrameOffset == 12 &&
                  Near(ch0.KickbackMulti, 3.0) && Near(ch0.BasePoiseOffset, 100.0) &&
                  Near(ch0.BaseStaggerOffset, 0.0) && Near(ch0.DamageCompoundingMod, -0.9) &&
                  ch0.AttackDirection == "Thrust" && ch0.VisualType == "CrushLight",
                "hit clamps + case-insensitive enum normalization + fallback enforced");

            // Fail-closed invalid JSON cases
            check(!JadeLiveTuning.TryParseConfig("", out _, out _), "empty JSON rejected");
            check(!JadeLiveTuning.TryParseConfig("{bad json", out _, out _), "malformed JSON rejected");
            check(!JadeLiveTuning.TryParseConfig("[]", out _, out _), "non-object root rejected");
            check(!JadeLiveTuning.TryParseConfig("{\"format\":\"wrong/1\",\"revision\":1}", out _, out _), "wrong format rejected");
            string oversized = "{\"format\":\"nrfw.jadestaff.live-tuning/1\",\"pad\":\"" + new string('a', JadeLiveTuning.MaxConfigBytes + 16) + "\"}";
            check(!JadeLiveTuning.TryParseConfig(oversized, out _, out _), "oversized >128KB config rejected");
        }

        // 4. Status telemetry atomic write & JSON round-trip
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "nrfw-jadestaff-live-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                string statusPath = Path.Combine(tempDir, "live-status.json");
                var report = new JadeLiveStatusReport
                {
                    Format = JadeLiveTuning.FormatLiveStatus,
                    UpdatedUtc = "2026-12-15T00:00:00.0000000Z",
                    PluginVersion = JadeStaffPolicy.Version,
                    WorldReady = true,
                    Studio254fLoaded = true,
                    Studio254fUpdatedUtc = "2026-12-14T23:00:00.0000000Z",
                    AppliedRevision = 4,
                    AppliedStudioNonce = 2,
                    ApplyCount = 5,
                    PendingApply = false,
                    LastApplyUtc = "2026-12-15T00:00:00.0000000Z",
                    LastError = null,
                    Hero = new JadeLiveHeroTelemetry
                    {
                        StatSpeed = 1.15,
                        StatAttackSpeed = 1.10,
                        StatStartupSpeed = 1.0,
                        StatRecoverySpeed = 1.0,
                        StatMovementSpeed = 1.05,
                        EffectiveSpeedScale = 1.24,
                    },
                    LastAction = new JadeLiveLastActionTelemetry
                    {
                        ClipId = "jade_b2",
                        ActionGuidHex = "0xC0004A4144450011",
                        SpeedScalar = 1.32,
                        DurationSec = 0.90,
                        RootDeltaZ = 1.48,
                        HitWindowCount = 3,
                        AppliedAtUtc = "2026-12-15T00:00:00.0000000Z",
                    },
                };

                check(JadeLiveTuning.TryWriteStatusAtomic(statusPath, report, out var wErr) && wErr == null,
                    "atomic status write succeeds");
                check(File.Exists(statusPath), "status file exists after atomic move");
                string raw = File.ReadAllText(statusPath);
                check(JadeLiveTuning.TryParseStatus(raw, out var back, out var pErr) && back != null && pErr == null,
                    "status JSON round-trips cleanly");
                check(back!.AppliedRevision == 4 && back.AppliedStudioNonce == 2 && back.WorldReady &&
                      back.Studio254fLoaded && Near(back.Hero.StatSpeed, 1.15) &&
                      back.LastAction?.ClipId == "jade_b2" && Near(back.LastAction.RootDeltaZ, 1.48),
                    "status telemetry fields preserved");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        // 5. Root motion math: backward-RM clamping, forward scaling & Hermite extra lunge
        {
            // Simulated clip that backpedals -0.25m over f0..f5 then advances +0.85m over f6..f20, flat f21..f30
            var raw = new Vec3[31];
            for (int f = 0; f <= 5; ++f) raw[f] = new Vec3(0f, 0f, -0.05f * f);
            for (int f = 6; f <= 20; ++f) raw[f] = new Vec3(0f, 0f, -0.25f + (f - 5) * (0.85f / 15f));
            for (int f = 21; f <= 30; ++f) raw[f] = raw[20];

            // Identity pass: unchanged when rmForwardScale=1, clamp=false, extra=0
            var ident = JadeLiveTuning.BuildAdjustedRootMotion(raw, 30, 6, 14, 0, 0, 1.0, false, 0.0, out double identDeltaZ);
            check(ident.Length == 31 && Near(ident[5].Z, -0.25, 1e-3) && Near(identDeltaZ, 0.60, 1e-3),
                "RM identity pass preserves exact authored curve");

            // Clamp backward RM: zero negative steps, strictly non-decreasing Z
            var clamped = JadeLiveTuning.BuildAdjustedRootMotion(raw, 30, 6, 14, 0, 0, 1.0, true, 0.0, out double clampedDeltaZ);
            bool monotonic = true;
            for (int f = 1; f < clamped.Length; ++f)
                if (clamped[f].Z < clamped[f - 1].Z - 1e-6f) monotonic = false;
            check(monotonic && Near(clamped[5].Z, 0.0, 1e-4) && Near(clampedDeltaZ, 0.85, 1e-3),
                "clampBackwardRm removes backpedal and keeps Z monotonically non-decreasing");

            // Forward scale + extra Hermite lunge across startup+active (f0..f20), flat through recovery (f20..f30)
            var lunged = JadeLiveTuning.BuildAdjustedRootMotion(raw, 30, 6, 14, 0, 0, 1.5, true, 0.50, out double lungedDeltaZ);
            check(Near(lunged[0].Z, 0.0, 1e-5), "Hermite lunge starts smoothly at 0");
            check(Near(lungedDeltaZ, 0.85 * 1.5 + 0.50, 1e-3), "rmForwardScale + extraForwardMeters sum accurately");
            check(Near(lunged[20].Z, lunged[30].Z, 1e-5), "extraForwardMeters stays flat during recovery");
            check(lunged.All(v => v.IsFinite), "RM output has zero NaN/Infinity");

            // Standstill windup plateau regression (models Studio B2 F0..13 & Spin F0..22 clamped backward RM)
            var stallRaw = new Vec3[109];
            for (int f = 0; f <= 13; ++f) stallRaw[f] = new Vec3(0f, 0f, -0.007f * f);
            for (int f = 14; f <= 54; ++f) stallRaw[f] = new Vec3(0f, 0f, stallRaw[13].Z + (f - 13) * (0.943f / 41f));
            for (int f = 55; f <= 108; ++f) stallRaw[f] = stallRaw[54];

            var stallZero = JadeLiveTuning.BuildAdjustedRootMotion(stallRaw, 108, 16, 38, 0, 0, 1.0, true, 0.0, out _);
            var stallFixed = JadeLiveTuning.BuildAdjustedRootMotion(stallRaw, 108, 16, 38, 0, 0, 1.0, true,
                JadeStaffPolicy.DefaultExtraForwardMeters(JadeStaffPolicy.ActionJadeB2Guid), out double fixedDeltaZ);
            bool strictlyAdvancingWindup = true;
            for (int f = 1; f <= 13; ++f)
                if (stallFixed[f].Z <= stallFixed[f - 1].Z) strictlyAdvancingWindup = false;
            check(Near(stallZero[13].Z, 0.0, 1e-5) && strictlyAdvancingWindup && stallFixed[13].Z > 0.05f &&
                  Near(fixedDeltaZ, 0.943 + 0.40, 1e-3) && Near(stallFixed[54].Z, stallFixed[108].Z, 1e-5),
                "DefaultExtraForwardMeters eliminates B2/Spin clamped-windup standstill plateaus while keeping recovery flat");
        }

        // 6. Hit window offset clamping (Studio inclusive & non-Studio exclusive)
        {
            var (s1, e1) = JadeLiveTuning.ResolveHitWindowFrames(12, 16, -2, 3, 96, isStudioInclusive: false);
            check(s1 == 10 && e1 == 19, "hit window offset shifts start and end accurately");

            var (s2, e2) = JadeLiveTuning.ResolveHitWindowFrames(12, 16, 12, -12, 96, isStudioInclusive: false);
            check(s2 == 24 && e2 == 25, "inverted non-Studio offsets clamp safely with end >= start + 1");

            var (s3, e3) = JadeLiveTuning.ResolveHitWindowFrames(16, 16, 0, 0, 54, isStudioInclusive: true);
            check(s3 == 16 && e3 == 16, "Studio inclusive 1-frame window remains valid");

            var (s4, e4) = JadeLiveTuning.ResolveHitWindowFrames(5, 8, -20, 0, 40, isStudioInclusive: false);
            check(s4 >= 1 && e4 > s4 && e4 < 40, "extreme negative offset stays in valid frame bounds");
        }

        // 7. Character speed stat computation & live TimeScaleRegions safety
        {
            double baseMult = JadeLiveTuning.ComputeCharacterSpeedMultiplier(1.0, 1.0, true, 1.0, 0.0);
            check(Near(baseMult, 1.0), "1.0 speed stats produce 1.0 multiplier");

            // AttackSpeed already includes StatType.Speed in Quantum (DependentTypes=[Speed]); verify no double-counting!
            double boosted = JadeLiveTuning.ComputeCharacterSpeedMultiplier(1.20, 1.25, true, 1.0, 0.15);
            check(Near(boosted, 1.40), "derived AttackSpeed (+0.25) + testBonus (+0.15) yields 1.40 without double-counting Speed");

            double weighted = JadeLiveTuning.ComputeCharacterSpeedMultiplier(1.20, 1.20, true, 0.5, 0.0);
            check(Near(weighted, 1.10), "characterSpeedStatWeight=0.5 halves stat delta cleanly");

            double ignored = JadeLiveTuning.ComputeCharacterSpeedMultiplier(1.50, 1.50, false, 1.0, 0.20);
            check(Near(ignored, 1.20), "respectCharacterSpeedStats=false ignores hero stats but preserves testBonus");

            double clampedHigh = JadeLiveTuning.ComputeCharacterSpeedMultiplier(4.0, 4.0, true, 2.0, 1.50);
            check(Near(clampedHigh, 2.50), "extreme character speed clamps safely at 2.50x");

            double nanSafe = JadeLiveTuning.ComputeCharacterSpeedMultiplier(double.NaN, double.PositiveInfinity, true, double.NaN, double.NaN);
            check(Near(nanSafe, 1.0), "non-finite speed stats fail-safe to 1.0");

            check(JadeStaffPolicy.ThrustTipColliderIdGuid == 623318829370360859L,
                "3rd WeaponColliderID GUID matches verified QDB extendedBlade");

            // A hold has its own deadline. Only release pacing is shared across the two D2 outcomes.
            var hold = JadeStaffPolicy.ChargeHoldSpec;
            var early = JadeStaffPolicy.ChargeEarlySpec;
            var full = JadeStaffPolicy.DefaultChargeD2Spec;
            check(!JadeLiveTuning.TryGetActionKeyForGuid(early.ActionGuid, out _) &&
                  !JadeLiveTuning.TryGetRuntimeActionKey(hold.ActionGuid, out _, out _),
                "early release is no extra editor entry and hold accepts no live override");
            check(JadeLiveTuning.TryGetRuntimeActionKey(early.ActionGuid, out var earlyKey, out var onlySpeed) &&
                  earlyKey == JadeLiveTuning.KeyChargeD2 && onlySpeed,
                "idle reapply routes early release to D2 speed only, never D2 movement, hits or damage");
            check(JadeLiveTuning.TryGetRuntimeActionKey(full.ActionGuid, out var fullKey, out var fullSpeedOnly) &&
                  fullKey == JadeLiveTuning.KeyChargeD2 && !fullSpeedOnly,
                "full D2 retains its own movement and hit settings");
            var fixedHold = JadeLiveTuning.ResolveLiveTimeScaleRegions(hold,
                JadeStaffPolicy.GetMoveFeelSpec(hold.ActionGuid), 1.5, 1.3, 1.10);
            check(fixedHold.Length == 1 && fixedHold[0].StartFrame == 0 && fixedHold[0].EndFrame == hold.TotalFrames &&
                  Near(fixedHold[0].BaseLine, 1), "live speed cannot shorten the charge clock");
            foreach (var (global, action, character) in new[] { (1.0, 1.0, 1.10), (1.3, 0.9, 1.2), (0.8, 0.9, 0.85), (1.0, 1.0, 1.0) })
            {
                JadeTimeScaleRegionSpec[] Reapply(JadeActionTimingSpec move)
                {
                    var feel = JadeStaffPolicy.GetMoveFeelSpec(move.ActionGuid);
                    return JadeLiveTuning.TryGetRuntimeActionKey(move.ActionGuid, out var key, out _)
                        ? JadeLiveTuning.ResolveLiveTimeScaleRegions(move, feel, global,
                            key == JadeLiveTuning.KeyChargeD2 ? action : 1.0, character)
                        : JadeStaffPolicy.ResolveTimeScaleRegions(move, feel);
                }
                var release = Reapply(early);
                check(release.SequenceEqual(Reapply(full)) && release.Length == 3 &&
                      Near(release[0].BaseLine, 1.25 * global * action * character) &&
                      Near(release[1].BaseLine, global * action * character) &&
                      Near(release[2].BaseLine, 1.28 * global * action * character),
                    $"D2 release speed matches in all phases at {global} x {action} x {character}");
            }

            // ChargeHold windup protection on non-Studio B2
            var b2Feel = JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionJadeB2Guid);
            var b2FastRegions = JadeLiveTuning.ResolveLiveTimeScaleRegions(JadeStaffPolicy.DefaultB2Spec, b2Feel, 1.5, 1.3, 1.2);
            check(b2FastRegions[0].EndFrame <= JadeStaffPolicy.ChargeHoldBranchFrame &&
                  b2FastRegions[0].BaseLine <= JadeStaffPolicy.ChargeWindupMaxTimeScale + 1e-6,
                "non-Studio B2 ChargeHold windup remains capped <= 0.85x even at high speed");
            check(b2FastRegions[1].BaseLine > 2.0, "non-Studio B2 active strike scales freely above 1.75x when tuned fast");

            // Parry window locked at 1.00x
            var parryFeel = JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionParryGuid);
            var parryRegions = JadeLiveTuning.ResolveLiveTimeScaleRegions(JadeStaffPolicy.DefaultParrySpec, parryFeel, 1.8, 1.5, 1.3);
            check(Near(parryRegions[1].BaseLine, 1.00), "Parry active window stays locked at 1.00x");

            // RazorRang 1 orbit window locked at 1.00x
            var rr1Feel = JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionRazorRang1Guid);
            var rr1Regions = JadeLiveTuning.ResolveLiveTimeScaleRegions(JadeStaffPolicy.DefaultRazorRang1Spec, rr1Feel, 1.8, 1.5, 1.3);
            check(Near(rr1Regions[1].BaseLine, 1.00), "RazorRang1 orbit window stays locked at 1.00x");

            // Studio B1 caps F0..11 windup <= 1.25x at high speed; chained Studio B2 scales freely without braking
            var studioB1Spec = JadeStaffPolicy.DefaultB1Spec with
            {
                TotalFrames = 104,
                Studio = new JadeStudioTracks(0, Array.Empty<int>(), Array.Empty<JadeSteeringWindowSpec>(),
                    Array.Empty<WeaponPose6DoF>(), Array.Empty<WeaponPose6DoF>()),
            };
            var b1Feel = JadeStaffPolicy.GetMoveFeelSpec(JadeStaffPolicy.ActionJadeB1Guid);
            var studioB1Fast = JadeLiveTuning.ResolveLiveTimeScaleRegions(studioB1Spec, b1Feel, 1.3, 1.2, 1.0);
            check(studioB1Fast.Length == 2 &&
                  studioB1Fast[0].EndFrame == JadeStaffPolicy.ChargeHoldBranchFrame &&
                  studioB1Fast[0].BaseLine <= JadeStaffPolicy.StudioB1WindupMaxTimeScale + 1e-6 &&
                  studioB1Fast[1].BaseLine > 1.5,
                "Studio B1 above 1.25x caps ChargeHold windup <= 1.25x while accelerating strike");

            var studioB2Spec = JadeStaffPolicy.DefaultB2Spec with
            {
                TotalFrames = 54,
                Studio = new JadeStudioTracks(47, Array.Empty<int>(), Array.Empty<JadeSteeringWindowSpec>(),
                    Array.Empty<WeaponPose6DoF>(), Array.Empty<WeaponPose6DoF>()),
            };
            var studioB2At1x = JadeLiveTuning.ResolveLiveTimeScaleRegions(studioB2Spec, b2Feel, 1.0, 1.0, 1.0);
            check(studioB2At1x.Length == 1 && Near(studioB2At1x[0].BaseLine, 1.0),
                "Studio B2 at 1.0x stays single uniform region");
            var studioB2Fast = JadeLiveTuning.ResolveLiveTimeScaleRegions(studioB2Spec, b2Feel, 1.3, 1.2, 1.0);
            check(studioB2Fast.Length == 1 && studioB2Fast[0].BaseLine > 1.5,
                "Studio B2 scales freely with AttackSpeed without <=1.0x windup brake");
        }

        // 8. AttackDirection mapping, live-hit override gating & transient IO error classification
        {
            // Exact Quantum enum values verified against Il2Cppmoon.quantum.forsaken.dll (#10)
            check(JadeLiveTuning.MapAttackDirectionToInt("Thrust") == 1, "Thrust maps to AttackDirection.Thrust (1)");
            check(JadeLiveTuning.MapAttackDirectionToInt("Left") == 2, "Left maps to AttackDirection.Left (2)");
            check(JadeLiveTuning.MapAttackDirectionToInt("Right") == 3, "Right maps to AttackDirection.Right (3)");
            check(JadeLiveTuning.MapAttackDirectionToInt("Overhead") == 4, "Overhead maps to AttackDirection.Overhead (4)");
            check(JadeLiveTuning.MapAttackDirectionToInt("Upwards") == 4, "Upwards maps safely to AttackDirection.Overhead (4)");
            check(JadeLiveTuning.MapAttackDirectionToInt("Right") != JadeLiveTuning.MapAttackDirectionToInt("Thrust"),
                "Right (3) and Thrust (1) are distinct Quantum AttackDirections");

            var baseline = JadeLiveTuning.CreateBaselinePreset();
            var thrust = JadeLiveTuning.CreateB2ThrustFeelPreset();

            // Untouched baseline actions preserve exact built-in ResolveHitImpactTuning & mobility directions
            check(JadeLiveTuning.IsActionUnchangedFromBaseline("jade_b2", baseline.Actions!["jade_b2"]),
                "baseline jade_b2 recognized as unchanged");
            check(!JadeLiveTuning.ShouldApplyLiveHitOverrides("jade_run_shadow_kick", thrust.Actions!["jade_run_shadow_kick"],
                    thrust.Actions["jade_run_shadow_kick"].Hits![0], isStudioInclusive: false),
                "untouched shadow kick preserves built-in Thrust direction under b2-thrust-feel");
            check(!JadeLiveTuning.ShouldApplyLiveHitOverrides("jade_plunge_slam", thrust.Actions!["jade_plunge_slam"],
                    thrust.Actions["jade_plunge_slam"].Hits![0], isStudioInclusive: false),
                "untouched plunge slam preserves built-in Overhead & cascade damage cap");

            // The generic preset serializes Right/26 for D2. The registered strike is Overhead/36.
            const string d2 = JadeLiveTuning.KeyChargeD2;
            var fasterRelease = baseline.Actions![d2] with { SpeedScale = 1.25 };
            var baseReleaseHit = fasterRelease.Hits![0];
            check(!JadeLiveTuning.ShouldApplyLiveHitOverrides(d2, fasterRelease, baseReleaseHit, false),
                "D2 speed alone never overwrites the registered overhead strike with editor defaults");
            var shiftedHit = baseReleaseHit with { StartFrameOffset = 4, EndFrameOffset = 5 };
            var shiftedRelease = fasterRelease with { Hits = new[] { shiftedHit } };
            check(JadeLiveTuning.ShouldApplyLiveHitOverrides(d2, shiftedRelease, shiftedHit, false),
                "D2 window edits are still applied without changing impact balance");
            check(JadeLiveTuning.PreserveChargeStrike(d2, shiftedHit) &&
                  JadeLiveTuning.PreserveChargeStrike(d2, shiftedHit with { UseThrustTipCollider = true }) &&
                  !JadeLiveTuning.PreserveChargeStrike(d2, shiftedHit with { KnockDown = false }) &&
                  !JadeLiveTuning.PreserveChargeStrike(d2, shiftedHit with { AttackDirection = "Thrust" }) &&
                  !JadeLiveTuning.PreserveChargeStrike("jade_b2", shiftedHit),
                "only timing or collider changes preserve the built-in D2 strike, explicit strike edits win");
            var contact = new JadeChargeContact();
            check(!contact.Valid && contact.Cue(6) == 6, "no live contact falls back to authored cues");
            contact.Include(11, 17);
            check(contact.Valid && contact.Start == 11 && contact.End == 17 &&
                  contact.Cue(2) == 2 && contact.Cue(5) == 9 && contact.Cue(6) == 10,
                "delayed contact shifts D2 voice and swipe while completion still marks full charge");
            contact.Include(7, 12);
            contact.Include(4, 3);
            check(contact.Start == 7 && contact.End == 17 && contact.Cue(5) == 5 && contact.Cue(6) == 6,
                "all valid segments contribute to the contact span, excluding inverted ranges");
            bool cueOrder = true;
            for (int firstOffset = -12; firstOffset <= 12; firstOffset++)
            for (int lastOffset = -12; lastOffset <= 12; lastOffset++)
            {
                var (start, end) = JadeLiveTuning.ResolveHitWindowFrames(7, 12, firstOffset, lastOffset, 40, false);
                var c = new JadeChargeContact();
                c.Include(start, end);
                cueOrder &= c.Valid && c.Start == start && c.End == end &&
                    c.Cue(2) >= 0 && c.Cue(2) <= c.Cue(5) && c.Cue(5) <= c.Cue(6) && c.Cue(6) == start - 1;
            }
            check(cueOrder, "D2 cues stay ordered before contact for all 625 live offsets");

            // Modified jade_b2 switching a hit back to "Right" MUST still apply live override -> AttackDirection.Right (3)
            var b2WithRightHit0 = thrust.Actions!["jade_b2"] with
            {
                Hits = new[]
                {
                    thrust.Actions["jade_b2"].Hits![0] with { AttackDirection = "Right" },
                    thrust.Actions["jade_b2"].Hits![1],
                    thrust.Actions["jade_b2"].Hits![2],
                },
            };
            check(JadeLiveTuning.ShouldApplyLiveHitOverrides("jade_b2", b2WithRightHit0, b2WithRightHit0.Hits![0], isStudioInclusive: true),
                "modified jade_b2 hit with AttackDirection='Right' applies live override (reachable Right=3)");

            // Cascade damage cap preserved when only speedScale is modified on plunge/staff slam, but unlocked when user edits damage
            var fastPlunge = baseline.Actions!["jade_plunge_slam"] with { SpeedScale = 1.25 };
            check(JadeLiveTuning.ShouldApplyLiveHitOverrides("jade_plunge_slam", fastPlunge, fastPlunge.Hits![0], isStudioInclusive: false),
                "modified plunge slam applies live hit fields");
            check(JadeLiveTuning.ShouldPreserveCascadeDamageCap("jade_plunge_slam", fastPlunge.Hits![0]),
                "plunge slam preserves cascade cap when damageCompoundingMod untouched");
            var editedPlungeHit = fastPlunge.Hits![0] with { DamageCompoundingMod = 0.10 };
            check(!JadeLiveTuning.ShouldPreserveCascadeDamageCap("jade_plunge_slam", editedPlungeHit),
                "plunge slam honors explicit damageCompoundingMod override");

            // Legacy 5-hit RightFoot entry on jade_b2124 preserves non-Studio 4-hit knockdown finisher
            var legacyRightFootHit3 = new JadeLiveHitConfig
            {
                SubDamageId = 3,
                DamageCompoundingMod = -0.55,
                KnockDown = false,
            };
            check(!JadeLiveTuning.ShouldApplyLiveHitOverrides("jade_b2124", thrust.Actions!["jade_b2124"],
                    legacyRightFootHit3, isStudioInclusive: false),
                "non-Studio 4-hit B2124 preserves finisher when hit 3 is legacy Studio RightFoot");
            check(JadeLiveTuning.ShouldApplyLiveHitOverrides("jade_b2124_kicks",
                    thrust.Actions!["jade_b2124_kicks"] with { SpeedScale = 1.15 },
                    thrust.Actions!["jade_b2124_kicks"].Hits![0], isStudioInclusive: true),
                "Stage 4 Kicks applies live hit overrides when modified");

            // TryLoadConfigFile distinguishes transient sharing lock (isTransientIo=true) from deterministic parse error (false)
            string ioDir = Path.Combine(Path.GetTempPath(), "nrfw-jadestaff-io-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(ioDir);
                string validPath = Path.Combine(ioDir, "live-tuning.json");
                File.WriteAllText(validPath, JadeLiveTuning.SerializeConfig(thrust));

                using (var exclusiveLock = new FileStream(validPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    bool loadedLocked = JadeLiveTuning.TryLoadConfigFile(validPath, out _, out _, out bool transientLock);
                    check(!loadedLocked && transientLock, "exclusively locked live-tuning.json reports isTransientIo=true");
                }

                bool loadedUnlocked = JadeLiveTuning.TryLoadConfigFile(validPath, out var recovered, out _, out bool transientAfter);
                check(loadedUnlocked && !transientAfter && recovered != null && recovered.Actions!["jade_b2"].ThrustAudio,
                    "live-tuning.json recovers immediately once transient lock is released");

                string badPath = Path.Combine(ioDir, "bad-tuning.json");
                File.WriteAllText(badPath, "{invalid json");
                bool loadedBad = JadeLiveTuning.TryLoadConfigFile(badPath, out _, out _, out bool transientBad);
                check(!loadedBad && !transientBad, "malformed JSON reports isTransientIo=false (deterministic)");
            }
            finally
            {
                try { if (Directory.Exists(ioDir)) Directory.Delete(ioDir, recursive: true); } catch { }
            }

            // Fail-closed Studio 254F hot-reload guard when session lacks B1 or B2124_Kicks registration
            static JadeMotionClip MakeStubClip(string clipId) =>
                new()
                {
                    ClipId = clipId,
                    FrameRate = 60f,
                    FrameCount = 11,
                };
            var studioClips = new[]
            {
                MakeStubClip(JadeStaffPolicy.ClipJadeB1),
                MakeStubClip(JadeStaffPolicy.ClipJadeB2),
                MakeStubClip(JadeStaffPolicy.ClipJadeB2124),
                MakeStubClip(JadeStaffPolicy.ClipJadeB2124Kicks),
            };
            var threeStageActions = new HashSet<long>
            {
                JadeStaffPolicy.ActionJadeB1Guid,
                JadeStaffPolicy.ActionJadeB2Guid,
                JadeStaffPolicy.ActionJadeB2124Guid,
            };
            check(!JadeLiveTuning.CanApplyStudioReloadClips(threeStageActions.Contains, studioClips, out string? kicksErr) &&
                  kicksErr != null && kicksErr.Contains(JadeStaffPolicy.ClipJadeB2124Kicks, StringComparison.Ordinal),
                "Studio reload rejects 4-stage hot-reload when Kicks action was not registered at startup");

            var twoStageActions = new HashSet<long>
            {
                JadeStaffPolicy.ActionJadeB2Guid,
                JadeStaffPolicy.ActionJadeB2124Guid,
                JadeStaffPolicy.ActionJadeB2124KicksGuid,
            };
            check(!JadeLiveTuning.CanApplyStudioReloadClips(twoStageActions.Contains, studioClips, out string? b1Err) &&
                  b1Err != null && b1Err.Contains(JadeStaffPolicy.ClipJadeB1, StringComparison.Ordinal),
                "Studio reload rejects 4-stage hot-reload when B1 action was not registered at startup");

            var fourStageActions = new HashSet<long>(threeStageActions) { JadeStaffPolicy.ActionJadeB2124KicksGuid };
            check(JadeLiveTuning.CanApplyStudioReloadClips(fourStageActions.Contains, studioClips, out string? okErr) &&
                  okErr == null,
                "Studio reload allows 4-stage hot-reload when all four normal combo actions are registered");

            // Baseline kicksHits & b2124Hits match ResolveHitImpactTuning keep-in-pocket kickbacks, directions, and stagger
            var b24h = baseline.Actions!["jade_b2124"].Hits!;
            var kh = baseline.Actions!["jade_b2124_kicks"].Hits!;
            check(b24h.Length == 2 && Near(b24h[0].KickbackMulti, 0.38) && Near(b24h[1].KickbackMulti, 0.42) &&
                  b24h[1].VisualType == "CrushLight" &&
                  kh.Length == 3 &&
                  Near(kh[0].KickbackMulti, 0.35) && kh[0].AttackDirection == "Left" && Near(kh[0].BaseStaggerOffset, 12.5) && !kh[0].KnockDown &&
                  Near(kh[1].KickbackMulti, 0.35) && kh[1].AttackDirection == "Thrust" && Near(kh[1].BaseStaggerOffset, 12.5) && !kh[1].KnockDown &&
                  Near(kh[2].KickbackMulti, 1.45) && kh[2].AttackDirection == "Overhead" && Near(kh[2].BaseStaggerOffset, 26.0) && kh[2].KnockDown,
                "baseline jade_b2124 and jade_b2124_kicks match keep-in-pocket ResolveHitImpactTuning");
        }
    }
}
