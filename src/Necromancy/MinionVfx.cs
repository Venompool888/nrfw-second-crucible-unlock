using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private static readonly string[] VfxPrefabKeys =
        {
            "pooled_prefab_a1b6718c86a42414da2a92e41674369a",
            "Assets/vfx/prefabs/affix/PlaguePlasmaBoneParticles.prefab"
        };

        private static GameObject _vfxPrefab;
        private static AsyncOperationHandle<GameObject> _vfxHandle;
        private static bool _vfxLoading, _vfxExhausted;
        private static int _vfxKeyIndex, _idTintColor, _vfxAttachLogs, _vfxCleanupLogs;

        private static void RequestMinionVfxPrefab()
        {
            if (_vfxPrefab != null || _vfxLoading || _vfxExhausted || !_lookConfig.Ghost || !_lookConfig.Vfx) return;
            if (_vfxKeyIndex >= VfxPrefabKeys.Length) { _vfxExhausted = true; return; }
            try
            {
                string key = VfxPrefabKeys[_vfxKeyIndex];
                _vfxHandle = Addressables.LoadAssetAsync<GameObject>((Il2CppSystem.Object)(Il2CppSystem.String)key);
                _vfxLoading = true;
            }
            catch (Exception e)
            {
                Error("look vfx request", e);
                ++_vfxKeyIndex;
            }
        }

        private static void PumpMinionVfx()
        {
            if (_vfxLoading && _vfxHandle.IsValid() && _vfxHandle.IsDone)
            {
                _vfxLoading = false;
                if (_vfxHandle.Status == AsyncOperationStatus.Succeeded && _vfxHandle.Result != null)
                {
                    _vfxPrefab = _vfxHandle.Result;
                    Write($"look vfx PREFAB READY key={VfxPrefabKeys[_vfxKeyIndex]} go={_vfxPrefab.name}");
                }
                else
                {
                    Write($"look vfx PREFAB FAILED key={VfxPrefabKeys[_vfxKeyIndex]} status={_vfxHandle.Status}");
                    try { Addressables.Release(_vfxHandle); } catch { }
                    ++_vfxKeyIndex;
                    RequestMinionVfxPrefab();
                }
            }

            foreach (var state in LookStates.Values)
            {
                if (state.Component == null) continue;
                bool dead = state.Component.m_entityView?.TryCast<CharacterView>() is { IsDead: true };
                if (dead || !_lookConfig.Ghost || !_lookConfig.Vfx)
                {
                    if (state.VfxAttached || state.VfxClones.Count > 0) CleanupMinionVfx(state);
                }
                else if (!state.VfxAttached)
                {
                    if (_vfxPrefab == null) RequestMinionVfxPrefab();
                    else AttachMinionVfx(state, ProfileFor(state.Profile));
                }
            }
        }

        private static bool HasAnyVfx(MinionLookProfile p) =>
            (p.SmokeColor is not null && (p.SmokeRate ?? 0f) > 0f) ||
            (p.WispColor is not null && (p.WispRate ?? 0f) > 0f) ||
            (p.DustColor is not null && (p.DustRate ?? 0f) > 0f);

        private static List<Transform> SelectMinionBones(RaisedMinionVisualEffect component, out bool fallbackOffset)
        {
            fallbackOffset = false;
            var bones = new List<Transform>(3);
            var seen = new HashSet<IntPtr>();
            void TryAdd(Transform t)
            {
                if (t == null || bones.Count >= 3) return;
                if (seen.Add(t.Pointer)) bones.Add(t);
            }

            var viewEffects = component.m_entityView?.TryCast<CharacterView>()?.ViewEffects;
            if (viewEffects != null)
            {
                TryAdd(viewEffects.Spine4Joint);
                TryAdd(viewEffects.Pelvis);
            }

            if (bones.Count < 3 && component.m_renderers != null)
            {
                foreach (var renderer in component.m_renderers)
                {
                    if (bones.Count >= 3) break;
                    var skinned = renderer != null ? renderer.TryCast<SkinnedMeshRenderer>() : null;
                    var meshBones = skinned != null ? skinned.bones : null;
                    if (meshBones == null) continue;
                    foreach (var bone in meshBones)
                    {
                        if (bones.Count >= 3) break;
                        if (bone == null) continue;
                        string n = bone.name.ToLowerInvariant();
                        if (n.Contains("weapon") || n.Contains("end") || n.Contains("nub") || n.Contains("toe") || n.Contains("finger")) continue;
                        if (n.Contains("shoulder") || n.Contains("clavicle") || n.Contains("chest") ||
                            n.Contains("spine") || n.Contains("neck") || n.Contains("upperarm"))
                            TryAdd(bone);
                    }
                }
            }

            if (bones.Count == 0)
            {
                TryAdd(component.transform);
                fallbackOffset = true;
            }
            return bones;
        }

        private static void AttachMinionVfx(LookState state, MinionLookProfile profile)
        {
            state.VfxAttached = true;
            if (!HasAnyVfx(profile) || _vfxPrefab == null || state.Component == null) return;
            try
            {
                if (_idTintColor == 0) _idTintColor = Shader.PropertyToID("_TintColor");
                var bones = SelectMinionBones(state.Component, out bool fallbackOffset);
                var boneNames = new List<string>(bones.Count);

                foreach (var bone in bones)
                {
                    var clone = UnityEngine.Object.Instantiate(_vfxPrefab, bone);
                    if (clone == null) continue;
                    clone.name = "NRFW_MinionVfx";
                    clone.transform.localPosition = fallbackOffset ? new Vector3(0f, 1.1f, 0f) : Vector3.zero;
                    clone.transform.localRotation = Quaternion.identity;
                    clone.transform.localScale = Vector3.one;

                    var behaviours = clone.GetComponentsInChildren<MonoBehaviour>(true);
                    if (behaviours != null)
                    {
                        foreach (var mb in behaviours)
                        {
                            if (mb == null) continue;
                            string tn = mb.GetIl2CppType().Name;
                            if (tn is "PooledParticleSystem" or "UberTransformFollow" or "LightExtension")
                            {
                                mb.enabled = false;
                                UnityEngine.Object.Destroy(mb);
                            }
                        }
                    }

                    var lights = clone.GetComponentsInChildren<Light>(true);
                    if (lights != null)
                        foreach (var light in lights)
                            if (light != null) light.enabled = false;

                    var rootPs = clone.GetComponent<ParticleSystem>();
                    if (rootPs != null)
                    {
                        var rootEmission = rootPs.emission;
                        rootEmission.enabled = false;
                        rootPs.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                    var rootRend = clone.GetComponent<ParticleSystemRenderer>();
                    if (rootRend != null) rootRend.enabled = false;

                    foreach (string off in new[] { "Light", "BoneParticles (2)", "BoneParticles (3)" })
                        clone.transform.Find(off)?.gameObject.SetActive(false);

                    ConfigureChildParticle(clone.transform.Find("Smoke"), profile.SmokeColor, profile.SmokeRate, profile.SmokeScale ?? 0.65f, null, state.VfxMaterials);
                    ConfigureChildParticle(clone.transform.Find("Sparks"), profile.WispColor, profile.WispRate, profile.WispScale ?? 0.09f, 1.4f, state.VfxMaterials);
                    ConfigureChildParticle(clone.transform.Find("BoneParticles (1)"), profile.DustColor, profile.DustRate, 0.08f, null, state.VfxMaterials);

                    state.VfxClones.Add(clone);
                    boneNames.Add(bone.name);
                }

                if (++_vfxAttachLogs <= 150)
                    Write($"look vfx ATTACH go={state.Component.gameObject.name} profile={state.Profile} bones={state.VfxClones.Count} [{string.Join(", ", boneNames)}]");
            }
            catch (Exception e) { Error("look vfx attach", e); }
        }

        private static void ConfigureChildParticle(Transform child, LookColor? color, float? rate, float sizeMultiplier, float? lifetimeMultiplier, List<Material> ownedMaterials)
        {
            if (child == null) return;
            if (color is not LookColor c || rate is not float r || r <= 0f)
            {
                child.gameObject.SetActive(false);
                return;
            }
            child.gameObject.SetActive(true);
            var ps = child.GetComponent<ParticleSystem>();
            var rend = child.GetComponent<ParticleSystemRenderer>();
            if (ps == null || rend == null) { child.gameObject.SetActive(false); return; }

            var srcMat = rend.sharedMaterial;
            if (srcMat != null)
            {
                var mat = new Material(srcMat);
                if (mat.HasProperty(_idTintColor))
                    mat.SetColor(_idTintColor, new Color(c.R, c.G, c.B, c.A));
                rend.sharedMaterial = mat;
                ownedMaterials.Add(mat);
            }

            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSizeMultiplier = sizeMultiplier;
            if (lifetimeMultiplier is float lm) main.startLifetimeMultiplier = lm;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(r);

            ps.Clear(false);
            ps.Play(false);
        }

        private static void CleanupMinionVfx(LookState state)
        {
            int clones = 0, mats = 0;
            foreach (var clone in state.VfxClones)
            {
                if (clone == null) continue;
                try { UnityEngine.Object.Destroy(clone); ++clones; }
                catch (Exception e) { Error("look vfx destroy clone", e); }
            }
            state.VfxClones.Clear();

            foreach (var mat in state.VfxMaterials)
            {
                if (mat == null) continue;
                try { UnityEngine.Object.Destroy(mat); ++mats; }
                catch (Exception e) { Error("look vfx destroy mat", e); }
            }
            state.VfxMaterials.Clear();
            state.VfxAttached = false;

            if ((clones > 0 || mats > 0) && ++_vfxCleanupLogs <= 150 && state.Component != null)
                Write($"look vfx CLEANUP go={state.Component.gameObject.name} clones={clones} materials={mats}");
        }
    }
}
