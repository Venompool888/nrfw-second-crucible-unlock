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
              P.DefaultParrySpec.StartupFrames == 6 && P.DefaultParrySpec.ActiveFrames == 22 &&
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
    }
}
