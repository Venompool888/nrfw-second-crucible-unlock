#nullable enable
using System;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace NRFWJadeStaff
{
    internal static class JadeRender
    {
        internal static GameObject Child(Transform parent, string name)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave, layer = parent.gameObject.layer };
            try
            {
                go.SetActive(false);
                Transform anchor = go.transform;
                anchor.SetParent(parent);
                anchor.localPosition = Vector3.zero;
                anchor.localRotation = Quaternion.identity;
                anchor.localScale = Vector3.one;
                return go;
            }
            catch { Destroy(go); throw; }
        }

        internal static unsafe Texture2D Texture(string name, int w, int h, byte[] rgba, bool repeat = false)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.DontSave };
            try
            {
                tex.name = name;
                tex.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                fixed (byte* pixels = rgba) tex.LoadRawTextureData((IntPtr)pixels, rgba.Length);
                tex.Apply(false, true);
                return tex;
            }
            catch { Destroy(tex); throw; }
        }

        // Both shaders are present in the player resources. The legacy shader doubles
        // vertex * tint, whereas Sprites/Default multiplies directly.
        internal static Material Translucent(Texture2D texture, int queue)
        {
            var shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            if (shader == null || !shader.isSupported) shader = Shader.Find("Sprites/Default");
            if (shader == null || !shader.isSupported) throw new InvalidOperationException("no transparent particle shader");
            var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
            try
            {
                mat.renderQueue = queue;
                mat.SetTexture("_MainTex", texture);
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", new Color(.5f, .5f, .5f, .5f));
                return mat;
            }
            catch { Destroy(mat); throw; }
        }

        internal static void Destroy(Object? obj)
        {
            try { if (obj != null) Object.Destroy(obj); } catch { }
        }
    }

    // Core lights stay in local space so they move and shrink with the jade.
    internal sealed class JadeParticles
    {
        private GameObject? _host;
        private ParticleSystem? _system;
        private JadeParticleBuffer? _buffer;
        private Material? _material;
        private Texture2D? _sprite;
        private bool _playing;

        internal void Ensure(Transform staff, int capacity)
        {
            if (_system != null) return;
            const string name = "NRFW_JadeCore";
            _buffer = new JadeParticleBuffer(capacity);
            _host = JadeRender.Child(staff, name);
            _system = _host.AddComponent(Il2CppType.Of<ParticleSystem>())?.TryCast<ParticleSystem>()
                ?? throw new InvalidOperationException("ParticleSystem missing");
            var renderer = _host.GetComponent<ParticleSystemRenderer>()
                ?? throw new InvalidOperationException("particle renderer missing");
            var main = _system.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = capacity;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var emission = _system.emission;
            emission.enabled = false;
            _sprite = JadeRender.Texture(name, JadeEmerald.MoteWidth, JadeEmerald.MoteWidth, JadeEmerald.MoteSprite());
            _material = JadeRender.Translucent(_sprite, 2998);
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = _material;
            _host.SetActive(true);
        }

        internal void Set(int i, Vector3 position, float size, Color32 color)
        {
            _buffer!.Particles[i] = new ParticleSystem.Particle
            {
                m_Position = position,
                m_StartSize = new Vector3(size, size, size),
                m_StartColor = color,
                m_StartLifetime = .25f,
                m_Lifetime = .25f,
                m_RandomSeed = (uint)i + 1
            };
        }

        internal void Draw()
        {
            var system = _system ?? throw new InvalidOperationException("Missing particle system");
            bool starting = !_playing;
            if (starting)
            {
                system.Play(false);
                _playing = true;
            }
            _buffer!.Upload(system);
            if (starting)
                JadeStaffMod.Write($"NRFW_JadeCore active: native upload count={_buffer.Particles.Length}");
        }

        internal void Clear()
        {
            if (!_playing) return;
            _playing = false;
            try { if (_system != null) _system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear); } catch { }
        }

        internal void Dispose()
        {
            Clear();
            JadeRender.Destroy(_host);
            JadeRender.Destroy(_material);
            JadeRender.Destroy(_sprite);
            _host = null;
            _system = null;
            _material = null;
            _sprite = null;
            _buffer = null;
        }
    }
}
