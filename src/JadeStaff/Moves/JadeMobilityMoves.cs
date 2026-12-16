#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWJadeStaff
{
    // Mobility & Plunge moveset for the Golden Unique Jade Bo Staff (zero new Harmony hooks).
    // Aligned with the Moon Studios upgrade blueprint (#117/#118):
    // - RunCombos:       ActionRunShadowKickGuid (Studio tap 59F or a new press at the stop -> F33..187, legacy fallback 74F)
    // - RollCombos:      ActionRollTripGuid        (jade_roll_trip,        68f — 2-hit low Bo Staff sweep & trip, -0.35/-0.05, Poise 16/26)
    // - QuickstepCombos: ActionQuickstepStrikeGuid (jade_quickstep_strike, 60f — snappy advancing counter strike, -0.05, Poise 20)
    // - PlungeAttacks:   ActionPlungeSlamGuid      (jade_plunge_slam,      76f — plunge slam + SeismicCrushCascade capped <= 1.50x, Poise 42, Sturdy f13-22 PA=25)
    internal static class JadeMobilityMoves
    {
        private const int AttackDirectionOmnidirectional = 0;
        private const int AttackDirectionThrust = 1;
        private const int AttackDirectionLeft = 2;
        private const int AttackDirectionRight = 3;
        private const int AttackDirectionOverhead = 4;

        // When SeismicCrushCascade (1.00x built-in DamageArea with UniqueDamageId=true) is attached on PlungeSlam,
        // cap the descending staff collider to 0.50x (-0.50 compounding) so staff (0.50x) + cascade (1.00x) <= 1.50x.
        private const double PlungeStaffModWithDamagingCascade = -0.50;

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

            // 1. Run Attack — MK11 Shadow Kick (74f flying lunge with dedicated forward leg/torso hitbox + Sturdy f10-18).
            RegisterRunShadowKick(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);

            // 2. Roll Attack — Low 2-hit Bo Staff Trip (68f, 6DoF 2.55m staff track + AlignStaffColliderRotation).
            RegisterRollTrip(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);

            // 3. Quickstep Attack — Snappy Counter Strike (60f, high burst speed + early dodge/combo cancel).
            RegisterQuickstepStrike(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);

            // 4. Plunge Attack — Overhead Staff Slam (76f, reuses jade_staff_slam + SeismicCrushCascade + Sturdy f13-22).
            RegisterPlungeSlam(f, meleeTemplate, publication, globalSpeedMult, outActions, outSpecs);
        }

        // ---- 1. RunCombos: Shadow Kick (jade_run_shadow_kick, 74f) ----------------------------

        private static void RegisterRunShadowKick(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipRunShadowKick, out var clip);
            if (clip?.StudioTiming is { Studio: not null } tap &&
                JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipRunFlower, out var flowerClip) &&
                flowerClip?.StudioTiming is { Studio: not null } flower)
            {
                // Only the opener is selected by RunCombos. Never put the branch
                // into a native hold/queue slot or the special/rune list.
                void Register(JadeMotionClip motion, JadeActionTimingSpec timing)
                {
                    var move = JadeStaffRegistry.BuildCustomAction(f, meleeTemplate, timing, motion,
                        isSpecial: false, attachProjectile: false, publication);
                    var movement = move.TryCast<MeleeAttackDataBase>()?.Movement;
                    if (movement != null)
                    {
                        movement.RootMotionScale = FP._1;
                        movement.DisableOptimalDistance = true;
                        movement.UseLinearRootMotionStretch = false;
                        movement.ApplyRootMotionFadeIn = false;
                        movement.RootMotionCrossfadeDuration = FP._0;
                    }
                    AddWindupAndImpactSections(move, timing);
                    JadeHeavyAndParryMoves.ApplyPacingAndFeel(move, timing.ActionGuid, timing, globalSpeedMult);
                    if (timing.ActionGuid == JadeStaffPolicy.ActionRunShadowKickGuid)
                        SetColliderAttackDirections(move, AttackDirectionThrust, secondaryDirection: AttackDirectionThrust);
                    outActions[timing.ActionGuid] = move;
                    outSpecs[timing.ActionGuid] = timing;
                }
                Register(clip, tap);
                Register(flowerClip, flower);
                JadeStaffMod.Write("run 187F registered: kick=" + FormatHitRanges(tap) + " follow=" + FormatHitRanges(flower));
                return;
            }
            var resolved = JadeStaffPolicy.ResolveTimingFromClip(clip, JadeStaffPolicy.DefaultRunShadowKickSpec);
            var spec = ApplyBlueprintCancelWindows(resolved, JadeStaffPolicy.DefaultRunShadowKickSpec);

            // BuildCustomAction automatically builds multi-peak SteeringWindows (0-7:1.05; 8-12:0.35; f13+ locked)
            // from JadeStaffPolicy.GetMoveFeelSpec(ActionRunShadowKickGuid).
            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);

            // Shadow Kick tucks the staff in hand while striking with Jade's flying leg & torso.
            // Always replace the weapon-track collider with a dedicated forward chest/leg sweep calibrated
            // for the 2.55m staff collider extents (0.18 x 1.26 x 0.18) so the lunge hits reliably without rear hits.
            RebuildShadowKickColliders(action, spec);
            AddWindupAndImpactSections(action, spec);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionRunShadowKickGuid, spec, globalSpeedMult);
            EnsureSturdyWindow(action, JadeStaffPolicy.ActionRunShadowKickGuid, spec);
            SetColliderAttackDirections(action, AttackDirectionThrust, secondaryDirection: AttackDirectionThrust);

            outActions[JadeStaffPolicy.ActionRunShadowKickGuid] = action;
            outSpecs[JadeStaffPolicy.ActionRunShadowKickGuid] = spec;

            JadeStaffMod.Write("mobility move registered: run_shadow_kick f" + spec.TotalFrames +
                               " hit=" + FormatHitRanges(spec) +
                               " cancel=" + FormatCancels(spec) +
                               " sturdy=f10-18(PA10)");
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

                // Primary chest/kick-leg forward sweep with 1.26m half-length shifted forward (Z=0.80..1.05m, Y=0.90..1.00m)
                // so the front reaches +2.06..+2.31m ahead while keeping rear edge tight at her torso.
                double py = 0.90 + 0.10 * Math.Sin(u * Math.PI);
                double pz = 0.80 + 0.25 * u;
                double yawPrimaryDeg = (u - 0.5) * 28.0; // -14 deg .. +14 deg forward cone sweep
                var qPrimary = JadeStaffPolicy.AlignStaffColliderRotation(
                    ComposeYawPitchQuat(yawPrimaryDeg, pitchDeg: -6.0));

                primaryPos[i] = MakePosKey(t, 0.0, py, pz);
                primaryRot[i] = MakeRotKey(t, qPrimary);

                // Secondary low-leg sweep (same SubDamageId => single-hit deduplicated by Quantum) so short/crouching foes never slip under the flying kick.
                double ly = 0.58 + 0.06 * Math.Sin(u * Math.PI);
                double lz = 0.85 + 0.23 * u;
                double yawLowerDeg = (0.5 - u) * 32.0;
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

        // ---- 2. RollCombos: Low Bo Staff Trip (jade_roll_trip, 68f) ---------------------------

        private static void RegisterRollTrip(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipRollTrip, out var clip);
            var resolved = JadeStaffPolicy.ResolveTimingFromClip(clip, JadeStaffPolicy.DefaultRollTripSpec);
            var spec = ApplyBlueprintCancelWindows(resolved, JadeStaffPolicy.DefaultRollTripSpec);

            // Multi-peak SteeringWindows (0-9:1.15; 18-21:0.80) built automatically by BuildCustomAction.
            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);

            // Normal path already built 6DoF 2.55m staff colliders with AlignStaffColliderRotation inside BuildCustomAction.
            // Supply a true low ground-level sweep if external clip is absent, then apply pacing & impact feel.
            if (clip == null || !clip.HasWeaponTrack || clip.FrameCount <= 0)
            {
                RebuildLowSweepFallbackColliders(action, spec);
            }
            AddWindupAndImpactSections(action, spec);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionRollTripGuid, spec, globalSpeedMult);
            SetColliderAttackDirections(action, AttackDirectionLeft, secondaryDirection: AttackDirectionRight);

            outActions[JadeStaffPolicy.ActionRollTripGuid] = action;
            outSpecs[JadeStaffPolicy.ActionRollTripGuid] = spec;

            JadeStaffMod.Write("mobility move registered: roll_trip f" + spec.TotalFrames +
                               " hits=" + spec.HitWindows.Length +
                               " range=" + FormatHitRanges(spec) +
                               " cancel=" + FormatCancels(spec));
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
                    double sweepDeg = sweepSign * ((u - 0.5) * 140.0);
                    double rad = sweepDeg * (Math.PI / 180.0);

                    var q = JadeStaffPolicy.AlignStaffColliderRotation(ComposeYawPitchQuat(sweepDeg, pitchDeg: 0.0));
                    posKeys[i] = MakePosKey(t, Math.Sin(rad) * 0.45, 0.35, 1.05 + 0.32 * Math.Cos(rad));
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

        // ---- 3. QuickstepCombos: Snappy Counter Strike (jade_quickstep_strike, 60f) -----------

        private static void RegisterQuickstepStrike(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipQuickstepStrike, out var clip);
            var resolved = JadeStaffPolicy.ResolveTimingFromClip(clip, JadeStaffPolicy.DefaultQuickstepStrikeSpec);
            var spec = ApplyBlueprintCancelWindows(resolved, JadeStaffPolicy.DefaultQuickstepStrikeSpec);

            // Multi-peak SteeringWindows (0-8:1.35; 9-12:0.40) built automatically by BuildCustomAction.
            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);

            AddWindupAndImpactSections(action, spec);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionQuickstepStrikeGuid, spec, globalSpeedMult);
            SetColliderAttackDirections(action, AttackDirectionThrust, secondaryDirection: AttackDirectionThrust);

            outActions[JadeStaffPolicy.ActionQuickstepStrikeGuid] = action;
            outSpecs[JadeStaffPolicy.ActionQuickstepStrikeGuid] = spec;

            JadeStaffMod.Write("mobility move registered: quickstep_strike f" + spec.TotalFrames +
                               " hit=" + FormatHitRanges(spec) +
                               " cancel=" + FormatCancels(spec));
        }

        // ---- 4. PlungeAttacks: Heavy Staff Slam (jade_plunge_slam -> jade_staff_slam, 76f) ----

        private static void RegisterPlungeSlam(
            Frame f,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipPlungeSlam, out var clip);
            var resolved = JadeStaffPolicy.ResolveTimingFromClip(clip, JadeStaffPolicy.DefaultPlungeSlamSpec);
            var spec = ApplyBlueprintCancelWindows(resolved, JadeStaffPolicy.DefaultPlungeSlamSpec);

            // Multi-peak SteeringWindows (0-8:0.45; 9-12:0.20) built automatically by BuildCustomAction.
            var action = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spec, clip,
                isSpecial: false, attachProjectile: false, publication);
            action.Path = JadeStaffPolicy.GetUniqueActionAssetPath(
                JadeStaffPolicy.ActionPlungeSlamGuid, JadeStaffPolicy.ClipPlungeSlam);

            // Anti-double-damage redline (#118 / #122 / QDB verified):
            // Shipped seismicCrushCascadeData (4114976018804110809) has Reaction=DamageArea(1), Radius=5.0m,
            // DamageCompounding=0.0 (1.00x full weapon damage), UniqueDamageId=true (independent of WeaponCollider).
            // - When Cascade resolves with built-in damage: attach SeismicCrushCascade at f18 (+1.15m), omit the
            //   synthetic horizontal sweep OBB, and cap descending staff hit (SubDamageId=0) to -0.50 (0.50x)
            //   so total plunge damage strictly obeys 0.50x + 1.00x = 1.50x (never stacks to 2.50x!).
            // - When Cascade is pure VFX or missing: attach the single-SubDamageId horizontal shockwave sweep OBB
            //   so single-hit deduplication delivers strictly 1.50x (+0.50).
            bool cascadeAttached = TryAttachSeismicCrushCascade(f, action, spec, clip, out bool cascadeDealsDamage);
            bool usedSyntheticSweep = !cascadeAttached || !cascadeDealsDamage;
            if (usedSyntheticSweep)
            {
                AttachPlungeLandingShockwaveFallback(action, spec, clip);
            }

            AddWindupAndImpactSections(action, spec);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(
                action, JadeStaffPolicy.ActionPlungeSlamGuid, spec, globalSpeedMult);
            EnsureSturdyWindow(action, JadeStaffPolicy.ActionPlungeSlamGuid, spec);

            if (cascadeAttached && cascadeDealsDamage)
            {
                CapPlungeStaffDamageForCascade(action, PlungeStaffModWithDamagingCascade);
                SetColliderAttackDirections(action, AttackDirectionOverhead, secondaryDirection: AttackDirectionOverhead);
            }
            else
            {
                SetColliderAttackDirections(action, AttackDirectionOverhead, secondaryDirection: AttackDirectionOmnidirectional);
            }

            outActions[JadeStaffPolicy.ActionPlungeSlamGuid] = action;
            outSpecs[JadeStaffPolicy.ActionPlungeSlamGuid] = spec;

            JadeStaffMod.Write("mobility move registered: plunge_slam f" + spec.TotalFrames +
                               " hit=" + FormatHitRanges(spec) +
                               " cancel=" + FormatCancels(spec) +
                               " cascade=" + cascadeAttached +
                               " cascadeDmg=" + cascadeDealsDamage +
                               " sturdy=f13-22(PA25)");
        }

        private static bool TryAttachSeismicCrushCascade(
            Frame f,
            ActionData action,
            JadeActionTimingSpec spec,
            JadeMotionClip? clip,
            out bool cascadeDealsDamage)
        {
            cascadeDealsDamage = true;
            var td = action.TimelineData;
            var spawns = td?.SpawnEntityEvents;
            if (td == null || spawns == null)
                return false;

            var cascade = JadeStaffMod.ResolveAsset<CascadeStaticData>(f, JadeStaffPolicy.SeismicCrushCascadeGuid);
            if (cascade == null)
            {
                JadeStaffMod.Write("WARN plunge_slam seismicCrushCascadeData unresolved; falling back to single-source shockwave OBB");
                return false;
            }

            cascadeDealsDamage = InspectCascadeDealsDamage(cascade);

            int frames = Math.Max(1, spec.TotalFrames);
            int spawnFrame = ResolveShockwaveImpactFrame(clip, spec.StartupFrames, frames);
            int unspawnFrame = Math.Clamp(
                Math.Max(JadeStaffPolicy.SeismicCrushUnspawnFrame, spawnFrame + 12),
                spawnFrame + 2,
                Math.Max(spawnFrame + 2, frames - 1));

            FP spawnTime = JadeStaffRegistry.FrameFP(spawnFrame);
            FP unspawnTime = JadeStaffRegistry.FrameFP(unspawnFrame);

            spawns.Clear();
            spawns.Add(new ActionSpawnEntityEvent
            {
                WindowsStartTime = spawnTime,
                WindowEndTime = unspawnTime,
                spawnTime = spawnTime,
                unspawnTime = unspawnTime,
                fireAndForget = true,
                TerrainCheckHeight = new FPVector2 { X = FP.FromRaw(-65536L), Y = FP.FromRaw(65536L) },
                SpawnInSafePosition = false,
                IgnoreTriggersForSafePosition = true,
                entityToSpawn = new AssetRefEntityData
                {
                    Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.SeismicCrushCascadeGuid),
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = (CharacterBoneId)0,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3
                    {
                        X = FP._0,
                        Y = FP._0,
                        Z = JadeStaffRegistry.MakeFp(JadeStaffPolicy.SeismicCrushForwardOffsetMeters),
                    },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = false,
                    UseSpawnDirectionAsFallback = false,
                    SpawnDirection = default,
                },
            });
            return true;
        }

        private static bool InspectCascadeDealsDamage(CascadeStaticData cascade)
        {
            var events = cascade.Events;
            if (events == null || events.Count == 0)
                return false;

            for (int i = 0; i < events.Count; ++i)
            {
                var ev = events[i];
                if (ev == null) continue;
                var reaction = ev.Settings.Reaction;
                if (reaction == CascadeReactionType.DamageArea || reaction == CascadeReactionType.DirectDamage)
                    return true;
            }
            return false;
        }

        private static void CapPlungeStaffDamageForCascade(ActionData action, double maxCompoundingMod)
        {
            FP cappedFp = JadeStaffRegistry.MakeFp(maxCompoundingMod);
            var list = action.TimelineData?.WeaponColliders;
            if (list != null)
            {
                for (int i = 0; i < list.Count; ++i)
                {
                    var col = list[i];
                    if (col == null) continue;
                    var strike = col.StrikeData;
                    if (strike.DamageCompoundingPercentageModifier.RawValue > cappedFp.RawValue)
                    {
                        strike.DamageCompoundingPercentageModifier = cappedFp;
                        col.StrikeData = strike;
                    }
                }
            }

            var dc = action.DamageConfig;
            if (dc != null)
            {
                var d = dc.Damage;
                if (d.DamageCompoundingPercentageModifier.RawValue > cappedFp.RawValue)
                {
                    d.DamageCompoundingPercentageModifier = cappedFp;
                    dc.Damage = d;
                }
            }
        }

        private static void AttachPlungeLandingShockwaveFallback(ActionData action, JadeActionTimingSpec spec, JadeMotionClip? clip)
        {
            var td = action.TimelineData;
            var list = td?.WeaponColliders;
            if (td == null || list == null || spec.HitWindows.Length == 0) return;

            var hit = spec.HitWindows[0];
            int frames = Math.Max(1, spec.TotalFrames);
            int impactFrame = ResolveShockwaveImpactFrame(clip, hit.StartFrame, frames);
            int shockStart = Math.Clamp(impactFrame, hit.StartFrame, frames - 2);
            int shockEnd = Math.Clamp(Math.Max(hit.EndFrame + 1, shockStart + 7), shockStart + 2, frames - 1);
            FP totalDuration = JadeStaffRegistry.FrameFP(frames);

            var posKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
            var rotKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);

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
            int fallback = JadeStaffPolicy.SeismicCrushSpawnFrame > 0
                ? JadeStaffPolicy.SeismicCrushSpawnFrame
                : hitStartFrame + 3;
            return Math.Clamp(fallback, 1, Math.Max(1, totalFrames - 2));
        }

        // ---- Shared Pure Timing / Section / Collider Helpers ----------------------------------

        // Applies the calibrated blueprint cancel windows (#118) clamped safely to the resolved clip frame count,
        // ensuring shared clips (PlungeSlam / StaffSlam) and trimmed animations never inherit stale late cancels.
        private static JadeActionTimingSpec ApplyBlueprintCancelWindows(
            JadeActionTimingSpec resolved,
            JadeActionTimingSpec blueprint)
        {
            int total = Math.Max(12, resolved.TotalFrames);
            int minCancel = Math.Clamp(resolved.StartupFrames + 2, 1, total - 1);
            int nextAtk = Math.Clamp(blueprint.NextAttackStartFrame, minCancel, total - 1);
            int cancelAction = Math.Clamp(blueprint.InterruptActionFrame, nextAtk, total - 1);
            int cancelMove = Math.Clamp(blueprint.InterruptMoveFrame, cancelAction, total - 1);
            int cancelAll = Math.Clamp(blueprint.InterruptAllFrame, cancelMove, total - 1);
            int queue = Math.Clamp(blueprint.QueueStartFrame, 1, nextAtk);

            return resolved with
            {
                QueueStartFrame = queue,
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

            UpsertSection(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionWindup, FP._0, hitStart);
            UpsertSection(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionImpact, hitStart, hitEnd);
        }

        // Idempotently applies SectionImmunitySturdy(45) + PowerArmour from JadeStaffPolicy.GetMoveFeelSpec(actionGuid)
        // for the active burst window only (never covers recovery frames).
        private static void EnsureSturdyWindow(ActionData action, long actionGuid, JadeActionTimingSpec spec)
        {
            var sturdy = JadeStaffPolicy.GetMoveFeelSpec(actionGuid).SturdyWindow;
            if (sturdy == null) return;

            action.PowerArmour = JadeStaffRegistry.MakeFp(sturdy.PowerArmour);

            var sections = action.TimelineData?.Sections;
            if (sections == null) return;

            int total = Math.Max(2, spec.TotalFrames);
            int startF = Math.Clamp(sturdy.StartFrame, 0, total - 2);
            int endF = Math.Clamp(sturdy.EndFrame, startF + 1, total - 1);
            UpsertSection(
                sections,
                (QuantumActionSectionId)JadeStaffPolicy.SectionImmunitySturdy,
                JadeStaffRegistry.FrameFP(startF),
                JadeStaffRegistry.FrameFP(endF));
        }

        private static void UpsertSection(
            Il2CppSystem.Collections.Generic.List<ActionSection2> sections,
            QuantumActionSectionId id,
            FP start,
            FP end)
        {
            for (int i = 0; i < sections.Count; ++i)
            {
                var sec = sections[i];
                if (sec == null || sec.Id != id) continue;
                sec.Start = start;
                sec.WindowsStartTime = start;
                sec.End = end;
                sec.WindowEndTime = end;
                return;
            }
            sections.Add(JadeStaffRegistry.MakeSection(id, start, end));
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

        private static string FormatCancels(JadeActionTimingSpec spec) =>
            spec.QueueStartFrame + "/" + spec.NextAttackStartFrame + "/" +
            spec.InterruptActionFrame + "/" + spec.InterruptMoveFrame + "/" + spec.InterruptAllFrame;
    }
}
