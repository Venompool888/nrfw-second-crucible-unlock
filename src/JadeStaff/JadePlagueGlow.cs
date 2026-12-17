#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.Pooling;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NRFWJadeStaff
{
    // Only clone visual leaves. The controller would also attach to melee effects
    // and start the enchantment sound loop. Never mutate the donor or its materials.
    internal sealed class JadePlagueGlow
    {
        private IntPtr _pool;
        private PoolRequest _request;
        private int _index = -1;
        private float _pollAt;
        private GameObject? _host;
        private readonly List<(ParticleTrail Emitter, bool Bright)> _trails = new(6);
        private readonly List<Trail> _sweeps = new(3);
        private readonly List<Material> _materials = new(9);
        private JadeFlow? _flow;
        private bool _disabled;

        internal void Update(HeroWeaponView weapon, Transform root, JadeEmerald.Layout layout, JadeFlow flow)
        {
            if (_disabled) return;
            try
            {
                var pool = PoolingSystem.Active;
                if (pool == null) return;
                if (_pool != IntPtr.Zero && pool.Pointer != _pool)
                {
                    // This binding belongs to the previous world. Only a fresh
                    // weapon view may reserve a template from the new pool.
                    Dispose();
                    _disabled = true;
                    return;
                }
                if (_host == null)
                {
                    float now = Time.unscaledTime;
                    if (now < _pollAt) return;
                    _pollAt = now + .25f;
                    var effect = Resolve(weapon, pool);
                    if (effect == null) return;
                    Attach(root, layout, effect);
                }
                if (flow == _flow) return;
                _flow = flow;
                var state = JadeEmerald.Plague(flow);
                foreach (var (particles, bright) in _trails)
                    particles.DensityScale = bright ? state.Accent : state.Mist;
                foreach (var sweep in _sweeps)
                {
                    sweep.Opacity = state.Sweep ? 1 : 0;
                    sweep.Emit = state.Sweep;
                }
                if (!_host!.activeSelf)
                {
                    _host.SetActive(true);
                    JadeStaffMod.Write($"emerald Plague layers={_trails.Count} sections={layout.Sections} tint=jade trailPoison={_sweeps.Count} fade=alpha-only");
                }
            }
            catch (Exception ex)
            {
                Dispose();
                _disabled = true;
                JadeStaffMod.Write("WARN emerald Plague particles unavailable, keeping local lights: " + ex.Message);
            }
        }

        private WeaponEnchantmentEffect? Resolve(HeroWeaponView weapon, PoolingSystem pool)
        {
            if (pool.m_prefabs == null) return null;
            if (_index < 0)
            {
                // The right-hand enchantment controller is instantiated asynchronously.
                var refs = weapon.RightHandWeapon?.WeaponEnchantments?.EffectsRefs;
                if (refs == null) return null;
                var prefab = refs[WeaponEnchantmentVisualType.Plague];
                if (prefab.IsEmpty || !pool.TryResolvePrefab(prefab, out int index) ||
                    index < 0 || index >= pool.m_prefabs.Length) return null;
                _pool = pool.Pointer;
                _request = prefab.Request(weapon.gameObject, weapon.transform.position, 1, PoolPriority.Normal);
                if (_request.IsDefault) return null;
                _index = index;
            }
            if (!_request.IsActive || _index >= pool.m_prefabs.Length)
            {
                Dispose();
                return null;
            }
            var entry = pool.m_prefabs[_index];
            if ((entry.State & PoolingSystem.PrefabState.RootLoadError) != 0)
                throw new InvalidOperationException("Plague prefab load failed");
            var template = entry.RootInstance;
            if (template == null) return null;
            return template.GetComponent(Il2CppType.Of<WeaponEnchantmentEffect>())?.TryCast<WeaponEnchantmentEffect>()
                ?? throw new InvalidOperationException("missing Plague controller");
        }

        private void Attach(Transform root, JadeEmerald.Layout layout, WeaponEnchantmentEffect effect)
        {
            // 22928553 has no direct element.Particles. Both elements use
            // element.ParticleTrail, each with its own renderer and lifetime.
            // Both VFXGraph references are null in this guarded build. Recheck
            // those and the four-component leaf shape before advancing the guard.
            var elements = effect.Elements;
            if (elements == null || elements.Length != 2 ||
                elements[0]?.ParticleTrail?.name == elements[1]?.ParticleTrail?.name)
                throw new InvalidOperationException("unexpected Plague layers");
            _host = JadeRender.Child(root, "NRFW_EmeraldPlague");
            Transform parent = _host.transform;
            for (int section = 0; section < layout.Sections; section++)
            {
                var span = layout.Section(section);
                var from = Anchor(parent, span.From);
                var to = Anchor(parent, span.To);
                for (int i = 0; i < elements.Length; ++i)
                {
                    var source = elements[i]?.ParticleTrail;
                    if (source == null || source.name is not ("SparksTrail" or "SparksTrailBright"))
                        throw new InvalidOperationException("unexpected Plague particle hierarchy");
                    AttachLayer(source, parent, from, to, source.name == "SparksTrailBright");
                }
            }

            // A missing classic-trail binding must not also remove the passive mist.
            GameObject? group = null;
            int firstMaterial = _materials.Count;
            try
            {
                var sweep = effect.Trail;
                if (sweep == null || sweep.MaterialOverride == null)
                    throw new InvalidOperationException("missing Plague sweep material");
                group = JadeRender.Child(parent, "NRFW_PlagueSweeps");
                foreach (var (mist, bright) in _trails)
                    if (!bright) AttachSweep(sweep, group.transform, mist.Base, mist.Tip);
                group.SetActive(true);
            }
            catch (Exception ex)
            {
                JadeRender.Destroy(group);
                _sweeps.Clear();
                ReleaseMaterials(firstMaterial);
                JadeStaffMod.Write("WARN Plague sweep unavailable, keeping native mist: " + ex.Message);
            }
        }

        private Material Tint(Material source, string property)
        {
            if (!source.HasProperty(property)) throw new InvalidOperationException("missing Plague " + property);
            var color = source.GetColor(property);
            var rgb = JadeEmerald.PlagueTint(color.r, color.g, color.b);
            var mat = new Material(source) { hideFlags = HideFlags.DontSave };
            _materials.Add(mat);
            mat.SetColor(property, new Color(rgb.X, rgb.Y, rgb.Z, color.a));
            return mat;
        }

        private static GameObject CloneLeaf(GameObject source, Transform parent)
        {
            if (source.transform.childCount != 0 || source.GetComponents(Il2CppType.Of<Component>()).Length != 4)
                throw new InvalidOperationException("unexpected Plague leaf hierarchy");
            var go = Object.Instantiate((Object)source, parent, false).TryCast<GameObject>()
                ?? throw new InvalidOperationException("Plague leaf instantiation failed");
            go.hideFlags = HideFlags.DontSave;
            go.layer = parent.gameObject.layer;
            return go;
        }

        private void AttachSweep(Trail source, Transform parent, Transform from, Transform to)
        {
            // The Plague-specific shader, noise mask and swirl come from MaterialOverride.
            // The leaf's ordinary renderer instead points at a generic heat material.
            var go = CloneLeaf(source.gameObject, parent);
            var sweep = go.GetComponent(Il2CppType.Of<Trail>())?.TryCast<Trail>();
            var renderer = go.GetComponent<MeshRenderer>();
            var filter = go.GetComponent<MeshFilter>();
            if (sweep == null || renderer == null || filter == null)
                throw new InvalidOperationException("incomplete Plague sweep");
            filter.sharedMesh = null;
            sweep.FirstTransformRef = new MoonReference<Transform>(from);
            sweep.SecondTransformRef = new MoonReference<Transform>(to);
            if (sweep.FirstTransformRef.SafeResolve(null)?.Pointer != from.Pointer ||
                sweep.SecondTransformRef.SafeResolve(null)?.Pointer != to.Pointer)
                throw new InvalidOperationException("unresolved Plague sweep anchors");
            var material = Tint(source.MaterialOverride, "_Tint");
            sweep.MaterialOverride = material;
            renderer.sharedMaterial = material;
            _sweeps.Add(sweep);
            go.SetActive(true);
        }

        private static Transform Anchor(Transform parent, float z)
        {
            var go = JadeRender.Child(parent, z > 0 ? "JadeForward" : "JadeRear");
            var tf = go.transform;
            tf.localPosition = new Vector3(0, 0, z);
            go.SetActive(true);
            return tf;
        }

        private void AttachLayer(ParticleTrail source, Transform parent, Transform from, Transform to,
            bool bright)
        {
            var go = CloneLeaf(source.gameObject, parent);
            var trail = go.GetComponent(Il2CppType.Of<ParticleTrail>())?.TryCast<ParticleTrail>();
            var particles = go.GetComponent(Il2CppType.Of<ParticleSystem>())?.TryCast<ParticleSystem>();
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            if (trail == null || particles == null || renderer == null || renderer.sharedMaterial == null)
                throw new InvalidOperationException("incomplete Plague particle layer");

            // Leave both original motion profiles, particle sizes, noise,
            // velocity limits and lifetimes intact. In particular, the dim layer
            // needs its native minimum speed even with the staff held still.
            trail.Base = from;
            trail.Tip = to;
            trail.Particles = particles;
            var material = Tint(renderer.sharedMaterial, "_TintColor");
            material.renderQueue = 3000;
            renderer.sharedMaterial = material;
            var main = particles.main;
            // On 22928553 the mist starts between black and white and turns
            // black at 67% life. Keep the alpha fade, remove both RGB multipliers.
            // The bright layer has no lifetime color module.
            main.startColor = new ParticleSystem.MinMaxGradient(Color.white);
            if (!bright)
            {
                var fade = new Gradient();
                fade.SetKeys(new Il2CppStructArray<GradientColorKey>(new[]
                {
                    new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f)
                }), new Il2CppStructArray<GradientAlphaKey>(new[]
                {
                    new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f)
                }));
                var lifetime = particles.colorOverLifetime;
                lifetime.color = new ParticleSystem.MinMaxGradient(fade);
            }
            // Bound the oversized donor buffers per span. At 100 m/s a metre of
            // bright particles (20/m², up to .15 s) needs at most 300 live slots.
            main.maxParticles = System.Math.Min(main.maxParticles, bright ? 512 : 10000);
            _trails.Add((trail, bright));
            // OnEnable clears the native trail history. All pointers must already
            // refer to our instance before the inactive parent is made visible.
            renderer.enabled = true;
            trail.enabled = true;
            go.SetActive(true);
        }

        private void ReleaseMaterials(int first)
        {
            for (int i = first; i < _materials.Count; ++i) JadeRender.Destroy(_materials[i]);
            _materials.RemoveRange(first, _materials.Count - first);
        }

        internal void Dispose()
        {
            try { if (_host != null) _host.SetActive(false); } catch { }
            JadeRender.Destroy(_host);
            _host = null;
            _trails.Clear();
            _sweeps.Clear();
            ReleaseMaterials(0);
            try
            {
                if (_pool != IntPtr.Zero && PoolingSystem.Active?.Pointer == _pool &&
                    !_request.IsDefault && _request.IsActive) _request.Dispose();
            }
            catch { }
            _pool = IntPtr.Zero;
            _request = default;
            _index = -1;
            _flow = null;
        }
    }
}
