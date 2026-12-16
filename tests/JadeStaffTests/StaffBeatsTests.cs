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
            if (tone == JadeTone.Kick)
            {
                check(pcm.Length == 0, "Feet retain native audio without a staff transient");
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
