using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppQuantum;
using UnityEngine;
using UnityMesh = UnityEngine.Mesh;
using UnityObject = UnityEngine.Object;

namespace NRFWExotics
{
    public sealed partial class ExoticsMod
    {
        private const string WhipSoftRigContainerName = "NRFW_PlagueWhipSoftRig";
        private static readonly Dictionary<IntPtr, CachedWhipMeshSet> WhipMeshCache = new();
        private static readonly HashSet<IntPtr> UnsupportedWhipMeshes = new();
        private static readonly Dictionary<IntPtr, PlagueWhipRigState> WhipRigByView = new();
        private static readonly Dictionary<IntPtr, PlagueWhipRigState> WhipRigByOriginalRenderer = new();
        private static int _whipRigFaults;
        private static bool _whipRigBreakerLogged;
        private static bool _whipViewMatchedLogged;
        private static bool _whipInnatePlagueLogged;
        private static bool _whipEnchantAttachLogged;

        private sealed class CachedWhipMeshSet
        {
            internal WhipRigSpec Spec;
            internal UnityMesh SkinnedMesh;
            internal UnityMesh ParticleEmitMesh;

            internal void DestroyAll()
            {
                if (SkinnedMesh != null)
                {
                    try { UnityObject.Destroy(SkinnedMesh); } catch { }
                    SkinnedMesh = null;
                }
                if (ParticleEmitMesh != null)
                {
                    try { UnityObject.Destroy(ParticleEmitMesh); } catch { }
                    ParticleEmitMesh = null;
                }
            }
        }

        private sealed class PlagueWhipRigState
        {
            internal Transform Root;
            internal Transform Rig;
            internal Transform TrailStart;
            internal Transform TrailEnd;
            internal Transform HeatTrailEnd;
            internal Transform RigContainer;
            internal Transform LinksRoot;
            internal MeshRenderer OriginalRenderer;
            internal IntPtr OriginalRendererPtr;
            internal SkinnedMeshRenderer SkinnedRenderer;
            internal UnityMesh ParticleEmitMesh;
            internal float DistalLength;
            internal Transform[] BoneTransforms = Array.Empty<Transform>();
            internal WhipPhysicsSolver Solver;
            internal MaterialPropertyBlock SharedMpb;
            internal bool HadPropertyBlock;
            internal int LastEnchantCount = -1;
            internal readonly HashSet<IntPtr> BoundShapeParticlePtrs = new();

            internal bool IsAlive =>
                RigContainer != null &&
                LinksRoot != null &&
                SkinnedRenderer != null &&
                BoneTransforms != null &&
                BoneTransforms.Length == PlagueWhipPhysicsPolicy.ExpectedBoneCount &&
                Solver != null;

            internal void Dispose()
            {
                if (OriginalRendererPtr != IntPtr.Zero)
                {
                    WhipRigByOriginalRenderer.Remove(OriginalRendererPtr);
                    OriginalRendererPtr = IntPtr.Zero;
                }

                try
                {
                    if (OriginalRenderer != null)
                        OriginalRenderer.enabled = true;
                }
                catch { }

                try
                {
                    if (RigContainer != null)
                    {
                        var go = RigContainer.gameObject;
                        if (go != null)
                        {
                            go.SetActive(false);
                            RigContainer.SetParent(null);
                            UnityObject.Destroy(go);
                        }
                    }
                }
                catch { }

                Root = null;
                Rig = null;
                TrailStart = null;
                TrailEnd = null;
                HeatTrailEnd = null;
                RigContainer = null;
                LinksRoot = null;
                OriginalRenderer = null;
                SkinnedRenderer = null;
                ParticleEmitMesh = null;
                DistalLength = 0f;
                BoneTransforms = Array.Empty<Transform>();
                Solver = null;
                SharedMpb = null;
                HadPropertyBlock = false;
                LastEnchantCount = -1;
                BoundShapeParticlePtrs.Clear();
            }
        }

        private static void DisposeAllPlagueWhipRigs(bool clearMeshCache)
        {
            foreach (var state in WhipRigByView.Values)
            {
                try { state?.Dispose(); } catch { }
            }
            WhipRigByView.Clear();
            WhipRigByOriginalRenderer.Clear();
            _whipViewMatchedLogged = false;
            _whipInnatePlagueLogged = false;
            _whipEnchantAttachLogged = false;

            if (clearMeshCache)
            {
                foreach (var set in WhipMeshCache.Values)
                {
                    try { set?.DestroyAll(); } catch { }
                }
                WhipMeshCache.Clear();
                UnsupportedWhipMeshes.Clear();
                _whipRigFaults = 0;
                _whipRigBreakerLogged = false;
            }
        }

        private static bool IsPlagueWhipWeaponView(HeroWeaponView view)
        {
            if (view == null) return false;
            long weaponGuid = view.WeaponData.Id.Value;
            string viewName = view.name;
            bool matched = ExoticsPolicy.IsPlagueWhipView(weaponGuid, viewName);
            if (matched && !_whipViewMatchedLogged)
            {
                _whipViewMatchedLogged = true;
                Write("plagueWhip view matched name=" + (viewName ?? "(null)") + " weaponData=" + weaponGuid);
            }
            return matched;
        }

        private static void PatchPlagueWhipEquippedViewData(HeroWeaponView view)
        {
            if (view == null || view.WeaponData.Id.Value != ExoticsPolicy.PlagueWhipOriginalPrefabWeaponDataGuid)
                return;
            view.WeaponData = new AssetRefWeaponStaticData { Id = MakeGuid(ExoticsPolicy.PlagueWhipItemGuid) };
        }

        private static bool TryReadIsSheathed(HeroWeaponView view)
        {
            if (view == null) return false;
            try { return view.IsSheated; }
            catch { return false; }
        }

        private static void AfterHeroWeaponViewEquip(HeroWeaponView __instance)
        {
            try
            {
                if (!_enabled || !_config.EnableExoticWeapons || __instance == null) return;
                if (WhipRigByView.Remove(__instance.Pointer, out var oldState))
                    oldState?.Dispose();

                if (!IsPlagueWhipWeaponView(__instance))
                    return;

                PatchPlagueWhipEquippedViewData(__instance);
                if (!_config.EnablePlagueWhipSoftPhysics || _whipRigFaults >= PlagueWhipPhysicsPolicy.MaxWhipRigFaults)
                    return;

                Transform root = ResolveWhipHandRoot(__instance);
                var state = TryAttachPlagueWhipRig(root, TryReadIsSheathed(__instance));
                if (state != null)
                    WhipRigByView[__instance.Pointer] = state;
            }
            catch (Exception e)
            {
                RecordWhipRigFault("equip", e);
            }
        }

        private static void AfterHeroWeaponViewUpdate(HeroWeaponView __instance, float __0)
        {
            try
            {
                if (!_enabled || !_config.EnableExoticWeapons || __instance == null) return;
                if (!IsPlagueWhipWeaponView(__instance))
                {
                    if (WhipRigByView.Remove(__instance.Pointer, out var oldState))
                        oldState?.Dispose();
                    return;
                }

                PatchPlagueWhipEquippedViewData(__instance);
                if (!_config.EnablePlagueWhipSoftPhysics || _whipRigFaults >= PlagueWhipPhysicsPolicy.MaxWhipRigFaults)
                    return;

                Transform root = ResolveWhipHandRoot(__instance);
                IntPtr rootPtr = root != null ? root.Pointer : IntPtr.Zero;
                bool isSheathed = TryReadIsSheathed(__instance);

                if (!WhipRigByView.TryGetValue(__instance.Pointer, out var state) || state == null || !state.IsAlive ||
                    (state.Root != null ? state.Root.Pointer : IntPtr.Zero) != rootPtr)
                {
                    state?.Dispose();
                    WhipRigByView.Remove(__instance.Pointer);
                    state = TryAttachPlagueWhipRig(root, isSheathed);
                    if (state != null)
                        WhipRigByView[__instance.Pointer] = state;
                    return;
                }

                UpdatePlagueWhipRig(state, __0, isSheathed);
            }
            catch (Exception e)
            {
                RecordWhipRigFault("update", e);
            }
        }

        private static void BeforeHeroWeaponViewCleanUp(HeroWeaponView __instance)
        {
            try
            {
                if (__instance == null) return;
                if (WhipRigByView.Remove(__instance.Pointer, out var state))
                    state?.Dispose();
            }
            catch (Exception e)
            {
                ReportError("plagueWhip-cleanup", e);
            }
        }

        private static Transform ResolveWhipHandRoot(HeroWeaponView view)
        {
            if (view == null) return null;
            return view.RightHandWeapon?.Transform ?? view.LeftHandWeapon?.Transform ?? view.transform.Find("weaponRoot");
        }

        private static CachedWhipMeshSet TryGetOrCreateWhipMeshSet(UnityMesh sourceMesh)
        {
            if (sourceMesh == null) return null;
            IntPtr ptr = sourceMesh.Pointer;
            if (ptr == IntPtr.Zero) return null;
            if (UnsupportedWhipMeshes.Contains(ptr)) return null;
            if (WhipMeshCache.TryGetValue(ptr, out var cached)) return cached;

            string meshName = sourceMesh.name ?? "(unnamed)";
            if (!sourceMesh.isReadable)
            {
                UnsupportedWhipMeshes.Add(ptr);
                Write("plagueWhip soft-rig skipped: mesh not readable name=" + meshName);
                return null;
            }

            var rawBindPoses = sourceMesh.bindposes;
            if (rawBindPoses == null || rawBindPoses.Length != PlagueWhipPhysicsPolicy.ExpectedBoneCount)
            {
                UnsupportedWhipMeshes.Add(ptr);
                Write("plagueWhip soft-rig skipped: unexpected bindPoses=" + (rawBindPoses?.Length ?? 0) + " name=" + meshName);
                return null;
            }

            var mats = new WhipMat4[rawBindPoses.Length];
            for (int i = 0; i < rawBindPoses.Length; ++i)
            {
                Matrix4x4 m = rawBindPoses[i];
                mats[i] = new WhipMat4(
                    m.m00, m.m01, m.m02, m.m03,
                    m.m10, m.m11, m.m12, m.m13,
                    m.m20, m.m21, m.m22, m.m23,
                    m.m30, m.m31, m.m32, m.m33);
            }

            if (!PlagueWhipPhysicsPolicy.TryParseBindPoseBones(mats, out WhipRigSpec spec, out string parseError))
            {
                UnsupportedWhipMeshes.Add(ptr);
                Write("plagueWhip soft-rig skipped: " + parseError + " name=" + meshName);
                return null;
            }

            UnityMesh clonedSkinned = null;
            UnityMesh particleMesh = null;
            try
            {
                clonedSkinned = UnityObject.Instantiate(sourceMesh);
                if (clonedSkinned == null)
                    throw new InvalidOperationException("whip mesh Instantiate returned null");
                clonedSkinned.hideFlags = HideFlags.DontSave;
                clonedSkinned.name = meshName + "_Skinned32";

                // Supply white vertex colors so MeleeEffects / WeaponEnchantmentEffect shaders tint the entire whip.
                int vCount = clonedSkinned.vertices?.Length ?? 0;
                var existingColors = clonedSkinned.colors32;
                if (vCount > 0 && (existingColors == null || existingColors.Length != vCount))
                {
                    var white = new Il2CppStructArray<Color32>(vCount);
                    var c = new Color32(255, 255, 255, 255);
                    for (int i = 0; i < vCount; ++i)
                        white[i] = c;
                    clonedSkinned.colors32 = white;
                }
                clonedSkinned.RecalculateBounds();

                particleMesh = BuildWhipParticleEmitMesh(meshName + "_EnchantPrism");

                var set = new CachedWhipMeshSet
                {
                    Spec = spec,
                    SkinnedMesh = clonedSkinned,
                    ParticleEmitMesh = particleMesh,
                };
                WhipMeshCache[ptr] = set;
                Write("plagueWhip soft-rig READY mesh=" + meshName + " bones=" + spec.RestPositions.Length +
                      " cordLen=" + spec.TotalCordLength.ToString("F2") + "m verts=" + vCount);
                return set;
            }
            catch
            {
                if (clonedSkinned != null) { try { UnityObject.Destroy(clonedSkinned); } catch { } }
                if (particleMesh != null) { try { UnityObject.Destroy(particleMesh); } catch { } }
                throw;
            }
        }

        private static UnityMesh BuildWhipParticleEmitMesh(string meshName)
        {
            var mesh = new UnityMesh { hideFlags = HideFlags.DontSave, name = meshName };
            const float r = 0.032f;
            const float halfH = 0.90f;
            var verts = new Il2CppStructArray<Vector3>(8);
            verts[0] = new Vector3(-r, -halfH, -r);
            verts[1] = new Vector3(r, -halfH, -r);
            verts[2] = new Vector3(r, -halfH, r);
            verts[3] = new Vector3(-r, -halfH, r);
            verts[4] = new Vector3(-r, halfH, -r);
            verts[5] = new Vector3(r, halfH, -r);
            verts[6] = new Vector3(r, halfH, r);
            verts[7] = new Vector3(-r, halfH, r);
            mesh.vertices = verts;

            var colors = new Il2CppStructArray<Color32>(8);
            var white = new Color32(255, 255, 255, 255);
            for (int i = 0; i < 8; ++i) colors[i] = white;
            mesh.colors32 = colors;

            int[] idx =
            {
                0, 1, 5, 0, 5, 4,
                1, 2, 6, 1, 6, 5,
                2, 3, 7, 2, 7, 6,
                3, 0, 4, 3, 4, 7,
            };
            var tris = new Il2CppStructArray<int>(idx.Length);
            for (int i = 0; i < idx.Length; ++i) tris[i] = idx[i];
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static PlagueWhipRigState TryAttachPlagueWhipRig(Transform root, bool isSheathed)
        {
            if (root == null || _whipRigFaults >= PlagueWhipPhysicsPolicy.MaxWhipRigFaults)
                return null;

            try
            {
                var rig = root.Find("weaponRig") ?? root.Find("weaponRigRight") ?? root.Find("weaponRigLeft");
                if (rig == null) return null;

                var stale = rig.Find(WhipSoftRigContainerName);
                if (stale != null)
                {
                    var staleGo = stale.gameObject;
                    if (staleGo != null)
                    {
                        staleGo.SetActive(false);
                        stale.SetParent(null);
                        UnityObject.Destroy(staleGo);
                    }
                }

                var meshFilterType = Il2CppType.Of<MeshFilter>();
                var meshRendererType = Il2CppType.Of<MeshRenderer>();
                var skinnedType = Il2CppType.Of<SkinnedMeshRenderer>();

                var srcFilter = rig.gameObject.GetComponent(meshFilterType)?.TryCast<MeshFilter>();
                var srcRenderer = rig.gameObject.GetComponent(meshRendererType)?.TryCast<MeshRenderer>();
                if (srcFilter == null || srcRenderer == null) return null;

                var meshSet = TryGetOrCreateWhipMeshSet(srcFilter.sharedMesh);
                if (meshSet == null) return null;

                var rootGo = new GameObject(WhipSoftRigContainerName) { hideFlags = HideFlags.DontSave };
                try
                {
                    int layer = rig.gameObject.layer;
                    rootGo.layer = layer;
                    Transform rootTf = rootGo.transform;
                    rootTf.SetParent(rig);
                    rootTf.localPosition = Vector3.zero;
                    rootTf.localRotation = Quaternion.identity;
                    rootTf.localScale = Vector3.one;

                    var linksRootGo = new GameObject("Bones") { hideFlags = HideFlags.DontSave };
                    linksRootGo.layer = layer;
                    Transform linksRootTf = linksRootGo.transform;
                    linksRootTf.SetParent(rootTf);
                    linksRootTf.localPosition = Vector3.zero;
                    linksRootTf.localRotation = Quaternion.identity;

                    ResolveWhipRigPose(rig, out WhipVec3 rigPos, out WhipQuat rigRot, out float worldScale, out WhipVec3 compScale);
                    linksRootTf.localScale = ToUnityVec3(compScale);

                    var boneTransforms = new Transform[PlagueWhipPhysicsPolicy.ExpectedBoneCount];
                    var ilBones = new Il2CppReferenceArray<Transform>(PlagueWhipPhysicsPolicy.ExpectedBoneCount);
                    for (int i = 0; i < PlagueWhipPhysicsPolicy.ExpectedBoneCount; ++i)
                    {
                        var bGo = new GameObject("Bone_" + i.ToString("D2")) { hideFlags = HideFlags.DontSave };
                        bGo.layer = layer;
                        Transform bTf = bGo.transform;
                        bTf.SetParent(linksRootTf);
                        bTf.localPosition = Vector3.zero;
                        bTf.localRotation = Quaternion.identity;
                        bTf.localScale = Vector3.one;
                        boneTransforms[i] = bTf;
                        ilBones[i] = bTf;
                    }

                    var skinGo = new GameObject("SkinnedBody") { hideFlags = HideFlags.DontSave };
                    skinGo.layer = layer;
                    Transform skinTf = skinGo.transform;
                    skinTf.SetParent(linksRootTf);
                    skinTf.localPosition = Vector3.zero;
                    skinTf.localRotation = Quaternion.identity;
                    skinTf.localScale = Vector3.one;

                    var smr = skinGo.AddComponent(skinnedType)?.TryCast<SkinnedMeshRenderer>()
                        ?? throw new InvalidOperationException("Failed to attach SkinnedMeshRenderer");
                    smr.sharedMesh = meshSet.SkinnedMesh;
                    smr.bones = ilBones;
                    smr.rootBone = boneTransforms[PlagueWhipPhysicsPolicy.HandleBoneIndex];
                    smr.updateWhenOffscreen = true;
                    var materials = srcRenderer.sharedMaterials;
                    if (materials != null && materials.Length > 0)
                        smr.sharedMaterials = materials;
                    smr.shadowCastingMode = srcRenderer.shadowCastingMode;
                    smr.receiveShadows = true;
                    smr.renderingLayerMaskExt = srcRenderer.renderingLayerMaskExt;

                    var solver = new WhipPhysicsSolver(meshSet.Spec);
                    solver.Reset(rigPos, rigRot, worldScale, isSheathed);

                    var trailStart = root.Find("trailStart");
                    var trailEnd = root.Find("trailEnd");
                    var heatTrailEnd = root.Find("heatTrailEnd");

                    float distalLen = MathF.Max(0.4f,
                        meshSet.Spec.TotalCordLength - meshSet.Spec.RestPositions[PlagueWhipPhysicsPolicy.EnchantAnchorBoneIndex].Y);

                    var state = new PlagueWhipRigState
                    {
                        Root = root,
                        Rig = rig,
                        TrailStart = trailStart,
                        TrailEnd = trailEnd,
                        HeatTrailEnd = heatTrailEnd,
                        RigContainer = rootTf,
                        LinksRoot = linksRootTf,
                        OriginalRenderer = srcRenderer,
                        OriginalRendererPtr = srcRenderer.Pointer,
                        SkinnedRenderer = smr,
                        ParticleEmitMesh = meshSet.ParticleEmitMesh,
                        DistalLength = distalLen,
                        BoneTransforms = boneTransforms,
                        Solver = solver,
                    };

                    ApplyWhipBoneTransforms(rig, state);
                    SyncWhipPropertyBlock(state);
                    SyncWhipTrailLocators(state);
                    WhipRigByOriginalRenderer[srcRenderer.Pointer] = state;
                    srcRenderer.enabled = false;
                    Write("plagueWhip 32-bone GPU SkinnedMeshRenderer attached (sheathed=" + isSheathed + ")");
                    return state;
                }
                catch
                {
                    WhipRigByOriginalRenderer.Remove(srcRenderer.Pointer);
                    try { srcRenderer.enabled = true; } catch { }
                    try
                    {
                        rootGo.SetActive(false);
                        rootGo.transform.SetParent(null);
                        UnityObject.Destroy(rootGo);
                    }
                    catch { }
                    throw;
                }
            }
            catch (Exception e)
            {
                RecordWhipRigFault("attach", e);
                return null;
            }
        }

        private static void UpdatePlagueWhipRig(PlagueWhipRigState state, float dt, bool isSheathed)
        {
            if (state == null || !state.IsAlive || state.Rig == null) return;
            try
            {
                if (state.OriginalRenderer != null && state.OriginalRenderer.enabled)
                    state.OriginalRenderer.enabled = false;

                ResolveWhipRigPose(state.Rig, out WhipVec3 rigPos, out WhipQuat rigRot, out float worldScale, out WhipVec3 compScale);
                state.LinksRoot.localScale = ToUnityVec3(compScale);
                state.Solver.Step(rigPos, rigRot, dt, worldScale, isSheathed);
                ApplyWhipBoneTransforms(state.Rig, state);
                SyncWhipPropertyBlock(state);
                SyncWhipTrailLocators(state);
            }
            catch (Exception e)
            {
                RecordWhipRigFault("step", e);
            }
        }

        private static void SyncWhipTrailLocators(PlagueWhipRigState state)
        {
            if (state?.Root == null || state.Solver == null) return;
            Vector3 startLocal = state.Root.InverseTransformPoint(
                ToUnityVec3(state.Solver.BoneWorldPos[PlagueWhipPhysicsPolicy.TrailStartBoneIndex]));
            Vector3 tipLocal = state.Root.InverseTransformPoint(ToUnityVec3(state.Solver.TipWorldPos));
            Quaternion tipRot = ToUnityQuat(state.Solver.BoneWorldRot[PlagueWhipPhysicsPolicy.TrailEndBoneIndex]);

            if (state.TrailStart != null)
            {
                state.TrailStart.localPosition = startLocal;
                state.TrailStart.rotation = tipRot;
            }
            if (state.TrailEnd != null)
            {
                state.TrailEnd.localPosition = tipLocal;
                state.TrailEnd.rotation = tipRot;
            }
            if (state.HeatTrailEnd != null)
                state.HeatTrailEnd.localPosition = tipLocal;
        }

        private static unsafe void AfterWeaponEnchantmentsGetActiveDamageSchool(
            WeaponEnchantments __instance, Frame __0, ref DamageSchool __result)
        {
            try
            {
                if (!_enabled || !_config.EnableExoticWeapons || !_config.EnablePlagueWhipInnatePlagueVfx ||
                    __instance == null || __0 == null)
                    return;

                if (!ExoticsPolicy.ShouldApplyInnatePlagueVisual((int)__result))
                    return;

                var item = TryGetCompPtr<ItemComponent>(__0, __instance.m_itemRef, ref _itemCompIdx, "ItemComponent");
                if (item != null && item->Data.Id.Value == ExoticsPolicy.PlagueWhipItemGuid)
                {
                    __result = (DamageSchool)ExoticsPolicy.DamageSchoolPlague;
                    if (!_whipInnatePlagueLogged)
                    {
                        _whipInnatePlagueLogged = true;
                        Write("plagueWhip innate plague visual activated");
                    }
                }
            }
            catch (Exception e)
            {
                RecordWhipRigFault("innate-plague-school", e);
            }
        }

        private static void AfterWeaponEnchantmentLateUpdate(WeaponEnchantmentEffect __instance)
        {
            try
            {
                if (!_enabled || !_config.EnableExoticWeapons || __instance == null || !__instance.m_isAttached) return;
                var melee = __instance.m_meleeEffects;
                if (melee == null) return;

                PlagueWhipRigState state = null;
                var wr = melee.WeaponRenderer;
                if (wr != null)
                    WhipRigByOriginalRenderer.TryGetValue(wr.Pointer, out state);
                if (state == null && melee.m_heroWeaponView != null)
                    WhipRigByView.TryGetValue(melee.m_heroWeaponView.Pointer, out state);
                if (state == null || !state.IsAlive)
                    return;

                SyncWhipPropertyBlock(state);
                if (!_whipEnchantAttachLogged)
                {
                    _whipEnchantAttachLogged = true;
                    Write("plagueWhip enchant attached school=" + (int)__instance.DamageSchool +
                          " elements=" + (__instance.Elements?.Length ?? 0) +
                          " mpb=" + state.HadPropertyBlock);
                }

                Transform anchorTf = state.BoneTransforms[PlagueWhipPhysicsPolicy.EnchantAnchorBoneIndex];
                if (anchorTf == null) return;

                float centerY = ExoticsPolicy.ComputeWhipEnchantmentLocalCenterY(state.DistalLength);
                var localCenter = new Vector3(0f, centerY, 0f);

                var erf = __instance.ElementsRootFollow;
                if (erf != null)
                {
                    var targets = erf.m_targets;
                    if (targets == null || targets.Count != 1 || targets[0] == null || targets[0].Pointer != anchorTf.Pointer)
                    {
                        erf.ClearTargets();
                        erf.AddTarget(anchorTf);
                    }
                    erf.OffsetSpace = OffsetSpace.Local;
                    erf.PositionOffset = localCenter;
                    erf.RotationOffset = Vector3.zero;
                }

                var elementsRoot = __instance.ElementsRoot;
                if (elementsRoot != null)
                {
                    Vector3 ls = elementsRoot.localScale;
                    float targetY = ExoticsPolicy.ComputeWhipEnchantmentScaleY(state.DistalLength, __instance.ElementsRootVerticalSizeOffset);
                    if (MathF.Abs(ls.y - targetY) > 1e-3f)
                        elementsRoot.localScale = new Vector3(ls.x, targetY, ls.z);
                    elementsRoot.position = anchorTf.TransformPoint(localCenter);
                    elementsRoot.rotation = anchorTf.rotation;
                }

                var elements = __instance.Elements;
                if (elements == null) return;

                int enchantCount = melee.m_enchantmentEffects?.Count ?? 0;
                if (state.LastEnchantCount != enchantCount)
                {
                    state.BoundShapeParticlePtrs.Clear();
                    state.LastEnchantCount = enchantCount;
                }

                for (int i = 0; i < elements.Length; ++i)
                {
                    var elem = elements[i];
                    if (elem == null) continue;

                    var followRoot = elem.FollowWeaponRoot;
                    if (followRoot != null)
                    {
                        var fTargets = followRoot.m_targets;
                        if (fTargets == null || fTargets.Count != 1 || fTargets[0] == null || fTargets[0].Pointer != anchorTf.Pointer)
                        {
                            followRoot.ClearTargets();
                            followRoot.AddTarget(anchorTf);
                        }
                        followRoot.OffsetSpace = OffsetSpace.Local;
                        followRoot.PositionOffset = Vector3.zero;
                        followRoot.RotationOffset = Vector3.zero;
                    }

                    if (!elem.IsMeshParticles) continue;
                    var ps = elem.Particles;
                    if (ps == null) continue;

                    if (state.ParticleEmitMesh != null && state.BoundShapeParticlePtrs.Add(ps.Pointer))
                    {
                        var shape = ps.shape;
                        shape.mesh = state.ParticleEmitMesh;
                    }

                    var psTf = ps.transform;
                    psTf.position = anchorTf.position;
                    psTf.rotation = anchorTf.rotation;
                    psTf.localScale = anchorTf.lossyScale;
                }
            }
            catch (Exception e)
            {
                RecordWhipRigFault("enchant", e);
            }
        }

        private static void SyncWhipPropertyBlock(PlagueWhipRigState state)
        {
            if (state == null || state.OriginalRenderer == null || state.SkinnedRenderer == null) return;
            var src = state.OriginalRenderer;
            if (src.HasPropertyBlock())
            {
                state.SharedMpb ??= new MaterialPropertyBlock();
                src.GetPropertyBlock(state.SharedMpb);
                state.SkinnedRenderer.SetPropertyBlock(state.SharedMpb);
                state.HadPropertyBlock = true;
            }
            else if (state.HadPropertyBlock)
            {
                state.SkinnedRenderer.SetPropertyBlock(null);
                state.HadPropertyBlock = false;
            }
        }

        private static void ResolveWhipRigPose(
            Transform rig,
            out WhipVec3 rigPos,
            out WhipQuat rigRot,
            out float worldScale,
            out WhipVec3 compScale)
        {
            rigPos = ToWhipVec3(rig.position);
            Vector3 lossy = rig.lossyScale;
            worldScale = PlagueWhipPhysicsPolicy.ComputeUniformWhipScale(lossy.x, lossy.y, lossy.z);
            compScale = PlagueWhipPhysicsPolicy.ComputeCompensatingLocalScale(worldScale, lossy.x, lossy.y, lossy.z);

            WhipQuat rawRot = ToWhipQuat(rig.rotation).Normalized;
            rigRot = lossy.y < 0f
                ? WhipQuat.Multiply(rawRot, new WhipQuat(0f, 0f, 1f, 0f)).Normalized
                : rawRot;
        }

        private static void ApplyWhipBoneTransforms(Transform rig, PlagueWhipRigState state)
        {
            Transform spaceTf = state.LinksRoot != null ? state.LinksRoot : rig;
            WhipQuat invRigRot = WhipQuat.Inverse(ToWhipQuat(rig.rotation));
            var solver = state.Solver;

            for (int i = 0; i < state.BoneTransforms.Length; ++i)
            {
                Transform bTf = state.BoneTransforms[i];
                if (bTf == null) continue;
                bTf.localPosition = spaceTf.InverseTransformPoint(ToUnityVec3(solver.BoneWorldPos[i]));
                bTf.localRotation = ToUnityQuat(WhipQuat.Multiply(invRigRot, solver.BoneWorldRot[i]));
            }
        }

        private static void RecordWhipRigFault(string stage, Exception e)
        {
            ++_whipRigFaults;
            ReportError("plagueWhip-softrig-" + stage, e);
            if (_whipRigFaults >= PlagueWhipPhysicsPolicy.MaxWhipRigFaults && !_whipRigBreakerLogged)
            {
                _whipRigBreakerLogged = true;
                Write("plagueWhip soft-rig circuit breaker tripped; falling back to static whip");
                DisposeAllPlagueWhipRigs(clearMeshCache: false);
            }
        }

        private static WhipVec3 ToWhipVec3(Vector3 v) => new(v.x, v.y, v.z);
        private static Vector3 ToUnityVec3(WhipVec3 v) => new(v.X, v.Y, v.Z);
        private static WhipQuat ToWhipQuat(Quaternion q) => new(q.x, q.y, q.z, q.w);
        private static Quaternion ToUnityQuat(WhipQuat q) => new(q.X, q.Y, q.Z, q.W);
    }
}
