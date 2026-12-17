#nullable enable
using System;
using Q = System.Numerics.Quaternion;
using V = System.Numerics.Vector3;

namespace NRFWJadeStaff
{
    internal struct JadeCueCursor
    {
        internal long Action { get; private set; }
        internal int RequestId => _requestId;
        private int _requestId, _lastFrame;

        internal bool Advance(long action, int requestId, int frame, out int previous)
        {
            bool changed = Action != action || _requestId != requestId;
            previous = changed ? -1 : _lastFrame;
            Action = action;
            _requestId = requestId;
            _lastFrame = Math.Max(frame, previous);
            return changed;
        }
    }

    // Snapshot contact bounds in action frames. Studio telescopes the rendered
    // shaft outside contact. Charge uses the same bounds only to protect its track.
    internal readonly record struct JadeStaffReach(long Action, float First, float End, int Handoff, int Total, bool HasFootHits = false)
    {
        internal static JadeStaffReach From(JadeActionTimingSpec? spec)
        {
            if (spec == null || (spec.Studio == null && !JadeChargeGrip.IsRelease(spec.ActionGuid))) return default;
            bool hasFootHits = false;
            int first = int.MaxValue, end = 0;
            foreach (var hit in spec.HitWindows)
            {
                if (hit.Part != JadeHitPart.Staff)
                {
                    hasFootHits = true;
                    continue;
                }
                first = Math.Min(first, hit.StartFrame);
                end = Math.Max(end, hit.EndFrame + 1);
            }
            // Stage 4 Kicks owns Sweep #2 (F9..23, End=24), the planted pole-vault handoff at F24..31 (abs 191..198),
            // and the mid-air fold at F31..38 -> 0.115x (feeding B1's fromFolded loop at Handoff=F57).
            if (spec.ActionGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid)
                return new(spec.ActionGuid, first == int.MaxValue ? 0 : first, end, spec.NextAttackStartFrame, spec.TotalFrames, HasFootHits: true);
            return end == 0 ? default : new(spec.ActionGuid, first, end, spec.NextAttackStartFrame, spec.TotalFrames, hasFootHits);
        }

        // A live edit may lengthen a contact. Never shorten the full-reach interval.
        internal JadeStaffReach Include(float start, float stop) =>
            Action == JadeStaffPolicy.ActionJadeB2124KicksGuid
                ? this with { End = MathF.Max(End, stop) }
                : this with { First = MathF.Min(First, start), End = MathF.Max(End, stop) };

        private float FoldStart => End + (Action == JadeStaffPolicy.ActionJadeB2124KicksGuid ? 7f : 1f);

        // Only cue a return on the first frame of actual contraction. A queued
        // follow-up leaves B2 at the handoff before this point.
        internal int? FoldCue
        {
            get
            {
                if (Action is not (JadeStaffPolicy.ActionJadeB2Guid or JadeStaffPolicy.ActionJadeB2124KicksGuid))
                    return null;
                int frame = (int)FoldStart + 1;
                int limit = Action == JadeStaffPolicy.ActionJadeB2124KicksGuid ? Handoff + 5 : Total - 9;
                return frame < limit ? frame : null;
            }
        }

        private static float Ease(float frame, float from, float to)
        {
            float t = Math.Clamp((frame - from) / MathF.Max(1f, to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        internal WeaponPose6DoF Apply(WeaponPose6DoF pose, float frame, bool fromFolded = false)
        {
            if (Action == 0 || !pose.Visible || JadeChargeGrip.IsRelease(Action)) return pose;
            if (Action == JadeStaffPolicy.ActionJadeB2124KicksGuid)
            {
                // Keep shaft full 1.0x across Sweep #2 (F9..23, End=24) and pole plant (End..End+7 = F24..31, abs 191..198),
                // fold across +7..+14 -> 0.115x (abs 205), stay folded through B1 loop (Handoff=57, abs 224),
                // then finish unfolding by Total-11 (F76, abs 243).
                float foldStart = FoldStart;
                if (frame <= foldStart) return pose;
                float unfoldStart = Handoff + 5;
                float unfoldEnd = MathF.Max(unfoldStart + 1f, Total - 11);
                float kickCollapse = 0.885f * Ease(frame, foldStart, foldStart + 7f) * (1f - Ease(frame, unfoldStart, unfoldEnd));
                return ApplyCollapse(pose, kickCollapse, -0.04f);
            }
            // Guard interpolation on either side. Rapid consecutive hits stay fully extended.
            float ready = First - 2;
            float release = FoldStart;
            if (frame >= ready && frame <= release) return pose;
            bool opener = Action == JadeStaffPolicy.ActionJadeB1Guid;
            bool finisher = Action == JadeStaffPolicy.ActionJadeB2124Guid;
            float collapse, pivot = 0;
            // The same grip must be sampled on both sides of the B1 -> B2 cut.
            const float handoffScale = 0.41f, handoffPivot = -0.10f;
            if (frame < ready)
            {
                if (opener)
                {
                    // Hands close from F7 to F13. On a kick loop grow directly
                    // from the folded grip without a second contraction.
                    collapse = fromFolded ? 0.50f :
                        0.49f * Ease(frame, 0, 7) + 0.15f * Ease(frame, 7, 13);
                }
                else if (finisher)
                {
                    // One hand on the rear grip. Hold short until the downswing.
                    collapse = 0.86f * Ease(frame, 0, 7);
                    pivot = -0.67f;
                }
                else
                {
                    collapse = 1 - handoffScale;
                    pivot = handoffPivot + 0.22f * Ease(frame, 0, 4);
                }
                float snap = finisher ? 6 : 5;
                collapse *= 1 - Ease(frame, Math.Max(0, ready - snap), ready);
            }
            else if (finisher)
            {
                // In 4-stage split (HasFootHits == false), Stage 3 Spin recovers grounded at full 1.0x length.
                if (!HasFootHits) return pose;
                // Legacy 3-stage layout with foot hits: fold after the vault lift.
                float lift = release + 6;
                collapse = 0.885f * Ease(frame, lift, lift + 7) * (1 - Ease(frame, Handoff + 9, Total));
                pivot = -0.04f;
            }
            else
            {
                // Only an unqueued tap plays past the handoff into its own recovery.
                float folded = release + (opener ? 6 : 8);
                // The unqueued second swing recovers with the hands further apart.
                collapse = (opener ? 1 - handoffScale : 0.47f) * Ease(frame, release, folded)
                    * (1 - Ease(frame, Math.Max(Handoff, folded + 6), Total - 9));
                if (opener) pivot = handoffPivot * (1 - Ease(frame, Handoff, Handoff + 6));
            }
            return ApplyCollapse(pose, collapse, pivot);
        }

        private static WeaponPose6DoF ApplyCollapse(WeaponPose6DoF pose, float collapse, float pivot)
        {
            if (collapse <= 0) return pose;
            var p = pose.LocalPosition;
            if (pivot != 0)
            {
                // Rotate local +Z by the sampled quaternion. Moving the centre by
                // pivot * (1 - scale) fixes that grip point in character space.
                var q = pose.LocalRotation;
                float d = pivot * collapse;
                p = new Vec3(p.X + d * 2 * (q.X * q.Z + q.W * q.Y),
                    p.Y + d * 2 * (q.Y * q.Z - q.W * q.X),
                    p.Z + d * (1 - 2 * (q.X * q.X + q.Y * q.Y)));
            }
            return pose with { LocalPosition = p, LocalScale = pose.LocalScale with { Z = 1 - collapse } };
        }
    }

    internal readonly record struct JadeGuardTarget(Quat Rotation, Vec3 Palm, Vec3 Support, Vec3? RestLever = null);
    internal readonly record struct JadeWristPose(Vec3 Palm, Quat Rotation);

    internal sealed class JadePoseBlend
    {
        // All segment weights are in action time, so a repeated render or hit stop
        // cannot advance the blend independently of the sampled motion.
        private const float Handoff = 5f / 60f;
        internal const float ActionCancelRelease = 0.075f;
        internal const float IdleRelease = 0.22f;
        internal const float GripRelease = 0.30f;
        internal const float NaturalBlendOutSeconds = 0.18f;
        private int _tick;
        private float _previous, _current, _displayed;
        private bool _hasTime;
        private float _releaseTime;
        private float _releaseStartWeight = 1f;
        private float _releaseDuration = ActionCancelRelease;
        private WeaponPose6DoF? _gripOffset;
        private float _guardWeight;
        private Quat _guardRotation;
        internal JadeWristPose? DisplayedWrist { get; set; }
        private (Vec3 Hips, Quat Rotation, Quat? Mount)? _native;
        internal bool LateChange { get; private set; }
        internal int StaleMounts { get; private set; }
        internal int PeakGripSample { get; private set; }
        private Quat _lastGripRotation;
        private float _minGripDot;
        internal int GripSamples { get; private set; }
        internal float PeakGripDegrees => MathF.Acos(Math.Clamp(_minGripDot, 0, 1)) * (360f / MathF.PI);
        internal float HandoffDegrees(Quat target) => GripSamples > 0 ? Degrees(_lastGripRotation, target) : 0;
        private static float Degrees(Quat a, Quat b) =>
            MathF.Acos(Math.Clamp(MathF.Abs(Dot(a, b)), 0, 1)) * (360f / MathF.PI);
        private float _resumeSeconds;
        private JadeMotionClip? _followThrough;
        private float _followFrom;

        internal WeaponPose6DoF Source { get; private set; }
        internal JadeChargeGrip Charge { get; set; }
        internal bool Releasing { get; private set; }

        internal static bool FollowWrist(JadeMotionClip? clip, long action, Vec3? chargePalm) =>
            clip?.TwoHandedRecovery == true ||
            (clip?.ClipId == JadeStaffPolicy.ClipChargeD2 && JadeChargeGrip.IsRelease(action) &&
             chargePalm is { IsFinite: true });

        internal static bool FinishBeforeFade(JadeActionTimingSpec? spec) =>
            spec != null &&
            spec.ActionGuid != JadeStaffPolicy.ActionChargeHoldGuid &&
            (spec.Studio == null || spec.Studio.UseComboCadence || JadeRun187.IsRun(spec.ActionGuid));

        // Allow two frames of interpolation at protected recovery boundaries, and treat natural
        // completions on walk-cancellable moves (past InterruptAllFrame and within 5 frames of end)
        // as full grip-return handoffs without delaying early walk-cancels.
        internal static bool InGripRecovery(JadeMotionClip? clip, float seconds) =>
            InGripRecovery(clip, clip?.StudioTiming, seconds);

        internal static bool InGripRecovery(JadeMotionClip? clip, JadeActionTimingSpec? spec, float seconds)
        {
            if (clip == null || !FinishBeforeFade(spec)) return false;
            float frame = seconds * clip.FrameRate;
            if (spec!.InterruptMoveFrame >= spec.TotalFrames)
                return frame >= spec.NextAttackStartFrame - 2;
            return frame >= spec.InterruptAllFrame && seconds >= clip.DurationSeconds - 5f / clip.FrameRate;
        }

        internal static float ComputeBlendOutSeconds(JadeActionTimingSpec? spec, float clipDurationSeconds, float frameRate)
        {
            if (FinishBeforeFade(spec)) return 0f;
            if (!float.IsFinite(clipDurationSeconds) || clipDurationSeconds <= 1e-4f) return 0f;
            float fps = float.IsFinite(frameRate) && frameRate > 1e-3f ? frameRate : JadeStaffPolicy.TargetFramerate;
            float maxByTail = spec != null
                ? MathF.Max(0f, spec.RecoveryFrames / fps) * 0.55f
                : clipDurationSeconds * 0.25f;
            return MathF.Min(NaturalBlendOutSeconds, maxByTail);
        }

        internal void Begin(WeaponPose6DoF source, float resumeSeconds = 0)
        {
            Source = source;
            Charge = default;
            _followThrough = null;
            _resumeSeconds = resumeSeconds;
            _hasTime = Releasing = false;
            _releaseTime = 0;
            _releaseStartWeight = 1f;
            _releaseDuration = ActionCancelRelease;
            _gripOffset = null;
            DisplayedWrist = null;
            _native = null;
            LateChange = false;
            StaleMounts = PeakGripSample = 0;
            GripSamples = 0;
            _minGripDot = 1f;
        }

        internal void BeginRelease(WeaponPose6DoF source, float startWeight, float duration)
        {
            Begin(source);
            Releasing = true;
            _releaseStartWeight = float.IsFinite(startWeight) ? Math.Clamp(startWeight, 0f, 1f) : 0f;
            _releaseDuration = float.IsFinite(duration) && duration > 1e-4f ? duration : ActionCancelRelease;
        }

        // Spend only the fraction of the remaining pose lost this tick. For
        // a fixed destination this traces the original smoothstep exactly.
        // A changed destination cannot rotate the already displayed arc.
        internal static float ReturnFraction(float last, float current) =>
            last > 0 ? Math.Clamp(1 - current / last, 0, 1) : 1;

        internal static bool JointWasReset(Quat current, Quat written) =>
            MathF.Abs(Dot(current, written)) < .9998f;

        // When prediction briefly clears a live execution near its end,
        // a fresh five-key crossfade can outlast the entire remaining take.
        internal bool CanResumeGrip(JadeMotionClip clip, bool changed, float shown, float incoming,
            JadeActionTimingSpec? spec = null, Vec3? chargePalm = null) =>
            !changed && Releasing && FollowWrist(clip, spec?.ActionGuid ?? 0, chargePalm) &&
            InGripRecovery(clip, spec ?? clip.StudioTiming, shown) &&
            InGripRecovery(clip, spec ?? clip.StudioTiming, incoming);

        // If the graph changes stance on the last couple of samples, even a
        // relative blend has virtually no time left. Retain the current weight
        // and stretch just the visual return, once, by at most one grip blend.
        internal void ObserveNative(Vec3 hips, Quat rotation, Quat? mount, float lastWeight, float deltaTime)
        {
            if (LateChange) return;
            var prior = _native;
            _native = (hips, rotation, mount);
            if (prior is not { } p) return;
            var delta = new V(hips.X - p.Hips.X, hips.Y - p.Hips.Y, hips.Z - p.Hips.Z);
            float step = MathF.Max(Degrees(p.Rotation, rotation),
                p.Mount is { } a && mount is { } b ? Degrees(a, b) : 0);
            if (delta.LengthSquared() < .01f && step < Math.Clamp(720 * deltaTime, 6, 18)) return;
            // Smoothstep peaks at 1.5 times its mean speed. Reserve more time
            // for a near half-turn than for an ordinary late stance change.
            float settle = Math.Clamp(MathF.Max(step / 560, delta.Length() / 3), .10f, GripRelease);
            if (_releaseDuration - _releaseTime >= settle) return;
            _releaseTime = 0;
            _releaseStartWeight = lastWeight;
            _releaseDuration = settle;
            LateChange = true;
        }

        // A separately updated weaponRoot may still follow the last displayed
        // hand. Rebase only when its position agrees with that old palm and
        // disagrees with the fresh pose from the graph.
        internal Quat MountRotation(Quat mounted, Vec3 origin, JadeWristPose native)
        {
            static V Position(Vec3 v) => new(v.X, v.Y, v.Z);
            static Q Rotation(Quat q) => new(q.X, q.Y, q.Z, q.W);
            if (DisplayedWrist is not { } previous) return mounted;
            float priorError = V.DistanceSquared(Position(previous.Palm), Position(origin));
            if (priorError > .02f * .02f ||
                V.DistanceSquared(Position(native.Palm), Position(origin)) <= priorError + .002f * .002f)
                return mounted;
            StaleMounts++;
            var q = Rotation(native.Rotation) * Q.Inverse(Rotation(previous.Rotation)) * Rotation(mounted);
            return new Quat(q.X, q.Y, q.Z, q.W).Normalized();
        }

        // The wrist is itself blending back to locomotion. Fade one fixed
        // hand-relative offset, not a fresh shortest arc from the moving socket
        // to the final root-space pose (which flips when the wrist passes 180°).
        internal WeaponPose6DoF ReturnToGrip(WeaponPose6DoF socket, WeaponPose6DoF end, float weight,
            JadeGuardTarget? guard = null)
        {
            static Q Rotation(Quat q) => new(q.X, q.Y, q.Z, q.W);
            static Quat ToQuat(Q q) => new(q.X, q.Y, q.Z, q.W);
            static V Position(Vec3 v) => new(v.X, v.Y, v.Z);
            static Vec3 ToVec(V v) => new(v.X, v.Y, v.Z);
            var hand = Rotation(guard?.Rotation ?? socket.LocalRotation);
            if (_gripOffset == null)
            {
                _guardRotation = end.LocalRotation;
                _guardWeight = 1;
                var inverse = Q.Inverse(hand);
                var offsetPosition = guard is { } grip
                    ? V.Transform(Position(end.LocalPosition) - Position(grip.Palm), Q.Inverse(Rotation(end.LocalRotation)))
                    : V.Transform(Position(end.LocalPosition) - Position(socket.LocalPosition), inverse);
                _gripOffset = new WeaponPose6DoF(ToVec(offsetPosition),
                    ToQuat(inverse * Rotation(end.LocalRotation)).Normalized(), end.LocalScale, true);
            }
            var offset = _gripOffset.Value;
            float w = Math.Clamp(weight, 0, 1);
            Quat rotation;
            V center;
            if (guard is { } target)
            {
                // The mount can lag behind the wrist until post-processing.
                // Track the native rotation separately from the support-hand
                // correction, so that correction never feeds back next tick.
                rotation = _guardRotation = Quat.Slerp(_guardRotation, target.Rotation,
                    ReturnFraction(_guardWeight, w));
                _guardWeight = w;
                // Blend lever arms in staff space. Its centre must orbit the displayed
                // palm, even when the wrist rolls almost 180 degrees on the way back.
                var pivot = Position(target.Palm);
                // Keep the catch on the support palm as the elbows unfold. A missing,
                // crossed or distant hand must not redirect the shaft. Ease the
                // constraint away at both endpoints, leaving the native socket exact.
                var span = Position(target.Support) - pivot;
                float length = span.Length();
                if (length is > .2f and < 1.2f)
                {
                    var axis = V.Transform(V.UnitZ, Rotation(rotation));
                    var aim = span / length;
                    float dot = V.Dot(axis, aim);
                    if (dot > 0f)
                    {
                        var cross = V.Cross(axis, aim);
                        var swing = Q.Normalize(new Q(cross, 1 + dot));
                        // A moving or non-polearm left hand is only a hint.
                        // Bound the correction itself, not just its blend weight.
                        float limit = .22f / MathF.Max(.22f, cross.Length());
                        float strength = limit * Smooth(2 * dot) * Smooth(6 * MathF.Min(w, 1 - w)) *
                            Smooth(5 * MathF.Min(length - .2f, 1.2f - length));
                        rotation = ToQuat(Q.Slerp(Q.Identity, swing, strength) * Rotation(rotation)).Normalized();
                    }
                }
                var rest = target.RestLever is { } lever ? Position(lever) : V.UnitZ * JadeSpinRecovery.RestGrip;
                center = pivot + V.Transform(V.Lerp(rest, Position(offset.LocalPosition), w), Rotation(rotation));
            }
            else
            {
                rotation = ToQuat(hand * Rotation(Quat.Slerp(Quat.Identity, offset.LocalRotation, w))).Normalized();
                center = Position(socket.LocalPosition) + V.Transform(Position(offset.LocalPosition) * w, hand);
            }
            if (GripSamples > 0)
            {
                float dot = MathF.Abs(Dot(_lastGripRotation, rotation));
                if (dot < _minGripDot)
                {
                    _minGripDot = dot;
                    PeakGripSample = GripSamples + 1;
                }
            }
            _lastGripRotation = rotation;
            GripSamples++;
            return new WeaponPose6DoF(ToVec(center), rotation, Vec3.Lerp(socket.LocalScale, offset.LocalScale, w), true);
        }

        // B2 starts from neutral. Let B1 keep retracting while B2 reaches a
        // compatible low grip, instead of pulling the hands back through idle.
        internal void ContinueB1(JadeMotionClip clip, float lastTime)
        {
            _followThrough = clip;
            _followFrom = lastTime;
        }

        // B2's first five frames move away from B1's retracting wrists. Start
        // the visual target at f5 and converge at f10, before hold (11) or hit (12).
        private const float B2GripTime = 10f / 60f;
        internal float TargetPoseTime(float seconds) =>
            Charge.Active ? Charge.TargetTime(seconds) :
            _followThrough != null && seconds < B2GripTime ? (seconds + B2GripTime) * 0.5f : seconds;

        internal void SampleFollowThrough(float seconds, Quat[] rotations, ref Vec3 hips)
        {
            if (_followThrough == null) return;
            // Carry the initial velocity, then ease out within two source frames.
            float t = _followFrom + seconds / (1f + 30f * seconds);
            _followThrough.Sample(t, rotations, out hips, out _, out _, out var staff);
            Source = staff with { LocalRotation = StaffRotation(_followThrough.WeaponTrack, t * _followThrough.FrameRate) };
        }

        internal static float Smooth(float fraction)
        {
            float t = Math.Clamp(fraction, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static float Dot(Quat a, Quat b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

        // An already aligned cut needs no extra easing. Blending that pair
        // would stall the first frames and then accelerate to catch up.
        internal static bool MatchesStart(JadeMotionClip clip, Vec3 hips, Quat[] joints, WeaponPose6DoF staff,
            Vec3? chargePalm = null)
        {
            static bool Close(Vec3 a, Vec3 b) =>
                MathF.Abs(a.X - b.X) < 0.01f && MathF.Abs(a.Y - b.Y) < 0.01f && MathF.Abs(a.Z - b.Z) < 0.01f;
            if (!Close(hips, clip.HipsLocalPosition[0])) return false;
            for (int i = 0; i < clip.BoneNames.Length; i++)
                if (MathF.Abs(Dot(joints[i], clip.BoneLocalRotations[i])) < 0.9998f) return false;
            var first = clip.HasWeaponTrack ? clip.WeaponTrack[0] : WeaponPose6DoF.Hidden;
            if (clip.ClipId == JadeStaffPolicy.ClipChargeD2 && first.Visible && staff.Visible &&
                chargePalm is { IsFinite: true } && JadeChargeGrip.TipDistance(staff, first) > .0001f)
                return false;
            return first.Visible == staff.Visible && (!staff.Visible ||
                (Close(first.LocalPosition, staff.LocalPosition) && Close(first.LocalScale, staff.LocalScale) &&
                 MathF.Abs(Dot(first.LocalRotation, staff.LocalRotation)) >= 0.9998f));
        }

        // A moving target can cross 180 degrees during a handoff. Independent
        // shortest-path slerps then switch sides. Near that boundary prefer the
        // arc continuous with the last displayed rotation, for both joints and staff.
        internal static Quat BlendRotation(Quat from, Quat target, Quat previous, float weight)
        {
            var direct = Quat.Slerp(from, target, weight);
            float dot = Dot(from, target);
            if (MathF.Abs(dot) > 0.60f || MathF.Abs(Dot(previous, direct)) > 0.866f)
                return direct;

            var other = BlendArc(from, target, weight, dot < 0 ? 1 : -1);
            return MathF.Abs(Dot(previous, other)) > MathF.Abs(Dot(previous, direct)) ? other : direct;
        }

        private static Quat BlendArc(Quat from, Quat target, float weight, float sign)
        {
            var midpoint = new Quat(from.X + sign * target.X, from.Y + sign * target.Y,
                from.Z + sign * target.Z, from.W + sign * target.W).Normalized();
            return weight < 0.5f ? Quat.Slerp(from, midpoint, weight * 2)
                : Quat.Slerp(midpoint, target, weight * 2 - 1);
        }

        internal float Weight(float seconds, long action = 0)
        {
            if (Charge.Active) return Charge.Weight(seconds);
            if (_followThrough != null)
                return Smooth(seconds / B2GripTime);
            // The finisher can end nearly 180 degrees from the next opener.
            float length = JadeStaffPolicy.SupportsChargeHold(action) && _resumeSeconds == 0
                ? 8f / 60f : Handoff;
            return Smooth((seconds - _resumeSeconds) / length);
        }

        internal WeaponPose6DoF BlendStaff(WeaponPose6DoF pose, float weight, Quat previous)
        {
            if (!Source.Visible || !pose.Visible) return pose;
            var from = Source.LocalRotation;
            var to = pose.LocalRotation;
            // B2 to a low release straddles a half turn. Resolve quaternion
            // signs against the same authored apex on both sides of the tie.
            // The apex selects the arc only. The body need not visit it.
            float turn = Charge.TurnWeight(weight);
            var rotation = Charge.Apex is { } apex && MathF.Abs(Dot(from, to)) < .5f
                ? BlendArc(from, to, turn, Dot(from, apex) * Dot(to, apex) < 0 ? -1 : 1)
                : BlendRotation(from, to, previous, turn);
            rotation = Charge.Steer(rotation, turn);
            var scale = Vec3.Lerp(Source.LocalScale, pose.LocalScale, weight);
            if (Charge.Active && Source.LocalScale.Z < pose.LocalScale.Z)
            {
                // Delay extension until the turn clears the body. The base
                // lerp supplies one power of w, for w² on lift and w⁴ on cut.
                float extension = Charge.Apex.HasValue ? weight * weight * weight : weight;
                scale = scale with { Z = Source.LocalScale.Z + extension * (scale.Z - Source.LocalScale.Z) };
            }
            return new WeaponPose6DoF(Vec3.Lerp(Source.LocalPosition, pose.LocalPosition, weight),
                rotation, scale, true);
        }

        // Only the displayed skeleton and prop use interpolation. Keep the
        // one-key bound through every hit. After the Spin branch point interpolate
        // one whole simulation tick, including accelerated fractional keys.
        internal float SampleTime(int tick, float seconds, float alpha, JadeMotionClip? clip = null)
        {
            bool reset = !_hasTime || tick < _tick || seconds < _current || !float.IsFinite(alpha);
            if (reset)
                _previous = seconds;
            else if (tick != _tick)
            {
                bool recovery = clip?.TwoHandedRecovery == true && clip.StudioTiming is { } spec &&
                    _current * clip.FrameRate >= spec.NextAttackStartFrame;
                float maxStep = (recovery ? 3.5f : 1f) / 60f;
                _previous = seconds - MathF.Min(maxStep, (seconds - _current) / (tick - _tick));
            }
            float sample = float.IsFinite(alpha) ? _previous + (seconds - _previous) * Math.Clamp(alpha, 0, 1) : seconds;
            // A catch-up tick after a hitch can span most of the branch. Limit only
            // its visual tail. A real cancel or chain begins a fresh clock in Begin.
            if (!reset && clip?.TwoHandedRecovery == true && clip.StudioTiming is { } spin)
            {
                float plant = spin.NextAttackStartFrame / clip.FrameRate;
                float limit = MathF.Max(_displayed, plant) + 4 / clip.FrameRate;
                sample = MathF.Min(sample, limit);
            }
            _displayed = sample;
            _hasTime = true;
            _tick = tick;
            _current = seconds;
            return sample;
        }

        internal static Quat StaffRotation(WeaponPose6DoF[] track, float frame)
        {
            int a = Math.Clamp((int)frame, 0, track.Length - 1);
            int b = Math.Min(a + 1, track.Length - 1);
            return Quat.Slerp(Key(track, a), Key(track, b), Math.Clamp(frame - a, 0f, 1f));
        }

        // Distribute a single abrupt turn over three intervals. Keep the original
        // arc and midpoint, and leave sustained fast spins and visibility edges alone.
        private static Quat Key(WeaponPose6DoF[] track, int index)
        {
            var rotation = track[index].LocalRotation;
            if (IsJump(track, index))
                return Quat.Slerp(rotation, track[index + 1].LocalRotation, 0.30f);
            if (IsJump(track, index - 1))
                return Quat.Slerp(track[index - 1].LocalRotation, rotation, 0.70f);
            return rotation;
        }

        private static bool IsJump(WeaponPose6DoF[] track, int i)
        {
            if (i < 1 || i + 2 >= track.Length ||
                !track[i-1].Visible || !track[i].Visible || !track[i+1].Visible || !track[i+2].Visible)
                return false;
            var a = track[i].LocalRotation;
            var b = track[i+1].LocalRotation;
            // Unit quaternion dot is cos(half angle). Require a >70° turn
            // between <36° steps. For >120° flips allow neighbours up to 50°.
            float turn = MathF.Abs(Dot(a, b));
            float neighbour = turn < 0.5f ? 0.90631f : 0.95106f;
            return turn < 0.81915f &&
                   MathF.Abs(Dot(track[i-1].LocalRotation, a)) > neighbour &&
                   MathF.Abs(Dot(b, track[i+2].LocalRotation)) > neighbour;
        }

        // On cancellation action time no longer advances. Return control to the
        // live native pose in render time, retaining the last pose across short gaps
        // and preserving continuity with the caller's last blend weight.
        // Only advance the pose after the action layer returns to locomotion.
        // Never extend the simulation, reissue hits or replay audio cues.
        internal float AdvanceRelease(float delta, JadeMotionClip? clip, ref float seconds) =>
            AdvanceRelease(delta, clip, clip?.StudioTiming, ref seconds);

        internal float AdvanceRelease(float delta, JadeMotionClip? clip, JadeActionTimingSpec? spec, ref float seconds,
            bool followWrist = false)
        {
            if (clip != null)
            {
                float step = float.IsFinite(delta) && delta > 0f ? MathF.Min(delta, 0.05f) : 0f;
                // Once a normal fade has begun, never ramp its weight back up.
                bool finishing = _releaseTime == 0f && InGripRecovery(clip, spec, seconds) && seconds < clip.DurationSeconds &&
                    float.IsFinite(delta) && delta >= 0f;
                seconds = MathF.Min(clip.DurationSeconds, seconds + step);
                if (finishing) return _releaseStartWeight; // display the final sample before starting the fade
                // Budget the native wrist turn as well as the remaining keys.
                // A real cancellation passes a null clip and fades immediately.
                if ((clip.TwoHandedRecovery || followWrist) && delta > step && float.IsFinite(delta))
                    delta = step;
            }
            return ReleaseWeight(delta);
        }

        internal float ReleaseWeight(float delta)
        {
            Releasing = true;
            float duration = _releaseDuration > 1e-4f ? _releaseDuration : ActionCancelRelease;
            _releaseTime += float.IsFinite(delta) && delta >= 0 ? delta : duration;
            return _releaseStartWeight * (1f - Smooth(_releaseTime / duration));
        }
    }
}
