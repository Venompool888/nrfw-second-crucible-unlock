#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace NRFWJadeStaff
{
    // Pure managed + winmm.dll 48kHz stereo 16-bit PCM SFX mixer ported from TieShanKao's
    // verified Sound.cs + WinMmAudioOut.cs pipeline.
    // Avoids UnityEngine.AudioClip.Create/SetData (stripped in IL2CPP), adds zero Harmony hooks,
    // and degrades silently when external WAV cues are absent.
    internal static class JadeStaffAudio
    {
        private const int ExpectedSampleRate = 48000;
        private const int MaxActiveVoices = 16;

        internal const string CueWhooshLight = "staff_whoosh_light";
        internal const string CueWhooshHeavy = "staff_whoosh_heavy";
        internal const string CueSpin = "staff_spin";
        internal const string CueSlam = "staff_slam";
        internal const string CueGlaiveThrow = "glaive_throw";
        internal const string CueGlaiveSpin = "glaive_spin";
        internal const string CueShadowKick = "shadow_kick";
        internal const string CueParryClang = "parry_clang";
        internal const string CueGrunt1 = "jade_grunt_1";
        internal const string CueGrunt2 = "jade_grunt_2";

        private static readonly object Gate = new();
        private static readonly Dictionary<string, float[]> Samples = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<ActiveVoice> Voices = new(MaxActiveVoices);
        private static float[] _mixScratch = Array.Empty<float>();
        private static float _masterVolume = 0.85f;
        private static bool _shuttingDown;
        private static WinMmDevice? _device;
        private static bool _firstPlayLogged;

        private sealed class ActiveVoice
        {
            internal float[] Data = Array.Empty<float>();
            internal double SourcePos;
            internal double Pitch = 1.0;
            internal float Gain = 1.0f;
        }

        internal static int LoadedCueCount
        {
            get { lock (Gate) return Samples.Count; }
        }

        internal static void SetMasterVolume(float volume)
        {
            lock (Gate)
            {
                _masterVolume = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 1.5f) : 0.85f;
            }
        }

        internal static void Initialize(string? assetRootDir, IDictionary<string, string>? audioManifest, float masterVolume = 0.85f)
        {
            lock (Gate)
            {
                _shuttingDown = false;
                _firstPlayLogged = false;
                _masterVolume = float.IsFinite(masterVolume) ? Math.Clamp(masterVolume, 0f, 1.5f) : 0.85f;
                Samples.Clear();
                Voices.Clear();

                if (string.IsNullOrWhiteSpace(assetRootDir) || audioManifest == null || audioManifest.Count == 0)
                    return;

                string rootFull = Path.GetFullPath(assetRootDir);
                int loaded = 0;
                foreach (var kv in audioManifest)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                        continue;
                    try
                    {
                        JadeAssetManifestIO.ValidateRelativePath(kv.Value);
                        string rel = kv.Value.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                        string fullPath = Path.GetFullPath(Path.Combine(rootFull, rel));
                        if (!fullPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!File.Exists(fullPath))
                            continue;

                        float[] pcm = ReadMono16Bit48k(fullPath);
                        Samples[kv.Key.Trim()] = pcm;
                        ++loaded;
                    }
                    catch (Exception e)
                    {
                        JadeStaffMod.Write("WARN audio cue skipped (" + kv.Key + "): " + e.GetType().Name + ": " + e.Message);
                    }
                }

                JadeStaffMod.Write("audio bank loaded: cues=" + loaded + "/" + audioManifest.Count + " volume=" + _masterVolume.ToString("0.00"));
            }
        }

        internal static void PlayCue(string key, float volume = 1.0f, float pitch = 1.0f)
        {
            if (string.IsNullOrWhiteSpace(key)) return;

            float[]? data;
            float gain;
            double safePitch = float.IsFinite(pitch) ? Math.Clamp(pitch, 0.5, 2.0) : 1.0;

            lock (Gate)
            {
                if (_shuttingDown || _masterVolume <= 0.001f || Samples.Count == 0)
                    return;
                if (!Samples.TryGetValue(key.Trim(), out data) || data == null || data.Length == 0)
                    return;

                float v = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 2.0f) : 1.0f;
                gain = v * _masterVolume;
                if (gain <= 0.001f) return;

                if (_device == null)
                {
                    var dev = new WinMmDevice(RenderStereoPcm16);
                    if (dev.Start())
                    {
                        _device = dev;
                    }
                    else
                    {
                        dev.Dispose();
                        return;
                    }
                }

                if (Voices.Count >= MaxActiveVoices)
                    Voices.RemoveAt(0);

                Voices.Add(new ActiveVoice
                {
                    Data = data,
                    SourcePos = 0.0,
                    Pitch = safePitch,
                    Gain = gain,
                });

                if (!_firstPlayLogged)
                {
                    _firstPlayLogged = true;
                    JadeStaffMod.Write("audio playback active: firstCue=" + key + " loadedCues=" + Samples.Count);
                }
            }
        }

        internal static void Shutdown()
        {
            WinMmDevice? dev;
            lock (Gate)
            {
                _shuttingDown = true;
                Voices.Clear();
                Samples.Clear();
                dev = _device;
                _device = null;
            }

            if (dev != null)
            {
                try { dev.Dispose(); }
                catch (Exception e) { JadeStaffMod.Write("WARN audio shutdown: " + e.Message); }
            }
        }

        private static void RenderStereoPcm16(short[] interleavedStereo, int frames)
        {
            int totalSamples = frames * 2;
            lock (Gate)
            {
                if (_shuttingDown || Voices.Count == 0)
                {
                    Array.Clear(interleavedStereo, 0, totalSamples);
                    return;
                }

                if (_mixScratch.Length < totalSamples)
                    _mixScratch = new float[totalSamples];
                Array.Clear(_mixScratch, 0, totalSamples);

                for (int v = Voices.Count - 1; v >= 0; --v)
                {
                    var voice = Voices[v];
                    float[] data = voice.Data;
                    int len = data.Length;
                    bool finished = false;

                    for (int i = 0; i < frames; ++i)
                    {
                        int idx = (int)voice.SourcePos;
                        if (idx >= len)
                        {
                            finished = true;
                            break;
                        }
                        float frac = (float)(voice.SourcePos - idx);
                        float s0 = data[idx];
                        float s1 = idx + 1 < len ? data[idx + 1] : 0f;
                        float sample = (s0 + (s1 - s0) * frac) * voice.Gain;
                        int o = i * 2;
                        _mixScratch[o] += sample;
                        _mixScratch[o + 1] += sample;
                        voice.SourcePos += voice.Pitch;
                    }

                    if (finished || (int)voice.SourcePos >= len)
                        Voices.RemoveAt(v);
                }

                for (int i = 0; i < totalSamples; ++i)
                {
                    float clamped = Math.Clamp(_mixScratch[i], -1f, 1f);
                    interleavedStereo[i] = (short)Math.Round(clamped * 32767f);
                }
            }
        }

        private static float[] ReadMono16Bit48k(string path)
        {
            using var fs = File.OpenRead(path);
            using var r = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true);
            string label = Path.GetFileName(path);

            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF")
                throw new InvalidDataException("Not a RIFF file: " + label);
            _ = r.ReadUInt32();
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE")
                throw new InvalidDataException("Not a WAVE file: " + label);

            bool hasFmt = false;
            short[]? pcm = null;
            while (fs.Position + 8 <= fs.Length)
            {
                string tag = Encoding.ASCII.GetString(r.ReadBytes(4));
                uint chunkSize = r.ReadUInt32();
                long chunkEnd = fs.Position + chunkSize;
                if (chunkEnd > fs.Length)
                    throw new InvalidDataException("Truncated WAV chunk: " + label);

                if (tag == "fmt ")
                {
                    if (chunkSize < 16)
                        throw new InvalidDataException("Invalid fmt chunk: " + label);
                    ushort format = r.ReadUInt16();
                    ushort channels = r.ReadUInt16();
                    uint sampleRate = r.ReadUInt32();
                    _ = r.ReadUInt32();
                    _ = r.ReadUInt16();
                    ushort bits = r.ReadUInt16();
                    if (format != 1 || channels != 1 || sampleRate != ExpectedSampleRate || bits != 16)
                        throw new InvalidDataException("Expected 48kHz mono 16-bit PCM: " + label);
                    hasFmt = true;
                }
                else if (tag == "data")
                {
                    if (!hasFmt || (chunkSize & 1) != 0)
                        throw new InvalidDataException("Invalid WAV data chunk: " + label);
                    byte[] raw = r.ReadBytes((int)chunkSize);
                    if (raw.Length != (int)chunkSize)
                        throw new InvalidDataException("Short WAV data read: " + label);
                    pcm = new short[chunkSize / 2];
                    Buffer.BlockCopy(raw, 0, pcm, 0, raw.Length);
                    break;
                }

                long next = chunkEnd + (chunkSize & 1);
                if (next <= fs.Length) fs.Position = next;
                else break;
            }

            if (!hasFmt || pcm == null || pcm.Length == 0)
                throw new InvalidDataException("Empty or incomplete WAV: " + label);

            var samples = new float[pcm.Length];
            const float inv = 1f / 32768f;
            for (int i = 0; i < pcm.Length; ++i)
                samples[i] = pcm[i] * inv;
            return samples;
        }

        private sealed class WinMmDevice : IDisposable
        {
            private const uint WAVE_MAPPER = 0xFFFFFFFFu;
            private const uint CALLBACK_EVENT = 0x00050000u;
            private const uint WHDR_DONE = 0x00000001u;
            private const int BufferCount = 4;
            private const int FramesPerBuffer = 512;
            private static readonly int HeaderFlagsOffset = Marshal.OffsetOf<WAVEHDR>(nameof(WAVEHDR.dwFlags)).ToInt32();

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private struct WAVEFORMATEX
            {
                public ushort wFormatTag;
                public ushort nChannels;
                public uint nSamplesPerSec;
                public uint nAvgBytesPerSec;
                public ushort nBlockAlign;
                public ushort wBitsPerSample;
                public ushort cbSize;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct WAVEHDR
            {
                public IntPtr lpData;
                public uint dwBufferLength;
                public uint dwBytesRecorded;
                public UIntPtr dwUser;
                public uint dwFlags;
                public uint dwLoops;
                public IntPtr lpNext;
                public UIntPtr reserved;
            }

            [DllImport("winmm.dll")]
            private static extern int waveOutOpen(out IntPtr phwo, uint uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

            [DllImport("winmm.dll")]
            private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

            [DllImport("winmm.dll")]
            private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

            [DllImport("winmm.dll")]
            private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);

            [DllImport("winmm.dll")]
            private static extern int waveOutReset(IntPtr hwo);

            [DllImport("winmm.dll")]
            private static extern int waveOutClose(IntPtr hwo);

            private readonly Action<short[], int> _render;
            private readonly object _deviceGate = new();
            private readonly short[][] _pcmBuffers = new short[BufferCount][];
            private readonly GCHandle[] _pcmHandles = new GCHandle[BufferCount];
            private readonly IntPtr[] _headerPtrs = new IntPtr[BufferCount];
            private readonly bool[] _prepared = new bool[BufferCount];
            private AutoResetEvent? _doneEvent;
            private IntPtr _hWaveOut;
            private Thread? _worker;
            private volatile bool _running;
            private bool _disposed;

            internal WinMmDevice(Action<short[], int> render) => _render = render;

            internal bool Start()
            {
                if (_disposed || _hWaveOut != IntPtr.Zero) return false;
                try
                {
                    const uint sr = ExpectedSampleRate;
                    var fmt = new WAVEFORMATEX
                    {
                        wFormatTag = 1,
                        nChannels = 2,
                        nSamplesPerSec = sr,
                        nBlockAlign = 4,
                        nAvgBytesPerSec = sr * 4u,
                        wBitsPerSample = 16,
                        cbSize = 0,
                    };

                    _doneEvent = new AutoResetEvent(false);
                    int openRes = waveOutOpen(out _hWaveOut, WAVE_MAPPER, ref fmt, _doneEvent.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
                    if (openRes != 0 || _hWaveOut == IntPtr.Zero)
                    {
                        JadeStaffMod.Write("WARN winmm waveOutOpen failed (" + openRes + "); audio muted");
                        CleanupNative();
                        return false;
                    }

                    uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                    uint bufBytes = FramesPerBuffer * 4u;
                    for (int i = 0; i < BufferCount; ++i)
                    {
                        _pcmBuffers[i] = new short[FramesPerBuffer * 2];
                        _pcmHandles[i] = GCHandle.Alloc(_pcmBuffers[i], GCHandleType.Pinned);
                        _headerPtrs[i] = Marshal.AllocHGlobal((int)hdrSize);
                        var hdr = new WAVEHDR
                        {
                            lpData = _pcmHandles[i].AddrOfPinnedObject(),
                            dwBufferLength = bufBytes,
                        };
                        Marshal.StructureToPtr(hdr, _headerPtrs[i], false);
                        int prep = waveOutPrepareHeader(_hWaveOut, _headerPtrs[i], hdrSize);
                        if (prep != 0)
                            throw new InvalidOperationException("waveOutPrepareHeader failed: " + prep);
                        _prepared[i] = true;
                    }

                    for (int i = 0; i < BufferCount; ++i)
                    {
                        _render(_pcmBuffers[i], FramesPerBuffer);
                        int wr = waveOutWrite(_hWaveOut, _headerPtrs[i], hdrSize);
                        if (wr != 0)
                            throw new InvalidOperationException("waveOutWrite failed: " + wr);
                    }

                    _running = true;
                    _worker = new Thread(PumpLoop)
                    {
                        IsBackground = true,
                        Priority = ThreadPriority.AboveNormal,
                        Name = "NRFWJadeStaff.Audio",
                    };
                    _worker.Start();
                    return true;
                }
                catch (Exception e)
                {
                    JadeStaffMod.Write("WARN audio output start failed: " + e.Message);
                    Stop();
                    return false;
                }
            }

            private void PumpLoop()
            {
                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                while (_running)
                {
                    try
                    {
                        _doneEvent?.WaitOne(50);
                        if (!_running || _hWaveOut == IntPtr.Zero) break;

                        for (int i = 0; i < BufferCount && _running; ++i)
                        {
                            IntPtr hp = _headerPtrs[i];
                            if (hp == IntPtr.Zero) continue;
                            uint flags = unchecked((uint)Marshal.ReadInt32(hp, HeaderFlagsOffset));
                            if ((flags & WHDR_DONE) == 0) continue;

                            _render(_pcmBuffers[i], FramesPerBuffer);
                            lock (_deviceGate)
                            {
                                if (!_running || _hWaveOut == IntPtr.Zero) break;
                                int wr = waveOutWrite(_hWaveOut, hp, hdrSize);
                                if (wr != 0)
                                {
                                    _running = false;
                                    break;
                                }
                            }
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            }

            private void Stop()
            {
                lock (_deviceGate)
                {
                    _running = false;
                    if (_hWaveOut != IntPtr.Zero)
                    {
                        try { waveOutReset(_hWaveOut); } catch { }
                    }
                }
                try { _doneEvent?.Set(); } catch { }

                var t = _worker;
                _worker = null;
                bool exited = true;
                if (t != null && t.IsAlive && !ReferenceEquals(t, Thread.CurrentThread))
                {
                    try { exited = t.Join(500); }
                    catch { exited = false; }
                }
                if (exited)
                    CleanupNative();
            }

            private void CleanupNative()
            {
                IntPtr handle;
                lock (_deviceGate)
                {
                    handle = _hWaveOut;
                    _hWaveOut = IntPtr.Zero;
                }
                if (handle != IntPtr.Zero)
                {
                    try { waveOutReset(handle); } catch { }
                }
                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                for (int i = 0; i < BufferCount; ++i)
                {
                    bool canFree = true;
                    if (handle != IntPtr.Zero && _prepared[i] && _headerPtrs[i] != IntPtr.Zero)
                    {
                        try
                        {
                            if (waveOutUnprepareHeader(handle, _headerPtrs[i], hdrSize) != 0)
                                canFree = false;
                        }
                        catch { canFree = false; }
                    }
                    _prepared[i] = false;
                    if (canFree)
                    {
                        if (_headerPtrs[i] != IntPtr.Zero)
                        {
                            Marshal.FreeHGlobal(_headerPtrs[i]);
                            _headerPtrs[i] = IntPtr.Zero;
                        }
                        if (_pcmHandles[i].IsAllocated)
                            _pcmHandles[i].Free();
                        _pcmBuffers[i] = Array.Empty<short>();
                    }
                }
                bool closedOk = handle == IntPtr.Zero;
                if (handle != IntPtr.Zero)
                {
                    try { closedOk = waveOutClose(handle) == 0; } catch { closedOk = false; }
                }
                if (closedOk)
                {
                    try { _doneEvent?.Dispose(); } catch { }
                }
                _doneEvent = null;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                Stop();
            }
        }
    }
}
