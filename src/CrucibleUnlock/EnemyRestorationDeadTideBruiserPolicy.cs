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

    public static class EnemyRestorationDeadTideBruiserPolicy
    {
        public const string ProfileKey = "dead_tide_bruiser";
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

        public static bool CanHideOriginalBody(bool modRenderersCreated, int expectedCount, int verifiedReadyCount) =>
            modRenderersCreated && expectedCount > 0 && verifiedReadyCount == expectedCount;

        public static bool ShouldRevertInstance(
            bool runtimeEnabled,
            bool configEnabled,
            bool isBoundToEntity,
            IntPtr actorManagerPtr,
            IntPtr currentManagerPtr) =>
            !runtimeEnabled ||
            !configEnabled ||
            !isBoundToEntity ||
            (actorManagerPtr != IntPtr.Zero && actorManagerPtr != currentManagerPtr);

        public static string FormatAppearanceLog(string key, string npc, string view, string avatar, string costume, string result, string reason) =>
            $"[enemy-appearance] key={Sanitize(key, "unknown")}; npc={Sanitize(npc, "unknown")}; view={Sanitize(view, "unknown")}; avatar={Sanitize(avatar, "unavailable")}; costume={Sanitize(costume, "none")}; result={Sanitize(result, "fallback")}; reason={Sanitize(reason, "none")}";

        private static string Sanitize(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            return value.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
