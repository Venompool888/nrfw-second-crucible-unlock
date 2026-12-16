#nullable enable
using System;
using System.Runtime.InteropServices;
using Core = Il2CppMoon.Forsaken.Core;
using UnityEngine;

namespace NRFWJadeStaff
{
    // Windows PCM layer for the local player's motion only. Wwise retains spatial sound and
    // all contact responses. No paths, callback threads or changes to device/session volume.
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

        private static readonly IntPtr[] Buffers = new IntPtr[3];
        private static readonly object Gate = new();
        private static readonly uint HeaderSize = (uint)sizeof(Header);
        private static readonly short[][] Sounds = new short[(int)JadeTone.Kick][];
        private static IntPtr _device;
        private static bool _failed;
        internal static float Volume;

        private static float Gain()
        {
            if (Volume <= 0 || !Application.isFocused || Time.timeScale <= 0) return 0;
            var settings = Core.SettingsData;
            if (settings == null) return 0;
            return JadeStaffSound.Gain(settings.OverallVolume?.GetNormalizedValue() ?? 0,
                settings.SoundFXVolume?.GetNormalizedValue() ?? 0, Volume);
        }

        internal static void WarmUp() { lock (Gate) Open(); }
        internal static void Play(JadeTone tone) { lock (Gate) Submit(tone); }
        internal static void Stop() { lock (Gate) Close(); }

        private static void Open()
        {
            if (_failed || _device != IntPtr.Zero) return;
            try
            {
                if (Gain() <= 0) return;
                int capacity = 0;
                for (int i = 0; i < Sounds.Length; ++i)
                {
                    Sounds[i] ??= JadeStaffSound.Render((JadeTone)i);
                    capacity = Math.Max(capacity, Sounds[i].Length);
                }
                var format = new Format { Tag = 1, Channels = 1, Rate = JadeStaffSound.SampleRate,
                    BytesPerSecond = JadeStaffSound.SampleRate * 2, BlockAlign = 2, Bits = 16 };
                Check(waveOutOpen(out var device, uint.MaxValue, ref format, IntPtr.Zero, IntPtr.Zero, 0));
                _device = device;
                for (int i = 0; i < Buffers.Length; ++i)
                {
                    Buffers[i] = Marshal.AllocHGlobal(sizeof(Header) + capacity * sizeof(short));
                    *(Header*)Buffers[i] = default;
                }
                JadeStaffMod.Write("Studio staff motion audio ready: original PCM, 48 kHz");
            }
            catch (Exception e) { Disable(e); }
        }

        private static void Submit(JadeTone tone)
        {
            if (_failed || tone == JadeTone.Kick) return;
            try
            {
                Open();
                if (_device == IntPtr.Zero) return;
                float gain = Gain();
                if (gain <= 0) return;
                var pcm = Sounds[(int)tone];
                foreach (IntPtr slot in Buffers)
                {
                    var h = (Header*)slot;
                    if ((h->Flags & 0x10) != 0) continue; // WHDR_INQUEUE: still owned by the driver
                    if ((h->Flags & 2) != 0) Check(waveOutUnprepareHeader(_device, h, HeaderSize));
                    *h = new Header { Data = slot + sizeof(Header), Length = (uint)(pcm.Length * sizeof(short)) };
                    var output = new Span<short>((void*)h->Data, pcm.Length);
                    for (int i = 0; i < pcm.Length; ++i) output[i] = (short)(pcm[i] * gain);
                    Check(waveOutPrepareHeader(_device, h, HeaderSize));
                    Check(waveOutWrite(_device, h, HeaderSize));
                    return;
                }
            }
            catch (Exception e) { Disable(e); }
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
            if (_device == IntPtr.Zero) return;
            try
            {
                waveOutReset(_device);
                for (int i = 0; i < Buffers.Length; ++i)
                {
                    var h = (Header*)Buffers[i];
                    if (h == null) continue;
                    // Never free storage while a device could still own it.
                    if ((h->Flags & 2) != 0 && waveOutUnprepareHeader(_device, h, HeaderSize) != 0)
                    {
                        _failed = true;
                        continue;
                    }
                    Marshal.FreeHGlobal(Buffers[i]);
                    Buffers[i] = IntPtr.Zero;
                }
                if (waveOutClose(_device) == 0) _device = IntPtr.Zero;
                else _failed = true;
            }
            catch { _failed = true; }
        }
    }
}
