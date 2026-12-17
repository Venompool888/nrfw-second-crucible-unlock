#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NRFWJadeStaff
{
    // A private, memory-only v145 SoundBank for the Windows build. No game media, patches,
    // replacement IDs or streamed files. Wwise owns a copy only after a successful load.
    internal sealed class JadeWwiseBank
    {
        // Disjoint from the bank, media and HIRC IDs in the supported Windows project.
        internal const uint Id = 0x331AC000;
        private const uint Media = Id + 0x100, Sound = Id + 0x200, Play = Id + 0x300, Event = Id + 0x400;
        private const uint SwingDistance = Id + 0x500, ContactDistance = SwingDistance + 1;
        private const uint WhooshBus = 3645673635, WeaponImpactBus = 3451714315, LocalToEnemyBus = 251925196;
        private readonly Dictionary<short[], uint> _events = new();
        internal int Count => _events.Count;
        internal byte[] Data { get; private set; } = Array.Empty<byte>();
        internal uint EventId(short[] pcm) => _events.TryGetValue(pcm, out var id) ? id : 0;
        // Windows Wwise 2022.1.19.8584 on the supported build.
        internal static bool Supports(uint majorMinor, uint subminorBuild) =>
            majorMinor == 0x07E60001 && subminorBuild == 0x00132188;

        internal static JadeWwiseBank? Build(JadeStaffBank samples, float trim)
        {
            if (!float.IsFinite(trim) || trim <= 0 || !BitConverter.IsLittleEndian) return null;
            var bank = new JadeWwiseBank();
            var voices = new List<(short[] Pcm, JadeImpact Impact)>();
            foreach (var voice in samples.Voices())
            {
                // Low sweep can share the same three buffers with sweep.
                if (!bank._events.TryAdd(voice.Pcm, Event + (uint)voices.Count)) continue;
                if (voice.Pcm.Length is 0 or > JadeStaffBank.MaxSamples || voices.Count >= 255)
                    throw new InvalidDataException("Invalid staff voice");
                voices.Add(voice);
            }
            if (voices.Count == 0) return null;
            // The SFX bus applies user settings. Apply just our trim, once, in voice dB.
            float gain = Math.Max(-96, 20 * MathF.Log10(Math.Min(1, trim)));
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            void Tag(string name) => w.Write(Encoding.ASCII.GetBytes(name));
            int Begin()
            {
                int start = (int)stream.Position;
                w.Write(0);
                return start;
            }
            void End(int start)
            {
                long end = stream.Position;
                stream.Position = start;
                w.Write(checked((int)(end - start - 4)));
                stream.Position = end;
            }

            // BKHD padding aligns the first embedded WEM after DIDX and the DATA header.
            Tag("BKHD");
            int header = Begin();
            w.Write(145); w.Write(Id); w.Write(393239870u); // v145, SFX language
            w.Write(16); w.Write(10678); w.Write(0); // alignment, project, user bank
            w.Write(new byte[16 + ((-12 * voices.Count) & 15)]);
            End(header);
            Tag("DIDX");
            w.Write(voices.Count * 12);
            int offset = 0;
            for (int i = 0; i < voices.Count; i++)
            {
                int length = 52 + voices[i].Pcm.Length * 2;
                w.Write(Media + (uint)i); w.Write(offset); w.Write(length);
                offset += (length + 15) & ~15;
            }
            Tag("DATA");
            w.Write(offset);
            foreach (var (pcm, _) in voices)
            {
                Tag("RIFF"); w.Write(44 + pcm.Length * 2); Tag("WAVE");
                Tag("fmt "); w.Write(24);
                w.Write((ushort)0xFFFE); w.Write((ushort)1);
                w.Write(JadeStaffSound.SampleRate); w.Write(2 * JadeStaffSound.SampleRate);
                w.Write((ushort)2); w.Write((ushort)16); w.Write((ushort)6);
                w.Write((ushort)16); w.Write(0x4101); // Wwise standard mono, front center
                Tag("data"); w.Write(pcm.Length * 2);
                w.Write(MemoryMarshal.AsBytes(pcm.AsSpan()));
                while ((stream.Position & 15) != 0) w.Write((byte)0);
            }

            Tag("HIRC");
            int hierarchy = Begin();
            w.Write(2 + voices.Count * 3);
            foreach (uint distance in new[] { SwingDistance, ContactDistance })
            {
                w.Write((byte)14); // CAkAttenuation
                int start = Begin();
                w.Write(distance);
                w.Write(new byte[] { 0, 0, 0, 0, 0, 1, 2, 3, 255 }); // no cone, direct/sends, LPF/HPF, spread
                for (int i = 0; i < 12; i++) w.Write((byte)254); // project obstruction defaults
                w.Write((byte)4);
                Curve(w, 2, (0, 0), (distance == SwingDistance ? 10 : 8.75f, 0), (15, -.68f), (23, -.93f), (35, -1));
                Curve(w, 0, (0, 0), (10, 0), (18, 23), (35, 55));
                Curve(w, 0, (0, 0), (10, 0), (16, 25), (35, 45));
                Curve(w, 0, (0, 24), (5, 21), (11, 0), (35, 0));
                w.Write((ushort)0); // no attenuation RTPCs
                End(start);
            }
            for (int i = 0; i < voices.Count; i++)
            {
                uint n = (uint)i;
                var (pcm, impact) = voices[i];
                bool motion = impact == JadeImpact.None;
                // Only confirmed positive damage drives the native DamageLocalDuck meter.
                uint bus = motion ? WhooshBus : impact == JadeImpact.Guard ? WeaponImpactBus : LocalToEnemyBus;
                w.Write((byte)2); // CAkSound
                int start = Begin();
                w.Write(Sound + n);
                w.Write(0x10001); w.Write((byte)0); w.Write(Media + n); w.Write(52 + pcm.Length * 2);
                w.Write(new byte[6]); // source flags, FX, metadata, attachments
                w.Write(bus); w.Write(0); // direct output, no parent
                w.Write(new byte[] { 0, 3, 0, 23, 70 }); // priority flags, voice, game send, attenuation ID
                w.Write(motion ? gain : gain - 6f);
                w.Write(motion ? -3f : -4f);
                w.Write(motion ? SwingDistance : ContactDistance);
                w.Write(new byte[] { 0, 3, 9, 3 }); // no ranges, listener-relative, 3D + attenuation, room sends
                w.Write(0); // no early reflections override
                w.Write(new byte[] { 0, 1, 0, 0, 3, 0, 0, 0, 0, 0 }); // voice defaults, no states/RTPCs
                End(start);

                w.Write((byte)3); // local Play action
                start = Begin();
                w.Write(Play + n); w.Write((ushort)0x403); w.Write(Sound + n);
                w.Write(new byte[] { 0, 0, 0, 4 }); // no delay/fade
                w.Write(Id); w.Write(0);
                End(start);
                w.Write((byte)4); // single-action event
                w.Write(9); w.Write(Event + n); w.Write((byte)1); w.Write(Play + n);
            }
            End(hierarchy);
            bank.Data = stream.ToArray();
            return bank;
        }

        private static void Curve(BinaryWriter w, byte scaling, params (float Distance, float Value)[] points)
        {
            w.Write(scaling); w.Write((ushort)points.Length);
            foreach (var p in points)
            {
                w.Write(p.Distance); w.Write(p.Value); w.Write(4); // linear segments
            }
        }
    }
}
