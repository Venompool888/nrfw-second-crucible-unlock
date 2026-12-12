using System;
using System.Collections.Generic;

namespace SandboxTools
{
    public enum CandidateKind
    {
        Humanoid = 0,
        Generic = 1,
    }

    public enum CandidateBatch
    {
        Batch1A = 0,
        Batch1B = 1,
        FirstExotic = 2,
    }

    public sealed class CandidateCostumeRequirement
    {
        public string PrefabName { get; }
        public string AvatarName { get; }
        public string Summary { get; }
        public int? ExpectedVariation { get; }
        public string[] ExpectedWearablePrefixes { get; }
        public string[] ForbiddenSubAvatarNames { get; }

        public CandidateCostumeRequirement(
            string prefabName,
            string avatarName,
            string summary,
            int? expectedVariation,
            string[] expectedWearablePrefixes = null,
            string[] forbiddenSubAvatarNames = null)
        {
            PrefabName = prefabName ?? "";
            AvatarName = avatarName ?? "";
            Summary = summary ?? "";
            ExpectedVariation = expectedVariation;
            ExpectedWearablePrefixes = expectedWearablePrefixes ?? Array.Empty<string>();
            ForbiddenSubAvatarNames = forbiddenSubAvatarNames ?? Array.Empty<string>();
        }
    }

    public sealed class CandidateSpec
    {
        public string Key { get; }
        public string DisplayName { get; }
        public string NpcAssetName { get; }
        public CandidateBatch Batch { get; }
        public CandidateKind Kind { get; }
        public long NpcGuid { get; }
        public long EntityGuid { get; }
        public long ControllerGuid { get; }
        public long MainWeaponGuid { get; }
        public long OffhandWeaponGuid { get; }
        public long ExpectedViewGuid { get; }
        public int ExpectedMinControllerActions { get; }
        public long[] ExpectedRequiredActionGuids { get; }
        public long[] IsolatedForbiddenNpcGuids { get; }
        public bool IsModRebuilt { get; }
        public bool RequiresSoloPassBeforeEncounter { get; }
        public CandidateCostumeRequirement Costume { get; }

        public CandidateSpec(
            string key,
            string displayName,
            string npcAssetName,
            CandidateBatch batch,
            CandidateKind kind,
            long npcGuid,
            long entityGuid,
            long controllerGuid,
            long mainWeaponGuid,
            long offhandWeaponGuid,
            long expectedViewGuid,
            int expectedMinControllerActions,
            CandidateCostumeRequirement costume,
            long[] expectedRequiredActionGuids = null,
            long[] isolatedForbiddenNpcGuids = null,
            bool isModRebuilt = false,
            bool requiresSoloPassBeforeEncounter = true)
        {
            Key = key ?? "";
            DisplayName = displayName ?? "";
            NpcAssetName = npcAssetName ?? "";
            Batch = batch;
            Kind = kind;
            NpcGuid = npcGuid;
            EntityGuid = entityGuid;
            ControllerGuid = controllerGuid;
            MainWeaponGuid = mainWeaponGuid;
            OffhandWeaponGuid = offhandWeaponGuid;
            ExpectedViewGuid = expectedViewGuid;
            ExpectedMinControllerActions = expectedMinControllerActions;
            Costume = costume ?? throw new ArgumentNullException(nameof(costume));
            ExpectedRequiredActionGuids = expectedRequiredActionGuids ?? Array.Empty<long>();
            IsolatedForbiddenNpcGuids = isolatedForbiddenNpcGuids ?? Array.Empty<long>();
            IsModRebuilt = isModRebuilt;
            RequiresSoloPassBeforeEncounter = requiresSoloPassBeforeEncounter;
        }
    }

    /// <summary>
    /// Independent registry for unreleased/unused enemy candidates in the excavation sandbox.
    /// Strictly isolated from research/enemy-restoration/bindings.json (14 trial bindings)
    /// and research/third-trial/rooms.json (7 rooms / 81 spawn points).
    /// </summary>
    public static class CandidateRegistry
    {
        public const long HumanoidDataEntityGuid = 1508770382251668049L;
        public const string CandidateStateAppDomainKey = "NRFW.SandboxTools.CandidateState";

        // Confirmed stripped/missing GUIDs from Steam build 22928553 QDB audit (never fabricate or substitute).
        public static readonly long[] KnownStrippedGuids =
        {
            64114430064722272L,    // spiderBatScreamAttackData MinionToSpawn
            554568190610494349L,   // spiderBatScreamAttackData ActionToPlayOnSpawn
            4463375776384680325L,  // isolaSacra blacklist stripped placeholder
            4245833712652552824L,  // isolaSacra blacklist stripped placeholder
            936029276717033294L,   // deadTideBruiserCrabSpawnData MinionToSpawn
            1171047213681603186L,  // tideLurkerData
            2082453292890251050L,  // batParasiteData
            1923889656250661681L,  // tideLurkerSpawnActionData
            3269209190375729029L,  // tideLurkerBiteAttackData
            1803762274412812276L,  // tideLurkerPinchAttackData
            3118347052105901368L,  // batParasiteTurnRight180Data
            2666538531608622684L,  // batParasiteTurnLeft180Data
            2104464830541763855L,  // batParasiteTurnRight90Data
            1272262756171411988L,  // batParasiteTurnLeft90Data
            832125499977927697L,   // PlaguedTurkey stripped entity
        };

        private static readonly HashSet<long> StrippedGuidSet = new HashSet<long>(KnownStrippedGuids);

        public static readonly CandidateSpec[] Candidates =
        {
            // Batch 1A: Bandit Axe+Shield & Spear+GreatShield
            new CandidateSpec(
                key: "bandit_axe_a",
                displayName: "斧盾强盗（首批 A）",
                npcAssetName: "npcBanditAxeFighterA_DONOTUSE",
                batch: CandidateBatch.Batch1A,
                kind: CandidateKind.Humanoid,
                npcGuid: 4378622706775177073L,
                entityGuid: HumanoidDataEntityGuid,
                controllerGuid: 4320902698989052374L,
                mainWeaponGuid: 1183986083754268057L,    // risenAxeData
                offhandWeaponGuid: 3795009997452316957L, // enemySmallShieldData
                expectedViewGuid: 0L,
                expectedMinControllerActions: 1,
                costume: new CandidateCostumeRequirement(
                    prefabName: "humanoidEnemyViewBase",
                    avatarName: "HumanoidViewAvatar",
                    summary: "heroMaleRanger{BodyArmor,Gloves,Pants}(var=-1)",
                    expectedVariation: -1,
                    expectedWearablePrefixes: new[]
                    {
                        "heroMaleRangerBodyArmor",
                        "heroMaleRangerGloves",
                        "heroMaleRangerPants",
                    })),

            new CandidateSpec(
                key: "bandit_spear_a",
                displayName: "矛盾强盗（首批 A）",
                npcAssetName: "npcBanditSpearFighterA_DONOTUSE",
                batch: CandidateBatch.Batch1A,
                kind: CandidateKind.Humanoid,
                npcGuid: 545474626576239288L,
                entityGuid: HumanoidDataEntityGuid,
                controllerGuid: 108633074825124352L,
                mainWeaponGuid: 1074409801723657830L,    // risenSpearData
                offhandWeaponGuid: 955127813046693783L,  // risenGreatShieldData
                expectedViewGuid: 0L,
                expectedMinControllerActions: 1,
                costume: new CandidateCostumeRequirement(
                    prefabName: "humanoidEnemyViewBaseArmoredVariant",
                    avatarName: "HumanoidViewAvatar",
                    summary: "heroMaleRecklessTallbear{BodyArmor,Gloves,Helmet,Pants}(var=1)",
                    expectedVariation: 1,
                    expectedWearablePrefixes: new[]
                    {
                        "heroMaleRecklessTallbearBodyArmor",
                        "heroMaleRecklessTallbearGloves",
                        "heroMaleRecklessTallbearHelmet",
                        "heroMaleRecklessTallbearPants",
                    })),

            // Batch 1B: Bandit Bow & Humanoid Katana
            new CandidateSpec(
                key: "bandit_bow",
                displayName: "强盗弓手（首批 B）",
                npcAssetName: "npcBanditBow_DONOTUSE",
                batch: CandidateBatch.Batch1B,
                kind: CandidateKind.Humanoid,
                npcGuid: 3216831252264162284L,
                entityGuid: HumanoidDataEntityGuid,
                controllerGuid: 4090507395203687513L,
                mainWeaponGuid: 22204043429783986L,      // enemyBowData
                offhandWeaponGuid: 0L,
                expectedViewGuid: 0L,
                expectedMinControllerActions: 1,
                costume: new CandidateCostumeRequirement(
                    prefabName: "humanoidEnemyViewBase",
                    avatarName: "HumanoidViewAvatar",
                    summary: "heroMaleWretchedArcher{BodyArmor,Gloves,Helmet,Pants}(var=-1)",
                    expectedVariation: -1,
                    expectedWearablePrefixes: new[]
                    {
                        "heroMaleWretchedArcherBodyArmor",
                        "heroMaleWretchedArcherGloves",
                        "heroMaleWretchedArcherHelmet",
                        "heroMaleWretchedArcherPants",
                    })),

            new CandidateSpec(
                key: "humanoid_katana_a",
                displayName: "太刀测试兵（首批 B）",
                npcAssetName: "npcHumanoidKatanaFighterA_DONOTUSE",
                batch: CandidateBatch.Batch1B,
                kind: CandidateKind.Humanoid,
                npcGuid: 4272911250869278791L,
                entityGuid: HumanoidDataEntityGuid,
                controllerGuid: 493231237874996514L,
                mainWeaponGuid: 1147381463084042673L,    // enemyKatanaData
                offhandWeaponGuid: 0L,
                expectedViewGuid: 0L,
                expectedMinControllerActions: 1,
                costume: new CandidateCostumeRequirement(
                    prefabName: "humanoidEnemyViewBase",
                    avatarName: "HumanoidViewAvatar",
                    summary: "heroMaleRisenThief{BodyArmor,Pants,Helmet,Gloves}(var=-1)",
                    expectedVariation: -1,
                    expectedWearablePrefixes: new[]
                    {
                        "heroMaleRisenThiefBodyArmor",
                        "heroMaleRisenThiefPants",
                        "heroMaleRisenThiefHelmet",
                        "heroMaleRisenThiefGloves",
                    })),
        };

        public static bool IsKnownStrippedGuid(long guid) => guid != 0 && StrippedGuidSet.Contains(guid);

        public static bool TryGetByKey(string key, out CandidateSpec spec)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                string trimmed = key.Trim();
                for (int i = 0; i < Candidates.Length; i++)
                {
                    if (string.Equals(Candidates[i].Key, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        spec = Candidates[i];
                        return true;
                    }
                }
            }
            spec = null;
            return false;
        }

        public static bool TryGetByNpcGuid(long npcGuid, out CandidateSpec spec)
        {
            if (npcGuid > 0)
            {
                for (int i = 0; i < Candidates.Length; i++)
                {
                    if (Candidates[i].NpcGuid == npcGuid)
                    {
                        spec = Candidates[i];
                        return true;
                    }
                }
            }
            spec = null;
            return false;
        }

        public static bool ValidateRegistry(IReadOnlyList<CandidateSpec> specs, out string error)
        {
            if (specs == null || specs.Count == 0)
            {
                error = "candidate-registry-empty";
                return false;
            }

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var npcGuids = new HashSet<long>();
            for (int i = 0; i < specs.Count; i++)
            {
                CandidateSpec s = specs[i];
                if (s == null || string.IsNullOrWhiteSpace(s.Key) || string.IsNullOrWhiteSpace(s.NpcAssetName))
                {
                    error = "invalid-candidate-key-at-" + i;
                    return false;
                }
                if (!keys.Add(s.Key))
                {
                    error = "duplicate-candidate-key:" + s.Key;
                    return false;
                }
                if (s.NpcGuid <= 0 || s.EntityGuid <= 0 || s.ControllerGuid <= 0)
                {
                    error = "invalid-core-guid:" + s.Key;
                    return false;
                }
                if (!npcGuids.Add(s.NpcGuid))
                {
                    error = "duplicate-candidate-npc-guid:" + s.NpcGuid;
                    return false;
                }
                if (IsKnownStrippedGuid(s.NpcGuid) || IsKnownStrippedGuid(s.EntityGuid) || IsKnownStrippedGuid(s.ControllerGuid))
                {
                    error = "stripped-core-guid:" + s.Key;
                    return false;
                }
                if (s.Kind == CandidateKind.Humanoid && s.MainWeaponGuid <= 0)
                {
                    error = "humanoid-missing-main-weapon:" + s.Key;
                    return false;
                }
                if (s.Kind == CandidateKind.Generic && (s.MainWeaponGuid != 0 || s.OffhandWeaponGuid != 0))
                {
                    error = "generic-cannot-configure-weapons:" + s.Key;
                    return false;
                }
                if (s.Costume == null || string.IsNullOrWhiteSpace(s.Costume.PrefabName) || string.IsNullOrWhiteSpace(s.Costume.AvatarName))
                {
                    error = "missing-costume-spec:" + s.Key;
                    return false;
                }
                for (int f = 0; f < s.IsolatedForbiddenNpcGuids.Length; f++)
                {
                    if (s.IsolatedForbiddenNpcGuids[f] == s.NpcGuid)
                    {
                        error = "self-in-forbidden-isolation-list:" + s.Key;
                        return false;
                    }
                }
            }

            error = "ok";
            return true;
        }
    }
}
