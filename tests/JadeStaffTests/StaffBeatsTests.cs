#nullable enable
using System;
using System.Linq;
using NRFWJadeStaff;

internal static class StaffBeatsTests
{
    internal static void Check(JadeActionTimingSpec[] specs, Action<bool, string> check)
    {
        var jabs = JadeStaffBeats.From(specs[1]);
        var spin = JadeStaffBeats.From(specs[2]);
        var finish = JadeStaffBeats.From(specs[3]);
        StaffTrailTests.Check(jabs, spin, finish, check);
        ResolvedHitTests.Run(specs, check);
        StaffMixTests.Run(check);
        var jabReach = JadeStaffReach.From(specs[1]);
        var spinReach = JadeStaffReach.From(specs[2]);
        var kickReach = JadeStaffReach.From(specs[3]);
        check(jabs.Motion(3, jabReach) == null && jabs.Motion(4, jabReach) is { Tone: JadeTone.Away, Cue: 56 } &&
            jabs.Motion(4, jabReach)!.Value.Cue > jabReach.Handoff &&
            spin.Motion(3, spinReach) == null && spin.Motion(4, spinReach) == null,
            "No cartwheel until the vault, and no return noise over a chained B2 or planted sweep");
        check(finish.Motion(3, kickReach) is { Tone: JadeTone.Cartwheel, Cue: 27 } &&
            finish.Motion(4, kickReach) is { Tone: JadeTone.Away, Cue: 32 } &&
            finish.Motion(4, kickReach.Include(5, 28))?.Cue == 36 &&
            finish.Motion(4, kickReach.Include(5, 57)) == null &&
            jabs.Motion(4, jabReach.Include(14, 59))?.Cue == 61,
            "A single pole-vault whoosh and a separate return that follows the live contraction");
        foreach (var (beats, reach) in new[] { (jabs, jabReach), (spin, spinReach), (finish, kickReach) })
        {
            var motion = Enumerable.Range(0, JadeStaffBeats.MotionSlots)
                .Select(i => beats.Motion(i, reach)).OfType<JadeBeat>().ToArray();
            var pose = new WeaponPose6DoF(Vec3.Zero, Quat.Identity, Vec3.One, true);
            check(motion.Where(b => b.Tone == JadeTone.Away).All(b =>
                reach.Apply(pose, b.Cue).LocalScale.Z < reach.Apply(pose, b.Cue - 1).LocalScale.Z),
                "Only the shrinking shaft can play the quiet return");
            check(motion.Count(b => b.Tone == JadeTone.Cartwheel) == (reach == kickReach ? 1 : 0) &&
                motion.Count(b => b.Tone == JadeTone.Kick) == (reach == kickReach ? 2 : 0) &&
                motion.Length == (reach == jabReach ? 4 : reach == spinReach ? 2 : 5),
                "Motion-only cues do not add hit windows or replace either foot");
            var history = new JadeBeatPlayback();
            var observed = new int[JadeStaffBeats.MotionSlots];
            var clock = new JadeCueCursor();
            // Drop the takeoff render, roll back across it, then correct past both kicks.
            foreach (int frame in new[] { 0, 23, 35, 15, 27, 32, 49, reach.Handoff, reach.Handoff })
            {
                clock.Advance(reach.Action, 81, frame, out int previous);
                for (int slot = 0; slot < observed.Length; ++slot)
                    if (beats.Motion(slot, reach) is { } b && b.Crossed(previous, frame) &&
                        history.TryPlay(reach.Action, 81, slot)) ++observed[slot];
            }
            check(observed.SequenceEqual(reach == jabReach ? new[] { 1, 1, 1, 0, 0 } :
                reach == spinReach ? new[] { 1, 1, 0, 0, 0 } : new[] { 1, 1, 1, 1, 1 }),
                "A chained miss has no B2 fold or duplicate takeoff, and the right foot and fold can coincide");
        }
        check(Enumerable.Range(0, 3).All(i => jabs[i].Origin(i, 1, 4) == JadeOrigin.TipA),
            "All jabs follow the same positive tip as the single-ended trail, even during retraction");
        check(spin[0].Origin(0, 4, 1) == JadeOrigin.TipA && spin[1].Origin(1, 1, 4) == JadeOrigin.TipB &&
            finish[0].Origin(0, 1, 3) == JadeOrigin.TipB && spin[0].Origin(0, 1, 1) == JadeOrigin.TipA,
            "Select the farther sweep tip at emission with a stable tie break");
        check(finish[1].Origin(1, 0, 0) == JadeOrigin.RightFoot && finish[2].Origin(2, 0, 0) == JadeOrigin.LeftFoot,
            "Vault passes the right and left kick through their own foot, never the telescoped staff");
        check(jabs.Count == 3 && jabs[0].Cue == 14 && jabs[1].Cue == 22 && jabs[2].Cue == 34 &&
            jabs[0].Cue > JadeStaffPolicy.ChargeHoldBranchFrame && jabs[2].Tone == JadeTone.Jab3,
            "Each jab has a separate lead-in after the hold branch");
        check(JadeStaffBeats.From(specs[0]).Count == 0 && JadeStaffBeats.From(JadeStaffPolicy.DefaultB2Spec).Count == 0 &&
            spin.Count == 2 && finish.Count == 3 && finish[0].Tone == JadeTone.LowSweep &&
            finish[1].Tone == JadeTone.Kick && finish[2].Tone == JadeTone.Kick,
            "Only the three Studio staff stages own cues, including both flip kicks");
        var moved = jabs;
        moved.SetWindow(1, 29, 34);
        check(moved[1].Cue == 27 && jabs[1].Cue == 22 && moved[0] == jabs[0],
            "Per-execution cues follow live windows without mutating a previous request");
        foreach (var sequence in new[] { new[] { 0, 13, 14, 14, 13, 14, 25, 32, 35, 43 },
            new[] { 0, 16, 25, 33, 36 }, new[] { 2, 40 } })
        {
            var cursor = new JadeCueCursor();
            var playback = new JadeBeatPlayback();
            int[] played = new int[3];
            foreach (int request in new[] { 20, 21 })
            foreach (int frame in sequence)
            {
                cursor.Advance(specs[1].ActionGuid, request, frame, out int previous);
                for (int i = 0; i < jabs.Count; ++i)
                    if (jabs[i].Crossed(previous, frame) && playback.TryPlay(specs[1].ActionGuid, request, i)) ++played[i];
            }
            check(played.All(n => n == 2), "No cooldown loss or replay on skipped, repeated or corrected pose frames");
            check(!playback.TryPlay(specs[1].ActionGuid, 21, 1), "Rebinding the view cannot replay a jab for the same request");
            check(playback.TryPlay(specs[2].ActionGuid, 22, 0) && playback.TryPlay(specs[3].ActionGuid, 23, 0) &&
                playback.TryPlay(specs[3].ActionGuid, 23, 3) &&
                !playback.TryPlay(specs[1].ActionGuid, 21, 2) && playback.TryPlay(specs[1].ActionGuid, 24, 2),
                "A predicted chain rolling back through other actions cannot repeat a previous request");
            check(!playback.TryPlay(specs[3].ActionGuid, 23, 3), "The auxiliary leap sound shares rollback protection");
        }
        foreach (JadeTone tone in Enum.GetValues<JadeTone>())
        {
            var pcm = JadeStaffSound.Render(tone);
            if (tone is JadeTone.Kick or JadeTone.Cartwheel or JadeTone.Away)
            {
                check(pcm.Length == 0, "No fabricated foot, cartwheel or return transient");
                continue;
            }
            int peak = pcm.Max(x => Math.Abs((int)x));
            double ms = pcm.Length * 1000.0 / JadeStaffSound.SampleRate;
            double dc = Math.Abs(pcm.Average(x => (double)x));
            check(ms is >= 45 and <= 140 && pcm[0] == 0 && pcm[^1] == 0 && peak is > 8000 and < 26000 &&
                dc < 25 && pcm.SequenceEqual(JadeStaffSound.Render(tone)),
                $"Bounded, deterministic {tone} sample ({ms:F0}ms, peak={peak}, dc={dc:F1})");
        }
        check(JadeStaffSound.Gain(1, 0, 1) == 0 && JadeStaffSound.Gain(0, 1, 1) == 0 &&
            JadeStaffSound.Gain(1, 1, float.NaN) == 0 && JadeStaffSound.Gain(1, 1, 1) <= 1,
            "Either volume slider mutes the accent and non-finite settings fail silent");
    }
}
