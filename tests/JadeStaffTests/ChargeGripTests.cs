#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using NRFWJadeStaff;
using P = NRFWJadeStaff.JadeStaffPolicy;

internal static class ChargeGripTests
{
    private static Vector3 V(Vec3 v) => new(v.X, v.Y, v.Z);
    private static Vec3 Point(Vector3 p) => new(p.X, p.Y, p.Z);
    private static Quaternion Q(Quat q) => new(q.X, q.Y, q.Z, q.W);
    private static Vector3 Axis(WeaponPose6DoF p) => Vector3.Transform(Vector3.UnitZ, Q(p.LocalRotation));

    private static float Gap(WeaponPose6DoF staff, Vector3 palm)
    {
        var axis = Axis(staff);
        var offset = palm - V(staff.LocalPosition);
        float half = 1.44f * staff.LocalScale.Z;
        return (offset - Math.Clamp(Vector3.Dot(axis, offset), -half, half) * axis).Length();
    }

    internal static void Run(Action<bool, string> check)
    {
        // A rigid arm describes an arc. A straight centre blend misses the hand,
        // even if BOTH endpoint poses have a perfect grip.
        var source = new WeaponPose6DoF(new Vec3(.8f, 0, .3f), Quat.Identity, Vec3.One, true);
        var target = source with { LocalPosition = new Vec3(0, .8f, .05f) };
        var blend = new JadePoseBlend();
        var lift = new JadeMotionClip { FrameCount = 1, WeaponTrack = new[] { target } };
        blend.Begin(source);
        blend.Charge = JadeChargeGrip.Begin(P.ActionJadeB1Guid, P.ActionChargeHoldGuid, 11f / 60,
            source, new Vec3(.8f, 0, 0), default, lift, studioLight: false);
        float time = 3f / 60f;
        float weight = blend.Weight(time, P.ActionChargeHoldGuid);
        var wrist = JadePoseBlend.BlendRotation(Quat.Identity, new Quat(0, 0, .7071068f, .7071068f),
            Quat.Identity, weight);
        var palm = Vector3.Transform(.8f * Vector3.UnitX, Q(wrist));
        var prop = blend.BlendStaff(target, weight, source.LocalRotation);
        prop = blend.Charge.Fit(prop, Point(palm), 1, time, lift, default);
        check(Gap(prop, palm) < .001f, "charge lift follows the displayed palm between two valid grips");
        float a = blend.SampleTime(10, time, .3f);
        float b = blend.SampleTime(10, time, .9f);
        check(blend.TargetPoseTime(a) == blend.TargetPoseTime(b) && blend.Weight(a) == blend.Weight(b),
            "no extra lift on repeated rendering of a frozen action");
        check(blend.Charge.Fit(prop, null, 1, time, lift, default) == prop &&
            blend.Charge.Fit(prop, new Vec3(float.NaN, 0, 0), 1, time, lift, default) == prop &&
            blend.Charge.Fit(prop, Point(palm), 0, time, lift, default) == prop,
            "lost palm, invalid transform and missing model scale retain the sampled pose");
        var startHand = new Vec3(.8f, 0, 0);
        var shortProp = source with { LocalScale = new Vec3(1, 1, .25f) };
        check(blend.Charge.Fit(shortProp, startHand, .5f, 0, lift, default) == shortProp,
            "a shorter model cannot pull the source grip forward on the cut");
        blend.BeginRelease(prop, 1, JadePoseBlend.ActionCancelRelease);
        check(!blend.Charge.Active && blend.Source == prop && blend.TargetPoseTime(time) == time,
            "cancel carries the displayed pose and drops the old lift");
        blend.Begin(WeaponPose6DoF.Hidden);
        check(!blend.Charge.Active && blend.Weight(5f / 60f, P.ActionParryGuid) == 1,
            "re-entry does not borrow a charge transition");
        CheckContacts(check);
        CheckNativeReturn(check);
    }

    private static void CheckContacts(Action<bool, string> check)
    {
        var start = new WeaponPose6DoF(new Vec3(0, 1, .42f), Quat.Identity, Vec3.One, true);
        var hand = new Vec3(0, 1, 0);
        var keys = Enumerable.Repeat(start, 40).ToArray();
        var clip = new JadeMotionClip { FrameCount = keys.Length, WeaponTrack = keys };
        // A wrist rotation small enough for ordinary alignment still
        // jumps several cm at the ends of a staff. Do not ease for three
        // full keys when that small difference is all that remains.
        var ready = new JadeMotionClip { ClipId = P.ClipChargeD2, FrameCount = keys.Length, WeaponTrack = keys,
            BoneNames = new[] { "hips" }, HipsLocalPosition = new[] { Vec3.Zero }, BoneLocalRotations = new[] { Quat.Identity } };
        var near = start with { LocalRotation = new Quat(0, .015f, 0, .9998875f) };
        var normal = JadeStaffReach.From(P.ChargeEarlySpec);
        var nearCut = JadeChargeGrip.Begin(P.ActionChargeHoldGuid, P.ActionChargeEarlyGuid, 35f / 60,
            near, hand, normal, ready, false);
        check(JadePoseBlend.MatchesStart(ready, Vec3.Zero, ready.BoneLocalRotations, near) &&
            !JadePoseBlend.MatchesStart(ready, Vec3.Zero, ready.BoneLocalRotations, near, hand) &&
            JadePoseBlend.MatchesStart(ready, Vec3.Zero, ready.BoneLocalRotations, start, hand) &&
            nearCut.Active && nearCut.Weight(0) == 0 && nearCut.Weight(.5f / 60) == 1,
            "a calibrated near match keeps its exact start without delaying the moving target");
        var edited = normal.Include(3, 19);
        JadeChargeGrip Cut(long from, Vec3? palm, JadeStaffReach reach) =>
            JadeChargeGrip.Begin(from, P.ActionChargeEarlyGuid, 0, start, palm, reach, clip, false);
        check(!Cut(P.ActionJadeB1Guid, null, normal).Active &&
            !Cut(P.ActionParryGuid, hand, normal).Active &&
            !Cut(P.ActionChargeHoldGuid, hand, default).Active &&
            !JadeChargeGrip.Begin(P.ActionJadeB1Guid, P.ActionChargeHoldGuid, 0,
                WeaponPose6DoF.Hidden, hand, default, clip, true).Active,
            "no handoff from invalid sources, unrelated moves or unknown contact bounds");
        var skipped = Cut(P.ActionJadeB2Guid, hand, edited);
        var early = Cut(P.ActionChargeHoldGuid, hand, edited);
        check(skipped.Active && skipped.TargetTime(0) == early.TargetTime(0) &&
            skipped.TargetTime(0) <= 3f / 60 && skipped.Weight(3f / 60) == 1,
            "a skipped hold catches an advanced first contact without inventing a raised pose");
        var changed = start with { LocalPosition = new Vec3(.12f, 1, .2f), LocalRotation = new Quat(0, .6f, 0, .8f) };
        check(Enumerable.Range(6, 33).All(i => !early.NeedsPalm(P.ActionChargeEarlyGuid, i / 120f, edited) &&
            early.Fit(changed, hand, 1, i / 120f, clip, edited) == changed),
            "live contact extension protects every sample from F3 through F19");
        check(early.Fit(changed, hand, 1, 21f / 60, clip, edited).LocalRotation == changed.LocalRotation,
            "a late live contact cannot restart the spent turn");
        // The live timeline stores fixed-point seconds. A rounded contact
        // edge can lie just before or after its nominal integer key.
        bool exact = true;
        for (int frame = 1; frame <= 24; ++frame)
        {
            if (frame is > 7 and < 13) continue;
            var window = normal.Include(Math.Min(frame, 7), Math.Max(13, frame));
            var release = Cut(P.ActionJadeB1Guid, hand, window);
            float seconds = P.FrameToRawFP(frame) / (float)P.RawFpOne;
            exact &= release.TargetTime(seconds) == seconds && release.Weight(seconds) == 1 &&
                !release.NeedsPalm(P.ActionChargeEarlyGuid, seconds, window) &&
                release.Fit(changed, hand, 1, seconds, clip, window) == changed;
        }
        check(exact, "the real fixed-point first and last collider samples stay unmodified");
        check(JadeChargeGrip.StandLift(.5f, normal, float.NaN) == 0 &&
            JadeChargeGrip.StandLift(.5f, normal, -.3f) == 0 &&
            JadeChargeGrip.StandLift(.4f, normal.Include(7, 24), -.05f) == 0 &&
            JadeChargeGrip.StandLift(.5f, default, -.05f) == 0,
            "recovery floor check ignores missing markers, bad binds, contact extensions and other moves");
        keys[16] = changed;
        check(early.Fit(changed, hand, 1, 16f / 60, clip, normal).LocalRotation == changed.LocalRotation,
            "a take without the abrupt post-contact turn keeps its existing arc");
    }

    private static void CheckNativeReturn(Action<bool, string> check)
    {
        // D2 finishes on the other side of the grip from the native rest.
        // Test a moving hand and a quarter turn after the last authored key.
        var end = new WeaponPose6DoF(new Vec3(0, 1, -.2f), Quat.Identity, Vec3.One, true);
        var rest = new Quat(0, .7071068f, 0, .7071068f);
        var clip = new JadeMotionClip { ClipId = P.ClipChargeD2, FrameCount = 40 };
        var interrupted = new JadePoseBlend();
        interrupted.BeginRelease(end, 1, JadePoseBlend.GripRelease);
        foreach (var spec in new[] { P.ChargeEarlySpec, P.DefaultChargeD2Spec })
        {
            bool Resume(bool changed, float incoming, Vec3? palm) =>
                interrupted.CanResumeGrip(clip, changed, 37f / 60, incoming / 60, spec, palm);
            check(Resume(false, 34, Vec3.Zero) && !Resume(true, 34, Vec3.Zero) &&
                !Resume(false, 7, Vec3.Zero) && !Resume(false, 34, null),
                "resume a predicted gap only for the same charge recovery and calibrated wrist");
        }
        float clock = clip.DurationSeconds;
        check(interrupted.AdvanceRelease(.4f, clip, P.ChargeEarlySpec, ref clock, followWrist: true) > .9f,
            "a hitch does not skip from the final D2 sample to the native mount");
        interrupted.BeginRelease(end, 1, JadePoseBlend.ActionCancelRelease);
        check(interrupted.AdvanceRelease(.4f, null, null, ref clock) == 0,
            "a true native interruption never waits for the charge wrist return");
        check(!JadePoseBlend.FollowWrist(clip, P.ActionChargeD2Guid, null) &&
            !JadePoseBlend.FollowWrist(clip, P.ActionRiposteGuid, Vec3.Zero) &&
            JadePoseBlend.FollowWrist(clip, P.ActionChargeEarlyGuid, Vec3.Zero),
            "native hand return needs a calibrated charge grip");
        foreach (int hz in new[] { 30, 60, 120 })
        {
            var blend = new JadePoseBlend();
            blend.BeginRelease(end, 1, JadePoseBlend.GripRelease);
            float peak = 0;
            var shown = end;
            for (int i = 0; i <= hz; ++i)
            {
                float w = blend.ReleaseWeight(i == 0 ? 0 : 1f / hz);
                var palm = new Vector3(.2f * (1 - w), 1, 0);
                var mount = end with { LocalPosition = Point(palm + .42f * Vector3.UnitX), LocalRotation = rest };
                JadeGuardTarget? guard = JadePoseBlend.FollowWrist(clip, P.ActionChargeD2Guid, Point(palm))
                    ? new JadeGuardTarget(rest, Point(palm), Point(palm + .60f * Vector3.UnitX)) : null;
                shown = blend.ReturnToGrip(mount, end, w, guard);
                peak = Math.Max(peak, Gap(shown, palm));
                if (w == 0) break;
            }
            check(peak < .001f && Vector3.Distance(V(shown.LocalPosition), new Vector3(.62f, 1, 0)) < .001f,
                $"D2 fade at {hz} Hz follows the moving palm all the way to the native mount, gap {peak:F3}m");
        }
    }

    private readonly record struct Pose(Vec3 Hips, Quat[] Bones, WeaponPose6DoF Staff, Vector3 Palm)
    {
        internal float Error => Gap(Staff, Palm);
        private Vector3 End(float sign) => V(Staff.LocalPosition) + sign * 1.44f * Staff.LocalScale.Z * Axis(Staff);
        internal float TipStep(Pose other) => MathF.Max(Vector3.Distance(End(1), other.End(1)),
            Vector3.Distance(End(-1), other.End(-1)));
    }

    // Independent forward kinematics, including unanimated holders. Mirror the
    // left socket in wrist space just as on the live rig. No game process.
    private static Func<Vec3, Quat[], Vector3> BindPoint(Dictionary<string, JsonElement> bones,
        string[] names, string name, bool mirrorGrip = false)
    {
        Vector3 Offset(string name) =>
            V(JadeStudioCombo.Position(bones[name].GetProperty("position").Deserialize<float[]>()!, 0));
        var tip = mirrorGrip ? -Offset("armL1_hand_weapon_socket") : Vector3.Zero;
        var chain = new List<(int Index, Vector3 Position, Quaternion Rotation)>();
        while (name != names[0])
        {
            if (chain.Count >= bones.Count) throw new InvalidDataException("Cycle in Studio bind hierarchy");
            var node = bones[name];
            chain.Add((Array.IndexOf(names, name), Offset(name),
                Q(JadeStudioCombo.Rotation(node.GetProperty("rotation").Deserialize<float[]>()!, 0))));
            name = node.GetProperty("parent").GetString()!;
        }
        return (hips, rotations) =>
        {
            var p = tip;
            foreach (var joint in chain)
                p = joint.Position + Vector3.Transform(p, joint.Index < 0 ? joint.Rotation : Q(rotations[joint.Index]));
            return V(hips) + Vector3.Transform(p, Q(rotations[0]));
        };
    }

    internal static void Replay(JadeMotionClip[] combo, JadeMotionClip baseB1, JadeMotionClip baseB2,
        string assets, string folder, Action<bool, string> check)
    {
        var clips = new Dictionary<string, JadeMotionClip>
        {
            [P.ClipJadeB2] = baseB2,
            [P.ClipChargeD2] = JadeMotionFormat.ReadFile(Path.Combine(assets, "motions", P.ClipChargeD2 + ".jmotion"))
        };
        JadeCombatClips.Prepare(clips, assets, null, _ => { });
        var hold = clips[P.ClipChargeHold];
        var d2 = clips[P.ClipChargeD2];
        using var doc = JadeStudioCombo.Read(Path.Combine(folder, "bindings.json"));
        var rig = doc.RootElement.GetProperty("bones").EnumerateArray()
            .ToDictionary(b => b.GetProperty("name").GetString()!);
        var palm = BindPoint(rig, d2.BoneNames, "armR1_mainJoint3_JNT", mirrorGrip: true);
        Func<Pose, Vector3> Marker(string name)
        {
            var point = BindPoint(rig, d2.BoneNames, name);
            return pose => point(pose.Hips, pose.Bones);
        }
        var head = Marker("headC1_base1_JNT");
        var left = Marker("armL1_hand_weapon_socket");
        var feet = new[] { Marker("footL1_heelJoint_JNT"), Marker("footL1_tipJoint_JNT"),
            Marker("footR1_heelJoint_JNT"), Marker("footR1_tipJoint_JNT") };
        float Lowest(Pose[] poses) => feet.Min(point => poses.Min(p => point(p).Y));
        float Step(Pose[] poses, Func<Pose, Vector3> point) =>
            poses.Skip(2).Select((p, i) => Vector3.Distance(point(p), point(poses[i]))).Max();

        Pose Sample(JadeMotionClip clip, float seconds)
        {
            var bones = new Quat[clip.BoneNames.Length];
            clip.Sample(seconds, bones, out var hips, out _, out _, out var staff);
            staff = clip.StudioTiming?.Studio != null
                ? JadeStaffReach.From(clip.StudioTiming).Apply(staff, seconds * 60)
                : staff with { LocalRotation = JadePoseBlend.StaffRotation(clip.WeaponTrack, seconds * 60) };
            return new Pose(hips, bones, staff, palm(hips, bones));
        }

        Pose[] Render(Pose start, long from, float shown, JadeMotionClip clip, long action, int end,
            bool studioLight = true)
        {
            var blend = new JadePoseBlend();
            blend.Begin(start.Staff);
            bool aligned = JadePoseBlend.MatchesStart(clip, start.Hips, start.Bones, start.Staff, Point(start.Palm));
            var reach = JadeStaffReach.From(action == P.ActionChargeD2Guid ? P.DefaultChargeD2Spec :
                action == P.ActionChargeEarlyGuid ? P.ChargeEarlySpec : P.ChargeHoldSpec);
            if (!aligned)
                blend.Charge = JadeChargeGrip.Begin(from, action, shown / 60f, start.Staff, Point(start.Palm),
                    reach, clip, studioLight);
            var previous = start;
            var result = new Pose[2 * end + 1];
            for (int i = 0; i < result.Length; ++i)
            {
                float seconds = i / 120f;
                var pose = Sample(clip, blend.TargetPoseTime(seconds));
                float w = aligned ? 1 : blend.Weight(seconds, action);
                if (w < .999f)
                {
                    float bodyWeight = blend.Charge.BodyWeight(w);
                    var hip = Vec3.Lerp(start.Hips, pose.Hips, bodyWeight);
                    var joints = pose.Bones;
                    for (int j = 0; j < joints.Length; ++j)
                        joints[j] = JadePoseBlend.BlendRotation(start.Bones[j], joints[j], previous.Bones[j], bodyWeight);
                    blend.Charge.ApplyStance(start.Bones, joints, w);
                    pose = new Pose(hip, joints, blend.BlendStaff(pose.Staff, w, previous.Staff.LocalRotation),
                        palm(hip, joints));
                }
                if (JadeChargeGrip.Standing(seconds, reach))
                {
                    float rise = JadeChargeGrip.StandLift(seconds, reach, feet.Min(point => point(pose).Y));
                    var hip = pose.Hips with { Y = pose.Hips.Y + rise };
                    var pos = pose.Staff.LocalPosition;
                    pose = new Pose(hip, pose.Bones, pose.Staff with { LocalPosition = pos with { Y = pos.Y + rise } },
                        palm(hip, pose.Bones));
                }
                var staff = blend.Charge.NeedsPalm(action, seconds, reach)
                    ? blend.Charge.Fit(pose.Staff, Point(pose.Palm), 1, seconds, clip, reach) : pose.Staff;
                previous = result[i] = pose with { Staff = JadeCombatClips.ClearFloor(staff) };
            }
            return result;
        }

        // Compare both tips against their positions one action frame earlier.
        static float TipStep(Pose[] poses) => poses.Skip(2).Select((p, i) => p.TipStep(poses[i])).Max();
        static float PalmStep(Pose[] poses) =>
            poses.Skip(2).Select((p, i) => Vector3.Distance(p.Palm, poses[i].Palm)).Max();
        foreach (var light in combo.Take(2))
        {
            var id = light.StudioTiming!.ActionGuid;
            var start = Sample(light, P.ChargeHoldBranchFrame / 60f);
            var lift = Render(start, id, P.ChargeHoldBranchFrame, hold, P.ActionChargeHoldGuid, P.ChargeFullFrame);
            float gap = lift.Max(p => p.Error), palmStep = PalmStep(lift), tipStep = TipStep(lift);
            check(gap < .03f && palmStep < .45f && tipStep < .65f,
                $"{light.ClipId} lift keeps hand and both ends continuous");
            float releaseGap = 0, releaseTip = 0, releasePalm = 0, lowTip = 0;
            bool monotone = true;
            float lowest = Lowest(lift), footStep = feet.Max(foot => Step(lift, foot));
            float headStep = Step(lift, head), leftStep = Step(lift, left);
            check(footStep < .055f && headStep < .09f && leftStep < .4f, "no secondary jump in stance, head or free hand");
            if (id == P.ActionJadeB2Guid)
                check(lift[12].Hips != start.Hips && feet[0](lift[12]).Y > .04 && feet[3](lift[12]).Y < .03,
                    "B2 transfers weight before withdrawing the front foot");
            bool exact = true, low = true;
            for (int h = 0; h < lift.Length; ++h)
            {
                long action = h == lift.Length - 1 ? P.ActionChargeD2Guid : P.ActionChargeEarlyGuid;
                var swing = Render(lift[h], P.ActionChargeHoldGuid, h / 2f, d2, action, 12);
                if (h <= 4) low &= swing.Take(15).Max(p => p.Palm.Y) < lift[^1].Palm.Y - .15f;
                lowest = Math.Min(lowest, Lowest(swing));
                releaseGap = Math.Max(releaseGap, swing.Max(p => p.Error));
                releaseTip = Math.Max(releaseTip, TipStep(swing));
                if (h is >= 4 and <= 8) lowTip = Math.Max(lowTip, TipStep(swing));
                for (int j = 1; j <= 2 * P.DefaultChargeD2Spec.StartupFrames; ++j)
                    monotone &= swing[j].Staff.LocalScale.Z >= swing[j-1].Staff.LocalScale.Z - .0001f;
                releasePalm = Math.Max(releasePalm, PalmStep(swing));
                int first = action == P.ActionChargeD2Guid ? 0 : 2 * P.DefaultChargeD2Spec.StartupFrames;
                for (int i = first; i < swing.Length; ++i)
                {
                    var raw = Sample(d2, i / 120f);
                    exact &= raw.Hips == swing[i].Hips && raw.Bones.SequenceEqual(swing[i].Bones) &&
                        JadeCombatClips.ClearFloor(raw.Staff) == swing[i].Staff;
                }
            }
            check(lowest >= 0, "heel and toe markers stay above the local ground through lift and release");
            Console.WriteLine($"Charge stance {light.ClipId} cm minY={100*lowest:F2} step={100*footStep:F2} " +
                $"head={100*headStep:F2} free={100*leftStep:F2}");
            check(releaseGap < .03f && releaseTip < 1 && releasePalm < .50f,
                $"{light.ClipId} early release at every half frame keeps the grip without a tip snap");
            check(low, "an immediate release avoids chasing the full-height apex");
            check(monotone, "all cuts extend continuously into contact without folding a second time");
            check(lowTip < .72f,
                $"H2 through H4 release turns before extending, peak {lowTip:F3}m per key");
            check(exact, "full startup and every early and full contact preserve the authored trajectory");
            Console.WriteLine($"Charge grip replay {light.ClipId} lift cm gap={100*gap:F2} palm={100*palmStep:F2} " +
                $"tip={100*tipStep:F2} release cm gap={100*releaseGap:F2} palm={100*releasePalm:F2} tip={100*releaseTip:F2}");
        }
        foreach (var light in new[] { baseB1, baseB2 })
        {
            long id = light == baseB1 ? P.ActionJadeB1Guid : P.ActionJadeB2Guid;
            var start = Sample(light, P.ChargeHoldBranchFrame / 60f);
            var lift = Render(start, id, P.ChargeHoldBranchFrame, hold, P.ActionChargeHoldGuid, 12, studioLight: false);
            check(lift.Max(p => p.Error) < .03f && PalmStep(lift) < .45f && TipStep(lift) < .65f,
                "base take still transitions to a held grip without Studio stance corrections");
        }

        // The last displayed light can lag the simulation. In particular,
        // B2 F10.5 and F11 point to opposite sides of a shortest-arc tie.
        var spine = Enumerable.Range(1, 5).Select(i => Marker($"spineC1_mainJoint{i}_JNT")).ToArray();
        var knees = new[] { Marker("legL1_mainJoint2_JNT"), Marker("legR1_mainJoint2_JNT") };
        float halfStep = 0, split = 0, twist = 0, spineGap = 2, headGap = 2, kneeGap = 2;
        bool caught = true, extending = true;
        float freeStep = 0, freeBrake = 0, edgeTip = 0, lowFree = 0;
        var nextHand = left(Sample(d2, 8f / 60));
        foreach (var light in combo.Take(2))
        {
            Pose[]? adjacent = null;
            for (int k = 16; k <= 28; ++k)
            {
                float shown = k / 2f;
                var start = Sample(light, shown / 60f);
                long action = light.StudioTiming!.ActionGuid;
                var lift = Render(start, action, shown, hold, P.ActionChargeHoldGuid, 12);
                caught &= lift[0].TipStep(start) < .001f && lift.Skip(4).All(p => p.Error < .03f);
                Pose[]? priorCut = null;
                for (int h = 0; h < lift.Length; ++h)
                {
                    var cut = Render(lift[h], P.ActionChargeHoldGuid, h / 2f, d2, P.ActionChargeEarlyGuid, 7);
                    caught &= cut[0].TipStep(lift[h]) < .001f && cut.Skip(4).All(p => p.Error < .03f);
                    edgeTip = Math.Max(edgeTip, TipStep(cut));
                    freeStep = Math.Max(freeStep, Step(cut, left));
                    // F6 -> F7 -> F8, to catch a speed spike moved to the first contact.
                    freeBrake = Math.Max(freeBrake, (nextHand - 2 * left(cut[^1]) + left(cut[^3])).Length());
                    if (action == P.ActionJadeB1Guid && shown == 11 && h == 7)
                        lowFree = Step(cut, left);
                    for (int i = 0; i < cut.Length; ++i)
                    {
                        var p = cut[i];
                        spineGap = Math.Min(spineGap, spine.Min(point => Gap(p.Staff, point(p))));
                        headGap = Math.Min(headGap, Gap(p.Staff, head(p)));
                        kneeGap = Math.Min(kneeGap, knees.Min(point => Gap(p.Staff, point(p))));
                        if (priorCut != null)
                            twist = Math.Max(twist, 1 - MathF.Abs(Quaternion.Dot(
                                Q(p.Staff.LocalRotation), Q(priorCut[i].Staff.LocalRotation))));
                        if (i == 0) continue;
                        halfStep = Math.Max(halfStep, p.TipStep(cut[i-1]));
                        extending &= p.Staff.LocalScale.Z >= cut[i-1].Staff.LocalScale.Z - .0001f;
                    }
                    priorCut = cut;
                    if (h != 0) continue;
                    if (adjacent != null)
                        for (int i = 0; i < cut.Length; ++i)
                            split = Math.Max(split, cut[i].TipStep(adjacent[i]));
                    adjacent = cut;
                }
            }
        }
        check(freeStep < .41f && freeBrake < .38f && lowFree is > 0 and < .26f,
            "early cuts distribute free-hand travel before contact, including B1 H3.5");
        check(edgeTip < 1.04f, "a late B2 at full length stays below the previous low-release tip spike");
        Console.WriteLine($"Charge cut cm free={100*freeStep:F2} H3.5={100*lowFree:F2} " +
            $"changeAtF7={100*freeBrake:F2} tip={100*edgeTip:F2}");
        check(caught, "preserve the exact last pose, then close the preceding light's gap in two keys");
        check(halfStep < .58f && split < .3f, "nearby early releases choose a consistent arc across a half turn");
        check(extending && twist < .01f, "late light cuts keep staff length and neighbouring cuts agree on roll");
        // Distances to skeleton markers are regression guards, not mesh clearance.
        check(spineGap > .10f && headGap > .11f && kneeGap > .10f,
            "a held staff must clear the spine, head and knees through every cut");
        Console.WriteLine($"Charge grip replay edge cm halfStep={100*halfStep:F2} adjacent={100*split:F2} " +
            $"spine={100*spineGap:F2} head={100*headGap:F2} knee={100*kneeGap:F2}");

        // Just short of full, the generic alignment tolerance used to
        // change a three-key cut to a direct start between H34.5 and H34.75.
        // Compare corresponding times on neighbouring releases, not just
        // the speed within either of the two swings.
        float lateSplit = 0, cutError = 0;
        Pose[]? prior = null;
        for (int h = (P.ChargeFullFrame - 8) * 4; h <= P.ChargeFullFrame * 4; ++h)
        {
            var shown = Sample(hold, h / 240f);
            long action = h == 4 * P.ChargeFullFrame ? P.ActionChargeD2Guid : P.ActionChargeEarlyGuid;
            var cut = Render(shown, P.ActionChargeHoldGuid, h / 4f, d2, action, 7);
            cutError = Math.Max(cutError, cut[0].TipStep(shown));
            if (prior != null)
                for (int i = 0; i < cut.Length; ++i)
                    lateSplit = Math.Max(lateSplit, cut[i].TipStep(prior[i]));
            prior = cut;
        }
        check(cutError < .001f && lateSplit < .04f,
            $"nearly full cuts keep the last palm and converge continuously, start {cutError:F3}m split {lateSplit:F3}m");
        Console.WriteLine($"Charge grip replay near-full cm start={100*cutError:F2} adjacent={100*lateSplit:F2}");

        var peak = Sample(hold, P.ChargeFullFrame / 60f);
        var recovery = Render(peak, P.ActionChargeHoldGuid, P.ChargeFullFrame, d2, P.ActionChargeD2Guid, 39)[24..];
        float tailGap = recovery.Max(p => p.Error), tailTip = TipStep(recovery);
        float tailKnee = recovery.Min(p => knees.Min(knee => Gap(p.Staff, knee(p))));
        float tailSpine = recovery.Min(p => spine.Min(joint => Gap(p.Staff, joint(p))));
        // Include the segments around each knee. Going around a joint can
        // otherwise put the shaft through the middle of the same leg.
        float tailLeg = tailKnee;
        foreach (string side in new[] { "L", "R" })
        {
            var hip = Marker($"leg{side}1_mainJoint1_JNT");
            var knee = Marker($"leg{side}1_mainJoint2_JNT");
            var ankle = Marker($"leg{side}1_mainJoint3_JNT");
            foreach (var p in recovery)
            {
                var centre = knee(p);
                foreach (var end in new[] { hip(p), ankle(p) })
                    for (int m = 1; m <= 10; ++m)
                        tailLeg = Math.Min(tailLeg, Gap(p.Staff, Vector3.Lerp(centre, end, m / 10f)));
            }
        }
        check(tailLeg > .09f, $"recovery avoids the thigh and shin, separation {tailLeg:F3}m");
        check(tailKnee > .10f && tailSpine > .10f,
            $"the recovery turn clears both knees and the spine, knee {tailKnee:F3}m spine {tailSpine:F3}m");
        check(tailGap < .03f && tailTip < 1, "charge recovery avoids a post-contact flip and returns in hand");
        check(Lowest(recovery) >= 0 && Step(recovery, head) < .085f &&
            recovery[^1].Hips == d2.HipsLocalPosition[^1],
            $"standing recovery clears ground without a head jump and preserves the final stance ({Lowest(recovery):F3}m)");
        Console.WriteLine($"Charge grip replay recovery cm gap={100*tailGap:F2} tip={100*tailTip:F2} " +
            $"minY={100*Lowest(recovery):F2} knee={100*tailKnee:F2} spine={100*tailSpine:F2} leg={100*tailLeg:F2}");
    }
}
