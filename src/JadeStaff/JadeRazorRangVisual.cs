#nullable enable
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;
using UnityEngine.Rendering;
using UnityObject = UnityEngine.Object;

namespace NRFWJadeStaff
{
    // Projectile visual replacement for Jade's Razor-Rang (reuses ArsenalBucklerRepair's verified
    // ProjectileView lifecycle pattern, keyed by ProjectileView.Pointer for safe pooling & twin throws):
    // - Hides template PhysicalModel mesh renderers on release
    // - Attaches expanded 3-blade glaive Mesh + cloned URP weapon material (with emerald emissive glow)
    // - Attaches dual rim emerald LineRenderer ribbon trails using external glaive_trail mask when present
    // - Spins around +Y at 1800 deg/s during flight
    // - Plays native Wwise orbit -> straight flight audio on the projectile's independent SoundHost
    // - Cleanly destroys all custom nodes, stops active sounds & restores template renderers on stop/unbind/pool return
    internal static unsafe class JadeRazorRangVisual
    {
        private const string SpinHostName = "NRFW_JadeRazorRangSpin";

        private static bool _hooksInstalled;
        private static bool _firstAttachLogged;
        private static int _projectileCompIdx = -1;
        private static readonly Dictionary<IntPtr, RazorRangViewState> ActiveViews = new();

        private sealed class RazorRangViewState
        {
            internal ProjectileView? View;
            internal IntPtr ViewPtr;
            internal ulong EntityRaw;
            internal uint ActiveSoundPlayingId;
            internal bool OrbitSoundStarted;
            internal bool StraightSoundFired;
            internal bool VisualBuilt;
            internal GameObject? VisualHost;
            internal MeshFilter? GlaiveFilter;
            internal MeshRenderer? GlaiveRenderer;
            internal Material? TemplateMaterial;
            internal Material? TrailMaterial;
            internal JadeStaffWeaponVisual.JadeEmeraldRibbonTrail? RimTrailA;
            internal JadeStaffWeaponVisual.JadeEmeraldRibbonTrail? RimTrailB;
            internal float RimRadius = 0.26f;
            internal readonly List<Material> OwnedMaterials = new();
            internal readonly List<Renderer> HiddenPhysicalRenderers = new();
            internal Quaternion BaseAlignRotation = Quaternion.identity;
            internal float SpinAngleDeg;
            internal int AppliedSkinGeneration = -1;

            internal void DestroyOwnedMaterials()
            {
                for (int i = 0; i < OwnedMaterials.Count; ++i)
                {
                    if (OwnedMaterials[i] != null)
                    {
                        try { UnityObject.Destroy(OwnedMaterials[i]); } catch { }
                    }
                }
                OwnedMaterials.Clear();
            }

            internal void Dispose()
            {
                if (ActiveSoundPlayingId != 0u)
                {
                    JadeStaffAudio.StopProjectileSound(ViewPtr, ActiveSoundPlayingId);
                    ActiveSoundPlayingId = 0u;
                }
                OrbitSoundStarted = false;
                StraightSoundFired = false;
                EntityRaw = 0;

                for (int i = 0; i < HiddenPhysicalRenderers.Count; ++i)
                {
                    try
                    {
                        var r = HiddenPhysicalRenderers[i];
                        if (r != null) r.enabled = true;
                    }
                    catch { }
                }
                HiddenPhysicalRenderers.Clear();

                try
                {
                    if (VisualHost != null)
                    {
                        VisualHost.SetActive(false);
                        VisualHost.transform.SetParent(null);
                        UnityObject.Destroy(VisualHost);
                    }
                }
                catch { }

                DestroyOwnedMaterials();

                try { RimTrailA?.Dispose(); } catch { }
                try { RimTrailB?.Dispose(); } catch { }
                RimTrailA = null;
                RimTrailB = null;

                if (TrailMaterial != null)
                {
                    try { UnityObject.Destroy(TrailMaterial); } catch { }
                    TrailMaterial = null;
                }

                View = null;
                VisualHost = null;
                GlaiveFilter = null;
                GlaiveRenderer = null;
                TemplateMaterial = null;
                VisualBuilt = false;
            }
        }

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            if (_hooksInstalled || harmony == null) return;

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(ProjectileView),
                "OnBoundToEntity",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(void),
                typeof(JadeRazorRangVisual),
                nameof(AfterProjectileViewOnBound));

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(ProjectileView),
                "OnProjectileReleased",
                Type.EmptyTypes,
                typeof(void),
                typeof(JadeRazorRangVisual),
                nameof(AfterProjectileViewReleased));

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(ProjectileView),
                "OnUpdate",
                new[] { typeof(ViewFrame), typeof(Frame), typeof(EntityRef), typeof(float) },
                typeof(void),
                typeof(JadeRazorRangVisual),
                nameof(AfterProjectileViewUpdate));

            JadeStaffMod.PatchPrefix(
                harmony,
                typeof(ProjectileView),
                "OnProjectileStopped",
                new[] { typeof(ProjectileStopData) },
                typeof(void),
                typeof(JadeRazorRangVisual),
                nameof(BeforeProjectileViewStopped));

            JadeStaffMod.PatchPrefix(
                harmony,
                typeof(ProjectileView),
                "OnUnboundFromEntity",
                Type.EmptyTypes,
                typeof(void),
                typeof(JadeRazorRangVisual),
                nameof(BeforeProjectileViewUnbound));

            JadeStaffMod.PatchPrefix(
                harmony,
                typeof(ProjectileView),
                "OnReturnedToPool",
                Type.EmptyTypes,
                typeof(void),
                typeof(JadeRazorRangVisual),
                nameof(BeforeProjectileViewReturnedToPool));

            _hooksInstalled = true;
            JadeStaffMod.Write("razor-rang projectile visual hooks installed (6/6)");
        }

        internal static void OnSkinChanged()
        {
            try
            {
                JadeStaffAssets.EnsureUnitySkinLoaded();
                var bundle = JadeStaffAssets.GlaiveModel;
                int gen = JadeStaffAssets.SkinGeneration;

                foreach (var state in ActiveViews.Values)
                {
                    if (state == null || !state.VisualBuilt || state.GlaiveFilter == null || state.GlaiveRenderer == null)
                        continue;
                    if (bundle != null && bundle.IsValid)
                        ApplyGlaiveBundle(state, bundle, gen);
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("razorrang-skin-changed", e);
            }
        }

        internal static void Shutdown()
        {
            foreach (var state in new List<RazorRangViewState>(ActiveViews.Values))
            {
                try { state?.Dispose(); } catch { }
            }
            ActiveViews.Clear();
            _projectileCompIdx = -1;
            _firstAttachLogged = false;
        }

        // ---- Harmony Handlers -----------------------------------------------------------------

        private static void AfterProjectileViewOnBound(ProjectileView __instance, Frame __0, EntityRef __1)
        {
            try
            {
                if (__instance == null) return;
                // Always scrub any previous pooled state before inspecting the newly bound entity.
                CleanupVisual(__instance.Pointer);

                if (!JadeStaffMod.IsEnabled || __0 == null || !__1.IsValid)
                    return;

                if (_projectileCompIdx <= 0)
                    _projectileCompIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
                if (_projectileCompIdx <= 0 || !__0.Has(__1, _projectileCompIdx))
                    return;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _projectileCompIdx);
                if (proj == null || !JadeStaffPolicy.IsJadeRazorRangProjectileGuid(proj->Data.Id.Value))
                    return;

                ActiveViews[__instance.Pointer] = new RazorRangViewState
                {
                    View = __instance,
                    ViewPtr = __instance.Pointer,
                    EntityRaw = __1.Raw,
                };
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("razorrang-bound", e);
            }
        }

        private static void AfterProjectileViewReleased(ProjectileView __instance)
        {
            if (!JadeStaffMod.IsEnabled || __instance == null) return;
            try
            {
                if (ActiveViews.TryGetValue(__instance.Pointer, out var state) && state != null && !state.VisualBuilt)
                    AttachGlaiveSpinVisual(__instance, state);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("razorrang-release", e);
            }
        }

        private static void AfterProjectileViewUpdate(
            ProjectileView __instance,
            ViewFrame __0,
            Frame __1,
            EntityRef __2,
            float __3)
        {
            if (!JadeStaffMod.IsEnabled || __instance == null) return;
            try
            {
                if (!ActiveViews.TryGetValue(__instance.Pointer, out var state) || state == null)
                    return;

                if (__2.IsValid)
                    state.EntityRaw = __2.Raw;

                if (!state.VisualBuilt && __instance.IsReleased)
                    AttachGlaiveSpinVisual(__instance, state);

                if (state.OrbitSoundStarted && !state.StraightSoundFired && state.EntityRaw != 0 &&
                    JadeRazorRangSim.IsProjectileInStraightPhase(state.EntityRaw))
                {
                    state.StraightSoundFired = true;
                    state.ActiveSoundPlayingId = JadeStaffAudio.TriggerProjectileStraightSound(__instance, state.ActiveSoundPlayingId);
                }

                if (state.VisualBuilt && state.GlaiveFilter != null && state.GlaiveRenderer != null &&
                    state.AppliedSkinGeneration != JadeStaffAssets.SkinGeneration)
                {
                    var bundle = JadeStaffAssets.GlaiveModel;
                    if (bundle != null && bundle.IsValid)
                        ApplyGlaiveBundle(state, bundle, JadeStaffAssets.SkinGeneration);
                }

                var host = state.VisualHost;
                if (host != null && host.transform != null)
                {
                    float dt = float.IsFinite(__3) && __3 > 0f ? __3 : Time.deltaTime;
                    state.SpinAngleDeg = (state.SpinAngleDeg + dt * (float)JadeStaffPolicy.RazorRangSpinDegPerSec) % 360.0f;
                    host.transform.localRotation = Quaternion.Euler(0.0f, state.SpinAngleDeg, 0.0f) * state.BaseAlignRotation;

                    float now = Time.unscaledTime;
                    if (state.RimTrailA != null)
                        state.RimTrailA.Sample(host.transform.TransformPoint(new Vector3(state.RimRadius, 0f, 0f)), now, emitting: true);
                    if (state.RimTrailB != null)
                        state.RimTrailB.Sample(host.transform.TransformPoint(new Vector3(-state.RimRadius, 0f, 0f)), now, emitting: true);
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("razorrang-update", e);
            }
        }

        private static void BeforeProjectileViewStopped(ProjectileView __instance, ProjectileStopData __0)
        {
            try { if (__instance != null) CleanupVisual(__instance.Pointer); }
            catch (Exception e) { JadeStaffMod.ReportError("razorrang-stopped", e); }
        }

        private static void BeforeProjectileViewUnbound(ProjectileView __instance)
        {
            try { if (__instance != null) CleanupVisual(__instance.Pointer); }
            catch (Exception e) { JadeStaffMod.ReportError("razorrang-unbound", e); }
        }

        private static void BeforeProjectileViewReturnedToPool(ProjectileView __instance)
        {
            try { if (__instance != null) CleanupVisual(__instance.Pointer); }
            catch (Exception e) { JadeStaffMod.ReportError("razorrang-pool", e); }
        }

        // ---- Visual Construction & Cleanup ----------------------------------------------------

        private static void AttachGlaiveSpinVisual(ProjectileView view, RazorRangViewState state)
        {
            state.VisualBuilt = true;

            if (!state.OrbitSoundStarted)
            {
                state.OrbitSoundStarted = true;
                state.ActiveSoundPlayingId = JadeStaffAudio.StartProjectileOrbitSound(view);
            }

            var bundle = JadeStaffAssets.GlaiveModel;
            if (bundle == null || !bundle.IsValid)
                return;

            // Remove any leftover node on this pooled view.
            var stale = view.transform.Find(SpinHostName);
            if (stale != null)
            {
                try
                {
                    stale.gameObject.SetActive(false);
                    stale.SetParent(null);
                    UnityObject.Destroy(stale.gameObject);
                }
                catch { }
            }

            var meshFilterType = Il2CppType.Of<MeshFilter>();
            var meshRendererType = Il2CppType.Of<MeshRenderer>();
            var rendererType = Il2CppType.Of<Renderer>();

            // Hide all default PhysicalModel renderers (both MeshRenderer and SkinnedMeshRenderer) while
            // harvesting a valid shipped URP material fallback.
            Material? fallbackTemplateMat = JadeStaffWeaponVisual.CachedTemplateWeaponMaterial;
            int layer = view.gameObject.layer;
            var pm = view.PhysicalModel;
            if (pm != null)
            {
                layer = pm.layer;
                var pmRenderers = pm.GetComponentsInChildren(rendererType, true);
                if (pmRenderers != null)
                {
                    for (int i = 0; i < pmRenderers.Length; ++i)
                    {
                        var r = pmRenderers[i]?.TryCast<Renderer>();
                        if (r == null) continue;
                        if (r.TryCast<TrailRenderer>() != null ||
                            r.TryCast<LineRenderer>() != null ||
                            r.TryCast<ParticleSystemRenderer>() != null)
                            continue;

                        if (fallbackTemplateMat == null)
                        {
                            try
                            {
                                var sm = r.sharedMaterial;
                                if (sm != null && sm.shader != null)
                                    fallbackTemplateMat = sm;
                            }
                            catch { }
                        }
                        if (r.enabled)
                        {
                            r.enabled = false;
                            state.HiddenPhysicalRenderers.Add(r);
                        }
                    }
                }
            }

            state.TemplateMaterial = fallbackTemplateMat;

            var spinHost = new GameObject(SpinHostName) { hideFlags = HideFlags.DontSave };
            spinHost.layer = layer;
            state.VisualHost = spinHost;
            Transform hostTf = spinHost.transform;
            hostTf.SetParent(view.transform);
            hostTf.localPosition = Vector3.zero;
            hostTf.localScale = Vector3.one;

            // Ensure the flat disc lies in the XZ plane for +Y spinning (already XZ in packed .jmesh,
            // but auto-align if a custom mesh uses another thin axis).
            Vec3 sz = bundle.SourceBounds.Size;
            Quaternion flatAlign = sz.Y <= sz.X && sz.Y <= sz.Z
                ? Quaternion.identity
                : (sz.X <= sz.Y && sz.X <= sz.Z ? Quaternion.Euler(0.0f, 0.0f, 90.0f) : Quaternion.Euler(90.0f, 0.0f, 0.0f));
            state.BaseAlignRotation = flatAlign;
            hostTf.localRotation = flatAlign;

            var meshNode = new GameObject("NRFW_JadeRazorRangMesh") { hideFlags = HideFlags.DontSave };
            meshNode.layer = layer;
            Transform meshTf = meshNode.transform;
            meshTf.SetParent(hostTf);
            Vec3 center = bundle.SourceBounds.Center;
            meshTf.localPosition = new Vector3(-center.X * bundle.Scale, -center.Y * bundle.Scale, -center.Z * bundle.Scale);
            meshTf.localRotation = Quaternion.identity;
            meshTf.localScale = Vector3.one * bundle.Scale;

            var mf = meshNode.AddComponent(meshFilterType)?.TryCast<MeshFilter>();
            var mr = meshNode.AddComponent(meshRendererType)?.TryCast<MeshRenderer>();
            if (mf == null || mr == null)
                throw new InvalidOperationException("Failed to attach MeshFilter/MeshRenderer for Razor-Rang");

            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            state.GlaiveFilter = mf;
            state.GlaiveRenderer = mr;

            ApplyGlaiveBundle(state, bundle, JadeStaffAssets.SkinGeneration);

            // Attach dual rim emerald ribbon trails (LineRenderer-backed, zero stripped stubs) at opposite blade tips.
            float radius = MathF.Max(0.22f, MathF.Max(sz.X, sz.Z) * 0.45f * bundle.Scale);
            state.RimRadius = radius;
            state.TrailMaterial = JadeStaffWeaponVisual.CreateEmeraldTrailMaterial(
                JadeStaffAssets.GlaiveTrailTexture ?? JadeStaffAssets.StaffTrailTexture);

            state.RimTrailA = JadeStaffWeaponVisual.JadeEmeraldRibbonTrail.Create(
                hostTf, "NRFW_RazorRangTrailA", state.TrailMaterial, layer,
                lifetime: 0.18f, startWidth: 0.09f, endWidth: 0.005f, minDist: 0.03f);
            state.RimTrailB = JadeStaffWeaponVisual.JadeEmeraldRibbonTrail.Create(
                hostTf, "NRFW_RazorRangTrailB", state.TrailMaterial, layer,
                lifetime: 0.18f, startWidth: 0.09f, endWidth: 0.005f, minDist: 0.03f);

            float now = Time.unscaledTime;
            state.RimTrailA?.Sample(hostTf.TransformPoint(new Vector3(radius, 0f, 0f)), now, emitting: true);
            state.RimTrailB?.Sample(hostTf.TransformPoint(new Vector3(-radius, 0f, 0f)), now, emitting: true);

            if (!_firstAttachLogged)
            {
                _firstAttachLogged = true;
                string shaderName = state.TemplateMaterial?.shader != null ? state.TemplateMaterial.shader.name : "(fallback)";
                JadeStaffMod.Write("razor-rang visual attached: skin=" + bundle.SkinId +
                    " hiddenRenderers=" + state.HiddenPhysicalRenderers.Count +
                    " shader=" + shaderName +
                    " radius=" + radius.ToString("0.00") +
                    " trailMat=" + (state.TrailMaterial != null));
            }
        }

        private static void ApplyGlaiveBundle(RazorRangViewState state, JadeLoadedModelBundle bundle, int skinGen)
        {
            if (state.GlaiveFilter == null || state.GlaiveRenderer == null)
                return;

            state.DestroyOwnedMaterials();
            Material[] mats = JadeStaffAssets.CreateMaterialsForModel(
                bundle,
                state.TemplateMaterial ?? JadeStaffWeaponVisual.CachedTemplateWeaponMaterial,
                forceEmissiveGlow: true,
                state.OwnedMaterials);

            state.GlaiveFilter.sharedMesh = bundle.Mesh;
            var ilMats = new Il2CppReferenceArray<Material>(mats.Length);
            for (int i = 0; i < mats.Length; ++i)
                ilMats[i] = mats[i];
            state.GlaiveRenderer.sharedMaterials = ilMats;
            state.AppliedSkinGeneration = skinGen;
        }

        private static void CleanupVisual(IntPtr viewPtr)
        {
            if (viewPtr == IntPtr.Zero) return;
            if (ActiveViews.Remove(viewPtr, out var state))
                state?.Dispose();
        }
    }
}
