#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using NRFWJadeStaff;

internal static class SpinRecoveryTests
{
    private static Vector3 V(Vec3 v) => new(v.X, v.Y, v.Z);
    private static Quaternion Q(Quat q) => new(q.X, q.Y, q.Z, q.W);

    private static float GripGap(WeaponPose6DoF staff, Vector3 palm)
    {
        var axis = Vector3.Transform(Vector3.UnitZ, Q(staff.LocalRotation));
        var offset = palm - V(staff.LocalPosition);
        float half = 1.44f * staff.LocalScale.Z;
        return (offset - Math.Clamp(Vector3.Dot(axis, offset), -half, half) * axis).Length();
    }

    internal static void CheckReturn(Action<bool, string> check)
    {
        CheckNativeTargets(check);
        // A rolling wrist must not sweep a second arc through the two-hand catch.
        var grip = new WeaponPose6DoF(new Vec3(0, 0, .42f), Quat.Identity, Vec3.One, true);
        foreach (int hz in new[] { 30, 60, 80, 120, 165 })
        {
            var blend = new JadePoseBlend();
            blend.BeginRelease(grip, 1, JadePoseBlend.GripRelease);
            float right = 0, left = 0;
            var pose = grip;
            for (int i = 0; i <= hz; i++)
            {
                float w = blend.ReleaseWeight(i == 0 ? 0 : 1f / hz);
                float x = (1 - w) * .15f;
                var wrist = Quaternion.CreateFromAxisAngle(Vector3.UnitX, w * 2.95f);
                var centre = new Vector3(x, 0, 0) + Vector3.Transform(V(grip.LocalPosition), wrist);
                var socket = grip with { LocalPosition = new Vec3(centre.X, centre.Y, centre.Z),
                    LocalRotation = new Quat(wrist.X, wrist.Y, wrist.Z, wrist.W) };
                var guard = new JadeGuardTarget(Quat.Identity, new Vec3(x, 0, 0), new Vec3(x, .44f * w * (1 - w), .6f));
                pose = blend.ReturnToGrip(socket, grip, w, guard);
                right = MathF.Max(right, GripGap(pose, V(guard.Palm)));
                left = MathF.Max(left, GripGap(pose, V(guard.Support)));
                if (w == 0) break;
            }
            check(right < .001f && left < .02f && blend.PeakGripDegrees < 420f / hz &&
                pose.LocalPosition == new Vec3(.15f, 0, .42f) && pose.LocalRotation == Quat.Identity,
                $"Spin stop keeps both hands on the shaft until the actual native pose at {hz} Hz");

            // The hand mount may be updated after the graph. Model a delayed
            // position and a change of the native target while already releasing.
            blend.BeginRelease(grip, 1, JadePoseBlend.GripRelease);
            float trackingError = 0;
            for (int i = 0; i <= hz; ++i)
            {
                float w = blend.ReleaseWeight(i == 0 ? 0 : 1f / hz);
                float angle = w > .7f ? 0 : .64f;
                var q = Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);
                var rotation = new Quat(q.X, q.Y, q.Z, q.W);
                var p = Vector3.Transform(V(grip.LocalPosition), q);
                var socket = grip with { LocalRotation = rotation,
                    LocalPosition = new Vec3(.10f * w, p.Y, p.Z) };
                var support = new Vec3(0, 0, .6f);
                pose = blend.ReturnToGrip(socket, grip, w, new JadeGuardTarget(rotation, Vec3.Zero, support));
                trackingError = MathF.Max(trackingError, GripGap(pose, Vector3.Zero));
                if (w == 0) break;
            }
            check(trackingError < .001f, $"Spin stop ignores stale mount translations at {hz} Hz");
            check(blend.PeakGripDegrees < 900f / hz && MathF.Abs(Q(pose.LocalRotation).X - MathF.Sin(.32f)) < .001f,
                $"Spin stop follows a new native target without a single-frame turn at {hz} Hz");
        }
    }

    private static void CheckNativeTargets(Action<bool, string> check)
    {
        var blend = new JadePoseBlend();
        var turn = new Quat(0, .6f, 0, .8f);
        check(!JadePoseBlend.JointWasReset(Quat.Identity, Quat.Identity) &&
            !JadePoseBlend.JointWasReset(turn, new Quat(0, -.6f, 0, -.8f)) &&
            JadePoseBlend.JointWasReset(turn, Quat.Identity),
            "A rotated arm needs a rewrite even if the pelvis is unchanged, equivalent quaternions do not");
        var rest = new JadeWristPose(new Vec3(.12f, 0, 0), turn);
        blend.DisplayedWrist = new JadeWristPose(Vec3.Zero, Quat.Identity);
        check(blend.MountRotation(Quat.Identity, Vec3.Zero, rest) == turn &&
            blend.MountRotation(Quat.Identity, rest.Palm, rest) == Quat.Identity &&
            blend.MountRotation(Quat.Identity, new Vec3(-.12f, 0, 0), rest) == Quat.Identity &&
            blend.StaleMounts == 1, "Only a mount still at the prior palm follows the wrist delta");

        foreach (int hz in new[] { 30, 60, 80, 120, 165 })
        {
            float dt = 1f / hz;
            blend.BeginRelease(WeaponPose6DoF.Hidden, 1, JadePoseBlend.GripRelease);
            float w = 1, from = 1;
            for (int i = 1; i < .28f * hz; ++i)
            {
                blend.ObserveNative(Vec3.Zero, Quat.Identity, Quat.Identity, w, dt);
                float next = blend.ReleaseWeight(dt);
                from *= 1 - JadePoseBlend.ReturnFraction(w, next);
                w = next;
            }
            check(MathF.Abs(w - from) < .0001f && !blend.LateChange,
                $"Steady return keeps the authored curve at {hz} Hz");
            blend.ObserveNative(new Vec3(0, .2f, 0), Quat.Identity, Quat.Identity, w, dt);
            float first = blend.ReleaseWeight(dt);
            check(blend.LateChange && first > .6f * w && first < w,
                $"Late stance change remains continuous at {hz} Hz");
            for (int i = 0; i < MathF.Ceiling(.1f * hz); ++i)
            {
                blend.ObserveNative(Vec3.Zero, Quat.Identity, Quat.Identity, first, dt);
                first = blend.ReleaseWeight(dt);
            }
            check(first == 0, $"A moving native target cannot extend recovery twice at {hz} Hz");
            blend.BeginRelease(WeaponPose6DoF.Hidden, 1, JadePoseBlend.ActionCancelRelease);
            check(!blend.LateChange && blend.DisplayedWrist == null && blend.StaleMounts == 0 &&
                blend.ReleaseWeight(JadePoseBlend.ActionCancelRelease) == 0,
                $"An active cancel drops all Spin tracking at {hz} Hz");
            foreach (int angle in new[] { 19, 120, 179 })
            {
                var grip = new WeaponPose6DoF(new Vec3(0, 0, .42f), Quat.Identity, Vec3.One, true);
                blend.BeginRelease(grip, 1, JadePoseBlend.GripRelease);
                float half = angle * MathF.PI / 360;
                var destination = new Quat(0, MathF.Sin(half), 0, MathF.Cos(half));
                w = 1;
                int frame = 0;
                for (; frame <= hz && w > 0; ++frame)
                {
                    var q = frame * dt >= .27f ? destination : Quat.Identity;
                    blend.ObserveNative(Vec3.Zero, Quat.Identity, q, w, dt);
                    w = blend.ReleaseWeight(frame == 0 ? 0 : dt);
                    if (w > 0)
                        blend.ReturnToGrip(grip, grip, w, new JadeGuardTarget(q, Vec3.Zero, Vec3.Zero));
                }
                float peak = MathF.Max(blend.PeakGripDegrees, blend.HandoffDegrees(destination));
                check(peak < 950f / hz && w == 0 && frame <= .6f * hz + 2,
                    $"Late {angle} degree mount change includes the real final handoff at {hz} Hz");
            }
        }
    }

    internal static void CheckClock(JadeMotionClip spin, Action<bool, string> check)
    {
        int plant = spin.StudioTiming!.NextAttackStartFrame;
        int total = spin.StudioTiming.TotalFrames;
        // The recorded 1.10 multiplier advances the recovery by 1.54 keys per tick.
        // A one-key interpolation cap skips 0.54 keys on every tick boundary.
        foreach (int hz in new[] { 30, 60, 80, 120, 165 })
        {
            var blend = new JadePoseBlend();
            float last = 0, worst = 0;
            for (int i = 0; i < hz / 4; i++)
            {
                float t = 60f * i / hz;
                int tick = (int)t;
                float pose = 60 * blend.SampleTime(tick, (plant + 1 + 1.54f * tick) / 60, t - tick, spin);
                if (i > 0) worst = MathF.Max(worst, pose - last);
                last = pose;
            }
            check(worst <= 1.54f * 60 / hz + .001f, $"Spin stop interpolates every recovery sample at {hz} Hz");
        }
        float time = spin.DurationSeconds;
        var release = new JadePoseBlend();
        release.BeginRelease(spin.WeaponTrack[^1], 1, JadePoseBlend.GripRelease);
        check(release.CanResumeSpin(spin, false, (total - 6f) / 60, (total - 3f) / 60) &&
            !release.CanResumeSpin(spin, true, (total - 6f) / 60, (total - 3f) / 60) &&
            !release.CanResumeSpin(spin, false, (total - 6f) / 60, 0),
            "A one-tick empty layer near the Spin tail resumes only the original Spin execution");
        check(release.AdvanceRelease(.35f, spin, ref time) > .9f, "Spin stop cannot spend the entire handoff on a render hitch");
        time = (plant - 4f) / 60f;
        release.BeginRelease(spin.WeaponTrack[plant - 4], 1, JadePoseBlend.IdleRelease);
        float early = release.AdvanceRelease(.4f, spin, ref time);
        check(early > .8f && early < 1 && release.AdvanceRelease(1 / 60f, spin, ref time) < early,
            "Spin stop does not snap or revive when an early release straddles the plant");
        var stalled = new JadePoseBlend();
        stalled.SampleTime(1, (plant - 1f) / 60f, 1, spin);
        float resumed = stalled.SampleTime(17, (total - 4f) / 60f, 1, spin);
        check(resumed > plant / 60f && resumed <= plant / 60f + 4f / 60f + 1e-5f,
            "Spin stop does not skip the recovery when predicted time advances across a stall");
    }

    // Replay the actual imported clip between the last hit and the native handoff.
    // Compose the hierarchy independently of the importer, including non-animated holders.
    internal static void Replay(JadeMotionClip spin, string folder, Action<bool, string> check)
    {
        using var doc = JadeStudioCombo.Read(Path.Combine(folder, "bindings.json"));
        var bones = doc.RootElement.GetProperty("bones").EnumerateArray().ToDictionary(b => b.GetProperty("name").GetString()!);
        int first = spin.StudioTiming!.NextAttackStartFrame;
        var rotations = new Quat[spin.BoneNames.Length];
        var hip = Vec3.Zero;

        Vector3 Point(string name, Vector3 p = default)
        {
            int remaining = bones.Count;
            while (name != spin.BoneNames[0])
            {
                if (--remaining < 0) throw new InvalidDataException("Cycle in Studio bind hierarchy");
                var node = bones[name];
                int j = Array.IndexOf(spin.BoneNames, name);
                var q = j < 0 ? JadeStudioCombo.Rotation(node.GetProperty("rotation").Deserialize<float[]>()!, 0) : rotations[j];
                p = V(JadeStudioCombo.Position(node.GetProperty("position").Deserialize<float[]>()!, 0)) + Vector3.Transform(p, Q(q));
                name = node.GetProperty("parent").GetString()!;
            }
            return V(hip) + Vector3.Transform(p, Q(rotations[0]));
        }

        Vector3 lastHead = default, lastPalm = default;
        float maxStep = 0, maxHand = 0, maxGap = 0, lowest = float.MaxValue, leftGap = 0;
        // Include fractional samples, since linearly interpolating a rigid track can still lose the hand.
        for (int i = 0; i <= 2 * (spin.FrameCount - first - 1); ++i)
        {
            spin.Sample((first + i * .5f) / spin.FrameRate, rotations, out hip, out _, out _, out var staff);
            var head = Point("headC1_base1_JNT");
            var palm = Point("armR1_mainJoint3_JNT", new Vector3(.1223f, .0225f, -.0176f));
            var axis = Vector3.Transform(Vector3.UnitZ, Q(staff.LocalRotation));
            maxGap = MathF.Max(maxGap, GripGap(staff, palm));
            if (i >= 6) lowest = MathF.Min(lowest, staff.LocalPosition.Y - 1.44f * MathF.Abs(axis.Y));
            if (i % 2 != 0) continue;
            if (i != 0)
            {
                maxStep = MathF.Max(maxStep, Vector3.Distance(lastHead, head));
                maxHand = MathF.Max(maxHand, Vector3.Distance(lastPalm, palm));
            }
            lastHead = head;
            lastPalm = palm;
            leftGap = GripGap(staff, Point("armL1_hand_weapon_socket"));
        }
        Console.WriteLine($"Spin stop: peak step head={maxStep:F3}m palm={maxHand:F3}m gap={maxGap:F3}m end left={leftGap:F3}m clearance={lowest:F3}m");
        check(maxStep < .10f && maxHand < .16f, "Spin stop distributes the rise over the whole recovery");
        check(maxGap < .015f && leftGap < .02f, "Spin stop retains the right grip and catches with both palms");
        check(lowest >= -.005f, "Spin stop lifts the whole staff out of the plant without digging into the floor");
    }
}
