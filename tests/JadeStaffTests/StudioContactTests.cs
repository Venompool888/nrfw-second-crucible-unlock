#nullable enable
using System;
using System.Linq;
using System.Numerics;
using NRFWJadeStaff;

internal static class StudioContactTests
{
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
