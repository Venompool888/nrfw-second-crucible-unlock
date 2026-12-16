#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace JadeStaffAssetPacker;

internal sealed record JadeAudioCueSpec(
    string Key,
    string SourceBank, // "sfx" or "grunt"
    string[] PreferredEventNames,
    float MaxDurationSeconds,
    float TargetPeak);

// NOTE: Default external MK11 WAV packing is disabled — NRFWJadeStaff now uses native
// No Rest for the Wicked Cerim gender-aware Wwise voices and weapon sound events (audio=0 in manifest.json).
// Retained strictly as legacy offline utility; never invoked during --pack.
internal static class Mk11AudioExtractor
{
    internal const int ExpectedSampleRate = 48000;

    internal static readonly JadeAudioCueSpec[] RequiredCues =
    {
        new("staff_whoosh_light", "sfx",   new[] { "sfx_JAD_Staff_Whoosh_Short01", "sfx_JAD_Staff_Whoosh_Short02", "sfx_JAD_Staff_Whoosh_Medium01" }, 0.65f, 0.82f),
        new("staff_whoosh_heavy", "sfx",   new[] { "sfx_JAD_Staff_Whoosh_Uppercut01", "sfx_JAD_Staff_Whoosh_Medium01", "JAD_KrushingBlow_Staff_Whoosh" }, 0.85f, 0.88f),
        new("staff_spin",         "sfx",   new[] { "sfx_JAD_Staff_Spin_Whoosh01", "sfx_JAD_Staff_Spin_Whoosh_MB01", "sfx_JAD_Staff_Twirl_Waist01" }, 1.15f, 0.84f),
        new("staff_slam",         "sfx",   new[] { "sfx_JAD_Staff_Hit_Xlarge01", "sfx_JAD_Staff_Slam_Hit01", "sfx_JAD_Staff_Hit_Blasted01" }, 1.10f, 0.90f),
        new("glaive_throw",       "sfx",   new[] { "sfx_JAD_Glaive_Throw01", "sfx_JAD_Glaive_Throw02", "sfx_JAD_Glaive_Throw03" }, 0.85f, 0.86f),
        new("glaive_spin",        "sfx",   new[] { "sfx_JAD_Glaive_Throw_Air01", "JAD_GearExamine_GlaiveReturn", "sfx_JAD_Glaive_Throw_Air02" }, 0.85f, 0.80f),
        new("shadow_kick",        "sfx",   new[] { "sfx_JAD_Shadow_Kick_Whoosh01", "sfx_JAD_Shadow_Kick_Whoosh02", "sfx_JAD_Shadow_Kick_Whoosh03" }, 0.95f, 0.88f),
        new("parry_clang",        "sfx",   new[] { "sfx_JAD_Reflect_Projectile01", "sfx_JAD_Staff_Block03", "sfx_JAD_Reflect_Whoosh01" }, 0.95f, 0.88f),
        new("jade_grunt_1",       "grunt", new[] { "vo_JAD_Exert_Medium01", "vo_JAD_Exert_Short01", "vo_JAD_Exert_Medium02" }, 0.65f, 0.82f),
        new("jade_grunt_2",       "grunt", new[] { "vo_JAD_Exert_Long01", "vo_JAD_Exert_Throw01", "vo_JAD_Exert_Long02" }, 0.85f, 0.86f),
    };

    internal static Dictionary<string, string> ExtractJadeAudioCues(
        string mk11GameDir,
        Mk11Package gearPkg,
        string outDir,
        string? vgmstreamPathOpt)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string? vgmstream = ResolveVgmstream(vgmstreamPathOpt);
        if (string.IsNullOrEmpty(vgmstream))
        {
            Console.WriteLine("[Pack] Audio skipped: vgmstream-cli not provided or found in PATH (pass --vgmstream <exe> to pack MK11 Jade WAV cues).");
            return result;
        }

        string assetDir = Path.Combine(mk11GameDir, "Asset");
        string hashDbPath = Path.Combine(assetDir, "AudioHashDatabase.xxx");
        string initPath = Path.Combine(assetDir, "INIT_ScriptAssets.xxx");
        string voicePath = Path.Combine(assetDir, "SND_VOICEBUNDLE_JAD_ScriptAssets.xxx");
        if (!File.Exists(hashDbPath) || !File.Exists(initPath) || !File.Exists(voicePath))
        {
            Console.WriteLine("[Pack] Audio skipped: missing MK11 audio packages in Asset directory.");
            return result;
        }

        Console.WriteLine("[Pack] Extracting MK11 Jade Wwise audio banks (48kHz mono 16-bit PCM WAV)...");
        var hashPkg = new Mk11Package(hashDbPath);
        var hashExp = hashPkg.Exports.FirstOrDefault(e => string.Equals(e.ObjectName, "HashToNameMap", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Missing HashToNameMap export in AudioHashDatabase.xxx.");
        var names = ParseHashToNameMap(hashPkg.ReadExportBytes(hashExp));

        var initPkg = new Mk11Package(initPath);
        var voicePkg = new Mk11Package(voicePath);

        byte[] sfxEventsBnk = ExtractWwiseBank(gearPkg, "SND_SFX_JAD");
        byte[] sfxMediaBnk = ExtractWwiseBank(gearPkg, "SND_SFX_JAD_Media");
        byte[] gruntEventsBnk = ExtractWwiseBank(initPkg, "SND_GRUNT_Events");
        byte[] gruntMediaBnk = ExtractWwiseBank(voicePkg, "SND_GRUNT_JAD_Media");

        var sfxByName = ResolveBankEventStreams(sfxEventsBnk, sfxMediaBnk, names);
        var gruntByName = ResolveBankEventStreams(gruntEventsBnk, gruntMediaBnk, names);

        string tempDir = Path.Combine(Path.GetTempPath(), "nrfw_jade_audio_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string audioOutDir = Path.Combine(outDir, "audio");
        Directory.CreateDirectory(audioOutDir);

        try
        {
            string sfxBnkFile = Path.Combine(tempDir, "SND_SFX_JAD_Media.bnk");
            string gruntBnkFile = Path.Combine(tempDir, "SND_GRUNT_JAD_Media.bnk");
            File.WriteAllBytes(sfxBnkFile, sfxMediaBnk);
            File.WriteAllBytes(gruntBnkFile, gruntMediaBnk);

            foreach (var spec in RequiredCues)
            {
                var map = spec.SourceBank == "sfx" ? sfxByName : gruntByName;
                string bnkFile = spec.SourceBank == "sfx" ? sfxBnkFile : gruntBnkFile;

                string? matchedName = null;
                int streamIndex = -1;
                uint sourceId = 0;
                foreach (string cand in spec.PreferredEventNames)
                {
                    if (map.TryGetValue(cand, out var entry))
                    {
                        matchedName = cand;
                        streamIndex = entry.StreamIndex;
                        sourceId = entry.SourceId;
                        break;
                    }
                }
                if (streamIndex <= 0 || matchedName == null)
                    throw new KeyNotFoundException($"Could not resolve MK11 Wwise audio cue for '{spec.Key}' (tried: {string.Join(", ", spec.PreferredEventNames)}).");

                string rawWavPath = Path.Combine(tempDir, $"{spec.Key}_{sourceId}.wav");
                RunVgmstreamDecode(vgmstream, bnkFile, streamIndex, rawWavPath);

                var (monoSamples, sampleRate) = ReadWavAsMonoFloat(rawWavPath);
                if (sampleRate != ExpectedSampleRate)
                    monoSamples = ResampleLinear(monoSamples, sampleRate, ExpectedSampleRate);

                float[] shaped = TrimAndNormalize(monoSamples, ExpectedSampleRate, spec.MaxDurationSeconds, spec.TargetPeak);
                string relPath = $"audio/{spec.Key}.wav";
                string dstPath = Path.Combine(outDir, relPath);
                WriteMono16BitWav(dstPath, shaped, ExpectedSampleRate);
                result[spec.Key] = relPath;

                float durSec = shaped.Length / (float)ExpectedSampleRate;
                Console.WriteLine($"  Audio {spec.Key,-18} <- {matchedName,-34} ({durSec:F2}s, {shaped.Length} samples, 48kHz mono 16-bit)");
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }

        return result;
    }

    internal static (int sampleRate, int channels, int bitsPerSample, int sampleCount) ValidateMono16Bit48kWav(string path)
    {
        using var fs = File.OpenRead(path);
        using var r = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true);
        if (fs.Length < 44)
            throw new InvalidDataException("WAV file too small: " + Path.GetFileName(path));
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF")
            throw new InvalidDataException("Not a RIFF WAV: " + Path.GetFileName(path));
        _ = r.ReadUInt32();
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE")
            throw new InvalidDataException("Not a WAVE file: " + Path.GetFileName(path));

        int sr = 0, ch = 0, bits = 0, dataBytes = 0;
        ushort fmt = 0;
        bool hasFmt = false, hasData = false;

        while (fs.Position + 8 <= fs.Length)
        {
            string tag = Encoding.ASCII.GetString(r.ReadBytes(4));
            uint sz = r.ReadUInt32();
            long end = fs.Position + sz;
            if (end > fs.Length)
                throw new InvalidDataException($"Truncated WAV chunk '{tag}': {Path.GetFileName(path)}");

            if (tag == "fmt ")
            {
                if (sz < 16) throw new InvalidDataException("Short WAV fmt chunk: " + Path.GetFileName(path));
                fmt = r.ReadUInt16();
                ch = r.ReadUInt16();
                sr = (int)r.ReadUInt32();
                _ = r.ReadUInt32();
                _ = r.ReadUInt16();
                bits = r.ReadUInt16();
                hasFmt = true;
            }
            else if (tag == "data")
            {
                dataBytes = (int)sz;
                hasData = true;
            }

            fs.Position = Math.Min(fs.Length, end + (sz & 1));
        }

        if (!hasFmt || !hasData || fmt != 1 || ch != 1 || sr != ExpectedSampleRate || bits != 16 || dataBytes <= 0 || (dataBytes & 1) != 0)
            throw new InvalidDataException($"Invalid 48kHz mono 16-bit PCM WAV ({fmt}, ch={ch}, sr={sr}, bits={bits}, bytes={dataBytes}): {Path.GetFileName(path)}");

        return (sr, ch, bits, dataBytes / 2);
    }

    private static string? ResolveVgmstream(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            string full = Path.GetFullPath(explicitPath);
            if (File.Exists(full)) return full;
            throw new FileNotFoundException("Specified --vgmstream executable not found.", full);
        }

        string? envPath = Environment.GetEnvironmentVariable("VGMSTREAM");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return envPath;

        string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string cand = Path.Combine(dir.Trim(), "vgmstream-cli.exe");
                if (File.Exists(cand)) return cand;
                string candUnix = Path.Combine(dir.Trim(), "vgmstream-cli");
                if (File.Exists(candUnix)) return candUnix;
            }
            catch { }
        }
        return null;
    }

    private static Dictionary<uint, string> ParseHashToNameMap(byte[] bytes)
    {
        var map = new Dictionary<uint, string>();
        if (bytes.Length < 12) return map;
        uint count = BitConverter.ToUInt32(bytes, 8);
        int p = 12;
        for (uint i = 0; i < count && p + 8 <= bytes.Length; i++)
        {
            uint id = BitConverter.ToUInt32(bytes, p);
            int len = BitConverter.ToInt32(bytes, p + 4);
            if (len > 0 && p + 8 + len <= bytes.Length)
            {
                int strLen = len > 0 && bytes[p + 8 + len - 1] == 0 ? len - 1 : len;
                map[id] = Encoding.ASCII.GetString(bytes, p + 8, strLen);
            }
            p += 8 + Math.Max(0, len);
        }
        return map;
    }

    private static byte[] ExtractWwiseBank(Mk11Package pkg, string objectName)
    {
        foreach (var exp in pkg.Exports)
        {
            if (exp.SerialSize <= 64 || !string.Equals(exp.ObjectName, objectName, StringComparison.OrdinalIgnoreCase))
                continue;
            byte[] raw = pkg.ReadExportBytes(exp);
            int bkhd = FindAscii(raw, "BKHD");
            if (bkhd < 12) continue;
            uint len = BitConverter.ToUInt32(raw, bkhd - 12);
            if (len == 0 || bkhd + len > raw.Length)
                len = (uint)(raw.Length - bkhd);
            var bnk = new byte[len];
            Buffer.BlockCopy(raw, bkhd, bnk, 0, (int)len);
            return bnk;
        }
        throw new KeyNotFoundException($"Wwise Audio export '{objectName}' with BKHD header not found.");
    }

    private static int FindAscii(byte[] buf, string ascii)
    {
        byte[] pat = Encoding.ASCII.GetBytes(ascii);
        for (int i = 0; i <= buf.Length - pat.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < pat.Length; j++)
            {
                if (buf[i + j] != pat[j]) { ok = false; break; }
            }
            if (ok) return i;
        }
        return -1;
    }

    private static Dictionary<string, (int StreamIndex, uint SourceId)> ResolveBankEventStreams(
        byte[] eventsBnk,
        byte[] mediaBnk,
        Dictionary<uint, string> names)
    {
        var evChunks = ParseBnkChunks(eventsBnk);
        var mediaChunks = ParseBnkChunks(mediaBnk);
        if (!evChunks.TryGetValue("HIRC", out var hirc) || !mediaChunks.TryGetValue("DIDX", out var didx))
            return new Dictionary<string, (int, uint)>(StringComparer.OrdinalIgnoreCase);

        var mediaIndexById = new Dictionary<uint, int>();
        for (int i = 0, idx = 1; i + 12 <= didx.Length; i += 12, idx++)
        {
            uint id = BitConverter.ToUInt32(didx, i);
            mediaIndexById.TryAdd(id, idx);
        }

        var result = new Dictionary<string, (int StreamIndex, uint SourceId)>(StringComparer.OrdinalIgnoreCase);
        uint objCount = BitConverter.ToUInt32(hirc, 0);
        int p = 4;
        for (uint i = 0; i < objCount && p + 5 <= hirc.Length; i++)
        {
            byte type = hirc[p];
            int len = BitConverter.ToInt32(hirc, p + 1);
            if (p + 5 + len > hirc.Length) break;

            if (type == 2 && len >= 14) // Wwise Sound object
            {
                uint objId = BitConverter.ToUInt32(hirc, p + 5);
                uint srcId = BitConverter.ToUInt32(hirc, p + 14);
                if (names.TryGetValue(objId, out string? evName) &&
                    !string.IsNullOrWhiteSpace(evName) &&
                    mediaIndexById.TryGetValue(srcId, out int sIdx))
                {
                    result.TryAdd(evName, (sIdx, srcId));
                }
            }
            p += len + 5;
        }
        return result;
    }

    private static Dictionary<string, byte[]> ParseBnkChunks(byte[] buf)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        int i = 0;
        while (i + 8 <= buf.Length)
        {
            string tag = Encoding.ASCII.GetString(buf, i, 4);
            int sz = BitConverter.ToInt32(buf, i + 4);
            if (sz < 0 || i + 8 + sz > buf.Length) break;
            var slice = new byte[sz];
            Buffer.BlockCopy(buf, i + 8, slice, 0, sz);
            map[tag] = slice;
            i += 8 + sz;
        }
        return map;
    }

    private static void RunVgmstreamDecode(string vgmstreamExe, string bnkFile, int streamIndex, string outWav)
    {
        var psi = new ProcessStartInfo
        {
            FileName = vgmstreamExe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add("-s");
        psi.ArgumentList.Add(streamIndex.ToString());
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(outWav);
        psi.ArgumentList.Add(bnkFile);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch vgmstream-cli.");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0 || !File.Exists(outWav))
            throw new InvalidOperationException($"vgmstream-cli failed (exit={proc.ExitCode}) on stream {streamIndex}: {stderr} {stdout}");
    }

    private static (float[] samples, int sampleRate) ReadWavAsMonoFloat(string path)
    {
        using var fs = File.OpenRead(path);
        using var r = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF") throw new InvalidDataException("Bad WAV RIFF.");
        _ = r.ReadUInt32();
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE") throw new InvalidDataException("Bad WAV WAVE.");

        int sr = ExpectedSampleRate, ch = 1, bits = 16;
        byte[]? data = null;

        while (fs.Position + 8 <= fs.Length)
        {
            string tag = Encoding.ASCII.GetString(r.ReadBytes(4));
            uint sz = r.ReadUInt32();
            long end = fs.Position + sz;
            if (tag == "fmt " && sz >= 16)
            {
                _ = r.ReadUInt16();
                ch = r.ReadUInt16();
                sr = (int)r.ReadUInt32();
                _ = r.ReadUInt32();
                _ = r.ReadUInt16();
                bits = r.ReadUInt16();
            }
            else if (tag == "data")
            {
                data = r.ReadBytes((int)sz);
            }
            fs.Position = Math.Min(fs.Length, end + (sz & 1));
        }

        if (data == null || bits != 16 || ch <= 0)
            throw new InvalidDataException($"Unsupported decoded WAV format (ch={ch}, bits={bits}).");

        int frames = data.Length / (2 * ch);
        var mono = new float[frames];
        float scale = 1f / (32768f * ch);
        for (int i = 0; i < frames; i++)
        {
            float sum = 0f;
            for (int c = 0; c < ch; c++)
                sum += BitConverter.ToInt16(data, (i * ch + c) * 2);
            mono[i] = sum * scale;
        }
        return (mono, sr);
    }

    private static float[] ResampleLinear(float[] src, int srcRate, int dstRate)
    {
        if (src.Length <= 1 || srcRate == dstRate) return src;
        int dstLen = Math.Max(1, (int)Math.Round(src.Length * (double)dstRate / srcRate));
        var dst = new float[dstLen];
        double ratio = (double)srcRate / dstRate;
        for (int i = 0; i < dstLen; i++)
        {
            double pos = i * ratio;
            int idx = Math.Min(src.Length - 2, (int)pos);
            float frac = (float)(pos - idx);
            dst[i] = src[idx] + (src[idx + 1] - src[idx]) * frac;
        }
        return dst;
    }

    private static float[] TrimAndNormalize(float[] samples, int sampleRate, float maxDurationSec, float targetPeak)
    {
        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float a = MathF.Abs(samples[i]);
            if (a > peak) peak = a;
        }
        if (peak < 1e-5f) return samples;

        // Trim leading dead silence (keep 4ms pre-roll so attack transients stay razor crisp)
        float startThresh = peak * 0.025f;
        int first = 0;
        while (first < samples.Length && MathF.Abs(samples[first]) < startThresh) first++;
        first = Math.Max(0, first - (int)(sampleRate * 0.004f));

        // Trim trailing dead silence (keep 18ms tail release)
        float endThresh = peak * 0.012f;
        int last = samples.Length - 1;
        while (last > first && MathF.Abs(samples[last]) < endThresh) last--;
        last = Math.Min(samples.Length - 1, last + (int)(sampleRate * 0.018f));

        int maxSamples = Math.Max(1, (int)(sampleRate * maxDurationSec));
        int len = Math.Min(maxSamples, Math.Max(1, last - first + 1));

        var dst = new float[len];
        float gain = targetPeak / peak;
        int fadeIn = Math.Min(len / 8, (int)(sampleRate * 0.003f));
        int fadeOut = Math.Min(len / 4, (int)(sampleRate * 0.022f));

        for (int i = 0; i < len; i++)
        {
            float v = samples[first + i] * gain;
            if (i < fadeIn) v *= i / (float)Math.Max(1, fadeIn);
            int rem = len - 1 - i;
            if (rem < fadeOut) v *= rem / (float)Math.Max(1, fadeOut);
            dst[i] = Math.Clamp(v, -0.99f, 0.99f);
        }
        return dst;
    }

    private static void WriteMono16BitWav(string path, float[] samples, int sampleRate)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        int dataBytes = samples.Length * 2;
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs, Encoding.ASCII, leaveOpen: false);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataBytes);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16);
        w.Write((ushort)1); // PCM
        w.Write((ushort)1); // Mono
        w.Write(sampleRate);
        w.Write(sampleRate * 2);
        w.Write((ushort)2);
        w.Write((ushort)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);

        for (int i = 0; i < samples.Length; i++)
        {
            short s = (short)Math.Clamp((int)Math.Round(samples[i] * 32767f), short.MinValue, short.MaxValue);
            w.Write(s);
        }
    }
}
