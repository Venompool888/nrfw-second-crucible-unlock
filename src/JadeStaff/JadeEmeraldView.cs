#nullable enable
using System;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using UnityEngine;
using UnityEngine.Rendering;

namespace NRFWJadeStaff
{
    // Shared for one loaded skin. The intact source mesh remains available for fallback.
    internal sealed record JadeEmeraldAssets(JadeEmerald.Layout Layout, Mesh Grip, Mesh Glass, Texture2D Map)
    {
        internal static JadeEmeraldAssets? Create(JadeMeshData data)
        {
            Mesh? grip = null, glass = null;
            try
            {
                var layout = JadeEmerald.Split(data);
                if (layout == null) return null;
                grip = JadeStaffAssets.BuildUnityMesh(layout.Grip);
                glass = JadeStaffAssets.BuildUnityMesh(layout.Glass);
                var map = JadeRender.Texture("NRFW_JadeTranslucency", JadeEmerald.Width, JadeEmerald.Height,
                    JadeEmerald.GlassMap(), repeat: true);
                return new(layout, grip, glass, map);
            }
            catch (Exception ex)
            {
                JadeRender.Destroy(grip);
                JadeRender.Destroy(glass);
                JadeStaffMod.Write("WARN classic staff kept intact: " + ex.Message);
                return null;
            }
        }

        internal void Dispose()
        {
            JadeRender.Destroy(Grip);
            JadeRender.Destroy(Glass);
            JadeRender.Destroy(Map);
        }
    }

    // Keep the crystal on its own renderer. Native weapon property blocks belong
    // to the metal, never to the private transparency or particle materials.
    internal sealed class JadeEmeraldView
    {
        private readonly JadeEmerald.Layout _layout;
        private readonly JadeParticles _lights = new();
        private readonly JadePlagueGlow _glow = new();
        private GameObject? _host;
        private Material? _surface;
        private Material? _lining;
        private Camera? _camera;
        private float _checkCamera;
        private int _lastFrame = -1;
        private bool _visible, _failed;

        private JadeEmeraldView(JadeEmerald.Layout layout) => _layout = layout;

        internal static JadeEmeraldView? Attach(JadeLoadedModelBundle bundle, Transform root,
            MeshFilter filter, MeshRenderer renderer)
        {
            var assets = bundle.Emerald;
            if (assets == null) return null;
            var view = new JadeEmeraldView(assets.Layout);
            try
            {
                var host = view._host = JadeRender.Child(root, "NRFW_JadeEnds");
                var mf = host.AddComponent(Il2CppType.Of<MeshFilter>())?.TryCast<MeshFilter>()
                    ?? throw new InvalidOperationException("jade filter unavailable");
                var mr = host.AddComponent(Il2CppType.Of<MeshRenderer>())?.TryCast<MeshRenderer>()
                    ?? throw new InvalidOperationException("jade renderer unavailable");
                mf.sharedMesh = assets.Glass;
                view._surface = JadeRender.Translucent(assets.Map, 2999);
                mr.sharedMaterial = view._surface;
                mr.renderingLayerMaskExt = renderer.renderingLayerMaskExt;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                // Only the far side writes opaque depth. The camera can see the
                // motes through the near side, but never the scene behind them.
                var inner = JadeRender.Child(host.transform, "NRFW_JadeInnerWall");
                var inside = inner.AddComponent(Il2CppType.Of<MeshFilter>())?.TryCast<MeshFilter>()
                    ?? throw new InvalidOperationException("jade lining filter unavailable");
                var wall = inner.AddComponent(Il2CppType.Of<MeshRenderer>())?.TryCast<MeshRenderer>()
                    ?? throw new InvalidOperationException("jade lining renderer unavailable");
                inside.sharedMesh = assets.Glass;
                view._lining = TryCreateLining(Shader.Find("forsaken/baseSimple_Unlit"))
                    ?? TryCreateLining(renderer.sharedMaterial?.shader)
                    ?? throw new InvalidOperationException("opaque jade shader unavailable");
                wall.sharedMaterial = view._lining;
                wall.renderingLayerMaskExt = renderer.renderingLayerMaskExt;
                wall.shadowCastingMode = ShadowCastingMode.Off;
                wall.receiveShadows = false;
                inner.SetActive(true);
                view._visible = renderer.enabled;
                host.SetActive(view._visible);
                JadeStaffMod.Write("emerald glass: mesh=" + bundle.ModelName + " shader=" + view._surface.shader.name +
                    $" innerWall={view._lining.shader.name} sections={assets.Layout.Sections}");
                // Last step. A missing shader must never hide part of the staff.
                filter.sharedMesh = assets.Grip;
                return view;
            }
            catch (Exception ex)
            {
                view.Dispose();
                JadeStaffMod.Write("WARN emerald glass unavailable: " + ex.Message);
                return null;
            }
        }

        private static Material? TryCreateLining(Shader? shader)
        {
            if (shader == null || !shader.isSupported ||
                shader.name is not ("forsaken/baseSimple_Unlit" or "forsaken/baseSimple")) return null;
            var mat = new Material(shader) { hideFlags = HideFlags.DontSave };
            try
            {
                if (!mat.HasProperty("_cullMode") || !mat.HasProperty("_Tint") || !mat.HasProperty("_Color"))
                {
                    JadeRender.Destroy(mat);
                    return null;
                }
                // Both shipped passes write depth and bind Cull to _cullMode.
                // _Color is a texture, not the tint, on these shaders.
                mat.renderQueue = 2000;
                mat.SetFloat("_cullMode", (float)CullMode.Front);
                mat.SetFloat("_DitheredAlpha", 1f);
                mat.SetFloat("_Cutoff", 0f);
                mat.SetTexture("_Color", Texture2D.whiteTexture);
                if (mat.HasProperty("_EmissiveTex")) mat.SetTexture("_EmissiveTex", Texture2D.blackTexture);
                mat.SetColor("_Tint", new Color(.022f, .30f, .19f, 1f));
                return mat;
            }
            catch { JadeRender.Destroy(mat); throw; }
        }

        internal void Update(HeroWeaponView? weapon, bool visible, JadeFlow flow = JadeFlow.Rest)
        {
            if (_host == null) return;
            try
            {
                if (_visible != visible)
                {
                    _visible = visible;
                    if (!visible) _lights.Clear();
                    _host.SetActive(visible);
                    _lastFrame = -1;
                }
                if (!visible || _failed || weapon == null) return;
                if (weapon.IsSheated) flow = JadeFlow.Quiet;
                var root = _host.transform;
                if (JadeStaffMod.EnablePlagueParticles) _glow.Update(weapon, root, _layout, flow);
                int frame = Time.frameCount;
                if (frame == _lastFrame) return;
                _lastFrame = frame;
                float time = Time.time;
                UpdateReflection(root, time);
                _lights.Ensure(root, _layout.Count);
                for (int i = 0; i < _layout.Count; ++i)
                {
                    var m = JadeEmerald.Mote(i, time, _layout);
                    var p = m.Position;
                    var color = m.Core ? new Color32(182, 255, 212, m.Alpha)
                        : new Color32(14, 232, 117, (byte)(flow == JadeFlow.Strike ? m.Alpha * 1.6f : m.Alpha));
                    _lights.Set(i, new Vector3(p.X, p.Y, p.Z), m.Size, color);
                }
                _lights.Draw();
            }
            catch (Exception ex)
            {
                _failed = true;
                _lights.Dispose();
                _glow.Dispose();
                JadeStaffMod.Write("WARN jade illumination disabled for this view: " + ex.Message);
            }
        }

        private void UpdateReflection(Transform root, float now)
        {
            if (now >= _checkCamera)
            {
                _camera = Camera.main;
                _checkCamera = now + 1;
            }
            if (_camera == null || _surface == null) return;
            var direction = root.InverseTransformDirection(_camera.transform.position - root.position);
            if (direction.x * direction.x + direction.y * direction.y < .001f) return;
            _surface.SetTextureOffset("_MainTex", new Vector2(0, -MathF.Atan2(direction.y, direction.x) / MathF.Tau));
        }

        internal void Dispose()
        {
            try { if (_host != null) _host.SetActive(false); } catch { }
            _glow.Dispose();
            _lights.Dispose();
            JadeRender.Destroy(_surface);
            JadeRender.Destroy(_lining);
            JadeRender.Destroy(_host);
            _host = null;
            _surface = null;
            _lining = null;
            _camera = null;
        }
    }
}
