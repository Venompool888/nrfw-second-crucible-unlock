using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    public sealed class BruiserBodyConfig
    {
        public bool RestoreInquisitorBruiserBody { get; set; } = true;
        public bool RestoreDeadTideBruiserBody { get; set; } = false;

        public BruiserBodyConfig Clone() => new BruiserBodyConfig
        {
            RestoreInquisitorBruiserBody = RestoreInquisitorBruiserBody,
            RestoreDeadTideBruiserBody = RestoreDeadTideBruiserBody,
        };
    }

    public sealed class BruiserBodyTargetSpec
    {
        public string ProfileKey { get; }
        public string NpcTemplateName { get; }
        public long NpcTemplateGuid { get; }
        public long WeaponGuid { get; }
        public string ExpectedOriginalRootName { get; }
        public string ExpectedOriginalAvatarName { get; }
        public string ExpectedOriginalMaterialName { get; }
        public long ExpectedOriginalDataGuid { get; }
        public string ExpectedHostAvatarName { get; }

        public BruiserBodyTargetSpec(
            string profileKey,
            string npcTemplateName,
            long npcTemplateGuid,
            long weaponGuid,
            string expectedOriginalRootName,
            string expectedOriginalAvatarName,
            string expectedOriginalMaterialName,
            long expectedOriginalDataGuid,
            string expectedHostAvatarName)
        {
            ProfileKey = profileKey;
            NpcTemplateName = npcTemplateName;
            NpcTemplateGuid = npcTemplateGuid;
            WeaponGuid = weaponGuid;
            ExpectedOriginalRootName = expectedOriginalRootName;
            ExpectedOriginalAvatarName = expectedOriginalAvatarName;
            ExpectedOriginalMaterialName = expectedOriginalMaterialName;
            ExpectedOriginalDataGuid = expectedOriginalDataGuid;
            ExpectedHostAvatarName = expectedHostAvatarName;
        }
    }

    public readonly struct ProxyBoneSpec
    {
        public string Name { get; }
        public string ParentName { get; }
        public bool IsParentHostBone { get; }

        public ProxyBoneSpec(string name, string parentName, bool isParentHostBone)
        {
            Name = name;
            ParentName = parentName;
            IsParentHostBone = isParentHostBone;
        }
    }

    public sealed class SkeletonMappingPlan
    {
        public int RootBoneHostIndex { get; }
        public int DirectMatchCount { get; }
        public int ProxyBoneCount => ProxyBones.Count;
        public IReadOnlyList<ProxyBoneSpec> ProxyBones { get; }

        public SkeletonMappingPlan(int rootBoneHostIndex, int directMatchCount, IReadOnlyList<ProxyBoneSpec> proxyBones)
        {
            RootBoneHostIndex = rootBoneHostIndex;
            DirectMatchCount = directMatchCount;
            ProxyBones = proxyBones;
        }
    }

    public static class EnemyRestorationBruiserBodyPolicy
    {
        public const string InquisitorBruiserKey = "inquisitor_bruiser";
        public const int MaxProxyBones = 64;
        public const int MaxParentChainDepth = 16;
        private const string InstanceSuffix = " (Instance)";

        public static readonly BruiserBodyTargetSpec[] Targets =
        {
            new BruiserBodyTargetSpec(
                profileKey: InquisitorBruiserKey,
                npcTemplateName: "npcRisenBruiserGoliathGreatHammer",
                npcTemplateGuid: 1476551916947896192L,
                weaponGuid: 763926395979578557L,
                expectedOriginalRootName: "bruiserInquisitorVariantViewBase",
                expectedOriginalAvatarName: "inquisitorBruiserAvatar",
                expectedOriginalMaterialName: "inquisitorBruiser_Material",
                expectedOriginalDataGuid: 3061048807940046743L,
                expectedHostAvatarName: "bruiserAvatar"),
        };

        private static readonly Dictionary<string, BruiserBodyTargetSpec> TargetMap = BuildMap();

        private static Dictionary<string, BruiserBodyTargetSpec> BuildMap()
        {
            var map = new Dictionary<string, BruiserBodyTargetSpec>(Targets.Length, StringComparer.Ordinal);
            for (int i = 0; i < Targets.Length; ++i)
                map.Add(Targets[i].ProfileKey, Targets[i]);
            return map;
        }

        public static bool IsConfigEnabled(string profileKey, BruiserBodyConfig config)
        {
            if (config == null || string.IsNullOrWhiteSpace(profileKey)) return false;
            return profileKey switch
            {
                InquisitorBruiserKey => config.RestoreInquisitorBruiserBody,
                _ => false,
            };
        }

        public static bool TryGetTargetSpec(string profileKey, BruiserBodyConfig config,
            out BruiserBodyTargetSpec spec, out string skipReason)
        {
            spec = null;
            skipReason = null;
            if (string.IsNullOrWhiteSpace(profileKey) || !TargetMap.TryGetValue(profileKey, out var found))
                return false;
            spec = found;
            if (!IsConfigEnabled(profileKey, config))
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
            BruiserBodyTargetSpec spec,
            string rootName,
            bool hasHumanoidView,
            long quantumAssetGuid,
            string avatarName,
            IReadOnlyList<string> materialNames,
            int enabledSkinnedMeshCount,
            out string reason)
        {
            reason = null;
            if (spec == null)
            {
                reason = "target_spec_null";
                return false;
            }
            if (!string.Equals(rootName, spec.ExpectedOriginalRootName, StringComparison.Ordinal))
            {
                reason = "unexpected_rig_root:" + (rootName ?? "null");
                return false;
            }
            if (!hasHumanoidView)
            {
                reason = "missing_humanoid_view_on_rig";
                return false;
            }
            if (quantumAssetGuid != 0 && quantumAssetGuid != spec.ExpectedOriginalDataGuid)
            {
                reason = "wrong_quantum_asset_guid:" + quantumAssetGuid;
                return false;
            }
            if (!string.Equals(avatarName, spec.ExpectedOriginalAvatarName, StringComparison.Ordinal))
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
                        spec.ExpectedOriginalMaterialName, StringComparison.Ordinal))
                    {
                        materialMatched = true;
                        break;
                    }
                }
            }
            if (!materialMatched)
            {
                reason = "missing_expected_material:" + spec.ExpectedOriginalMaterialName;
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
            out SkeletonMappingPlan plan,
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
            var proxyBones = new List<ProxyBoneSpec>();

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
                    proxyBones.Add(new ProxyBoneSpec(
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

            plan = new SkeletonMappingPlan(rootBoneIndex, directCount, proxyBones);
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
            $"[enemy-appearance] key={SanitizeLogField(key, "unknown")}; npc={SanitizeLogField(npc, "unknown")}; view={SanitizeLogField(view, "unknown")}; avatar={SanitizeLogField(avatar, "unavailable")}; costume={SanitizeLogField(costume, "none")}; result={SanitizeLogField(result, "fallback")}; reason={SanitizeLogField(reason, "none")}";

        private static string SanitizeLogField(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            return value.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
