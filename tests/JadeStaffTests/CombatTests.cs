#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NRFWJadeStaff;
using P = NRFWJadeStaff.JadeStaffPolicy;

internal static class CombatTests
{
    internal static void Run(Action<bool, string> check)
    {
        long full = P.FrameToRawFP(P.ChargeFullFrame);
        // A real fixed step rounds down. At H36 the simulated clock can still be below 600 ms.
        var quota = new JadeGripReports();
        bool independent = true;
        foreach (long move in new[] { P.ActionJadeB1Guid, P.ActionJadeB2124Guid, P.ActionChargeHoldGuid,
                                     P.ActionChargeEarlyGuid, P.ActionChargeD2Guid })
        {
            for (int count = 0; count < 10; count++)
                independent &= quota.TryTake(move, move == P.ActionJadeB2124Guid) == (count < 8);
        }
        check(independent && !quota.TryTake(P.ActionJadeB2124KicksGuid, false),
            "B1, kicks and spin cannot exhaust hold, early or full grip budgets");
        var sample = new JadeChargeView(P.ActionChargeEarlyGuid, 31, P.ActionJadeB2Guid, 29, 11, true, false);
        check(JadeChargeView.Label(sample.Action) == "early" && JadeChargeView.Label(sample.Source) == "B2" &&
              sample.Request == 31 && sample.SourceRequest == 29 && sample.Blended && !sample.Aligned,
            "skipped hold is observable as direct B2 to early in the view");
        var shaft = new WeaponPose6DoF(Vec3.Zero, Quat.Identity, Vec3.One, true);
        sample.Observe(0, shaft, null, 1);
        sample.Observe(1, WeaponPose6DoF.Hidden, Vec3.Zero, 1);
        sample.Observe(2, shaft, Vec3.Zero, float.NaN);
        check(sample.Samples == 0, "missing palm, model or visible staff is never a zero gap sample");
        sample.Observe(3, shaft, new Vec3(0, .03f, .2f), 1);
        sample.Observe(4, shaft, new Vec3(0, 0, JadeCombatClips.StaffHalfLength * .5f + .08f), .5f);
        sample.Observe(5, shaft, new Vec3(.05f, 0, 0), 1);
        check(sample.Samples == 3 && Math.Abs(sample.PeakCm - 8) < .001 && sample.PeakFrame == 4,
            "displayed gap uses a finite scaled shaft, keeps the peak frame and converts metres to cm");
        var owner = new JadeBranchOrigin(P.ActionJadeB2Guid, 17, 101);
        check(owner.Matches(P.ActionJadeB2Guid, 17, 101) &&
              !owner.Matches(P.ActionJadeB2Guid, 18, 101) &&
              !owner.Matches(P.ActionJadeB1Guid, 17, 101) &&
              !owner.Matches(P.ActionJadeB2Guid, 17, 102),
            "a newer request, hit reaction or second staff invalidates the pending branch");
        check(JadeBranchOrigin.Started(P.ActionChargeHoldGuid, 18, P.ActionChargeHoldGuid, 18) &&
              !JadeBranchOrigin.Started(P.ActionChargeHoldGuid, 18, P.ActionChargeHoldGuid, 19) &&
              !JadeBranchOrigin.Started(P.ActionChargeHoldGuid, 18, 0, 18) &&
              !JadeBranchOrigin.Started(P.ActionChargeHoldGuid, 0, P.ActionChargeHoldGuid, 0),
            "weapon writes require a positive execution ID that still owns the desired layer");
        var heldSource = new JadeBranchOrigin(P.ActionChargeHoldGuid, 18, 101);
        check(owner.CanPrepare(P.ActionChargeHoldGuid) &&
              (owner with { Action = P.ActionJadeB1Guid }).CanPrepare(P.ActionChargeHoldGuid) &&
              heldSource.CanPrepare(P.ActionChargeEarlyGuid) && heldSource.CanPrepare(P.ActionChargeD2Guid) &&
              !heldSource.CanPrepare(P.ActionChargeHoldGuid) && !owner.CanPrepare(P.ActionChargeEarlyGuid) &&
              !owner.CanPrepare(P.ActionRiposteGuid) && !owner.CanPrepare(P.ActionRunFlowerGuid) &&
              !(owner with { Action = P.ActionJadeB2124Guid }).CanPrepare(P.ActionChargeHoldGuid),
            "native charge preparation is restricted to the two authored charge cuts on a verified request");
        var armed = JadeFollowUp.ForCharge(18, 101);
        check(armed.OwnsCharge(18, 101, 101) && !armed.OwnsCharge(18, 101, 102) &&
              !armed.OwnsCharge(18, 101, 101),
            "a second item with the same armament cannot inherit the hold, even after swapping back");
        check(!JadeFollowUp.ForCharge(18, 101).OwnsCharge(19, 101, 101) &&
              !JadeFollowUp.ForCharge(18, 101).OwnsCharge(18, 0, 101) &&
              !JadeFollowUp.ForCharge(18, 101).OwnsCharge(18, 101, 0) &&
              !new JadeFollowUp().OwnsCharge(18, 101, 101),
            "missing registration, lost context, disarm and a new hold request all prevent stale release");
        var released = new JadeChargeResult(P.ActionChargeEarlyGuid, 19);
        check(released.Observe(P.ActionChargeEarlyGuid, 19, 0, 0, false) &&
              released.Observe(P.ActionChargeEarlyGuid, 19, 1201, 90112, false) &&
              released.Observe(P.ActionChargeEarlyGuid, 19, 8900, 72090, true) &&
              released.Observe(P.ActionChargeEarlyGuid, 19, 9900, 72090, true) &&
              released.FirstHitRaw == 8900 && released.SpeedRaw == 90112 && released.LastRaw == 9900,
            "record the first nonzero action speed and first observed native contact flag only");
        check(!released.Observe(P.ActionChargeEarlyGuid, 20, 800, 90000, true) &&
              !released.Observe(P.ActionChargeD2Guid, 19, 820, 120000, true) &&
              released.FirstHitRaw == 8900 && released.LastRaw == 9900 && released.Samples == 4,
            "a replacement execution cannot contribute a hit or time to the prior release");
        var empty = new JadeChargeResult(P.ActionChargeD2Guid, 20);
        check(!empty.Observe(P.ActionJadeB1Guid, 21, 320, 0, true) && empty.Samples == 0 && empty.FirstHitRaw == null,
            "an unobserved release cannot borrow a later hit");
        var clock = new JadeFollowUp();
        const int tickRaw = 1092;
        check(full == 39322 &&
              clock.Decide(P.ActionChargeHoldGuid, 42, tickRaw * 36, true, 0) == 0 &&
              clock.Decide(P.ActionChargeHoldGuid, 42, tickRaw * 37, false, 0) == P.ActionChargeD2Guid &&
              clock.Decide(P.ActionChargeHoldGuid, 42, tickRaw * 38, false, 0) == 0,
            "coincident release at first full fixed step is full exactly once");
        check(clock.Decide(P.ActionChargeHoldGuid, 43, tickRaw * 36, false, 0) == P.ActionChargeEarlyGuid &&
              clock.Decide(P.ActionChargeHoldGuid, 44, full, false, 0) == P.ActionChargeD2Guid,
            "release at 39312 is early while release at 39322 is full");

        foreach (long exit in new[] { P.ActionChargeEarlyGuid, P.ActionChargeD2Guid, P.ActionJadeB1Guid, 0L })
        {
            var windup = new JadeChargeSound();
            check(windup.Change(P.ActionChargeHoldGuid, 12, out bool play) == 0 && play,
                "enter hold once");
            windup.PlayingId = 101;
            check(windup.Change(P.ActionChargeHoldGuid, 12, out play) == 0 && !play,
                "same execution cannot double-post or kill the current wind-up");
            check(windup.Change(exit, 13, out play) == 101 && !play && windup.Take() == 0,
                $"stop only the owned playback once on exit {exit}");
            check(windup.Change(P.ActionChargeHoldGuid, 12, out play) == 0 && !play,
                "a prediction replay cannot start the old wind-up after exit");
        }
        var heroA = new JadeChargeSound();
        var heroB = new JadeChargeSound();
        heroA.Change(P.ActionChargeHoldGuid, 0, out bool startA);
        heroB.Change(P.ActionChargeHoldGuid, 0, out bool startB);
        heroA.PlayingId = 123;
        heroB.PlayingId = 456;
        check(startA && startB && heroA.Change(P.ActionChargeHoldGuid, 1, out startA) == 123 && startA,
            "same hold GUID with a new request takes the previous playing ID, including request zero");
        check(heroA.Take() == 0 && heroB.Take() == 456 && heroB.Take() == 0,
            "no playback ID on failed post and teardown never stops another hero or stops twice");
        check(JadeChargeSound.CancelLightVoice(P.ActionJadeB2Guid, P.ActionChargeHoldGuid) &&
              JadeChargeSound.CancelLightVoice(P.ActionJadeB2Guid, P.ActionChargeEarlyGuid) &&
              !JadeChargeSound.CancelLightVoice(P.ActionJadeB2Guid, P.ActionJadeB2124Guid),
            "a missed one-tick hold still cancels B2 voice on the direct release, without affecting spin");
        check(JadeChargeSound.DeferLight(true, 11) && !JadeChargeSound.DeferLight(false, 10) &&
              !JadeChargeSound.DeferLight(true, 12),
            "defer B2 light voice and first swipe only through the held branch decision");
        bool pending = false;
        check(!JadeChargeSound.LightCueDue(true, true, 10, ref pending) && pending &&
              !JadeChargeSound.LightCueDue(false, true, 11, ref pending) && pending &&
              JadeChargeSound.LightCueDue(false, true, 14, ref pending) && !pending &&
              !JadeChargeSound.LightCueDue(false, true, 15, ref pending),
            "held light with no charge flushes one deferred cue even across a frame skip");
        check(!JadeChargeSound.LightCueDue(true, true, 10, ref pending) &&
              JadeChargeSound.LightCueDue(false, false, 11, ref pending) && !pending &&
              JadeChargeSound.LightCueDue(true, false, 10, ref pending),
            "release before branch and an ordinary unheld tap keep their light sound");
        foreach (int hz in new[] { 30, 60, 120 })
        {
            bool everyRelease = true;
            for (int release = 0; release <= hz; release++)
            {
                var state = new JadeFollowUp();
                int count = 0;
                for (int tick = 0; tick <= hz; tick++)
                {
                    long t = P.SecondsToRawFP((double)tick / hz);
                    long next = state.Decide(P.ActionChargeHoldGuid, 42, t, tick < release, 0);
                    if (next == 0) continue;
                    ++count;
                    everyRelease &= tick == Math.Min(release, 3 * hz / 5) &&
                        next == (t < full ? P.ActionChargeEarlyGuid : P.ActionChargeD2Guid);
                }
                everyRelease &= count == 1;
            }
            check(everyRelease, $"release on any tick, automatic at 600ms, once at {hz}Hz");
        }

        var branch = new JadeFollowUp();
        check(branch.Decide(P.ActionChargeHoldGuid, 1, full - 1, true, 0) == 0 &&
              branch.Decide(P.ActionChargeHoldGuid, 1, full + 100, true, 0) == P.ActionChargeD2Guid &&
              branch.Decide(P.ActionChargeHoldGuid, 1, full + 200, false, 0) == 0, "coarse step over full");
        check(branch.Decide(P.ActionChargeHoldGuid, 2, full - 1, false, 0) == P.ActionChargeEarlyGuid &&
              branch.Decide(P.ActionChargeHoldGuid, 2, full, true, 0) == 0, "release and re-press");
        check(branch.Decide(P.ActionChargeHoldGuid, 3, 1, true, 0) == 0 &&
              branch.Decide(0, 4, full, false, 1) == 0, "interrupted charge or parry never queues an attack");
        check(P.ChargeHoldSpec.HitWindows.Length == 0 && !P.GetMoveFeelSpec(P.ActionChargeHoldGuid).UseWeaponCollider &&
              P.GetMoveFeelSpec(P.ActionChargeHoldGuid).SturdyWindow == null &&
              P.ChargeHoldSpec.FallbackRootDeltaZ == 0 && P.ChargeHoldSpec.InterruptActionFrame > P.ChargeFullFrame,
              "preparation has no damage, travel or armour");
        check(P.ChargeEarlySpec.HitWindows.Single().DamageCompoundingMod < P.DefaultChargeD2Spec.HitWindows.Single().DamageCompoundingMod &&
              P.DefaultChargeD2Spec.HitWindows.Single().KnockDown && !P.ChargeEarlySpec.HitWindows.Single().KnockDown,
              "full hit is stronger and knocks down");
        check(P.DefaultParrySpec.StaminaCost == 12 && P.DefaultParrySpec.HitWindows.Length == 0 &&
              P.DefaultParrySpec.StartupFrames == 6 && P.DefaultParrySpec.ActiveFrames == 12 &&
              !P.GetMoveFeelSpec(P.ActionParryGuid).UseWeaponCollider, "native window, no damage on gesture");
        check(P.ParrySuccessState == 1 && P.ParrySuccessBufferFrames >= 4 &&
              branch.Decide(P.ActionParryGuid, 5, P.FrameToRawFP(12), false, 0) == 0 &&
              branch.Decide(P.ActionParryGuid, 5, P.FrameToRawFP(18), true, 2) == 0,
              "neither waiting inside the window nor an unrelated state is a counter");
        check(branch.Decide(P.ActionParryGuid, 6, full, false, 0) == 0 &&
              branch.Decide(P.ActionJadeB2Guid, 7, full, false, 1) == 0, "whiff and unrelated action");
        check(branch.Decide(P.ActionParryGuid, 8, P.FrameToRawFP(10), false, 1) == P.ActionRiposteGuid &&
              branch.Decide(P.ActionParryGuid, 8, P.FrameToRawFP(11), false, 1) == 0 &&
              branch.Decide(P.ActionParryGuid, 9, P.FrameToRawFP(10), false, 1) == P.ActionRiposteGuid,
              "one counter per parry even under repeated hits");
        check(P.RiposteSpec.StaminaCost == 0 && P.RiposteSpec.FocusCost == 0 &&
              P.RiposteSpec.HitWindows.Single().DamageCompoundingMod > 0 && P.GetMoveFeelSpec(P.ActionRiposteGuid).UseWeaponCollider,
              "one damaging counter at no extra cost");
        check(P.DefaultChargeD2Spec.InterruptMoveFrame == 40 && P.DefaultChargeD2Spec.InterruptAllFrame == 40 &&
              P.ChargeEarlySpec.InterruptMoveFrame == 40 && P.ChargeEarlySpec.InterruptAllFrame == 40 &&
              P.DefaultChargeD2Spec.NextAttackStartFrame == 21 && P.DefaultChargeD2Spec.InterruptActionFrame == 27,
              "ChargeD2 and ChargeEarly shield full 40F recovery and keep NextAttack (F21) 6F before Dodge/Action cancel (F27)");
        check(P.ResolveActionCostType(false, P.ChargeEarlySpec.StaminaCost, P.ChargeEarlySpec.FocusCost) == P.ActionCostTypeUnspecified &&
              P.ResolveActionCostType(false, P.DefaultChargeD2Spec.StaminaCost, P.DefaultChargeD2Spec.FocusCost) == P.ActionCostTypeUnspecified &&
              P.ResolveActionCostType(false, P.RiposteSpec.StaminaCost, P.RiposteSpec.FocusCost) == P.ActionCostTypeUnspecified,
              "zero-cost charge release and riposte resolve ActionCostType.Unspecified");
        check(JadePoseBlend.FinishBeforeFade(P.DefaultChargeD2Spec) &&
              JadePoseBlend.FinishBeforeFade(P.ChargeEarlySpec) &&
              !JadePoseBlend.FinishBeforeFade(P.ChargeHoldSpec),
              "charge release finishes clip before grip return while ChargeHold retains bounded blend");
        foreach (long id in P.AllCustomActionGuids)
            check(P.TryGetClipIdForActionGuid(id, out var key) && key.Length > 0, "mapped action " + id);

        JadeMotionClip Sample(string key, int count) => new()
        {
            ClipId = key, FrameCount = count, BoneNames = new[] { "hips" },
            HipsLocalPosition = Enumerable.Range(0, count).Select(i => new Vec3(i, 0, 0)).ToArray(),
            BoneLocalRotations = Enumerable.Repeat(Quat.Identity, count).ToArray(),
            WeaponTrack = Enumerable.Range(0, count).Select(i =>
                new WeaponPose6DoF(new Vec3(i, 1, 0), Quat.Identity, Vec3.One, true)).ToArray(),
            Events = new[] { new JadeMotionEvent(1, JadeMotionEventKind.HitStart, 0, 1, "source") },
        };
        var clips = new Dictionary<string, JadeMotionClip>
        {
            [P.ClipJadeB2] = Sample(P.ClipJadeB2, 96), [P.ClipChargeD2] = Sample(P.ClipChargeD2, 62),
            [P.ClipQuickstepStrike] = Sample(P.ClipQuickstepStrike, 60), ["jade_parry"] = Sample("jade_parry", 92),
        };
        string root = Path.Combine(Path.GetTempPath(), "T190-" + Guid.NewGuid().ToString("N"));
        JadeCombatClips.Prepare(clips, root, null, _ => { });
        check(!clips.ContainsKey(P.ClipParry) && !clips.ContainsKey("jade_parry"), "legacy spin cannot become DB4");
        var hold = clips[P.ClipChargeHold];
        var releaseClip = clips[P.ClipChargeD2];
        var counter = clips[P.ClipRiposte];
        foreach (var c in new[] { hold, releaseClip, counter }) JadeMotionFormat.Validate(c);
        check(hold.RootPosition.All(p => p == Vec3.Zero) && hold.Events.Length == 0 &&
              hold.WeaponTrack[P.ChargeFullFrame] == releaseClip.WeaponTrack[0] &&
              hold.HipsLocalPosition[P.ChargeFullFrame] == releaseClip.HipsLocalPosition[0], "stationary apex handoff");
        check(releaseClip.FrameCount == 40 && releaseClip.WeaponTrack[7].LocalPosition.X == 29 &&
              counter.FrameCount == 54 && counter.WeaponTrack[8].LocalPosition.X == 14 &&
              counter.Events.Length == 0 && releaseClip.Events.Length == 0, "contacts use the new cuts, no old cues");
        var low = new WeaponPose6DoF(new Vec3(0, 0.6f, 1), new Quat(0.7071068f, 0, 0, 0.7071068f), Vec3.One, true);
        var raised = JadeCombatClips.ClearFloor(low);
        check(Math.Abs(raised.LocalPosition.Y - 1.44 * raised.LocalScale.Z - 0.04) < 0.001 &&
              Math.Abs(raised.LocalPosition.Y + 1.44 * raised.LocalScale.Z - 2.04) < 0.001 &&
              JadeCombatClips.ClearFloor(hold.WeaponTrack[0]) == hold.WeaponTrack[0],
              "only the underground end retracts, preserving the striking end and horizontal poses");
        clips[P.ClipParry] = Sample(P.ClipParry, 84);
        JadeCombatClips.Prepare(clips, root, null, _ => { });
        check(clips[P.ClipParry].FrameCount == 84 && !clips.ContainsKey(P.ClipChargeD2) && !clips.ContainsKey(P.ClipChargeHold),
              "valid gesture is independent of incompatible charge assets");

        // ChargeD2 crouch-to-standing recovery blend: preserves apex handoff + active slam (relF0..19)
        // and rises smoothly from MK11 crouch (hipY=0.340m) to B2 standing idle (hipY=0.855m) over relF20..39.
        Quat standingRot = new Quat(0f, MathF.Sin(0.35f), 0f, MathF.Cos(0.35f)).Normalized();
        var standingPose = new WeaponPose6DoF(new Vec3(0.18f, 1.05f, 0.22f), standingRot, new Vec3(1f, 1f, 0.85f), true);
        var crouchClip = new JadeMotionClip
        {
            ClipId = P.ClipChargeD2,
            FrameCount = 62,
            BoneNames = new[] { "hips" },
            HipsLocalPosition = Enumerable.Range(0, 62).Select(i => new Vec3(0f, i < 29 ? 0.90f : 0.340f, 0f)).ToArray(),
            BoneLocalRotations = Enumerable.Repeat(Quat.Identity, 62).ToArray(),
            WeaponTrack = Enumerable.Range(0, 62).Select(_ =>
                new WeaponPose6DoF(new Vec3(0f, 0.259f, 0.4f), Quat.Identity, Vec3.One, true)).ToArray(),
        };
        var standingRef = new JadeMotionClip
        {
            ClipId = P.ClipJadeB2,
            FrameCount = 96,
            BoneNames = new[] { "hips" },
            HipsLocalPosition = Enumerable.Repeat(new Vec3(0f, 0.855f, 0f), 96).ToArray(),
            BoneLocalRotations = Enumerable.Repeat(standingRot, 96).ToArray(),
            WeaponTrack = Enumerable.Repeat(standingPose, 96).ToArray(),
        };
        var standClips = new Dictionary<string, JadeMotionClip>
        {
            [P.ClipJadeB2] = standingRef,
            [P.ClipChargeD2] = crouchClip,
            [P.ClipQuickstepStrike] = Sample(P.ClipQuickstepStrike, 60),
        };
        JadeCombatClips.Prepare(standClips, root, null, _ => { });
        var rose = standClips[P.ClipChargeD2];
        JadeMotionFormat.Validate(rose);
        bool monotonicRise = true;
        for (int i = 20; i < 40; ++i)
            if (rose.HipsLocalPosition[i].Y < rose.HipsLocalPosition[i - 1].Y - 1e-5f) monotonicRise = false;
        float dotEnd = MathF.Abs(rose.BoneLocalRotations[39].X * standingRot.X + rose.BoneLocalRotations[39].Y * standingRot.Y +
            rose.BoneLocalRotations[39].Z * standingRot.Z + rose.BoneLocalRotations[39].W * standingRot.W);
        check(MathF.Abs(rose.HipsLocalPosition[0].Y - 0.90f) < 1e-5f &&
              MathF.Abs(rose.HipsLocalPosition[19].Y - 0.340f) < 1e-5f &&
              monotonicRise &&
              MathF.Abs(rose.HipsLocalPosition[39].Y - 0.855f) < 1e-4f &&
              MathF.Abs(rose.WeaponTrack[39].LocalPosition.Y - standingPose.LocalPosition.Y) < 1e-4f &&
              dotEnd > 0.9999f,
              "ChargeD2 smoothly rises from MK11 crouch to B2 standing neutral across relF20..39 while preserving relF0..19");

        // InGripRecovery + AdvanceRelease displays full standing frame 39 before starting GripRelease fade
        check(JadePoseBlend.InGripRecovery(rose, P.DefaultChargeD2Spec, 30f / 60f) &&
              JadePoseBlend.InGripRecovery(rose, P.ChargeEarlySpec, 30f / 60f),
              "ChargeD2 and ChargeEarly enter grip recovery from F30");
        var d2Blend = new JadePoseBlend();
        d2Blend.BeginRelease(WeaponPose6DoF.Hidden, 1f, JadePoseBlend.GripRelease);
        float d2Time = 30f / 60f;
        bool d2Full = true;
        for (int n = 0; n < 60 && d2Time < rose.DurationSeconds; ++n)
        {
            float prev = d2Time;
            d2Full &= d2Blend.AdvanceRelease(1f / 60f, rose, P.DefaultChargeD2Spec, ref d2Time) == 1f && d2Time > prev;
        }
        float d2Fade = d2Blend.AdvanceRelease(1f / 60f, rose, P.DefaultChargeD2Spec, ref d2Time);
        for (int n = 0; n < 60; ++n) d2Fade = d2Blend.AdvanceRelease(1f / 60f, rose, P.DefaultChargeD2Spec, ref d2Time);
        check(d2Full && d2Time == rose.DurationSeconds && d2Fade == 0f,
              "ChargeD2 finishes displaying its standing frame before fading smoothly to native idle");
    }
}
