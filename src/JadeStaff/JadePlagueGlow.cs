#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.Pooling;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NRFWJadeStaff
{
    // Ask the equipped view for its Plague visual. Only instantiate the two
    // ParticleTrail leaves under an inactive parent. Never attach the enchantment
    // controller, change the damage school, start its sound loop or edit the prefab.
    internal sealed class JadePlagueGlow
    {
        private IntPtr _pool;
        private PoolRequest _request;
        private int _index = -1;
        private float _pollAt;
        private GameObject? _host;
        private readonly List<ParticleTrail> _trails = new(6);
        private readonly List<Material> _materials = new(6);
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
                foreach (var trail in _trails)
                {
                    trail.DensityScale = flow switch { JadeFlow.Strike => 1, JadeFlow.Rest => .38f, _ => 0 };
                }
                if (!_host!.activeSelf)
                {
                    _host.SetActive(true);
                    JadeStaffMod.Write($"emerald Plague layers={_trails.Count} sections={layout.Sections} tint=jade");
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
            var fade = EmeraldFade();
            for (int section = 0; section < layout.Sections; section++)
            {
                var span = layout.Section(section);
                var from = Anchor(parent, span.From);
                var to = Anchor(parent, span.To);
                for (int i = 0; i < elements.Length; ++i)
                {
                    var source = elements[i]?.ParticleTrail;
                    if (source == null || source.transform.childCount != 0 ||
                        source.name is not ("SparksTrail" or "SparksTrailBright") ||
                        source.gameObject.GetComponents(Il2CppType.Of<Component>()).Length != 4)
                        throw new InvalidOperationException("unexpected Plague particle hierarchy");
                    AttachLayer(source, parent, from, to, source.name == "SparksTrailBright", section == 2, fade);
                }
            }
        }

        private static ParticleSystem.MinMaxGradient EmeraldFade()
        {
            // The dim layer reaches black at 2/3 lifetime, while its alpha is
            // still 1/3. Preserve the timing but fade through deep jade instead.
            var colors = new Il2CppStructArray<GradientColorKey>(2);
            colors[0] = new GradientColorKey(Color.white, 0);
            colors[1] = new GradientColorKey(new Color(.38f, .60f, .52f, 1), .668f);
            var alpha = new Il2CppStructArray<GradientAlphaKey>(2);
            alpha[0] = new GradientAlphaKey(1, 0);
            alpha[1] = new GradientAlphaKey(0, 1);
            var fade = new Gradient();
            fade.SetKeys(colors, alpha);
            return new ParticleSystem.MinMaxGradient(fade);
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
            bool bright, bool center, ParticleSystem.MinMaxGradient fade)
        {
            var go = Object.Instantiate((Object)source.gameObject, parent, false).TryCast<GameObject>()
                ?? throw new InvalidOperationException("Plague layer instantiation failed");
            go.hideFlags = HideFlags.DontSave;
            go.layer = parent.gameObject.layer;
            var trail = go.GetComponent(Il2CppType.Of<ParticleTrail>())?.TryCast<ParticleTrail>();
            var particles = go.GetComponent(Il2CppType.Of<ParticleSystem>())?.TryCast<ParticleSystem>();
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            if (trail == null || particles == null || renderer == null || renderer.sharedMaterial == null)
                throw new InvalidOperationException("incomplete Plague particle layer");

            // Density is per metre of blade and per metre of motion. A pair of
            // near-metre rods would otherwise fill the entire disc during Spin.
            trail.Base = from;
            trail.Tip = to;
            trail.Particles = particles;
            trail.MinLength = .08f;
            trail.MinCutOffSpeed = .2f;
            trail.Density = (bright ? 10 : 28) * (center ? .55f : 1);
            trail.MaxSpeed = 36;
            trail.BaseLifetime = bright ? .027f : .040f;
            trail.TipLifetime = bright ? .085f : .145f;
            _trails.Add(trail);

            var mat = new Material(renderer.sharedMaterial) { hideFlags = HideFlags.DontSave };
            _materials.Add(mat);
            if (!mat.HasProperty("_TintColor")) throw new InvalidOperationException("Plague tint unavailable");
            mat.SetColor("_TintColor", bright ? new Color(.40f, 1.55f, .73f, 1) : new Color(.035f, .76f, .31f, .82f));
            if (mat.HasProperty("_EmissiveColor"))
                mat.SetColor("_EmissiveColor", bright ? new Color(.40f, 1.80f, .80f, 1) : new Color(.04f, .80f, .30f, 1));
            renderer.sharedMaterial = mat;
            var main = particles.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.playOnAwake = true;
            main.maxParticles = center ? 24 : bright ? 64 : 192;
            main.startColor = new ParticleSystem.MinMaxGradient(bright ?
                new Color(.82f, 1, .92f, 1) : new Color(.50f, 1, .74f, .86f));
            if (!bright)
            {
                var lifetime = particles.colorOverLifetime;
                lifetime.color = fade;
            }
            // OnEnable clears the native trail history. All pointers must already
            // refer to our instance before the inactive parent is made visible.
            renderer.enabled = true;
            trail.enabled = true;
            go.SetActive(true);
        }

        internal void Dispose()
        {
            try { if (_host != null) _host.SetActive(false); } catch { }
            JadeRender.Destroy(_host);
            _host = null;
            _trails.Clear();
            foreach (var material in _materials) JadeRender.Destroy(material);
            _materials.Clear();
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
