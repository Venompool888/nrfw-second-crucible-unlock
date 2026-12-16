#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace TieShanKao;

internal static class WavSample
{
    internal const int ExpectedSampleRate = 48000;

    internal static float[] ReadMono16Bit48k(string path)
    {
        using var fs = File.OpenRead(path);
        return ReadMono16Bit48k(fs, Path.GetFileName(path));
    }

    internal static float[] ReadMono16Bit48k(Stream stream, string label)
    {
        using var r = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF")
            throw new InvalidDataException($"Not a RIFF file: {label}");
        _ = r.ReadUInt32();
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE")
            throw new InvalidDataException($"Not a WAVE file: {label}");

        bool hasFmt = false;
        short[]? pcm = null;
        while (stream.Position + 8 <= stream.Length)
        {
            string tag = Encoding.ASCII.GetString(r.ReadBytes(4));
            uint chunkSize = r.ReadUInt32();
            long chunkEnd = stream.Position + chunkSize;
            if (chunkEnd > stream.Length)
                throw new InvalidDataException($"Truncated WAV chunk '{tag}': {label}");

            if (tag == "fmt ")
            {
                if (chunkSize < 16)
                    throw new InvalidDataException($"Invalid fmt chunk: {label}");
                ushort format = r.ReadUInt16();
                ushort channels = r.ReadUInt16();
                uint sampleRate = r.ReadUInt32();
                _ = r.ReadUInt32();
                _ = r.ReadUInt16();
                ushort bits = r.ReadUInt16();
                if (format != 1 || channels != 1 || sampleRate != ExpectedSampleRate || bits != 16)
                    throw new InvalidDataException($"Expected 48kHz mono 16-bit PCM ({format},{channels},{sampleRate},{bits}): {label}");
                hasFmt = true;
            }
            else if (tag == "data")
            {
                if (!hasFmt)
                    throw new InvalidDataException($"WAV data chunk before fmt: {label}");
                if ((chunkSize & 1) != 0)
                    throw new InvalidDataException($"Odd PCM byte length: {label}");
                int count = (int)(chunkSize / 2);
                byte[] raw = r.ReadBytes((int)chunkSize);
                if (raw.Length != (int)chunkSize)
                    throw new InvalidDataException($"Short WAV data read: {label}");
                pcm = new short[count];
                Buffer.BlockCopy(raw, 0, pcm, 0, raw.Length);
                break;
            }

            long next = chunkEnd + (chunkSize & 1);
            if (next <= stream.Length) stream.Position = next;
            else break;
        }

        if (!hasFmt || pcm == null || pcm.Length == 0)
            throw new InvalidDataException($"Empty or incomplete WAV: {label}");

        var samples = new float[pcm.Length];
        const float inv = 1f / 32768f;
        for (int i = 0; i < pcm.Length; i++)
            samples[i] = pcm[i] * inv;
        return samples;
    }
}

internal sealed record CueEvent(
    double Time,
    string Channel,
    string Sample,
    double OutputGain,
    double Pan,
    double Pitch,
    double DurationSeconds,
    double FadeOutStartSeconds,
    int MotionFrame);

internal sealed class CueTimeline
{
    internal readonly double DurationSeconds;
    internal readonly int SampleRate;
    internal readonly CueEvent[] Events;
    internal readonly int BallEventCount;
    internal readonly int VoiceEventCount;

    private CueTimeline(double durationSeconds, int sampleRate, CueEvent[] events, int ballCount, int voiceCount)
    {
        DurationSeconds = durationSeconds;
        SampleRate = sampleRate;
        Events = events;
        BallEventCount = ballCount;
        VoiceEventCount = voiceCount;
    }

    internal static CueTimeline Load(Stream stream)
    {
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        double duration = root.GetProperty("durationSeconds").GetDouble();
        int sampleRate = root.GetProperty("pcmSampleHz").GetInt32();
        if (Math.Abs(duration - 12.0) > 1e-6 || sampleRate != WavSample.ExpectedSampleRate)
            throw new InvalidDataException($"Unexpected audio timeline ({duration}s, {sampleRate}Hz).");

        var list = new List<CueEvent>();
        double prevTime = -1;
        int balls = 0, voices = 0;
        foreach (var item in root.GetProperty("events").EnumerateArray())
        {
            double time = item.GetProperty("time").GetDouble();
            string channel = item.GetProperty("channel").GetString() ?? throw new InvalidDataException("Missing cue channel");
            string sample = item.GetProperty("sample").GetString() ?? throw new InvalidDataException("Missing cue sample");
            double outputGain = item.GetProperty("outputGain").GetDouble();
            double pan = item.GetProperty("pan").GetDouble();
            double pitch = item.GetProperty("pitch").GetDouble();
            double dur = item.GetProperty("durationSeconds").GetDouble();
            double fadeStart = item.GetProperty("fadeOutStartSeconds").GetDouble();
            int motionFrame = item.GetProperty("motionFrame").GetInt32();

            if (!double.IsFinite(time) || time < 0 || time < prevTime)
                throw new InvalidDataException($"Unsorted or negative cue time: {time}");
            if (!double.IsFinite(outputGain) || outputGain < 0 || !double.IsFinite(pan) || pan < -1 || pan > 1)
                throw new InvalidDataException($"Invalid cue gain/pan for {sample}");
            if (!double.IsFinite(pitch) || pitch <= 0 || !double.IsFinite(dur) || dur <= 0 || !double.IsFinite(fadeStart) || fadeStart < 0)
                throw new InvalidDataException($"Invalid cue timing for {sample}");

            if (channel == "ball") balls++;
            else if (channel == "voice") voices++;
            else throw new InvalidDataException($"Unknown cue channel: {channel}");

            prevTime = time;
            list.Add(new CueEvent(time, channel, sample, outputGain, pan, pitch, dur, fadeStart, motionFrame));
        }
        return new CueTimeline(duration, sampleRate, list.ToArray(), balls, voices);
    }
}

internal sealed class SoundBank
{
    internal readonly CueTimeline Timeline;
    internal readonly IReadOnlyDictionary<string, float[]> Samples;
    internal readonly int EmbeddedBallCount;
    internal readonly int LocalVoiceCount;
    internal readonly int ExpectedVoiceSampleCount;
    internal readonly int ReadyCueCount;

    private SoundBank(CueTimeline timeline, Dictionary<string, float[]> samples, int ballCount, int voiceCount, int expectedVoiceSamples, int readyCues)
    {
        Timeline = timeline;
        Samples = samples;
        EmbeddedBallCount = ballCount;
        LocalVoiceCount = voiceCount;
        ExpectedVoiceSampleCount = expectedVoiceSamples;
        ReadyCueCount = readyCues;
    }

    internal static SoundBank Load(Func<string, Stream?> openEmbedded, string? localAudioDir, Action<string> log)
    {
        using var cueStream = openEmbedded("cues.json") ?? throw new InvalidDataException("Missing embedded cues.json");
        var timeline = CueTimeline.Load(cueStream);
        var samples = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var ballKeys = new HashSet<string>(StringComparer.Ordinal);
        var voiceKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var ev in timeline.Events)
        {
            if (ev.Channel == "ball") ballKeys.Add(ev.Sample);
            else if (ev.Channel == "voice") voiceKeys.Add(ev.Sample);
        }

        int loadedBall = 0;
        foreach (var key in ballKeys)
        {
            using var s = openEmbedded(key + ".wav");
            if (s == null)
            {
                log($"Missing embedded audio sample: {key}.wav");
                continue;
            }
            samples[key] = WavSample.ReadMono16Bit48k(s, key + ".wav");
            loadedBall++;
        }

        int loadedVoice = 0;
        if (!string.IsNullOrWhiteSpace(localAudioDir))
        {
            string samplesSubdir = Path.Combine(localAudioDir, "samples");
            foreach (var key in voiceKeys)
            {
                string fileName = key + ".wav";
                string candidate = Path.Combine(samplesSubdir, fileName);
                if (!File.Exists(candidate))
                    candidate = Path.Combine(localAudioDir, fileName);
                if (!File.Exists(candidate)) continue;
                try
                {
                    samples[key] = WavSample.ReadMono16Bit48k(candidate);
                    loadedVoice++;
                }
                catch (Exception e)
                {
                    log($"Skipped local audio '{fileName}': {e.Message}");
                }
            }
        }

        int readyCues = 0;
        foreach (var ev in timeline.Events)
            if (samples.ContainsKey(ev.Sample)) readyCues++;

        log($"Audio bank: {loadedBall}/{ballKeys.Count} ball, {loadedVoice}/{voiceKeys.Count} local voice, {readyCues}/{timeline.Events.Length} cues ready.");
        if (loadedVoice < voiceKeys.Count)
            log("Local voice WAVs missing or partial; place voice WAVs in UserData/TieShanKao/Audio/samples/ (ball audio remains active).");

        return new SoundBank(timeline, samples, loadedBall, loadedVoice, voiceKeys.Count, readyCues);
    }
}

internal sealed class CueMixer
{
    private sealed class Voice
    {
        public float[] Data = Array.Empty<float>();
        public int DelaySamples;
        public int ElapsedSamples;
        public int FadeStartSamples;
        public int DurationSamples;
        public double SourcePos;
        public double Pitch;
        public float GainL;
        public float GainR;
    }

    private readonly SoundBank bank;
    private readonly object gate = new();
    private readonly List<Voice> active = new();
    private float[] scratch = Array.Empty<float>();
    private int nextCueIndex;
    private float masterVolume = 1f;
    private bool running;
    private bool paused;
    private int triggeredCount;

    internal int SampleRate => bank.Timeline.SampleRate;
    internal int TriggeredCount { get { lock (gate) return triggeredCount; } }

    internal CueMixer(SoundBank bank)
    {
        this.bank = bank;
    }

    internal void Start(float volume)
    {
        lock (gate)
        {
            active.Clear();
            nextCueIndex = 0;
            triggeredCount = 0;
            masterVolume = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 1.5f) : 1f;
            paused = false;
            running = true;
        }
    }

    internal void SetPaused(bool value)
    {
        lock (gate)
        {
            if (running) paused = value;
        }
    }

    internal void Stop()
    {
        lock (gate)
        {
            running = false;
            paused = false;
            active.Clear();
            nextCueIndex = 0;
        }
    }

    internal void AdvanceTo(float prevClock, float newClock)
    {
        var events = bank.Timeline.Events;
        int sr = bank.Timeline.SampleRate;
        lock (gate)
        {
            if (!running || paused) return;
            while (nextCueIndex < events.Length && events[nextCueIndex].Time <= newClock)
            {
                var ev = events[nextCueIndex++];
                if (!bank.Samples.TryGetValue(ev.Sample, out var data)) continue;
                int delay = Math.Clamp((int)Math.Round((ev.Time - prevClock) * sr), 0, 1024);
                int durationSamples = Math.Max(1, (int)Math.Round(ev.DurationSeconds * sr));
                int fadeStartSamples = Math.Clamp((int)Math.Round(ev.FadeOutStartSeconds * sr), 0, durationSamples);
                double angle = (ev.Pan + 1.0) * (Math.PI * 0.25);
                float baseGain = (float)ev.OutputGain * masterVolume;
                active.Add(new Voice
                {
                    Data = data,
                    DelaySamples = delay,
                    ElapsedSamples = 0,
                    FadeStartSamples = fadeStartSamples,
                    DurationSamples = durationSamples,
                    SourcePos = 0.0,
                    Pitch = ev.Pitch,
                    GainL = baseGain * (float)Math.Cos(angle),
                    GainR = baseGain * (float)Math.Sin(angle)
                });
                triggeredCount++;
            }
        }
    }

    internal void RenderStereoPcm16(short[] interleavedStereo, int frames)
    {
        int totalSamples = frames * 2;
        lock (gate)
        {
            if (!running || paused || active.Count == 0)
            {
                Array.Clear(interleavedStereo, 0, totalSamples);
                return;
            }
            if (scratch.Length < totalSamples)
                scratch = new float[totalSamples];
            Array.Clear(scratch, 0, totalSamples);

            for (int v = active.Count - 1; v >= 0; v--)
            {
                var voice = active[v];
                var data = voice.Data;
                int dataLen = data.Length;
                bool finished = false;

                for (int i = 0; i < frames; i++)
                {
                    if (voice.DelaySamples > 0)
                    {
                        voice.DelaySamples--;
                        continue;
                    }
                    if (voice.ElapsedSamples >= voice.DurationSamples)
                    {
                        finished = true;
                        break;
                    }
                    int idx = (int)voice.SourcePos;
                    if (idx >= dataLen)
                    {
                        finished = true;
                        break;
                    }
                    float frac = (float)(voice.SourcePos - idx);
                    float s0 = data[idx];
                    float s1 = idx + 1 < dataLen ? data[idx + 1] : 0f;
                    float sample = s0 + (s1 - s0) * frac;

                    float env = 1f;
                    if (voice.ElapsedSamples >= voice.FadeStartSamples)
                    {
                        int fadeLen = Math.Max(1, voice.DurationSamples - voice.FadeStartSamples);
                        env = Math.Max(0f, (voice.DurationSamples - voice.ElapsedSamples) / (float)fadeLen);
                    }
                    float shaped = sample * env;
                    int outIdx = i * 2;
                    scratch[outIdx] += shaped * voice.GainL;
                    scratch[outIdx + 1] += shaped * voice.GainR;

                    voice.SourcePos += voice.Pitch;
                    voice.ElapsedSamples++;
                }

                if (finished || voice.ElapsedSamples >= voice.DurationSamples || (int)voice.SourcePos >= dataLen)
                    active.RemoveAt(v);
            }

            for (int i = 0; i < totalSamples; i++)
            {
                float clamped = Math.Clamp(scratch[i], -1f, 1f);
                interleavedStereo[i] = (short)Math.Round(clamped * 32767f);
            }
        }
    }
}
