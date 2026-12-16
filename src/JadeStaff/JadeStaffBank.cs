#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Buffers.Binary;

namespace NRFWJadeStaff
{
    // Private, optional local PCM. No probing the user's desktop, no decoder dependencies,
    // no IO while attacking. A missing group leaves its native audio in place.
    internal sealed class JadeStaffBank
    {
        internal const int MaxSamples = JadeStaffSound.SampleRate / 2;
        private readonly short[][][] _motion = new short[(int)JadeTone.Away + 1][][];
        private readonly bool[] _recorded = new bool[(int)JadeTone.Away + 1];
        private readonly short[][][] _hits = new short[(int)JadeImpact.Finish + 1][][];
        internal int Count { get; private set; }
        internal bool HasHits { get; private set; }

        internal static JadeStaffBank Load(string? assets)
        {
            var bank = new JadeStaffBank();
            var folder = string.IsNullOrWhiteSpace(assets) ? null : Path.Combine(assets, "audio", "staff");
            if (!Directory.Exists(folder)) folder = null;

            short[][] Samples(string prefix, int count)
            {
                if (folder == null) return Array.Empty<short[]>();
                var values = new short[count][];
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        using var f = File.OpenRead(Path.Combine(folder, $"{prefix}-{i + 1}.wav"));
                        if (f.Length is < 46 or > 44 + 2 * MaxSamples) return Array.Empty<short[]>();
                        using var reader = new BinaryReader(f);
                        var pcm = Decode(reader.ReadBytes((int)f.Length));
                        if (pcm.Length == 0) return Array.Empty<short[]>();
                        values[i] = pcm;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        return Array.Empty<short[]>();
                    }
                }
                return values;
            }

            var j1 = Samples("jab1", 2);
            var j2 = Samples("jab2", 2);
            var j3 = Samples("jab3", 2);
            if (j1.Length != 0 && j2.Length != 0 && j3.Length != 0)
            {
                bank._motion[(int)JadeTone.Jab1] = j1;
                bank._motion[(int)JadeTone.Jab2] = j2;
                bank._motion[(int)JadeTone.Jab3] = j3;
            }
            bank._motion[(int)JadeTone.Sweep] = bank._motion[(int)JadeTone.LowSweep] = Samples("sweep", 3);
            // Follow is the tail of the same Medium take. Older packs placed a
            // shortened Cartwheel in spin-1. Route that only at the pole plant.
            bank._motion[(int)JadeTone.Spin] = Samples("follow", 3);
            var vault = Samples("cartwheel", 1);
            bank._motion[(int)JadeTone.Cartwheel] = vault.Length > 0 ? vault : Samples("spin", 1);
            bank._motion[(int)JadeTone.Away] = Samples("away", 3);
            foreach (var tone in Enum.GetValues<JadeTone>())
            {
                if (bank._motion[(int)tone] is { Length: > 0 } clips)
                {
                    bank._recorded[(int)tone] = true;
                    // LowSweep is an alias of Sweep, not another set of takes.
                    if (tone != JadeTone.LowSweep) bank.Count += clips.Length;
                }
                else
                    bank._motion[(int)tone] = new[] { JadeStaffSound.Render(tone) };
            }

            foreach (var impact in Enum.GetValues<JadeImpact>())
            {
                if (impact == JadeImpact.None) continue;
                int count = impact is JadeImpact.Boot or JadeImpact.Finish ? 4 : 3;
                var hits = Samples(impact.ToString().ToLowerInvariant(), count);
                bank._hits[(int)impact] = hits;
                bank.HasHits |= hits.Length != 0;
                bank.Count += hits.Length;
            }
            return bank;
        }

        internal short[] Motion(JadeTone tone, int variant) => Select(_motion[(int)tone], variant);
        internal bool ReplacesNative(JadeTone tone, bool submitted) => submitted && _recorded[(int)tone];
        internal short[] Hit(JadeImpact sound, int variant) =>
            !HasHits || sound == JadeImpact.None ? Array.Empty<short>() : Select(_hits[(int)sound], variant);

        internal IEnumerable<(short[] Pcm, JadeImpact Impact)> Voices()
        {
            foreach (var takes in _motion)
                foreach (var pcm in takes)
                    if (pcm.Length != 0) yield return (pcm, JadeImpact.None);
            for (int i = 1; i < _hits.Length; i++)
                foreach (var pcm in _hits[i])
                    yield return (pcm, (JadeImpact)i);
        }

        private static short[] Select(short[][] set, int variant) =>
            set.Length == 0 ? Array.Empty<short>() : set[(uint)variant % (uint)set.Length];

        // Accept the compact WAV profile used by the local edits. Fail closed on unsupported
        // compression, stereo, wrong rate/stride, extra chunks, or truncated sample payloads.
        internal static short[] Decode(ReadOnlySpan<byte> b)
        {
            if (b.Length is < 46 or > 44 + 2 * MaxSamples || (b.Length & 1) != 0 ||
                BinaryPrimitives.ReadUInt32LittleEndian(b) != 0x46464952 || // RIFF
                BinaryPrimitives.ReadInt32LittleEndian(b[4..]) != b.Length - 8 ||
                BinaryPrimitives.ReadUInt32LittleEndian(b[8..]) != 0x45564157 || // WAVE
                BinaryPrimitives.ReadUInt32LittleEndian(b[12..]) != 0x20746D66 || // fmt
                BinaryPrimitives.ReadInt32LittleEndian(b[16..]) != 16 ||
                BinaryPrimitives.ReadUInt16LittleEndian(b[20..]) != 1 ||
                BinaryPrimitives.ReadUInt16LittleEndian(b[22..]) != 1 ||
                BinaryPrimitives.ReadInt32LittleEndian(b[24..]) != JadeStaffSound.SampleRate ||
                BinaryPrimitives.ReadInt32LittleEndian(b[28..]) != JadeStaffSound.SampleRate * 2 ||
                BinaryPrimitives.ReadUInt16LittleEndian(b[32..]) != 2 ||
                BinaryPrimitives.ReadUInt16LittleEndian(b[34..]) != 16 ||
                BinaryPrimitives.ReadUInt32LittleEndian(b[36..]) != 0x61746164 || // data
                BinaryPrimitives.ReadInt32LittleEndian(b[40..]) != b.Length - 44) return Array.Empty<short>();
            var samples = new short[(b.Length - 44) / 2];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = BinaryPrimitives.ReadInt16LittleEndian(b[(44 + i * 2)..]);
            return samples;
        }
    }
}
