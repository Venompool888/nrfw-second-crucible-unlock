#nullable enable
using System;
using System.Runtime.InteropServices;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppQuantum;
using UnityEngine;
using Core = Il2CppMoon.Forsaken.Core;
using EntityView = Il2CppMoon.Forsaken.EntityView;

namespace NRFWJadeStaff
{
    // All Wwise calls run on the presentation thread. The engine owns a copy of our
    // private bank while equipped. No second audio device, mixer or global StopAll.
    internal static class JadeStaffAccent
    {
        private readonly record struct Voice(uint Playing, uint Event, JadeSoundEmitter? Point);
        private static readonly Voice[] Voices = new Voice[12];
        private static JadeStaffBank? _samples;
        private static JadeWwiseBank? _bank;
        private static bool _owned, _failed;
        private static int _viewThread;
        internal static float Volume;
        internal static bool HasHits => Ready && _samples?.HasHits == true;
        internal static bool ReplacesNative(JadeTone tone, bool submitted) => _samples?.ReplacesNative(tone, submitted) == true;
        internal static bool Ready => _owned && !_failed && Volume > 0 &&
            Environment.CurrentManagedThreadId == _viewThread;

        internal static void Load(string? assets)
        {
            if (Volume <= 0) return;
            try
            {
                _samples = JadeStaffBank.Load(assets);
                _bank = JadeWwiseBank.Build(_samples, Volume);
                JadeStaffMod.Write($"Studio staff local PCM samples={_samples.Count} hits={_samples.HasHits}");
            }
            catch (Exception e) { Disable(e); }
        }

        private static unsafe void Mount(byte[] data)
        {
            if (!JadeWwiseBank.Supports(AkSoundEngine.GetMajorMinorVersion(), AkSoundEngine.GetSubminorBuildVersion()))
                throw new NotSupportedException("unsupported Wwise version");
            void* p = NativeMemory.AlignedAlloc((nuint)((data.Length + 15) & ~15), 16);
            try
            {
                Marshal.Copy(data, 0, (IntPtr)p, data.Length);
                var result = AkSoundEngine.LoadBankMemoryCopy((IntPtr)p, (uint)data.Length, out uint id);
                // A duplicate bank belongs to someone else. Never unload it or post to it.
                if (result != AKRESULT.AK_Success || id != JadeWwiseBank.Id)
                    throw new InvalidOperationException($"memory bank refused: {result}");
                _owned = true;
            }
            finally { NativeMemory.AlignedFree(p); }
        }

        internal static void Pump()
        {
            if (_failed || _bank == null || Volume <= 0) return;
            try
            {
                if (!AkSoundEngine.IsInitialized() || !WwiseGlobalDefinitions.IsInitialized)
                {
                    if (_owned) Stop();
                    return;
                }
                _viewThread = Environment.CurrentManagedThreadId;
                if (!_owned)
                {
                    Mount(_bank.Data);
                    JadeStaffMod.Write($"Studio staff Wwise ready events={_bank.Count} trim={Volume:F2}");
                }
                for (int i = 0; i < Voices.Length; ++i)
                {
                    var v = Voices[i];
                    if (v.Playing == 0 || AkSoundEngine.GetEventIDFromPlayingID(v.Playing) == v.Event) continue;
                    Voices[i] = default;
                    v.Point?.Dispose();
                }
            }
            catch (Exception e) { Disable(e); }
        }

        // Settings only gate muted sounds. Wwise applies master/SFX gain along the bus path.
        private static bool Audible()
        {
            if (!Ready || !Application.isFocused || Time.timeScale <= 0) return false;
            var settings = Core.SettingsData;
            return settings != null && JadeStaffSound.Gain(settings.OverallVolume?.GetNormalizedValue() ?? 0,
                settings.SoundFXVolume?.GetNormalizedValue() ?? 0, Volume) > 0;
        }

        private static bool Post(uint eventId, SoundHost? host, JadeSoundEmitter? point = null)
        {
            if (eventId == 0 || host == null || !host.IsActive) return false;
            ulong id = host.Id;
            if (id == 0) id = host.GameObject;
            if (id == 0 || id == ulong.MaxValue) return false;
            for (int i = 0; i < Voices.Length; ++i)
            {
                if (Voices[i].Playing != 0) continue;
                uint playing = AkSoundEngine.PostEvent(eventId, id);
                if (playing == 0) return false;
                Voices[i] = new Voice(playing, eventId, point);
                return true;
            }
            return false;
        }

        internal static bool Play(JadeTone tone, int variant, SoundHost? host)
        {
            try
            {
                return Audible() && Post(_bank!.EventId(_samples!.Motion(tone, variant)), host);
            }
            catch (Exception e) { Disable(e); return false; }
        }

        internal static bool Play(JadeImpactCue cue, EventDamageResolved hit, out string source)
        {
            source = "none";
            JadeSoundEmitter? point = null;
            try
            {
                if (!Audible()) return false;
                uint eventId = _bank!.EventId(_samples!.Hit(cue.Sound, cue.Variant));
                if (eventId == 0) return false;
                var target = hit.HitEntity;
                bool bound = EntityViewTracker.TryGetByEntityRef(target, out EntityView view) &&
                    view != null && view.IsBoundToEntity && view.EntityRef.Raw == target.Raw;
                if (bound)
                {
                    var host = view!.PrimarySoundHost;
                    // Borrow the target's registered position/room. Do not move it or change its switches.
                    if (Post(eventId, host)) { source = "target"; return true; }
                }

                // Lethal hits can outlive the view. Keep the last contact in world space.
                Vector3 position = FPMathUtils.ToUnityVector3(hit.Damage.HitPosition);
                if (position.x == 0 && position.y == 0 && position.z == 0)
                {
                    if (!bound) return false;
                    position = view!.transform.position;
                }
                point = new JadeSoundEmitter();
                if (!Post(eventId, point.At(null, position), point)) return false;
                point = null; // released when this playing ID ends
                source = "point";
                return true;
            }
            catch (Exception e) { JadeStaffMod.ReportError("staff-hit-source", e); return false; }
            finally { point?.Dispose(); }
        }

        internal static void Stop()
        {
            if (!_owned) return;
            _owned = false;
            try
            {
                if (!AkSoundEngine.IsInitialized()) return;
                try
                {
                    foreach (var v in Voices)
                        if (v.Playing != 0 && AkSoundEngine.GetEventIDFromPlayingID(v.Playing) == v.Event)
                            AkSoundEngine.StopPlayingID(v.Playing, 0, AkCurveInterpolation.AkCurveInterpolation_Linear);
                }
                finally
                {
                    var result = AkSoundEngine.UnloadBank(JadeWwiseBank.Id, IntPtr.Zero);
                    if (result != AKRESULT.AK_Success) throw new InvalidOperationException($"memory bank unload: {result}");
                }
            }
            catch (Exception e) { Disable(e); }
            finally
            {
                foreach (var v in Voices) v.Point?.Dispose();
                Array.Clear(Voices);
                _viewThread = 0;
            }
        }

        private static void Disable(Exception e)
        {
            if (_failed) return;
            _failed = true;
            Stop();
            JadeStaffMod.Write($"WARN Studio staff Wwise accents disabled, native cues retained: {e.Message}");
        }
    }
}
