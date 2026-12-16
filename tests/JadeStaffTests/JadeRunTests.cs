#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using NRFWJadeStaff;

internal static class JadeRunTests
{
    internal static void Run(string[] names, JsonElement rig, Action<bool, string> check, Action<Action, string> rejects)
    {
        // Reuse the synthetic bind rig, never copy external animation assets into the repo.
        JsonElement Take(bool chain, string curve = "brake", double hipAtCut = 0, int lastContact = 156)
        {
            int end = chain ? 187 : 59;
            var frames = Enumerable.Range(0, end + 1).ToArray();
            var times = frames.Select(f => f / 60.0).ToArray();
            var pos = frames.SelectMany(f => new[] { f == 33 ? hipAtCut : 0, 1, 0 }).ToArray();
            var rotations = frames.SelectMany(_ => new[] { 0, 0, 0, 1 }).ToArray();
            var tracks = names.Select(n => (object)new { name = n + ".quaternion", type = "quaternion", times, values = rotations })
                .Append(new { name = names[0] + ".position", type = "vector", times, values = pos }).ToArray();
            var root = frames.SelectMany(f => new[] { 0, 0, Math.Min(1.25, JadeRun187.Distance(f)) }).ToArray();
            var lengths = frames.Select(f => f > 40 ? 1.0 : 0.47).ToArray();
            var hits = new[] { (20.46, 22d), (39, 43.77), (45.81, 51.27), (53.3, 58.5), (60.4, 69),
                (91.85, 101.21), (121, 129.3), (134.64, 141.66), (145.55, lastContact) };
            var windows = hits.Take(chain ? 9 : 1).Select((w, i) => new { startFrame = w.Item1, endFrame = w.Item2,
                target = i is 0 or 8 ? "leftFoot" : i == 7 ? "rightFoot" : "staff" }).ToArray();
            return JsonSerializer.SerializeToElement(new
            {
                format = "cerim.motion/1", clip = new { duration = end / 60.0, tracks },
                mk11 = new { @char = "JAD", fps = 60, frames = end + 1, rootMotion = new { times, positions = root },
                    weaponTracks = new { run_Staff = new { bone = "Root", times, positions = pos, rotations, lengths } } },
                cerimHitWindows = new { format = "cerim.hit-windows/1", fps = 60, windows },
                cerimRush = new { format = "cerim.rush/1", kind = chain ? "chain" : "tap", baked = true,
                    curve, cap = 5, reach = 0.94, input = new { branch = 33 } },
            });
        }

        void Verify((JadeMotionClip Tap, JadeMotionClip Flower) pair)
        {
            var (tap, flower) = pair;
            var kick = tap.StudioTiming!;
            var follow = flower.StudioTiming!;
            check(tap.FrameCount == 60 && flower.FrameCount == 155 && follow.Studio!.Start + follow.TotalFrames == 187,
                "separate tap landing and seamless F33..187 continuation");
            check(kick.HitWindows.Length == 1 && kick.HitWindows[0].Part == JadeHitPart.LeftFoot &&
                  kick.HitWindows[0].StartFrame == 15 && kick.HitWindows[0].EndFrame == 22 &&
                  !kick.HitWindows[0].KnockDown, "one non-launching kick, even against a near target");
            check(kick.QueueStartFrame > 48 && kick.NextAttackStartFrame > 48 && kick.InterruptActionFrame > 48,
                "no normal native queue while waiting for the second press");
            check(kick.EarlyDodgeCancelFrame < 0 && follow.EarlyDodgeCancelFrame < 0,
                "187F run kick and flower follow-up do not inherit normal-combo EarlyDodgeCancelFrame");
            check(kick.StaminaCost == 20 && follow.StaminaCost == 0 && follow.FocusCost == 0 &&
                  follow.ActionGuid != JadeStaffPolicy.ActionRuneSpinningBoGuid &&
                  JadeStaffPolicy.DefaultSpinningBoSpec.FocusCost == 40, "run extension pays no additional rune or stamina cost");
            check(tap.RootPosition[15].Z == 0 && Math.Abs(tap.RootPosition[20].Z - 3.24845028) < 1e-5 &&
                  tap.RootPosition.Skip(22).All(p => p.Z == 5), "free motion follows Studio, independent of preview stop");
            check(flower.RootPosition[0].Z == 0 && flower.RootPosition.All(p => p.Z <= 0) &&
                  Math.Abs(flower.WeaponTrack[0].LocalScale.Z - 0.47) < 1e-5, "follow starts at actual stop with baked staff length");
            check(follow.HitWindows.Select(w => (w.StartFrame, w.EndFrame)).SequenceEqual(new[] {
                (6,10), (13,18), (21,25), (28,36), (59,68), (88,96), (102,108), (113,123) }),
                "four spins, two sweeps and two kicks use retimed inclusive Studio windows");
            check(follow.HitWindows.Take(6).All(w => w.Part == JadeHitPart.Staff && !w.KnockDown) &&
                  follow.HitWindows[6].Part == JadeHitPart.RightFoot && follow.HitWindows[7].Part == JadeHitPart.LeftFoot &&
                  follow.HitWindows[7].KnockDown && follow.HitWindows.Select(w => w.SubDamageId).Distinct().Count() == 8,
                "eight unique native follow contacts with final left foot knockdown");
            foreach (var spec in new[] { kick, follow })
            {
                var regions = JadeStaffPolicy.ResolveTimeScaleRegions(spec, JadeStaffPolicy.GetMoveFeelSpec(spec.ActionGuid), 1);
                check(spec.StartupFrames + spec.ActiveFrames + spec.RecoveryFrames == spec.TotalFrames &&
                    spec.Studio!.LeftFoot.Length == spec.TotalFrames + 1 && spec.Studio.RightFoot.Length == spec.TotalFrames + 1 &&
                    regions.Length == 1 && regions[0].BaseLine == 1 && regions[0].EndFrame == spec.TotalFrames,
                    "one Studio clock, complete contact tracks for " + spec.ClipId);
                check(spec.InterruptMoveFrame == spec.TotalFrames && spec.InterruptAllFrame == spec.TotalFrames &&
                    JadePoseBlend.FinishBeforeFade(spec) && JadePoseBlend.ComputeBlendOutSeconds(spec, spec.TotalFrames / 60f, 60f) == 0f,
                    spec.ClipId + " shields recovery from held-stick cutoff and finishes before fading");
            }
            check(JadeStaffPolicy.ResolveActionCostType(false, follow.StaminaCost, follow.FocusCost) ==
                JadeStaffPolicy.ActionCostTypeUnspecified, "zero-cost RunFlower uses ActionCostType.Unspecified");
            foreach (var (runClip, fromFrame) in new[] { (tap, 51), (flower, 137) })
            {
                foreach (int hz in new[] { 30, 60, 120 })
                {
                    float dt = 1f / hz, time = fromFrame / runClip.FrameRate;
                    var blend = new JadePoseBlend();
                    blend.BeginRelease(WeaponPose6DoF.Hidden, 1f, JadePoseBlend.GripRelease);
                    bool full = true;
                    for (int n = 0; n < hz && time < runClip.DurationSeconds; n++)
                    {
                        float prev = time;
                        full &= blend.AdvanceRelease(dt, runClip, ref time) == 1f && time > prev;
                    }
                    float fade = blend.AdvanceRelease(dt, runClip, ref time);
                    for (int n = 0; n < hz; n++) fade = blend.AdvanceRelease(dt, runClip, ref time);
                    check(full && time == runClip.DurationSeconds && fade == 0f,
                        $"{runClip.ClipId} at {hz} Hz plays cleanly from F{fromFrame} to final frame before fading");
                }
            }
        }

        var solo = Take(false);
        var chain = Take(true);
        Verify(JadeRun187.Import(solo, chain, rig, names));
        rejects(() => JadeRun187.Import(solo, Take(true, "original"), rig, names), "reject non-brake run");
        rejects(() => JadeRun187.Import(Take(false, hipAtCut: 1), chain, rig, names), "reject broken F33 handoff");
        rejects(() => JadeRun187.Import(solo, Take(true, lastContact: 133), rig, names), "reject inverted last kick");
        rejects(() => JadeRun187.Import(chain, solo, rig, names), "reject swapped takes");

        var deltas = Enumerable.Range(16, 7).Select(f => JadeRun187.Distance(f) - JadeRun187.Distance(f-1)).ToArray();
        check(deltas.Take(5).SequenceEqual(deltas.Take(5).OrderBy(v => v)) && deltas[4] > 1.5 &&
              deltas[5] < deltas[4] && deltas[6] < deltas[5] * 0.2 && Math.Abs(deltas.Sum()-5) < 1e-9,
            "accelerate through F20 and brake hard at F22");
        double none = double.PositiveInfinity;
        check(JadeRun187.Contact(-1, 0, 0, 0.3) == none && JadeRun187.Contact(1, 1, 0, 0.3) == none &&
              JadeRun187.Contact(1, 0, 2, 0.3) == none, "ignore targets behind, outside the kick or on another floor");
        foreach (double target in new[] { 0, 0.25, 1.5, 3.5, 4.99, 5.2, 7.0 })
        {
            var run = new JadeRunState { Request = 9 };
            for (int i = 0; i < deltas.Length; i++)
            {
                double near = JadeRun187.Contact(target + 0.94 - run.Travel, 0, 0, 0.30);
                double far = JadeRun187.Contact(target + 2.0 - run.Travel, 0, 0, 0.30);
                run.LimitStep(i + 16, deltas[i], Math.Min(far, near));
            }
            check(Math.Abs(run.Travel - Math.Min(5, target)) < 1e-6 && run.LimitStep(24, 2, none) == 0,
                "no tunnelling or sliding after nearest contact or limit " + target);
        }
        var fast = new JadeRunState();
        check(fast.LimitStep(19, 3.8, 1.7) == 1.7 && fast.LimitStep(20, 3, none) == 0,
            "fast tick cannot overshoot or resume after enemy moves");
        var empty = new JadeRunState();
        check(empty.LimitStep(20, 6.5, none) == 5 && empty.Stop == JadeRunStop.Limit, "free dash hard cap even on skipped frames");
        static long F(int n) => JadeStaffPolicy.FrameToRawFP(n);
        check(!JadeRunState.PlainAttack(false, 0) &&
              !JadeRunState.PlainAttack(true, JadeStaffPolicy.InputModifierSpecial) &&
              !JadeRunState.PlainAttack(true, JadeStaffPolicy.InputModifierSpecialAttackMask) &&
              JadeRunState.PlainAttack(true, 0), "only a new unmodified attack edge counts");
        var input = new JadeRunState { Request = 2 };
        check(!input.Observe(11, F(11), false, true) && !input.Queued, "early attack is discarded");
        input.LimitStep(20, 2, 1);
        check(!input.Observe(20, F(20), true, true) && !input.Queued, "contact tick cannot buffer a press");
        check(!input.Observe(21, F(21), true, false) && !input.Observe(35, F(35), true, false),
            "no edge from holding or a persistent hit flag");
        check(input.Observe(36, F(36), true, true) && !input.Observe(37, F(37), true, true),
            "a late fresh press branches exactly once");
        var queued = new JadeRunState { Request = 3 };
        queued.Observe(20, F(20), true, false);
        check(!queued.Observe(21, F(21), false, true) && queued.Queued &&
            !queued.Observe(25, F(21), false, false) && queued.Observe(36, F(33), false, false),
            "post-stop press waits through hitstop and fires at F33");
        check(!queued.Matches(4, F(33)) && !queued.Matches(3, F(1)), "interrupt, restart or rewind invalidates the old input");
        var expired = new JadeRunState();
        expired.Observe(22, F(22), false, false);
        check(!expired.Observe(49, F(49), false, true), "late recovery input does not trigger flower");
        check(empty.Observe(48, F(48), false, true), "fresh press after an empty dash is allowed through tap F48");

        if (Environment.GetEnvironmentVariable("NRFW_TEST_JADE_RUN187") == "1")
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var source = JadeMotionFormat.ReadFile(Path.Combine(local, "NRFW", "JadeStaffAssets", "motions", "jade_run_shadow_kick.jmotion"));
            var pair = JadeRun187.Load(local, source.BoneNames);
            Verify(pair);
            var feet = pair.Tap.StudioTiming!.Studio!.LeftFoot.Skip(17).Take(6);
            check(feet.All(p => Math.Abs(p.LocalPosition.Z - JadeRun187.Reach) < 0.07 && Math.Abs(p.LocalPosition.X) < 0.15),
                "F17..22 actual left foot stays inside the planned contact range");
            Console.WriteLine("Studio run 187F local pair + base skeleton validated.");
        }
    }
}
