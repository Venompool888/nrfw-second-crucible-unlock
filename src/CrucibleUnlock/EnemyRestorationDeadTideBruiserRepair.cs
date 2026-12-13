using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppQuantum;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using UObject = UnityEngine.Object;

namespace CrucibleUnlock
{
    // Instance-level same-skeleton SkinnedMeshRenderer remap for Room 7's
    // dead_tide_bruiser (bruiserDeadTideVariantBase / fishermanBruiserAvatar /
    // fishermanBruiser_Material). Preserves GreatAxe, MoonSoundHost repair, and
    // disabled crab spawn; falls back locally without calling Fail().
    internal static class EnemyRestorationDeadTideBruiserRepair
    {
        private const int MaxNodes = 1024;
        private const int MaxBoneHierarchyDepth = 32;
        private const string ModObjectPrefix = "NRFW_DeadTideBody_";
        private const string ModContainerName = ModObjectPrefix + "dead_tide_bruiser";
        private const string ModProxyBonePrefix = ModObjectPrefix + "Bone_";

        private sealed class SourceBoneTransform
        {
            internal string Name;
            internal string ParentName;
            internal Vector3 LocalPosition;
            internal Quaternion LocalRotation;
            internal Vector3 LocalScale;
        }

        private sealed class SourceMeshTemplate
        {
            internal UnityEngine.Mesh SharedMesh;
            internal Il2CppReferenceArray<Material> SharedMaterials;
            internal string RootBoneName;
            internal string[] BoneNames;
            internal Dictionary<string, SourceBoneTransform> BoneTransforms;
            internal Dictionary<string, string> BoneParents;
            internal Vector3 LocalPosition;
            internal Quaternion LocalRotation;
            internal Vector3 LocalScale;
            internal SkinQuality Quality;
            internal bool UpdateWhenOffscreen;
            internal UnityEngine.Rendering.ShadowCastingMode ShadowCastingMode;
            internal uint RenderingLayerMaskExt;
            internal Bounds LocalBounds;
        }

        private sealed class SavedRendererState
        {
            internal SkinnedMeshRenderer Renderer;
            internal bool OriginalEnabled;
        }

        private sealed class TrackedActor
        {
            internal HumanoidEnemyView Owner;
            internal IntPtr ManagerPtr;
            internal GameObject ModContainer;
            internal readonly List<GameObject> ProxyBoneRoots = new List<GameObject>();
            internal readonly List<SavedRendererState> OriginalRenderers = new List<SavedRendererState>();
            internal bool Applied;
            internal bool FailedOrReverted;
        }

        private static DeadTideBruiserBodyConfig _config = new DeadTideBruiserBodyConfig();
        private static RuntimeAssetResolutionContext _context;
        private static PoolingSystem _pool;
        private static Func<GameObject> _readWeaponRoot;
        private static bool _preflightAttempted;
        private static bool _extracted;
        private static bool _failed;
        private static GameObject _sourceRigRoot;
        private static List<SourceMeshTemplate> _meshes;
        private static readonly Dictionary<IntPtr, TrackedActor> Actors = new Dictionary<IntPtr, TrackedActor>();
        private static readonly HashSet<string> LoggedResults = new HashSet<string>(StringComparer.Ordinal);
        private static int _reportedError;

        internal static void Configure(DeadTideBruiserBodyConfig config)
        {
            _config = (config ?? new DeadTideBruiserBodyConfig()).Clone();
        }

        internal static void Ensure(RuntimeAssetResolutionContext ctx, EnemyRestorationCatalog catalog)
        {
            if (ctx == null || catalog == null) return;
            var pool = PoolingSystem.Active;
            if (pool == null || pool.m_prefabs == null) return;

            if (_context != null && (_context.Pointer != ctx.Pointer || _pool?.Pointer != pool.Pointer))
                ResetSourceCacheWithoutUnityReads();

            _context = ctx;
            _pool = pool;

            if (!_config.RestoreDeadTideBruiserBody)
            {
                LogOnce("disabled", "fallback", "disabled_by_config");
                return;
            }
            if (_extracted || _failed) return;

            try
            {
                if (_readWeaponRoot == null)
                {
                    if (!ctx.TryFindWrapperImpl(new AssetGuid { Value = EnemyRestorationDeadTideBruiserPolicy.WeaponGuid },
                        out var weaponBase, true))
                        return;
                    var weaponAsset = weaponBase?.TryCast<EnemyWeaponDataAsset>();
                    if (weaponAsset == null || weaponAsset.AssetGuid.Value != EnemyRestorationDeadTideBruiserPolicy.WeaponGuid)
                    {
                        MarkSourceFailed("weapon_wrapper_mismatch");
                        return;
                    }
                    if (!pool.TryResolvePrefab(weaponAsset.PrefabRef, out int index) ||
                        index < 0 || index >= pool.m_prefabs.Length)
                    {
                        MarkSourceFailed("weapon_prefab_not_in_pool");
                        return;
                    }
                    var entry = pool.m_prefabs[index];
                    if (string.IsNullOrWhiteSpace(entry.LoadKey))
                    {
                        MarkSourceFailed("weapon_load_key_missing");
                        return;
                    }
                    var op = pool.LoadOpCreate(entry.LoadKey);
                    _readWeaponRoot = () => !pool.LoadOpDone(op) ? null : op.Result;
                }

                var weaponRoot = _readWeaponRoot();
                if (weaponRoot == null) return;

                if (!_preflightAttempted)
                {
                    _preflightAttempted = true;
                    TryExtractFromWeaponObject(weaponRoot, markMissingRigAsFatal: false);
                }
            }
            catch (Exception error)
            {
                MarkSourceFailed("extract_exception:" + error.GetType().Name + ":" + error.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RegisterOwner(HumanoidEnemyView owner, GameObject weaponClone,
            EnemyItemDataBaseAsset item, bool mainHand, EnemyRestorationCatalog catalog)
        {
            if (!mainHand || !EnemyRestorationRuntime.CurrentViewsReady ||
                ReferenceEquals(owner, null) || ReferenceEquals(weaponClone, null) ||
                ReferenceEquals(item, null) || ReferenceEquals(catalog, null) ||
                owner.Pointer == IntPtr.Zero || weaponClone.Pointer == IntPtr.Zero)
                return;

            if (!EnemyRestorationOwnerScope.TryGetProfile(owner, catalog, out var profile) || profile == null)
                return;

            if (!EnemyRestorationDeadTideBruiserPolicy.IsTargetProfile(profile.Key, _config, out var skipReason))
                return;

            if (skipReason != null)
            {
                LogOnce("disabled", "fallback", skipReason);
                return;
            }

            long itemGuid = item.AssetGuid.Value;
            if (itemGuid != profile.EffectiveMainWeaponGuid && itemGuid != profile.WeaponGuid)
                return;

            if (Actors.ContainsKey(owner.Pointer)) return;

            var actor = new TrackedActor
            {
                Owner = owner,
                ManagerPtr = Core.ResourceManager?.Pointer ?? IntPtr.Zero,
            };
            Actors.Add(owner.Pointer, actor);

            if (!_extracted && !_failed)
                TryExtractFromWeaponObject(weaponClone, markMissingRigAsFatal: _preflightAttempted);

            if (_extracted)
                TryApplyToActor(actor);
            else if (_failed)
                actor.FailedOrReverted = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Pump()
        {
            if (Actors.Count == 0) return;

            var currentManagerPtr = Core.ResourceManager?.Pointer ?? IntPtr.Zero;
            bool runtimeReady = EnemyRestorationRuntime.CurrentViewsReady;
            bool configEnabled = _config.RestoreDeadTideBruiserBody;
            var keys = new List<IntPtr>(Actors.Keys);
            for (int i = 0; i < keys.Count; ++i)
            {
                var ptr = keys[i];
                if (!Actors.TryGetValue(ptr, out var actor)) continue;

                try
                {
                    var owner = actor.Owner;
                    if (owner == null || owner.Pointer == IntPtr.Zero)
                    {
                        RevertAndDestroyActor(actor, restoreOriginalRenderers: false);
                        Actors.Remove(ptr);
                        continue;
                    }

                    bool isBound = owner.IsBoundToEntity;

                    if (EnemyRestorationDeadTideBruiserPolicy.ShouldRevertInstance(
                        runtimeReady, configEnabled, isBound, actor.ManagerPtr, currentManagerPtr))
                    {
                        if (!configEnabled)
                            LogOnce("disabled", "fallback", "disabled_by_config");
                        RevertAndDestroyActor(actor);
                        Actors.Remove(ptr);
                        continue;
                    }

                    if (actor.Applied)
                    {
                        KeepOriginalRenderersHidden(actor);
                        continue;
                    }

                    if (actor.FailedOrReverted) continue;

                    if (_extracted) TryApplyToActor(actor);
                    else if (_failed) actor.FailedOrReverted = true;
                }
                catch (Exception error)
                {
                    ReportError("pump_actor", error);
                    try { RevertAndDestroyActor(actor, restoreOriginalRenderers: actor.Owner != null); } catch { }
                    Actors.Remove(ptr);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Release(EntityView owner)
        {
            if (ReferenceEquals(owner, null) || owner.Pointer == IntPtr.Zero) return;
            if (!Actors.TryGetValue(owner.Pointer, out var actor)) return;
            RevertAndDestroyActor(actor, restoreOriginalRenderers: owner != null);
            Actors.Remove(owner.Pointer);
        }

        internal static void StopWithoutUnityReads()
        {
            ResetSourceCacheWithoutUnityReads();
            Actors.Clear();
            LoggedResults.Clear();
            Interlocked.Exchange(ref _reportedError, 0);
        }

        private static void ResetSourceCacheWithoutUnityReads()
        {
            _context = null;
            _pool = null;
            _readWeaponRoot = null;
            _preflightAttempted = false;
            _extracted = false;
            _failed = false;
            _sourceRigRoot = null;
            _meshes = null;
        }

        internal static void ReportError(string stage, Exception error)
        {
            if (Interlocked.Exchange(ref _reportedError, 1) != 0) return;
            string reason = stage + "_exception:" + (error == null ? "unknown" : error.GetType().Name + ":" + error.Message);
            TrialRepairLog.Write(EnemyRestorationDeadTideBruiserPolicy.FormatAppearanceLog(
                "*", "*", "*", "unavailable", "none", "fallback", reason));
        }

        private static void TryExtractFromWeaponObject(GameObject weaponObject, bool markMissingRigAsFatal)
        {
            if (weaponObject == null || weaponObject.Pointer == IntPtr.Zero) return;
            var itemView = weaponObject.GetComponent(Il2CppType.Of<EnemyItemView>())?.TryCast<EnemyItemView>();
            var previewRig = itemView?.PreviewRig;
            var rigRoot = previewRig?.Rig;
            if (itemView == null || previewRig == null || rigRoot == null || rigRoot.Pointer == IntPtr.Zero)
            {
                if (markMissingRigAsFatal)
                    MarkSourceFailed("preview_rig_missing");
                return;
            }

            var humanoid = rigRoot.GetComponent(Il2CppType.Of<HumanoidEnemyView>())?.TryCast<HumanoidEnemyView>();
            bool hasHumanoidView = humanoid != null && humanoid.Pointer != IntPtr.Zero;
            long quantumGuid = humanoid?.QuantumAsset?.AssetGuid.Value ?? 0L;
            var rigAvatar = ReadAvatar(rigRoot, humanoid);
            string avatarName = rigAvatar?.name;

            var searchRoot = rigAvatar?.ModelGroup?.transform ?? rigAvatar?.transform ?? rigRoot.transform;
            var collected = CollectEnabledSourceSkinnedMeshes(searchRoot, rigRoot.transform, out var materialNames);

            if (!EnemyRestorationDeadTideBruiserPolicy.ValidateExtractedRigMetadata(
                rigRoot.name, hasHumanoidView, quantumGuid, avatarName,
                materialNames, collected.Count, out string reason))
            {
                MarkSourceFailed(reason);
                return;
            }

            _sourceRigRoot = rigRoot;
            _meshes = collected;
            _extracted = true;
            _failed = false;
        }

        private static void TryApplyToActor(TrackedActor actor)
        {
            var owner = actor.Owner;
            if (ReferenceEquals(owner, null) || owner.Pointer == IntPtr.Zero || !owner.IsBoundToEntity)
                return;

            var hostAvatar = owner.AvatarView;
            if (hostAvatar == null || hostAvatar.Pointer == IntPtr.Zero)
            {
                actor.FailedOrReverted = true;
                LogOnce("missing", "fallback", "host_avatar_missing");
                return;
            }

            if (hostAvatar.RightHandWeaponSocket == null && owner.RightHandSocket == null)
            {
                actor.FailedOrReverted = true;
                LogOnce(hostAvatar.name, "fallback", "host_right_hand_socket_missing");
                return;
            }

            var boneNames = new List<string>();
            var boneTransforms = new List<Transform>();
            var boneIndexMap = new Dictionary<string, int>(StringComparer.Ordinal);
            BuildHostSkeletonIndex(hostAvatar, boneNames, boneTransforms, boneIndexMap);

            var plannedMeshes = new List<DeadTideSkeletonMappingPlan>(_meshes.Count);
            for (int i = 0; i < _meshes.Count; ++i)
            {
                var tmpl = _meshes[i];
                if (tmpl.SharedMesh == null || tmpl.SharedMesh.Pointer == IntPtr.Zero)
                {
                    actor.FailedOrReverted = true;
                    LogOnce(EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName, "fallback", "source_mesh_null");
                    return;
                }
                if (!EnemyRestorationDeadTideBruiserPolicy.TryPlanSkeletonMapping(
                    boneIndexMap, tmpl.RootBoneName, tmpl.BoneNames, tmpl.BoneParents,
                    out var plan, out string failureReason))
                {
                    actor.FailedOrReverted = true;
                    string reason = failureReason != null &&
                        (failureReason.StartsWith("skeleton_direct_match_too_low:", StringComparison.Ordinal) ||
                         failureReason.StartsWith("proxy_bone_limit_exceeded:", StringComparison.Ordinal))
                        ? failureReason
                        : "missing_bone:" + failureReason;
                    LogOnce(EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName, "fallback", reason);
                    return;
                }
                plannedMeshes.Add(plan);
            }

            var hostModelParent = hostAvatar.ModelGroup?.transform ?? hostAvatar.transform;
            CollectHostBodyRenderers(owner, hostModelParent, actor.OriginalRenderers);

            GameObject container = null;
            var createdProxyRoots = new List<GameObject>();
            try
            {
                var resolvedBones = new Dictionary<string, Transform>(boneIndexMap.Count + 64, StringComparer.Ordinal);
                for (int i = 0; i < boneNames.Count; ++i)
                    resolvedBones[boneNames[i]] = boneTransforms[i];

                container = new GameObject(ModContainerName) { hideFlags = HideFlags.DontSave };
                container.SetActive(false);
                container.layer = hostModelParent.gameObject.layer;
                var containerTf = container.transform;
                containerTf.SetParent(hostModelParent);
                containerTf.localPosition = Vector3.zero;
                containerTf.localRotation = Quaternion.identity;
                containerTf.localScale = Vector3.one;

                var skinnedType = Il2CppType.Of<SkinnedMeshRenderer>();
                int readyCount = 0;
                int totalCreatedProxies = 0;
                for (int i = 0; i < _meshes.Count; ++i)
                {
                    var tmpl = _meshes[i];
                    var plan = plannedMeshes[i];

                    for (int p = 0; p < plan.ProxyBones.Count; ++p)
                    {
                        var step = plan.ProxyBones[p];
                        if (resolvedBones.ContainsKey(step.Name)) continue;
                        if (!resolvedBones.TryGetValue(step.ParentName, out var parentTf) ||
                            parentTf == null || parentTf.Pointer == IntPtr.Zero ||
                            tmpl.BoneTransforms == null ||
                            !tmpl.BoneTransforms.TryGetValue(step.Name, out var sourceTf))
                            throw new InvalidOperationException("Proxy bone parent/transform missing: " + step.Name);

                        var proxyGo = new GameObject(ModProxyBonePrefix + step.Name) { hideFlags = HideFlags.DontSave };
                        proxyGo.layer = parentTf.gameObject.layer;
                        var proxyTf = proxyGo.transform;
                        proxyTf.SetParent(parentTf);
                        proxyTf.localPosition = sourceTf.LocalPosition;
                        proxyTf.localRotation = sourceTf.LocalRotation;
                        proxyTf.localScale = sourceTf.LocalScale;
                        resolvedBones.Add(step.Name, proxyTf);
                        ++totalCreatedProxies;
                        if (step.IsParentHostBone)
                            createdProxyRoots.Add(proxyGo);
                    }

                    var ilBones = new Il2CppReferenceArray<Transform>(tmpl.BoneNames.Length);
                    for (int b = 0; b < tmpl.BoneNames.Length; ++b)
                    {
                        if (!resolvedBones.TryGetValue(tmpl.BoneNames[b], out var boneTf) ||
                            boneTf == null || boneTf.Pointer == IntPtr.Zero)
                            throw new InvalidOperationException("Resolved bone missing: " + tmpl.BoneNames[b]);
                        ilBones[b] = boneTf;
                    }

                    var childGo = new GameObject("Mesh_" + i) { hideFlags = HideFlags.DontSave };
                    childGo.layer = container.layer;
                    var childTf = childGo.transform;
                    childTf.SetParent(containerTf);
                    childTf.localPosition = tmpl.LocalPosition;
                    childTf.localRotation = tmpl.LocalRotation;
                    childTf.localScale = tmpl.LocalScale;

                    var smr = childGo.AddComponent(skinnedType)?.TryCast<SkinnedMeshRenderer>()
                        ?? throw new InvalidOperationException("Failed to add SkinnedMeshRenderer.");
                    smr.sharedMesh = tmpl.SharedMesh;
                    if (tmpl.SharedMaterials != null && tmpl.SharedMaterials.Length > 0)
                        smr.sharedMaterials = tmpl.SharedMaterials;
                    smr.rootBone = boneTransforms[plan.RootBoneHostIndex];
                    smr.bones = ilBones;
                    smr.localBounds = tmpl.LocalBounds;
                    smr.quality = tmpl.Quality;
                    smr.updateWhenOffscreen = tmpl.UpdateWhenOffscreen;
                    smr.shadowCastingMode = tmpl.ShadowCastingMode;
                    smr.receiveShadows = true;
                    smr.renderingLayerMaskExt = tmpl.RenderingLayerMaskExt;
                    smr.enabled = true;

                    if (smr.sharedMesh == null || smr.rootBone == null || !smr.enabled)
                        throw new InvalidOperationException("Created SkinnedMeshRenderer failed readiness check.");
                    ++readyCount;
                }

                if (!EnemyRestorationDeadTideBruiserPolicy.CanHideOriginalBody(true, _meshes.Count, readyCount))
                    throw new InvalidOperationException("New dead-tide bruiser renderers incomplete before swap.");

                // Activate new fisherman body BEFORE hiding host body renderers.
                actor.ModContainer = container;
                for (int i = 0; i < createdProxyRoots.Count; ++i)
                    actor.ProxyBoneRoots.Add(createdProxyRoots[i]);
                container.SetActive(true);
                for (int i = 0; i < actor.OriginalRenderers.Count; ++i)
                {
                    var orig = actor.OriginalRenderers[i];
                    if (orig.Renderer != null && orig.Renderer.Pointer != IntPtr.Zero)
                        orig.Renderer.enabled = false;
                }
                actor.Applied = true;
                LogOnce(EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName, "restored",
                    EnemyRestorationDeadTideBruiserPolicy.FormatRemapSuccessReason(totalCreatedProxies));
            }
            catch (Exception error)
            {
                actor.FailedOrReverted = true;
                actor.Applied = false;
                actor.ModContainer = null;
                RestoreOriginalRenderers(actor);
                DestroyProxyRoots(createdProxyRoots);
                actor.ProxyBoneRoots.Clear();
                if (container != null && container.Pointer != IntPtr.Zero)
                {
                    try { container.SetActive(false); } catch { }
                    try { UObject.Destroy(container); } catch { }
                }
                LogOnce(EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalAvatarName, "fallback",
                    "apply_exception:" + error.GetType().Name + ":" + error.Message);
            }
        }

        private static CharacterViewAvatar ReadAvatar(GameObject rigRoot, HumanoidEnemyView humanoid)
        {
            if (humanoid != null)
            {
                if (humanoid.AvatarView != null && humanoid.AvatarView.Pointer != IntPtr.Zero)
                    return humanoid.AvatarView;
                if (humanoid.CharacterAvatarView != null && humanoid.CharacterAvatarView.Pointer != IntPtr.Zero)
                    return humanoid.CharacterAvatarView;
            }

            var avatarType = Il2CppType.Of<CharacterViewAvatar>();
            var stack = new Stack<Transform>();
            stack.Push(rigRoot.transform);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxNodes)
            {
                var current = stack.Pop();
                if (current == null || current.Pointer == IntPtr.Zero) continue;
                var comp = current.gameObject.GetComponent(avatarType)?.TryCast<CharacterViewAvatar>();
                if (comp != null && comp.Pointer != IntPtr.Zero) return comp;
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (child != null && child.Pointer != IntPtr.Zero) stack.Push(child);
                }
            }
            return null;
        }

        private static List<SourceMeshTemplate> CollectEnabledSourceSkinnedMeshes(Transform root, Transform rigRoot, out List<string> materialNames)
        {
            var result = new List<SourceMeshTemplate>();
            materialNames = new List<string>();
            if (root == null || root.Pointer == IntPtr.Zero) return result;

            var smrType = Il2CppType.Of<SkinnedMeshRenderer>();
            var stack = new Stack<Transform>();
            stack.Push(root);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxNodes)
            {
                var current = stack.Pop();
                if (current == null || current.Pointer == IntPtr.Zero) continue;
                var go = current.gameObject;
                if (go == null || !go.activeSelf) continue;

                var comps = go.GetComponents(smrType);
                if (comps != null)
                {
                    for (int i = 0; i < comps.Length; ++i)
                    {
                        var smr = comps[i]?.TryCast<SkinnedMeshRenderer>();
                        if (smr == null || smr.Pointer == IntPtr.Zero || !smr.enabled) continue;
                        var mats = smr.sharedMaterials;
                        if (mats != null)
                        {
                            for (int m = 0; m < mats.Length; ++m)
                            {
                                var mat = mats[m];
                                if (mat != null && !string.IsNullOrWhiteSpace(mat.name))
                                    materialNames.Add(mat.name);
                            }
                        }
                        var bones = smr.bones;
                        var boneNames = new string[bones?.Length ?? 0];
                        var boneTransforms = new Dictionary<string, SourceBoneTransform>(StringComparer.Ordinal);
                        var boneParents = new Dictionary<string, string>(StringComparer.Ordinal);
                        for (int b = 0; b < boneNames.Length; ++b)
                        {
                            var boneObj = bones[b];
                            boneNames[b] = boneObj?.name;
                            RecordBoneHierarchy(boneObj, rigRoot, boneTransforms, boneParents);
                        }

                        bool isRoot = current.Pointer == root.Pointer;
                        result.Add(new SourceMeshTemplate
                        {
                            SharedMesh = smr.sharedMesh,
                            SharedMaterials = mats,
                            RootBoneName = smr.rootBone?.name,
                            BoneNames = boneNames,
                            BoneTransforms = boneTransforms,
                            BoneParents = boneParents,
                            LocalPosition = isRoot ? Vector3.zero : current.localPosition,
                            LocalRotation = isRoot ? Quaternion.identity : current.localRotation,
                            LocalScale = isRoot ? Vector3.one : current.localScale,
                            Quality = smr.quality,
                            UpdateWhenOffscreen = smr.updateWhenOffscreen,
                            ShadowCastingMode = smr.shadowCastingMode,
                            RenderingLayerMaskExt = smr.renderingLayerMaskExt,
                            LocalBounds = smr.localBounds,
                        });
                    }
                }

                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (child != null && child.Pointer != IntPtr.Zero) stack.Push(child);
                }
            }
            return result;
        }

        private static void RecordBoneHierarchy(
            Transform bone,
            Transform rigRoot,
            Dictionary<string, SourceBoneTransform> boneTransforms,
            Dictionary<string, string> boneParents)
        {
            var rigRootPtr = rigRoot != null ? rigRoot.Pointer : IntPtr.Zero;
            var cur = bone;
            for (int depth = 0; depth < MaxBoneHierarchyDepth && cur != null && cur.Pointer != IntPtr.Zero; ++depth)
            {
                if (rigRootPtr != IntPtr.Zero && cur.Pointer == rigRootPtr) break;
                string name = cur.name;
                if (string.IsNullOrWhiteSpace(name)) break;

                var parent = cur.parent;
                bool stopAtParent = parent == null || parent.Pointer == IntPtr.Zero ||
                    (rigRootPtr != IntPtr.Zero && parent.Pointer == rigRootPtr);
                string parentName = stopAtParent ? null : parent.name;

                if (!boneTransforms.ContainsKey(name))
                {
                    boneTransforms.Add(name, new SourceBoneTransform
                    {
                        Name = name,
                        ParentName = parentName,
                        LocalPosition = cur.localPosition,
                        LocalRotation = cur.localRotation,
                        LocalScale = cur.localScale,
                    });
                }
                if (!string.IsNullOrWhiteSpace(parentName) && !boneParents.ContainsKey(name))
                    boneParents.Add(name, parentName);

                if (stopAtParent) break;
                cur = parent;
            }
        }

        private static void BuildHostSkeletonIndex(HumanoidViewAvatar avatar,
            List<string> boneNames, List<Transform> boneTransforms, Dictionary<string, int> indexByName)
        {
            if (avatar.SkeletonGroup != null && avatar.SkeletonGroup.Pointer != IntPtr.Zero)
                IndexTransformSubtree(avatar.SkeletonGroup, boneNames, boneTransforms, indexByName);
            IndexTransformSubtree(avatar.transform, boneNames, boneTransforms, indexByName);
        }

        private static void IndexTransformSubtree(Transform root,
            List<string> boneNames, List<Transform> boneTransforms, Dictionary<string, int> indexByName)
        {
            if (root == null || root.Pointer == IntPtr.Zero) return;
            var stack = new Stack<Transform>();
            stack.Push(root);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxNodes)
            {
                var current = stack.Pop();
                if (current == null || current.Pointer == IntPtr.Zero) continue;
                string name = current.name;
                if (!string.IsNullOrEmpty(name))
                {
                    if (name.StartsWith(ModObjectPrefix, StringComparison.Ordinal))
                        continue;
                    if (!indexByName.ContainsKey(name))
                    {
                        indexByName.Add(name, boneTransforms.Count);
                        boneNames.Add(name);
                        boneTransforms.Add(current);
                    }
                }
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (child != null && child.Pointer != IntPtr.Zero) stack.Push(child);
                }
            }
        }

        private static void CollectHostBodyRenderers(HumanoidEnemyView owner, Transform root, List<SavedRendererState> output)
        {
            output.Clear();
            if (root == null || root.Pointer == IntPtr.Zero) return;
            var mainWeaponPtr = owner.MainWeaponView?.transform?.Pointer ?? IntPtr.Zero;
            var offHandPtr = owner.OffHandItemView?.transform?.Pointer ?? IntPtr.Zero;
            var rightSocketPtr = owner.RightHandSocket?.transform?.Pointer ?? IntPtr.Zero;
            var leftSocketPtr = owner.LeftHandSocket?.transform?.Pointer ?? IntPtr.Zero;
            var shieldSocketPtr = owner.LeftShieldSocket?.transform?.Pointer ?? IntPtr.Zero;

            var smrType = Il2CppType.Of<SkinnedMeshRenderer>();
            var stack = new Stack<Transform>();
            stack.Push(root);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxNodes)
            {
                var current = stack.Pop();
                if (current == null || current.Pointer == IntPtr.Zero) continue;
                var ptr = current.Pointer;
                if (ptr == mainWeaponPtr || ptr == offHandPtr || ptr == rightSocketPtr ||
                    ptr == leftSocketPtr || ptr == shieldSocketPtr)
                    continue;
                if (!string.IsNullOrEmpty(current.name) &&
                    current.name.StartsWith(ModObjectPrefix, StringComparison.Ordinal))
                    continue;

                var comps = current.gameObject.GetComponents(smrType);
                if (comps != null)
                {
                    for (int i = 0; i < comps.Length; ++i)
                    {
                        var smr = comps[i]?.TryCast<SkinnedMeshRenderer>();
                        if (smr != null && smr.Pointer != IntPtr.Zero)
                            output.Add(new SavedRendererState { Renderer = smr, OriginalEnabled = smr.enabled });
                    }
                }

                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (child != null && child.Pointer != IntPtr.Zero) stack.Push(child);
                }
            }
        }

        private static void KeepOriginalRenderersHidden(TrackedActor actor)
        {
            for (int i = 0; i < actor.OriginalRenderers.Count; ++i)
            {
                var saved = actor.OriginalRenderers[i];
                if (saved.Renderer != null && saved.Renderer.Pointer != IntPtr.Zero && saved.Renderer.enabled)
                    saved.Renderer.enabled = false;
            }
        }

        private static void RestoreOriginalRenderers(TrackedActor actor)
        {
            for (int i = 0; i < actor.OriginalRenderers.Count; ++i)
            {
                var saved = actor.OriginalRenderers[i];
                if (saved.Renderer != null && saved.Renderer.Pointer != IntPtr.Zero)
                {
                    try { saved.Renderer.enabled = saved.OriginalEnabled; } catch { }
                }
            }
        }

        private static void DestroyProxyRoots(List<GameObject> proxyRoots)
        {
            if (proxyRoots == null) return;
            for (int i = 0; i < proxyRoots.Count; ++i)
            {
                var proxyRoot = proxyRoots[i];
                if (proxyRoot != null && proxyRoot.Pointer != IntPtr.Zero)
                {
                    try { proxyRoot.SetActive(false); } catch { }
                    try { proxyRoot.transform.SetParent(null); } catch { }
                    try { UObject.Destroy(proxyRoot); } catch { }
                }
            }
        }

        private static void RevertAndDestroyActor(TrackedActor actor, bool restoreOriginalRenderers = true)
        {
            actor.Applied = false;
            if (restoreOriginalRenderers)
                RestoreOriginalRenderers(actor);
            actor.OriginalRenderers.Clear();
            DestroyProxyRoots(actor.ProxyBoneRoots);
            actor.ProxyBoneRoots.Clear();
            if (actor.ModContainer != null && actor.ModContainer.Pointer != IntPtr.Zero)
            {
                try { actor.ModContainer.SetActive(false); } catch { }
                try { actor.ModContainer.transform.SetParent(null); } catch { }
                try { UObject.Destroy(actor.ModContainer); } catch { }
            }
            actor.ModContainer = null;
        }

        private static void MarkSourceFailed(string reason)
        {
            _failed = true;
            LogOnce(EnemyRestorationDeadTideBruiserPolicy.ExpectedHostAvatarName, "fallback", reason);
        }

        private static void LogOnce(string avatar, string result, string reason)
        {
            string logKey = result + ":" + reason;
            if (!LoggedResults.Add(logKey)) return;

            string npc = EnemyRestorationDeadTideBruiserPolicy.NpcTemplateName + "(" +
                         EnemyRestorationDeadTideBruiserPolicy.NpcTemplateGuid + ")";
            string view = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalRootName + "(weapon:" +
                          EnemyRestorationDeadTideBruiserPolicy.WeaponGuid + ")";
            string costume = EnemyRestorationDeadTideBruiserPolicy.ExpectedOriginalMaterialName;

            TrialRepairLog.Write(EnemyRestorationDeadTideBruiserPolicy.FormatAppearanceLog(
                EnemyRestorationDeadTideBruiserPolicy.ProfileKey, npc, view, avatar, costume, result, reason));
        }
    }
}
