#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWJadeStaff
{
    // All branches run in the existing verified, offline end-of-frame pass.
    internal static class JadeHeavyAndParryMoves
    {
        private static readonly Dictionary<ulong, JadeChargeHoldState> ChargeStatesByHero = new();
        private static readonly Dictionary<ulong, JadeFollowUp> FollowUps = new();
        private static int _pawnIdx = -1;
        private static int _playerCtrlIdx = -1;
        private static int _staminaIdx = -1;
        private static int _staminaAmountOffset = -1;
        private static bool _timeScaleDiagLogged;
        private static bool _indicesResolved;

        // Per-hit impact feel overrides for light pressure vs heavy finishers.
        private readonly record struct HitImpactTuning(
            double DefaultDamageCompoundingMod,
            double BasePoiseOffset,
            double BaseStaggerOffset,
            double KickbackMulti,
            bool KnockDown,
            bool DestroyDestructible,
            int DamageVisualType,
            AttackDirection AttackDirection);

        internal static void ResetChargeState()
        {
            ChargeStatesByHero.Clear();
            FollowUps.Clear();
            JadeChargeSetup.Reset();
            _pawnIdx = -1;
            _playerCtrlIdx = -1;
            _staminaIdx = -1;
            _staminaAmountOffset = -1;
            _timeScaleDiagLogged = false;
            _indicesResolved = false;
        }

        internal static void RegisterAll(
            Frame f,
            ActionData meleeTemplate,
            ParryActionData? parryTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs)
        {
            if (f == null) throw new ArgumentNullException(nameof(f));
            if (meleeTemplate == null) throw new ArgumentNullException(nameof(meleeTemplate));
            if (publication == null) throw new ArgumentNullException(nameof(publication));
            if (outActions == null) throw new ArgumentNullException(nameof(outActions));
            if (outSpecs == null) throw new ArgumentNullException(nameof(outSpecs));

            RegisterMelee(JadeStaffPolicy.ChargeHoldSpec);
            RegisterMelee(JadeStaffPolicy.ChargeEarlySpec);
            RegisterMelee(JadeStaffPolicy.DefaultChargeD2Spec);

            void RegisterMelee(JadeActionTimingSpec spec)
            {
                JadeStaffAssets.TryGetMotionClip(spec.ClipId, out var clip);
                var action = JadeStaffRegistry.BuildCustomAction(
                    f, meleeTemplate, spec, clip, isSpecial: false, attachProjectile: false, publication);
                if (spec.ActionGuid is JadeStaffPolicy.ActionChargeD2Guid or JadeStaffPolicy.ActionChargeEarlyGuid)
                    AddReleaseSections(action, spec, clip);
                ApplyPacingAndFeel(action, spec.ActionGuid, spec, globalSpeedMult);
                outActions[spec.ActionGuid] = action;
                outSpecs[spec.ActionGuid] = spec;
            }

            var parryAction = TryRegisterParryAction(f, parryTemplate, publication, globalSpeedMult, out var parrySpec);
            if (parryAction != null)
            {
                RegisterMelee(JadeStaffPolicy.RiposteSpec);
                outActions[JadeStaffPolicy.ActionParryGuid] = parryAction;
                outSpecs[JadeStaffPolicy.ActionParryGuid] = parrySpec;
            }
        }

        // ---- 1. Universal Pacing & Combat Impact Feel Engine ----------------------------------

        internal static void ApplyPacingAndFeel(
            ActionData action,
            long actionGuid,
            JadeActionTimingSpec spec,
            float globalSpeedMult)
        {
            if (action == null || spec == null) return;

            var feel = JadeStaffPolicy.GetMoveFeelSpec(actionGuid);
            double mult = float.IsFinite(globalSpeedMult) && globalSpeedMult > 0f ? globalSpeedMult : 1.0;

            // Keep B2 (~1.28x) and B2124 (~1.30x) crisp to match NRFW combat rhythm without distorting frame sync.
            JadeMoveFeelSpec effectiveFeel = feel;
            if (actionGuid == JadeStaffPolicy.ActionJadeB2124Guid &&
                effectiveFeel.TimeScaleRegions == null &&
                effectiveFeel.CombatSpeedScale < 1.30)
            {
                effectiveFeel = effectiveFeel with { CombatSpeedScale = 1.30 };
            }

            action.ActionArchetype = (ActionArchetype)effectiveFeel.ActionArchetype;

            var td = action.TimelineData;
            if (td != null)
            {
                ApplyTimeScaleRegions(action, td, spec, effectiveFeel, mult);

                if (spec.Studio == null && (actionGuid == JadeStaffPolicy.ActionJadeB2Guid ||
                    actionGuid == JadeStaffPolicy.ActionJadeB2124Guid))
                {
                    TightenNormalComboCancelWindows(td, actionGuid, spec);
                }

                if (effectiveFeel.SturdyWindow != null)
                    ApplySturdyHyperArmor(action, td, spec, effectiveFeel.SturdyWindow);
            }

            var melee = action.TryCast<MeleeAttackDataBase>();
            if (melee != null)
            {
                melee.ShockwaveScaler = JadeStaffRegistry.MakeFp(effectiveFeel.ShockwaveScaler);
                melee.SoundStrength = MapSoundStrength(effectiveFeel.SoundStrength);
                melee.IsChargedAttack = effectiveFeel.IsChargedAttack;

                if (JadeStaffPolicy.IsNormalComboActionGuid(actionGuid))
                    melee.StaminaRecoveryFreezeTime = JadeStaffRegistry.MakeFp(JadeStaffPolicy.NormalComboStaminaRecoveryFreezeSeconds);
                else if (actionGuid is JadeStaffPolicy.ActionChargeD2Guid or JadeStaffPolicy.ActionChargeEarlyGuid)
                    melee.StaminaRecoveryFreezeTime = JadeStaffRegistry.MakeFp(0.35);
            }

            if (effectiveFeel.UseWeaponCollider)
                ApplyPerHitImpactFeel(action, td, actionGuid, spec, effectiveFeel);
        }

        private static void ApplyTimeScaleRegions(
            ActionData action,
            TimelineActionData td,
            JadeActionTimingSpec spec,
            JadeMoveFeelSpec feel,
            double globalSpeedMult)
        {
            var resolved = JadeStaffPolicy.ResolveTimeScaleRegions(spec, feel, globalSpeedMult);
            ApplyResolvedTimeScaleRegions(action, td, spec, resolved, logDiagnostic: true);
        }

        internal static void ApplyResolvedTimeScaleRegions(
            ActionData action,
            TimelineActionData td,
            JadeActionTimingSpec spec,
            JadeTimeScaleRegionSpec[]? resolved,
            bool logDiagnostic = false)
        {
            var regions = td.TimeScaleRegions;
            if (regions == null) return;
            regions.Clear();

            if (resolved == null || resolved.Length == 0) return;

            resolved = JadeStudioCombo.ApplyCadence(spec, resolved, b2IsOpener: !JadeStaffMod.IncludeB1Opener);
            int maxFrames = Math.Max(1, spec.TotalFrames);
            for (int i = 0; i < resolved.Length; ++i)
            {
                var r = resolved[i];
                int startFrame = Math.Clamp(r.StartFrame, 0, Math.Max(0, maxFrames - 1));
                int endFrame = Math.Clamp(r.EndFrame, startFrame, maxFrames);
                if (endFrame <= startFrame) continue;
                regions.Add(new QuantumTimeScaleRegion
                {
                    BaseLine = JadeStaffRegistry.MakeFp(r.BaseLine),
                    StartTime = JadeStaffRegistry.FrameFP(startFrame),
                    EndTime = JadeStaffRegistry.FrameFP(endFrame),
                    EaseIn = (FPEasing)r.EaseIn,
                    EaseInDuration = JadeStaffRegistry.FrameFP(Math.Max(0, r.EaseInFrames)),
                    EaseOut = (FPEasing)r.EaseOut,
                    EaseOutDuration = JadeStaffRegistry.FrameFP(Math.Max(0, r.EaseOutFrames)),
                });
            }

            // Critical Quantum engine invariant (ActionSystem.UpdateActionLayerAction + 425/425 shipped QDB actions):
            // if ActionData.Segments is non-empty, ResolveSegmentedActionDeltaTime overwrites scaledDt with 1.00x
            // segment-retiming dt and ignores ActionCtx.SpeedScalar / TimeScaleRegions completely.
            // Clearing Segments switches the action onto the native ActionData.TimeScale(f, entity) path.
            if (JadeStaffPolicy.ShouldClearSegmentsForTimeScaleRegions(resolved) && regions.Count > 0)
            {
                action.Segments?.Clear();
                if (td.StateInfos != null && td.StateInfos.Length > 0 && td.StateInfos[0] != null)
                    td.StateInfos[0].SegmentIndex = 0;

                if (logDiagnostic && JadeStaffPolicy.IsNormalComboActionGuid(spec.ActionGuid))
                {
                    double r0 = resolved[0].BaseLine;
                    double r1 = resolved.Length > 1 ? resolved[1].BaseLine : r0;
                    JadeStaffMod.Write("timeScaleRegions active clip=" + spec.ClipId +
                                       " regions=" + regions.Count +
                                       " segments=" + (action.Segments?.Count ?? 0) +
                                       " r0=" + r0.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                                       " r1=" + r1.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }

        // Applies core-strike hyper-armor (SectionImmunitySturdy = 45 + PowerArmour) strictly within
        // the configured active window (never protecting recovery frames).
        private static void ApplySturdyHyperArmor(
            ActionData action,
            TimelineActionData td,
            JadeActionTimingSpec spec,
            JadeSturdyWindowSpec sturdy)
        {
            if (sturdy.PowerArmour > 0.0)
                action.PowerArmour = JadeStaffRegistry.MakeFp(sturdy.PowerArmour);

            var sections = td.Sections;
            if (sections == null) return;

            int maxFrames = Math.Max(2, spec.TotalFrames);
            int startFrame = Math.Clamp(sturdy.StartFrame, 0, maxFrames - 2);
            int endFrame = Math.Clamp(sturdy.EndFrame, startFrame + 1, maxFrames - 1);
            UpdateSectionStart(
                sections,
                (QuantumActionSectionId)JadeStaffPolicy.SectionImmunitySturdy,
                JadeStaffRegistry.FrameFP(startFrame),
                JadeStaffRegistry.FrameFP(endFrame));
        }

        // Tighten late-recovery dodge/action cancel windows on Jade_B2 (after Hit 3) and Jade_B2124 (after Hit 7 pole-vault kick)
        // matching #118 Section 6 budgets (B2: 43/49/56; B2124: 96/102/108) while never cutting active hitboxes short.
        private static void TightenNormalComboCancelWindows(
            TimelineActionData td,
            long actionGuid,
            JadeActionTimingSpec spec)
        {
            var sections = td.Sections;
            if (sections == null || spec.HitWindows == null || spec.HitWindows.Length == 0) return;

            int total = Math.Max(10, spec.TotalFrames);
            int lastHitEnd = spec.HitWindows[spec.HitWindows.Length - 1].EndFrame;

            int targetActionCancel;
            int targetMoveCancel;
            int targetAllCancel;
            if (actionGuid == JadeStaffPolicy.ActionJadeB2Guid)
            {
                // B2: Hit 3 finishes around f38-39; target crisp cancels at 43 / 49 / 56.
                targetActionCancel = Math.Min(spec.InterruptActionFrame, lastHitEnd + 5);
                targetMoveCancel = Math.Min(spec.InterruptMoveFrame, lastHitEnd + 11);
                targetAllCancel = Math.Min(spec.InterruptAllFrame, lastHitEnd + 18);
            }
            else
            {
                // B2124: Hit 7 pole-vault flying kick finishes around f85-86 (lands ~f92); target 96 / 102 / 108.
                targetActionCancel = Math.Min(spec.InterruptActionFrame, lastHitEnd + 11);
                targetMoveCancel = Math.Min(spec.InterruptMoveFrame, lastHitEnd + 17);
                targetAllCancel = Math.Min(spec.InterruptAllFrame, lastHitEnd + 23);
            }

            int minCancel = Math.Clamp(lastHitEnd + 1, 1, total - 1);
            int nextAtk = Math.Clamp(Math.Min(spec.NextAttackStartFrame, targetActionCancel), minCancel, total - 1);
            targetActionCancel = Math.Clamp(Math.Max(targetActionCancel, nextAtk), minCancel, total - 1);
            targetMoveCancel = Math.Clamp(Math.Max(targetMoveCancel, targetActionCancel), minCancel, total - 1);
            targetAllCancel = Math.Clamp(Math.Max(targetAllCancel, targetMoveCancel), minCancel, total - 1);

            FP totalDuration = JadeStaffRegistry.FrameFP(total);
            UpdateSectionStart(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByNextAttack,
                JadeStaffRegistry.FrameFP(nextAtk), totalDuration);
            UpdateSectionStart(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByAction,
                JadeStaffRegistry.FrameFP(targetActionCancel), totalDuration);
            UpdateSectionStart(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByMovement,
                JadeStaffRegistry.FrameFP(targetMoveCancel), totalDuration);
            UpdateSectionStart(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByAll,
                JadeStaffRegistry.FrameFP(targetAllCancel), totalDuration);
        }

        private static void UpdateSectionStart(
            Il2CppSystem.Collections.Generic.List<ActionSection2> sections,
            QuantumActionSectionId id,
            FP newStart,
            FP end,
            ActionType mask = ActionType.Everything)
        {
            for (int i = 0; i < sections.Count; ++i)
            {
                var sec = sections[i];
                if (sec == null || sec.Id != id || sec.Mask != mask) continue;
                sec.Start = newStart;
                sec.WindowsStartTime = newStart;
                sec.End = end;
                sec.WindowEndTime = end;
                return;
            }
            sections.Add(JadeStaffRegistry.MakeSection(id, newStart, end, mask));
        }

        // Il2CppQuantum.SoundStrength enum: Subtle = 0, Loud = 1, Silent = 2.
        // Map JadeMoveFeelSpec.SoundStrength (1..4 intensity scale, <=0 silent) safely without raw cast to Silent!
        private static SoundStrength MapSoundStrength(int feelStrength)
        {
            if (feelStrength <= 0) return SoundStrength.Silent;
            return feelStrength >= 3 ? SoundStrength.Loud : SoundStrength.Subtle;
        }

        private static void ApplyPerHitImpactFeel(
            ActionData action,
            TimelineActionData? td,
            long actionGuid,
            JadeActionTimingSpec spec,
            JadeMoveFeelSpec feel)
        {
            var colliders = td?.WeaponColliders;
            int hitCount = spec.HitWindows?.Length ?? 0;

            bool anyHeavyBreakBlock = feel.IsChargedAttack ||
                actionGuid == JadeStaffPolicy.ActionPlungeSlamGuid ||
                actionGuid == JadeStaffPolicy.ActionRuneStaffSlamGuid;

            HitImpactTuning? summaryTuning = null;

            if (colliders != null && colliders.Count > 0)
            {
                for (int i = 0; i < colliders.Count; ++i)
                {
                    var col = colliders[i];
                    if (col == null) continue;

                    JadeHitWindowSpec? hitSpec = FindMatchingHitSpec(spec, col.SubDamageId, i);
                    var tuning = ResolveHitImpactTuning(actionGuid, col.SubDamageId, i, Math.Max(hitCount, colliders.Count), hitSpec);

                    var strike = col.StrikeData;
                    double compound = hitSpec != null
                        ? hitSpec.DamageCompoundingMod
                        : tuning.DefaultDamageCompoundingMod;

                    strike.BaseDamage = FP._0;
                    strike.DamagePercentageModifier = FP._0;
                    strike.DamageCompoundingPercentageModifier = JadeStaffRegistry.MakeFp(compound);
                    strike.BasePoiseOffset = JadeStaffRegistry.MakeFp(tuning.BasePoiseOffset);
                    strike.BaseStaggerOffset = JadeStaffRegistry.MakeFp(tuning.BaseStaggerOffset);
                    strike.KickbackMulti = JadeStaffRegistry.MakeFp(tuning.KickbackMulti);
                    strike.DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical;
                    strike.Parryable = (ParryableMode)JadeStaffPolicy.ParryableModeForceParryable;
                    strike.KnockDown = tuning.KnockDown;
                    strike.DestroyDestructible = tuning.DestroyDestructible;
                    strike.VisualType = (DamageVisualType)tuning.DamageVisualType;
                    strike.AttackDirection = tuning.AttackDirection;

                    col.UseAlternateStrikeData = true;
                    col.StrikeData = strike;

                    if (summaryTuning == null || tuning.BasePoiseOffset >= summaryTuning.Value.BasePoiseOffset)
                        summaryTuning = tuning;
                }
            }

            var dmgCfg = action.DamageConfig;
            if (dmgCfg != null)
            {
                dmgCfg.BreaksBlock = anyHeavyBreakBlock;
                dmgCfg.Parryable = true;

                if (summaryTuning.HasValue)
                {
                    var t = summaryTuning.Value;
                    var d = dmgCfg.Damage;
                    d.DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical;
                    d.VisualType = (DamageVisualType)t.DamageVisualType;
                    d.Parryable = (ParryableMode)JadeStaffPolicy.ParryableModeForceParryable;
                    d.BasePoiseOffset = JadeStaffRegistry.MakeFp(t.BasePoiseOffset);
                    d.BaseStaggerOffset = JadeStaffRegistry.MakeFp(t.BaseStaggerOffset);
                    d.KickbackMulti = JadeStaffRegistry.MakeFp(t.KickbackMulti);
                    d.KnockDown = t.KnockDown;
                    d.DestroyDestructible = t.DestroyDestructible;
                    d.AttackDirection = t.AttackDirection;
                    dmgCfg.Damage = d;
                }
            }
        }

        private static JadeHitWindowSpec? FindMatchingHitSpec(JadeActionTimingSpec spec, int subDamageId, int index)
        {
            var hits = spec.HitWindows;
            if (hits == null || hits.Length == 0) return null;
            for (int i = 0; i < hits.Length; ++i)
            {
                if (hits[i].SubDamageId == subDamageId)
                    return hits[i];
            }
            return index >= 0 && index < hits.Length ? hits[index] : hits[hits.Length - 1];
        }

        private static HitImpactTuning ResolveHitImpactTuning(
            long actionGuid,
            int subDamageId,
            int index,
            int totalHits,
            JadeHitWindowSpec? hit)
        {
            if (actionGuid == JadeStaffPolicy.ActionJadeB1Guid)
            {
                return new(-0.12, 15.0, 8.0, 0.35, false, false, JadeStaffPolicy.DamageVisualCrushLight, AttackDirection.Thrust);
            }

            if (actionGuid == JadeStaffPolicy.ActionJadeB2Guid)
            {
                // B2 (BoStaff base): -0.42 / -0.40 / -0.10 (2.08x total), Poise 10 / 13 / 22, Scimitar-parity sticky kickback.
                return subDamageId switch
                {
                    0 => new(-0.42, 10.0, 6.0, 0.32, false, false, JadeStaffPolicy.DamageVisualCrushLight, AttackDirection.Right),
                    1 => new(-0.40, 13.0, 8.0, 0.35, false, false, JadeStaffPolicy.DamageVisualCrushLight, AttackDirection.Left),
                    _ => new(-0.10, 22.0, 14.0, 0.45, false, true, JadeStaffPolicy.DamageVisualCrushHeavy, AttackDirection.Right),
                };
            }

            if (actionGuid == JadeStaffPolicy.ActionJadeB2124Guid)
            {
                if (hit?.Part == JadeHitPart.RightFoot)
                    return new(hit.DamageCompoundingMod, 20.0, 12.5, 0.40, false, false,
                        JadeStaffPolicy.DamageVisualCrushLight, AttackDirection.Thrust);
                // B2124 Spin (Studio 2 hits: 1.17x) or non-Studio 4-hit fallback (3.00x with knockdown on hit 3).
                return subDamageId switch
                {
                    0 => new(-0.45, 14.0, 8.5, 0.35, false, false, JadeStaffPolicy.DamageVisualCrushLight, AttackDirection.Left),
                    1 => new(-0.38, 18.0, 11.0, 0.38, false, false, JadeStaffPolicy.DamageVisualCrushLight, AttackDirection.Right),
                    2 => new(-0.32, 20.0, 12.5, 0.42, false, false, JadeStaffPolicy.DamageVisualCrushHeavy, AttackDirection.Thrust),
                    _ => new(0.15, 38.0, 26.0, 1.45, true, true, JadeStaffPolicy.DamageVisualCrushHeavy, AttackDirection.Overhead),
                };
            }

            if (actionGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid)
            {
                // Stage 4 Kicks (Studio 3 hits: 0.68x sweep + 0.45x rightFoot + 0.70x leftFoot = 1.83x;
                // Stage 3 1.17x + Stage 4 1.83x = 3.00x total).
                if (hit?.Part == JadeHitPart.Staff)
                    return new(-0.32, 20.0, 12.5, 0.42, false, false, JadeStaffPolicy.DamageVisualCrushHeavy, AttackDirection.Left);
                if (hit?.Part == JadeHitPart.RightFoot)
                    return new(-0.55, 20.0, 12.5, 0.40, false, false, JadeStaffPolicy.DamageVisualCrushLight, AttackDirection.Thrust);
                return new(-0.30, 38.0, 26.0, 1.45, true, true, JadeStaffPolicy.DamageVisualCrushHeavy, AttackDirection.Overhead);
            }

            if (actionGuid is JadeStaffPolicy.ActionChargeD2Guid or JadeStaffPolicy.ActionChargeEarlyGuid or JadeStaffPolicy.ActionRiposteGuid &&
                hit != null)
            {
                bool riposte = actionGuid == JadeStaffPolicy.ActionRiposteGuid;
                return new(hit.DamageCompoundingMod, hit.BasePoiseOffset, hit.KnockDown ? 36 : 18,
                    hit.KickbackMulti, hit.KnockDown, !riposte, hit.DamageVisualType,
                    riposte ? AttackDirection.Thrust : AttackDirection.Overhead);
            }

            // Generic multi-hit / single-hit scaling for Mobility moves and Bonus Runes.
            double basePoise = hit?.BasePoiseOffset ?? 18.0;
            bool knockDown = hit?.KnockDown ?? false;
            bool isFinisher = knockDown || (totalHits > 1 && index == totalHits - 1) || basePoise >= 24.0;
            double stagger = knockDown ? basePoise * 0.70 : (isFinisher ? basePoise * 0.62 : basePoise * 0.52);
            double kickback = hit?.KickbackMulti ?? (isFinisher ? 1.35 : 0.90);
            int visual = hit?.DamageVisualType ?? (isFinisher ? JadeStaffPolicy.DamageVisualCrushHeavy : JadeStaffPolicy.DamageVisualCrushLight);
            AttackDirection dir = knockDown
                ? AttackDirection.Overhead
                : (index % 2 == 0 ? AttackDirection.Right : AttackDirection.Left);
            if (actionGuid == JadeStaffPolicy.ActionRunFlowerGuid && hit?.Part is JadeHitPart.RightFoot or JadeHitPart.LeftFoot)
                dir = AttackDirection.Thrust;

            return new(
                DefaultDamageCompoundingMod: hit?.DamageCompoundingMod ?? 0.0,
                BasePoiseOffset: basePoise,
                BaseStaggerOffset: stagger,
                KickbackMulti: kickback,
                KnockDown: knockDown,
                DestroyDestructible: isFinisher,
                DamageVisualType: visual,
                AttackDirection: dir);
        }

        private static void AddReleaseSections(ActionData action, JadeActionTimingSpec spec, JadeMotionClip? clip)
        {
            var td = action.TimelineData;
            if (td == null) return;
            if (clip == null || !clip.HasWeaponTrack)
                RebuildChargeD2FallbackCollider(td, spec);

            var hit = spec.HitWindows[0];
            JadeChargeContact contact = default;
            contact.Include(hit.StartFrame, hit.EndFrame);
            SyncChargeSections(action, contact);
        }

        internal static void SyncChargeSections(ActionData action, JadeChargeContact contact)
        {
            var sections = action.TimelineData?.Sections;
            if (sections == null || !contact.Valid) return;
            var start = JadeStaffRegistry.FrameFP(contact.Start);
            UpdateSectionStart(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionWindup, FP._0, start);
            UpdateSectionStart(sections, (QuantumActionSectionId)JadeStaffPolicy.SectionImpact, start,
                JadeStaffRegistry.FrameFP(contact.End));
        }

        private static void RebuildChargeD2FallbackCollider(TimelineActionData td, JadeActionTimingSpec spec)
        {
            var list = td.WeaponColliders;
            if (list == null || list.Count == 0) return;

            int frames = Math.Max(10, spec.TotalFrames);
            FP totalDuration = JadeStaffRegistry.FrameFP(frames);
            var posKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
            var rotKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);

            int hitStart = spec.HitWindows.Length > 0 ? spec.HitWindows[0].StartFrame : 7;
            int hitEnd = spec.HitWindows.Length > 0 ? spec.HitWindows[0].EndFrame : 16;
            int span = Math.Max(1, hitEnd - hitStart);

            for (int i = 0; i <= frames; ++i)
            {
                FP t = i == frames ? totalDuration : JadeStaffRegistry.FrameFP(i);
                double u = Math.Clamp((i - hitStart) / (double)span, 0.0, 1.0);
                // Overhead return stroke, matching the release clip even without a track.
                double y = 1.95 - 1.12 * u;
                double z = 0.70 + 0.23 * Math.Sin(u * Math.PI);
                float pitchRad = (float)((-12.0 + 60.0 * u) * (Math.PI / 180.0));
                var staffRot = new Quat(MathF.Sin(pitchRad * 0.5f), 0f, 0f, MathF.Cos(pitchRad * 0.5f));
                var aligned = JadeStaffPolicy.AlignStaffColliderRotation(staffRot);

                posKeys[i] = new CurveKeyValuePair<FPVector3>
                {
                    Time = t,
                    Value = new FPVector3
                    {
                        X = FP._0,
                        Y = JadeStaffRegistry.MakeFp(y),
                        Z = JadeStaffRegistry.MakeFp(z),
                    },
                };
                rotKeys[i] = new CurveKeyValuePair<FPQuaternion>
                {
                    Time = t,
                    Value = new FPQuaternion
                    {
                        X = JadeStaffRegistry.MakeFp(aligned.X),
                        Y = JadeStaffRegistry.MakeFp(aligned.Y),
                        Z = JadeStaffRegistry.MakeFp(aligned.Z),
                        W = JadeStaffRegistry.MakeFp(aligned.W),
                    },
                };
            }

            var posCurve = new FPVector3Curve { Keys = posKeys };
            var rotCurve = new FPQuaternionCurve { Keys = rotKeys };
            for (int c = 0; c < list.Count; ++c)
            {
                if (list[c] == null) continue;
                list[c].PositionCurve = posCurve;
                list[c].RotationCurve = rotCurve;
            }
        }

        // ---- 2b. Runtime Hold-to-Charge Trigger (Verified EndOfFrameSystem.Update) ------------

        internal static unsafe bool StepHeroCombat(
            Frame f,
            EntityRef heroRef,
            ActionComponent* ac,
            long activeActionGuid,
            JadeStaffRegistry.RegistrySession session)
        {
            if (f == null || !heroRef.IsValid || ac == null)
                return false;

            int reqId = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
            long curTimeRaw = ac->ActionCtx.Time.RawValue;
            JadeChargeSetup.Observe(heroRef.Raw, activeActionGuid, reqId, curTimeRaw,
                ac->ActionCtx.SpeedScalar.RawValue, ac->ActionCtx.TargetHit.Value != 0);
            if (activeActionGuid is JadeStaffPolicy.ActionChargeHoldGuid or JadeStaffPolicy.ActionParryGuid)
            {
                ChargeStatesByHero.Remove(heroRef.Raw);
                return StepFollowUp(f, heroRef, ac, activeActionGuid, reqId, curTimeRaw, session);
            }
            FollowUps.Remove(heroRef.Raw);
            if (!JadeStaffPolicy.SupportsChargeHold(activeActionGuid) ||
                !session.Actions.TryGetValue(JadeStaffPolicy.ActionChargeHoldGuid, out var holdAction))
            {
                ChargeStatesByHero.Remove(heroRef.Raw);
                return false;
            }

            long speedScalarRaw = ac->ActionCtx.SpeedScalar.RawValue;
            bool isHoldingAttack = ReadIsHoldingNormalAttack(f, heroRef, ac);

            if (!_timeScaleDiagLogged && curTimeRaw > 0L)
            {
                _timeScaleDiagLogged = true;
                double speedScalar = speedScalarRaw / (double)JadeStaffPolicy.RawFpOne;
                double timeMs = (curTimeRaw / (double)JadeStaffPolicy.RawFpOne) * 1000.0;
                JadeStaffMod.Write("timeScaleRegions LIVE probe action=0x" +
                                   unchecked((ulong)activeActionGuid).ToString("X16") +
                                   " speedScalar=" + speedScalar.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                                   " timeMs=" + timeMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            }

            if (!ChargeStatesByHero.TryGetValue(heroRef.Raw, out var state))
                ChargeStatesByHero[heroRef.Raw] = state = new JadeChargeHoldState();

            var outcome = JadeStaffPolicy.StepNormalChargeHold(
                state,
                reqId,
                curTimeRaw,
                JadeStaffPolicy.ChargeHoldBranchFrame,
                isHoldingAttack);

            if (outcome != JadeChargeHoldOutcome.BeginCharge)
                return false;

            // Force-execute aborts the light attack before consuming the new cost.
            // Ask the native action first: its overdraft, discounts and exhaustion
            // rules cannot be inferred by comparing the balance to the flat cost.
            EnsureComponentIndices();
            bool hasStamina = _staminaIdx > 0 && f.Has(heroRef, _staminaIdx);
            string origin = $"from={JadeChargeView.Label(activeActionGuid)} lightReq={reqId} lightRaw={curTimeRaw}";
            if (!hasStamina || !holdAction.CanAffordAction(f, heroRef, CostWarnMode.Suppress))
            {
                string reason = hasStamina ? "cost-refused" : "no-stamina-component";
                JadeStaffMod.Write($"chargeD2 hold-branch skipped (native cost unavailable; keeping light attack) {origin} reason={reason} tick={f.Number}");
                return false;
            }

            // B1/B2 paid 12/14. The hold consumes the remaining 12 through the native
            // cost helper (24/26 total). Both possible releases are free, even on the last point.
            var weapon = ac->ActionCtx.Weapon;
            if (!weapon.IsValid) weapon = EquipmentAPI.GetEquippedMainhand(f, heroRef);
            var source = new JadeBranchOrigin(activeActionGuid, reqId, weapon.Raw);
            bool started = TryBranch(f, heroRef, ac, holdAction, JadeStaffPolicy.ActionChargeHoldGuid, out int result, source);
            if (started)
            {
                ChargeStatesByHero.Remove(heroRef.Raw);
                FollowUps[heroRef.Raw] = JadeFollowUp.ForCharge(result, weapon.Raw);
            }
            JadeStaffMod.Write($"charge begin={started} tick={f.Number} heldTicks={state.HeldTicks} exec={result} {origin}");
            return started;
        }

        private static unsafe bool StepFollowUp(Frame f, EntityRef hero, ActionComponent* ac, long action,
            int request, long timeRaw, JadeStaffRegistry.RegistrySession session)
        {
            bool charging = action == JadeStaffPolicy.ActionChargeHoldGuid;
            if (!FollowUps.TryGetValue(hero.Raw, out var state))
            {
                // Only the verified hold entry may arm a release. A parry has its own success signal.
                if (charging) return false;
                FollowUps[hero.Raw] = state = new JadeFollowUp();
            }
            JadeBranchOrigin? source = null;
            if (charging)
            {
                var equipped = EquipmentAPI.GetEquippedMainhand(f, hero);
                if (!state.OwnsCharge(request, ac->ActionCtx.Weapon.Raw, equipped.Raw))
                {
                    FollowUps.Remove(hero.Raw);
                    JadeStaffMod.Write($"charge cancelled reason=owner-changed tick={f.Number} request={request} timeRaw={timeRaw}");
                    return false;
                }
                source = new JadeBranchOrigin(action, request, equipped.Raw);
            }
            bool held = charging && ReadIsHoldingNormalAttack(f, hero, ac);
            long next = state.Decide(action, request, timeRaw, held, ac->ActionCtx.StateIndex);
            if (next == 0 || !session.Actions.TryGetValue(next, out var followUp)) return false;

            // Never force a follow-up over a newer action (including a hit reaction).
            if (ac->ActionLayerData.Id.Value != action ||
                ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer] != request) return false;
            bool parried = next == JadeStaffPolicy.ActionRiposteGuid;
            bool started = TryBranch(f, hero, ac, followUp, next, out int result, source);
            string label = parried ? "DB4 parried -> riposte" :
                next == JadeStaffPolicy.ActionChargeD2Guid ? "charge full" : "charge release";
            JadeStaffMod.Write($"{label} started={started} tick={f.Number} request={request} timeRaw={timeRaw} exec={result}" +
                (parried ? "" : $" held={held}"));
            return started;
        }

        internal static unsafe bool TryBranch(Frame f, EntityRef hero, ActionComponent* ac, ActionData next,
            long guid, out int result, JadeBranchOrigin? source = null)
        {
            result = -1;
            var mainhand = EquipmentAPI.GetEquippedMainhand(f, hero);
            if (!mainhand.IsValid || !f.Exists(mainhand) ||
                ArmamentAPI.TryGetRuntimeArmament(f, mainhand)?.Id.Value != JadeStaffPolicy.ArmamentGuid)
                return false;

            ActionComponent.BeforeActionExecutedDelegate? prepare = null;
            if (source is { } prior)
            {
                if (!prior.CanPrepare(guid) || !prior.Matches(ac->ActionLayerData.Id.Value,
                    ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer], mainhand.Raw)) return false;
                prepare = JadeChargeSetup.Prepare(f, hero, mainhand, prior, guid, next);
                // The native getters and delegate binding can run game code. Revalidate
                // after they return, before aborting the action and consuming its cost.
                var equipped = EquipmentAPI.GetEquippedMainhand(f, hero);
                if (!prior.Matches(ac->ActionLayerData.Id.Value,
                    ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer], equipped.Raw)) return false;
            }

            // Execute exactly once. A missing callback falls back to the previous post-execute bind.
            result = ac->Execute(f, next, prepare, false, FP._0, ActionComponent.ActionLayer, false, true, default);
            if (!source.HasValue)
            {
                if (ac->ActionLayerData.Id.Value != guid) return false;
                next.SetWeapon(f, hero, mainhand);
                return true;
            }

            if (EquipmentAPI.GetEquippedMainhand(f, hero).Raw != mainhand.Raw ||
                !JadeBranchOrigin.Started(guid, result, ac->ActionLayerData.Id.Value,
                    ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer])) return false;
            bool ready = ac->ActionCtx.Weapon.Raw == mainhand.Raw;
            bool charged = ac->ActionCtx.IsChargeAttack.Value != 0;
            if (!ready)
            {
                next.SetWeapon(f, hero, mainhand);
                if (ac->ActionCtx.Weapon.Raw != mainhand.Raw ||
                    !JadeBranchOrigin.Started(guid, result, ac->ActionLayerData.Id.Value,
                        ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer])) return false;
            }
            if (!charged && JadeChargeGrip.IsRelease(guid))
                ac->ActionCtx.IsChargeAttack = new QBoolean { Value = 1 };
            JadeChargeSetup.Report(hero.Raw, guid, result, prepare != null, ready, charged);
            return true;
        }

        private static void EnsureComponentIndices()
        {
            if (_indicesResolved) return;
            _pawnIdx = ComponentTypeId.GetComponentIndex("PawnComponent");
            _playerCtrlIdx = ComponentTypeId.GetComponentIndex("PlayerControllerComponent");
            _staminaIdx = ComponentTypeId.GetComponentIndex("StaminaComponent");
            ResolveStaminaAmountOffset();
            _indicesResolved = true;
        }

        private static void ResolveStaminaAmountOffset()
        {
            _staminaAmountOffset = -1;
            try
            {
                IntPtr staminaClass = Il2CppClassPointerStore<StaminaComponent>.NativeClassPtr;
                if (staminaClass == IntPtr.Zero) return;
                IntPtr fAmount = IL2CPP.il2cpp_class_get_field_from_name(staminaClass, "m_amount");
                if (fAmount == IntPtr.Zero) return;
                int amtOff = checked((int)IL2CPP.il2cpp_field_get_offset(fAmount)) - 2 * IntPtr.Size;
                if (amtOff >= 0 && amtOff <= 0x100 - sizeof(long))
                    _staminaAmountOffset = amtOff;
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN stamina field offset probe failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Diagnostic only. A missing field never changes which actions are allowed.
        internal static unsafe long? ReadStaminaRaw(Frame f, EntityRef heroRef)
        {
            EnsureComponentIndices();
            if (_staminaAmountOffset < 0 || _staminaIdx <= 0 || !f.Has(heroRef, _staminaIdx))
                return null;
            byte* ptr = (byte*)f.GetPointer(heroRef, _staminaIdx);
            return ptr == null ? null : *(long*)(ptr + _staminaAmountOffset);
        }

        private static unsafe bool ReadIsHoldingNormalAttack(Frame f, EntityRef heroRef, ActionComponent* ac)
        {
            EnsureComponentIndices();

            if (_pawnIdx > 0 && _playerCtrlIdx > 0 && f.Has(heroRef, _pawnIdx))
            {
                var pawn = (PawnComponent*)f.GetPointer(heroRef, _pawnIdx);
                if (pawn != null && pawn->ControllerRef.IsValid && f.Has(pawn->ControllerRef, _playerCtrlIdx))
                {
                    var pc = (PlayerControllerComponent*)f.GetPointer(pawn->ControllerRef, _playerCtrlIdx);
                    if (pc != null)
                    {
                        Input* inp = f.GetPlayerInput(pc->Player);
                        if (inp != null)
                        {
                            // Never misread Rune / Special modifier holds as normal charge attacks.
                            int mods = (int)inp->Modifiers;
                            bool specialMod = (mods & (JadeStaffPolicy.InputModifierSpecial |
                                                       JadeStaffPolicy.InputModifierSpecialAttackMask)) != 0;
                            if (specialMod)
                                return false;

                            if (inp->Attack.IsDown || inp->IsButtonDown(InputButtonId.Attack))
                                return true;

                            if (ac->ActionCtx.HoldingInput.Value != 0)
                            {
                                var holdBtn = PlayerControllerUtils.GetHoldButtonForAttack(pc->CurrentActionInfo.AttackType);
                                if (holdBtn != InputButtonId.Invalid && inp->IsButtonDown(holdBtn))
                                    return true;
                            }

                            return false;
                        }
                    }
                }
            }

            return ac->ActionCtx.HoldingInput.Value != 0;
        }

        // ---- 3. DB4 gesture with native parry timing ----------------------------

        private static ParryActionData? TryRegisterParryAction(
            Frame f,
            ParryActionData? parryTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            out JadeActionTimingSpec resolvedSpec)
        {
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipParry, out var parryClip);
            // External cues cannot broaden the native parry window.
            resolvedSpec = JadeStaffPolicy.DefaultParrySpec;

            var template = ResolveParryTemplate(f, parryTemplate);
            if (template == null)
            {
                JadeStaffMod.Write("WARN ParryActionData template not found (guid=" +
                                   JadeStaffPolicy.TemplateParryActionGuid + " and Armament scan); skipping ActionParryGuid");
                return null;
            }

            var parryGuid = JadeStaffMod.MakeGuid(JadeStaffPolicy.ActionParryGuid);
            if (f.DynamicAssetDB.FindAsset(parryGuid) != null)
                throw new InvalidOperationException("ActionData GUID collision for " + JadeStaffPolicy.ClipParry);

            var copy = JadeStaffRegistry.CloneAsset(
                f, template, JadeStaffPolicy.GetUniqueActionAssetPath(JadeStaffPolicy.ActionParryGuid, JadeStaffPolicy.ClipParry));

            // Preserve native ParryActionData behavior (ParryAngle, RotateToTargetAngularVelocity,
            // RootMotionCrossfadeDuration, ActionType, ActionFlags, DefaultInterruptingType, CostType, DamageConfig).
            copy.Conditions = new Il2CppReferenceArray<ActionExecutionCondition>(0);
            copy.UseProceduralInterrupts = false;
            copy.UseProceduralRTTMForPlayer = false;
            copy.UseProceduralAttackSections = false;
            if (copy.ParryAngle.RawValue <= 0)
                copy.ParryAngle = JadeStaffRegistry.MakeFp(110.0);

            int totalFrames = Math.Max(10, resolvedSpec.TotalFrames);
            int startup = Math.Clamp(resolvedSpec.StartupFrames, 1, totalFrames - 2);
            int active = Math.Clamp(resolvedSpec.ActiveFrames, 1, totalFrames - startup - 1);

            // State 0 is the whole gesture including a whiff. Native ResolveDamage
            // forces state 1 only after its window, flags and angle checks. Give it
            // a short, valid interval until our verified end-of-frame pass takes over.
            // No inherited time, input or automatic transition can enter that state.
            var td = copy.TimelineData;
            if (td != null)
            {
                FP totalDuration = JadeStaffRegistry.FrameFP(totalFrames);
                int timelineFrames = totalFrames + JadeStaffPolicy.ParrySuccessBufferFrames;
                copy.Segments?.Clear();
                if (copy.Animations != null && copy.Animations.Count > 0 && copy.Animations[0] != null)
                    copy.Animations[0].FrameCount = timelineFrames;
                td.Duration = JadeStaffRegistry.FrameFP(timelineFrames);
                td.StartingStateIndex = 0;
                td.Transitions = new Il2CppReferenceArray<ActionStateTransitionInfo>(0);
                var states = new Il2CppReferenceArray<ActionStateInfo>(2);
                for (int i = 0; i < states.Length; ++i)
                    states[i] = new ActionStateInfo
                    {
                        End = i == 0 ? totalDuration : td.Duration,
                        SegmentIndex = 0,
                        Transitions = new Il2CppReferenceArray<ActionStateTransitionInfo>(0),
                    };
                td.StateInfos = states;

                td.AttackSections = new AttackSections
                {
                    ActiveStartTime = JadeStaffRegistry.FrameFP(startup),
                    RecoveryStartTime = JadeStaffRegistry.FrameFP(startup + active),
                };

                td.SpawnEntityEvents?.Clear();
                td.SpawnMinionEvents?.Clear();
                td.SpecialEffectEvents?.Clear();
                td.TimeScaleRegions?.Clear();
                td.ProjectileEvents?.Clear();
                td.WeaponColliders?.Clear();
                td.Hitcolliders?.Clear();

                RebuildParrySections(td, resolvedSpec, startup, startup + active, totalDuration);
                JadeStaffRegistry.RebuildSteeringCurve(td, resolvedSpec, totalDuration);
                JadeStaffRegistry.RebuildRootMotionCurve(td, resolvedSpec, parryClip, totalDuration);
            }

            JadeStaffRegistry.ApplyActionCost(copy, Il2Cpp.ResourceType.Stamina, resolvedSpec.StaminaCost);
            ApplyPacingAndFeel(copy, JadeStaffPolicy.ActionParryGuid, resolvedSpec, globalSpeedMult);

            publication.Publish(f, copy, parryGuid);
            JadeStaffMod.Write("registered ParryActionData frames=" + totalFrames +
                               " parryWindow=" + startup + ".." + (startup + active) +
                               " cancel=" + resolvedSpec.InterruptActionFrame + "/" + resolvedSpec.InterruptMoveFrame + "/" + resolvedSpec.InterruptAllFrame +
                               " stamina=" + resolvedSpec.StaminaCost +
                               " template=" + template.Guid.Value);
            return copy;
        }

        private static ParryActionData? ResolveParryTemplate(Frame f, ParryActionData? explicitTemplate)
        {
            if (explicitTemplate != null)
                return explicitTemplate;

            var direct = JadeStaffMod.ResolveAsset<ParryActionData>(f, JadeStaffPolicy.TemplateParryActionGuid);
            if (direct != null)
                return direct;

            // Fallback: scan existing armaments for a shipped Parries[0] ParryActionData.
            var armaments = f.ArmamentSystem?.Armaments;
            if (armaments == null || armaments.Length == 0)
                return null;

            var ctx = f.Cast<IAssetResolutionContext>();
            for (int i = 0; i < armaments.Length; ++i)
            {
                var arm = armaments[i];
                if (arm == null) continue;
                var parries = arm.GetCombo(ctx, ArmamentActionType.Parries);
                if (parries == null || parries.Length == 0) continue;
                for (int p = 0; p < parries.Length; ++p)
                {
                    long guid = parries[p]?.Action.Id.Value ?? 0L;
                    if (guid == 0L) continue;
                    var resolved = JadeStaffMod.ResolveAsset<ParryActionData>(f, guid);
                    if (resolved != null)
                        return resolved;
                }
            }

            return null;
        }

        private static void RebuildParrySections(
            TimelineActionData td,
            JadeActionTimingSpec spec,
            int parryStartFrame,
            int parryEndFrame,
            FP totalDuration)
        {
            var sections = td.Sections;
            if (sections == null) return;

            // Capture template ParryWindow mask and preserve any auxiliary non-interrupt sections
            // (e.g. SynchronizeRotation / LockActor) so native ParryActionData invariants remain intact.
            ActionType parryWindowMask = ActionType.Everything;
            var preserved = new List<ActionSection2>();
            for (int i = 0; i < sections.Count; ++i)
            {
                var sec = sections[i];
                if (sec == null) continue;
                int idVal = (int)sec.Id;
                if (idVal == JadeStaffPolicy.SectionParryWindow)
                {
                    parryWindowMask = sec.Mask;
                    continue;
                }
                if (idVal == JadeStaffPolicy.SectionAllowActionQueueing ||
                    idVal == JadeStaffPolicy.SectionInterruptibleByNextAttack ||
                    idVal == JadeStaffPolicy.SectionInterruptibleByAction ||
                    idVal == JadeStaffPolicy.SectionInterruptibleByMovement ||
                    idVal == JadeStaffPolicy.SectionInterruptibleByAll)
                {
                    continue;
                }

                // Clamp preserved auxiliary section into new clip duration.
                FP clampedStart = sec.Start.RawValue < 0 ? FP._0 : (sec.Start.RawValue > totalDuration.RawValue ? totalDuration : sec.Start);
                FP clampedEnd = sec.End.RawValue > totalDuration.RawValue ? totalDuration : sec.End;
                if (clampedEnd.RawValue > clampedStart.RawValue)
                {
                    sec.Start = clampedStart;
                    sec.End = clampedEnd;
                    sec.WindowsStartTime = clampedStart;
                    sec.WindowEndTime = clampedEnd;
                    preserved.Add(sec);
                }
            }

            sections.Clear();

            FP parryStart = JadeStaffRegistry.FrameFP(parryStartFrame);
            FP parryEnd = JadeStaffRegistry.FrameFP(parryEndFrame);
            var parrySec = JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionParryWindow, parryStart, parryEnd);
            parrySec.Mask = parryWindowMask;
            sections.Add(parrySec);

            sections.Add(JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionAllowActionQueueing,
                JadeStaffRegistry.FrameFP(spec.QueueStartFrame), totalDuration));
            sections.Add(JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByNextAttack,
                JadeStaffRegistry.FrameFP(spec.NextAttackStartFrame), totalDuration));
            sections.Add(JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByAction,
                JadeStaffRegistry.FrameFP(spec.InterruptActionFrame), totalDuration));
            sections.Add(JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByMovement,
                JadeStaffRegistry.FrameFP(spec.InterruptMoveFrame), totalDuration));
            sections.Add(JadeStaffRegistry.MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByAll,
                JadeStaffRegistry.FrameFP(spec.InterruptAllFrame), totalDuration));

            for (int i = 0; i < preserved.Count; ++i)
                sections.Add(preserved[i]);
        }

    }
}
