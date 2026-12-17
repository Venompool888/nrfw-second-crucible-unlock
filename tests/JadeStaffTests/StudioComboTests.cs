#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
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
        names.Add("armR1_mainJoint3_JNT");
        while (names.Count < 21) names.Add("joint" + names.Count);

        var frames = Enumerable.Range(0, 255).ToArray();
        var times = frames.Select(f => f / 60.0).ToArray();
        var positions = frames.SelectMany(f => new[] { f / 100f, 1, 0 }).ToArray();
        var rotations = frames.SelectMany(_ => new[] { 0, 0, 0, 1 }).ToArray();
        var tracks = names.Select(n => (object)new { name = n + ".quaternion", type = "quaternion", times, values = rotations })
            .Append(new { name = hip + ".position", type = "vector", times, values = positions }).ToArray();
        var rig = JsonSerializer.SerializeToElement(new { bones = bindings });
        JadeRunTests.Run(names.ToArray(), rig, check, rejects);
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
        var bases = new[]
        {
            JadeStaffPolicy.DefaultB1Spec,
            JadeStaffPolicy.DefaultB2Spec,
            JadeStaffPolicy.DefaultB2124Spec,
            JadeStaffPolicy.DefaultB2124KicksSpec,
        };
        var src = bases.Take(3).Select(s => new JadeMotionClip {
            ClipId = s.ClipId, FrameCount = s.TotalFrames, BoneNames = names.ToArray(),
            HipsLocalPosition = new Vec3[s.TotalFrames], RootPosition = new Vec3[s.TotalFrames], RootYawDeg = new float[s.TotalFrames],
            BoneLocalRotations = Enumerable.Repeat(Quat.Identity, s.TotalFrames * names.Count).ToArray(),
            WeaponTrack = Enumerable.Repeat(new WeaponPose6DoF(Vec3.Zero, Quat.Identity, Vec3.One, true), s.TotalFrames).ToArray(),
        }).ToArray();
        JadeMotionClip[] Import() => JadeStudioCombo.Import(Motion(), Timing(), rig, src[0], src[1], src[2]);
        var clips = Import();
        check(clips.Length == 4, "Studio 254F splits into 4 controllable combo clips (B1, B2, Spin, Kicks)");
        var specs = clips.Select((c,i) => JadeStaffPolicy.ResolveTimingFromClip(c, bases[i])).ToArray();

        // 1. Cut boundaries & pose/root continuity across all 3 handoffs (F47, F101, F167) + recovery tails
        check(JadeStaffPolicy.TryResolveB1(clips[0], clips[1], out var b1) && b1.NextAttackStartFrame == 47, "Studio B1 joins on F47");
        check(specs[1].NextAttackStartFrame == 54 && specs[2].Studio!.Start == 101, "Studio B2 owns entire cross-boundary hit (F101)");
        check(specs[2].NextAttackStartFrame == 66 && specs[2].TotalFrames == 94 && specs[3].Studio!.Start == 167,
            "Studio Spin ends at F167 (local 66) with 28F grounded recovery tail (TotalFrames=94)");
        check(specs[3].NextAttackStartFrame == 57 && specs[3].TotalFrames == 87 &&
            specs[3].InterruptActionFrame == 63 && specs[3].EarlyDodgeCancelFrame == 61,
            "Studio Kicks loops at F224 (local F57), delays Dodge cancel (+4F) to F61 and other actions (+6F) to F63");
        check(specs[3].InterruptMoveFrame == 87 && specs[3].InterruptAllFrame == 87,
            "Held movement must not end Kicks at F241 or via the catch-all at F245 before F254");
        check(specs[2].InterruptMoveFrame == 94 && specs[2].InterruptAllFrame == 94,
            "Unqueued Spin keeps all 28 recovery frames if the fourth attack cannot start");
        foreach (var spec in specs)
            check(JadePoseBlend.ComputeBlendOutSeconds(spec, spec.TotalFrames / 60f, 60) == 0,
                $"{spec.ClipId} must not fade its final 11 frames into the native pose before playback ends");
        check(specs[0].StaminaCost == 12 && specs[1].StaminaCost == 14 && specs[2].StaminaCost == 8 && specs[3].StaminaCost == 10,
            "Studio 4-stage stamina costs are 12 / 14 / 8 / 10 (total 44)");
        check(specs.All(s => s.QueueStartFrame == 2),
            "Studio opens early AllowActionQueueing at F2 (~33ms) on all 4 stages (zero dead zone)");
        check(specs[0].EarlyDodgeCancelFrame == 43 && specs[1].EarlyDodgeCancelFrame == 54 &&
            specs[2].EarlyDodgeCancelFrame == 66 && specs[3].EarlyDodgeCancelFrame == 61,
            "Studio shifts early Dodge|QuickDodge cancel past signature hits (43 / 54 / 66 / 61)");

        // Leg-only bindings keep the original fallback. A complete grip chain
        // must affect only the unqueued part of Spin, never the fourth action.
        var spinClip = clips[2];
        check(spinClip.FrameCount == 95 &&
            spinClip.RootPosition.Skip(66).All(r => r == spinClip.RootPosition[66]) &&
            spinClip.WeaponTrack.All(w => w.Visible) &&
            spinClip.HipsLocalPosition[^1] == clips[3].HipsLocalPosition[^1] &&
            spinClip.WeaponTrack[^1] == clips[3].WeaponTrack[^1],
            "Without hand bindings the original F167 tail remains playable");
        var legRig = rig;
        Bind("armL1_hand_weapon_socket", "armL1_mainJoint3_JNT", x: .12f);
        Bind("armR1_mainJoint3_JNT", "holder", x: .12f);
        Bind("holder", hip);
        rig = JsonSerializer.SerializeToElement(new { bones = bindings });
        var guard = Import();
        SpinRecoveryTests.CheckClock(guard[2], check);
        check(guard[2].TwoHandedRecovery && guard.Count(c => c.TwoHandedRecovery) == 1 &&
            guard[2].WeaponTrack[^1].LocalPosition.Z == JadeSpinRecovery.RestGrip &&
            guard[2].RootPosition.SequenceEqual(spinClip.RootPosition) &&
            guard[2].WeaponTrack.Take(67).SequenceEqual(spinClip.WeaponTrack.Take(67)) &&
            guard[3].WeaponTrack.SequenceEqual(clips[3].WeaponTrack) &&
            guard[3].BoneLocalRotations.SequenceEqual(clips[3].BoneLocalRotations),
            "Spin stop preserves the complete motor curve, all hits, the F167 handoff and the full Stage 4 take");
        foreach (var broken in new object[] {
            new { name = "holder", position = new float[3] },
            new { name = "holder", parent = hip, position = new float[1] },
            new { name = "holder", parent = hip, position = new float[3], rotation = new float[4] },
            new { name = "holder", parent = "holder", position = new float[3], rotation = new[] { 0, 0, 0, 1 } },
        })
        {
            rig = JsonSerializer.SerializeToElement(new { bones = bindings.SkipLast(1).Append(broken) });
            var fallback = Import();
            check(!fallback[2].TwoHandedRecovery && fallback[2].WeaponTrack.SequenceEqual(spinClip.WeaponTrack) &&
                fallback[3].WeaponTrack.SequenceEqual(clips[3].WeaponTrack), "Optional broken hand binding keeps all four taps");
        }
        rig = legRig;
        SpinRecoveryTests.CheckReturn(check);

        var absolute = specs.SelectMany(s => s.HitWindows.Select(h => (s.Studio!.Start + h.StartFrame, s.Studio.Start + h.EndFrame)));
        check(absolute.SequenceEqual(new[] { (22,35),(63,69),(71,80),(83,100),(130,146),(157,166),(176,190),(197,206),(211,223) }),
            "Studio nine inclusive windows stay in output time across 4 stages (1+3+2+3)");

        for (int i = 0; i < 4; i++)
        {
            var s = specs[i];
            var feel = JadeStaffPolicy.GetMoveFeelSpec(s.ActionGuid);
            var region = JadeStaffPolicy.ResolveTimeScaleRegions(s, feel).Single();
            check(region.BaseLine == 1 && region.StartFrame == 0 && region.EndFrame == s.TotalFrames &&
                JadeStaffPolicy.ResolveTimeScaleRegions(s, feel, 1.25).Single().BaseLine == 1.25, "Studio speed is applied once");
            check(s.QueueStartFrame < s.NextAttackStartFrame && s.HitWindows[^1].EndFrame < s.NextAttackStartFrame &&
                s.EarlyDodgeCancelFrame > 0 && s.EarlyDodgeCancelFrame <= s.InterruptActionFrame &&
                s.InterruptActionFrame < s.InterruptMoveFrame &&
                (i < 2 ? s.InterruptMoveFrame < s.InterruptAllFrame && s.InterruptAllFrame < s.TotalFrames
                       : s.InterruptMoveFrame == s.TotalFrames && s.InterruptAllFrame == s.TotalFrames),
                "Studio queue, strike, dodge-cancel and recovery order");
            check(s.HitWindows.Select(h => h.SubDamageId).SequenceEqual(Enumerable.Range(0, s.HitWindows.Length)), "Studio independent contacts");

            // Snap-then-lock steering (Bible Rule 3): high startup snap (>=1.20), grounded lock-off during strikes (<=0.25)
            var steerKeys = JadeStaffPolicy.BuildMultiPeakSteeringKeys(s.Studio!.Steering, s.TotalFrames, s.StartupFrames);
            var startupSteer = steerKeys.Where(k => k.Frame < s.StartupFrames).ToArray();
            var strikeSteer = steerKeys.Where(k => s.HitWindows.Any(h => k.Frame == h.StartFrame || k.Frame == h.EndFrame)).ToArray();
            check(startupSteer.Length >= 2 && startupSteer.All(k => k.Value >= 1.20) &&
                  strikeSteer.Length >= 2 && strikeSteer.All(k => k.Value <= 0.25),
                $"Studio stage {i} applies snap-then-lock steering (startup >=1.20, active strikes <=0.25)");
            if (i == 3)
            {
                var relock1 = steerKeys.Where(k => k.Frame >= 24 && k.Frame <= 29).ToArray();
                var relock2 = steerKeys.Where(k => k.Frame >= 40 && k.Frame <= 43).ToArray();
                check(relock1.Any(k => k.Value >= 0.90) && relock2.Any(k => k.Value >= 0.90),
                    "Studio Kicks provides mid-air/pole-plant re-lock steering peaks before both RightFoot and LeftFoot");
            }

            if (i < 3)
            {
                int cut = s.NextAttackStartFrame;
                check(s.Studio!.Start + cut == specs[i + 1].Studio!.Start, $"Studio stage {i} -> {i + 1} satisfies AlignedStart");
                check(clips[i].WeaponTrack[cut] == clips[i + 1].WeaponTrack[0] &&
                    clips[i].RootPosition[cut] == clips[i + 1].RootPosition[0] &&
                    clips[i].HipsLocalPosition[cut] == clips[i + 1].HipsLocalPosition[0],
                    $"Studio shared cut pose/weapon/root exact match at stage {i} -> {i + 1}");
            }
            if (i < 2)
                check(clips[i].HipsLocalPosition[^1] == src[i].HipsLocalPosition[^1], "Studio tap recovery ends on standalone idle");
        }

        // Total damage conservation: Spin (1.17x) + Kicks (1.83x) == 3.00x (exact match to DefaultB2124Spec)
        double spinDmg = specs[2].HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod);
        double kicksDmg = specs[3].HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod);
        check(Math.Abs(spinDmg - 1.17) < 1e-6 && Math.Abs(kicksDmg - 1.83) < 1e-6 &&
            Math.Abs(spinDmg + kicksDmg - bases[2].HitWindows.Sum(h => 1.0 + h.DamageCompoundingMod)) < 1e-6,
            "Studio Spin (1.17x) + Kicks (1.83x) preserves exact 3.00x total damage multiplier");

        check(!JadeStudioCombo.UseColliderCurves(specs[0], clips[0]) &&
            !JadeStudioCombo.UseColliderCurves(JadeStaffPolicy.DefaultB2Spec, null) &&
            clips.Skip(1).All(c => JadeStudioCombo.UseColliderCurves(c.StudioTiming!, c)),
            "Only the three Studio staff attacks replace the donor animation with collider curves");
        rejects(() => JadeStudioCombo.UseColliderCurves(specs[1], null), "Missing staff track cannot replace the donor");
        rejects(() => JadeStudioCombo.UseColliderCurves(specs[3] with {
            Studio = specs[3].Studio! with { LeftFoot = Array.Empty<WeaponPose6DoF>() } }, clips[3]),
            "Missing left foot cannot silently erase a hit");
        check(specs[3].HitWindows.Select(h => JadeStudioCombo.ColliderId(specs[3], h.Part)).SequenceEqual(new[] {
                JadeStaffPolicy.RightBladeColliderIdGuid, JadeStaffPolicy.VaultFootColliderIdGuid, JadeStaffPolicy.VaultFootColliderIdGuid }) &&
            JadeStudioCombo.ColliderId(JadeStaffPolicy.DefaultB2124Spec, JadeHitPart.LeftFoot) == JadeStaffPolicy.FootColliderIdGuid &&
            JadeStaffPolicy.IsFootCollider(JadeStaffPolicy.VaultFootColliderIdGuid) &&
            !JadeStaffPolicy.IsFootCollider(JadeStaffPolicy.ThrustTipColliderIdGuid) &&
            JadeStaffPolicy.VaultFootColliderRadius == .5 && JadeStaffPolicy.FootColliderRadius == .45,
            "Vault feet share the .50m foot slot, never the .45m run or live thrust-tip slots");
        // Stage 3 has 2 staff hits (no foot tracks); Stage 4 has 2nd sweep + RightFoot + LeftFoot (only left knocks down)
        check(specs[2].HitWindows.Length == 2 && specs[2].HitWindows.All(h => h.Part == JadeHitPart.Staff && !h.KnockDown) &&
            specs[2].Studio!.RightFoot.Length == 0 && specs[2].Studio!.LeftFoot.Length == 0,
            "Stage 3 Spin owns 2 staff spins and zero foot tracks");
        var kickHits = specs[3].HitWindows;
        StudioContactTests.CheckDraws(check);
        CheckContactTrace(specs[3], check);
        StaffBeatsTests.Check(specs, check);
        check(kickHits.Length == 3 &&
            kickHits[0].Part == JadeHitPart.Staff && !kickHits[0].KnockDown &&
            kickHits[1].Part == JadeHitPart.RightFoot && !kickHits[1].KnockDown &&
            kickHits[2].Part == JadeHitPart.LeftFoot && kickHits[2].KnockDown,
            "Stage 4 Kicks owns 2nd sweep + right then left foot, only left knocks down");
        var feet = specs[3].Studio!;
        check(Math.Abs(feet.RightFoot[30].LocalPosition.X + 1.72f) < 1e-5 &&
            Math.Abs(feet.LeftFoot[44].LocalPosition.X + 2.36f) < 1e-5,
            "Studio Stage 4 root-relative mirrored feet at local F30 (abs 197) and F44 (abs 211)");
        check(!src.Any(c => c.StudioTiming != null) && src[0].HipsLocalPosition[0] == Vec3.Zero, "Studio keeps base clips intact");

        CheckCadence(specs, check);
        CheckStaffLengths(specs, check);
        CheckRecovery(clips, check);

        // Custom-timing export disables curated cadence while preserving 4-stage import and early queue
        windows[4] = windows[4] with { startFrame = 131 };
        hitWindows[4] = hitWindows[4] with { a = Source(131) };
        var edited = Import().Select(c => c.StudioTiming!).ToArray();
        check(edited.Length == 4 && edited.All(s => !s.Studio!.UseComboCadence),
            "Studio custom timing disables curated cadence across all four actions");
        check(edited[2].InterruptMoveFrame == 73 && edited[2].InterruptAllFrame == 79 &&
            edited[3].InterruptMoveFrame == 79 && edited[3].InterruptAllFrame == 83,
            "Custom timing retains the original movement and general cancel offsets");
        check(edited.All(s => JadePoseBlend.ComputeBlendOutSeconds(s, s.TotalFrames / 60f, 60) > 0),
            "Custom timing keeps its natural blend-out");
        var editedSpeed = JadeStaffPolicy.ResolveTimeScaleRegions(edited[0], JadeStaffPolicy.GetMoveFeelSpec(edited[0].ActionGuid));
        check(ReferenceEquals(editedSpeed, JadeStudioCombo.ApplyCadence(edited[0], editedSpeed)),
            "Studio custom timing leaves authored speed unchanged in ApplyCadence");
        windows[4] = windows[4] with { startFrame = 130 };
        hitWindows[4] = hitWindows[4] with { a = Source(130) };

        windows[7] = windows[7] with { target = "staff" };
        rejects(() => Import(), "Studio rejects old staff and new foot mixed pair");
        windows[7] = windows[7] with { target = "rightFoot" };
        keys[1] = keys[1] with { t = 48 };
        rejects(() => Import(), "Studio rejects stale retime anchors");
        keys[1] = keys[1] with { t = 47 };
        times[200] = times[199];
        rejects(() => Import(), "Studio rejects damaged sample times");

        bool charge = Environment.GetEnvironmentVariable("NRFW_TEST_JADE_CHARGE") == "1";
        if (charge || Environment.GetEnvironmentVariable("NRFW_TEST_JADE_STUDIO254") == "1")
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string assetsDir = Path.Combine(local, "NRFW", "JadeStaffAssets");
            string? b1Path = JadeAssetPathResolver.ResolveB1Motion(assetsDir, local);
            check(!string.IsNullOrEmpty(b1Path), "Local jade_b1.jmotion found via JadeAssetPathResolver");
            var realB1 = JadeMotionFormat.ReadFile(b1Path!);
            var realB2 = JadeMotionFormat.ReadFile(Path.Combine(assetsDir, "motions", "jade_b2.jmotion"));
            var realB2124 = JadeMotionFormat.ReadFile(Path.Combine(assetsDir, "motions", "jade_b2124.jmotion"));
            var realCombo = JadeStudioCombo.Load(JadeStudioCombo.DirectoryFor(local), realB1, realB2, realB2124);
            CheckRecovery(realCombo, check);
            SpinRecoveryTests.Replay(realCombo[2], JadeStudioCombo.DirectoryFor(local), check);
            if (charge) ChargeGripTests.Replay(realCombo, realB1, realB2, assetsDir, JadeStudioCombo.DirectoryFor(local), check);
            check(realCombo.Length == 4 && realCombo.All(c => c.StudioTiming?.Studio?.UseComboCadence == true),
                "Local real Studio 254F export loads cleanly into 4 stages with cadence active");
            for (int i = 0; i < 4; i++)
            {
                var stSpec = realCombo[i].StudioTiming!;
                double extraFwd = JadeStaffPolicy.DefaultExtraForwardMeters(stSpec.ActionGuid);
                check(JadeStaffPolicy.TryGetDefaultMovementSpec(stSpec.ActionGuid, out var mvSpec),
                    $"Local Studio 254F stage {i} resolves default Movement spec");
                var zeroExtra = JadeLiveTuning.BuildAdjustedRootMotion(
                    realCombo[i].RootPosition, stSpec.TotalFrames,
                    stSpec.StartupFrames, stSpec.ActiveFrames,
                    0, 0, 1.0, clampBackwardRm: true, 0.0, out _);
                var adjusted = JadeLiveTuning.BuildAdjustedRootMotion(
                    realCombo[i].RootPosition, stSpec.TotalFrames,
                    stSpec.StartupFrames, stSpec.ActiveFrames,
                    0, 0, 1.0, clampBackwardRm: true, extraFwd, out double deltaZ);
                bool nonDecreasing = true;
                for (int f = 1; f < adjusted.Length; f++)
                    if (adjusted[f].Z < adjusted[f - 1].Z - 1e-6f) nonDecreasing = false;
                int lungeEnd = Math.Clamp(stSpec.StartupFrames + stSpec.ActiveFrames, 1, stSpec.TotalFrames);
                bool strictlyAdvancingActive = true;
                for (int f = 1; f <= lungeEnd; f++)
                    if (adjusted[f].Z <= adjusted[f - 1].Z) strictlyAdvancingActive = false;
                float extraAtEnd = adjusted[stSpec.TotalFrames].Z - zeroExtra[stSpec.TotalFrames].Z;
                float extraAtLungeEnd = adjusted[lungeEnd].Z - zeroExtra[lungeEnd].Z;
                bool zeroExtraRecoveryDrift = MathF.Abs(extraAtEnd - extraAtLungeEnd) < 1e-4f &&
                    MathF.Abs(extraAtEnd - (float)extraFwd) < 1e-3f;
                double scaledZ = deltaZ * mvSpec.RootMotionScale;
                check(nonDecreasing && strictlyAdvancingActive && zeroExtraRecoveryDrift && scaledZ > 1.20,
                    $"Local Studio 254F stage {i} advances strictly through lunge with zero extra recovery drift (unscaled={deltaZ:F3}m, scaled={scaledZ:F3}m)");
            }
            CheckKicks3DOverlap(realCombo[3], check);
            StudioContactTests.CheckJabs(realCombo[1], JadeStudioCombo.DirectoryFor(local), check);
            foreach (var stage in realCombo.Skip(1)) StudioContactTests.Replay(stage, check);
            StaffTrailTests.Replay(realCombo, check);
            Console.WriteLine("Studio 254F local export validated across all 4 stages.");
        }
    }

    private static void CheckRecovery(JadeMotionClip[] clips, Action<bool, string> check)
    {
        static bool Close(Vec3 a, Vec3 b) => MathF.Abs(a.X - b.X) < 1e-4f &&
            MathF.Abs(a.Y - b.Y) < 1e-4f && MathF.Abs(a.Z - b.Z) < 1e-4f;
        static bool SameRotation(Quat a, Quat b) =>
            MathF.Abs(a.X*b.X + a.Y*b.Y + a.Z*b.Z + a.W*b.W) > 0.9999f;
        foreach (var (index, lastDisplayed) in new[] { (2, 93), (2, 73), (3, 74), (3, 86) })
        {
            var clip = clips[index];
            var bones = new Quat[clip.BoneNames.Length];
            foreach (int hz in new[] { 30, 60, 120 })
            {
                float dt = 1f / hz, time = lastDisplayed / clip.FrameRate;
                var blend = new JadePoseBlend();
                blend.BeginRelease(WeaponPose6DoF.Hidden, 1, JadePoseBlend.IdleRelease);
                bool full = true;
                for (int n = 0; n < hz && time < clip.DurationSeconds; n++)
                {
                    float previous = time;
                    full &= blend.AdvanceRelease(dt, clip, ref time) == 1 && time > previous;
                }
                clip.Sample(time, bones, out var hips, out _, out _, out var staff);
                float fade = blend.AdvanceRelease(dt, clip, ref time);
                check(full && time == clip.DurationSeconds && fade > 0 && fade < 1 &&
                    Close(hips, clip.HipsLocalPosition[^1]) && Close(staff.LocalPosition, clip.WeaponTrack[^1].LocalPosition) &&
                    SameRotation(staff.LocalRotation, clip.WeaponTrack[^1].LocalRotation) &&
                    bones.Select((q,j) => SameRotation(q, clip.BoneLocalRotations[(clip.FrameCount - 1) * bones.Length + j])).All(b => b),
                    $"{clip.ClipId} at {hz} Hz shows full end pose from F{lastDisplayed} before the idle fade");
                for (int n = 0; n < hz; n++) fade = blend.AdvanceRelease(dt, clip, ref time);
                check(fade == 0, "Completed recovery releases the native pose");
            }
        }

        var interrupted = new JadePoseBlend();
        check(!JadePoseBlend.InGripRecovery(clips[2], 40f/60) &&
            JadePoseBlend.InGripRecovery(clips[2], 93f/60) && JadePoseBlend.InGripRecovery(clips[3], 85f/60) &&
            !JadePoseBlend.InGripRecovery(clips[1], 61f/60) && JadePoseBlend.InGripRecovery(clips[1], clips[1].DurationSeconds),
            "Protected recoveries wait for their final frame; walk-cancellable B2 uses grip handoff only when naturally completed");
        float spinTime = 73f / 60;
        interrupted.BeginRelease(WeaponPose6DoF.Hidden, 1, JadePoseBlend.IdleRelease);
        interrupted.AdvanceRelease(1f / 60, clips[2], ref spinTime);
        float atDodge = spinTime;
        interrupted.BeginRelease(WeaponPose6DoF.Hidden, 1, JadePoseBlend.ActionCancelRelease);
        check(interrupted.AdvanceRelease(JadePoseBlend.ActionCancelRelease, null, ref spinTime) == 0 &&
            spinTime == atDodge, "A real native action stops visual follow-through immediately");

        // A fade that started before recovery must not revive when it crosses F64.
        spinTime = 61f / 60;
        interrupted.BeginRelease(WeaponPose6DoF.Hidden, 1, JadePoseBlend.IdleRelease);
        float previousWeight = 1;
        bool monotone = true;
        int releaseFrames = (int)MathF.Ceiling(JadePoseBlend.IdleRelease * 60f) + 1;
        for (int n = 0; n < releaseFrames; n++)
        {
            float weight = interrupted.AdvanceRelease(1f / 60, clips[2], ref spinTime);
            monotone &= weight <= previousWeight;
            previousWeight = weight;
        }
        check(monotone && previousWeight == 0, "An early interruption cannot re-enter full-weight recovery");
    }

    private static void CheckCadence(JadeActionTimingSpec[] specs, Action<bool, string> check)
    {
        JadeTimeScaleRegionSpec[] Schedule(JadeActionTimingSpec s, double multiplier = 1, bool b2IsOpener = true) =>
            JadeStudioCombo.ApplyCadence(s, JadeStaffPolicy.ResolveTimeScaleRegions(
                s, JadeStaffPolicy.GetMoveFeelSpec(s.ActionGuid), multiplier), b2IsOpener);
        var regions = specs.Select(s => Schedule(s)).ToArray();

        static double DurationMs(JadeTimeScaleRegionSpec[] sched, int upToFrame)
        {
            double ticks = 0;
            foreach (var r in sched)
                ticks += Math.Max(0, Math.Min(upToFrame, r.EndFrame) - r.StartFrame) / r.BaseLine;
            return ticks * 1000.0 / 60.0;
        }

        // Smooth responsive tap durations (~440ms..890ms, zero 1.47s lock)
        double b1Ms = DurationMs(regions[0], specs[0].NextAttackStartFrame);
        double b2Ms = DurationMs(regions[1], specs[1].NextAttackStartFrame);
        double spinMs = DurationMs(regions[2], specs[2].NextAttackStartFrame);
        double kicksMs = DurationMs(regions[3], specs[3].NextAttackStartFrame);
        check(b1Ms is > 500 and < 600, $"Studio B1 responsive cadence (~554ms, actual={b1Ms:F1}ms)");
        check(b2Ms is > 600 and < 700, $"Studio B2 responsive cadence (~692ms, actual={b2Ms:F1}ms)");
        foreach (bool opener in new[] { true, false })
        {
            var b2 = Schedule(specs[1], 1.10, b2IsOpener: opener);
            double[] onsets = specs[1].HitWindows.Select(h => DurationMs(b2, h.StartFrame)).ToArray();
            check(onsets[1] - onsets[0] is > 102 and < 111 && onsets[2] - onsets[1] is > 150 and < 160,
                $"At 1.10x the three jabs have distinct pulls (opener={opener}, gaps={onsets[1]-onsets[0]:F1}/{onsets[2]-onsets[1]:F1}ms)");
        }
        check(spinMs is > 610 and < 710, $"Studio Spin responsive cadence (~658ms, actual={spinMs:F1}ms)");
        check(kicksMs is > 625 and < 725, $"Studio Kicks responsive cadence (~699ms, actual={kicksMs:F1}ms)");

        // No sawtooth spikes (>= 2.0x) or hard dips (<= 1.0x) at 1.0x neutral speed; smooth InOutSine easing
        for (int i = 0; i < specs.Length; i++)
        {
            var s = specs[i];
            var normal = regions[i];
            var fast = Schedule(s, 1.5);
            check(normal[0].StartFrame == 0 && normal[^1].EndFrame == s.TotalFrames &&
                normal.All(r => r.StartFrame < r.EndFrame && r.BaseLine >= 1.15 && r.BaseLine <= 1.80) &&
                normal.Zip(normal.Skip(1)).All(p => p.First.EndFrame == p.Second.StartFrame),
                $"Studio smooth cadence covers {s.ClipId} without holes, overlap, <=1.0x dips, or >=2.0x spikes");
            // QuantumTimeScaleRegion eases against 1.00x (never between adjacent BaseLines): enforce zero internal
            // V-notch easing between contiguous accelerated regions, and smooth FPEasingInOutSine EaseOut on the recovery tail.
            check(normal.Zip(normal.Skip(1)).All(p =>
                    p.First.BaseLine <= 1.0 || p.Second.BaseLine <= 1.0 ||
                    (p.First.EaseOutFrames == 0 && p.Second.EaseInFrames == 0)) &&
                normal[0].EaseInFrames == 0 &&
                normal[^1].EaseInFrames == 0 &&
                normal[^1].EaseOut == JadeStaffPolicy.FPEasingInOutSine &&
                normal[^1].EaseOutFrames > 0,
                $"Studio cadence avoids 1.00x V-notches at internal seams/handoffs and eases recovery tail smoothly on {s.ClipId}");
            check(normal.All(r => r.EaseInFrames + r.EaseOutFrames <= r.EndFrame - r.StartFrame),
                $"Studio cadence ease durations stay within region bounds on {s.ClipId}");

            if (i <= 1)
            {
                string label = i == 0 ? "B1" : "B2 opener";
                check(fast[0].EndFrame == JadeStaffPolicy.ChargeHoldBranchFrame &&
                    fast[0].BaseLine <= JadeStaffPolicy.StudioB1WindupMaxTimeScale + 1e-6 &&
                    fast[1].BaseLine > normal[1].BaseLine * 1.49,
                    $"Studio {label} caps F0..11 windup <= 1.25x at 1.5x speed while scaling strike freely");
                if (i == 1)
                {
                    var b2ChainedNormal = Schedule(s, 1.0, b2IsOpener: false);
                    var b2ChainedFast = Schedule(s, 1.5, b2IsOpener: false);
                    check(b2ChainedFast.Zip(b2ChainedNormal).All(p => Math.Abs(p.First.BaseLine - Math.Clamp(p.Second.BaseLine * 1.5, 0.30, 3.50)) < 1e-6),
                        "Studio chained B2 (4-stage opt-in) scales smoothly with AttackSpeed without braking");
                }
            }
            else
            {
                // Spin and Kicks scale cleanly across ALL regions.
                check(fast.Zip(normal).All(p => Math.Abs(p.First.BaseLine - Math.Clamp(p.Second.BaseLine * 1.5, 0.30, 3.50)) < 1e-6),
                    $"Studio {s.ClipId} scales smoothly with AttackSpeed without braking");
            }

            foreach (double multiplier in new[] { 0.75, 1.0, 1.5 })
            {
                var schedule = Schedule(s, multiplier);
                var seen = new bool[s.HitWindows.Length];
                long dt = JadeStaffPolicy.SecondsToRawFP(1.0 / 30);
                long time = 0;
                for (int tick = 0; tick < 180 && time < JadeStaffPolicy.FrameToRawFP(s.NextAttackStartFrame); tick++)
                {
                    foreach (var h in s.HitWindows)
                        if (time >= JadeStaffPolicy.FrameToRawFP(h.StartFrame) && time < JadeStaffPolicy.FrameToRawFP(h.EndFrame + 1))
                            seen[h.SubDamageId] = true;
                    var r = schedule.First(r => time < JadeStaffPolicy.FrameToRawFP(r.EndFrame));
                    time += dt * JadeStaffPolicy.ValueToRawFP(r.BaseLine) / JadeStaffPolicy.RawFpOne;
                }
                check(seen.All(hit => hit), $"Studio 30 Hz samples all contacts on {s.ClipId} at {multiplier}x");
            }
        }

        // 4-stage CadenceTrace telemetry verification
        var trace = new JadeStudioCombo.CadenceTrace();
        const long one = JadeStaffPolicy.ActionJadeB1Guid, two = JadeStaffPolicy.ActionJadeB2Guid,
            three = JadeStaffPolicy.ActionJadeB2124Guid, four = JadeStaffPolicy.ActionJadeB2124KicksGuid;
        string? Observe(long action, int tick, int local = 0) =>
            trace.Observe(action, JadeStaffPolicy.FrameToRawFP(local), tick, 3000 + (long)Math.Round(tick * 1000.0 / 60));
        Observe(one, 0);
        Observe(two, 33);
        Observe(three, 72);
        Observe(three, 125, 65);
        Observe(four, 126, 0);
        Observe(four, 151, 56);
        var loop = Observe(one, 152);
        check(loop != null && loop.Contains("B2=550 Spin=1200 Kicks=2100 F224=-1") &&
            loop.Contains("next=B1 lastPose=223 simTicks=152"),
            "Studio 4-stage trace captures full loop without inventing unobserved F224");
        Observe(two, 185);
        Observe(three, 224);
        trace.Observe(four, 0, 278, 7633, -65536);
        Observe(four, 304, 57);
        trace.Observe(four, JadeStaffPolicy.FrameToRawFP(86), 330, 8500, 0);
        var release = trace.Observe(0, 0, 331, 8517, 65536);
        check(release != null && release.Contains("F224=") && release.Contains("next=idle lastPose=253"),
            "Studio 4-stage trace captures release through F254 after loop");
        check(release != null && release.Contains("localFrame=86 staminaRaw=-65536->0"),
            "Trace records overdraft and zero on the kick itself, never the recovered idle sample");
        Observe(one, 400);
        Observe(two, 433);
        Observe(three, 472);
        Observe(three, 520, 60);
        Observe(three, 545, 93);
        var stoppedSpin = Observe(0, 546);
        check(stoppedSpin != null && stoppedSpin.Contains("Kicks=-1") && stoppedSpin.Contains("next=idle"),
            "Studio 4-stage trace reports stopping cleanly after Stage 3 Spin");
        check(stoppedSpin != null && stoppedSpin.Contains("lastPose=167") && stoppedSpin.Contains("localFrame=93"),
            "Spin trace distinguishes the last recovery sample from the F167 cut");
        check(stoppedSpin != null && stoppedSpin.Contains("staminaRaw=?->?"),
            "Unknown stamina stays distinct from exhaustion and does not carry over from the last kick");

        // 3-stage CadenceTrace telemetry verification (B2 -> Spin -> Kicks -> B2 loop)
        var trace3 = new JadeStudioCombo.CadenceTrace();
        string? Obs3(long action, int tick, int local = 0) =>
            trace3.Observe(action, JadeStaffPolicy.FrameToRawFP(local), tick, 1000 + (long)Math.Round(tick * 1000.0 / 60));
        Obs3(two, 0);
        Obs3(three, 39);
        Obs3(four, 81);
        Obs3(four, 114, 56);
        var loop3 = Obs3(two, 115);
        check(loop3 != null && loop3.Contains("B2=0 Spin=650 Kicks=1350 F224=-1") &&
            loop3.Contains("next=B2 lastPose=223 simTicks=115"),
            "Studio 3-stage trace starts at B2=0 and captures Kicks->B2 loop");

        var legacy = JadeStaffPolicy.DefaultB2Spec;
        var baseline = JadeStaffPolicy.ResolveTimeScaleRegions(legacy, JadeStaffPolicy.GetMoveFeelSpec(legacy.ActionGuid));
        check(ReferenceEquals(baseline, JadeStudioCombo.ApplyCadence(legacy, baseline)), "Legacy timing stays untouched");
    }

    private static void CheckStaffLengths(JadeActionTimingSpec[] specs, Action<bool, string> check)
    {
        var pose = new WeaponPose6DoF(Vec3.Zero, Quat.Identity, Vec3.One, true);
        var reach = specs.Select(s => JadeStaffReach.From(s)).ToArray();
        WeaponPose6DoF At(int action, float frame) => reach[action].Apply(pose, frame - specs[action].Studio!.Start);
        bool Near(float x, float y) => MathF.Abs(x - y) < 0.0001f;

        check(reach[3].Action == JadeStaffPolicy.ActionJadeB2124KicksGuid, "Stage 4 Kicks builds active JadeStaffReach across Sweep #2 and vault");
        check(Near(At(0, 13).LocalScale.Z, 0.36f) && At(0, 13) == At(0, 15) && At(0, 20) == pose,
            "Studio opener holds short until five frames before full extension");
        check(Near(At(0, 43).LocalScale.Z, 0.41f) && At(0, 43) == At(0, 47) &&
            Near(At(1, 56).LocalScale.Z, 0.41f) && At(1, 61) == pose,
            "Studio maintains the short two-hand grip across the B2 handoff");
        check(At(1, 47).LocalPosition.Z < 0 && At(1, 51).LocalPosition.Z > 0,
            "Centre follows the sliding hands before the second swing");
        check(At(0, 47) == At(1, 47) && At(1, 101) == At(2, 101) && At(2, 167) == At(3, 167),
            "Studio staff length and centre match exactly at ALL THREE cuts (F47, F101, F167)");

        var raised = At(2, 113);
        check(Near(raised.LocalScale.Z, 0.14f) && Near(raised.LocalPosition.Z - 0.67f * raised.LocalScale.Z, -0.67f),
            "Studio overhead windup preserves the rear grip");
        check(At(2, 108) == raised && At(2, 122) == raised && At(2, 128) == pose,
            "Overhead grip holds through F122 then opens in six frames");
        var side = reach[2].Apply(pose with { LocalRotation = new Quat(0, 0.70710678f, 0, 0.70710678f) }, 12);
        check(Near(side.LocalPosition.X, -0.67f * 0.86f) && Near(side.LocalPosition.Z, 0), "Grip follows the rotated shaft");

        // Stage 3 Spin unqueued recovery tail keeps staff full 1.0x length (never mid-air folds)
        check(reach[2].Apply(pose, 66) == pose && reach[2].Apply(pose, 80) == pose && reach[2].Apply(pose, 94) == pose,
            "Stage 3 Spin unqueued recovery keeps planted staff full length through F94");

        // Stage 4 Kicks keeps shaft full 1.0x across Sweep #2 (abs 167..190) and pole plant F191..198, folds to 0.115x at abs 205,
        // stays folded through B1 loop F57 (abs 224) and F62 (abs 229), then finishes unfolding by F76 (abs 243, prior to BlendOut)
        check(At(3, 167) == pose && At(3, 176) == pose && At(3, 190) == pose &&
            At(3, 191) == pose && At(3, 198) == pose && Near(At(3, 205).LocalScale.Z, 0.115f) &&
            At(3, 205) == At(3, 224) && At(3, 224) == At(3, 229) &&
            At(3, 241).LocalScale.Z > 0.90f && At(3, 243) == pose && At(3, 254) == pose,
            "Studio Stage 4 keeps full shaft across Sweep #2 + support F167..198, folds through B1 loop F224, and restores 1.0x by abs 243");

        var blend = new JadePoseBlend();
        blend.Begin(At(3, 224));
        float length = blend.Source.LocalScale.Z;
        bool grows = true;
        for (int f = 0; f <= 22; f++)
        {
            var target = reach[0].Apply(pose, f, fromFolded: true);
            float weight = blend.Weight(f / 60f, specs[0].ActionGuid);
            float next = blend.BlendStaff(target, weight, Quat.Identity).LocalScale.Z;
            grows &= next >= length - 0.0001f;
            length = next;
        }
        check(grows && Near(length, 1), "Looping from Stage 4 F224 through B1 extends once without a length pulse");

        var loopB2 = new JadePoseBlend();
        loopB2.Begin(At(3, 224));
        float lenB2 = loopB2.Source.LocalScale.Z;
        bool growsB2 = true;
        for (int f = 0; f <= 16; f++)
        {
            var target = reach[1].Apply(pose, f, fromFolded: true);
            float weight = loopB2.Weight(f / 60f, specs[1].ActionGuid);
            float next = loopB2.BlendStaff(target, weight, Quat.Identity).LocalScale.Z;
            growsB2 &= next >= lenB2 - 0.0001f;
            lenB2 = next;
        }
        check(growsB2 && Near(lenB2, 1), "Looping from Stage 4 F224 through B2 extends once without a length pulse");

        for (int a = 0; a < specs.Length; a++)
        {
            var spec = specs[a];
            bool full = true, smooth = true;
            float prev = reach[a].Apply(pose, 0).LocalScale.Z;
            for (int step = 0; step <= spec.TotalFrames * 4; step++)
            {
                float f = step / 4f;
                var sample = reach[a].Apply(pose, f);
                if (spec.HitWindows.Any(h => h.Part == JadeHitPart.Staff && f >= h.StartFrame && f <= h.EndFrame + 1))
                    full &= sample == pose;
                // Fastest smoothstep extends 86% in 6 frames (peak 5.375% per quarter frame).
                smooth &= sample.LocalScale.X == 1 && sample.LocalScale.Y == 1 &&
                    sample.LocalScale.Z > 0 && sample.LocalScale.Z <= 1 &&
                    MathF.Abs(sample.LocalScale.Z - prev) < 0.054f;
                prev = sample.LocalScale.Z;
            }
            check(full, $"Full staff and unchanged centre for every staff hit on stage {a}");
            check(smooth && Near(prev, 1), $"Smooth shaft length, unchanged diameter and full-length recovery on stage {a}");
        }
        check(reach[2].Include(8, 102).Apply(pose, 12) == pose, "Earlier live hit takes priority over retraction");
        check(reach[3].Include(8, 35).Apply(pose, 36) == pose, "Live Stage 4 End extension delays post-sweep pole fold");
        check(JadeStaffReach.From(JadeStaffPolicy.DefaultB1Spec).Apply(pose, 10) == pose &&
            reach[0].Apply(WeaponPose6DoF.Hidden, 10) == WeaponPose6DoF.Hidden, "Preserve legacy and hidden tracks");
    }

    private static void CheckContactTrace(JadeActionTimingSpec spec, Action<bool, string> check)
    {
        var trace = new JadeContactTrace();
        const long hp = JadeStaffPolicy.RawFpOne;
        void Step(int tick, int frame, int mask, long? health, ulong target = 1) =>
            trace.Sample(tick, JadeStaffPolicy.FrameToRawFP(frame), target, mask, health * hp);
        trace.Begin(spec, 1);
        Step(4, 8, 0, 100);
        Step(5, 9, 1, 90);
        Step(5, 9, 1, 80); // replaying a verified tick cannot double count
        Step(6, 30, 2, 90);
        Step(7, 44, 4, 10, 2); // another target's health is not a delta
        var row = trace.End();
        check(row != null && row.Contains("registered=7") && row.Contains("hpDropRaw=655360/0/?"),
            "Verified contact trace separates registration, zero damage, repeated tick and target swap");
        trace.Begin(spec, 2);
        Step(9, 9, 0, 90);
        Step(10, 12, 0, 75);
        Step(12, 36, 2, 60);
        check(trace.End() is string sparse && sparse.Contains("registered=2") && sparse.Contains("hpDropRaw=?/?/?"),
            "Without matching registration and consecutive samples, HP changes stay unattributed");
        trace.Begin(spec, 3);
        Step(13, 3, 0, null, 0);
        check(trace.End() == null, "Aborted windups do not consume the hit trace budget");
        trace.Begin(spec, 4);
        Step(20, 7, 0, 90);
        Step(21, 9, 1, 75);
        Step(22, 20, 0, 100, 2);
        Step(23, 30, 2, 95, 2);
        Step(24, 43, 0, 120, 3);
        Step(25, 44, 4, 100, 3);
        check(trace.End() is string mixed && mixed.Contains("registered=7") && mixed.Contains("sameTarget=1 mixed=1"),
            "Switching targets between windows cannot prove a single-target triple even with three HP drops");
        trace.Begin(spec, 5);
        Step(30, 7, 0, 100, 1);
        Step(31, 9, 1, 90, 1);
        Step(32, 30, 2, 85, 1);
        Step(33, 44, 4, 70, 1);
        check(trace.End() is string triple && triple.Contains("sameTarget=7 mixed=0"),
            "A new execution on one target resets the previous mixed result");
        trace.Begin(spec, 6);
        var live = JadeStaffBeats.From(spec);
        live.SetWindow(1, 26, 29);
        trace.SetWindows(live);
        Step(40, 28, 0, 50);
        check(trace.End() is string tuned && tuned.Contains("sampled=2 observable=2"),
            "Verified trace uses the same inclusive live window as the view");
        check(JadeContactTrace.Match(153, 42, 153, 42, 1) == 2 &&
            JadeContactTrace.Match(153, 42, 150, 42, 1) == 0 && JadeContactTrace.Match(153, 42, 153, 43, 2) == 0 &&
            JadeContactTrace.Match(153, 42, 153, 42, 3) == 0, "Ignore stale registrations, unrelated attacks and invalid sub IDs");
    }

    private static void CheckKicks3DOverlap(JadeMotionClip kicksClip, Action<bool, string> check)
    {
        var spec = kicksClip.StudioTiming!;
        var st = spec.Studio!;
        JadeStaffPolicy.TryGetDefaultMovementSpec(spec.ActionGuid, out var mv);
        double extraFwd = JadeStaffPolicy.DefaultExtraForwardMeters(spec.ActionGuid);
        var rm = JadeLiveTuning.BuildAdjustedRootMotion(
            kicksClip.RootPosition, spec.TotalFrames, spec.StartupFrames, spec.ActiveFrames,
            0, 0, 1.0, clampBackwardRm: true, extraFwd, out _);

        static float DistSqSegSeg(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            var d1 = q1 - p1;
            var d2 = q2 - p2;
            var r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-8f && e <= 1e-8f) return Vector3.Dot(r, r);
            if (a <= 1e-8f) { s = 0f; t = Math.Clamp(f / e, 0f, 1f); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-8f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom != 0f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
                    else if (t > 1f) { t = 1f; s = Math.Clamp((b - c) / a, 0f, 1f); }
                }
            }
            var diff = (p1 + d1 * s) - (p2 + d2 * t);
            return Vector3.Dot(diff, diff);
        }

        const float heroRadius = 0.30f;
        const float enemyRadius = 0.35f;
        const float enemyHeight = 1.70f;
        static float LerpTrackZ(float a, float b, float t) => a + (b - a) * t;
        static Vector3 SamplePos(WeaponPose6DoF[] tr, int i0, int i1, float t) => new(
            LerpTrackZ(tr[i0].LocalPosition.X, tr[i1].LocalPosition.X, t),
            LerpTrackZ(tr[i0].LocalPosition.Y, tr[i1].LocalPosition.Y, t),
            LerpTrackZ(tr[i0].LocalPosition.Z, tr[i1].LocalPosition.Z, t));
        foreach (double speedMult in new[] { 1.0, 1.10 })
        {
            var sched = JadeStudioCombo.ApplyCadence(spec,
                JadeStaffPolicy.ResolveTimeScaleRegions(spec, JadeStaffPolicy.GetMoveFeelSpec(spec.ActionGuid), speedMult),
                b2IsOpener: true);
            foreach (float enemyDist in new[] { 0.95f, 1.25f, 1.55f })
            {
                foreach (float latX in new[] { -0.20f, 0.0f, 0.20f })
                {
                    var e0 = new Vector3(latX, 0.0f, enemyDist);
                    var e1 = new Vector3(latX, enemyHeight, enemyDist);
                    float maxRootZ = Math.Max(0f, enemyDist - ((float)mv.OptimalDistanceToTarget + heroRadius + enemyRadius));

                    var hitMinClearance = new[] { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };
                    double timeSec = 0.0;
                    for (int tick = 0; tick < 180; tick++)
                    {
                        double frame = timeSec * 60.0;
                        if (frame >= spec.NextAttackStartFrame) break;
                        int fi = Math.Clamp((int)Math.Floor(frame), 0, rm.Length - 2);
                        int fNext = Math.Min(fi + 1, kicksClip.FrameCount - 1);
                        float frac = (float)(frame - fi);
                        float rawRootZ = MathF.Min(maxRootZ, LerpTrackZ(rm[fi].Z, rm[fi + 1].Z, frac) * (float)mv.RootMotionScale);
                        float rawRootY = LerpTrackZ(rm[fi].Y, rm[fi + 1].Y, frac);
                        var rootPos = new Vector3(0f, rawRootY, rawRootZ);

                        for (int h = 0; h < spec.HitWindows.Length; h++)
                        {
                            var hw = spec.HitWindows[h];
                            if (frame < hw.StartFrame || frame > hw.EndFrame + 0.999) continue;
                            float dist;
                            float combinedRadius;
                            if (hw.Part == JadeHitPart.Staff)
                            {
                                var c = rootPos + SamplePos(kicksClip.WeaponTrack, fi, fNext, frac);
                                var r0 = kicksClip.WeaponTrack[fi].LocalRotation;
                                var r1 = kicksClip.WeaponTrack[fNext].LocalRotation;
                                var q = Quaternion.Slerp(
                                    Quaternion.Normalize(new Quaternion(r0.X, r0.Y, r0.Z, r0.W)),
                                    Quaternion.Normalize(new Quaternion(r1.X, r1.Y, r1.Z, r1.W)),
                                    frac);
                                var axis = Vector3.Transform(Vector3.UnitZ, q) * (float)JadeStaffPolicy.StaffColliderExtentY;
                                dist = MathF.Sqrt(DistSqSegSeg(c - axis, c + axis, e0, e1));
                                combinedRadius = (float)JadeStaffPolicy.StaffColliderExtentX + enemyRadius;
                            }
                            else
                            {
                                var tr = hw.Part == JadeHitPart.RightFoot ? st.RightFoot : st.LeftFoot;
                                var footPos = rootPos + SamplePos(tr, fi, fNext, frac);
                                dist = MathF.Sqrt(DistSqSegSeg(footPos, footPos, e0, e1));
                                combinedRadius = (float)JadeStaffPolicy.FootColliderRadius + enemyRadius;
                            }
                            hitMinClearance[h] = MathF.Min(hitMinClearance[h], dist - combinedRadius);
                        }

                        var r = sched.First(reg => frame < reg.EndFrame);
                        timeSec += (1.0 / 60.0) * r.BaseLine;
                    }

                    check(hitMinClearance.All(c => c <= 0f),
                        $"Kicks 60Hz@{speedMult:F2}x hits all 3 parts at dist={enemyDist:F2}m lat={latX:+0.00;-0.00}m (clearances={hitMinClearance[0]:+0.00;-0.00}/{hitMinClearance[1]:+0.00;-0.00}/{hitMinClearance[2]:+0.00;-0.00})");
                }
            }
        }
    }
}
