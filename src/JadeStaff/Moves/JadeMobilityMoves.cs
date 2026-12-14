#nullable enable
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWJadeStaff
{
    // Phase B Module 1: Mobility & Plunge moveset for the Golden Unique Jade Bo Staff (zero new Harmony hooks).
    // - RunCombos:       ActionRunShadowKickGuid   (jade_run_shadow_kick  — MK11 flying Shadow Kick lunge)
    // - RollCombos:      ActionRollTripGuid        (jade_roll_trip        — 2-hit low Bo Staff sweep & knockdown trip)
    // - QuickstepCombos: ActionQuickstepStrikeGuid (jade_quickstep_strike — snappy advancing counter strike w/ early dodge cancel)
    // - PlungeAttacks:   ActionPlungeSlamGuid      (jade_plunge_slam      — high-impact plunge slam reusing jade_staff_slam + wide landing AoE)
    internal static class JadeMobilityMoves
    {
        private const int AttackDirectionOmnidirectional = 0;
        private const int AttackDirectionThrust = 1;
        private const int AttackDirectionLeft = 2;
        private const int AttackDirectionRight = 3;
        private const int AttackDirectionOverhead = 4;

        internal static void RegisterAll(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            if (f == null) throw new ArgumentNullException(nameof(f));
            if (meleeTemplate == null) throw new ArgumentNullException(nameof(meleeTemplate));
            if (publication == null) throw new ArgumentNullException(nameof(publication));

            // 1. Run Attack — MK11 Shadow Kick (flying lunge with dedicated forward leg/torso hitbox).
            RegisterRunShadowKick(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);

            // 2. Roll Attack — Low 2-hit Bo Staff Trip (6DoF staff track + AlignStaffColliderRotation).
            RegisterRollTrip(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);

            // 3. Quickstep Attack — Snappy Counter Strike (high speed + early dodge/combo cancel).
            RegisterQuickstepStrike(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);

            // 4. Plunge Attack — Overhead Staff Slam + wide landing ground shockwave (reuses jade_staff_slam).
            RegisterPlungeSlam(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);
        }

        // ---- 1. RunCombos: Shadow Kick (jade_run_shadow_kick) ---------------------------------

        private static void RegisterRunShadowKick(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipRunShadowKick, out var clip);
            var spec = ResolveSpecWithExplicitCancels(clip, JadeStaffPolicy.DefaultRunShadowKickSpec);

            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);

            // Shadow Kick tucks the staff in hand while striking with Jade's flying leg & torso.
            // Always replace the weapon-track collider with a dedicated forward chest/leg sweep around (+0.0, +0.95, +0.75)
            // so the lunge hits reliably regardless of staff visibility or hand tuck.
            RebuildShadowKickColliders(action, spec);
            AddWindupAndImpactSections(action, spec);
            OverrideSteeringCurve(action, spec, startWeight: 2.0, activeWeight: 1.1, endWeight: 0.2);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionRunShadowKickGuid, spec, globalSpeedMult);
            SetColliderAttackDirections(action, AttackDirectionThrust, secondaryDirection: AttackDirectionThrust);

            outActions[JadeStaffPolicy.ActionRunShadowKickGuid] = action;
            outSpecs[JadeStaffPolicy.ActionRunShadowKickGuid] = spec;

            JadeStaffMod.Write("mobility move registered: run_shadow_kick f" + spec.TotalFrames +
                               " hit=" + FormatHitRanges(spec) + " lungeZ=" + spec.FallbackRootDeltaZ.ToString("F2"));
        }

        private static void RebuildShadowKickColliders(ActionData action, JadeActionTimingSpec spec)
        {
            var td = action.TimelineData;
            var list = td?.WeaponColliders;
            if (td == null || list == null || spec.HitWindows.Length == 0) return;

            list.Clear();

            var hit = spec.HitWindows[0];
            int frames = Math.Max(1, spec.TotalFrames);
            int startF = Math.Clamp(hit.StartFrame, 0, frames - 1);
            int endF = Math.Clamp(hit.EndFrame, startF + 1, frames);
            FP totalDuration = JadeStaffRegistry.FrameFP(frames);

            var primaryPos = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
            var primaryRot = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);
            var lowerPos = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
            var lowerRot = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);

            for (int i = 0; i <= frames; ++i)
            {
                FP t = i == frames ? totalDuration : JadeStaffRegistry.FrameFP(i);
                double u = Math.Clamp((i - startF) / (double)Math.Max(1, endF - startF), 0.0, 1.0);

                // Primary chest/kick-leg forward sweep centered at (+0.0, +0.95, +0.75), extending forward along +Z.
                double py = 0.90 + 0.10 * Math.Sin(u * Math.PI);
                double pz = 0.60 + 0.30 * u;
                double yawPrimaryDeg = (u - 0.5) * 32.0; // -16 deg .. +16 deg forward cone sweep
                var qPrimary = JadeStaffPolicy.AlignStaffColliderRotation(
                    ComposeYawPitchQuat(yawPrimaryDeg, pitchDeg: -6.0));

                primaryPos[i] = MakePosKey(t, 0.0, py, pz);
                primaryRot[i] = MakeRotKey(t, qPrimary);

                // Secondary low-leg sweep (same SubDamageId => single-hit deduplicated by Quantum) so short/crouching foes never slip under the flying kick.
                double ly = 0.58 + 0.06 * Math.Sin(u * Math.PI);
                double lz = 0.72 + 0.22 * u;
                double yawLowerDeg = (0.5 - u) * 36.0; // counter-sweep across the forward corridor
                var qLower = JadeStaffPolicy.AlignStaffColliderRotation(
                    ComposeYawPitchQuat(yawLowerDeg, pitchDeg: 4.0));

                lowerPos[i] = MakePosKey(t, 0.0, ly, lz);
                lowerRot[i] = MakeRotKey(t, qLower);
            }

            var strike = BuildStrikeData(hit, staggerRatio: 0.65, AttackDirectionThrust, forceDestroyDestructible: true);
            FP start = JadeStaffRegistry.FrameFP(startF);
            FP end = JadeStaffRegistry.FrameFP(endF);

            list.Add(MakeWeaponCollider(start, end, hit.SubDamageId, primaryPos, primaryRot, strike));
            list.Add(MakeWeaponCollider(start, end, hit.SubDamageId, lowerPos, lowerRot, strike));
        }

        // ---- 2. RollCombos: Low Bo Staff Trip (jade_roll_trip) --------------------------------

        private static void RegisterRollTrip(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipRollTrip, out var clip);
            var spec = ResolveSpecWithExplicitCancels(clip, JadeStaffPolicy.DefaultRollTripSpec);

            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);

            // Normal path already built 6DoF staff colliders with AlignStaffColliderRotation inside BuildCustomAction.
            // Supply a true low ground-level sweep if external clip is absent, then apply pacing & impact feel.
            if (clip == null || !clip.HasWeaponTrack || clip.FrameCount <= 0)
            {
                RebuildLowSweepFallbackColliders(action, spec);
            }
            AddWindupAndImpactSections(action, spec);
            OverrideSteeringCurve(action, spec, startWeight: 1.8, activeWeight: 1.0, endWeight: 0.25);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionRollTripGuid, spec, globalSpeedMult);
            SetColliderAttackDirections(action, AttackDirectionLeft, secondaryDirection: AttackDirectionRight);

            outActions[JadeStaffPolicy.ActionRollTripGuid] = action;
            outSpecs[JadeStaffPolicy.ActionRollTripGuid] = spec;

            JadeStaffMod.Write("mobility move registered: roll_trip f" + spec.TotalFrames +
                               " hits=" + spec.HitWindows.Length + " range=" + FormatHitRanges(spec));
        }

        private static void RebuildLowSweepFallbackColliders(ActionData action, JadeActionTimingSpec spec)
        {
            var td = action.TimelineData;
            var list = td?.WeaponColliders;
            if (td == null || list == null || spec.HitWindows.Length == 0) return;

            list.Clear();

            int frames = Math.Max(1, spec.TotalFrames);
            FP totalDuration = JadeStaffRegistry.FrameFP(frames);

            for (int h = 0; h < spec.HitWindows.Length; ++h)
            {
                var hit = spec.HitWindows[h];
                int startF = Math.Clamp(hit.StartFrame, 0, frames - 1);
                int endF = Math.Clamp(hit.EndFrame, startF + 1, frames);

                var posKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
                var rotKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);
                double sweepSign = (h % 2 == 0) ? 1.0 : -1.0;

                for (int i = 0; i <= frames; ++i)
                {
                    FP t = i == frames ? totalDuration : JadeStaffRegistry.FrameFP(i);
                    double u = Math.Clamp((i - startF) / (double)Math.Max(1, endF - startF), 0.0, 1.0);
                    double sweepDeg = sweepSign * ((u - 0.5) * 140.0); // wide ground-hugging horizontal sweep
                    double rad = sweepDeg * (Math.PI / 180.0);

                    var q = JadeStaffPolicy.AlignStaffColliderRotation(ComposeYawPitchQuat(sweepDeg, pitchDeg: 0.0));
                    posKeys[i] = MakePosKey(t, Math.Sin(rad) * 0.42, 0.35, 0.95 + 0.30 * Math.Cos(rad));
                    rotKeys[i] = MakeRotKey(t, q);
                }

                int dir = h == 0 ? AttackDirectionLeft : AttackDirectionRight;
                var strike = BuildStrikeData(hit, staggerRatio: hit.KnockDown ? 0.70 : 0.60, dir, forceDestroyDestructible: hit.KnockDown);
                list.Add(MakeWeaponCollider(
                    JadeStaffRegistry.FrameFP(startF),
                    JadeStaffRegistry.FrameFP(endF),
                    hit.SubDamageId,
                    posKeys,
                    rotKeys,
                    strike));
            }
        }

        // ---- 3. QuickstepCombos: Snappy Counter Strike (jade_quickstep_strike) ----------------

        private static void RegisterQuickstepStrike(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipQuickstepStrike, out var clip);
            var resolved = ResolveSpecWithExplicitCancels(clip, JadeStaffPolicy.DefaultQuickstepStrikeSpec);
            var spec = TightenQuickstepCancelWindows(resolved);

            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);

            // Quickstep counter emphasizes fast startup, crisp stagger interrupt, and high-snap target tracking.
            AddWindupAndImpactSections(action, spec);
            OverrideSteeringCurve(action, spec, startWeight: 2.2, activeWeight: 1.2, endWeight: 0.30);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionQuickstepStrikeGuid, spec, globalSpeedMult);
            SetColliderAttackDirections(action, AttackDirectionThrust, secondaryDirection: AttackDirectionThrust);

            outActions[JadeStaffPolicy.ActionQuickstepStrikeGuid] = action;
            outSpecs[JadeStaffPolicy.ActionQuickstepStrikeGuid] = spec;

            JadeStaffMod.Write("mobility move registered: quickstep_strike f" + spec.TotalFrames +
                               " hit=" + FormatHitRanges(spec) +
                               " cancel=" + spec.InterruptActionFrame + "/" + spec.InterruptMoveFrame + "/" + spec.InterruptAllFrame);
        }

        private static JadeActionTimingSpec TightenQuickstepCancelWindows(JadeActionTimingSpec spec)
        {
            int total = Math.Max(12, spec.TotalFrames);
            int hitEnd = spec.HitWindows.Length > 0
                ? spec.HitWindows[spec.HitWindows.Length - 1].EndFrame
                : spec.StartupFrames + spec.ActiveFrames;

            // Open dodge/combo cancel early right after the crisp strike lands for light-armor quickstep counter feel.
            int queue = Math.Clamp(Math.Min(spec.QueueStartFrame, hitEnd), 1, total - 2);
            int nextAtk = Math.Clamp(Math.Min(spec.NextAttackStartFrame, hitEnd + 6), spec.StartupFrames + 2, total - 1);
            int cancelAction = Math.Clamp(Math.Min(spec.InterruptActionFrame, hitEnd + 6), nextAtk, total - 1);
            int cancelMove = Math.Clamp(Math.Min(spec.InterruptMoveFrame, hitEnd + 14), cancelAction, total - 1);
            int cancelAll = Math.Clamp(Math.Min(spec.InterruptAllFrame, hitEnd + 20), cancelMove, total - 1);

            return spec with
            {
                QueueStartFrame = Math.Min(queue, nextAtk),
                NextAttackStartFrame = nextAtk,
                InterruptActionFrame = cancelAction,
                InterruptMoveFrame = cancelMove,
                InterruptAllFrame = cancelAll,
            };
        }

        // ---- 4. PlungeAttacks: Heavy Staff Slam (jade_plunge_slam -> jade_staff_slam) ---------

        private static void RegisterPlungeSlam(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipPlungeSlam, out var clip);
            var spec = ResolveSpecWithExplicitCancels(clip, JadeStaffPolicy.DefaultPlungeSlamSpec);

            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);
            action.Path = "NRFW/JadeStaff/Action_jade_plunge_slam";

            // Pair the descending 6DoF staff slam collider (f15..25) with a wide 360-degree ground landing shockwave
            // triggered at the impact cue (f18) under the SAME SubDamageId so foes take one crushing AoE hit.
            AttachPlungeLandingShockwave(action, spec, clip);
            AddWindupAndImpactSections(action, spec);
            OverrideSteeringCurve(action, spec, startWeight: 1.6, activeWeight: 0.85, endWeight: 0.15);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionPlungeSlamGuid, spec, globalSpeedMult);
            SetColliderAttackDirections(action, AttackDirectionOverhead, secondaryDirection: AttackDirectionOmnidirectional);

            outActions[JadeStaffPolicy.ActionPlungeSlamGuid] = action;
            outSpecs[JadeStaffPolicy.ActionPlungeSlamGuid] = spec;

            JadeStaffMod.Write("mobility move registered: plunge_slam f" + spec.TotalFrames +
                               " hit=" + FormatHitRanges(spec) + " shockwave=true");
        }

        private static void AttachPlungeLandingShockwave(ActionData action, JadeActionTimingSpec spec, JadeMotionClip? clip)
        {
            var td = action.TimelineData;
            var list = td?.WeaponColliders;
            if (td == null || list == null || spec.HitWindows.Length == 0) return;

            var hit = spec.HitWindows[0];

            // Tag the descending 6DoF staff slam collider as Overhead crush with heavy stagger & destructible break.
            for (int i = 0; i < list.Count; ++i)
            {
                var col = list[i];
                if (col == null) continue;
                col.StrikeData = BuildStrikeData(hit, staggerRatio: 0.68, AttackDirectionOverhead, forceDestroyDestructible: true);
            }

            int frames = Math.Max(1, spec.TotalFrames);
            int impactFrame = ResolveShockwaveImpactFrame(clip, hit.StartFrame, frames);
            int shockStart = Math.Clamp(impactFrame, hit.StartFrame, frames - 2);
            int shockEnd = Math.Clamp(Math.Max(hit.EndFrame + 1, shockStart + 7), shockStart + 2, frames - 1);
            FP totalDuration = JadeStaffRegistry.FrameFP(frames);

            var posKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
            var rotKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);

            // Spin the 1.92m OBB horizontally 180 deg in XZ around the landing impact zone (+0.0, +0.55, +1.05),
            // sweeping a ~2.2m diameter omnidirectional ground shockwave upon touchdown.
            for (int i = 0; i <= frames; ++i)
            {
                FP t = i == frames ? totalDuration : JadeStaffRegistry.FrameFP(i);
                double u = Math.Clamp((i - shockStart) / (double)Math.Max(1, shockEnd - shockStart), 0.0, 1.0);
                double sweepDeg = u * 180.0;
                var q = JadeStaffPolicy.AlignStaffColliderRotation(ComposeYawPitchQuat(sweepDeg, pitchDeg: 0.0));

                double y = 0.45 + 0.25 * Math.Sin(u * Math.PI);
                double z = 0.90 + 0.30 * u;
                posKeys[i] = MakePosKey(t, 0.0, y, z);
                rotKeys[i] = MakeRotKey(t, q);
            }

            var shockStrike = BuildStrikeData(hit, staggerRatio: 0.70, AttackDirectionOmnidirectional, forceDestroyDestructible: true);
            list.Add(MakeWeaponCollider(
                JadeStaffRegistry.FrameFP(shockStart),
                JadeStaffRegistry.FrameFP(shockEnd),
                hit.SubDamageId, // Same SubDamageId as descending slam => single heavy hit per target, zero double-hit.
                posKeys,
                rotKeys,
                shockStrike));
        }

        private static int ResolveShockwaveImpactFrame(JadeMotionClip? clip, int hitStartFrame, int totalFrames)
        {
            if (clip?.Events != null)
            {
                for (int i = 0; i < clip.Events.Length; ++i)
                {
                    var ev = clip.Events[i];
                    if (ev != null &&
                        ev.Kind == JadeMotionEventKind.VfxCue &&
                        string.Equals(ev.Tag, "vfx_slam_shockwave", StringComparison.OrdinalIgnoreCase))
                    {
                        return Math.Clamp(ev.Frame, 1, Math.Max(1, totalFrames - 2));
                    }
                }
            }
            return Math.Clamp(hitStartFrame + 3, 1, Math.Max(1, totalFrames - 2));
        }

        // ---- Shared Pure Curve / Collider Helpers ---------------------------------------------

        private static void OverrideSteeringCurve(
            ActionData action,
            JadeActionTimingSpec spec,
            double startWeight,
            double activeWeight,
            double endWeight)
        {
            var curves = action.TimelineData?.Curves;
            if (curves == null) return;

            FP totalDuration = JadeStaffRegistry.FrameFP(spec.TotalFrames);
            curves.Clear();

            var keys = new Il2CppReferenceArray<CurveKeyValuePair<FP>>(3);
            keys[0] = new CurveKeyValuePair<FP> { Time = FP._0, Value = JadeStaffRegistry.MakeFp(startWeight) };
            keys[1] = new CurveKeyValuePair<FP> { Time = JadeStaffRegistry.FrameFP(Math.Max(1, spec.StartupFrames)), Value = JadeStaffRegistry.MakeFp(activeWeight) };
            keys[2] = new CurveKeyValuePair<FP> { Time = totalDuration, Value = JadeStaffRegistry.MakeFp(endWeight) };

            curves.Add(new FPCurveSection
            {
                Id = (QuantumFPCurveId)JadeStaffPolicy.CurveIdRotateToTargetMultiplier,
                Start = FP._0,
                End = totalDuration,
                WindowsStartTime = FP._0,
                WindowEndTime = totalDuration,
                Curve = new FPCurve { Keys = keys },
            });
        }

        private static JadeActionTimingSpec ResolveSpecWithExplicitCancels(
            JadeMotionClip? clip,
            JadeActionTimingSpec fallback)
        {
            var spec = JadeStaffPolicy.ResolveTimingFromClip(clip, fallback);
            if (clip?.Events == null || clip.FrameCount < 10)
                return spec;

            int total = spec.TotalFrames;
            int cancelAction = spec.InterruptActionFrame;
            int cancelMove = spec.InterruptMoveFrame;
            int cancelAll = spec.InterruptAllFrame;
            bool sawMoveTag = false;
            bool sawAllTag = false;

            for (int i = 0; i < clip.Events.Length; ++i)
            {
                var ev = clip.Events[i];
                if (ev == null || ev.Kind != JadeMotionEventKind.CancelWindowStart) continue;
                int frame = Math.Clamp(ev.Frame, spec.StartupFrames + 1, total - 1);
                if (string.Equals(ev.Tag, "cancel_move", StringComparison.OrdinalIgnoreCase))
                {
                    cancelMove = frame;
                    sawMoveTag = true;
                }
                else if (string.Equals(ev.Tag, "cancel_all", StringComparison.OrdinalIgnoreCase))
                {
                    cancelAll = frame;
                    sawAllTag = true;
                }
                else if (string.Equals(ev.Tag, "cancel_action", StringComparison.OrdinalIgnoreCase))
                {
                    cancelAction = frame;
                }
            }

            if (!sawMoveTag && !sawAllTag)
                return spec;

            int nextAtk = Math.Clamp(spec.NextAttackStartFrame, spec.StartupFrames + 1, total - 1);
            cancelAction = Math.Clamp(Math.Max(cancelAction, nextAtk), spec.StartupFrames + 1, total - 1);
            cancelMove = Math.Clamp(Math.Max(cancelMove, cancelAction), spec.StartupFrames + 1, total - 1);
            cancelAll = Math.Clamp(Math.Max(cancelAll, cancelMove), spec.StartupFrames + 1, total - 1);

            return spec with
            {
                NextAttackStartFrame = nextAtk,
                InterruptActionFrame = cancelAction,
                InterruptMoveFrame = cancelMove,
                InterruptAllFrame = cancelAll,
            };
        }

        private static void AddWindupAndImpactSections(ActionData action, JadeActionTimingSpec spec)
        {
            var sections = action.TimelineData?.Sections;
            if (sections == null || spec.HitWindows.Length == 0) return;

            int firstStart = spec.HitWindows[0].StartFrame;
            int lastEnd = spec.HitWindows[spec.HitWindows.Length - 1].EndFrame;
            FP hitStart = JadeStaffRegistry.FrameFP(firstStart);
            FP hitEnd = JadeStaffRegistry.FrameFP(lastEnd);

            sections.Add(JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionWindup, FP._0, hitStart));
            sections.Add(JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionImpact, hitStart, hitEnd));
        }

        private static void SetColliderAttackDirections(ActionData action, int primaryDirection, int secondaryDirection)
        {
            var list = action.TimelineData?.WeaponColliders;
            if (list != null)
            {
                for (int i = 0; i < list.Count; ++i)
                {
                    var col = list[i];
                    if (col == null) continue;
                    var strike = col.StrikeData;
                    strike.AttackDirection = (AttackDirection)(i == 0 ? primaryDirection : secondaryDirection);
                    col.StrikeData = strike;
                }
            }

            var dc = action.DamageConfig;
            if (dc != null)
            {
                var d = dc.Damage;
                d.AttackDirection = (AttackDirection)primaryDirection;
                dc.Damage = d;
            }
        }

        private static DamageBalanceData BuildStrikeData(
            JadeHitWindowSpec hit,
            double staggerRatio,
            int attackDirection,
            bool forceDestroyDestructible)
        {
            return new DamageBalanceData
            {
                BaseDamage = FP._0,
                DamagePercentageModifier = FP._0,
                DamageCompoundingPercentageModifier = JadeStaffRegistry.MakeFp(hit.DamageCompoundingMod),
                FocusGainOnHitPercentageModifier = FP._0,
                BasePoiseOffset = JadeStaffRegistry.MakeFp(hit.BasePoiseOffset),
                PoisePercentageModifier = FP._0,
                BaseStaggerOffset = JadeStaffRegistry.MakeFp(hit.BasePoiseOffset * staggerRatio),
                KickbackMulti = JadeStaffRegistry.MakeFp(hit.KickbackMulti),
                DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical,
                Parryable = (ParryableMode)JadeStaffPolicy.ParryableModeForceParryable,
                KnockDown = hit.KnockDown,
                DestroyDestructible = forceDestroyDestructible || hit.KnockDown,
                VisualType = (DamageVisualType)hit.DamageVisualType,
                AttackDirection = (AttackDirection)attackDirection,
            };
        }

        private static QuantumWeaponCollider MakeWeaponCollider(
            FP start,
            FP end,
            int subDamageId,
            Il2CppReferenceArray<CurveKeyValuePair<FPVector3>> posKeys,
            Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>> rotKeys,
            DamageBalanceData strike)
        {
            return new QuantumWeaponCollider
            {
                BoneId = (CharacterBoneId)JadeStaffPolicy.CharacterBoneRightHandWeaponSocket,
                ColliderIdRef = new AssetRefWeaponColliderID
                {
                    Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.RightBladeColliderIdGuid),
                },
                StartTime = start,
                EndTime = end,
                WindowsStartTime = start,
                WindowEndTime = end,
                SubDamageId = subDamageId,
                UseAlternateStrikeData = true,
                IsProjectile = false,
                IsOptional = false,
                PositionCurve = new FPVector3Curve { Keys = posKeys },
                RotationCurve = new FPQuaternionCurve { Keys = rotKeys },
                DirectionCurve = new FPVector3Curve(),
                StrikeData = strike,
            };
        }

        private static CurveKeyValuePair<FPVector3> MakePosKey(FP time, double x, double y, double z) => new()
        {
            Time = time,
            Value = new FPVector3
            {
                X = JadeStaffRegistry.MakeFp(x),
                Y = JadeStaffRegistry.MakeFp(y),
                Z = JadeStaffRegistry.MakeFp(z),
            },
        };

        private static CurveKeyValuePair<FPQuaternion> MakeRotKey(FP time, Quat q) => new()
        {
            Time = time,
            Value = new FPQuaternion
            {
                X = JadeStaffRegistry.MakeFp(q.X),
                Y = JadeStaffRegistry.MakeFp(q.Y),
                Z = JadeStaffRegistry.MakeFp(q.Z),
                W = JadeStaffRegistry.MakeFp(q.W),
            },
        };

        // Builds Ry(yawDeg) * Rx(pitchDeg) in Unity LH space (0 deg points local +Z straight forward).
        // Pass the result to JadeStaffPolicy.AlignStaffColliderRotation to map OBB local +Y onto that +Z axis.
        private static Quat ComposeYawPitchQuat(double yawDeg, double pitchDeg)
        {
            double hy = yawDeg * (Math.PI / 360.0);
            double hp = pitchDeg * (Math.PI / 360.0);
            float sy = (float)Math.Sin(hy);
            float cy = (float)Math.Cos(hy);
            float sx = (float)Math.Sin(hp);
            float cx = (float)Math.Cos(hp);
            return new Quat(cy * sx, sy * cx, -sy * sx, cy * cx).Normalized();
        }

        private static string FormatHitRanges(JadeActionTimingSpec spec)
        {
            if (spec.HitWindows.Length == 0) return "none";
            string s = "";
            for (int i = 0; i < spec.HitWindows.Length; ++i)
            {
                if (i > 0) s += ",";
                s += "f" + spec.HitWindows[i].StartFrame + "-" + spec.HitWindows[i].EndFrame;
            }
            return s;
        }
    }
}
