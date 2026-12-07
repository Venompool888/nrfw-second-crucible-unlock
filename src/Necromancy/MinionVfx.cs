using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using UnityEngine;
using GibSystem = Il2CppMoon.Forsaken.Effects.GibSystem;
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
        private static Transform _vfxStagingHost;
        private static AsyncOperationHandle<GameObject> _vfxHandle;
        private static bool _vfxLoading, _vfxExhausted;
        private static int _vfxKeyIndex, _idTintColor, _vfxAttachLogs, _vfxCleanupLogs, _vfxWarnLogs, _vfxGibLogs;

        // T-095 round 4: clones parked after a failed gib forget or detach, retried by RetryParkedVfx.
        private sealed class ParkedVfx { public GameObject Clone; public int Attempts; public int NextFrame; }
        private static readonly List<ParkedVfx> _parkedVfx = new();

        private static Transform GetVfxStagingHost()
        {
            if (_vfxStagingHost == null)
            {
                var host = new GameObject("NRFW_MinionVfxHost");
                host.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(host);
                _vfxStagingHost = host.transform;
            }
            return _vfxStagingHost;
        }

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
            RetryParkedVfx();
        }

        private static void ParkVfxClone(GameObject clone)
        {
            try { clone.SetActive(false); }
            catch (Exception e) { Error("look vfx park clone", e); }
            if (_parkedVfx.Count >= MinionLookPolicy.MaxParkedVfx)
            {
                if (++_vfxGibLogs <= 150) Write($"look vfx PARK-FULL tracked={_parkedVfx.Count} (clone stays parked, not retried)");
                return;
            }
            _parkedVfx.Add(new ParkedVfx { Clone = clone, NextFrame = Time.frameCount + MinionLookPolicy.ParkedVfxRetryFrames(0) });
        }

        private static void RetryParkedVfx()
        {
            if (_parkedVfx.Count == 0) return;
            int frame = Time.frameCount, destroyed = 0, gaveUp = 0;
            for (int i = _parkedVfx.Count - 1; i >= 0; --i)
            {
                var parked = _parkedVfx[i];
                // A clone that went away with its skeleton needs nothing more.
                if (parked.Clone == null) { _parkedVfx.RemoveAt(i); continue; }
                if (frame < parked.NextFrame) continue;
                bool forgotten = false;
                try { ForgetVfxInGibSystems(new List<GameObject> { parked.Clone }, null, null); forgotten = true; }
                catch (Exception e) { Error("look vfx parked forget", e); }
                bool detached = forgotten && DetachVfxClone(parked.Clone);
                switch (MinionLookPolicy.ParkedVfxNext(forgotten, detached, ++parked.Attempts))
                {
                    case MinionLookPolicy.ParkedVfxAction.Destroy:
                        try { UnityEngine.Object.Destroy(parked.Clone); ++destroyed; }
                        catch (Exception e) { Error("look vfx destroy parked clone", e); }
                        _parkedVfx.RemoveAt(i);
                        break;
                    case MinionLookPolicy.ParkedVfxAction.GiveUp:
                        _parkedVfx.RemoveAt(i);
                        ++gaveUp;
                        break;
                    default:
                        parked.NextFrame = frame + MinionLookPolicy.ParkedVfxRetryFrames(parked.Attempts);
                        break;
                }
            }
            if ((destroyed > 0 || gaveUp > 0) && ++_vfxGibLogs <= 150)
                Write($"look vfx PARKED-RETRY destroyed={destroyed} gaveUp={gaveUp} stillTracked={_parkedVfx.Count}");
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
            if (state.VfxAttached) return;
            if (!HasAnyVfx(profile)) { state.VfxAttached = true; return; }
            if (_vfxPrefab == null || state.Component == null) return;
            if (++state.VfxAttempts > 3) { state.VfxAttached = true; return; }

            GameObject pendingClone = null;
            var pendingMats = new List<Material>(3);
            try
            {
                if (_idTintColor == 0) _idTintColor = Shader.PropertyToID("_TintColor");
                var bones = SelectMinionBones(state.Component, out bool fallbackOffset);
                var boneNames = new List<string>(bones.Count);

                var stagingHost = GetVfxStagingHost();
                float scaleBoost = state.Profile == "boss" ? 1.3f : 1.0f;
                int smokePlay = 0, wispPlay = 0, dustPlay = 0;

                foreach (var bone in bones)
                {
                    pendingClone = null;
                    pendingMats.Clear();

                    // Instantiate under an inactive persistent host so PooledParticleSystem / UberTransformFollow /
                    // LightExtension never fire Awake/OnEnable before being stripped.
                    var clone = UnityEngine.Object.Instantiate(_vfxPrefab, stagingHost);
                    if (clone == null) continue;
                    pendingClone = clone;
                    clone.SetActive(false);
                    clone.name = "NRFW_MinionVfx";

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
                                try { UnityEngine.Object.DestroyImmediate(mb); }
                                catch { UnityEngine.Object.Destroy(mb); }
                            }
                        }
                    }

                    var lights = clone.GetComponentsInChildren<Light>(true);
                    if (lights != null)
                        foreach (var light in lights)
                            if (light != null) light.enabled = false;

                    // Destroy root ParticleSystemRenderer before root ParticleSystem (RequireComponent dependency)
                    // to completely cut off the shipped root SubEmitters[0] -> Sparks link.
                    var rootRend = clone.GetComponent<ParticleSystemRenderer>();
                    if (rootRend != null)
                    {
                        rootRend.enabled = false;
                        try { UnityEngine.Object.DestroyImmediate(rootRend); }
                        catch { UnityEngine.Object.Destroy(rootRend); }
                    }
                    var rootPs = clone.GetComponent<ParticleSystem>();
                    if (rootPs != null)
                    {
                        var rootEmission = rootPs.emission;
                        rootEmission.enabled = false;
                        try { UnityEngine.Object.DestroyImmediate(rootPs); }
                        catch { UnityEngine.Object.Destroy(rootPs); }
                    }

                    foreach (string off in new[] { "Light", "BoneParticles (2)", "BoneParticles (3)" })
                        clone.transform.Find(off)?.gameObject.SetActive(false);

                    var toPlay = new List<(string Label, ParticleSystem Ps)>(3);
                    ConfigureChildParticle(clone.transform.Find("Smoke"), "Smoke", profile.SmokeColor, profile.SmokeRate, profile.SmokeScale ?? 0.80f, null, false, pendingMats, toPlay);
                    ConfigureChildParticle(clone.transform.Find("Sparks"), "Sparks", profile.WispColor, profile.WispRate, profile.WispScale ?? 0.22f, 1.8f, false, pendingMats, toPlay);
                    ConfigureChildParticle(clone.transform.Find("BoneParticles (1)"), "Dust", profile.DustColor, profile.DustRate, 0.08f, null, true, pendingMats, toPlay);

                    // Use SetParent(Transform) — SetParent(Transform, bool) is an unstripped stub in this game's CoreModule.
                    clone.transform.SetParent(bone);
                    clone.transform.localPosition = fallbackOffset ? new Vector3(0f, 1.1f, 0f) : Vector3.zero;
                    clone.transform.localRotation = Quaternion.identity;
                    var bs = bone.lossyScale;
                    clone.transform.localScale = new Vector3(
                        MinionLookPolicy.NormalizeBoneScale(bs.x, scaleBoost),
                        MinionLookPolicy.NormalizeBoneScale(bs.y, scaleBoost),
                        MinionLookPolicy.NormalizeBoneScale(bs.z, scaleBoost));
                    clone.SetActive(true);

                    foreach (var (label, ps) in toPlay)
                    {
                        ps.Clear(false);
                        ps.Play(false);
                        if (ps.isPlaying)
                        {
                            if (label == "Smoke") ++smokePlay;
                            else if (label == "Sparks") ++wispPlay;
                            else if (label == "Dust") ++dustPlay;
                        }
                    }

                    state.VfxClones.Add(clone);
                    state.VfxMaterials.AddRange(pendingMats);
                    pendingClone = null;
                    pendingMats.Clear();
                    boneNames.Add(bone.name);
                }

                state.VfxAttached = true;
                if (++_vfxAttachLogs <= 150)
                {
                    int n = state.VfxClones.Count;
                    Write($"look vfx ATTACH go={state.Component.gameObject.name} profile={state.Profile} bones={n} [{string.Join(", ", boneNames)}] playing=[Smoke:{(smokePlay > 0 ? "T" : "F")}({smokePlay}/{n}) Sparks:{(wispPlay > 0 ? "T" : "F")}({wispPlay}/{n}) Dust:{(dustPlay > 0 ? "T" : "F")}({dustPlay}/{n})]");
                }
            }
            catch (Exception e)
            {
                if (pendingClone != null)
                {
                    // T-095 round 3: the clone may already hang on a bone; take it off the skeleton before
                    // the end-of-frame Destroy, or park it if that fails (see MayDestroyVfxClone).
                    if (MinionLookPolicy.MayDestroyVfxClone(true, DetachVfxClone(pendingClone)))
                    {
                        try { UnityEngine.Object.Destroy(pendingClone); } catch { }
                    }
                    else ParkVfxClone(pendingClone);
                }
                foreach (var m in pendingMats)
                {
                    if (m == null) continue;
                    try { UnityEngine.Object.Destroy(m); } catch { }
                }
                Error("look vfx attach", e);
            }
        }

        private static Gradient CreateDustFadeGradient()
        {
            var gradient = new Gradient();
            var colorKeys = new Il2CppStructArray<GradientColorKey>(new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f),
            });
            var alphaKeys = new Il2CppStructArray<GradientAlphaKey>(new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.15f),
                new GradientAlphaKey(0.85f, 0.65f),
                new GradientAlphaKey(0f, 1f),
            });
            gradient.SetKeys(colorKeys, alphaKeys);
            return gradient;
        }

        private static void ConfigureChildParticle(Transform child, string label, LookColor? color, float? rate, float sizeMultiplier, float? lifetimeMultiplier, bool isDust, List<Material> ownedMaterials, List<(string Label, ParticleSystem Ps)> toPlay)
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
                // Shipped affixSmoke / effectPlagueSpark have CustomRenderQueue=2450 (opaque queue) on a
                // Transparent-only shader; force Transparent queue 3000 so deferred pipeline draws them.
                mat.renderQueue = 3000;
                if (mat.HasProperty(_idTintColor))
                    mat.SetColor(_idTintColor, new Color(c.R, c.G, c.B, c.A));
                else if (++_vfxWarnLogs <= 30)
                    Write($"look vfx WARN child={child.name} material={srcMat.name} missing _TintColor");
                rend.sharedMaterial = mat;
                ownedMaterials.Add(mat);
            }

            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSizeMultiplier = sizeMultiplier;
            if (lifetimeMultiplier is float lm) main.startLifetimeMultiplier = lm;

            if (isDust)
            {
                // Shipped BoneParticles (1) is downward stretched black streaks from a zero-size box;
                // convert to upward-drifting billboard motes with a white-to-transparent fade.
                main.gravityModifier = new ParticleSystem.MinMaxCurve(-0.10f, -0.03f);
                rend.renderMode = ParticleSystemRenderMode.Billboard;
                var shape = ps.shape;
                shape.scale = new Vector3(0.45f, 0.45f, 0.45f);
                var col = ps.colorOverLifetime;
                col.color = new ParticleSystem.MinMaxGradient(CreateDustFadeGradient());
            }

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(r);

            toPlay.Add((label, ps));
        }

        // T-048: once a minion is hit, native GibSystem.m_allBones holds every Transform under its
        // skeleton, these clones included. Destroying the clones left dead entries there, so every later
        // melee hit on the minion threw in GibSystem.MarkWound (122 exceptions in 26 s online) until the
        // native ProblemWatchDog quit the game. Drop the clones (and anything already dead) first.
        private static void ForgetVfxInGibSystems(LookState state) =>
            ForgetVfxInGibSystems(state.VfxClones, state.Component, state.Component != null ? state.Component.gameObject.name : null);

        // `component` (optional) adds the GibSystems under the minion's entity view; the bones the clones
        // hang on are always searched. Throws if a GibSystem cannot be read (callers park the clones then).
        private static void ForgetVfxInGibSystems(List<GameObject> clones, RaisedMinionVisualEffect component, string goName)
        {
            var owned = new HashSet<IntPtr>();
            var gibs = new Dictionary<IntPtr, GibSystem>();
            void AddGibs(Il2CppArrayBase<GibSystem> found)
            {
                if (found == null) return;
                foreach (var gib in found)
                    if (gib != null) gibs[gib.Pointer] = gib;
            }

            foreach (var clone in clones)
            {
                if (clone == null) continue;
                var transforms = clone.GetComponentsInChildren<Transform>(true);
                if (transforms != null)
                    foreach (var t in transforms)
                        if (t != null) owned.Add(t.Pointer);
                var bone = clone.transform.parent;
                if (bone != null) AddGibs(bone.GetComponentsInParent<GibSystem>(true));
            }
            if (owned.Count == 0) return;
            var view = component != null ? component.m_entityView : null;
            if (view != null) AddGibs(view.GetComponentsInChildren<GibSystem>(true));

            int removed = 0, dead = 0;
            foreach (var gib in gibs.Values)
            {
                var bones = gib.m_allBones;
                if (bones == null || bones.Count == 0) continue;
                var snapshot = new List<(IntPtr Pointer, bool Alive)>(bones.Count);
                for (int i = 0; i < bones.Count; ++i)
                {
                    var bone = bones[i];
                    // Unity's == reports a destroyed Transform as null while the wrapper still exists.
                    snapshot.Add(bone is null ? (IntPtr.Zero, false) : (bone.Pointer, bone != null));
                }
                foreach (int i in MinionLookPolicy.GibBoneRemovals(snapshot, owned))
                {
                    if (!snapshot[i].Alive) ++dead;
                    bones.RemoveAt(i);
                    ++removed;
                }
            }
            if (removed > 0 && ++_vfxGibLogs <= 150)
                Write($"look vfx GIB-FORGET go={goName ?? "parked"} gibSystems={gibs.Count} removed={removed} alreadyDead={dead}");
        }

        // T-095 round 3: move a clone onto the inactive staging host so no GibSystem.Init that runs before
        // the end-of-frame Destroy can snapshot its Transforms. Returns false if the move failed.
        private static bool DetachVfxClone(GameObject clone)
        {
            try
            {
                // Under an inactive or deactivating skeleton (the OnDisable restore path, or a clone still on
                // the staging host) nothing can hit it this frame, and Unity refuses hierarchy changes while
                // a parent is deactivating, so the clone is left where it is.
                var parent = clone.transform.parent;
                if (parent == null || !parent.gameObject.activeInHierarchy) return true;
                var host = GetVfxStagingHost();
                clone.transform.SetParent(host);
                return clone.transform.parent == host;
            }
            catch (Exception e)
            {
                Error("look vfx detach clone", e);
                return false;
            }
        }

        private static void CleanupMinionVfx(LookState state)
        {
            int clones = 0, mats = 0;
            bool forgotten = false;
            try { ForgetVfxInGibSystems(state); forgotten = true; }
            catch (Exception e) { Error("look vfx gib forget", e); }
            int parked = 0;
            foreach (var clone in state.VfxClones)
            {
                if (clone == null) continue;
                // T-095 round 3: detach only after a successful forget; a parked clone stays on its bone.
                bool detached = MinionLookPolicy.MayDestroyVfxAfterGibForget(forgotten) && DetachVfxClone(clone);
                if (!MinionLookPolicy.MayDestroyVfxClone(forgotten, detached))
                {
                    // T-095 round 2: GibSystem.m_allBones may still hold these Transforms. Destroying them
                    // would make every later melee hit throw in GibSystem.MarkWound until the native
                    // watchdog quits (T-048). Keep them alive but inactive under the bone; they go away
                    // with the minion's skeleton, or RetryParkedVfx destroys them later (round 4).
                    ParkVfxClone(clone);
                    ++parked;
                    continue;
                }
                try { UnityEngine.Object.Destroy(clone); ++clones; }
                catch (Exception e) { Error("look vfx destroy clone", e); }
            }
            if (parked > 0 && ++_vfxGibLogs <= 150)
                Write($"look vfx PARKED clones={parked} (gib forget or detach failed; kept alive and inactive instead of destroyed)");
            state.VfxClones.Clear();

            foreach (var mat in state.VfxMaterials)
            {
                if (mat == null) continue;
                try { UnityEngine.Object.Destroy(mat); ++mats; }
                catch (Exception e) { Error("look vfx destroy mat", e); }
            }
            state.VfxMaterials.Clear();
            state.VfxAttached = false;
            state.VfxAttempts = 0;

            if ((clones > 0 || mats > 0) && ++_vfxCleanupLogs <= 150 && state.Component != null)
                Write($"look vfx CLEANUP go={state.Component.gameObject.name} clones={clones} materials={mats}");
        }
    }
}
