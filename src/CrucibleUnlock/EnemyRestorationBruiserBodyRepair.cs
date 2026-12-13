using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.Pooling;
using Il2CppQuantum;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using UObject = UnityEngine.Object;

namespace CrucibleUnlock
{
    // Instance-level same-skeleton SkinnedMeshRenderer remap for restored bruisers.
    // Reads the original rig prefab via CharacterPreviewRig.Rig without modifying
    // any shared prefab, activates new renderers only after 100% validation, and
    // falls back locally without ever calling EnemyRestorationRuntime.Fail().
    internal static class EnemyRestorationBruiserBodyRepair
    {
        private const int MaxNodes = 1024;
        private const int MaxBoneHierarchyDepth = 32;
        private const string ModContainerPrefix = "NRFW_OriginalBody_";
        private const string ModProxyBonePrefix = "NRFW_OriginalBody_Bone_";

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

        private sealed class TargetSourceState
        {
            internal BruiserBodyTargetSpec Spec;
            internal Func<GameObject> ReadWeaponRoot;
            internal bool PreflightAttempted;
            internal bool Extracted;
            internal bool Failed;
            internal string FailureReason;
            internal GameObject SourceRigRoot;
            internal List<SourceMeshTemplate> Meshes;
        }

        private sealed class SavedRendererState
        {
            internal SkinnedMeshRenderer Renderer;
            internal bool OriginalEnabled;
            internal bool SwappedInPlace;
            internal UnityEngine.Mesh OriginalSharedMesh;
            internal Il2CppReferenceArray<Material> OriginalSharedMaterials;
            internal Transform OriginalRootBone;
            internal Il2CppReferenceArray<Transform> OriginalBones;
            internal Bounds OriginalLocalBounds;
            internal SkinQuality OriginalQuality;
            internal bool OriginalUpdateWhenOffscreen;
            internal UnityEngine.Rendering.ShadowCastingMode OriginalShadowCastingMode;
            internal uint OriginalRenderingLayerMaskExt;
        }

        private sealed class TrackedActor
        {
            internal HumanoidEnemyView Owner;
            internal string Key;
            internal IntPtr ManagerPtr;
            internal GameObject ModContainer;
            internal MoonAnimator MoonAnimator;
            internal Animator UnityAnimator;
            internal AnimatorCullingMode OriginalCullingMode;
            internal bool SavedCullingMode;
            internal Il2CppReferenceArray<Renderer> OriginalVisibilityRenderers;
            internal bool SavedVisibilityRenderers;
            internal readonly List<SkinnedMeshRenderer> ActiveSwappedRenderers = new List<SkinnedMeshRenderer>();
            internal readonly List<GameObject> ProxyBoneRoots = new List<GameObject>();
            internal readonly List<SavedRendererState> OriginalRenderers = new List<SavedRendererState>();
            internal bool Applied;
            internal bool FailedOrReverted;
        }

        private static BruiserBodyConfig _config = new BruiserBodyConfig();
        private static RuntimeAssetResolutionContext _context;
        private static PoolingSystem _pool;
        private static readonly Dictionary<string, TargetSourceState> Sources = new Dictionary<string, TargetSourceState>(StringComparer.Ordinal);
        private static readonly Dictionary<IntPtr, TrackedActor> Actors = new Dictionary<IntPtr, TrackedActor>();
        private static readonly HashSet<string> LoggedResults = new HashSet<string>(StringComparer.Ordinal);
        private static int _reportedError;

        internal static void Configure(BruiserBodyConfig config)
        {
            _config = (config ?? new BruiserBodyConfig()).Clone();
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

            for (int i = 0; i < EnemyRestorationBruiserBodyPolicy.Targets.Length; ++i)
            {
                var spec = EnemyRestorationBruiserBodyPolicy.Targets[i];
                if (!EnemyRestorationBruiserBodyPolicy.IsConfigEnabled(spec.ProfileKey, _config))
                {
                    LogOnce(spec.ProfileKey, spec, "disabled", "fallback", "disabled_by_config");
                    continue;
                }

                if (!Sources.TryGetValue(spec.ProfileKey, out var state))
                {
                    state = new TargetSourceState { Spec = spec };
                    Sources.Add(spec.ProfileKey, state);
                }
                if (state.Extracted || state.Failed) continue;

                try
                {
                    if (state.ReadWeaponRoot == null)
                    {
                        if (!ctx.TryFindWrapperImpl(new AssetGuid { Value = spec.WeaponGuid }, out var weaponBase, true))
                            continue;
                        var weaponAsset = weaponBase?.TryCast<EnemyWeaponDataAsset>();
                        if (weaponAsset == null || weaponAsset.AssetGuid.Value != spec.WeaponGuid)
                        {
                            MarkSourceFailed(state, "weapon_wrapper_mismatch");
                            continue;
                        }
                        if (!pool.TryResolvePrefab(weaponAsset.PrefabRef, out int index) ||
                            index < 0 || index >= pool.m_prefabs.Length)
                        {
                            MarkSourceFailed(state, "weapon_prefab_not_in_pool");
                            continue;
                        }
                        var entry = pool.m_prefabs[index];
                        if (string.IsNullOrWhiteSpace(entry.LoadKey))
                        {
                            MarkSourceFailed(state, "weapon_load_key_missing");
                            continue;
                        }
                        var op = pool.LoadOpCreate(entry.LoadKey);
                        state.ReadWeaponRoot = () => !pool.LoadOpDone(op) ? null : op.Result;
                    }

                    var weaponRoot = state.ReadWeaponRoot();
                    if (weaponRoot == null) continue; // Async load still in flight.

                    if (!state.PreflightAttempted)
                    {
                        state.PreflightAttempted = true;
                        TryExtractFromWeaponObject(weaponRoot, state, markMissingRigAsFatal: false);
                    }
                }
                catch (Exception error)
                {
                    MarkSourceFailed(state, "extract_exception:" + error.GetType().Name + ":" + error.Message);
                }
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

            if (!EnemyRestorationBruiserBodyPolicy.TryGetTargetSpec(profile.Key, _config, out var spec, out var skipReason))
                return;

            if (skipReason != null)
            {
                LogOnce(profile.Key, spec, "disabled", "fallback", skipReason);
                return;
            }

            long itemGuid = item.AssetGuid.Value;
            if (itemGuid != profile.EffectiveMainWeaponGuid && itemGuid != profile.WeaponGuid)
                return;

            if (Actors.ContainsKey(owner.Pointer)) return;

            var managerPtr = Core.ResourceManager?.Pointer ?? IntPtr.Zero;
            var actor = new TrackedActor
            {
                Owner = owner,
                Key = profile.Key,
                ManagerPtr = managerPtr,
            };
            Actors.Add(owner.Pointer, actor);

            if (Sources.TryGetValue(profile.Key, out var state))
            {
                if (!state.Extracted && !state.Failed)
                    TryExtractFromWeaponObject(weaponClone, state, markMissingRigAsFatal: state.PreflightAttempted);

                if (state.Extracted)
                    TryApplyToActor(actor, state);
                else if (state.Failed)
                    actor.FailedOrReverted = true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Pump()
        {
            if (Actors.Count == 0) return;

            var currentManagerPtr = Core.ResourceManager?.Pointer ?? IntPtr.Zero;
            var runtimeReady = EnemyRestorationRuntime.CurrentViewsReady;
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
                    bool isActiveInHierarchy = owner.gameObject != null &&
                        owner.gameObject.Pointer != IntPtr.Zero &&
                        owner.gameObject.activeInHierarchy;
                    bool configEnabled = EnemyRestorationBruiserBodyPolicy.IsConfigEnabled(actor.Key, _config);

                    if (EnemyRestorationBruiserBodyPolicy.ShouldRevertInstance(
                        runtimeReady, configEnabled, isBound, isActiveInHierarchy, actor.ManagerPtr, currentManagerPtr))
                    {
                        if (!configEnabled && Sources.TryGetValue(actor.Key, out var disabledState))
                            LogOnce(actor.Key, disabledState.Spec, "disabled", "fallback", "disabled_by_config");
                        RevertAndDestroyActor(actor);
                        Actors.Remove(ptr);
                        continue;
                    }

                    if (actor.Applied)
                    {
                        KeepNonSwappedOriginalRenderersHidden(actor);
                        KeepAnimatorUnculled(actor);
                        continue;
                    }

                    if (actor.FailedOrReverted || !isBound) continue;

                    if (Sources.TryGetValue(actor.Key, out var state))
                    {
                        if (state.Extracted) TryApplyToActor(actor, state);
                        else if (state.Failed) actor.FailedOrReverted = true;
                    }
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
            Sources.Clear();
            _context = null;
            _pool = null;
        }

        internal static void ReportError(string stage, Exception error)
        {
            if (Interlocked.Exchange(ref _reportedError, 1) != 0) return;
            string reason = stage + "_exception:" + (error == null ? "unknown" : error.GetType().Name + ":" + error.Message);
            TrialRepairLog.Write(EnemyRestorationBruiserBodyPolicy.FormatAppearanceLog(
                "*", "*", "*", "unavailable", "none", "fallback", reason));
        }

        private static void TryExtractFromWeaponObject(GameObject weaponObject, TargetSourceState state, bool markMissingRigAsFatal)
        {
            if (weaponObject == null || weaponObject.Pointer == IntPtr.Zero) return;
            var itemView = weaponObject.GetComponent(Il2CppType.Of<EnemyItemView>())?.TryCast<EnemyItemView>();
            var previewRig = itemView?.PreviewRig;
            var rigRoot = previewRig?.Rig;
            if (itemView == null || previewRig == null || rigRoot == null || rigRoot.Pointer == IntPtr.Zero)
            {
                if (markMissingRigAsFatal)
                    MarkSourceFailed(state, "preview_rig_missing");
                return;
            }

            var humanoid = rigRoot.GetComponent(Il2CppType.Of<HumanoidEnemyView>())?.TryCast<HumanoidEnemyView>();
            bool hasHumanoidView = humanoid != null && humanoid.Pointer != IntPtr.Zero;
            long quantumGuid = humanoid?.QuantumAsset?.AssetGuid.Value ?? 0L;
            var rigAvatar = ReadAvatar(rigRoot, humanoid);
            string avatarName = rigAvatar?.name;

            var searchRoot = rigAvatar?.ModelGroup?.transform ?? rigAvatar?.transform ?? rigRoot.transform;
            var collected = CollectEnabledSourceSkinnedMeshes(searchRoot, rigRoot.transform, out var materialNames);

            if (!EnemyRestorationBruiserBodyPolicy.ValidateExtractedRigMetadata(
                state.Spec, rigRoot.name, hasHumanoidView, quantumGuid, avatarName,
                materialNames, collected.Count, out string reason))
            {
                MarkSourceFailed(state, reason);
                return;
            }

            state.SourceRigRoot = rigRoot;
            state.Meshes = collected;
            state.Extracted = true;
            state.Failed = false;
            state.FailureReason = null;
        }

        private static void TryApplyToActor(TrackedActor actor, TargetSourceState state)
        {
            var owner = actor.Owner;
            if (ReferenceEquals(owner, null) || owner.Pointer == IntPtr.Zero || !owner.IsBoundToEntity)
                return;

            var hostAvatar = owner.AvatarView;
            if (hostAvatar == null || hostAvatar.Pointer == IntPtr.Zero)
            {
                actor.FailedOrReverted = true;
                LogOnce(actor.Key, state.Spec, "missing", "fallback", "host_avatar_missing");
                return;
            }

            if (hostAvatar.RightHandWeaponSocket == null && owner.RightHandSocket == null)
            {
                actor.FailedOrReverted = true;
                LogOnce(actor.Key, state.Spec, hostAvatar.name, "fallback", "host_right_hand_socket_missing");
                return;
            }

            var boneNames = new List<string>();
            var boneTransforms = new List<Transform>();
            var boneIndexMap = new Dictionary<string, int>(StringComparer.Ordinal);
            BuildHostSkeletonIndex(hostAvatar, boneNames, boneTransforms, boneIndexMap);

            var plannedMeshes = new List<SkeletonMappingPlan>(state.Meshes.Count);
            for (int i = 0; i < state.Meshes.Count; ++i)
            {
                var tmpl = state.Meshes[i];
                if (tmpl.SharedMesh == null || tmpl.SharedMesh.Pointer == IntPtr.Zero)
                {
                    actor.FailedOrReverted = true;
                    LogOnce(actor.Key, state.Spec, state.Spec.ExpectedOriginalAvatarName, "fallback", "source_mesh_null");
                    return;
                }
                if (!EnemyRestorationBruiserBodyPolicy.TryPlanSkeletonMapping(
                    boneIndexMap, tmpl.RootBoneName, tmpl.BoneNames, tmpl.BoneParents,
                    out var plan, out string failureReason))
                {
                    actor.FailedOrReverted = true;
                    string reason = failureReason != null &&
                        (failureReason.StartsWith("skeleton_direct_match_too_low:", StringComparison.Ordinal) ||
                         failureReason.StartsWith("proxy_bone_limit_exceeded:", StringComparison.Ordinal))
                        ? failureReason
                        : "missing_bone:" + failureReason;
                    LogOnce(actor.Key, state.Spec, state.Spec.ExpectedOriginalAvatarName, "fallback", reason);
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
                // Clear any stale GibSystem state left over from a previous pooled spawn
                // before mutating SkinnedMeshRenderer mesh/bones or creating proxy bones.
                SanitizeGibSystems(owner);

                var resolvedBones = new Dictionary<string, Transform>(boneIndexMap.Count + 64, StringComparer.Ordinal);
                for (int i = 0; i < boneNames.Count; ++i)
                    resolvedBones[boneNames[i]] = boneTransforms[i];

                actor.ActiveSwappedRenderers.Clear();
                int readyCount = 0;
                int totalCreatedProxies = 0;

                // Create all required secondary proxy bones first so any bone-resolution
                // failure aborts cleanly before touching any host SkinnedMeshRenderer.
                var resolvedBoneArrays = new Il2CppReferenceArray<Transform>[state.Meshes.Count];
                for (int i = 0; i < state.Meshes.Count; ++i)
                {
                    var tmpl = state.Meshes[i];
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
                    resolvedBoneArrays[i] = ilBones;
                }

                // Prefer in-place swap on the host's primary active SkinnedMeshRenderer so
                // UnityEngine.Animator culling, MoonAnimator.RenderersForVisibility,
                // FaderGroup, and GibSystem keep their native renderer reference alive.
                SavedRendererState primaryHost = state.Meshes.Count == 1 ? FindPrimaryHostRenderer(actor.OriginalRenderers) : null;
                if (primaryHost != null)
                {
                    var tmpl = state.Meshes[0];
                    var plan = plannedMeshes[0];
                    var smr = primaryHost.Renderer;
                    primaryHost.SwappedInPlace = true;

                    smr.sharedMesh = tmpl.SharedMesh;
                    if (tmpl.SharedMaterials != null && tmpl.SharedMaterials.Length > 0)
                        smr.sharedMaterials = tmpl.SharedMaterials;
                    smr.rootBone = boneTransforms[plan.RootBoneHostIndex];
                    smr.bones = resolvedBoneArrays[0];
                    smr.localBounds = tmpl.LocalBounds;
                    smr.quality = tmpl.Quality;
                    smr.updateWhenOffscreen = tmpl.UpdateWhenOffscreen;
                    smr.shadowCastingMode = tmpl.ShadowCastingMode;
                    smr.receiveShadows = true;
                    smr.renderingLayerMaskExt = tmpl.RenderingLayerMaskExt;
                    smr.enabled = true;

                    if (smr.sharedMesh == null || smr.rootBone == null || !smr.enabled)
                        throw new InvalidOperationException("In-place SkinnedMeshRenderer failed readiness check.");

                    actor.ActiveSwappedRenderers.Add(smr);
                    readyCount = 1;
                }
                else
                {
                    container = new GameObject(ModContainerPrefix + actor.Key) { hideFlags = HideFlags.DontSave };
                    container.SetActive(false);
                    container.layer = hostModelParent.gameObject.layer;
                    var containerTf = container.transform;
                    containerTf.SetParent(hostModelParent);
                    containerTf.localPosition = Vector3.zero;
                    containerTf.localRotation = Quaternion.identity;
                    containerTf.localScale = Vector3.one;

                    var skinnedType = Il2CppType.Of<SkinnedMeshRenderer>();
                    for (int i = 0; i < state.Meshes.Count; ++i)
                    {
                        var tmpl = state.Meshes[i];
                        var plan = plannedMeshes[i];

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
                        smr.bones = resolvedBoneArrays[i];
                        smr.localBounds = tmpl.LocalBounds;
                        smr.quality = tmpl.Quality;
                        smr.updateWhenOffscreen = tmpl.UpdateWhenOffscreen;
                        smr.shadowCastingMode = tmpl.ShadowCastingMode;
                        smr.receiveShadows = true;
                        smr.renderingLayerMaskExt = tmpl.RenderingLayerMaskExt;
                        smr.enabled = true;

                        if (smr.sharedMesh == null || smr.rootBone == null || !smr.enabled)
                            throw new InvalidOperationException("Created SkinnedMeshRenderer failed readiness check.");
                        actor.ActiveSwappedRenderers.Add(smr);
                        ++readyCount;
                    }
                }

                if (!EnemyRestorationBruiserBodyPolicy.CanHideOriginalBody(true, state.Meshes.Count, readyCount))
                    throw new InvalidOperationException("New bruiser renderers incomplete before swap.");

                actor.ModContainer = container;
                for (int i = 0; i < createdProxyRoots.Count; ++i)
                    actor.ProxyBoneRoots.Add(createdProxyRoots[i]);
                if (container != null)
                    container.SetActive(true);
                for (int i = 0; i < actor.OriginalRenderers.Count; ++i)
                {
                    var orig = actor.OriginalRenderers[i];
                    if (!orig.SwappedInPlace && orig.Renderer != null && orig.Renderer.Pointer != IntPtr.Zero)
                        orig.Renderer.enabled = false;
                }
                ConfigureAnimatorVisibility(owner, hostAvatar, actor);
                actor.Applied = true;
                LogOnce(actor.Key, state.Spec, state.Spec.ExpectedOriginalAvatarName, "restored",
                    EnemyRestorationBruiserBodyPolicy.FormatRemapSuccessReason(totalCreatedProxies));
            }
            catch (Exception error)
            {
                actor.FailedOrReverted = true;
                actor.Applied = false;
                actor.ModContainer = null;
                RestoreAnimatorVisibility(actor);
                RestoreOriginalRenderers(actor);
                actor.ActiveSwappedRenderers.Clear();
                if (container != null && container.Pointer != IntPtr.Zero)
                {
                    try { container.SetActive(false); } catch { }
                    try { container.transform.SetParent(null); } catch { }
                    try { UObject.Destroy(container); } catch { }
                }
                DestroyProxyRoots(createdProxyRoots);
                actor.ProxyBoneRoots.Clear();
                LogOnce(actor.Key, state.Spec, state.Spec.ExpectedOriginalAvatarName, "fallback",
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
                    if (name.StartsWith(ModContainerPrefix, StringComparison.Ordinal))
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
                var go = current.gameObject;
                if (go == null || !go.activeSelf) continue;
                var ptr = current.Pointer;
                if (ptr == mainWeaponPtr || ptr == offHandPtr || ptr == rightSocketPtr ||
                    ptr == leftSocketPtr || ptr == shieldSocketPtr)
                    continue;
                if (!string.IsNullOrEmpty(current.name) &&
                    current.name.StartsWith(ModContainerPrefix, StringComparison.Ordinal))
                    continue;

                var comps = go.GetComponents(smrType);
                if (comps != null)
                {
                    for (int i = 0; i < comps.Length; ++i)
                    {
                        var smr = comps[i]?.TryCast<SkinnedMeshRenderer>();
                        if (smr != null && smr.Pointer != IntPtr.Zero)
                        {
                            output.Add(new SavedRendererState
                            {
                                Renderer = smr,
                                OriginalEnabled = smr.enabled,
                                OriginalSharedMesh = smr.sharedMesh,
                                OriginalSharedMaterials = smr.sharedMaterials,
                                OriginalRootBone = smr.rootBone,
                                OriginalBones = smr.bones,
                                OriginalLocalBounds = smr.localBounds,
                                OriginalQuality = smr.quality,
                                OriginalUpdateWhenOffscreen = smr.updateWhenOffscreen,
                                OriginalShadowCastingMode = smr.shadowCastingMode,
                                OriginalRenderingLayerMaskExt = smr.renderingLayerMaskExt,
                            });
                        }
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

        private static SavedRendererState FindPrimaryHostRenderer(List<SavedRendererState> candidates)
        {
            if (candidates == null) return null;
            for (int i = 0; i < candidates.Count; ++i)
            {
                var item = candidates[i];
                if (item.Renderer != null && item.Renderer.Pointer != IntPtr.Zero && item.OriginalEnabled)
                    return item;
            }
            return null;
        }

        private static void ConfigureAnimatorVisibility(HumanoidEnemyView owner, HumanoidViewAvatar hostAvatar, TrackedActor actor)
        {
            MoonAnimator moonAnimator = null;
            try
            {
                moonAnimator = hostAvatar?.Animator ?? hostAvatar?.m_animator ?? owner?.CharacterAnimator;
            }
            catch { }

            Animator unityAnimator = null;
            try
            {
                unityAnimator = moonAnimator?.UnityAnimator ?? moonAnimator?.m_unityAnimator;
                if ((unityAnimator == null || unityAnimator.Pointer == IntPtr.Zero) &&
                    hostAvatar?.RigGameObject != null && hostAvatar.RigGameObject.Pointer != IntPtr.Zero)
                {
                    unityAnimator = hostAvatar.RigGameObject.GetComponent(Il2CppType.Of<Animator>())?.TryCast<Animator>();
                }
            }
            catch { }

            if (unityAnimator != null && unityAnimator.Pointer != IntPtr.Zero)
            {
                try
                {
                    actor.UnityAnimator = unityAnimator;
                    actor.OriginalCullingMode = unityAnimator.cullingMode;
                    actor.SavedCullingMode = true;
                    if (unityAnimator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
                        unityAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
                catch { }
            }

            if (moonAnimator != null && moonAnimator.Pointer != IntPtr.Zero)
            {
                try
                {
                    actor.MoonAnimator = moonAnimator;
                    var existing = moonAnimator.RenderersForVisibility;
                    if (actor.ActiveSwappedRenderers.Count > 0 && !VisibilityArrayContainsAll(existing, actor.ActiveSwappedRenderers))
                    {
                        actor.OriginalVisibilityRenderers = existing;
                        actor.SavedVisibilityRenderers = true;
                        moonAnimator.RenderersForVisibility = BuildVisibilityRenderers(existing, actor);
                    }
                    moonAnimator.m_isVisibleCachedFrame = -1;
                    moonAnimator.m_isVisibleCached = true;
                }
                catch { }
            }
        }

        private static bool VisibilityArrayContainsAll(Il2CppReferenceArray<Renderer> existing, List<SkinnedMeshRenderer> required)
        {
            if (existing == null || existing.Length == 0) return false;
            for (int r = 0; r < required.Count; ++r)
            {
                var req = required[r];
                if (req == null || req.Pointer == IntPtr.Zero) continue;
                bool found = false;
                for (int e = 0; e < existing.Length; ++e)
                {
                    var item = existing[e];
                    if (item != null && item.Pointer == req.Pointer)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) return false;
            }
            return true;
        }

        private static Il2CppReferenceArray<Renderer> BuildVisibilityRenderers(Il2CppReferenceArray<Renderer> existing, TrackedActor actor)
        {
            var hiddenPtrs = new HashSet<IntPtr>();
            for (int i = 0; i < actor.OriginalRenderers.Count; ++i)
            {
                var orig = actor.OriginalRenderers[i];
                if (!orig.SwappedInPlace && orig.Renderer != null && orig.Renderer.Pointer != IntPtr.Zero)
                    hiddenPtrs.Add(orig.Renderer.Pointer);
            }

            var list = new List<Renderer>(actor.ActiveSwappedRenderers.Count + (existing?.Length ?? 0));
            var seen = new HashSet<IntPtr>();
            for (int i = 0; i < actor.ActiveSwappedRenderers.Count; ++i)
            {
                var smr = actor.ActiveSwappedRenderers[i];
                if (smr != null && smr.Pointer != IntPtr.Zero && seen.Add(smr.Pointer))
                    list.Add(smr);
            }
            if (existing != null)
            {
                for (int i = 0; i < existing.Length; ++i)
                {
                    var item = existing[i];
                    if (item != null && item.Pointer != IntPtr.Zero &&
                        !hiddenPtrs.Contains(item.Pointer) && seen.Add(item.Pointer))
                        list.Add(item);
                }
            }

            var arr = new Il2CppReferenceArray<Renderer>(list.Count);
            for (int i = 0; i < list.Count; ++i)
                arr[i] = list[i];
            return arr;
        }

        private static void KeepAnimatorUnculled(TrackedActor actor)
        {
            if (actor.SavedCullingMode && actor.UnityAnimator != null && actor.UnityAnimator.Pointer != IntPtr.Zero)
            {
                try
                {
                    if (actor.UnityAnimator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
                        actor.UnityAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
                catch { }
            }
        }

        private static void RestoreAnimatorVisibility(TrackedActor actor)
        {
            if (actor.MoonAnimator != null && actor.MoonAnimator.Pointer != IntPtr.Zero)
            {
                try
                {
                    if (actor.SavedVisibilityRenderers)
                        actor.MoonAnimator.RenderersForVisibility = actor.OriginalVisibilityRenderers;
                    actor.MoonAnimator.m_isVisibleCachedFrame = -1;
                }
                catch { }
            }
            if (actor.SavedCullingMode && actor.UnityAnimator != null && actor.UnityAnimator.Pointer != IntPtr.Zero)
            {
                try { actor.UnityAnimator.cullingMode = actor.OriginalCullingMode; } catch { }
            }
            actor.MoonAnimator = null;
            actor.UnityAnimator = null;
            actor.OriginalVisibilityRenderers = null;
            actor.SavedVisibilityRenderers = false;
            actor.SavedCullingMode = false;
        }

        private static void SanitizeGibSystems(HumanoidEnemyView owner)
        {
            if (owner == null || owner.Pointer == IntPtr.Zero) return;

            var seen = new HashSet<IntPtr>();
            var gibSystems = new List<GibSystem>();
            try
            {
                var direct = owner.GibSystem;
                if (direct != null && direct.Pointer != IntPtr.Zero && seen.Add(direct.Pointer))
                    gibSystems.Add(direct);
            }
            catch { }

            try
            {
                var root = owner.transform;
                if (root != null && root.Pointer != IntPtr.Zero)
                {
                    var gibType = Il2CppType.Of<GibSystem>();
                    var stack = new Stack<Transform>();
                    stack.Push(root);
                    int visited = 0;
                    while (stack.Count > 0 && ++visited <= MaxNodes)
                    {
                        var current = stack.Pop();
                        if (current == null || current.Pointer == IntPtr.Zero) continue;
                        var go = current.gameObject;
                        if (go != null && go.Pointer != IntPtr.Zero)
                        {
                            var comps = go.GetComponents(gibType);
                            if (comps != null)
                            {
                                for (int i = 0; i < comps.Length; ++i)
                                {
                                    var gib = comps[i]?.TryCast<GibSystem>();
                                    if (gib != null && gib.Pointer != IntPtr.Zero && seen.Add(gib.Pointer))
                                        gibSystems.Add(gib);
                                }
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
            }
            catch { }

            for (int i = 0; i < gibSystems.Count; ++i)
            {
                var gib = gibSystems[i];
                if (gib == null || gib.Pointer == IntPtr.Zero) continue;
                try
                {
                    bool hasMeshes = false;
                    var meshes = gib.m_meshes;
                    if (meshes != null && meshes.Pointer != IntPtr.Zero)
                    {
                        for (int m = meshes.Count - 1; m >= 0; --m)
                        {
                            var entry = meshes[m];
                            if (entry == null || entry.Pointer == IntPtr.Zero ||
                                entry.m_skin == null || entry.m_skin.Pointer == IntPtr.Zero)
                            {
                                meshes.RemoveAt(m);
                            }
                        }
                        hasMeshes = meshes.Count > 0;
                    }
                    if (gib.m_Inited || gib.isGibbed || hasMeshes)
                        gib.ResetAndClear();
                }
                catch { }
            }
        }

        private static void KeepNonSwappedOriginalRenderersHidden(TrackedActor actor)
        {
            for (int i = 0; i < actor.OriginalRenderers.Count; ++i)
            {
                var saved = actor.OriginalRenderers[i];
                if (!saved.SwappedInPlace && saved.Renderer != null && saved.Renderer.Pointer != IntPtr.Zero && saved.Renderer.enabled)
                    saved.Renderer.enabled = false;
            }
        }

        private static void RestoreOriginalRenderers(TrackedActor actor)
        {
            for (int i = 0; i < actor.OriginalRenderers.Count; ++i)
            {
                var saved = actor.OriginalRenderers[i];
                if (saved.Renderer == null || saved.Renderer.Pointer == IntPtr.Zero) continue;
                if (saved.SwappedInPlace)
                {
                    try { saved.Renderer.sharedMesh = saved.OriginalSharedMesh; } catch { }
                    try { if (saved.OriginalSharedMaterials != null) saved.Renderer.sharedMaterials = saved.OriginalSharedMaterials; } catch { }
                    try { saved.Renderer.rootBone = saved.OriginalRootBone; } catch { }
                    try { if (saved.OriginalBones != null) saved.Renderer.bones = saved.OriginalBones; } catch { }
                    try { saved.Renderer.localBounds = saved.OriginalLocalBounds; } catch { }
                    try { saved.Renderer.quality = saved.OriginalQuality; } catch { }
                    try { saved.Renderer.updateWhenOffscreen = saved.OriginalUpdateWhenOffscreen; } catch { }
                    try { saved.Renderer.shadowCastingMode = saved.OriginalShadowCastingMode; } catch { }
                    try { saved.Renderer.renderingLayerMaskExt = saved.OriginalRenderingLayerMaskExt; } catch { }
                }
                try { saved.Renderer.enabled = saved.OriginalEnabled; } catch { }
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
            {
                SanitizeGibSystems(actor.Owner);
                RestoreAnimatorVisibility(actor);
                RestoreOriginalRenderers(actor);
            }
            else
            {
                actor.MoonAnimator = null;
                actor.UnityAnimator = null;
                actor.OriginalVisibilityRenderers = null;
                actor.SavedVisibilityRenderers = false;
                actor.SavedCullingMode = false;
            }
            actor.OriginalRenderers.Clear();
            actor.ActiveSwappedRenderers.Clear();
            if (actor.ModContainer != null && actor.ModContainer.Pointer != IntPtr.Zero)
            {
                try { actor.ModContainer.SetActive(false); } catch { }
                try { actor.ModContainer.transform.SetParent(null); } catch { }
                try { UObject.Destroy(actor.ModContainer); } catch { }
            }
            actor.ModContainer = null;
            DestroyProxyRoots(actor.ProxyBoneRoots);
            actor.ProxyBoneRoots.Clear();
        }

        private static void MarkSourceFailed(TargetSourceState state, string reason)
        {
            state.Failed = true;
            state.FailureReason = reason;
            LogOnce(state.Spec.ProfileKey, state.Spec, state.Spec.ExpectedHostAvatarName, "fallback", reason);
        }

        private static void LogOnce(string key, BruiserBodyTargetSpec spec, string avatar, string result, string reason)
        {
            string logKey = key + ":" + result + ":" + reason;
            if (!LoggedResults.Add(logKey)) return;

            string npc = spec != null ? spec.NpcTemplateName + "(" + spec.NpcTemplateGuid + ")" : "unknown";
            string view = spec != null
                ? spec.ExpectedOriginalRootName + "(weapon:" + spec.WeaponGuid + ")"
                : "unknown";
            string costume = spec != null ? spec.ExpectedOriginalMaterialName : "none";

            TrialRepairLog.Write(EnemyRestorationBruiserBodyPolicy.FormatAppearanceLog(
                key, npc, view, avatar, costume, result, reason));
        }
    }
}
