#nullable enable
using System;
using System.Numerics;

namespace NRFWJadeStaff
{
    // Root-space rotations. The native graph keeps the pelvis, legs and foot contacts.
    internal readonly record struct JadeCarryArm(Quaternion Upper, Quaternion Forearm, Quaternion Hand)
    {
        // Share pronation with the forearm. Rolling about local X keeps the wrist and grip fixed.
        internal JadeCarryArm AimHand(Quaternion hand)
        {
            var delta = Quaternion.Conjugate(Forearm) * hand;
            var twist = Quaternion.Normalize(new Quaternion(delta.X, 0, 0, delta.W));
            var roll = Quaternion.Slerp(Quaternion.Identity, twist, 0.55f);
            return this with { Forearm = Forearm * roll, Hand = hand };
        }

        internal bool IsFinite => float.IsFinite(Upper.LengthSquared() + Forearm.LengthSquared() + Hand.LengthSquared());
    }
    internal readonly record struct JadeCarryPose(JadeCarryArm Left, JadeCarryArm Right, WeaponPose6DoF Staff);
    internal readonly record struct JadeCarryTorso(Quaternion Waist, Quaternion Ribs, Quaternion Chest,
        Quaternion LeftCollar, Quaternion RightCollar, Quaternion Neck, Quaternion Nape, Quaternion Head);

    internal struct JadeCarryMotion
    {
        // Cerim's right fist in wrist-local Unity coordinates. The mesh runs along its local +Z.
        internal static readonly Vector3 Palm = new(0.1223f, 0.0225f, -0.0176f);
        internal const float Grip = 0.52f;
        private float _breath, _speed, _stride;
        private bool _started;

        private static float Ease(float t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        internal void Advance(float dt, float speed, float footSeparation)
        {
            // Follow the signed split of the *rendered* feet, including backsteps, pauses and turns.
            // A free-running walk clock drifts out of phase with the actual footfalls.
            dt = float.IsFinite(dt) ? Math.Clamp(dt, 0, 0.1f) : 0;
            speed = float.IsFinite(speed) ? Math.Clamp(speed, 0, 10) : 0;
            float stride = float.IsFinite(footSeparation) ? Math.Clamp(footSeparation / 0.82f, -1, 1) : 0;
            _speed += (speed - _speed) * (_started ? 1 - MathF.Exp(-11 * dt) : 1);
            _stride += (stride - _stride) * (_started ? 1 - MathF.Exp(-26 * dt) : 1);
            _breath = (_breath + dt * (2 * MathF.PI / 3.8f)) % (2 * MathF.PI);
            _started = true;
        }

        private (float Walk, float Run, float Step, float Breath) Gait()
        {
            float walk = Ease((_speed - 0.08f) / 1.55f);
            float run = Ease((_speed - 2.3f) / 3.2f);
            return (walk, run, walk * _stride, MathF.Sin(_breath) * (1 - 0.75f * walk));
        }

        internal JadeCarryTorso Torso(float waistOffsetX, Vector3 lengths)
        {
            var (walk, run, step, breath) = Gait();
            float lean = 0.028f + 0.085f * walk + 0.205f * run + 0.009f * breath;
            float turn = 0.32f - 0.12f * walk - 0.07f * run - (0.075f + 0.04f * run) * step;

            // The pelvis owns the first segment. Distribute its lateral offset over the next
            // three segments so the neck stays over the hips, with less correction at the chest.
            // X * Z * Y keeps each segment's lateral projection independent of pitch and yaw.
            float slope = Math.Clamp(waistOffsetX / Vector3.Dot(lengths, new(1.4f, 1.2f, 0.8f)), -0.2f, 0.2f);
            Quaternion Segment(float pitch, float share, float twist) =>
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch + lean) *
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Asin(share * slope)) *
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, twist * turn);

            // Keep the shoulder line level while the chest turns. The right clavicle's local
            // axes are inverted on playerRig. The head looks ahead as the runner leans forward.
            var collar = Quaternion.CreateFromYawPitchRoll(turn, lean, 0.018f * step);
            return new(Segment(-0.20f, 1.4f, 0.35f), Segment(-0.11f, 1.2f, 0.7f), Segment(0.23f, 0.8f, 1),
                collar, collar * Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
                Quaternion.CreateFromYawPitchRoll(0.4f * turn, 0.46f + 0.6f * lean, 0),
                Quaternion.CreateFromYawPitchRoll(0.2f * turn, 0.32f + 0.35f * lean, 0),
                Quaternion.CreateFromYawPitchRoll(0.06f * turn, 0.04f + 0.18f * lean, 0));
        }

        internal bool TrySample(Vector3 leftShoulder, Vector3 rightShoulder, float upper, float lower,
            out JadeCarryPose pose)
        {
            pose = default;
            if (!(upper is > 0.2f and < 0.6f && lower is > 0.2f and < 0.6f) ||
                !(leftShoulder.LengthSquared() < 6 && rightShoulder.LengthSquared() < 6))
                return false;

            var (walk, run, step, breath) = Gait();

            // Keep the elbow down and the palm close, even when a full step turns the shoulder.
            var guard = leftShoulder + new Vector3(-0.081f - 0.009f * step,
                -0.052f + 0.009f * breath + 0.012f * step,
                0.382f - 0.028f * walk - 0.034f * run - 0.021f * step);
            var left = Solve(leftShoulder, guard, new(-0.36f - 0.06f * run, -1, -0.15f),
                upper, lower, -1, out _, out _);
            Vector3 fingers = Vector3.Normalize(new(-0.08f, 0.95f, 0.35f - 0.05f * run));
            left = left.AimHand(Frame(-fingers, new(-0.28f, 0.65f, -0.82f)));

            // Pin the trailing wrist behind the pelvis even as the native torso leans or twists.
            var trail = new Vector3(0.315f + 0.025f * walk + 0.085f * run + 0.018f * step,
                rightShoulder.Y - 0.55f + 0.065f * walk + 0.145f * run + 0.01f * breath - 0.025f * step,
                -0.38f - 0.02f * walk - 0.065f * run + (0.026f + 0.02f * run) * step);
            var right = Solve(rightShoulder, trail, new(0.60f, -0.22f, -0.90f),
                upper, lower, 1, out var wrist, out var forearm);

            // Long end over the opposite shoulder, short end outside the right leg. Keep even
            // the short end aft. Flatten the diagonal on the run without telescoping the shaft.
            float down = 0.58f - 0.06f * walk - 0.18f * run + 0.022f * step + 0.01f * breath;
            float forward = 0.14f + 0.045f * walk + 0.095f * run + 0.015f * step;
            // At the reach limit it is the solved wrist, not the target, that bounds clearance.
            down = MathF.Min(down, MathF.Max(0, wrist.Y - 0.23f));
            forward = MathF.Min(forward, MathF.Max(0, -0.74f * wrist.Z));
            var axis = Vector3.Normalize(new Vector3(0.81f, -down, forward));
            var handX = Vector3.Normalize(forearm - axis * Vector3.Dot(axis, forearm));
            var hand = Frame(handX, Vector3.Cross(axis, handX));
            right = right.AimHand(hand);
            var grip = wrist + Vector3.Transform(Palm, hand);
            var center = grip - Grip * axis;
            if (!(center.Z + 1.44f * axis.Z < 0 && center.Y - 1.44f * MathF.Abs(axis.Y) > 0) ||
                !left.IsFinite || !right.IsFinite)
                return false;
            // Minimal rotation from the mesh axis keeps the roll close to the combo opening.
            var q = Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitZ, axis), 1 + axis.Z));
            pose = new(left, right, new WeaponPose6DoF(
                new Vec3(center.X, center.Y, center.Z), new Quat(q.X, q.Y, q.Z, q.W), Vec3.One, true));
            return true;
        }

        // The two Cerim chains extend along opposite local X axes. Pick the elbow on its
        // anatomical side of the shoulder-to-wrist line and keep a small bend at full reach.
        private static JadeCarryArm Solve(Vector3 shoulder, Vector3 target, Vector3 pole, float upper,
            float lower, int side, out Vector3 wrist, out Vector3 forearm)
        {
            var delta = target - shoulder;
            var dir = Vector3.Normalize(delta);
            float d = Math.Clamp(delta.Length(), MathF.Abs(upper - lower) + 0.01f, (upper + lower) * 0.985f);
            float along = (upper * upper + d * d - lower * lower) / (2 * d);
            var bend = Vector3.Normalize(pole - dir * Vector3.Dot(dir, pole));
            var elbow = along * dir + MathF.Sqrt(MathF.Max(0, upper * upper - along * along)) * bend;
            wrist = shoulder + d * dir;
            forearm = Vector3.Normalize(d * dir - elbow);
            var hinge = Vector3.Normalize(Vector3.Cross(elbow, forearm));
            return new(Frame(side * Vector3.Normalize(elbow), hinge), Frame(side * forearm, hinge), Quaternion.Identity);
        }

        private static Quaternion Frame(Vector3 x, Vector3 up)
        {
            var z = Vector3.Normalize(Vector3.Cross(x, up));
            var y = Vector3.Cross(z, x);
            return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
                x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
        }
    }
}
