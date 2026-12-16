#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using NRFWJadeStaff;

internal static class StudioContactTests
{
    internal static void CheckDraws(Action<bool, string> check)
    {
        var names = new[] { "hip", "armL1_mainJoint1_JNT", "armL1_mainJoint2_JNT", "armL1_mainJoint3_JNT",
            "armR1_mainJoint1_JNT", "armR1_mainJoint2_JNT", "armR1_mainJoint3_JNT" };
        var rig = JsonSerializer.SerializeToElement(new { bones = names.Select((name, i) => new {
            name, parent = names[i is 0 or 1 or 4 ? 0 : i - 1], scale = new[] { 1, 1, 1 },
            position = new[] { i < 4 ? -.35f : .35f, 0, 0 }
        }) });
        const float s = .70710678f;
        var bones = Enumerable.Range(0, 55).SelectMany(_ => new[] { Quat.Identity, Quat.Identity,
            new Quat(0, -s, 0, s), Quat.Identity, Quat.Identity, new Quat(0, s, 0, s), Quat.Identity }).ToArray();
        var poses = Enumerable.Repeat(new WeaponPose6DoF(Vec3.Zero, Quat.Identity, Vec3.One, true), 55).ToArray();
        var source = bones.ToArray();
        poses[39] = poses[39] with { LocalRotation = new(0, s, 0, s) };
        check(!JadeJabMotion.TryBake(rig, names, bones, poses) && bones.SequenceEqual(source) && poses[25].LocalPosition == Vec3.Zero,
            "A late incompatible pose leaves all earlier arm and weapon keys untouched");
        poses[39] = poses[0];
        check(JadeJabMotion.TryBake(rig, names, bones, poses), "Both arms accept the two retractions");
        static Quaternion R(Quat q) => new(q.X, q.Y, q.Z, q.W);
        bool aligned = true;
        for (int i = 0; i < poses.Length; ++i)
        {
            bool unchanged = i <= 20 || i == 30 || i >= 41;
            if (unchanged) aligned &= poses[i] == poses[0] && bones.AsSpan(i * 7, 7).SequenceEqual(source.AsSpan(i * 7, 7));
            foreach (int first in new[] { 1, 4 })
            {
                var arm = R(bones[i * 7 + first]);
                var elbow = arm * R(bones[i * 7 + first + 1]);
                var offset = Vector3.UnitX * (first == 1 ? .35f : -.35f);
                var hand = Vector3.Transform(offset, arm) + Vector3.Transform(offset, elbow);
                aligned &= Vector3.Distance(hand, offset + Vector3.UnitZ * .35f + V(poses[i].LocalPosition)) < .0001f &&
                    Math.Abs(Quaternion.Dot(elbow * R(bones[i * 7 + first + 2]), R(source[first + 1]))) > .9999f;
            }
        }
        check(aligned && Math.Abs(poses[25].LocalPosition.Z + .145f) < .0001f &&
            Math.Abs(poses[35].LocalPosition.Z + .16f) < .0001f,
            "Each hand follows the whole shaft without twisting the wrist or changing strike peaks or handoffs");
    }

    internal static void CheckJabs(JadeMotionClip clip, string folder, Action<bool, string> check)
    {
        using var doc = JadeStudioCombo.Read(Path.Combine(folder, "bindings.json"));
        var rig = doc.RootElement.GetProperty("bones").EnumerateArray().ToDictionary(n => n.GetProperty("name").GetString()!);
        var rotations = new Quat[clip.BoneNames.Length];
        Vec3 hips = default;
        static Quaternion Rotation(Quat q) => new(q.X, q.Y, q.Z, q.W);
        Vector3 Point(string name, Vector3 p = default)
        {
            for (int i = 0; name != clip.BoneNames[0]; i++)
            {
                if (i >= rig.Count) throw new InvalidDataException("Cycle in arm bindings");
                var node = rig[name];
                int index = Array.IndexOf(clip.BoneNames, name);
                Quat q = index < 0 ? JadeStudioCombo.Rotation(node.GetProperty("rotation").Deserialize<float[]>()!, 0) : rotations[index];
                p = V(JadeStudioCombo.Position(node.GetProperty("position").Deserialize<float[]>()!, 0)) + Vector3.Transform(p, Rotation(q));
                name = node.GetProperty("parent").GetString()!;
            }
            return V(hips) + Vector3.Transform(p, Rotation(rotations[0]));
        }
        float Z(int i)
        {
            var p = clip.WeaponTrack[i];
            return p.LocalPosition.Z + 1.42f * Vector3.Transform(Vector3.UnitZ, Rotation(p.LocalRotation)).Z;
        }
        float gap = 0, step = 0;
        Vector3 lastLeft = default, lastRight = default;
        for (int k = 40; k <= 82; ++k)
        {
            clip.Sample(k * .5f / clip.FrameRate, rotations, out hips, out _, out _, out var pose);
            var axis = Vector3.Transform(Vector3.UnitZ, Rotation(pose.LocalRotation));
            var left = Point("armL1_hand_weapon_socket");
            var right = Point("armR1_mainJoint3_JNT", new(.1223f, .0225f, -.0176f));
            float Gap(Vector3 hand) => Vector3.Cross(hand - V(pose.LocalPosition), axis).Length();
            gap = Math.Max(gap, Math.Max(Gap(left), Gap(right)));
            if (k > 40) step = Math.Max(step, Math.Max(Vector3.Distance(left, lastLeft), Vector3.Distance(right, lastRight)));
            lastLeft = left;
            lastRight = right;
        }
        float second = Z(30) - Z(25), third = Z(41) - Z(35);
        string report = $"Studio jabs travel={second:F3}/{third:F3}m palm gap={gap:F3}m max half-step={step:F3}m";
        check(second is > .22f and < .30f && third is > .33f and < .42f && gap < .02f && step < .105f, report);
        Console.WriteLine(report);
    }

    // A geometric regression replay, deliberately independent of simulated damage. The target's
    // total height includes BOTH round ends. Movement blocked by spacing is lost, never banked.
    internal static void Replay(JadeMotionClip clip, Action<bool, string> check)
    {
        var spec = clip.StudioTiming!;
        var tracks = spec.Studio!;
        JadeStaffPolicy.TryGetDefaultMovementSpec(spec.ActionGuid, out var movement);
        var roots = JadeLiveTuning.BuildAdjustedRootMotion(clip.RootPosition, spec.TotalFrames,
            spec.StartupFrames, spec.ActiveFrames, 0, 0, 1, true,
            JadeStaffPolicy.DefaultExtraForwardMeters(spec.ActionGuid), out _);
        bool spin = spec.ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid;
        bool vault = spec.ActionGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid;
        float[] offsets = vault ? new[] { -.68f, -.25f, 0, .25f, .68f } : new[] { -.25f, 0, .25f };
        float[] heights = spin ? new[] { 1.20f, 1.70f, 2.20f } : new[] { 1.20f, 1.70f };
        int count = 0, covered = 0, marginal = 0, stray = 0;
        foreach (double speed in new[] { .8, 1.0, 1.10, 1.50, 1.75 })
        {
            var regions = JadeStudioCombo.ApplyCadence(spec,
                JadeStaffPolicy.ResolveTimeScaleRegions(spec, JadeStaffPolicy.GetMoveFeelSpec(spec.ActionGuid), speed));
            foreach (float height in heights)
            foreach (float gap in new[] { .95f, 1.25f, 1.55f, 1.75f })
            foreach (float x in offsets)
            foreach (float push in new[] { 0f, .25f })
            {
                int result = Simulate(gap, x, height, push, (float)JadeStaffPolicy.VaultFootColliderRadius);
                ++count;
                // Raw 3D shapes only. Spin's overhead pass is above short targets. Do not
                // assume the engine's additional ground projection or extend-to-owner volume.
                int required = spin ? (height > 2 ? 3 : 1) : 7;
                if ((result & required) == required) ++covered;
                if (vault && result == 7 && Simulate(gap, x, height, push, (float)JadeStaffPolicy.FootColliderRadius) != 7) ++marginal;
            }
            foreach (var (gap, x) in new[] { (7f, 0f), (1.25f, 4f), (-4f, 0f) })
                stray |= Simulate(gap, x, 1.7f, 0, (float)JadeStaffPolicy.VaultFootColliderRadius);

            int Simulate(float distance, float x, float height, float push, float footRadius)
            {
                const float radius = .30f;
                float spacing = .30f + radius + (float)movement.OptimalDistanceToTarget;
                int mask = 0;
                Vector3 root = default, last = default;
                for (double frame = 0; frame < spec.NextAttackStartFrame;)
                {
                    int fi = (int)frame;
                    float t = (float)(frame - fi);
                    Vector3 raw = Vector3.Lerp(V(roots[fi]), V(roots[fi + 1]), t);
                    root += (raw - last) * (float)movement.RootMotionScale;
                    last = raw;
                    root.Z = Math.Min(root.Z, Math.Max(0, distance - spacing));
                    var floor = new Vector3(x, radius, distance) - root;
                    var top = floor + Vector3.UnitY * (height - radius * 2);
                    foreach (var h in spec.HitWindows)
                    {
                        int bit = 1 << h.SubDamageId;
                        if ((mask & bit) != 0 || fi < h.StartFrame || fi > h.EndFrame) continue;
                        var track = h.Part switch
                        {
                            JadeHitPart.RightFoot => tracks.RightFoot,
                            JadeHitPart.LeftFoot => tracks.LeftFoot,
                            _ => clip.WeaponTrack
                        };
                        var pose = WeaponPose6DoF.Lerp(track[fi], track[fi + 1], t);
                        var center = V(pose.LocalPosition);
                        float d2 = h.Part == JadeHitPart.Staff
                            ? BoxDistanceSquared(floor - center, top - center, pose.LocalRotation)
                            : Vector3.DistanceSquared(center, Vector3.Clamp(center, floor, top));
                        float limit = radius + (h.Part == JadeHitPart.Staff ? 0 : footRadius);
                        if (d2 <= limit * limit)
                        {
                            mask |= bit;
                            distance += push;
                        }
                    }
                    frame += regions.First(r => frame < r.EndFrame).BaseLine;
                }
                return mask;
            }
        }
        string report = $"Studio {spec.ClipId} geometric replay {covered}/{count}, far/side/rear mask={stray}" +
            (vault ? $", .50m gains={marginal}" : "");
        check(covered == count && stray == 0, report);
        Console.WriteLine(report);
    }

    private static Vector3 V(Vec3 p) => new(p.X, p.Y, p.Z);

    private static float BoxDistanceSquared(Vector3 low, Vector3 high, Quat rotation)
    {
        var q = JadeStaffPolicy.AlignStaffColliderRotation(rotation);
        var inverse = Quaternion.Inverse(new(q.X, q.Y, q.Z, q.W));
        var a = Vector3.Transform(low, inverse);
        var b = Vector3.Transform(high, inverse);
        var ext = new Vector3((float)JadeStaffPolicy.StaffColliderExtentX, (float)JadeStaffPolicy.StaffColliderExtentY,
            (float)JadeStaffPolicy.StaffColliderExtentZ);
        float D(Vector3 p) => Vector3.DistanceSquared(p, Vector3.Clamp(p, -ext, ext));
        // Distance to a convex box is convex along a segment. Refine to <1 mm.
        for (int i = 0; i < 20; ++i)
        {
            var s = Vector3.Lerp(a, b, 1f / 3);
            var t = Vector3.Lerp(a, b, 2f / 3);
            if (D(s) <= D(t)) b = t; else a = s;
        }
        return Math.Min(D(a), D(b));
    }
}
