#nullable enable
using System;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppMoon.Wwise.MoonWwiseTypes;
using UnityEngine;

namespace NRFWJadeStaff
{
    // Private SoundHosts only. Parenting lets the native position and room updates
    // follow the animated tip or toe even after the attack cue has been consumed.
    internal sealed class JadeSoundEmitter : IDisposable
    {
        private GameObject? _child;
        private SoundHost? _host;

        internal SoundHost? At(Transform? parent, Vector3 offset)
        {
            if (!float.IsFinite(offset.x) || !float.IsFinite(offset.y) || !float.IsFinite(offset.z))
                return null;
            if (_child == null || _host == null)
            {
                Dispose();
                _child = new GameObject("NRFW_JadeStaffSound");
                _child.SetActive(false);
                _host = _child.AddComponent(Il2CppType.Of<SoundHost>())?.TryCast<SoundHost>();
                if (_host == null) { Dispose(); return null; }
                _host.SyncPosition = true;
                _host.UseSpatialRoomReverb = true;
                _host.StartEvents = new Il2CppReferenceArray<EventReference>(0);
                _host.StopFadeCurve = AkCurveInterpolation.AkCurveInterpolation_Linear;
                _host.StopFadeTime = .02f;
                _host.Offset = Vector3.zero;
            }
            Transform t = _child.transform;
            if (t.parent != parent) t.SetParent(parent, false, false);
            t.localPosition = offset;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one;
            if (!_child.activeSelf) _child.SetActive(true);
            if (!_host.IsActive) return null;

            // Prime the first sample before the next native LateUpdate.
            Vector3 pos = t.position;
            ulong id = _host.Id;
            if (id == 0) id = _host.GameObject;
            if (id == 0 || id == ulong.MaxValue ||
                AkSoundEngine.SetObjectPosition(id, pos, _host.Front, _host.Top) != AKRESULT.AK_Success) return null;
            _host.UpdateSpatialRoomId(PlayerAudioManager.GetLastTouchedRoomId(pos));
            return _host;
        }

        public void Dispose()
        {
            var child = _child;
            _host = null;
            _child = null;
            try
            {
                if (child == null) return;
                child.SetActive(false);
                child.transform.SetParent(null, false, false);
                UnityEngine.Object.Destroy(child);
            }
            catch (Exception e) { JadeStaffMod.ReportError("staff-emitter-dispose", e); }
        }
    }
}
