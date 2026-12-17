#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NRFWJadeStaff;

internal static class StaffMixTests
{
    internal static void Run(Action<bool, string> check)
    {
        var dry = JadeStaffBank.Load(null);
        foreach (var tone in new[] { JadeTone.Jab1, JadeTone.Jab2, JadeTone.Jab3, JadeTone.Sweep,
            JadeTone.Spin, JadeTone.LowSweep, JadeTone.Cartwheel })
            check(new JadeBeat(tone, 10, 15).NativeOnWeapon,
                $"The registered weapon still plays {tone} when Wwise accepts a private take");
        check(!new JadeBeat(JadeTone.Kick, 10, 15).NativeOnWeapon &&
            !new JadeBeat(JadeTone.Away, 10, 15).NativeOnWeapon, "No weapon attack on kicks or retraction");
        check(JadeWwiseBank.Supports(0x07E60001, 0x00132188) &&
            !JadeWwiseBank.Supports(0x07E70001, 0x00132188) &&
            !JadeWwiseBank.Supports(0x07E60001, 0x00132189),
            "Unknown Wwise major, minor or build cannot load the private bank");
        check(JadeWwiseBank.Build(dry, 0) == null && JadeWwiseBank.Build(dry, float.NaN) == null,
            "Zero or invalid accent gain allocates no sound bank");
        var bank = JadeWwiseBank.Build(dry, .65f);
        check(bank != null && bank.Count == 6 && bank.EventId(dry.Motion(JadeTone.Kick, 0)) == 0 &&
            bank.EventId(dry.Hit(JadeImpact.Boot, 0)) == 0,
            "Generated motion renders as spatial events without inventing contact or kick sounds");
        if (bank == null) return;
        var jabs = new[] { JadeTone.Jab1, JadeTone.Jab2, JadeTone.Jab3 }
            .Select(t => bank.EventId(dry.Motion(t, 0))).ToArray();
        check(jabs.Distinct().Count() == 3 && !jabs.Contains(0u), "Independent play events for the three jabs");

        var root = Path.Combine(Path.GetTempPath(), "nrfw-jade-voices-" + Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(Path.Combine(root, "audio", "staff")).FullName;
        var created = new List<string>();
        try
        {
            // An odd sample count catches bad per-WEM alignment and off-by-one DATA sizes.
            foreach (string group in new[] { "heavy", "boot", "guard", "sweep" })
            for (int i = 1; i <= (group == "boot" ? 4 : 3); i++)
            {
                string path = Path.Combine(folder, $"{group}-{i}.wav");
                using var writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew));
                created.Add(path);
                writer.Write(0x46464952); writer.Write(36 + 962); writer.Write(0x45564157);
                writer.Write(0x20746d66); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
                writer.Write(48000); writer.Write(96000); writer.Write((short)2); writer.Write((short)16);
                writer.Write(0x61746164); writer.Write(962);
                for (int j = 0; j < 481; j++) writer.Write((short)(i * 1000 - j * 23));
            }
            var samples = JadeStaffBank.Load(root);
            var mix = JadeWwiseBank.Build(samples, .65f)!;
            check(mix.Count == 17 && mix.EventId(samples.Motion(JadeTone.Sweep, 2)) ==
                mix.EventId(samples.Motion(JadeTone.LowSweep, 2)), "Shared sweep media have a single event per take");
            Verify(mix, samples, .65f, check);
            Verify(JadeWwiseBank.Build(samples, .325f)!, samples, .325f, check);
            Verify(JadeWwiseBank.Build(samples, 2f)!, samples, 1, check);
            check(samples.HasRecording(JadeTone.Sweep) && samples.HasRecording(JadeTone.LowSweep) &&
                !samples.HasRecording(JadeTone.Spin) && !samples.HasRecording(JadeTone.Kick),
                "Recorded sweeps remain distinct from synthesized motion and native kicks");
            // Earlier external folders called the cut from Cartwheel 'spin'. Never use that take for the overhead arc.
            var old = Path.Combine(folder, "spin-1.wav");
            File.Copy(created[0], old);
            created.Add(old);
            var legacy = JadeStaffBank.Load(root);
            check(legacy.Motion(JadeTone.Cartwheel, 0).Length == 481 &&
                legacy.Motion(JadeTone.Spin, 0).Length != 481 && !legacy.HasRecording(JadeTone.Spin) &&
                legacy.Motion(JadeTone.Away, 0).Length == 0, "Legacy cartwheel follows the vault once, without a fake return");
        }
        finally
        {
            foreach (string path in created) File.Delete(path);
            Directory.Delete(folder);
            Directory.Delete(Path.Combine(root, "audio"));
            Directory.Delete(root);
        }
    }

    internal static void CheckLocal(JadeStaffBank samples, Action<bool, string> check)
    {
        var mix = JadeWwiseBank.Build(samples, .65f)!;
        check(mix.Count == 36, "All 36 local takes mount once, including the shared low sweep");
        foreach (var tone in Enum.GetValues<JadeTone>().Where(t => t != JadeTone.Kick))
        {
            int count = tone == JadeTone.Cartwheel ? 1 : tone <= JadeTone.Jab3 ? 2 : 3;
            var takes = Enumerable.Range(0, count).Select(i => samples.Motion(tone, i)).ToArray();
            check(samples.HasRecording(tone) &&
                takes.Distinct().Count() == count && samples.Motion(tone, count) == takes[0] &&
                takes.All(p => p.Length > 0 && p[0] == 0 && p[^1] == 0 && p.Max(x => Math.Abs((int)x)) is > 3000 and < 30000),
                $"Clean edges and distinct recorded takes for {tone}");
        }
        check(samples.Motion(JadeTone.Cartwheel, 0).Length > 320 * 48 &&
            samples.Motion(JadeTone.Spin, 0).Length < 175 * 48 && samples.Motion(JadeTone.Away, 0).Length < 150 * 48,
            "The vault spans both kicks, the overhead pass stays clear of the low sweep, and the fold is brief");
        Verify(mix, samples, .65f, check);
    }

    // Read back the emitted v145 directory. Follow each event through its Play action,
    // sound, output bus and attenuation, then walk the media index to the actual PCM.
    private static void Verify(JadeWwiseBank bank, JadeStaffBank samples, float trim, Action<bool, string> check)
    {
        byte[] b = bank.Data;
        int I(int p) => BitConverter.ToInt32(b, p);
        uint U(int p) => BitConverter.ToUInt32(b, p);
        int Chunk(int p, string tag)
        {
            if (System.Text.Encoding.ASCII.GetString(b, p, 4) != tag || I(p + 4) < 0 || I(p + 4) > b.Length - p - 8)
                throw new InvalidDataException(tag);
            return p + 8;
        }
        int header = Chunk(0, "BKHD"), idx = Chunk(header + I(4), "DIDX");
        int data = Chunk(idx + I(idx - 4), "DATA"), hirc = Chunk(data + I(data - 4), "HIRC");
        check(I(header) == 145 && I(header + 16) == 10678 && I(idx - 4) == 12 * bank.Count &&
            hirc + I(hirc - 4) == b.Length, "Target Windows project and complete media directory");
        var objects = new Dictionary<uint, (int Kind, int Start)>();
        int pos = hirc + 4;
        for (int i = 0; i < I(hirc); i++)
        {
            objects.Add(U(pos + 5), (b[pos], pos + 9));
            pos += 5 + I(pos + 1);
        }
        int Node(uint id, int kind) => objects.TryGetValue(id, out var entry) && entry.Kind == kind
            ? entry.Start : throw new InvalidDataException($"Missing {kind} node");
        var media = new Dictionary<uint, int>();
        for (int p = idx; p < data - 8; p += 12)
        {
            int start = data + I(p + 4), size = I(p + 8);
            if (start % 16 != 0 || start < data || size < 52 || start + size > hirc - 8 ||
                I(start) != 0x46464952 || I(start + 4) + 8 != size || I(start + 24) != 48000 ||
                I(start + 48) + 52 != size) throw new InvalidDataException("Embedded PCM");
            media.Add(U(p), start);
        }
        check(pos == b.Length && media.Count == bank.Count, "Unique objects and aligned in-memory media");
        void Route(short[] pcm, uint bus)
        {
            int ev = Node(bank.EventId(pcm), 4), action = Node(U(ev + 1), 3);
            int s = Node(U(action + 2), 2), wav = media[U(s + 5)];
            int props = s + 28, count = b[props];
            int At(int key)
            {
                int offset = b.AsSpan(props + 1, count).IndexOf((byte)key);
                if (offset < 0) throw new InvalidDataException($"Missing property {key}");
                return props + 1 + count + 4 * offset;
            }
            int flags = props + 2 + count * 5;
            int curve = Node(U(At(70)), 14);
            bool swing = bus == 3645673635u;
            check(MathF.Abs(BitConverter.ToSingle(b, At(0)) - (20 * MathF.Log10(trim) - (swing ? 0 : 6))) < .001f &&
                BitConverter.ToSingle(b, At(23)) == (swing ? -3 : -4) &&
                BitConverter.ToSingle(b, curve + 37) == (swing ? 10f : 8.75f),
                "Only the local trim affects voice level, preserving near-field range and room send");
            check(b[ev] == 1 && BitConverter.ToUInt16(b, action) == 0x403 && U(action + 10) == U(header + 4) &&
                I(s) == 0x10001 && b[s + 4] == 0 && I(s + 9) == 52 + 2 * pcm.Length && U(s + 19) == bus &&
                b[flags] == 3 && (b[flags + 1] & 9) == 9 && (b[flags + 2] & 3) == 3 && b[curve + 21] > 0 &&
                float.IsFinite(BitConverter.ToSingle(b, At(0))) && BitConverter.ToSingle(b, At(23)) < 0 &&
                Enumerable.Range(0, pcm.Length).All(i => BitConverter.ToInt16(b, wav + 52 + 2 * i) == pcm[i]),
                "Positional PCM reaches the expected mix with distance attenuation and environmental send");
        }
        var events = new HashSet<uint>();
        foreach (var (pcm, impact) in samples.Voices().DistinctBy(t => t.Pcm))
        {
            events.Add(bank.EventId(pcm));
            Route(pcm, impact switch
            {
                JadeImpact.None => 3645673635u,
                JadeImpact.Guard => 3451714315u,
                _ => 251925196u
            });
        }
        check(!events.Contains(0) && events.Count == bank.Count, "Every take resolves to a unique playable event");
    }
}
