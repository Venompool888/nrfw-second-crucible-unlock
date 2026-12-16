#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Core = Il2CppMoon.Forsaken.Core;
using UnityEngine;

namespace NRFWJadeStaff
{
    // Local one-shots over native positional Wwise audio. A single waveOut stream would
    // queue a hit *behind* the preceding whoosh. Each bounded voice owns its own stream.
    internal static unsafe class JadeStaffAccent
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Format
        {
            public ushort Tag, Channels;
            public uint Rate, BytesPerSecond;
            public ushort BlockAlign, Bits, Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public IntPtr Data;
            public uint Length, Recorded;
            public UIntPtr User;
            public uint Flags, Loops;
            public IntPtr Next;
            public UIntPtr Reserved;
        }

        private const string WinMm = "winmm.dll";
        [DllImport(WinMm), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint waveOutOpen(out IntPtr device, uint id, ref Format format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport(WinMm), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint waveOutPrepareHeader(IntPtr device, Header* header, uint size);
        [DllImport(WinMm), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint waveOutWrite(IntPtr device, Header* header, uint size);
        [DllImport(WinMm), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint waveOutReset(IntPtr device);
        [DllImport(WinMm), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint waveOutUnprepareHeader(IntPtr device, Header* header, uint size);
        [DllImport(WinMm), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint waveOutClose(IntPtr device);

        private static readonly IntPtr[] Devices = new IntPtr[6];
        private static readonly IntPtr[] Buffers = new IntPtr[Devices.Length];
        private static readonly object Gate = new();
        private static readonly uint HeaderSize = (uint)sizeof(Header);
        private static JadeStaffBank _bank = JadeStaffBank.Load(null);
        private static volatile bool _failed, _ready, _opening;
        private static int _generation;
        internal static float Volume;
        internal static bool HasHits => !_failed && Volume > 0 && _bank.HasHits;

        internal static void Load(string? assets)
        {
            if (Volume <= 0) return;
            _bank = JadeStaffBank.Load(assets);
            JadeStaffMod.Write($"Studio staff local PCM samples={_bank.Count} hits={_bank.HasHits}");
        }

        private static float Gain()
        {
            if (Volume <= 0 || !Application.isFocused || Time.timeScale <= 0) return 0;
            var settings = Core.SettingsData;
            if (settings == null) return 0;
            return JadeStaffSound.Gain(settings.OverallVolume?.GetNormalizedValue() ?? 0,
                settings.SoundFXVolume?.GetNormalizedValue() ?? 0, Volume);
        }

        internal static void WarmUp()
        {
            if (_failed || _ready || _opening || Volume <= 0) return;
            try
            {
                // Evaluate the Unity settings on the view thread. Only WinMM setup runs
                // on the worker. No attack waits for a cold output device.
                if (Gain() <= 0) return;
                lock (Gate)
                {
                    if (_failed || _ready || _opening) return;
                    _opening = true;
                    int generation = _generation;
                    _ = Task.Run(() =>
                    {
                        lock (Gate)
                        {
                            try { if (generation == _generation) Open(); }
                            finally { _opening = false; }
                        }
                    });
                }
            }
            catch (Exception e)
            {
                lock (Gate) { _opening = false; Disable(e); }
            }
        }

        internal static bool Play(JadeTone tone, int variant) => Play(_bank.Motion(tone, variant));
        internal static bool Play(JadeImpactCue cue) => Play(_bank.Hit(cue.Sound, cue.Variant));

        private static bool Play(short[] pcm)
        {
            if (pcm.Length == 0) return false;
            if (!_ready) { WarmUp(); return false; }
            lock (Gate) return _ready && Submit(pcm);
        }

        internal static void Stop()
        {
            lock (Gate) { _generation++; Close(); }
        }

        private static void Open()
        {
            if (_failed || Devices[0] != IntPtr.Zero) return;
            try
            {
                var format = new Format { Tag = 1, Channels = 1, Rate = JadeStaffSound.SampleRate,
                    BytesPerSecond = JadeStaffSound.SampleRate * 2, BlockAlign = 2, Bits = 16 };
                int voices = _bank.HasHits ? Devices.Length : 3;
                for (int i = 0; i < voices; ++i)
                {
                    Check(waveOutOpen(out var device, uint.MaxValue, ref format, IntPtr.Zero, IntPtr.Zero, 0));
                    Devices[i] = device;
                    Buffers[i] = Marshal.AllocHGlobal(sizeof(Header) + JadeStaffBank.MaxSamples * sizeof(short));
                    *(Header*)Buffers[i] = default;
                }
                _ready = true;
                JadeStaffMod.Write($"Studio staff audio ready: 48 kHz voices={voices}");
            }
            catch (Exception e) { Disable(e); }
        }

        private static bool Submit(short[] pcm)
        {
            if (_failed || pcm.Length > JadeStaffBank.MaxSamples) return false;
            try
            {
                float gain = Gain();
                if (gain <= 0) return false;
                for (int i = 0; i < Buffers.Length; ++i)
                {
                    IntPtr slot = Buffers[i], device = Devices[i];
                    if (device == IntPtr.Zero || slot == IntPtr.Zero) continue;
                    var h = (Header*)slot;
                    if ((Volatile.Read(ref h->Flags) & 0x10) != 0) continue; // WHDR_INQUEUE: still owned by the driver
                    if ((h->Flags & 2) != 0) Check(waveOutUnprepareHeader(device, h, HeaderSize));
                    *h = new Header { Data = slot + sizeof(Header), Length = (uint)(pcm.Length * sizeof(short)) };
                    var output = new Span<short>((void*)h->Data, pcm.Length);
                    for (int j = 0; j < pcm.Length; ++j) output[j] = (short)(pcm[j] * gain);
                    Check(waveOutPrepareHeader(device, h, HeaderSize));
                    Check(waveOutWrite(device, h, HeaderSize));
                    return true;
                }
            }
            catch (Exception e) { Disable(e); }
            return false;
        }

        private static void Check(uint code)
        {
            if (code != 0) throw new InvalidOperationException("waveOut " + code);
        }

        private static void Disable(Exception e)
        {
            _failed = true;
            JadeStaffMod.Write("WARN Studio staff accent disabled: " + e.Message);
            Close();
        }

        private static void Close()
        {
            _ready = false;
            for (int i = 0; i < Devices.Length; ++i)
            {
                var device = Devices[i];
                if (device == IntPtr.Zero) continue;
                try
                {
                    Check(waveOutReset(device));
                    var h = (Header*)Buffers[i];
                    if (h != null)
                    {
                        // Unprepare before releasing any storage the device could own.
                        if ((h->Flags & 2) != 0) Check(waveOutUnprepareHeader(device, h, HeaderSize));
                        Marshal.FreeHGlobal(Buffers[i]);
                        Buffers[i] = IntPtr.Zero;
                    }
                    Check(waveOutClose(device));
                    Devices[i] = IntPtr.Zero;
                }
                catch { _failed = true; }
            }
        }
    }
}
