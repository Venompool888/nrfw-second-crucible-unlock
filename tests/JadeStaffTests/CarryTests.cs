#nullable enable
using System;
using System.Numerics;
using NRFWJadeStaff;

internal static class CarryTests
{
    private const float Upper = 0.390f, Lower = 0.385f;
    private static readonly Vector3 Left = new(-0.166f, 1.46f, 0.02f);
    private static readonly Vector3 Right = new(0.166f, 1.46f, 0.02f);

    // Reconstruct both hands from the actual joint rotations (mirrored local X axes).
    private static Vector3 Hand(Vector3 shoulder, JadeCarryArm arm, int side) =>
        shoulder + side * (Upper * Vector3.Transform(Vector3.UnitX, arm.Upper)
                         + Lower * Vector3.Transform(Vector3.UnitX, arm.Forearm)
                         + Vector3.Transform(new Vector3(0.1223f, 0.0225f, -0.0176f), arm.Hand));

    private static Vector3 Axis(WeaponPose6DoF staff)
    {
        var q = staff.LocalRotation;
        return Vector3.Transform(Vector3.UnitZ, new Quaternion(q.X, q.Y, q.Z, q.W));
    }

    internal static void Run(Action<bool, string> check)
    {
        JadeCarryPose Sample(float speed, float split)
        {
            var motion = new JadeCarryMotion();
            motion.Advance(1 / 60f, speed, split);
            check(motion.TrySample(Left, Right, Upper, Lower, out var pose), "carry sample " + speed);
            return pose;
        }
        var idle = Sample(0, 0);
        var walk = Sample(1.9f, 0);
        var run = Sample(6, 0);
        check(Axis(idle.Staff).Y < Axis(walk.Staff).Y && Axis(walk.Staff).Y < Axis(run.Staff).Y,
            "carry gradually flattens the staff as speed increases");
        check(Hand(Left, run.Left, -1).Z < Hand(Left, walk.Left, -1).Z &&
              Hand(Left, walk.Left, -1).Z < Hand(Left, idle.Left, -1).Z, "guard draws closer on the run");
        check(idle == Sample(0, -0.8f), "idle ignores staggered feet");
        check(Sample(2, -0.6f) != Sample(2, 0.6f), "walking follows native foot phase");
        check(Sample(6, -0.8f) != Sample(6, 0.8f), "running follows native foot phase");

        foreach (int hz in new[] { 30, 60, 120 })
        {
            var motion = new JadeCarryMotion();
            bool all = true, raised = true, full = true, rear = true, contact = true, smooth = true, wrists = true;
            Vector3 last = default;
            for (int i = 0; i <= hz * 10; i++)
            {
                float t = i / (float)hz;
                float speed = Math.Clamp(6 - 1.6f * MathF.Abs(5 - t), 0, 6);
                float step = MathF.Sin(8 * t) * speed / 6;
                var shoulders = new Vector3(0.04f * step, -0.12f * speed / 6, 0.245f * speed / 6);
                var left = Left + shoulders - Vector3.UnitZ * step * 0.11f;
                var right = Right + shoulders + Vector3.UnitZ * step * 0.11f;
                motion.Advance(1f / hz, speed, step);
                if (!motion.TrySample(left, right, Upper, Lower, out var pose)) { all = false; continue; }
                var guard = Hand(left, pose.Left, -1);
                wrists &= MathF.Abs(Quaternion.Dot(pose.Left.Hand, pose.Left.Forearm)) > 0.866f &&
                          MathF.Abs(Quaternion.Dot(pose.Right.Hand, pose.Right.Forearm)) > 0.866f;
                raised &= guard.Y > left.Y - 0.1f && guard.Z > left.Z + 0.3f &&
                    Vector3.Transform(-Vector3.UnitX, pose.Left.Hand).Y > 0.5f;
                var staff = pose.Staff;
                full &= staff.Visible && staff.LocalScale == Vec3.One && Math.Abs(staff.LocalRotation.LengthSquared - 1) < 1e-5f;
                var center = new Vector3(staff.LocalPosition.X, staff.LocalPosition.Y, staff.LocalPosition.Z);
                var axis = Axis(staff);
                var tip = center + 1.44f * axis;
                var top = center - 1.44f * axis;
                rear &= tip.Z < -0.04f && top.Z < -0.25f && tip.Y > 0.07f && tip.X > 0.5f && top.X < -0.5f;
                contact &= Vector3.Distance(center + JadeCarryMotion.Grip * axis, Hand(right, pose.Right, 1)) < 0.0001f;
                if (i > 0) smooth &= Vector3.Distance(top, last) * hz < 3;
                last = top;
            }
            check(all, $"carry valid across acceleration, lean and stop at {hz} Hz");
            check(raised, $"carry left palm stays raised at {hz} Hz");
            check(wrists, $"carry shares hand roll with forearm, wrist flexion within 60 degrees at {hz} Hz");
            check(full, $"carry never folds or hides at {hz} Hz");
            check(rear, $"carry entire shaft behind and clear of floor at {hz} Hz");
            check(contact, $"carry reconstructed right palm grips shaft at {hz} Hz");
            check(smooth, $"carry tip continuity at {hz} Hz");
        }

        var clock = new JadeCarryMotion();
        clock.Advance(1 / 60f, 6, 0.8f);
        check(clock.TrySample(Left, new(0.11f, 1.28f, 0.55f), Upper, Lower, out var lean) &&
              lean.Staff.LocalPosition.Z + 1.44f * Axis(lean.Staff).Z < -0.05f,
            "hard forward lean adjusts the diagonal instead of dropping carry");
        clock = default;
        clock.Advance(0, 0, 0);
        clock.TrySample(Left, Right, Upper, Lower, out var rest);
        clock.Advance(0, 6, 1);
        check(clock.TrySample(Left, Right, Upper, Lower, out var paused) && paused == rest, "pause freezes carry");
        clock.Advance(0.1f, 0, 0);
        check(clock.TrySample(Left, Right, Upper, Lower, out var breathing) && breathing != rest, "idle breath");
        clock.Advance(float.NaN, float.PositiveInfinity, float.NaN);
        check(clock.TrySample(Left, Right, Upper, Lower, out _), "invalid speed or time cannot poison next frame");
        check(!clock.TrySample(Left, Right, -Upper, Lower, out _), "reject reversed right limb");
        check(!clock.TrySample(Left, Right, Upper, 0, out _), "reject incomplete forearm");
        check(!clock.TrySample(new(float.NaN, 0, 0), Right, Upper, Lower, out _), "reject invalid joint");
    }
}
