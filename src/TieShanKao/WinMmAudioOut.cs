#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TieShanKao;

// Streams 48 kHz stereo 16-bit PCM via Windows winmm.dll waveOut.
// Avoids UnityEngine.AudioClip.Create / SetData (stripped in IL2CPP) and cuts
// off immediately via waveOutReset when the gesture ends or is interrupted.
internal sealed class WinMmAudioOut : IDisposable
{
    private const uint WAVE_MAPPER = 0xFFFFFFFFu;
    private const uint CALLBACK_EVENT = 0x00050000u;
    private const uint WHDR_DONE = 0x00000001u;
    private const int BufferCount = 4;
    private const int FramesPerBuffer = 512;
    private static readonly int HeaderFlagsOffset = Marshal.OffsetOf<WAVEHDR>(nameof(WAVEHDR.dwFlags)).ToInt32();

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct WAVEFORMATEX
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
    internal struct WAVEHDR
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
    private static extern int waveOutPause(IntPtr hwo);

    [DllImport("winmm.dll")]
    private static extern int waveOutRestart(IntPtr hwo);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr hwo);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr hwo);

    private readonly CueMixer mixer;
    private readonly Action<string> log;
    private readonly object deviceGate = new();
    private readonly short[][] pcmBuffers = new short[BufferCount][];
    private readonly GCHandle[] pcmHandles = new GCHandle[BufferCount];
    private readonly IntPtr[] headerPtrs = new IntPtr[BufferCount];
    private readonly bool[] prepared = new bool[BufferCount];
    private AutoResetEvent? doneEvent;
    private IntPtr hWaveOut;
    private Thread? worker;
    private volatile bool running;
    private bool paused;
    private bool disposed;

    internal WinMmAudioOut(CueMixer mixer, Action<string> log)
    {
        this.mixer = mixer;
        this.log = log;
    }

    internal bool Start()
    {
        if (disposed || hWaveOut != IntPtr.Zero) return false;
        try
        {
            uint sr = (uint)mixer.SampleRate;
            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1,
                nChannels = 2,
                nSamplesPerSec = sr,
                nBlockAlign = 4,
                nAvgBytesPerSec = sr * 4u,
                wBitsPerSample = 16,
                cbSize = 0
            };

            doneEvent = new AutoResetEvent(false);
            int openRes = waveOutOpen(out hWaveOut, WAVE_MAPPER, ref fmt, doneEvent.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
            if (openRes != 0 || hWaveOut == IntPtr.Zero)
            {
                log($"Audio device unavailable (waveOutOpen={openRes}); continuing muted.");
                CleanupNative();
                return false;
            }

            uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
            uint bufBytes = FramesPerBuffer * 4u;
            for (int i = 0; i < BufferCount; i++)
            {
                pcmBuffers[i] = new short[FramesPerBuffer * 2];
                pcmHandles[i] = GCHandle.Alloc(pcmBuffers[i], GCHandleType.Pinned);
                headerPtrs[i] = Marshal.AllocHGlobal((int)hdrSize);
                var hdr = new WAVEHDR
                {
                    lpData = pcmHandles[i].AddrOfPinnedObject(),
                    dwBufferLength = bufBytes,
                    dwBytesRecorded = 0,
                    dwUser = UIntPtr.Zero,
                    dwFlags = 0,
                    dwLoops = 0,
                    lpNext = IntPtr.Zero,
                    reserved = UIntPtr.Zero
                };
                Marshal.StructureToPtr(hdr, headerPtrs[i], false);
                int prep = waveOutPrepareHeader(hWaveOut, headerPtrs[i], hdrSize);
                if (prep != 0)
                    throw new InvalidOperationException($"waveOutPrepareHeader failed ({prep}).");
                prepared[i] = true;
            }

            for (int i = 0; i < BufferCount; i++)
            {
                mixer.RenderStereoPcm16(pcmBuffers[i], FramesPerBuffer);
                int wr = waveOutWrite(hWaveOut, headerPtrs[i], hdrSize);
                if (wr != 0)
                    throw new InvalidOperationException($"waveOutWrite failed ({wr}).");
            }

            running = true;
            worker = new Thread(PumpLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "TieShanKao.Audio"
            };
            worker.Start();
            return true;
        }
        catch (Exception e)
        {
            log("Audio output error: " + e.Message);
            Stop();
            return false;
        }
    }

    internal void SetPaused(bool value)
    {
        lock (deviceGate)
        {
            if (disposed || !running || hWaveOut == IntPtr.Zero || paused == value) return;
            paused = value;
            try
            {
                if (value) waveOutPause(hWaveOut);
                else waveOutRestart(hWaveOut);
            }
            catch (Exception e)
            {
                log("Audio pause toggle failed: " + e.Message);
            }
        }
    }

    private void PumpLoop()
    {
        uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
        while (running)
        {
            try
            {
                doneEvent?.WaitOne(50);
                if (!running || hWaveOut == IntPtr.Zero) break;
                for (int i = 0; i < BufferCount && running; i++)
                {
                    IntPtr hp = headerPtrs[i];
                    if (hp == IntPtr.Zero) continue;
                    uint flags = unchecked((uint)Marshal.ReadInt32(hp, HeaderFlagsOffset));
                    if ((flags & WHDR_DONE) == 0) continue;
                    mixer.RenderStereoPcm16(pcmBuffers[i], FramesPerBuffer);
                    lock (deviceGate)
                    {
                        if (!running || hWaveOut == IntPtr.Zero) break;
                        int wr = waveOutWrite(hWaveOut, hp, hdrSize);
                        if (wr != 0)
                        {
                            log($"Audio write failed ({wr}); stopping audio.");
                            running = false;
                            break;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (running) log("Audio pump stopped: " + e.Message);
                break;
            }
        }
    }

    internal void Stop()
    {
        mixer.Stop();
        lock (deviceGate)
        {
            running = false;
            paused = false;
            var handle = hWaveOut;
            if (handle != IntPtr.Zero)
            {
                try { waveOutReset(handle); } catch { }
            }
        }
        try { doneEvent?.Set(); } catch { }
        var t = worker;
        worker = null;
        bool exited = true;
        if (t != null && t.IsAlive && !ReferenceEquals(t, Thread.CurrentThread))
        {
            try { exited = t.Join(500); }
            catch { exited = false; }
        }
        if (!exited)
        {
            log("Audio pump did not exit within 500ms; skipping native buffer free.");
            return;
        }
        CleanupNative();
    }

    private void CleanupNative()
    {
        IntPtr handle;
        lock (deviceGate)
        {
            handle = hWaveOut;
            hWaveOut = IntPtr.Zero;
        }
        if (handle != IntPtr.Zero)
        {
            try { waveOutReset(handle); } catch { }
        }
        uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
        for (int i = 0; i < BufferCount; i++)
        {
            bool canFree = true;
            if (handle != IntPtr.Zero && prepared[i] && headerPtrs[i] != IntPtr.Zero)
            {
                try
                {
                    int unprep = waveOutUnprepareHeader(handle, headerPtrs[i], hdrSize);
                    if (unprep != 0)
                    {
                        log($"waveOutUnprepareHeader returned {unprep}; skipping buffer free.");
                        canFree = false;
                    }
                }
                catch
                {
                    canFree = false;
                }
            }
            prepared[i] = false;
            if (canFree)
            {
                if (headerPtrs[i] != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(headerPtrs[i]);
                    headerPtrs[i] = IntPtr.Zero;
                }
                if (pcmHandles[i].IsAllocated)
                    pcmHandles[i].Free();
                pcmBuffers[i] = Array.Empty<short>();
            }
        }
        bool closedOk = handle == IntPtr.Zero;
        if (handle != IntPtr.Zero)
        {
            try { closedOk = waveOutClose(handle) == 0; } catch { closedOk = false; }
        }
        if (closedOk)
        {
            try { doneEvent?.Dispose(); } catch { }
        }
        doneEvent = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Stop();
    }
}
