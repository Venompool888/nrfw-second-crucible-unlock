#nullable enable
using System;

namespace NRFWJadeStaff
{
    // Original dry motion accents. A narrow rush of air opens into a very short,
    // inharmonic wooden resonance. No body impact, hit confirmation or sampled game audio.
    internal static class JadeStaffSound
    {
        internal const int SampleRate = 48000;

        internal static float Gain(float master, float effects, float trim)
        {
            float result = master * effects * trim;
            return float.IsFinite(result) && master > 0 && effects > 0 ? Math.Clamp(result, 0f, 1f) : 0;
        }

        internal static short[] Render(JadeTone tone)
        {
            if (tone is JadeTone.Kick or JadeTone.Cartwheel or JadeTone.Away) return Array.Empty<short>();
            var (durationMs, pitch, peak) = tone switch
            {
                JadeTone.Jab1 => (57, 880, 17500),
                JadeTone.Jab2 => (61, 990, 18500),
                JadeTone.Jab3 => (84, 755, 22000),
                JadeTone.Sweep => (112, 608, 15300),
                JadeTone.Spin => (102, 675, 14400),
                _ => (130, 507, 20100)
            };
            bool jab = tone <= JadeTone.Jab3;
            int count = durationMs * (SampleRate / 1000);
            double crest = jab ? .012 : .024;
            var work = new double[count];
            uint seed = 0x4b7d133u + (uint)tone * 37;
            double air = 0, upper = 0, lower = 0, dc = 0, max = 0, phase = 0;
            for (int i = 0; i < count; ++i)
            {
                double t = i / (double)SampleRate, u = t - crest;
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                double noise = seed / (double)uint.MaxValue * 2 - 1;
                double swell = Math.Exp(-Math.Abs(u) / (u < 0 ? crest * .48 : jab ? .011 : .027));
                // Sweep a band of noise up to the attack and quickly down again.
                upper += (.27 + .43 * swell) * (noise - upper);
                lower += (.042 + .074 * swell) * (noise - lower);
                air += .18 * (lower - air);
                phase += Math.Tau * (pitch * (.65 + .52 * swell)) / SampleRate;
                double sample = swell * ((.78 * (lower - air) + .34 * (upper - lower) + .085 * Math.Sin(phase)) *
                    (jab ? .75 : 1.22));
                if (u >= 0)
                {
                    double p = Math.Tau * pitch * (u + .00055 * (1 - Math.Exp(-u / .0028)));
                    double wood = .39 * Math.Sin(p) * Math.Exp(-u / .009)
                        + .32 * Math.Sin(2.62 * p) * Math.Exp(-u / .0062)
                        + .17 * Math.Sin(4.19 * p) * Math.Exp(-u / .0032)
                        + .13 * Math.Sin(.47 * p) * Math.Exp(-u / .013);
                    sample += (jab ? 1 : .64) * (1 - Math.Exp(-u / .00032)) *
                        (wood + (noise - lower) * .58 * Math.Exp(-u / .002));
                }
                dc += .012 * (sample - dc);
                double edge = Math.Min(1, Math.Min(i / 110.0, (count - 1 - i) / 300.0));
                work[i] = Math.Tanh((sample - dc) * 1.7) * edge * edge * (3 - 2 * edge);
                max = Math.Max(max, Math.Abs(work[i]));
            }

            var samples = new short[count];
            for (int i = 0; i < count; ++i) samples[i] = (short)Math.Round(work[i] * peak / max);
            return samples;
        }
    }
}
