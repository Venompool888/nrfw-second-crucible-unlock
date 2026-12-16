#nullable enable
using System;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using V = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace NRFWJadeStaff
{
    internal readonly record struct JadeTrailPose(JadeStaffBeats Beats, int Request, float Frame);

    // One emitter and one reusable submission buffer per equipped staff. No simulated
    // enchantment or damage school change. Failures here cannot interrupt the animator.
    internal sealed class JadeStaffTrailView
    {
        private readonly JadeStaffTrail _trail = new();
        private GameObject? _host;
        private ParticleSystem? _system;
        private Il2CppStructArray<ParticleSystem.Particle>? _buffer;
        private Material? _material;
        private Texture2D? _sprite;
        private bool _disabled, _playing;

        internal void Update(Transform staff, Vector3 tipA, Vector3 tipB, in JadeTrailPose pose)
        {
            if (_disabled) return;
            try
            {
                var a = staff.TransformPoint(tipA);
                var b = staff.TransformPoint(tipB);
                _trail.Step(pose.Beats, pose.Request, pose.Frame, Time.time, new V(a.x, a.y, a.z), new V(b.x, b.y, b.z));
                if (_trail.Count == 0)
                {
                    Stop();
                    return;
                }
                if (_system == null) Create(staff);
                if (!_playing)
                {
                    _system!.Play(false);
                    _playing = true;
                }
                for (int i = 0; i < _trail.Count; ++i)
                {
                    var p = _trail[i];
                    float fade = p.Weight;
                    float size = p.Size * (.42f + .58f * fade);
                    // The six Particle setters are IL2CPP calls, each a plain field store
                    // on this build. Fill the value type directly and cross into Unity once.
                    _buffer![i] = new ParticleSystem.Particle
                    {
                        m_Position = new Vector3(p.Position.X, p.Position.Y, p.Position.Z),
                        m_StartSize = new Vector3(size, size, size),
                        m_StartColor = new Color32(p.Red, p.Green, p.Blue, (byte)(p.Alpha * fade * fade)),
                        m_StartLifetime = .25f,
                        m_Lifetime = .25f,
                        m_RandomSeed = (uint)i + 1
                    };
                }
                _system!.SetParticles(_buffer, _trail.Count);
            }
            catch (Exception ex)
            {
                _disabled = true;
                Dispose();
                JadeStaffMod.Write("WARN Studio staff trail disabled for this view: " + ex.Message);
            }
        }

        private void Create(Transform staff)
        {
            _host = new GameObject("NRFW_StaffTrail") { hideFlags = HideFlags.DontSave, layer = staff.gameObject.layer };
            _host.SetActive(false);
            var anchor = _host.transform;
            anchor.SetParent(staff);
            anchor.localPosition = Vector3.zero;
            anchor.localRotation = Quaternion.identity;
            anchor.localScale = Vector3.one;

            _system = _host.AddComponent(Il2CppType.Of<ParticleSystem>())?.TryCast<ParticleSystem>()
                ?? throw new InvalidOperationException("ParticleSystem missing");
            var renderer = _host.GetComponent<ParticleSystemRenderer>()
                ?? throw new InvalidOperationException("particle renderer missing");
            var main = _system.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = JadeStaffTrail.Capacity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = _system.emission;
            emission.enabled = false;
            _buffer = new Il2CppStructArray<ParticleSystem.Particle>(JadeStaffTrail.Capacity);

            _sprite = new Texture2D(JadeStaffTrail.Width, JadeStaffTrail.Width, TextureFormat.RGBA32, false, false)
            {
                name = "NRFW_StaffGlow", hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var rgba = JadeStaffTrail.Sprite();
            unsafe
            {
                fixed (byte* pixels = rgba) _sprite.LoadRawTextureData((IntPtr)pixels, rgba.Length);
            }
            _sprite.Apply(false, true);

            foreach (string name in new[] { "forsaken/baseSimple_Particle", "Legacy Shaders/Particles/Additive", "Sprites/Default" })
            {
                var shader = Shader.Find(name);
                if (shader == null || !shader.isSupported) continue;
                _material = new Material(shader) { hideFlags = HideFlags.DontSave, renderQueue = 3000 };
                if (_material.HasProperty("_MainTex")) _material.SetTexture("_MainTex", _sprite);
                else if (_material.HasProperty("_BaseMap")) _material.SetTexture("_BaseMap", _sprite);
                else _material.mainTexture = _sprite;
                if (_material.HasProperty("_TintColor")) _material.SetColor("_TintColor", new Color(.74f, 1.5f, .88f, .9f));
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.sharedMaterial = _material;
                _host.SetActive(true);
                JadeStaffMod.Write("Studio staff trail active: " + name);
                return;
            }
            throw new InvalidOperationException("no supported transparent particle shader");
        }

        private void Stop()
        {
            if (!_playing) return;
            _playing = false;
            if (_system != null) _system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        internal void Clear()
        {
            _trail.Clear();
            try { Stop(); } catch { }
        }

        internal void Dispose()
        {
            Clear();
            try { if (_host != null) Object.Destroy(_host); } catch { }
            try { if (_material != null) Object.Destroy(_material); } catch { }
            try { if (_sprite != null) Object.Destroy(_sprite); } catch { }
            _host = null;
            _system = null;
            _material = null;
            _sprite = null;
            _buffer = null;
        }
    }
}
