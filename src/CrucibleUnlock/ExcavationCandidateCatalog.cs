using System;
using System.Collections.Generic;
using System.Globalization;

namespace CrucibleUnlock
{
    public enum CandidateBatchKind
    {
        Batch2Humanoid = 1,
        Experimental = 2,
        ModRebuilt = 3,
    }

    public enum CandidateSafetyDisposition
    {
        SafePlayable = 1,
        GatedRequiresRuntimeActionCheck = 2,
        SafeWithPrivateActionFilter = 3,
        ModRebuiltIsolated = 4,
    }

    public sealed class ExcavationCandidateConfig
    {
        public bool Enabled { get; set; } = false;

        public ExcavationCandidateConfig Clone() => new ExcavationCandidateConfig
        {
            Enabled = Enabled,
        };
    }

    public sealed class ExcavationCandidateSpec
    {
        public string Key { get; }
        public string AssetName { get; }
        public string DisplayLabel { get; }
        public CandidateBatchKind Batch { get; }
        public CandidateSafetyDisposition Disposition { get; }
        public bool IsGeneric { get; }
        public long NpcTemplateGuid { get; }
        public long PrivateNpcGuid { get; }
        public long PrivateControllerGuid { get; }
        public long EntityGuid { get; }
        public long ControllerGuid { get; }
        public long MainWeaponGuid { get; }
        public long OffhandWeaponGuid { get; }
        public string ViewPrefab { get; }
        public string CostumeSummary { get; }
        public bool InIsolaSacraBlacklist { get; }
        public bool SharedControllerWithActiveNpc { get; }
        public long[] FilteredActionGuids { get; }
        public long[] RequiredSubAssetGuids { get; }
        public string[] ForbiddenAvatarNodes { get; }
        public string SourceTag { get; }
        public string Notes { get; }

        public ExcavationCandidateSpec(
            string key,
            string assetName,
            string displayLabel,
            CandidateBatchKind batch,
            CandidateSafetyDisposition disposition,
            bool isGeneric,
            long npcTemplateGuid,
            long privateNpcGuid,
            long privateControllerGuid,
            long entityGuid,
            long controllerGuid,
            long mainWeaponGuid,
            long offhandWeaponGuid,
            string viewPrefab,
            string costumeSummary,
            bool inIsolaSacraBlacklist,
            bool sharedControllerWithActiveNpc,
            long[] filteredActionGuids,
            long[] requiredSubAssetGuids,
            string[] forbiddenAvatarNodes,
            string sourceTag,
            string notes)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            AssetName = assetName ?? throw new ArgumentNullException(nameof(assetName));
            DisplayLabel = displayLabel ?? throw new ArgumentNullException(nameof(displayLabel));
            Batch = batch;
            Disposition = disposition;
            IsGeneric = isGeneric;
            NpcTemplateGuid = npcTemplateGuid;
            PrivateNpcGuid = privateNpcGuid;
            PrivateControllerGuid = privateControllerGuid;
            EntityGuid = entityGuid;
            ControllerGuid = controllerGuid;
            MainWeaponGuid = mainWeaponGuid;
            OffhandWeaponGuid = offhandWeaponGuid;
            ViewPrefab = viewPrefab ?? "";
            CostumeSummary = costumeSummary ?? "";
            InIsolaSacraBlacklist = inIsolaSacraBlacklist;
            SharedControllerWithActiveNpc = sharedControllerWithActiveNpc;
            FilteredActionGuids = filteredActionGuids ?? Array.Empty<long>();
            RequiredSubAssetGuids = requiredSubAssetGuids ?? Array.Empty<long>();
            ForbiddenAvatarNodes = forbiddenAvatarNodes ?? Array.Empty<string>();
            SourceTag = sourceTag ?? "";
            Notes = notes ?? "";
        }

        public string PrivateNpcPath => "crucible-expansion/candidates/" + Key + "/npc";
        public string PrivateControllerPath => "crucible-expansion/candidates/" + Key + "/controller";
    }

    public sealed class MissingPrototypeGapRecord
    {
        public string Key { get; }
        public string AssetName { get; }
        public string DisplayName { get; }
        public long StrippedEntityGuid { get; }
        public string RemainingViewPrefab { get; }
        public string RemainingAvatar { get; }
        public long[] StrippedActionGuids { get; }
        public string[] MissingComponents { get; }
        public string[] ForbiddenProxySubstitutes { get; }
        public string BlockReason { get; }

        public MissingPrototypeGapRecord(
            string key,
            string assetName,
            string displayName,
            long strippedEntityGuid,
            string remainingViewPrefab,
            string remainingAvatar,
            long[] strippedActionGuids,
            string[] missingComponents,
            string[] forbiddenProxySubstitutes,
            string blockReason)
        {
            Key = key;
            AssetName = assetName;
            DisplayName = displayName;
            StrippedEntityGuid = strippedEntityGuid;
            RemainingViewPrefab = remainingViewPrefab;
            RemainingAvatar = remainingAvatar;
            StrippedActionGuids = strippedActionGuids ?? Array.Empty<long>();
            MissingComponents = missingComponents ?? Array.Empty<string>();
            ForbiddenProxySubstitutes = forbiddenProxySubstitutes ?? Array.Empty<string>();
            BlockReason = blockReason;
        }

        public bool CanRegisterOrSpawn => false;
    }

    public sealed class StandaloneActionStudyRecord
    {
        public string ActionName { get; }
        public long ActionGuid { get; }
        public string TargetNpcName { get; }
        public long TargetNpcGuid { get; }
        public long TargetControllerGuid { get; }
        public string ViewPrefab { get; }
        public string ClipName { get; }
        public long ClipPathId { get; }
        public float DurationSeconds { get; }
        public int BoneTrackCount { get; }
        public bool IsUsableStandalone { get; }
        public string Limitations { get; }

        public StandaloneActionStudyRecord(
            string actionName,
            long actionGuid,
            string targetNpcName,
            long targetNpcGuid,
            long targetControllerGuid,
            string viewPrefab,
            string clipName,
            long clipPathId,
            float durationSeconds,
            int boneTrackCount,
            bool isUsableStandalone,
            string limitations)
        {
            ActionName = actionName;
            ActionGuid = actionGuid;
            TargetNpcName = targetNpcName;
            TargetNpcGuid = targetNpcGuid;
            TargetControllerGuid = targetControllerGuid;
            ViewPrefab = viewPrefab;
            ClipName = clipName;
            ClipPathId = clipPathId;
            DurationSeconds = durationSeconds;
            BoneTrackCount = boneTrackCount;
            IsUsableStandalone = isUsableStandalone;
            Limitations = limitations;
        }
    }

    public readonly struct CandidateSessionGate
    {
        public bool IsConfirmedReadyOffline { get; }
        public bool IsVerifiedFrame { get; }
        public int PlayerConnectedCount { get; }
        public long SessionToken { get; }

        public CandidateSessionGate(bool isConfirmedReadyOffline, bool isVerifiedFrame, int playerConnectedCount, long sessionToken)
        {
            IsConfirmedReadyOffline = isConfirmedReadyOffline;
            IsVerifiedFrame = isVerifiedFrame;
            PlayerConnectedCount = playerConnectedCount;
            SessionToken = sessionToken;
        }

        public bool AllowsWrite(out string reason)
        {
            if (!IsConfirmedReadyOffline) { reason = "excavation-mode-not-confirmed-ready"; return false; }
            if (!IsVerifiedFrame) { reason = "unverified-frame"; return false; }
            if (PlayerConnectedCount > 1) { reason = "multiplayer-blocked"; return false; }
            if (SessionToken == 0L) { reason = "missing-session-token"; return false; }
            reason = "ok";
            return true;
        }
    }

    public sealed class CandidateRuntimeSessionState
    {
        public IntPtr LastGamePtr { get; private set; }
        public IntPtr LastStoragePtr { get; private set; }
        public long SessionGeneration { get; private set; }
        public HashSet<IntPtr> VerifiedStorages { get; } = new HashSet<IntPtr>();
        public HashSet<IntPtr> FailedStorages { get; } = new HashSet<IntPtr>();
        public HashSet<string> RegisteredKeys { get; } = new HashSet<string>(StringComparer.Ordinal);
        public Dictionary<string, string> CandidateResults { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        public void ResetForInit()
        {
            VerifiedStorages.Clear();
            FailedStorages.Clear();
            RegisteredKeys.Clear();
            CandidateResults.Clear();
        }

        public void ResetOnStop()
        {
            ResetForInit();
            LastGamePtr = IntPtr.Zero;
            LastStoragePtr = IntPtr.Zero;
        }

        public bool RotateIfChanged(IntPtr gamePtr, IntPtr storagePtr)
        {
            if (gamePtr == LastGamePtr && storagePtr == LastStoragePtr) return false;
            LastGamePtr = gamePtr;
            LastStoragePtr = storagePtr;
            SessionGeneration++;
            ResetForInit();
            return true;
        }

        public bool ShouldProcessStorage(IntPtr storagePtr, CandidateSessionGate gate, out string reason)
        {
            if (!gate.AllowsWrite(out reason)) return false;
            if (storagePtr == IntPtr.Zero) { reason = "null-storage"; return false; }
            if (VerifiedStorages.Contains(storagePtr) || FailedStorages.Contains(storagePtr))
            {
                reason = "already-processed";
                return false;
            }
            reason = "ok";
            return true;
        }
    }

    public static class ExcavationCandidateCatalog
    {
        public const long PrivateGuidOffsetBase = 4000000000000002000L;
        public const long IsolaSacraWorldGuid = 3856295602590516499L;
        public const long EnemiesTeamGuid = 370725232116713263L;
        public const long SharedIronhandGreatAxeNpcGuid = 2942514268480957761L;
        public const long SpiderBatScreamActionGuid = 3012697206780692174L;
        public const long SpiderBatScreamMissingMinionGuid = 64114430064722272L;
        public const long SpiderBatScreamMissingActionGuid = 554568190610494349L;
        public const long SpiderBatSpawnParasitesActionGuid = 2933707980425554764L;
        public const long LostVesselEntityGuid = 2275533361257597540L;
        public const long LostVesselControllerGuid = 1448089679643747869L;
        public const long PlaguedRangerMaggotProjectileGuid = 3814632168720815918L;
        public const long PlaguedTurkeyStrippedEntityGuid = 832125499977927697L;
        public const long PlaguedTurkeyAvatarPathId = -2427317908340026983L;
        public const int LostVesselCharacterType = 256;

        public static long PrivateDynamicGuid(long offset)
        {
            if (offset <= 0 || offset >= 100000L)
                throw new ArgumentOutOfRangeException(nameof(offset));
            return unchecked((long)(0xC000000000000000UL | (ulong)(PrivateGuidOffsetBase + offset)));
        }

        public static bool IsPrivateDynamicGuid(long guid) => ((ulong)guid >> 62) == 3UL;

        public static readonly long[] KnownStrippedGuids =
        {
            64114430064722272L,   // spiderBatScreamAttackData MinionToSpawn
            554568190610494349L,  // spiderBatScreamAttackData ActionToPlayOnSpawn
            936029276717033294L,  // deadTideBruiserCrabSpawnData minion NPC
            1171047213681603186L, // tideLurkerData
            2082453292890251050L, // batParasiteData
            1923889656250661681L, // tideLurkerSpawnActionData
            3269209190375729029L, // tideLurkerBiteAttackData
            1803762274412812276L, // tideLurkerPinchAttackData
            3118347052105901368L, // batParasiteTurnRight180Data
            2666538531608622684L, // batParasiteTurnLeft180Data
            2104464830541763855L, // batParasiteTurnRight90Data
            1272262756171411988L, // batParasiteTurnLeft90Data
            PlaguedTurkeyStrippedEntityGuid, // PlaguedTurkey
            4463375776384680325L, // isolaSacra stripped placeholder
            4245833712652552824L, // isolaSacra stripped placeholder
        };

        private static readonly HashSet<long> StrippedSet = new HashSet<long>(KnownStrippedGuids);
        public static bool IsKnownStrippedGuid(long guid) => StrippedSet.Contains(guid);

        public static readonly ExcavationCandidateSpec[] Candidates =
        {
            // Batch 2 (4 humanoids; retain isolaSacra world blacklist)
            new ExcavationCandidateSpec(
                key: "bandit_greataxe_a",
                assetName: "npcBanditGreatAxe_DONOTUSE",
                displayLabel: "巨斧强盗",
                batch: CandidateBatchKind.Batch2Humanoid,
                disposition: CandidateSafetyDisposition.SafePlayable,
                isGeneric: false,
                npcTemplateGuid: 3356716434677178130L,
                privateNpcGuid: PrivateDynamicGuid(1L),
                privateControllerGuid: 0L,
                entityGuid: 1508770382251668049L,
                controllerGuid: 569603327514589945L,
                mainWeaponGuid: 2138688010061652214L,
                offhandWeaponGuid: 0L,
                viewPrefab: "humanoidEnemyViewBase",
                costumeSummary: "heroMaleRanger (-1)",
                inIsolaSacraBlacklist: false,
                sharedControllerWithActiveNpc: true,
                filteredActionGuids: null,
                requiredSubAssetGuids: null,
                forbiddenAvatarNodes: null,
                sourceTag: "原包未启用",
                notes: "Shares controller 569603327514589945 with active npcRisenIronhandGreatAxe (2942514268480957761); NEVER mutate shared controller."),
            new ExcavationCandidateSpec(
                key: "humanoid_1h_hammer_a",
                assetName: "npcHumanoid1HHammerFighterA_DONOTUSE",
                displayLabel: "单手锤测试兵",
                batch: CandidateBatchKind.Batch2Humanoid,
                disposition: CandidateSafetyDisposition.SafePlayable,
                isGeneric: false,
                npcTemplateGuid: 588348758004428237L,
                privateNpcGuid: PrivateDynamicGuid(2L),
                privateControllerGuid: 0L,
                entityGuid: 1508770382251668049L,
                controllerGuid: 2361444866357601320L,
                mainWeaponGuid: 1636836722030939515L,
                offhandWeaponGuid: 0L,
                viewPrefab: "humanoidEnemyViewBase",
                costumeSummary: "heroMaleRisenWildling (-1)",
                inIsolaSacraBlacklist: false,
                sharedControllerWithActiveNpc: false,
                filteredActionGuids: null,
                requiredSubAssetGuids: null,
                forbiddenAvatarNodes: null,
                sourceTag: "原包未启用",
                notes: "Independent from 2H hammer elite."),
            new ExcavationCandidateSpec(
                key: "bandit_hammer_2h_a",
                assetName: "npcBanditHammerFighterA_DONOTUSE",
                displayLabel: "双手锤精英",
                batch: CandidateBatchKind.Batch2Humanoid,
                disposition: CandidateSafetyDisposition.SafePlayable,
                isGeneric: false,
                npcTemplateGuid: 3519609026604374088L,
                privateNpcGuid: PrivateDynamicGuid(3L),
                privateControllerGuid: 0L,
                entityGuid: 851306513584076892L,
                controllerGuid: 996390575394519659L,
                mainWeaponGuid: 3359569832396682393L,
                offhandWeaponGuid: 0L,
                viewPrefab: "humanoidEnemyViewBase2Handed",
                costumeSummary: "heroMaleBear+heroMaleRisenThiefHelmet (-1)",
                inIsolaSacraBlacklist: true,
                sharedControllerWithActiveNpc: false,
                filteredActionGuids: null,
                requiredSubAssetGuids: null,
                forbiddenAvatarNodes: null,
                sourceTag: "原包未启用",
                notes: "In isolaSacra (3856295602590516499) DynamicSpawnerBlacklist to exclude _DONOTUSE prototype from open-world random spawns; keep world blacklist intact."),
            new ExcavationCandidateSpec(
                key: "bandit_rapier_shield_drunk_a",
                assetName: "npcBanditRapierShieldDrunkA_DONOTUSE",
                displayLabel: "醉酒刺剑盾兵",
                batch: CandidateBatchKind.Batch2Humanoid,
                disposition: CandidateSafetyDisposition.SafePlayable,
                isGeneric: false,
                npcTemplateGuid: 4001919429619044961L,
                privateNpcGuid: PrivateDynamicGuid(4L),
                privateControllerGuid: 0L,
                entityGuid: 1508770382251668049L,
                controllerGuid: 4326381009888936668L,
                mainWeaponGuid: 391046981613766855L,
                offhandWeaponGuid: 1251322866790635608L,
                viewPrefab: "humanoidEnemyViewBase",
                costumeSummary: "heroMaleRecklessTallbear (-1)",
                inIsolaSacraBlacklist: true,
                sharedControllerWithActiveNpc: false,
                filteredActionGuids: null,
                requiredSubAssetGuids: null,
                forbiddenAvatarNodes: null,
                sourceTag: "原包未启用",
                notes: "In isolaSacra DynamicSpawnerBlacklist; retains buckler shield (1251322866790635608), distinct from duelist_rapier; keep world blacklist intact."),

            // Experimental group (3 entries)
            new ExcavationCandidateSpec(
                key: "plagued_humanoid_base",
                assetName: "npcPlaguedHumanoidBase",
                displayLabel: "染疫人形基底",
                batch: CandidateBatchKind.Experimental,
                disposition: CandidateSafetyDisposition.GatedRequiresRuntimeActionCheck,
                isGeneric: true,
                npcTemplateGuid: 70068404651252258L,
                privateNpcGuid: PrivateDynamicGuid(5L),
                privateControllerGuid: 0L,
                entityGuid: 2517077123036818341L,
                controllerGuid: 2923822903787412661L,
                mainWeaponGuid: 0L,
                offhandWeaponGuid: 0L,
                viewPrefab: "humanoidEnemyViewBaseFungal",
                costumeSummary: "none (generic fungal humanoid)",
                inIsolaSacraBlacklist: false,
                sharedControllerWithActiveNpc: false,
                filteredActionGuids: null,
                requiredSubAssetGuids: null,
                forbiddenAvatarNodes: null,
                sourceTag: "实验组·需运行时动作核验",
                notes: "QDB index controllerRefs=[]; must remain gated/blocked from playable encounters unless live Frame inspection confirms non-empty safe ActionList & hit-reaction closure."),
            new ExcavationCandidateSpec(
                key: "test_humanoid_scaled_up",
                assetName: "testNpcHumanoidEnemyMoreChallenging",
                displayLabel: "放大人形测试兵",
                batch: CandidateBatchKind.Experimental,
                disposition: CandidateSafetyDisposition.SafePlayable,
                isGeneric: false,
                npcTemplateGuid: 2561888521807604711L,
                privateNpcGuid: PrivateDynamicGuid(6L),
                privateControllerGuid: 0L,
                entityGuid: 1508770382251668049L,
                controllerGuid: 559333452393834048L,
                mainWeaponGuid: 3109430272076097881L,
                offhandWeaponGuid: 0L,
                viewPrefab: "testHumanoidEnemyViewBaseScaledUp",
                costumeSummary: "heroMaleRogue (-1)",
                inIsolaSacraBlacklist: false,
                sharedControllerWithActiveNpc: false,
                filteredActionGuids: null,
                requiredSubAssetGuids: null,
                forbiddenAvatarNodes: null,
                sourceTag: "实验组·缩放体预检",
                notes: "Scaled-up humanoid variant; requires runtime WeaponCollider & ActionList preflight."),
            new ExcavationCandidateSpec(
                key: "spider_bat_boss_safe",
                assetName: "npcSpiderBatBoss",
                displayLabel: "飞翼母虫（安全屏蔽副本）",
                batch: CandidateBatchKind.Experimental,
                disposition: CandidateSafetyDisposition.SafeWithPrivateActionFilter,
                isGeneric: true,
                npcTemplateGuid: 1782536985815069009L,
                privateNpcGuid: PrivateDynamicGuid(7L),
                privateControllerGuid: PrivateDynamicGuid(107L),
                entityGuid: 3414098678394047752L,
                controllerGuid: 583705605399332542L,
                mainWeaponGuid: 0L,
                offhandWeaponGuid: 0L,
                viewPrefab: "spiderBatBossAttackView",
                costumeSummary: "none (generic boss)",
                inIsolaSacraBlacklist: true,
                sharedControllerWithActiveNpc: true,
                filteredActionGuids: new[] { SpiderBatScreamActionGuid },
                requiredSubAssetGuids: new[] { SpiderBatSpawnParasitesActionGuid },
                forbiddenAvatarNodes: new[] { "batParasiteData:2082453292890251050", "stripped:64114430064722272" },
                sourceTag: "实验组·尖啸已屏蔽",
                notes: "Private NpcGenericData + Private SpiderBatBossAiControllerData filters spiderBatScreamAttackData (3012697206780692174) whose SpawnMinion target 64114430064722272 & action 554568190610494349 are stripped; NEVER substitute batParasiteData or touch original Necromancy rune."),

            // Mod-rebuilt Lost Vessel (must never mix plaguedTurkeyAvatar)
            new ExcavationCandidateSpec(
                key: "lost_vessel_rebuilt",
                assetName: "lostVesselData",
                displayLabel: "变异禽鸟（Mod 重建）",
                batch: CandidateBatchKind.ModRebuilt,
                disposition: CandidateSafetyDisposition.ModRebuiltIsolated,
                isGeneric: true,
                npcTemplateGuid: 0L, // No shipped NpcData exists; built privately from NpcGenericData template + Entity/Controller
                privateNpcGuid: PrivateDynamicGuid(8L),
                privateControllerGuid: 0L,
                entityGuid: LostVesselEntityGuid,
                controllerGuid: LostVesselControllerGuid,
                mainWeaponGuid: 0L,
                offhandWeaponGuid: 0L,
                viewPrefab: "lostVesselView",
                costumeSummary: "lostVesselAvatar (Mod 重建; 严禁激活 plaguedTurkeyAvatar)",
                inIsolaSacraBlacklist: false,
                sharedControllerWithActiveNpc: false,
                filteredActionGuids: null,
                requiredSubAssetGuids: new[] { 5446089166369797L, 2705650764279318012L, PlaguedRangerMaggotProjectileGuid },
                forbiddenAvatarNodes: new[] { "plaguedTurkeyAvatar", "turkeyMonsterRig" },
                sourceTag: "Mod 重建",
                notes: "Pairs lostVesselData (2275533361257597540) with lostVesselAiControllerData (1448089679643747869) & plaguedRangerMaggotData (3814632168720815918); must be labeled 「Mod 重建」 and strictly isolate inactive sibling plaguedTurkeyAvatar (-2427317908340026983)."),
        };

        public static readonly MissingPrototypeGapRecord[] MissingPrototypes =
        {
            new MissingPrototypeGapRecord(
                key: "tide_lurker",
                assetName: "tideLurkerData",
                displayName: "潮潜者",
                strippedEntityGuid: 1171047213681603186L,
                remainingViewPrefab: "tideLurkerViewVariant (PID 4168278123307476986)",
                remainingAvatar: "drownedMawCrabSpawnAvatar",
                strippedActionGuids: new[] { 1923889656250661681L, 3269209190375729029L, 1803762274412812276L },
                missingComponents: new[]
                {
                    "Entity: tideLurkerData (1171047213681603186) entityStripped=true",
                    "NpcData: null (referenced summon NPC 936029276717033294 also stripped)",
                    "AiControllerData: null",
                    "ActionData: tideLurkerSpawnActionData (1923889656250661681), tideLurkerBiteAttackData (3269209190375729029), tideLurkerPinchAttackData (1803762274412812276) all stripped",
                },
                forbiddenProxySubstitutes: new[] { "npcCrabCritter", "savorCrabFodderView" },
                blockReason: "Entity, NpcData, AiControllerData, and all 3 spawn/attack ActionData assets are stripped from QDB."),
            new MissingPrototypeGapRecord(
                key: "bat_parasite",
                assetName: "batParasiteData",
                displayName: "寄生蝠",
                strippedEntityGuid: 2082453292890251050L,
                remainingViewPrefab: "wormBatParasiteViewVariant (PID -474925374281696553)",
                remainingAvatar: "batParasiteAvatar",
                strippedActionGuids: new[] { 3118347052105901368L, 2666538531608622684L, 2104464830541763855L, 1272262756171411988L },
                missingComponents: new[]
                {
                    "Entity: batParasiteData (2082453292890251050) entityStripped=true",
                    "NpcData: null",
                    "AiControllerData: null",
                    "Turn ActionData: 3118347052105901368, 2666538531608622684, 2104464830541763855, 1272262756171411988 all stripped",
                    "Audio: 50/67 triggers reference 15 missing Wwise event GUIDs",
                },
                forbiddenProxySubstitutes: new[] { "npcPlaguedBoomerWorm", "npcCrabCritter", "64114430064722272" },
                blockReason: "Entity, NpcData, AiControllerData, and turn ActionData assets are stripped from QDB."),
        };

        public static readonly StandaloneActionStudyRecord[] StandaloneActionStudies =
        {
            new StandaloneActionStudyRecord(
                actionName: "plaguedRatAttackBData",
                actionGuid: 2233601663105469984L,
                targetNpcName: "npcPlaguedRat",
                targetNpcGuid: 35940126528588564L,
                targetControllerGuid: 2765634419453326143L,
                viewPrefab: "plaguedRatView",
                clipName: "attackB",
                clipPathId: -5553951357391955250L,
                durationSeconds: 1.17f,
                boneTrackCount: 94,
                isUsableStandalone: true,
                limitations: "Not referenced by controller ActionList; shares plaguedRatMvmtAttackB/VoxAttackB audio names; 3 legacy rat entities stripped; do NOT inject into live AI."),
            new StandaloneActionStudyRecord(
                actionName: "plaguedRatAttackCData",
                actionGuid: 1428920801185009167L,
                targetNpcName: "npcPlaguedRat",
                targetNpcGuid: 35940126528588564L,
                targetControllerGuid: 2765634419453326143L,
                viewPrefab: "plaguedRatView",
                clipName: "attackC",
                clipPathId: 4873163235545238286L,
                durationSeconds: 2.20f,
                boneTrackCount: 95,
                isUsableStandalone: true,
                limitations: "Not referenced by controller ActionList; standalone verification only; do NOT inject into live AI."),
            new StandaloneActionStudyRecord(
                actionName: "tornCrawlerUnburrowShortData",
                actionGuid: 2611803327971944844L,
                targetNpcName: "npcTornCrawler",
                targetNpcGuid: 772518324139318620L,
                targetControllerGuid: 2260064453600585836L,
                viewPrefab: "tornCrawlerView",
                clipName: "unburrow2",
                clipPathId: -4297383012441289142L,
                durationSeconds: 0.67f,
                boneTrackCount: 83,
                isUsableStandalone: true,
                limitations: "Not referenced by controller ActionList; paired with 1-frame UnburrowIdle_NonLooping (PID 5207882653487415871); sibling tornCrawlerSwipeCAttackData (1075010025090872013) & tornCrawlerSwipeOldAttackData (2710696161293466659) lack usable ActionView."),
        };

        public static readonly long[] UnusableSiblingActionGuids =
        {
            1075010025090872013L, // tornCrawlerSwipeCAttackData (no usable ActionView)
            2710696161293466659L, // tornCrawlerSwipeOldAttackData (no usable ActionView)
        };

        public static bool ShouldInstallRuntime(ExcavationCandidateConfig config) => config != null && config.Enabled;

        public static bool ValidateCandidateSpec(ExcavationCandidateSpec spec, out string error)
        {
            if (spec == null) { error = "null-spec"; return false; }
            if (string.IsNullOrWhiteSpace(spec.Key) || string.IsNullOrWhiteSpace(spec.AssetName))
            { error = "missing-key"; return false; }
            if (!IsPrivateDynamicGuid(spec.PrivateNpcGuid))
            { error = "private-npc-guid-must-be-dynamic-explicit"; return false; }
            if (spec.EntityGuid <= 0L || spec.ControllerGuid <= 0L)
            { error = "missing-entity-or-controller"; return false; }
            if (!spec.IsGeneric && spec.MainWeaponGuid <= 0L)
            { error = "humanoid-missing-weapon"; return false; }
            if (spec.Batch == CandidateBatchKind.ModRebuilt)
            {
                if (!spec.SourceTag.Contains("Mod 重建", StringComparison.Ordinal))
                { error = "mod-rebuilt-must-be-explicitly-labeled"; return false; }
                if (spec.ForbiddenAvatarNodes == null || spec.ForbiddenAvatarNodes.Length == 0)
                { error = "mod-rebuilt-must-isolate-turkey"; return false; }
            }
            else if (spec.NpcTemplateGuid <= 0L)
            {
                error = "missing-template-npc-guid";
                return false;
            }
            if (spec.Disposition == CandidateSafetyDisposition.SafeWithPrivateActionFilter &&
                (!IsPrivateDynamicGuid(spec.PrivateControllerGuid) || spec.FilteredActionGuids.Length == 0))
            {
                error = "filtered-boss-must-own-private-controller";
                return false;
            }
            if (IsKnownStrippedGuid(spec.NpcTemplateGuid) || IsKnownStrippedGuid(spec.EntityGuid) ||
                IsKnownStrippedGuid(spec.ControllerGuid) || IsKnownStrippedGuid(spec.MainWeaponGuid) ||
                (spec.OffhandWeaponGuid != 0L && IsKnownStrippedGuid(spec.OffhandWeaponGuid)))
            {
                error = "stripped-guid-in-candidate";
                return false;
            }
            error = "ok";
            return true;
        }

        public static bool IsPlaguedHumanoidPlayable(int runtimeActionCount, bool hitReactionValid) =>
            runtimeActionCount > 0 && hitReactionValid;

        public static bool EvaluatePlaguedHumanoidClosure(
            int runtimeActionCount,
            bool hasValidView,
            bool hasCombatOrAbilityAction,
            bool pairedActionsClean,
            out string reason)
        {
            if (runtimeActionCount <= 0)
            {
                reason = "empty-runtime-action-list(count=0)";
                return false;
            }
            if (!hasValidView)
            {
                reason = "missing-view-for-hit-closure";
                return false;
            }
            if (!hasCombatOrAbilityAction)
            {
                reason = "no-combat-or-ability-action";
                return false;
            }
            if (!pairedActionsClean)
            {
                reason = "invalid-paired-hit-reaction-closure";
                return false;
            }
            reason = "ok";
            return true;
        }

        public static bool ShouldKeepActionSelection(ExcavationCandidateSpec spec, long mainActionGuid, IEnumerable<long> comboActionGuids)
        {
            if (!ShouldKeepActionOnFilteredController(spec, mainActionGuid))
                return false;
            if (comboActionGuids != null)
            {
                foreach (long comboGuid in comboActionGuids)
                {
                    if (comboGuid != 0L && !ShouldKeepActionOnFilteredController(spec, comboGuid))
                        return false;
                }
            }
            return true;
        }

        public static bool ShouldBlockSpawnMinion(long minionGuid, long actionOnSpawnGuid) =>
            IsKnownStrippedGuid(minionGuid) || (actionOnSpawnGuid != 0L && IsKnownStrippedGuid(actionOnSpawnGuid));

        public static bool ShouldKeepActionOnFilteredController(ExcavationCandidateSpec spec, long actionGuid)
        {
            if (actionGuid <= 0L) return false;
            if (IsKnownStrippedGuid(actionGuid)) return false;
            if (spec?.FilteredActionGuids != null)
            {
                for (int i = 0; i < spec.FilteredActionGuids.Length; ++i)
                    if (spec.FilteredActionGuids[i] == actionGuid) return false;
            }
            return true;
        }

        public static bool IsForbiddenProxyForMissingPrototype(string candidateNameOrGuid)
        {
            if (string.IsNullOrWhiteSpace(candidateNameOrGuid)) return false;
            foreach (var gap in MissingPrototypes)
            {
                foreach (var proxy in gap.ForbiddenProxySubstitutes)
                    if (string.Equals(proxy, candidateNameOrGuid, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            return false;
        }

        public static bool IsForbiddenTurkeyNode(string nodeName, long guid)
        {
            if (guid == PlaguedTurkeyStrippedEntityGuid || guid == PlaguedTurkeyAvatarPathId) return true;
            if (string.IsNullOrWhiteSpace(nodeName)) return false;
            return nodeName.IndexOf("plaguedTurkeyAvatar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nodeName.IndexOf("turkeyMonsterRig", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static long[] FilterControllerActions(ExcavationCandidateSpec spec, IEnumerable<long> actionGuids)
        {
            if (actionGuids == null) return Array.Empty<long>();
            var kept = new List<long>();
            foreach (long g in actionGuids)
            {
                if (ShouldKeepActionOnFilteredController(spec, g))
                    kept.Add(g);
            }
            return kept.ToArray();
        }

        public static bool ValidateTurkeyNodeStates(IEnumerable<(string Name, long Guid, bool IsActive)> nodes, out string error)
        {
            if (nodes != null)
            {
                foreach (var n in nodes)
                {
                    if (IsForbiddenTurkeyNode(n.Name, n.Guid) && n.IsActive)
                    {
                        error = "forbidden-turkey-node-active:" + n.Name;
                        return false;
                    }
                }
            }
            error = "ok";
            return true;
        }

        public static string FormatStructuredCandidateLog(ExcavationCandidateSpec spec, string result, string reason)
        {
            if (spec == null)
                return "[candidate] key=none result=" + (result ?? "unknown") + " reason=" + (reason ?? "-");
            return string.Create(CultureInfo.InvariantCulture,
                $"[candidate] key={spec.Key} tag={spec.SourceTag} npc={spec.PrivateNpcGuid} (template={spec.NpcTemplateGuid}) " +
                $"view={spec.ViewPrefab} costume={spec.CostumeSummary} blacklist={spec.InIsolaSacraBlacklist} " +
                $"sharedCtrl={spec.SharedControllerWithActiveNpc} result={result} reason={reason}");
        }
    }
}
