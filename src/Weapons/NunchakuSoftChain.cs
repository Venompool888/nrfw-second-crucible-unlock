using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken.Effects;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace NRFWWeapons
{
    public sealed partial class WeaponsMod
    {
        private const string SoftChainContainerName = "NRFW_NunchakuSoftChain";
        private static readonly Dictionary<IntPtr, SplitNunchakuMeshSet> SplitMeshCache = new();
        private static readonly HashSet<IntPtr> UnsupportedSplitMeshes = new();
        private static readonly Dictionary<IntPtr, NunchakuSoftChainRig> SoftChainByOriginalRenderer = new();
        private static int _softChainFaults;
        private static bool _softChainBreakerLogged;

        private sealed class SplitNunchakuMeshSet
        {
            internal NunchakuSplitResult Spec;
            internal Mesh GripMesh;
            internal Mesh[] LinkMeshes = Array.Empty<Mesh>();
            internal Mesh FarHandleMesh;

            internal void DestroyAll()
            {
                if (GripMesh != null)
                {
                    try { UnityObject.Destroy(GripMesh); } catch { }
                    GripMesh = null;
                }
                if (LinkMeshes != null)
                {
                    for (int i = 0; i < LinkMeshes.Length; ++i)
                    {
                        if (LinkMeshes[i] == null) continue;
                        try { UnityObject.Destroy(LinkMeshes[i]); } catch { }
                        LinkMeshes[i] = null;
                    }
                }
                if (FarHandleMesh != null)
                {
                    try { UnityObject.Destroy(FarHandleMesh); } catch { }
                    FarHandleMesh = null;
                }
            }
        }

        private sealed class NunchakuSoftChainRig
        {
            internal Transform ChainRoot;
            internal Transform LinksRoot;
            internal MeshRenderer OriginalRenderer;
            internal IntPtr OriginalRendererPtr;
            internal MeshRenderer GripRenderer;
            internal MeshRenderer[] LinkRenderers = Array.Empty<MeshRenderer>();
            internal MeshRenderer FarHandleRenderer;
            internal Mesh FarHandleMesh;
            internal float FarHandleLength;
            internal MaterialPropertyBlock SharedMpb;
            internal bool HadPropertyBlock;
            internal bool HiddenForThrow;
            internal Transform[] LinkTransforms = Array.Empty<Transform>();
            internal Transform FarHandleTransform;
            internal NunchakuChainSolver Solver;
            internal int LastEnchantCount = -1;
            internal readonly HashSet<IntPtr> BoundShapeParticlePtrs = new();

            internal bool IsAlive =>
                ChainRoot != null &&
                LinksRoot != null &&
                FarHandleTransform != null &&
                Solver != null;

            internal void Dispose()
            {
                if (OriginalRendererPtr != IntPtr.Zero)
                {
                    SoftChainByOriginalRenderer.Remove(OriginalRendererPtr);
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
                    if (ChainRoot != null)
                    {
                        var go = ChainRoot.gameObject;
                        if (go != null)
                        {
                            go.SetActive(false);
                            ChainRoot.SetParent(null);
                            UnityObject.Destroy(go);
                        }
                    }
                }
                catch { }

                ChainRoot = null;
                LinksRoot = null;
                OriginalRenderer = null;
                GripRenderer = null;
                LinkRenderers = Array.Empty<MeshRenderer>();
                FarHandleRenderer = null;
                FarHandleMesh = null;
                FarHandleLength = 0f;
                SharedMpb = null;
                HadPropertyBlock = false;
                LinkTransforms = Array.Empty<Transform>();
                FarHandleTransform = null;
                Solver = null;
                LastEnchantCount = -1;
                BoundShapeParticlePtrs.Clear();
            }
        }

        private static void DisposeHandState(NunchakuHandState hand)
        {
            if (hand == null) return;
            hand.SoftChain?.Dispose();
            hand.SoftChain = null;
        }

        private static void DisposeViewWhipState(NunchakuViewWhipState state)
        {
            if (state == null) return;
            DisposeHandState(state.Right);
            DisposeHandState(state.Left);
        }

        private static void DisposeAllNunchakuSoftChains(bool clearMeshCache)
        {
            foreach (var state in NunchakuWhipStates.Values)
            {
                try { DisposeViewWhipState(state); } catch { }
            }
            NunchakuWhipStates.Clear();
            SoftChainByOriginalRenderer.Clear();

            if (clearMeshCache)
            {
                foreach (var set in SplitMeshCache.Values)
                {
                    try { set?.DestroyAll(); } catch { }
                }
                SplitMeshCache.Clear();
                UnsupportedSplitMeshes.Clear();
                _softChainFaults = 0;
                _softChainBreakerLogged = false;
            }
        }

        private static SplitNunchakuMeshSet TryGetOrCreateSplitMeshSet(Mesh sourceMesh)
        {
            if (sourceMesh == null) return null;
            IntPtr ptr = sourceMesh.Pointer;
            if (ptr == IntPtr.Zero) return null;
            if (UnsupportedSplitMeshes.Contains(ptr)) return null;
            if (SplitMeshCache.TryGetValue(ptr, out var cached)) return cached;

            string meshName = sourceMesh.name ?? "(unnamed)";
            if (!sourceMesh.isReadable)
            {
                UnsupportedSplitMeshes.Add(ptr);
                Write("nunchaku soft-chain skipped: mesh not readable name=" + meshName);
                return null;
            }

            var rawVerts = sourceMesh.vertices;
            var rawTris = sourceMesh.triangles;
            if (rawVerts == null || rawVerts.Length == 0 || rawTris == null || rawTris.Length < 3)
            {
                UnsupportedSplitMeshes.Add(ptr);
                Write("nunchaku soft-chain skipped: empty mesh geometry name=" + meshName);
                return null;
            }

            var rawNormals = sourceMesh.normals;
            var rawTangents = sourceMesh.tangents;
            var rawColors = sourceMesh.colors32;
            var uvList = new Il2CppSystem.Collections.Generic.List<Vector2>();
            sourceMesh.GetUVs(0, uvList);

            int vCount = rawVerts.Length;
            var verts = new ChainVec3[vCount];
            for (int i = 0; i < vCount; ++i)
            {
                Vector3 v = rawVerts[i];
                verts[i] = new ChainVec3(v.x, v.y, v.z);
            }

            ChainVec3[] normals = null;
            if (rawNormals != null && rawNormals.Length == vCount)
            {
                normals = new ChainVec3[vCount];
                for (int i = 0; i < vCount; ++i)
                {
                    Vector3 n = rawNormals[i];
                    normals[i] = new ChainVec3(n.x, n.y, n.z);
                }
            }

            ChainVec4[] tangents = null;
            if (rawTangents != null && rawTangents.Length == vCount)
            {
                tangents = new ChainVec4[vCount];
                for (int i = 0; i < vCount; ++i)
                {
                    Vector4 t = rawTangents[i];
                    tangents[i] = new ChainVec4(t.x, t.y, t.z, t.w);
                }
            }

            ChainVec2[] uvs = null;
            if (uvList != null && uvList.Count == vCount)
            {
                uvs = new ChainVec2[vCount];
                for (int i = 0; i < vCount; ++i)
                {
                    Vector2 uv = uvList[i];
                    uvs[i] = new ChainVec2(uv.x, uv.y);
                }
            }

            int[] tris = new int[rawTris.Length];
            for (int i = 0; i < rawTris.Length; ++i)
                tris[i] = rawTris[i];

            ChainColor32[] colors = null;
            if (rawColors != null && rawColors.Length == vCount)
            {
                colors = new ChainColor32[vCount];
                for (int i = 0; i < vCount; ++i)
                {
                    Color32 c = rawColors[i];
                    colors[i] = new ChainColor32(c.r, c.g, c.b, c.a);
                }
            }

            NunchakuSplitResult split = NunchakuMeshSplitter.Split(verts, normals, tangents, uvs, tris, colors);
            if (!split.Success)
            {
                UnsupportedSplitMeshes.Add(ptr);
                Write("nunchaku soft-chain skipped: split failed (" + split.Reason + ") name=" + meshName);
                return null;
            }

            var set = new SplitNunchakuMeshSet
            {
                Spec = split,
                LinkMeshes = new Mesh[split.LinkParts.Length],
            };

            try
            {
                set.GripMesh = BuildUnityPartMesh(split.GripPart, meshName + "_Grip");
                for (int i = 0; i < split.LinkParts.Length; ++i)
                    set.LinkMeshes[i] = BuildUnityPartMesh(split.LinkParts[i], meshName + "_Link" + i);
                set.FarHandleMesh = BuildUnityPartMesh(split.FarHandlePart, meshName + "_FarHandle");

                SplitMeshCache[ptr] = set;
                Write("nunchaku soft-chain split READY mesh=" + meshName +
                      " links=" + split.LinkParts.Length +
                      " gripVerts=" + split.GripPart.Vertices.Length +
                      " farVerts=" + split.FarHandlePart.Vertices.Length +
                      " totalTris=" + split.TotalOutputTriangles);
                return set;
            }
            catch
            {
                set.DestroyAll();
                throw;
            }
        }

        private static Mesh BuildUnityPartMesh(NunchakuPartMeshData part, string meshName)
        {
            var mesh = new Mesh
            {
                hideFlags = HideFlags.DontSave,
                name = meshName,
            };
            try
            {
                int vCount = part.Vertices.Length;
                var verts = new Il2CppStructArray<Vector3>(vCount);
                for (int i = 0; i < vCount; ++i)
                {
                    ChainVec3 v = part.Vertices[i];
                    verts[i] = new Vector3(v.X, v.Y, v.Z);
                }
                mesh.vertices = verts;

                if (part.Normals.Length == vCount)
                {
                    var norms = new Il2CppStructArray<Vector3>(vCount);
                    for (int i = 0; i < vCount; ++i)
                    {
                        ChainVec3 n = part.Normals[i];
                        norms[i] = new Vector3(n.X, n.Y, n.Z);
                    }
                    mesh.normals = norms;
                }

                if (part.Tangents.Length == vCount)
                {
                    var tangs = new Il2CppStructArray<Vector4>(vCount);
                    for (int i = 0; i < vCount; ++i)
                    {
                        ChainVec4 t = part.Tangents[i];
                        tangs[i] = new Vector4(t.X, t.Y, t.Z, t.W);
                    }
                    mesh.tangents = tangs;
                }

                if (part.UVs.Length == vCount)
                {
                    var uvs = new Il2CppStructArray<Vector2>(vCount);
                    for (int i = 0; i < vCount; ++i)
                    {
                        ChainVec2 uv = part.UVs[i];
                        uvs[i] = new Vector2(uv.X, uv.Y);
                    }
                    mesh.SetUVs(0, uvs);
                }

                // Enchantment shaders mask glow/frost using vertex colors; default white matches MeleeEffects.ProcessWeaponMesh.
                var colors = new Il2CppStructArray<Color32>(vCount);
                bool hasPartColors = part.Colors != null && part.Colors.Length == vCount;
                for (int i = 0; i < vCount; ++i)
                {
                    colors[i] = hasPartColors
                        ? new Color32(part.Colors[i].R, part.Colors[i].G, part.Colors[i].B, part.Colors[i].A)
                        : new Color32(255, 255, 255, 255);
                }
                mesh.colors32 = colors;

                var tris = new Il2CppStructArray<int>(part.Triangles.Length);
                for (int i = 0; i < part.Triangles.Length; ++i)
                    tris[i] = part.Triangles[i];
                mesh.triangles = tris;
                mesh.RecalculateBounds();
                return mesh;
            }
            catch
            {
                UnityObject.Destroy(mesh);
                throw;
            }
        }

        private static NunchakuSoftChainRig TryAttachSoftChainRig(Transform rig, string rigName)
        {
            if (!_nunchakuSoftChain || _softChainFaults >= NunchakuChainPolicy.MaxSoftChainFaults || rig == null)
                return null;

            try
            {
                var stale = rig.Find(SoftChainContainerName);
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

                var srcFilter = rig.gameObject.GetComponent(meshFilterType)?.TryCast<MeshFilter>();
                var srcRenderer = rig.gameObject.GetComponent(meshRendererType)?.TryCast<MeshRenderer>();
                if (srcFilter == null || srcRenderer == null)
                    return null;

                var meshSet = TryGetOrCreateSplitMeshSet(srcFilter.sharedMesh);
                if (meshSet == null)
                    return null;

                var rootGo = new GameObject(SoftChainContainerName) { hideFlags = HideFlags.DontSave };
                try
                {
                    Transform rootTf = rootGo.transform;
                    rootTf.SetParent(rig);
                    rootTf.localPosition = Vector3.zero;
                    rootTf.localRotation = Quaternion.identity;
                    rootTf.localScale = Vector3.one;
                    int layer = rig.gameObject.layer;
                    rootGo.layer = layer;

                    var materials = srcRenderer.sharedMaterials;
                    var shadowCasting = srcRenderer.shadowCastingMode;
                    uint renderLayerMask = srcRenderer.renderingLayerMaskExt;

                    CreateSoftChainPartObject(
                        rootTf, "Grip", meshSet.GripMesh, materials, shadowCasting, renderLayerMask, layer,
                        meshFilterType, meshRendererType, out MeshRenderer gripRenderer);

                    var linksRootGo = new GameObject("Links") { hideFlags = HideFlags.DontSave };
                    linksRootGo.layer = layer;
                    Transform linksRootTf = linksRootGo.transform;
                    linksRootTf.SetParent(rootTf);
                    linksRootTf.localPosition = Vector3.zero;
                    linksRootTf.localRotation = Quaternion.identity;

                    ResolveSolverRigPose(rig, out ChainVec3 rigPos, out ChainQuat rigRot, out float worldScale, out ChainVec3 compScale);
                    linksRootTf.localScale = ToUnityVec3(compScale);

                    var linkTransforms = new Transform[meshSet.LinkMeshes.Length];
                    var linkRenderers = new MeshRenderer[meshSet.LinkMeshes.Length];
                    for (int i = 0; i < meshSet.LinkMeshes.Length; ++i)
                    {
                        linkTransforms[i] = CreateSoftChainPartObject(
                            linksRootTf, "Link_" + i, meshSet.LinkMeshes[i], materials, shadowCasting, renderLayerMask, layer,
                            meshFilterType, meshRendererType, out linkRenderers[i]);
                    }

                    Transform farTf = CreateSoftChainPartObject(
                        linksRootTf, "FarHandle", meshSet.FarHandleMesh, materials, shadowCasting, renderLayerMask, layer,
                        meshFilterType, meshRendererType, out MeshRenderer farRenderer);

                    var solver = new NunchakuChainSolver(meshSet.Spec);
                    solver.Reset(rigPos, rigRot, worldScale);

                    float farLen = meshSet.Spec.SegmentLengths != null &&
                                   meshSet.Spec.SegmentLengths.Length > linkTransforms.Length
                        ? meshSet.Spec.SegmentLengths[linkTransforms.Length]
                        : 0.48f;

                    var softRig = new NunchakuSoftChainRig
                    {
                        ChainRoot = rootTf,
                        LinksRoot = linksRootTf,
                        OriginalRenderer = srcRenderer,
                        OriginalRendererPtr = srcRenderer.Pointer,
                        GripRenderer = gripRenderer,
                        LinkRenderers = linkRenderers,
                        FarHandleRenderer = farRenderer,
                        FarHandleMesh = meshSet.FarHandleMesh,
                        FarHandleLength = farLen,
                        LinkTransforms = linkTransforms,
                        FarHandleTransform = farTf,
                        Solver = solver,
                    };

                    ApplySoftChainTransforms(rig, softRig);
                    SyncSoftChainPropertyBlock(softRig);
                    SoftChainByOriginalRenderer[srcRenderer.Pointer] = softRig;
                    srcRenderer.enabled = false;
                    Write("nunchaku soft-chain attached rig=" + rigName + " links=" + linkTransforms.Length);
                    return softRig;
                }
                catch
                {
                    SoftChainByOriginalRenderer.Remove(srcRenderer.Pointer);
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
                RecordSoftChainFault("attach", e);
                return null;
            }
        }

        private static Transform CreateSoftChainPartObject(
            Transform parent,
            string name,
            Mesh mesh,
            Il2CppReferenceArray<Material> materials,
            UnityEngine.Rendering.ShadowCastingMode shadowCasting,
            uint renderLayerMask,
            int layer,
            Il2CppSystem.Type meshFilterType,
            Il2CppSystem.Type meshRendererType,
            out MeshRenderer outRenderer)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.layer = layer;
            Transform tf = go.transform;
            tf.SetParent(parent);
            tf.localPosition = Vector3.zero;
            tf.localRotation = Quaternion.identity;
            tf.localScale = Vector3.one;

            var mf = go.AddComponent(meshFilterType)?.TryCast<MeshFilter>();
            var mr = go.AddComponent(meshRendererType)?.TryCast<MeshRenderer>();
            if (mf == null || mr == null)
                throw new InvalidOperationException("Failed to attach MeshFilter/MeshRenderer on " + name);

            mf.sharedMesh = mesh;
            if (materials != null && materials.Length > 0)
                mr.sharedMaterials = materials;
            mr.shadowCastingMode = shadowCasting;
            mr.receiveShadows = true;
            mr.renderingLayerMaskExt = renderLayerMask;
            outRenderer = mr;
            return tf;
        }

        private static void SetSoftChainRenderersEnabled(NunchakuSoftChainRig rig, bool enabled)
        {
            if (rig == null) return;
            rig.HiddenForThrow = !enabled;
            if (rig.OriginalRenderer != null && rig.OriginalRenderer.enabled)
                rig.OriginalRenderer.enabled = false;
            if (rig.GripRenderer != null && rig.GripRenderer.enabled != enabled)
                rig.GripRenderer.enabled = enabled;
            if (rig.LinkRenderers != null)
            {
                for (int i = 0; i < rig.LinkRenderers.Length; ++i)
                {
                    var lr = rig.LinkRenderers[i];
                    if (lr != null && lr.enabled != enabled) lr.enabled = enabled;
                }
            }
            if (rig.FarHandleRenderer != null && rig.FarHandleRenderer.enabled != enabled)
                rig.FarHandleRenderer.enabled = enabled;
        }

        private static void SetHandThrowHidden(NunchakuHandState hand, bool hidden)
        {
            if (hand == null) return;
            if (hand.HiddenForThrow == hidden &&
                (hand.SoftChain == null || hand.SoftChain.HiddenForThrow == hidden))
                return;

            hand.HiddenForThrow = hidden;
            if (hand.SoftChain != null && hand.SoftChain.IsAlive)
            {
                SetSoftChainRenderersEnabled(hand.SoftChain, !hidden);
            }
            else if (hand.RigidRenderer != null)
            {
                hand.RigidRenderer.enabled = !hidden;
            }
        }

        private static void ApplyHandThrowGlow(NunchakuHandState hand, MaterialPropertyBlock glowBlock)
        {
            if (hand == null) return;
            if (glowBlock != null)
            {
                hand.HadThrowGlow = true;
                if (hand.SoftChain != null && hand.SoftChain.IsAlive)
                    ApplyPropertyBlockToParts(hand.SoftChain, glowBlock);
                else if (hand.RigidRenderer != null)
                    hand.RigidRenderer.SetPropertyBlock(glowBlock);
            }
            else if (hand.HadThrowGlow)
            {
                hand.HadThrowGlow = false;
                if (hand.SoftChain != null && hand.SoftChain.IsAlive)
                {
                    hand.SoftChain.HadPropertyBlock = true;
                    SyncSoftChainPropertyBlock(hand.SoftChain);
                }
                else if (hand.RigidRenderer != null)
                {
                    hand.RigidRenderer.SetPropertyBlock(null);
                }
            }
        }
        private static void SyncSoftChainPropertyBlock(NunchakuSoftChainRig rig)
        {
            if (rig == null || rig.OriginalRenderer == null) return;
            var src = rig.OriginalRenderer;
            if (src.HasPropertyBlock())
            {
                rig.SharedMpb ??= new MaterialPropertyBlock();
                src.GetPropertyBlock(rig.SharedMpb);
                ApplyPropertyBlockToParts(rig, rig.SharedMpb);
                rig.HadPropertyBlock = true;
            }
            else if (rig.HadPropertyBlock)
            {
                ApplyPropertyBlockToParts(rig, null);
                rig.HadPropertyBlock = false;
            }
        }

        private static void ApplyPropertyBlockToParts(NunchakuSoftChainRig rig, MaterialPropertyBlock block)
        {
            if (rig.GripRenderer != null) rig.GripRenderer.SetPropertyBlock(block);
            if (rig.LinkRenderers != null)
            {
                for (int i = 0; i < rig.LinkRenderers.Length; ++i)
                {
                    if (rig.LinkRenderers[i] != null) rig.LinkRenderers[i].SetPropertyBlock(block);
                }
            }
            if (rig.FarHandleRenderer != null) rig.FarHandleRenderer.SetPropertyBlock(block);
        }

        private static void AfterWeaponEnchantmentLateUpdate(WeaponEnchantmentEffect __instance)
        {
            try
            {
                if (!_enabled || __instance == null || !__instance.m_isAttached) return;
                var melee = __instance.m_meleeEffects;
                var wr = melee?.WeaponRenderer;
                if (wr == null) return;
                if (!SoftChainByOriginalRenderer.TryGetValue(wr.Pointer, out var rig) || rig == null || !rig.IsAlive)
                    return;

                if (!melee.IsBlunt) melee.IsBlunt = true;
                SyncSoftChainPropertyBlock(rig);

                var farTf = rig.FarHandleTransform;
                if (farTf == null) return;

                float centerY = WeaponsPolicy.ComputeNunchakuEnchantmentLocalCenterY(rig.FarHandleLength);
                var localCenter = new Vector3(0f, centerY, 0f);

                var erf = __instance.ElementsRootFollow;
                if (erf != null)
                {
                    var targets = erf.m_targets;
                    if (targets == null || targets.Count != 1 || targets[0] == null || targets[0].Pointer != farTf.Pointer)
                    {
                        erf.ClearTargets();
                        erf.AddTarget(farTf);
                    }
                    erf.OffsetSpace = OffsetSpace.Local;
                    erf.PositionOffset = localCenter;
                    erf.RotationOffset = Vector3.zero;
                }

                var elementsRoot = __instance.ElementsRoot;
                if (elementsRoot != null)
                {
                    Vector3 ls = elementsRoot.localScale;
                    float targetY = WeaponsPolicy.ComputeNunchakuEnchantmentScaleY(rig.FarHandleLength, __instance.ElementsRootVerticalSizeOffset);
                    if (MathF.Abs(ls.y - targetY) > 1e-3f)
                        elementsRoot.localScale = new Vector3(ls.x, targetY, ls.z);
                    elementsRoot.position = farTf.TransformPoint(localCenter);
                    elementsRoot.rotation = farTf.rotation;
                }

                var elements = __instance.Elements;
                if (elements == null) return;

                int enchantCount = melee.m_enchantmentEffects?.Count ?? 0;
                if (rig.LastEnchantCount != enchantCount)
                {
                    rig.BoundShapeParticlePtrs.Clear();
                    rig.LastEnchantCount = enchantCount;
                }

                for (int i = 0; i < elements.Length; ++i)
                {
                    var elem = elements[i];
                    if (elem == null) continue;

                    var followRoot = elem.FollowWeaponRoot;
                    if (followRoot != null)
                    {
                        var fTargets = followRoot.m_targets;
                        if (fTargets == null || fTargets.Count != 1 || fTargets[0] == null || fTargets[0].Pointer != farTf.Pointer)
                        {
                            followRoot.ClearTargets();
                            followRoot.AddTarget(farTf);
                        }
                        followRoot.OffsetSpace = OffsetSpace.Local;
                        followRoot.PositionOffset = Vector3.zero;
                        followRoot.RotationOffset = Vector3.zero;
                    }

                    if (!elem.IsMeshParticles) continue;
                    var ps = elem.Particles;
                    if (ps == null) continue;

                    if (rig.FarHandleMesh != null && rig.BoundShapeParticlePtrs.Add(ps.Pointer))
                    {
                        var shape = ps.shape;
                        shape.mesh = rig.FarHandleMesh;
                    }

                    var psTf = ps.transform;
                    psTf.position = farTf.position;
                    psTf.rotation = farTf.rotation;
                    psTf.localScale = farTf.lossyScale;
                }
            }
            catch (Exception e)
            {
                RecordSoftChainFault("enchant-late-update", e);
            }
        }

        private static void UpdateSoftChainRig(NunchakuHandState hand, float dt, bool isSheathed)
        {
            if (hand?.SoftChain == null || hand.Rig == null || !hand.SoftChain.IsAlive) return;

            try
            {
                hand.Rig.localPosition = new Vector3(0f, WeaponsPolicy.NunchakuGripOffsetY, 0f);
                hand.Rig.localRotation = Quaternion.identity;

                if (hand.SoftChain.OriginalRenderer != null && hand.SoftChain.OriginalRenderer.enabled)
                    hand.SoftChain.OriginalRenderer.enabled = false;
                if (hand.HiddenForThrow != hand.SoftChain.HiddenForThrow)
                    SetSoftChainRenderersEnabled(hand.SoftChain, !hand.HiddenForThrow);

                ResolveSolverRigPose(hand.Rig, out ChainVec3 rigPos, out ChainQuat rigRot, out float worldScale, out ChainVec3 compScale);
                hand.SoftChain.LinksRoot.localScale = ToUnityVec3(compScale);
                hand.SoftChain.Solver.Step(rigPos, rigRot, dt, worldScale, isSheathed);
                ApplySoftChainTransforms(hand.Rig, hand.SoftChain);
                SyncSoftChainPropertyBlock(hand.SoftChain);

                if (hand.Root != null)
                {
                    Vector3 farStartLocal = hand.Root.InverseTransformPoint(ToUnityVec3(hand.SoftChain.Solver.FarHandleWorldPos));
                    Vector3 farTipLocal = hand.Root.InverseTransformPoint(ToUnityVec3(hand.SoftChain.Solver.FarHandleTipWorldPos));
                    Quaternion farRot = hand.SoftChain.FarHandleTransform.rotation;
                    if (hand.TrailStart != null)
                    {
                        hand.TrailStart.localPosition = farStartLocal;
                        hand.TrailStart.rotation = farRot;
                    }
                    if (hand.TrailEnd != null)
                    {
                        hand.TrailEnd.localPosition = farTipLocal;
                        hand.TrailEnd.rotation = farRot;
                    }
                    if (hand.HeatTrailEnd != null) hand.HeatTrailEnd.localPosition = farTipLocal;
                }
            }
            catch (Exception e)
            {
                RecordSoftChainFault("update", e);
            }
        }

        private static void ResolveSolverRigPose(
            Transform rig,
            out ChainVec3 rigPos,
            out ChainQuat rigRot,
            out float worldScale,
            out ChainVec3 compScale)
        {
            rigPos = ToChainVec3(rig.position);
            Vector3 lossy = rig.lossyScale;
            worldScale = NunchakuChainPolicy.ComputeUniformChainScale(lossy.x, lossy.y, lossy.z);
            compScale = NunchakuChainPolicy.ComputeCompensatingLocalScale(worldScale, lossy.x, lossy.y, lossy.z);

            ChainQuat rawRot = ToChainQuat(rig.rotation).Normalized;
            rigRot = lossy.y < 0f
                ? ChainQuat.Multiply(rawRot, new ChainQuat(0f, 0f, 1f, 0f)).Normalized
                : rawRot;
        }

        private static void ApplySoftChainTransforms(Transform rig, NunchakuSoftChainRig softRig)
        {
            Transform spaceTf = softRig.LinksRoot != null ? softRig.LinksRoot : rig;
            ChainQuat invRigRot = ChainQuat.Inverse(ToChainQuat(rig.rotation));
            var solver = softRig.Solver;

            for (int i = 0; i < softRig.LinkTransforms.Length; ++i)
            {
                Transform linkTf = softRig.LinkTransforms[i];
                if (linkTf == null) continue;
                linkTf.localPosition = spaceTf.InverseTransformPoint(ToUnityVec3(solver.LinkWorldPos[i]));
                linkTf.localRotation = ToUnityQuat(ChainQuat.Multiply(invRigRot, solver.LinkWorldRot[i]));
            }

            if (softRig.FarHandleTransform != null)
            {
                softRig.FarHandleTransform.localPosition = spaceTf.InverseTransformPoint(ToUnityVec3(solver.FarHandleWorldPos));
                softRig.FarHandleTransform.localRotation = ToUnityQuat(ChainQuat.Multiply(invRigRot, solver.FarHandleWorldRot));
            }
        }

        private static void RecordSoftChainFault(string stage, Exception e)
        {
            ++_softChainFaults;
            ReportError("nunchaku-soft-chain-" + stage, e);
            if (_softChainFaults >= NunchakuChainPolicy.MaxSoftChainFaults && !_softChainBreakerLogged)
            {
                _softChainBreakerLogged = true;
                Write("nunchaku soft-chain circuit breaker tripped; falling back to rigid whip");
                DisposeAllNunchakuSoftChains(clearMeshCache: false);
            }
        }

        private static ChainVec3 ToChainVec3(Vector3 v) => new(v.x, v.y, v.z);
        private static Vector3 ToUnityVec3(ChainVec3 v) => new(v.X, v.Y, v.Z);
        private static ChainQuat ToChainQuat(Quaternion q) => new(q.x, q.y, q.z, q.w);
        private static Quaternion ToUnityQuat(ChainQuat q) => new(q.X, q.Y, q.Z, q.W);
    }
}
