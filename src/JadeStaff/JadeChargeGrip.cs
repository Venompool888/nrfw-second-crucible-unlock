#nullable enable
using System;
using P = NRFWJadeStaff.JadeStaffPolicy;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace NRFWJadeStaff
{
    // Render-only. Keep the body and prop on the same action clock. The
    // original track still owns the entire (possibly live-edited) contact.
    internal readonly struct JadeChargeGrip
    {
        private const float Lift = 12f, Catch = 2f, FirstContact = 7f;
        // Include both rounded boundaries. FrameToRawFP quantizes to seconds
        // in units of 1/65536, which need not map to an integer render key.
        private const float FrameEpsilon = P.TargetFramerate / (float)P.RawFpOne;
        private const int TurnStart = 13, TurnEnd = 23;
        private const float SharpTurn = .81915f; // cos(70 degrees / 2)
        private readonly float _frames, _lead, _lever;
        private readonly V _radial;
        private readonly float _forward, _extended, _shoulder, _level;
        private readonly int _rearAnkle, _frontHip, _frontKnee;
        internal bool Active => _frames > 0;
        internal Quat? Apex { get; }

        private static V Position(Vec3 p) => new(p.X, p.Y, p.Z);
        private static Q Rotation(Quat q) => new(q.X, q.Y, q.Z, q.W);
        private static V Axis(Quat q) => V.Transform(V.UnitZ, Rotation(q));
        internal static bool IsRelease(long action) => action is P.ActionChargeEarlyGuid or P.ActionChargeD2Guid;

        private JadeChargeGrip(float frames, float lead, WeaponPose6DoF source, Vec3 palm,
            Quat? apex = null, string[]? stance = null, bool withdraw = false)
        {
            Apex = apex;
            _rearAnkle = stance == null ? -1 : Array.IndexOf(stance, "legR1_mainJoint3_JNT");
            _frontHip = stance == null || !withdraw ? -1 : Array.IndexOf(stance, "legL1_mainJoint1_JNT");
            _frontKnee = stance == null || !withdraw ? -1 : Array.IndexOf(stance, "legL1_mainJoint2_JNT");
            _frames = frames;
            _lead = lead;
            var offset = Position(source.LocalPosition) - Position(palm);
            var axis = Axis(source.LocalRotation);
            _lever = V.Dot(offset, axis);
            _radial = offset - _lever * axis;
            // Forward low cuts need space for the turn. The 254F light can
            // already be at full extension when its last render was late.
            float low = apex.HasValue ? lead / FirstContact : 0;
            _forward = low * JadePoseBlend.Smooth((axis.Z - .54f) / .31f);
            _extended = JadePoseBlend.Smooth((source.LocalScale.Z - .66f) / .34f);
            _level = JadePoseBlend.Smooth((axis.Y + .30f) / .10f);
            _shoulder = apex.HasValue ? (1 - low) * JadePoseBlend.Smooth(lead / .6f) : 0;
        }

        // A small wrist angle can still move the end of a long staff by
        // several centimetres. Measure the larger end displacement in the
        // same root space and reference scale used by the authored tracks.
        internal static float TipDistance(WeaponPose6DoF a, WeaponPose6DoF b)
        {
            var offset = Position(a.LocalPosition) - Position(b.LocalPosition);
            var change = JadeCombatClips.StaffHalfLength *
                (Axis(a.LocalRotation) * a.LocalScale.Z - Axis(b.LocalRotation) * b.LocalScale.Z);
            return MathF.Sqrt(Math.Max((offset + change).LengthSquared(), (offset - change).LengthSquared()));
        }

        internal static float PalmGapCm(WeaponPose6DoF pose, Vec3 palm, float scale)
        {
            var axis = Axis(pose.LocalRotation);
            var diff = Position(palm) - Position(pose.LocalPosition);
            float half = JadeCombatClips.StaffHalfLength * Math.Max(.01f, pose.LocalScale.Z) * scale;
            float along = Math.Clamp(V.Dot(diff, axis), -half, half);
            return (diff - axis * along).Length() * 100;
        }

        internal static JadeChargeGrip Begin(long from, long to, float shownSeconds,
            WeaponPose6DoF source, Vec3? lastPalm, JadeStaffReach contact, JadeMotionClip clip, bool studioLight)
        {
            if (lastPalm is not { IsFinite: true } palm || !source.Visible ||
                clip.FrameCount == 0 || !clip.HasWeaponTrack || !source.LocalRotation.IsFinite ||
                !source.LocalScale.IsFinite || source.LocalScale.Z <= 0 ||
                !float.IsFinite(shownSeconds) || !source.LocalPosition.IsFinite ||
                V.DistanceSquared(Position(source.LocalPosition), Position(palm)) > 4) return default;

            bool light = P.SupportsChargeHold(from);
            // The first eight hold keys are another moving upswing. Aim at its
            // settled grip and converge by F12 without delaying the decision.
            if (light && to == P.ActionChargeHoldGuid)
                return new JadeChargeGrip(Lift, 8, source, palm, stance: studioLight ? clip.BoneNames : null,
                    withdraw: from == P.ActionJadeB2Guid);
            if (!IsRelease(to) || (!light && from != P.ActionChargeHoldGuid) ||
                contact.Action != to || contact.First <= 0) return default;

            // An immediate release goes directly towards the first downswing
            // contact. A raised hand needs only a short blend to the apex.
            // A skipped hold has no displayed lift, even on a coarse tick.
            float raised = light ? 0 : JadePoseBlend.Smooth((shownSeconds * 60 - Catch) / (Lift - Catch));
            float first = Math.Min(FirstContact, contact.First);
            var apex = clip.WeaponTrack[0];
            // Shorten the cut continuously as the hold approaches the
            // authored apex. At 20 cm of remaining travel per blend key
            // a near match no longer stalls the downswing for three keys.
            float settle = Math.Clamp(TipDistance(source, apex) / .20f, .25f, 3f);
            return new JadeChargeGrip(first + (Math.Min(first, settle) - first) * raised,
                first * (1 - raised), source, palm, apex.LocalRotation);
        }

        // On the calibrated 254F pair the rear toes dip below local ground
        // mid-lift. Roll through the ankle over the ball of the foot. B2
        // also has to withdraw its planted front foot. Let the hip and knee
        // follow the torso with weight squared, lifting before they settle.
        internal void ApplyStance(Quat[] source, Quat[] joints, float w)
        {
            if (!Active || _rearAnkle < 0) return;
            float roll = (13f * MathF.PI / 180) * 4 * w * (1 - w) * (.5f + w);
            var q = joints[_rearAnkle];
            var ankle = new Q(q.X, q.Y, q.Z, q.W) * Q.CreateFromAxisAngle(V.UnitY, roll);
            joints[_rearAnkle] = new Quat(ankle.X, ankle.Y, ankle.Z, ankle.W).Normalized();
            if (_frontHip < 0 || _frontKnee < 0) return;
            joints[_frontHip] = Quat.Slerp(source[_frontHip], joints[_frontHip], w);
            joints[_frontKnee] = Quat.Slerp(source[_frontKnee], joints[_frontKnee], w);
        }

        // With a low side grip the torso can lead the turn a little. Bring
        // the free arm through earlier and decay the lead to zero with zero
        // slope at contact. A forward thrust already carries the body ahead.
        internal float BodyWeight(float w)
        {
            if (!Apex.HasValue) return w;
            float remaining = 1 - w;
            return w + (_lead / FirstContact - _forward) * w * remaining * remaining * remaining / 3;
        }

        // Turn while short, then extend. A late, level B2 is already long:
        // spread its turn across the cut until the tip starts to rise.
        internal float TurnWeight(float w) => Apex.HasValue
            ? w + (_lead / FirstContact / 3 - .10f * _forward * _extended * _level) * w * (1 - w)
            : w;

        // Root-space direction offsets fitted to the light / D2 pair.
        // Keep the pole on the outside of the shoulder as the palm passes
        // overhead. Steer the shaft with a swing only, preserving its roll.
        // Both the steering and the hand slide vanish at the cut endpoints.
        internal Quat Steer(Quat rotation, float turn)
        {
            if (!Active || turn <= 0 || turn >= 1) return rotation;
            V offset;
            if (Apex.HasValue)
            {
                if (_forward == 0 && _shoulder == 0) return rotation;
                float z = 2 * turn - 1;
                var folded = new V(.86f, .44f, -.25f - .17f * z);
                var longStaff = new V(1 + .25f * z, .32f - .28f * z, -(.36f + .14f * _level) * z * z);
                offset = _forward * V.Lerp(folded, longStaff, _extended) + _shoulder * new V(.36f, 0, -.10f);
            }
            else
            {
                if (_frontHip < 0) return rotation;
                offset = .12f * V.UnitX;
            }
            return Swing(rotation, turn, offset);
        }

        private static Quat Swing(Quat rotation, float turn, V offset)
        {
            var axis = Axis(rotation);
            var aim = axis + 4 * turn * (1 - turn) * offset;
            if (aim.LengthSquared() < .01f) return rotation;
            var desired = V.Normalize(aim);
            float dot = V.Dot(axis, desired);
            if (dot < -.95f) return rotation;
            var swing = Q.Normalize(new Q(V.Cross(axis, desired), 1 + dot));
            var q = swing * Rotation(rotation);
            return new Quat(q.X, q.Y, q.Z, q.W).Normalized();
        }

        private bool InHandoff(float frame) => Active && frame < _frames - FrameEpsilon;
        private static bool InRecovery(float frame, JadeStaffReach contact) =>
            IsRelease(contact.Action) && frame > contact.End + FrameEpsilon;

        internal static bool Standing(float seconds, JadeStaffReach contact) =>
            InRecovery(seconds * 60, contact) && seconds * 60 > 19 && seconds * 60 < contact.Total - 1;

        // During the crouch-to-stand blend a straight hip path can put the
        // feet through local ground. Only lift the rendered pose, never the
        // simulation root. Reject a missing or implausible bind and rejoin
        // the exact end stance before returning the hand to locomotion.
        internal static float StandLift(float seconds, JadeStaffReach contact, float lowest)
        {
            if (!Standing(seconds, contact) || !float.IsFinite(lowest) || lowest < -.1f) return 0;
            float f = seconds * 60;
            float edge = Math.Min(f - Math.Max(19, contact.End), contact.Total - 1 - f);
            return Math.Clamp(.006f - lowest, 0, .08f) * JadePoseBlend.Smooth(edge / 3);
        }

        internal float TargetTime(float seconds) => InHandoff(seconds * 60)
            ? seconds + _lead / 60 * Math.Clamp(1 - seconds * 60 / _frames, 0, 1)
            : seconds;

        internal float Weight(float seconds)
        {
            if (!InHandoff(seconds * 60)) return 1;
            float t = Math.Clamp(seconds * 60 / _frames, 0, 1);
            // Keep more of the initial velocity on the shorter release.
            return t + (Apex.HasValue ? .25f : .5f) * (JadePoseBlend.Smooth(t) - t);
        }

        internal bool NeedsPalm(long action, float seconds, JadeStaffReach contact) =>
            (P.SupportsChargeHold(action) && seconds * 60 <= P.ChargeHoldBranchFrame + 3) ||
            action == P.ActionChargeHoldGuid || (IsRelease(action) && contact.Action == action &&
                (InHandoff(seconds * 60) || InRecovery(seconds * 60, contact)));

        // Called after the joints are written and before local floor clearance.
        // The palm follows a curved path even when the prop centre lerps linearly.
        internal WeaponPose6DoF Fit(WeaponPose6DoF pose, Vec3? displayedPalm, float modelScale,
            float seconds, JadeMotionClip clip, JadeStaffReach contact)
        {
            if (!pose.Visible || seconds <= 0 || displayedPalm is not { IsFinite: true } hand ||
                !float.IsFinite(seconds) || !float.IsFinite(modelScale) || modelScale <= 0) return pose;

            float f = seconds * 60;
            bool blending = InHandoff(f);
            if (!blending && !InRecovery(f, contact)) return pose;
            var palm = Position(hand);
            var offset = Position(pose.LocalPosition) - palm;
            if (offset.LengthSquared() > 4) return pose;
            float half = JadeCombatClips.StaffHalfLength * pose.LocalScale.Z * modelScale;
            if (!float.IsFinite(half) || half <= 0) return pose;

            // The D2 prop turns 78 degrees in a single key after contact.
            // Spread that turn over recovery, slowing into the stand. Keep
            // all joint keys. If the contact was extended, leave its arc alone.
            if (!blending && contact.End <= TurnStart && f > TurnStart && f < TurnEnd &&
                clip.WeaponTrack.Length > TurnEnd &&
                MathF.Abs(Q.Dot(Rotation(clip.WeaponTrack[14].LocalRotation),
                    Rotation(clip.WeaponTrack[15].LocalRotation))) < SharpTurn)
            {
                float t = (f - TurnStart) / (TurnEnd - TurnStart);
                var turn = Quat.Slerp(
                    JadePoseBlend.StaffRotation(clip.WeaponTrack, TurnStart),
                    JadePoseBlend.StaffRotation(clip.WeaponTrack, TurnEnd), t + .5f * t * (1 - t));
                // A straight slerp through the crouch crosses the right leg at
                // F20. Arc out and up, rejoining the authored stance at F23.
                pose = pose with { LocalRotation = Swing(turn, t, new V(.40f, .18f, 0)) };
            }
            var axis = Axis(pose.LocalRotation);
            float lever = V.Dot(offset, axis);
            if (blending)
            {
                float w = Weight(seconds);
                // Retain the old lever while turning. The linear centre can be
                // far off the arc, so trust its projection only as we converge.
                lever = (1 - w) * _lever + w * w * w * lever;
                if (_forward > 0)
                {
                    // Slide towards the turning end as it clears the knee,
                    // then release the slide as the staff reaches full length.
                    float t = TurnWeight(w), z = 2 * t - 1;
                    float slide = .03f + (.55f + (.25f + .30f * z) * _extended) * z * z;
                    lever -= 4 * t * (1 - t) * _forward * slide;
                }
            }
            var center = palm + Math.Clamp(lever, -half, half) * axis;
            if (blending)
            {
                // Also release any initial overhang gradually on short models.
                center = V.Lerp(palm + lever * axis + _radial, center, JadePoseBlend.Smooth(f / Catch));

                // A low B2 can rotate the tip into the floor. Slide along the
                // shaft within the grip before ClearFloor has to telescope it.
                // Bound travel on late cuts and fade it out before contact.
                float depth = JadeCombatClips.Floor + half * MathF.Abs(axis.Y) - center.Y;
                if (Apex.HasValue && depth > 0 && MathF.Abs(axis.Y) > .001f)
                {
                    float direction = MathF.CopySign(1, axis.Y);
                    float room = Math.Max(0, half - direction * V.Dot(center - palm, axis));
                    float limit = .35f * JadePoseBlend.Smooth(Math.Min(f, _frames - f) / 1.5f);
                    center += axis * (direction * Math.Min(room, Math.Min(limit, depth / MathF.Abs(axis.Y))));
                }
            }
            else
                center = V.Lerp(Position(pose.LocalPosition), center, JadePoseBlend.Smooth(f - contact.End));
            return pose with { LocalPosition = new Vec3(center.X, center.Y, center.Z) };
        }
    }
}
