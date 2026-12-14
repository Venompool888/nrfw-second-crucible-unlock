using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using UnityEngine;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Optional, default-off excavation candidate preflight, private safe registration
    // (Batch 2 humanoids, Experimental group with Scream stripped, Mod-rebuilt Lost Vessel),
    // and structured gap/study closure for TideLurker, BatParasite, and 3 standalone actions.
    internal static class ExcavationCandidateRuntime
    {
        internal const string OwnerId = "NRFW.CrucibleUnlock.ExcavationCandidates";

        private static PatchOwner _harmony;
        private static ExcavationCandidateConfig _config = new ExcavationCandidateConfig();
        private static volatile bool _enabled;
        private static readonly CandidateRuntimeSessionState Session = new CandidateRuntimeSessionState();
        private static readonly Dictionary<IntPtr, AssetObject> OwnedAssets = new Dictionary<IntPtr, AssetObject>();
        private static volatile bool _lostVesselViewChecked;
        private static volatile bool _lostVesselTurkeySafe = true;
        private static volatile string _lostVesselTurkeyReason = "unchecked";

        internal static bool Enabled => _enabled;
        internal static ExcavationCandidateConfig Config => _config;
        internal static IReadOnlyCollection<string> RegisteredCandidateKeys => Session.RegisteredKeys;

        internal static void Configure(ExcavationCandidateConfig config)
        {
            _config = (config ?? new ExcavationCandidateConfig()).Clone();
        }

        internal static void Install(ExcavationCandidateConfig config = null)
        {
            if (config != null) Configure(config);

            if (!ExcavationCandidateCatalog.ShouldInstallRuntime(_config))
            {
                _enabled = false;
                TrialRepairLog.Write("[candidates] disabled by default; baseline unchanged");
                return;
            }

            if (_harmony != null)
                throw new InvalidOperationException("Excavation candidate runtime is already installed.");

            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(ExcavationCandidateRuntime), postfix: nameof(AfterInit));
                TrialRepairLog.Patch(owner, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) }, typeof(ExcavationCandidateRuntime), postfix: nameof(AfterEndOfFrame));
                TrialRepairLog.Patch(owner, typeof(ActionData), "SpawnMinion",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(SpawnMinionEvent) },
                    typeof(ExcavationCandidateRuntime), prefix: nameof(BeforeActionSpawnMinion));

                _harmony = owner;
                _enabled = true;
                TrialRepairLog.Write("[candidates] installed default-off candidate verification & private registration module; enabled=true");
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        internal static void PumpMainThreadViewChecks()
        {
            if (!_enabled || !_config.Enabled || _lostVesselViewChecked) return;
            try
            {
                var pooling = PoolingSystem.Active;
                if (pooling == null || pooling.m_prefabs == null) return;
                for (int i = 0; i < pooling.m_prefabs.Count; ++i)
                {
                    var entry = pooling.m_prefabs[i];
                    GameObject root = entry?.RootInstance;
                    if (root == null) continue;
                    string rootName = root.name ?? "";
                    if (rootName.IndexOf("lostVessel", StringComparison.OrdinalIgnoreCase) < 0) continue;

                    var nodes = new List<(string Name, long Guid, bool IsActive)>();
                    Transform rootTf = root.transform;
                    if (rootTf != null)
                    {
                        for (int c = 0; c < rootTf.childCount; ++c)
                        {
                            Transform child = rootTf.GetChild(c);
                            if (child != null && child.gameObject != null)
                                nodes.Add((child.gameObject.name ?? "", 0L, child.gameObject.activeSelf));
                        }
                    }

                    _lostVesselTurkeySafe = ExcavationCandidateCatalog.ValidateTurkeyNodeStates(nodes, out string reason);
                    _lostVesselTurkeyReason = _lostVesselTurkeySafe ? "turkey-node-inactive-verified" : reason;
                    _lostVesselViewChecked = true;
                    TrialRepairLog.Write("[candidates-view] lostVesselView turkeyIsolation=" + _lostVesselTurkeySafe + " (" + _lostVesselTurkeyReason + ")");
                    break;
                }
            }
            catch (Exception e)
            {
                _lostVesselTurkeyReason = "view-check-error:" + e.GetType().Name;
            }
        }

        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            OwnedAssets.Clear();
            Session.ResetOnStop();
            _lostVesselViewChecked = false;
            _lostVesselTurkeySafe = true;
            _lostVesselTurkeyReason = "unchecked";
        }

        // OnInit executes while ExcavationMode is still 'pending' during world startup.
        // Reset per-session caches here and perform FrameWriteGate-protected preflight &
        // private registration on the first verified confirmed-ready EndOfFrame tick.
        private static void AfterInit(Frame __0)
        {
            if (!_enabled || !_config.Enabled || __0 == null) return;
            try
            {
                OwnedAssets.Clear();
                Session.ResetForInit();
                _lostVesselViewChecked = false;
                _lostVesselTurkeySafe = true;
                _lostVesselTurkeyReason = "unchecked";
                TrialRepairLog.Write("[candidates] OnInit reset complete; awaiting confirmed ready offline frame");
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[candidates] OnInit reset error: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || !_config.Enabled || __0 == null) return;
            try
            {
                IntPtr gamePtr = __0.Game?.Pointer ?? IntPtr.Zero;
                IntPtr storagePtr = __0.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
                bool confirmed = Nrfw.FrameWriteGate.Allows(__0);
                var gate = new CandidateSessionGate(confirmed, __0.IsVerified, __0.PlayerConnectedCount, gamePtr.ToInt64());
                if (!gate.AllowsWrite(out _)) return;

                if (Session.RotateIfChanged(gamePtr, storagePtr))
                {
                    OwnedAssets.Clear();
                    TrialRepairLog.Write("[candidates] session rotated gen=" + Session.SessionGeneration + "; cleared prior owned assets");
                }

                if (!Session.ShouldProcessStorage(storagePtr, gate, out _)) return;

                try
                {
                    for (int i = 0; i < ExcavationCandidateCatalog.Candidates.Length; ++i)
                    {
                        var spec = ExcavationCandidateCatalog.Candidates[i];
                        try
                        {
                            ProcessCandidate(__0, spec);
                        }
                        catch (Exception e)
                        {
                            string msg = "error:" + e.GetType().Name + ":" + e.Message;
                            Session.CandidateResults[spec.Key] = msg;
                            TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", msg));
                        }
                    }

                    LogMissingPrototypeGaps();
                    VerifyStandaloneActions(__0);
                    Session.VerifiedStorages.Add(storagePtr);
                }
                catch (Exception e)
                {
                    Session.FailedStorages.Add(storagePtr);
                    TrialRepairLog.Write("[candidates] STORAGE PROCESSING ERROR: " + e.GetType().Name + ": " + e.Message);
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[candidates] FRAME ERROR (isolated; baseline unaffected): " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool BeforeActionSpawnMinion(Frame __0, EntityRef __1, SpawnMinionEvent __2)
        {
            if (!_enabled || !_config.Enabled || __0 == null || __2 == null) return true;
            try
            {
                long minionGuid = __2.MinionToSpawn.Id.Value;
                long actionGuid = __2.ActionToPlayOnSpawn.Id.Value;
                if (ExcavationCandidateCatalog.ShouldBlockSpawnMinion(minionGuid, actionGuid))
                {
                    TrialRepairLog.Write("[candidates-guard] blocked stripped SpawnMinion target minion=" + minionGuid +
                        " action=" + actionGuid);
                    return false;
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[candidates-guard] SpawnMinion guard error: " + e.GetType().Name + ": " + e.Message);
            }
            return true;
        }

        private static void ProcessCandidate(Frame frame, ExcavationCandidateSpec spec)
        {
            if (!ExcavationCandidateCatalog.ValidateCandidateSpec(spec, out string specErr))
            {
                Session.CandidateResults[spec.Key] = "rejected:" + specErr;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", specErr));
                return;
            }

            if (spec.Batch == CandidateBatchKind.ModRebuilt)
            {
                ProcessLostVesselModRebuilt(frame, spec);
                return;
            }

            if (spec.IsGeneric)
                ProcessGenericCandidate(frame, spec);
            else
                ProcessHumanoidCandidate(frame, spec);
        }

        private static void ProcessHumanoidCandidate(Frame frame, ExcavationCandidateSpec spec)
        {
            var templateNpc = FindAssetSafe(frame, spec.NpcTemplateGuid)?.TryCast<NpcHumanoidEnemyData>();
            var host = FindAssetSafe(frame, spec.EntityGuid)?.TryCast<HumanoidEnemyData>();
            var controller = FindAssetSafe(frame, spec.ControllerGuid)?.TryCast<HumanoidEnemyAiControllerData>();
            if (templateNpc == null || host == null || controller == null)
            {
                string reason = "missing-core-asset(npc=" + (templateNpc != null) + ",entity=" + (host != null) + ",ctrl=" + (controller != null) + ")";
                Session.CandidateResults[spec.Key] = reason;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", reason));
                return;
            }

            long viewGuid = templateNpc.ViewDataOverride.Id.Value != 0L ? templateNpc.ViewDataOverride.Id.Value : host.ViewData.Id.Value;
            if (viewGuid == 0L || FindAssetSafe(frame, viewGuid)?.TryCast<EntityViewData>() == null)
            {
                Session.CandidateResults[spec.Key] = "missing-view:" + viewGuid;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", "missing-view:" + viewGuid));
                return;
            }

            var visited = new HashSet<long>();
            if (!VerifyWeaponAndActions(frame, spec.MainWeaponGuid, visited, out string err) ||
                (spec.OffhandWeaponGuid != 0L && !VerifyWeaponAndActions(frame, spec.OffhandWeaponGuid, visited, out err)) ||
                !VerifyActionContainer(frame, controller.ActionList, visited, out _, out err) ||
                !VerifyUnlockActions(frame, controller.UnlockActions, visited, out _, out err))
            {
                Session.CandidateResults[spec.Key] = err;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", err));
                return;
            }

            var clone = EnsurePrivateHumanoidNpc(frame, templateNpc, spec);
            if (clone == null)
            {
                Session.CandidateResults[spec.Key] = "clone-failed";
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", "clone-failed"));
                return;
            }

            Session.RegisteredKeys.Add(spec.Key);
            Session.CandidateResults[spec.Key] = "registered";
            TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "REGISTERED",
                spec.SharedControllerWithActiveNpc ? "shared-controller-readonly" : "preflight-ok"));
        }

        private static void ProcessGenericCandidate(Frame frame, ExcavationCandidateSpec spec)
        {
            var templateNpc = FindAssetSafe(frame, spec.NpcTemplateGuid)?.TryCast<NpcGenericData>();
            var host = FindAssetSafe(frame, spec.EntityGuid)?.TryCast<GenericNpcEntityData>();
            var controller = FindAssetSafe(frame, spec.ControllerGuid)?.TryCast<AiControllerData>();
            if (templateNpc == null || host == null || controller == null)
            {
                string reason = "missing-generic-asset";
                Session.CandidateResults[spec.Key] = reason;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", reason));
                return;
            }

            long viewGuid = templateNpc.ViewDataOverride.Id.Value != 0L ? templateNpc.ViewDataOverride.Id.Value : host.ViewData.Id.Value;
            if (viewGuid == 0L || FindAssetSafe(frame, viewGuid)?.TryCast<EntityViewData>() == null)
            {
                Session.CandidateResults[spec.Key] = "missing-view:" + viewGuid;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", "missing-view:" + viewGuid));
                return;
            }

            var visited = new HashSet<long>();
            if (spec.Disposition == CandidateSafetyDisposition.GatedRequiresRuntimeActionCheck)
            {
                bool listOk = VerifyActionContainer(frame, controller.ActionList, visited, out int groupActions, out string err);
                bool unlockOk = VerifyUnlockActions(frame, controller.UnlockActions, visited, out int unlockActions, out string uErr);
                int totalActions = groupActions + unlockActions;
                bool pairedClean = VerifyGenericPairedClosure(frame, host, out bool hasCombatAction, controller);
                string closureReason = "";
                bool playable = listOk && unlockOk && ExcavationCandidateCatalog.EvaluatePlaguedHumanoidClosure(
                    totalActions, hasValidView: true, hasCombatAction, pairedClean, out closureReason);
                if (!playable)
                {
                    string gateReason = !listOk ? err : (!unlockOk ? uErr : closureReason);
                    Session.CandidateResults[spec.Key] = "gated-blocked:" + gateReason;
                    TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "GATED_BLOCKED", gateReason));
                    return;
                }

                var clone = EnsurePrivateGenericNpc(frame, templateNpc, spec.PrivateNpcGuid, spec.PrivateNpcPath, spec.ControllerGuid, viewGuid, spec.EntityGuid);
                if (clone == null)
                {
                    Session.CandidateResults[spec.Key] = "clone-failed";
                    return;
                }
                Session.RegisteredKeys.Add(spec.Key);
                Session.CandidateResults[spec.Key] = "registered(actions=" + totalActions + ")";
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "REGISTERED", "runtime-actions=" + totalActions));
                return;
            }

            if (spec.Disposition == CandidateSafetyDisposition.SafeWithPrivateActionFilter)
            {
                for (int i = 0; i < spec.RequiredSubAssetGuids.Length; ++i)
                {
                    long reqGuid = spec.RequiredSubAssetGuids[i];
                    if (ExcavationCandidateCatalog.IsKnownStrippedGuid(reqGuid) || FindAssetSafe(frame, reqGuid) == null)
                    {
                        string subErr = "missing-required-sub-asset:" + reqGuid;
                        Session.CandidateResults[spec.Key] = subErr;
                        TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", subErr));
                        return;
                    }
                }

                var privController = EnsureFilteredPrivateController(frame, controller, spec);
                if (privController == null)
                {
                    Session.CandidateResults[spec.Key] = "filtered-controller-failed";
                    TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", "filtered-controller-failed"));
                    return;
                }

                var filteredVisited = new HashSet<long>();
                if (!VerifyActionContainer(frame, privController.ActionList, filteredVisited, out int keptGroup, out string fErr) ||
                    !VerifyUnlockActions(frame, privController.UnlockActions, filteredVisited, out int keptUnlock, out fErr) ||
                    keptGroup + keptUnlock <= 0)
                {
                    string postErr = string.IsNullOrEmpty(fErr) ? "filtered-controller-empty" : fErr;
                    Session.CandidateResults[spec.Key] = postErr;
                    TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", postErr));
                    return;
                }

                var clone = EnsurePrivateGenericNpc(frame, templateNpc, spec.PrivateNpcGuid, spec.PrivateNpcPath,
                    spec.PrivateControllerGuid, viewGuid, spec.EntityGuid);
                if (clone == null)
                {
                    Session.CandidateResults[spec.Key] = "clone-failed";
                    return;
                }

                Session.RegisteredKeys.Add(spec.Key);
                Session.CandidateResults[spec.Key] = "registered-scream-filtered";
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "REGISTERED",
                    "private-controller-filtered-scream=" + ExcavationCandidateCatalog.SpiderBatScreamActionGuid +
                    "; retainedActions=" + (keptGroup + keptUnlock) +
                    "; missingTargetBlocked=" + ExcavationCandidateCatalog.SpiderBatScreamMissingMinionGuid));
            }
        }

        private static void ProcessLostVesselModRebuilt(Frame frame, ExcavationCandidateSpec spec)
        {
            if (!_lostVesselTurkeySafe)
            {
                Session.CandidateResults[spec.Key] = _lostVesselTurkeyReason;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", _lostVesselTurkeyReason));
                return;
            }

            var host = FindAssetSafe(frame, spec.EntityGuid)?.TryCast<GenericNpcEntityData>();
            var controller = FindAssetSafe(frame, spec.ControllerGuid)?.TryCast<AiControllerData>();
            var shellNpc = FindAssetSafe(frame, 70068404651252258L)?.TryCast<NpcGenericData>();
            if (host == null || controller == null || shellNpc == null)
            {
                Session.CandidateResults[spec.Key] = "missing-lost-vessel-core";
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", "missing-lost-vessel-core"));
                return;
            }

            long viewGuid = host.ViewData.Id.Value;
            if (viewGuid == 0L || FindAssetSafe(frame, viewGuid)?.TryCast<EntityViewData>() == null)
            {
                Session.CandidateResults[spec.Key] = "missing-lost-vessel-view:" + viewGuid;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", "missing-view:" + viewGuid));
                return;
            }

            for (int i = 0; i < spec.RequiredSubAssetGuids.Length; ++i)
            {
                long sub = spec.RequiredSubAssetGuids[i];
                if (ExcavationCandidateCatalog.IsKnownStrippedGuid(sub) || FindAssetSafe(frame, sub) == null)
                {
                    Session.CandidateResults[spec.Key] = "missing-sub-asset:" + sub;
                    TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", "missing-sub-asset:" + sub));
                    return;
                }
            }

            var visited = new HashSet<long>();
            if (!VerifyActionContainer(frame, controller.ActionList, visited, out int actCount, out string err) ||
                !VerifyUnlockActions(frame, controller.UnlockActions, visited, out int unlockCount, out err) ||
                actCount + unlockCount <= 0)
            {
                string reason = string.IsNullOrEmpty(err) ? "empty-controller-actions" : err;
                Session.CandidateResults[spec.Key] = reason;
                TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "FAIL", reason));
                return;
            }

            var rebuiltNpc = EnsurePrivateGenericNpc(frame, shellNpc, spec.PrivateNpcGuid, spec.PrivateNpcPath,
                spec.ControllerGuid, viewGuid, spec.EntityGuid);
            if (rebuiltNpc == null)
            {
                Session.CandidateResults[spec.Key] = "rebuild-failed";
                return;
            }

            rebuiltNpc.InteractionData = default;
            rebuiltNpc.AttributeDistributionData = default;
            rebuiltNpc.DefaultAffixGroupOverride = default;
            rebuiltNpc.AppearsInDangerLevels = default;
            rebuiltNpc.DynamicSpawningUnlocksAfter = null;
            rebuiltNpc.DifficultyAffixes = null;
            rebuiltNpc.AdditionalTags?.Clear();
            rebuiltNpc.AdditionalAffixes = new Il2CppStructArray<AssetRefAffixData>(0);
            rebuiltNpc.EnemyType = EnemyType.Normal;
            rebuiltNpc.EnemyCombatStyle = default;
            rebuiltNpc.EnemyFaction = default;
            rebuiltNpc.IgnoreGlobalDefaultAffix = false;
            rebuiltNpc.AffixGroupAdditive = default;
            rebuiltNpc.TeamData = new AssetRefTeamData { Id = new AssetGuid { Value = ExcavationCandidateCatalog.EnemiesTeamGuid } };
            rebuiltNpc.CharacterType = (CharacterType)ExcavationCandidateCatalog.LostVesselCharacterType;

            Session.RegisteredKeys.Add(spec.Key);
            Session.CandidateResults[spec.Key] = "registered-mod-rebuilt";
            TrialRepairLog.Write(ExcavationCandidateCatalog.FormatStructuredCandidateLog(spec, "REGISTERED",
                "Mod 重建; actions=" + (actCount + unlockCount) + "; maggotProj=" + ExcavationCandidateCatalog.PlaguedRangerMaggotProjectileGuid +
                "; turkeyIsolated=" + _lostVesselTurkeySafe + " (" + _lostVesselTurkeyReason + ")"));
        }

        private static void LogMissingPrototypeGaps()
        {
            for (int i = 0; i < ExcavationCandidateCatalog.MissingPrototypes.Length; ++i)
            {
                var gap = ExcavationCandidateCatalog.MissingPrototypes[i];
                TrialRepairLog.Write("[candidate-gap] key=" + gap.Key + " asset=" + gap.AssetName +
                    " entity=" + gap.StrippedEntityGuid + " canRegister=" + gap.CanRegisterOrSpawn +
                    " missing=[" + string.Join("; ", gap.MissingComponents) + "] forbiddenProxies=[" +
                    string.Join(",", gap.ForbiddenProxySubstitutes) + "] reason=" + gap.BlockReason);
            }
        }

        private static void VerifyStandaloneActions(Frame frame)
        {
            for (int i = 0; i < ExcavationCandidateCatalog.StandaloneActionStudies.Length; ++i)
            {
                var study = ExcavationCandidateCatalog.StandaloneActionStudies[i];
                var action = FindAssetSafe(frame, study.ActionGuid)?.TryCast<ActionData>();
                var npc = FindAssetSafe(frame, study.TargetNpcGuid)?.TryCast<NpcData>();
                var ctrl = FindAssetSafe(frame, study.TargetControllerGuid)?.TryCast<AiControllerData>();
                bool deepOk = action != null && VerifyActionRef(frame, study.ActionGuid, new HashSet<long>(), out _);
                bool ok = deepOk && npc != null && ctrl != null;
                TrialRepairLog.Write("[candidate-action-study] action=" + study.ActionName + " (" + study.ActionGuid + ")" +
                    " target=" + study.TargetNpcName + " clip=" + study.ClipName + " dur=" + study.DurationSeconds + "s" +
                    " tracks=" + study.BoneTrackCount + " resolved=" + ok + " injectIntoAi=false note=" + study.Limitations);
            }
        }

        private static NpcHumanoidEnemyData EnsurePrivateHumanoidNpc(Frame frame, NpcHumanoidEnemyData template, ExcavationCandidateSpec spec)
        {
            var existing = frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = spec.PrivateNpcGuid })?.TryCast<NpcHumanoidEnemyData>();
            if (existing != null)
            {
                if (!OwnedAssets.ContainsKey(existing.Pointer) || existing.SpawnRate.RawValue != 0L)
                    throw new InvalidOperationException("Candidate humanoid NPC GUID collision: " + spec.PrivateNpcGuid);
                return existing;
            }

            var clone = DeepClone<NpcHumanoidEnemyData>(frame, template);
            clone.Path = spec.PrivateNpcPath;
            clone.UseRandomGender = false;
            ApplyNoLootNoWorldSpawn(clone);
            clone.Guid = default;

            OwnedAssets[clone.Pointer] = clone;
            frame.AddAsset(clone, new AssetGuid { Value = spec.PrivateNpcGuid });
            return frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = spec.PrivateNpcGuid })?.TryCast<NpcHumanoidEnemyData>();
        }

        private static NpcGenericData EnsurePrivateGenericNpc(
            Frame frame, NpcGenericData template, long privateGuid, string privatePath,
            long controllerGuid, long viewGuid, long entityGuid)
        {
            var existing = frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = privateGuid })?.TryCast<NpcGenericData>();
            if (existing != null)
            {
                if (!OwnedAssets.ContainsKey(existing.Pointer) || existing.SpawnRate.RawValue != 0L)
                    throw new InvalidOperationException("Candidate generic NPC GUID collision: " + privateGuid);
                return existing;
            }

            var clone = DeepClone<NpcGenericData>(frame, template);
            clone.Path = privatePath;
            clone.EntityData = new AssetRefEntityData { Id = new AssetGuid { Value = entityGuid } };
            clone.ControllerData = new AssetRefAiControllerData { Id = new AssetGuid { Value = controllerGuid } };
            clone.ViewDataOverride = new AssetRefEntityViewData { Id = new AssetGuid { Value = viewGuid } };
            ApplyNoLootNoWorldSpawn(clone);
            clone.Guid = default;

            OwnedAssets[clone.Pointer] = clone;
            frame.AddAsset(clone, new AssetGuid { Value = privateGuid });
            return frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = privateGuid })?.TryCast<NpcGenericData>();
        }

        private static AiControllerData EnsureFilteredPrivateController(Frame frame, AiControllerData template, ExcavationCandidateSpec spec)
        {
            var existing = frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = spec.PrivateControllerGuid })?.TryCast<AiControllerData>();
            if (existing != null)
            {
                if (!OwnedAssets.ContainsKey(existing.Pointer))
                    throw new InvalidOperationException("Candidate private controller GUID collision: " + spec.PrivateControllerGuid);
                return existing;
            }

            var clone = DeepClone<AiControllerData>(frame, template);
            clone.Path = spec.PrivateControllerPath;

            var groups = clone.ActionList?.ActionGroups;
            if (groups != null)
            {
                for (int i = 0; i < groups.Length; ++i)
                {
                    var group = groups[i];
                    if (group?.Actions == null) continue;
                    var before = group.Actions;
                    var keep = before.Where(a => KeepSelection(spec, a)).ToArray();
                    if (keep.Length != before.Length)
                        SetGroupActions(groups, i, BuildActionArray(keep));
                }
            }

            if (clone.UnlockActions?.Actions != null)
            {
                var unlocks = clone.UnlockActions.Actions;
                var keptUnlocks = unlocks.Where(u => u != null && KeepSelection(spec, u.Action)).ToArray();
                if (keptUnlocks.Length != unlocks.Length)
                    clone.UnlockActions.Actions = BuildUnlockArray(keptUnlocks);
            }

            if (ContainsAnyFilteredAction(clone, spec))
                throw new InvalidOperationException("Filtered action remained on private controller: " + spec.Key);

            clone.Guid = default;
            OwnedAssets[clone.Pointer] = clone;
            frame.AddAsset(clone, new AssetGuid { Value = spec.PrivateControllerGuid });
            return frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = spec.PrivateControllerGuid })?.TryCast<AiControllerData>();
        }

        private static bool KeepSelection(ExcavationCandidateSpec spec, ActionSelection sel)
        {
            if (sel == null) return false;
            var combos = sel.ComboParams == null
                ? Array.Empty<long>()
                : sel.ComboParams.Select(c => c.Action.Id.Value);
            return ExcavationCandidateCatalog.ShouldKeepActionSelection(spec, sel.Data.Id.Value, combos);
        }

        private static bool ContainsAnyFilteredAction(AiControllerData controller, ExcavationCandidateSpec spec)
        {
            if (controller.ActionList?.ActionGroups != null)
            {
                foreach (var group in controller.ActionList.ActionGroups)
                {
                    if (group?.Actions == null) continue;
                    foreach (var a in group.Actions)
                        if (a != null && !KeepSelection(spec, a))
                            return true;
                }
            }
            if (controller.UnlockActions?.Actions != null)
            {
                foreach (var u in controller.UnlockActions.Actions)
                    if (u?.Action != null && !KeepSelection(spec, u.Action))
                        return true;
            }
            return false;
        }

        private static bool VerifyGenericPairedClosure(
            Frame frame, GenericNpcEntityData host, out bool hasCombatAction, AiControllerData controller)
        {
            hasCombatAction = false;
            if (host == null) return false;

            if (host.OptionalBackstabPairedActions.Id.Value != 0L &&
                (ExcavationCandidateCatalog.IsKnownStrippedGuid(host.OptionalBackstabPairedActions.Id.Value) ||
                 FindAssetSafe(frame, host.OptionalBackstabPairedActions.Id.Value) == null))
                return false;
            if (host.OptionalRipostePairedActions.Id.Value != 0L &&
                (ExcavationCandidateCatalog.IsKnownStrippedGuid(host.OptionalRipostePairedActions.Id.Value) ||
                 FindAssetSafe(frame, host.OptionalRipostePairedActions.Id.Value) == null))
                return false;

            if (controller?.ActionList?.ActionGroups != null)
            {
                foreach (var g in controller.ActionList.ActionGroups)
                {
                    if (g?.Actions == null) continue;
                    foreach (var a in g.Actions)
                        if (a != null && a.Data.Id.Value != 0L) { hasCombatAction = true; break; }
                    if (hasCombatAction) break;
                }
            }
            if (!hasCombatAction && controller?.UnlockActions?.Actions != null)
            {
                foreach (var u in controller.UnlockActions.Actions)
                    if (u?.Action != null && u.Action.Data.Id.Value != 0L) { hasCombatAction = true; break; }
            }
            return true;
        }

        private static void ApplyNoLootNoWorldSpawn(NpcData npc)
        {
            npc.SpawnRate = new FP { RawValue = 0L };
            npc.NativeRegions = new Il2CppSystem.Collections.Generic.List<GameplayBalanceRegions>();
            var emptyLoot = new Il2CppStructArray<AssetRefLootSourceData>(0);
            ClearLoot(npc, "LootCollection", emptyLoot);
            ClearLoot(npc, "LootCollectionTwoPlayer", emptyLoot);
            ClearLoot(npc, "LootCollectionThreePlayer", emptyLoot);
            ClearLoot(npc, "LootCollectionFourPlayer", emptyLoot);
        }

        private static T DeepClone<T>(Frame frame, AssetObject source) where T : AssetObject
        {
            var serializer = frame.Context.AssetSerializer;
            var bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, source);
            var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
            var clone = clones?.Length == 1 ? clones[0]?.TryCast<T>() : null;
            if (clone == null || clone.Pointer == source.Pointer)
                throw new InvalidOperationException("Deep clone failed for " + typeof(T).Name + ":" + source.Guid.Value);
            return clone;
        }

        private static void ClearLoot(NpcData npc, string fieldName, Il2CppStructArray<AssetRefLootSourceData> empty)
        {
            var outer = IL2CPP.il2cpp_class_get_field_from_name(Il2CppClassPointerStore<NpcData>.NativeClassPtr, fieldName);
            var lootClass = Il2CppClassPointerStore<LootSource>.NativeClassPtr;
            var inner = IL2CPP.il2cpp_class_get_field_from_name(lootClass, "Sources");
            uint alignment = 0;
            var size = IL2CPP.il2cpp_class_value_size(lootClass, ref alignment);
            if (outer == IntPtr.Zero || inner == IntPtr.Zero || size <= 0 || !IL2CPP.il2cpp_class_is_valuetype(lootClass))
                throw new InvalidOperationException("NPC loot field ABI is incompatible: " + fieldName);
            var innerOffset = checked((int)IL2CPP.il2cpp_field_get_offset(inner)) - 2 * IntPtr.Size;
            if (innerOffset < 0 || innerOffset + IntPtr.Size > size)
                throw new InvalidOperationException("NPC loot source offset is invalid.");
            var offset = checked((int)IL2CPP.il2cpp_field_get_offset(outer) + innerOffset);
            IL2CPP.il2cpp_gc_wbarrier_set_field(npc.Pointer, IntPtr.Add(npc.Pointer, offset), empty.Pointer);
        }

        private static Il2CppReferenceArray<ActionSelection> BuildActionArray(ActionSelection[] actions)
        {
            var result = new Il2CppReferenceArray<ActionSelection>(actions.Length);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(result.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("Action reference array ABI is incompatible.");
            for (int i = 0; i < actions.Length; ++i)
            {
                var target = IntPtr.Add(result.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(result.Pointer, target, actions[i].Pointer);
            }
            return result;
        }

        private static Il2CppReferenceArray<UnlockActionSelection> BuildUnlockArray(UnlockActionSelection[] unlocks)
        {
            var result = new Il2CppReferenceArray<UnlockActionSelection>(unlocks.Length);
            var klass = Il2CppClassPointerStore<UnlockActionSelection>.NativeClassPtr;
            uint alignment = 0;
            var size = IL2CPP.il2cpp_class_value_size(klass, ref alignment);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(result.Pointer));
            var levelField = IL2CPP.il2cpp_class_get_field_from_name(klass, "MinLevel");
            var actionField = IL2CPP.il2cpp_class_get_field_from_name(klass, "Action");
            if (levelField == IntPtr.Zero || actionField == IntPtr.Zero || size <= 0 || size != elementSize ||
                !IL2CPP.il2cpp_class_is_valuetype(klass))
                throw new InvalidOperationException("Unlock action array ABI is incompatible.");
            var levelOffset = checked((int)IL2CPP.il2cpp_field_get_offset(levelField)) - 2 * IntPtr.Size;
            var actionOffset = checked((int)IL2CPP.il2cpp_field_get_offset(actionField)) - 2 * IntPtr.Size;
            for (int i = 0; i < unlocks.Length; ++i)
            {
                var item = unlocks[i];
                var element = IntPtr.Add(result.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                Marshal.WriteByte(IntPtr.Add(element, levelOffset), item.MinLevel);
                IL2CPP.il2cpp_gc_wbarrier_set_field(result.Pointer, IntPtr.Add(element, actionOffset), item.Action.Pointer);
            }
            return result;
        }

        private static void SetGroupActions(Il2CppReferenceArray<ActionSelectionGroup> groups, int index, Il2CppReferenceArray<ActionSelection> actions)
        {
            var groupClass = Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            uint alignment = 0;
            var valueSize = IL2CPP.il2cpp_class_value_size(groupClass, ref alignment);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(groups.Pointer));
            var field = IL2CPP.il2cpp_class_get_field_from_name(groupClass, "Actions");
            if (field == IntPtr.Zero || valueSize <= 0 || valueSize != elementSize || !IL2CPP.il2cpp_class_is_valuetype(groupClass))
                throw new InvalidOperationException("Action group array ABI is incompatible.");
            var offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
            var target = IntPtr.Add(groups.Pointer, checked(4 * IntPtr.Size + index * elementSize + offset));
            IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer, target, actions.Pointer);
        }

        private static bool VerifyWeaponAndActions(Frame frame, long weaponGuid, HashSet<long> visited, out string err)
        {
            var weapon = FindAssetSafe(frame, weaponGuid)?.TryCast<EnemyWeaponData>();
            if (weapon == null) { err = "missing-weapon:" + weaponGuid; return false; }
            long colliderGuid = weapon.WeaponCollider.Id.Value;
            if (colliderGuid != 0L)
            {
                var wc = FindAssetSafe(frame, colliderGuid)?.TryCast<WeaponColliderData>();
                if (wc == null || wc.Colliders == null)
                {
                    err = "missing-weapon-collider:" + colliderGuid;
                    return false;
                }
            }
            return VerifyActionContainer(frame, weapon.ActionList, visited, out _, out err) &&
                   VerifyUnlockActions(frame, weapon.UnlockActions, visited, out _, out err) &&
                   VerifyActionRef(frame, weapon.RecoilReaction.Id.Value, visited, out err) &&
                   VerifyActionRef(frame, weapon.ParriedHitReaction.Id.Value, visited, out err);
        }

        private static bool VerifyActionContainer(Frame frame, ActionListContainer container, HashSet<long> visited, out int actionCount, out string err)
        {
            actionCount = 0;
            if (container?.ActionGroups == null) { err = ""; return true; }
            foreach (var group in container.ActionGroups)
            {
                if (group?.Actions == null) continue;
                foreach (var sel in group.Actions)
                {
                    if (sel == null) continue;
                    if (!VerifyActionRef(frame, sel.Data.Id.Value, visited, out err)) return false;
                    if (sel.Data.Id.Value != 0L) actionCount++;
                    if (sel.ComboParams != null)
                    {
                        foreach (var combo in sel.ComboParams)
                            if (!VerifyActionRef(frame, combo.Action.Id.Value, visited, out err)) return false;
                    }
                }
            }
            err = "";
            return true;
        }

        private static bool VerifyUnlockActions(Frame frame, UnlockActionListContainer unlocks, HashSet<long> visited, out int actionCount, out string err)
        {
            actionCount = 0;
            if (unlocks?.Actions == null) { err = ""; return true; }
            foreach (var u in unlocks.Actions)
            {
                if (u?.Action == null) continue;
                if (!VerifyActionRef(frame, u.Action.Data.Id.Value, visited, out err)) return false;
                if (u.Action.Data.Id.Value != 0L) actionCount++;
            }
            err = "";
            return true;
        }

        private static bool VerifyActionRef(Frame frame, long actionGuid, HashSet<long> visited, out string err)
        {
            if (actionGuid == 0L) { err = ""; return true; }
            if (ExcavationCandidateCatalog.IsKnownStrippedGuid(actionGuid))
            {
                err = "stripped-action:" + actionGuid;
                return false;
            }
            if (!visited.Add(actionGuid)) { err = ""; return true; }

            var action = FindAssetSafe(frame, actionGuid)?.TryCast<ActionData>();
            if (action == null)
            {
                err = "missing-action:" + actionGuid;
                return false;
            }

            var melee = action.TryCast<MeleeAttackDataBase>();
            if (melee != null)
            {
                if (!VerifyActionRef(frame, melee.AutoFollowupAction.Id.Value, visited, out err)) return false;
                if (!VerifyActionRef(frame, melee.RecoilReaction.Id.Value, visited, out err)) return false;
                if (!VerifyActionRef(frame, melee.ParriedHitReaction.Id.Value, visited, out err)) return false;
            }

            var timeline = action.TimelineData;
            if (timeline != null)
            {
                if (timeline.WeaponColliders != null)
                {
                    foreach (var wc in timeline.WeaponColliders)
                    {
                        if (wc == null) continue;
                        long colId = wc.ColliderIdRef.Id.Value;
                        if (colId != 0L && (ExcavationCandidateCatalog.IsKnownStrippedGuid(colId) || FindAssetSafe(frame, colId) == null))
                        {
                            err = "missing-timeline-weapon-collider-id:" + colId;
                            return false;
                        }
                    }
                }
                if (timeline.SpawnMinionEvents != null)
                {
                    foreach (var evt in timeline.SpawnMinionEvents)
                    {
                        if (evt == null) continue;
                        long minion = evt.MinionToSpawn.Id.Value;
                        long spawnAct = evt.ActionToPlayOnSpawn.Id.Value;
                        if (minion != 0L && (ExcavationCandidateCatalog.IsKnownStrippedGuid(minion) || FindAssetSafe(frame, minion)?.TryCast<NpcData>() == null))
                        {
                            err = "missing-spawn-minion:" + minion;
                            return false;
                        }
                        if (!VerifyActionRef(frame, spawnAct, visited, out err)) return false;
                    }
                }
                if (timeline.SpawnEntityEvents != null)
                {
                    foreach (var evt in timeline.SpawnEntityEvents)
                    {
                        if (evt == null) continue;
                        long ent = evt.entityToSpawn.Id.Value;
                        if (ent != 0L && (ExcavationCandidateCatalog.IsKnownStrippedGuid(ent) || FindAssetSafe(frame, ent) == null))
                        {
                            err = "missing-spawn-entity:" + ent;
                            return false;
                        }
                    }
                }
                if (timeline.ProjectileEvents != null)
                {
                    foreach (var evt in timeline.ProjectileEvents)
                    {
                        if (evt == null) continue;
                        long proj = evt.OverrideProjectile.Id.Value;
                        if (proj != 0L && (ExcavationCandidateCatalog.IsKnownStrippedGuid(proj) || FindAssetSafe(frame, proj) == null))
                        {
                            err = "missing-projectile:" + proj;
                            return false;
                        }
                    }
                }
            }

            err = "";
            return true;
        }

        private static AssetObject FindAssetSafe(Frame frame, long guid)
        {
            if (frame == null || guid == 0L) return null;
            var ag = new AssetGuid { Value = guid };
            return frame.DynamicAssetDB?.FindAsset(ag) ?? frame.Context?.ResourceManager?.GetAsset(ag);
        }
    }
}
