#nullable enable
using System;
using System.Linq;
using System.Numerics;
using NRFWJadeStaff;

internal static class StaffTrailTests
{
    internal static void Check(JadeStaffBeats jabs, JadeStaffBeats spin, JadeStaffBeats finish, Action<bool, string> check)
    {
        var trail = new JadeStaffTrail();
        check(JadeEmerald.Flow(jabs, 16) == JadeFlow.Strike && JadeEmerald.Flow(jabs, 21) == JadeFlow.Quiet &&
            JadeEmerald.Flow(spin, 30) == JadeFlow.Strike && JadeEmerald.Flow(finish, 12) == JadeFlow.Strike &&
            JadeEmerald.Flow(finish, 30) == JadeFlow.Quiet && JadeEmerald.Flow(finish, 47) == JadeFlow.Quiet &&
            JadeEmerald.Flow(default, 0) == JadeFlow.Rest, "Both jade ends pulse on staff beats and settle before feet");
        void Step(JadeStaffBeats beats, int request, float frame, float t, float x)
        {
            var pos = Vector3.UnitX * x;
            trail.Step(beats, request, frame, t, pos + Vector3.UnitZ, pos - Vector3.UnitZ);
        }
        Step(jabs, 1, 11, 0, 0);
        Step(jabs, 1, 13, .02f, .2f);
        check(trail.Count == 0, "No mint flash while deciding tap versus hold");
        check(jabs[0].DrawsTrail(20) && jabs[1].DrawsTrail(30) && jabs[2].DrawsTrail(41) &&
            !jabs[0].DrawsTrail(21) && !jabs[1].DrawsTrail(32), "Each extension peak has a visible tip with a clean gap after it");
        Step(jabs, 1, 16, .05f, .8f);
        int count = trail.Count;
        check(count > 2 && Enumerable.Range(0, count).All(i => trail[i].Position.Z > .8f),
            "Jab particles follow only the forward tip");
        Step(jabs, 1, 16, .05f, .8f);
        check(trail.Count == count, "Repeated pose does not double emit");
        Step(jabs, 1, 16, .32f, .8f);
        check(trail.Count == 0, "A stationary staff cannot continuously generate particles");
        Step(spin, 2, 27, .34f, 0);
        Step(spin, 2, 29, .36f, .6f);
        check(trail.Count > 5 && Enumerable.Range(0, trail.Count).Any(i => trail[i].Position.Z < -.8f),
            "Both tips mark a small sweep");
        Step(spin, 2, 31, .38f, 11);
        check(trail.Count == 0, "Never bridge a teleport");
        Step(spin, 2, 32, .39f, 11.5f);
        Step(spin, 3, 34, .42f, 11.7f);
        check(trail.Count == 0, "Another request clears stale particles");
        Step(spin, 3, 36, .45f, 12.2f);
        Step(spin, 3, 33, .48f, 12.0f);
        check(trail.Count == 0, "Prediction rewind breaks the arc");
        for (int i = 25; i < 57; ++i)
            Step(finish, 4, i, 1 + i * .01f, i * .1f);
        check(trail.Count == 0, "Pole plant and both feet never emit a floating staff arc");
        var sprite = JadeStaffTrail.Sprite();
        check(sprite.Length == 4 * JadeStaffTrail.Width * JadeStaffTrail.Width && sprite[3] == 0 &&
            sprite[(JadeStaffTrail.Width + 1) * JadeStaffTrail.Width * 2 + 3] > 245,
            "Round sprite has a soft transparent rim and luminous center");
    }

    internal static void Replay(JadeMotionClip[] combo, Action<bool, string> check)
    {
        int peak = 0;
        foreach (double speed in new[] { .8, 1.10, 1.75 })
        foreach (int hz in new[] { 30, 60, 120 })
        foreach (var clip in combo.Skip(1))
        {
            var spec = clip.StudioTiming!;
            var beats = JadeStaffBeats.From(spec);
            var trail = new JadeStaffTrail();
            var regions = JadeStudioCombo.ApplyCadence(spec, JadeStaffPolicy.ResolveTimeScaleRegions(
                spec, JadeStaffPolicy.GetMoveFeelSpec(spec.ActionGuid), speed));
            int seen = 0;
            float now = 0;
            for (float frame = 0; frame < spec.TotalFrames - 1; now += 1f / hz)
            {
                int i = (int)frame;
                var p = WeaponPose6DoF.Lerp(clip.WeaponTrack[i], clip.WeaponTrack[i + 1], frame - i);
                var q = p.LocalRotation;
                var offset = Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(new(q.X, q.Y, q.Z, q.W))) * 1.4f;
                var center = new Vector3(p.LocalPosition.X, p.LocalPosition.Y, p.LocalPosition.Z);
                trail.Step(beats, 1, frame, now, center + offset, center - offset);
                peak = Math.Max(peak, trail.Count);
                for (int b = 0; b < beats.Count; ++b)
                    if (beats[b].DrawsTrail(frame) && trail.Count > 0) seen |= 1 << b;
                frame += (float)regions.First(r => frame < r.EndFrame).BaseLine * 60f / hz;
            }
            int wanted = spec.ActionGuid == JadeStaffPolicy.ActionJadeB2Guid ? 7 : beats.Count == 2 ? 3 : 1;
            check(seen == wanted && trail.Count == 0, $"Trail covers only staff windows and clears at rest ({clip.ClipId}, {hz} Hz, {speed}x)");
        }
        check(peak > 12 && peak < JadeStaffTrail.Capacity, "Real Studio take fits in the fixed particle budget");
        Console.WriteLine($"Studio staff trail replay 30/60/120 Hz peak={peak}/{JadeStaffTrail.Capacity}");
    }
}
