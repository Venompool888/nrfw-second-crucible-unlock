#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NRFWJadeStaff;

internal static class StudioComboTests
{
    // Synthetic joints and linear tracks. No local game, exported motion or Studio files required.
    internal static void Run(Action<bool, string> check, Action<Action, string> rejects)
    {
        const string hip = "spineC1_mainJoint1_JNT";
        var names = new List<string> { hip };
        var bindings = new List<object>();
        void Bind(string name, string parent, float x = 0, float z = 0) => bindings.Add(new {
            name, parent, position = new[] { x, 0, z }, scale = new[] { 1, 1, 1 }, rotation = new[] { 0, 0, 0, 1 }
        });
        foreach (string side in new[] { "R", "L" })
        {
            string leg = "leg" + side + "1_mainJoint", foot = "foot" + side + "1_";
            string parent = leg + "Holder_JNT";
            Bind(parent, hip, side == "R" ? -0.25f : 0.25f);
            for (int j = 1; j <= 3; j++)
            {
                string name = leg + j + "_JNT";
                names.Add(name);
                Bind(name, parent);
                parent = name;
            }
            Bind(foot + "ankle_JNT", parent);
            Bind(foot + "heelJoint_JNT", foot + "ankle_JNT", z: -0.064f);
            Bind(foot + "toesJoint_JNT", foot + "ankle_JNT", z: 0.14f);
            Bind(foot + "tipJoint_JNT", foot + "toesJoint_JNT", z: 0.06f);
        }
        while (names.Count < 21) names.Add("joint" + names.Count);

        var frames = Enumerable.Range(0, 255).ToArray();
        var times = frames.Select(f => f / 60.0).ToArray();
        var positions = frames.SelectMany(f => new[] { f / 100f, 1, 0 }).ToArray();
        var rotations = frames.SelectMany(_ => new[] { 0, 0, 0, 1 }).ToArray();
        var tracks = names.Select(n => (object)new { name = n + ".quaternion", type = "quaternion", times, values = rotations })
            .Append(new { name = hip + ".position", type = "vector", times, values = positions }).ToArray();
        var rig = JsonSerializer.SerializeToElement(new { bones = bindings });
        var spans = new[] { (22d,35d), (63,69), (70.49,80), (82.29,100), (130,146), (156.66,166), (176,190.20), (197,206), (211,223) };
        var windows = spans.Select((w,i) => new { startFrame = w.Item1, endFrame = w.Item2,
            target = i < 7 ? "staff" : i == 7 ? "rightFoot" : "leftFoot" }).ToArray();
        double Source(double f) => f <= 47 ? f * 29 / 47 : f <= 94 ? 29 + (f - 47) * 42 / 47 : 71 + (f - 94) * 135 / 160;
        var hitWindows = windows.Select(w => new { a = Source(w.startFrame), b = Source(w.endFrame), w.target }).ToArray();
        var keys = new[] { new { s=0, t=0 }, new { s=29, t=47 }, new { s=71, t=94 }, new { s=206, t=254 } };
        JsonElement Timing() => JsonSerializer.SerializeToElement(new { format = "cerim.retime/1", preset = "finish", keys, hitWindows });
        JsonElement Motion() => JsonSerializer.SerializeToElement(new {
            format = "cerim.motion/1", clip = new { duration = 254 / 60.0, tracks },
            mk11 = new { @char = "JAD", sourceAnim = "B1_B2_B2124", fps = 60, frames = 255, rootMotion = new { times, positions },
                weaponTracks = new { jade_b1_b2_b2124_Staff = new { bone = "Root", times, positions, rotations } } },
            cerimHitWindows = new { format = "cerim.hit-windows/1", fps = 60, windows }
        });
        var bases = new[] { JadeStaffPolicy.DefaultB1Spec, JadeStaffPolicy.DefaultB2Spec, JadeStaffPolicy.DefaultB2124Spec };
        var src = bases.Select(s => new JadeMotionClip {
            ClipId = s.ClipId, FrameCount = s.TotalFrames, BoneNames = names.ToArray(),
            HipsLocalPosition = new Vec3[s.TotalFrames], RootPosition = new Vec3[s.TotalFrames], RootYawDeg = new float[s.TotalFrames],
            BoneLocalRotations = Enumerable.Repeat(Quat.Identity, s.TotalFrames * names.Count).ToArray(),
            WeaponTrack = Enumerable.Repeat(new WeaponPose6DoF(Vec3.Zero, Quat.Identity, Vec3.One, true), s.TotalFrames).ToArray(),
        }).ToArray();
        JadeMotionClip[] Import() => JadeStudioCombo.Import(Motion(), Timing(), rig, src[0], src[1], src[2]);
        var clips = Import();
        var specs = clips.Select((c,i) => JadeStaffPolicy.ResolveTimingFromClip(c, bases[i])).ToArray();
        check(JadeStaffPolicy.TryResolveB1(clips[0], clips[1], out var b1) && b1.NextAttackStartFrame == 47, "Studio B1 joins on F47");
        check(specs[1].NextAttackStartFrame == 54 && specs[2].Studio!.Start == 101, "Studio B2 owns entire cross-boundary hit");
        check(specs[2].NextAttackStartFrame == 123 && specs[2].TotalFrames == 153, "Studio last kick protected until F224, full F254 recovery");
        var absolute = specs.SelectMany(s => s.HitWindows.Select(h => (s.Studio!.Start + h.StartFrame, s.Studio.Start + h.EndFrame)));
        check(absolute.SequenceEqual(new[] { (22,35),(63,69),(71,80),(83,100),(130,146),(157,166),(176,190),(197,206),(211,223) }),
            "Studio nine inclusive windows stay in output time");
        for (int i = 0; i < 3; i++)
        {
            var s = specs[i];
            var feel = JadeStaffPolicy.GetMoveFeelSpec(s.ActionGuid);
            var region = JadeStaffPolicy.ResolveTimeScaleRegions(s, feel).Single();
            check(region.BaseLine == 1 && region.StartFrame == 0 && region.EndFrame == s.TotalFrames &&
                JadeStaffPolicy.ResolveTimeScaleRegions(s, feel, 1.25).Single().BaseLine == 1.25, "Studio speed is applied once");
            check(s.QueueStartFrame < s.NextAttackStartFrame && s.HitWindows[^1].EndFrame < s.NextAttackStartFrame &&
                s.InterruptAllFrame < s.TotalFrames, "Studio queue, strike and cancel order");
            check(s.HitWindows.Select(h => h.SubDamageId).SequenceEqual(Enumerable.Range(0, s.HitWindows.Length)), "Studio independent contacts");
            check(Math.Abs(s.HitWindows.Sum(h => 1 + h.DamageCompoundingMod) - bases[i].HitWindows.Sum(h => 1 + h.DamageCompoundingMod)) < 1e-6,
                "Studio preserves total damage multiplier");
            if (i == 2) continue;
            int cut = s.NextAttackStartFrame;
            check(clips[i].WeaponTrack[cut] == clips[i+1].WeaponTrack[0] && clips[i].RootPosition[cut] == clips[i+1].RootPosition[0] &&
                clips[i].HipsLocalPosition[^1] == src[i].HipsLocalPosition[^1], "Studio shared cut and tap recovery");
        }
        var last = specs[2].HitWindows;
        check(last[3].Part == JadeHitPart.RightFoot && !last[3].KnockDown && last[4].Part == JadeHitPart.LeftFoot && last[4].KnockDown,
            "Studio right then left, only left knocks down");
        var feet = specs[2].Studio!;
        check(Math.Abs(feet.RightFoot[96].LocalPosition.X + 1.72f) < 1e-5 &&
            Math.Abs(feet.LeftFoot[110].LocalPosition.X + 2.36f) < 1e-5, "Studio root-relative mirrored feet without root travel twice");
        check(!src.Any(c => c.StudioTiming != null) && src[0].HipsLocalPosition[0] == Vec3.Zero, "Studio keeps base clips intact");
        windows[7] = windows[7] with { target = "staff" };
        rejects(() => Import(), "Studio rejects old staff and new foot mixed pair");
        windows[7] = windows[7] with { target = "rightFoot" };
        keys[1] = keys[1] with { t = 48 };
        rejects(() => Import(), "Studio rejects stale retime anchors");
        keys[1] = keys[1] with { t = 47 };
        times[200] = times[199];
        rejects(() => Import(), "Studio rejects damaged sample times");
    }
}
