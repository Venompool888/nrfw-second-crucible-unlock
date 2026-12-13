using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    public sealed class DeadTideBruiserBodyConfig
    {
        public bool RestoreDeadTideBruiserBody { get; set; } = true;

        public DeadTideBruiserBodyConfig Clone() => new DeadTideBruiserBodyConfig
        {
            RestoreDeadTideBruiserBody = RestoreDeadTideBruiserBody,
        };
    }

    public readonly struct DeadTideProxyBoneSpec
    {
        public string Name { get; }
        public string ParentName { get; }
        public bool IsParentHostBone { get; }

        public DeadTideProxyBoneSpec(string name, string parentName, bool isParentHostBone)
        {
            Name = name;
            ParentName = parentName;
            IsParentHostBone = isParentHostBone;
        }
    }

    public sealed class DeadTideSkeletonMappingPlan
    {
        public int RootBoneHostIndex { get; }
        public int DirectMatchCount { get; }
        public int ProxyBoneCount => ProxyBones.Count;
        public IReadOnlyList<DeadTideProxyBoneSpec> ProxyBones { get; }

        public DeadTideSkeletonMappingPlan(int rootBoneHostIndex, int directMatchCount, IReadOnlyList<DeadTideProxyBoneSpec> proxyBones)
        {
            RootBoneHostIndex = rootBoneHostIndex;
            DirectMatchCount = directMatchCount;
            ProxyBones = proxyBones;
        }
    }

    public static class EnemyRestorationDeadTideBruiserPolicy
    {
        public const string ProfileKey = "dead_tide_bruiser";
        public const int MaxProxyBones = 64;
        public const int MaxParentChainDepth = 16;
        public const string NpcTemplateName = "npcRisenBruiserMaulerGreatAxeA";
        public const long NpcTemplateGuid = 231941218437941599L;
        public const long WeaponGuid = 1270271798566006226L;
        public const string ExpectedOriginalRootName = "bruiserDeadTideVariantBase";
        public const string ExpectedOriginalAvatarName = "fishermanBruiserAvatar";
        public const string ExpectedOriginalMaterialName = "fishermanBruiser_Material";
        public const long ExpectedOriginalDataGuid = 1186962478952322393L;
        public const string ExpectedHostAvatarName = "heavyBruiserBanditAvatar";
        private const string InstanceSuffix = " (Instance)";

        public static bool IsTargetProfile(string profileKey, DeadTideBruiserBodyConfig config, out string skipReason)
        {
            skipReason = null;
            if (!string.Equals(profileKey, ProfileKey, StringComparison.Ordinal))
                return false;
            if (config == null || !config.RestoreDeadTideBruiserBody)
                skipReason = "disabled_by_config";
            return true;
        }

        public static string StripMaterialInstanceSuffix(string materialName)
        {
            if (string.IsNullOrWhiteSpace(materialName)) return string.Empty;
            string trimmed = materialName.Trim();
            if (trimmed.EndsWith(InstanceSuffix, StringComparison.Ordinal))
                return trimmed.Substring(0, trimmed.Length - InstanceSuffix.Length);
            return trimmed;
        }

        public static bool ValidateExtractedRigMetadata(
            string rootName,
            bool hasHumanoidView,
            long quantumAssetGuid,
            string avatarName,
            IReadOnlyList<string> materialNames,
            int enabledSkinnedMeshCount,
            out string reason)
        {
            reason = null;
            if (!string.Equals(rootName, ExpectedOriginalRootName, StringComparison.Ordinal))
            {
                reason = "unexpected_rig_root:" + (rootName ?? "null");
                return false;
            }
            if (!hasHumanoidView)
            {
                reason = "missing_humanoid_view_on_rig";
                return false;
            }
            if (quantumAssetGuid != 0 && quantumAssetGuid != ExpectedOriginalDataGuid)
            {
                reason = "wrong_quantum_asset_guid:" + quantumAssetGuid;
                return false;
            }
            if (!string.Equals(avatarName, ExpectedOriginalAvatarName, StringComparison.Ordinal))
            {
                reason = "unexpected_avatar:" + (avatarName ?? "null");
                return false;
            }
            if (enabledSkinnedMeshCount <= 0)
            {
                reason = "no_enabled_skinned_meshes";
                return false;
            }
            bool materialMatched = false;
            if (materialNames != null)
            {
                for (int i = 0; i < materialNames.Count; ++i)
                {
                    if (string.Equals(StripMaterialInstanceSuffix(materialNames[i]),
                        ExpectedOriginalMaterialName, StringComparison.Ordinal))
                    {
                        materialMatched = true;
                        break;
                    }
                }
            }
            if (!materialMatched)
            {
                reason = "missing_expected_material:" + ExpectedOriginalMaterialName;
                return false;
            }
            return true;
        }

        public static bool TryMapSkeletonBones(
            IReadOnlyDictionary<string, int> hostBones,
            string rootBoneName,
            IReadOnlyList<string> boneNames,
            out int rootBoneIndex,
            out int[] mappedIndices,
            out string missingBone)
        {
            rootBoneIndex = -1;
            mappedIndices = null;
            missingBone = null;

            if (hostBones == null || hostBones.Count == 0)
            {
                missingBone = "host_skeleton_empty";
                return false;
            }
            if (string.IsNullOrWhiteSpace(rootBoneName) || !hostBones.TryGetValue(rootBoneName, out rootBoneIndex))
            {
                missingBone = "rootBone:" + (string.IsNullOrWhiteSpace(rootBoneName) ? "<empty>" : rootBoneName);
                return false;
            }
            if (boneNames == null || boneNames.Count == 0)
            {
                missingBone = "bones_empty";
                return false;
            }

            var indices = new int[boneNames.Count];
            for (int i = 0; i < boneNames.Count; ++i)
            {
                string name = boneNames[i];
                if (string.IsNullOrWhiteSpace(name) || !hostBones.TryGetValue(name, out int mapped))
                {
                    missingBone = string.IsNullOrWhiteSpace(name) ? "<empty>" : name;
                    return false;
                }
                indices[i] = mapped;
            }
            mappedIndices = indices;
            return true;
        }

        public static bool TryPlanSkeletonMapping(
            IReadOnlyDictionary<string, int> hostBones,
            string rootBoneName,
            IReadOnlyList<string> boneNames,
            IReadOnlyDictionary<string, string> sourceBoneParents,
            out DeadTideSkeletonMappingPlan plan,
            out string failureReason)
        {
            plan = null;
            failureReason = null;

            if (hostBones == null || hostBones.Count == 0)
            {
                failureReason = "host_skeleton_empty";
                return false;
            }
            if (string.IsNullOrWhiteSpace(rootBoneName) || !hostBones.TryGetValue(rootBoneName, out int rootBoneIndex))
            {
                failureReason = "rootBone:" + (string.IsNullOrWhiteSpace(rootBoneName) ? "<empty>" : rootBoneName);
                return false;
            }
            if (boneNames == null || boneNames.Count == 0)
            {
                failureReason = "bones_empty";
                return false;
            }

            int directCount = 0;
            var plannedNames = new HashSet<string>(StringComparer.Ordinal);
            var proxyBones = new List<DeadTideProxyBoneSpec>();

            for (int i = 0; i < boneNames.Count; ++i)
            {
                string name = boneNames[i];
                if (string.IsNullOrWhiteSpace(name))
                {
                    failureReason = "<empty>";
                    return false;
                }
                if (hostBones.ContainsKey(name))
                {
                    ++directCount;
                    continue;
                }
                if (plannedNames.Contains(name))
                    continue;
                if (sourceBoneParents == null)
                {
                    failureReason = name;
                    return false;
                }

                var chain = new List<(string Name, string ParentName)>();
                var visited = new HashSet<string>(StringComparer.Ordinal);
                string cur = name;
                bool anchored = false;
                while (chain.Count < MaxParentChainDepth)
                {
                    if (!visited.Add(cur)) break;
                    if (!sourceBoneParents.TryGetValue(cur, out string parentName) ||
                        string.IsNullOrWhiteSpace(parentName))
                        break;

                    chain.Add((cur, parentName));
                    if (hostBones.ContainsKey(parentName) || plannedNames.Contains(parentName))
                    {
                        anchored = true;
                        break;
                    }
                    cur = parentName;
                }

                if (!anchored)
                {
                    failureReason = name;
                    return false;
                }

                for (int c = chain.Count - 1; c >= 0; --c)
                {
                    var link = chain[c];
                    if (!plannedNames.Add(link.Name)) continue;
                    proxyBones.Add(new DeadTideProxyBoneSpec(
                        link.Name, link.ParentName, hostBones.ContainsKey(link.ParentName)));
                }
            }

            if (directCount * 2 < boneNames.Count)
            {
                failureReason = $"skeleton_direct_match_too_low:{directCount}/{boneNames.Count}";
                return false;
            }
            if (proxyBones.Count > MaxProxyBones)
            {
                failureReason = $"proxy_bone_limit_exceeded:{proxyBones.Count}";
                return false;
            }

            plan = new DeadTideSkeletonMappingPlan(rootBoneIndex, directCount, proxyBones);
            return true;
        }

        public static string FormatRemapSuccessReason(int proxyBoneCount) =>
            proxyBoneCount > 0 ? $"rig_remapped_ok(proxy={proxyBoneCount})" : "rig_remapped_ok";

        public static bool CanHideOriginalBody(bool modRenderersCreated, int expectedCount, int verifiedReadyCount) =>
            modRenderersCreated && expectedCount > 0 && verifiedReadyCount == expectedCount;

        public static bool ShouldRevertInstance(
            bool runtimeEnabled,
            bool configEnabled,
            bool isBoundToEntity,
            bool isOwnerActiveInHierarchy,
            IntPtr actorManagerPtr,
            IntPtr currentManagerPtr) =>
            !runtimeEnabled ||
            !configEnabled ||
            (!isBoundToEntity && !isOwnerActiveInHierarchy) ||
            (actorManagerPtr != IntPtr.Zero && actorManagerPtr != currentManagerPtr);

        public static bool ShouldRevertInstance(
            bool runtimeEnabled,
            bool configEnabled,
            bool isBoundToEntity,
            IntPtr actorManagerPtr,
            IntPtr currentManagerPtr) =>
            ShouldRevertInstance(runtimeEnabled, configEnabled, isBoundToEntity, false, actorManagerPtr, currentManagerPtr);

        public static string FormatAppearanceLog(string key, string npc, string view, string avatar, string costume, string result, string reason) =>
            $"[enemy-appearance] key={Sanitize(key, "unknown")}; npc={Sanitize(npc, "unknown")}; view={Sanitize(view, "unknown")}; avatar={Sanitize(avatar, "unavailable")}; costume={Sanitize(costume, "none")}; result={Sanitize(result, "fallback")}; reason={Sanitize(reason, "none")}";

        private static string Sanitize(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            return value.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
