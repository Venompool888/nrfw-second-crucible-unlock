using System;
using System.Collections.Generic;
using System.Globalization;

namespace SandboxTools
{
    public enum CaretakerPreflightStage
    {
        None = 0,
        Isolation = 1,
        Npc = 2,
        Entity = 3,
        View = 4,
        Controller = 5,
        Actions = 6,
        Followups = 7,
        Spawns = 8,
        Projectiles = 9,
        Colliders = 10,
        HitDeath = 11,
    }

    public sealed class CaretakerNpcSnapshot
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public bool IsHumanoid { get; init; }
        public long EntityGuid { get; init; }
        public long ControllerGuid { get; init; }
        public long ViewDataOverrideGuid { get; init; }
        public long TeamGuid { get; init; }
        public long InteractionGuid { get; init; }
    }

    public sealed class CaretakerEntitySnapshot
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public bool IsHumanoid { get; init; }
        public long ViewDataGuid { get; init; }
        public long DamageResolverGuid { get; init; }
        public bool HasCollisionShape { get; init; }
        public int DamageReceiverCount { get; init; }
    }

    public sealed class CaretakerControllerSnapshot
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public bool IsHumanoid { get; init; }
        public long MainWeaponGuid { get; init; }
        public long OffhandWeaponGuid { get; init; }
        public long[] ActionGuids { get; init; } = Array.Empty<long>();
    }

    public sealed class CaretakerViewSnapshot
    {
        public long ViewGuid { get; init; }
        public string ViewName { get; init; } = "";
        public bool ExistsInSimulation { get; init; }
        public bool WrapperLoaded { get; init; }
        public bool PrefabResolved { get; init; }
        public bool IsRootInstantiated { get; init; } = true;
        public string PrefabName { get; init; } = "";
        public string AvatarName { get; init; } = "";
    }

    public readonly struct CaretakerMinionSpawnRef
    {
        public long MinionNpcGuid { get; }
        public long ActionOnSpawnGuid { get; }

        public CaretakerMinionSpawnRef(long minionNpcGuid, long actionOnSpawnGuid)
        {
            MinionNpcGuid = minionNpcGuid;
            ActionOnSpawnGuid = actionOnSpawnGuid;
        }
    }

    public sealed class CaretakerActionSnapshot
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public long[] FollowupActionGuids { get; init; } = Array.Empty<long>();
        public long[] SpawnEntityGuids { get; init; } = Array.Empty<long>();
        public CaretakerMinionSpawnRef[] SpawnMinions { get; init; } = Array.Empty<CaretakerMinionSpawnRef>();
        public long[] ProjectileGuids { get; init; } = Array.Empty<long>();
    }

    public sealed class CaretakerDamageResolverSnapshot
    {
        public long Guid { get; init; }
        public long DefaultHitReactionGuid { get; init; }
        public long StaggerHitReactionGuid { get; init; }
        public long DeathHitReactionGuid { get; init; }
    }

    public interface ICaretakerAssetReader
    {
        bool IsGuidStripped(long guid);
        CaretakerNpcSnapshot ReadNpc(long npcGuid);
        CaretakerEntitySnapshot ReadEntity(long entityGuid);
        CaretakerControllerSnapshot ReadController(long controllerGuid);
        CaretakerViewSnapshot ReadView(long viewGuid);
        CaretakerActionSnapshot ReadAction(long actionGuid);
        bool ProjectileExists(long projectileGuid);
        CaretakerDamageResolverSnapshot ReadDamageResolver(long damageResolverGuid);
    }

    public sealed class CaretakerPreflightResult
    {
        public string Key { get; init; } = CreepHeartCaretakerPolicy.CandidateKey;
        public long NpcGuid { get; init; }
        public string NpcDisplay { get; init; } = "";
        public string ViewDisplay { get; init; } = "";
        public string AvatarDisplay { get; init; } = "";
        public string CostumeDisplay { get; init; } = CreepHeartCaretakerPolicy.ExpectedCostumeSummary;
        public bool Passed { get; init; }
        public CaretakerPreflightStage FailedStage { get; init; }
        public string Reason { get; init; } = "";
        public long MissingGuid { get; init; }
        public int CheckedActions { get; init; }
        public int CheckedSpawns { get; init; }
    }

    public enum CaretakerRequestKind
    {
        Preflight = 1,
        SoloSpawn = 2,
        SoloClear = 3,
    }

    public readonly struct CaretakerSessionContext
    {
        public bool IsConfirmedReady { get; }
        public bool IsOfflineSolo { get; }
        public bool IsVerifiedFrame { get; }
        public int PlayerConnectedCount { get; }
        public long SessionGeneration { get; }
        public IntPtr GamePointer { get; }
        public IntPtr StoragePointer { get; }

        public CaretakerSessionContext(
            bool isConfirmedReady,
            bool isOfflineSolo,
            bool isVerifiedFrame,
            int playerConnectedCount,
            long sessionGeneration,
            IntPtr gamePointer,
            IntPtr storagePointer)
        {
            IsConfirmedReady = isConfirmedReady;
            IsOfflineSolo = isOfflineSolo;
            IsVerifiedFrame = isVerifiedFrame;
            PlayerConnectedCount = playerConnectedCount;
            SessionGeneration = sessionGeneration;
            GamePointer = gamePointer;
            StoragePointer = storagePointer;
        }
    }

    public readonly struct CaretakerSimRequest
    {
        public long RequestId { get; }
        public CaretakerRequestKind Kind { get; }
        public long SessionGeneration { get; }

        public CaretakerSimRequest(long requestId, CaretakerRequestKind kind, long sessionGeneration)
        {
            RequestId = requestId;
            Kind = kind;
            SessionGeneration = sessionGeneration;
        }
    }

    public sealed class ActiveCaretakerSession
    {
        public long SessionGeneration { get; init; }
        public ulong PrimaryEntityRaw { get; init; }
        public List<ulong> DerivativeEntityRaws { get; } = new List<ulong>();
        public bool PrimaryDeadOrGone { get; set; }
        public int DerivativesObserved { get; set; }
        public int DerivativesCleared { get; set; }
        public int RemainingAliveCount => (PrimaryDeadOrGone ? 0 : 1) + DerivativeEntityRaws.Count;
    }

    public static class CreepHeartCaretakerPolicy
    {
        public const string CandidateKey = "creep_heart_caretaker";
        public const string CaretakerStateAppDomainKey = "NRFW.SandboxTools.CaretakerState";

        public const string NpcAssetName = "npcCreepHeartCareTaker";
        public const long CaretakerNpcGuid = 582667508322402530L;
        public const long CaretakerEntityGuid = 2643158226147480645L;
        public const long CaretakerControllerGuid = 1652246230964923525L;
        public const int ExpectedMinAiActions = 4;

        public const long CaretakerSuicideActionGuid = 1001111054044793687L;
        public const long CaretakerBlowActionGuid = 1011571584990253477L;
        public const long RabbitSkeetoNpcGuid = 2457699257555279187L;
        public const long TentaclePopupEntityGuid = 1999764700697118155L;

        public const string ExpectedViewPrefabName = "creepHeartCaretakerViewVariant";
        public const string ExpectedAvatarName = "creepHeartAvatar";
        public const string ExpectedCostumeSummary = "generic-no-wearables";

        // Strictly isolated ordinary purification target (must never be confused or modified)
        public const long PurificationCreepHeartNpcGuid = 4431545171010993718L;
        public const long PurificationCreepHeartEntityGuid = 4285790942690887767L;
        public const string PurificationCreepHeartViewName = "creepHeartView";

        private static readonly HashSet<long> KnownStrippedGuids = new HashSet<long>
        {
            64114430064722272L,
            554568190610494349L,
            4463375776384680325L,
            4245833712652552824L,
            936029276717033294L,
            1171047213681603186L,
            2082453292890251050L,
            832125499977927697L,
        };

        public static bool IsKnownStrippedGuid(long guid) => guid != 0 && KnownStrippedGuids.Contains(guid);

        public static string FormatStructuredLog(string op, CaretakerPreflightResult r, string overrideResult = null, string overrideReason = null)
        {
            string safeOp = Sanitize(op, "preflight");
            string key = Sanitize(r?.Key, CandidateKey);
            string npc = Sanitize(r?.NpcDisplay, NpcAssetName + ":" + CaretakerNpcGuid);
            string view = Sanitize(r?.ViewDisplay, ExpectedViewPrefabName);
            string avatar = Sanitize(r?.AvatarDisplay, ExpectedAvatarName);
            string costume = Sanitize(r?.CostumeDisplay, ExpectedCostumeSummary);
            string result = Sanitize(overrideResult ?? (r?.Passed == true ? "pass" : "fail"), "fail");
            string reason = Sanitize(overrideReason ?? r?.Reason, "-");
            return string.Create(
                CultureInfo.InvariantCulture,
                $"[caretaker] op={safeOp} key={key} npc={npc} view={view} avatar={avatar} costume={costume} result={result} reason={reason}");
        }

        private static string Sanitize(string v, string fallback) =>
            string.IsNullOrWhiteSpace(v) ? fallback : v.Trim().Replace('\r', '_').Replace('\n', '_').Replace(' ', '_');

        public static CaretakerPreflightResult Verify(ICaretakerAssetReader reader)
        {
            string npcDisplay = NpcAssetName + ":" + CaretakerNpcGuid;
            if (reader == null)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Npc, "null-reader", 0L);
            }
            if (reader.IsGuidStripped(CaretakerNpcGuid) || IsKnownStrippedGuid(CaretakerNpcGuid))
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Npc, "stripped-npc-guid", CaretakerNpcGuid);
            }

            // 1. NPC + Isolation against ordinary purification npcCreepHeart
            CaretakerNpcSnapshot npc = reader.ReadNpc(CaretakerNpcGuid);
            if (npc == null || npc.Guid != CaretakerNpcGuid)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Npc, "npc-missing-or-mismatch", CaretakerNpcGuid);
            }
            if (npc.Guid == PurificationCreepHeartNpcGuid || npc.EntityGuid == PurificationCreepHeartEntityGuid)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Isolation, "purification-creep-heart-contamination", npc.Guid);
            }
            if (npc.InteractionGuid != 0)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Isolation, "forbidden-interaction-data-present", npc.InteractionGuid);
            }
            if (npc.IsHumanoid)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Npc, "caretaker-must-be-generic-npc", npc.Guid);
            }
            if (npc.TeamGuid <= 0)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Npc, "npc-missing-team", npc.Guid);
            }
            if (npc.EntityGuid != CaretakerEntityGuid || npc.ControllerGuid != CaretakerControllerGuid)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Npc, "npc-entity-or-controller-mismatch", npc.Guid);
            }

            // 2. Entity
            if (reader.IsGuidStripped(npc.EntityGuid) || IsKnownStrippedGuid(npc.EntityGuid))
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Entity, "stripped-entity-guid", npc.EntityGuid);
            }
            CaretakerEntitySnapshot entity = reader.ReadEntity(npc.EntityGuid);
            if (entity == null || entity.Guid != CaretakerEntityGuid)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Entity, "entity-missing", npc.EntityGuid);
            }
            if (entity.IsHumanoid)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Entity, "entity-must-be-generic", entity.Guid);
            }
            long effectiveViewGuid = npc.ViewDataOverrideGuid > 0 ? npc.ViewDataOverrideGuid : entity.ViewDataGuid;
            if (effectiveViewGuid <= 0)
            {
                return Fail(npcDisplay, null, CaretakerPreflightStage.Entity, "entity-missing-view-data", entity.Guid);
            }

            // 3. View (strictly isolated from purification creepHeartView)
            CaretakerViewSnapshot view = reader.ReadView(effectiveViewGuid);
            if (view == null || !view.ExistsInSimulation)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.View, "simulation-view-missing", effectiveViewGuid);
            }
            if (!view.WrapperLoaded || !view.PrefabResolved)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.View, "unity-view-wrapper-or-prefab-unresolved", effectiveViewGuid);
            }
            if (string.Equals(view.PrefabName, PurificationCreepHeartViewName, StringComparison.OrdinalIgnoreCase))
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Isolation, "forbidden-purification-view-prefab", effectiveViewGuid);
            }
            if (!string.Equals(view.PrefabName, ExpectedViewPrefabName, StringComparison.Ordinal))
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.View, "wrong-view-prefab-root", effectiveViewGuid);
            }
            if ((view.IsRootInstantiated || !string.IsNullOrEmpty(view.AvatarName)) &&
                !string.Equals(view.AvatarName, ExpectedAvatarName, StringComparison.Ordinal))
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.View, "wrong-avatar", effectiveViewGuid);
            }

            // 4. Generic Controller (4 AI actions, 0 Humanoid weapons)
            if (reader.IsGuidStripped(npc.ControllerGuid) || IsKnownStrippedGuid(npc.ControllerGuid))
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Controller, "stripped-controller-guid", npc.ControllerGuid);
            }
            CaretakerControllerSnapshot controller = reader.ReadController(npc.ControllerGuid);
            if (controller == null || controller.Guid != CaretakerControllerGuid)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Controller, "controller-missing", npc.ControllerGuid);
            }
            if (controller.IsHumanoid || controller.MainWeaponGuid != 0 || controller.OffhandWeaponGuid != 0)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Controller, "generic-controller-humanoid-mismatch", controller.Guid);
            }

            var seedActions = new List<long>();
            if (controller.ActionGuids != null)
            {
                for (int i = 0; i < controller.ActionGuids.Length; i++)
                {
                    if (controller.ActionGuids[i] > 0) seedActions.Add(controller.ActionGuids[i]);
                }
            }
            if (seedActions.Count < ExpectedMinAiActions)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Controller, "caretaker-ai-actions-below-4", controller.Guid);
            }
            if (!seedActions.Contains(CaretakerSuicideActionGuid))
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Controller, "missing-suicide-ai-action", CaretakerSuicideActionGuid);
            }
            if (!seedActions.Contains(CaretakerBlowActionGuid))
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Controller, "missing-blow-ai-action", CaretakerBlowActionGuid);
            }

            // 5. Actions & Follow-ups + 6. Derivative Spawns (npcRabbitSkeeto + tentaclePopupEntityData)
            var visitedActions = new HashSet<long>();
            var queue = new Queue<(long Guid, bool IsFollowup)>();
            for (int i = 0; i < seedActions.Count; i++) queue.Enqueue((seedActions[i], false));

            int checkedActions = 0;
            int checkedSpawns = 0;
            bool verifiedRabbitSkeeto = false;
            bool verifiedTentaclePopup = false;

            while (queue.Count > 0)
            {
                var (actionGuid, isFollowup) = queue.Dequeue();
                if (actionGuid <= 0 || !visitedActions.Add(actionGuid)) continue;

                if (reader.IsGuidStripped(actionGuid) || IsKnownStrippedGuid(actionGuid))
                {
                    return Fail(npcDisplay, view, isFollowup ? CaretakerPreflightStage.Followups : CaretakerPreflightStage.Actions,
                        "stripped-action-guid", actionGuid);
                }

                CaretakerActionSnapshot action = reader.ReadAction(actionGuid);
                if (action == null || action.Guid != actionGuid)
                {
                    return Fail(npcDisplay, view, isFollowup ? CaretakerPreflightStage.Followups : CaretakerPreflightStage.Actions,
                        isFollowup ? "missing-followup-action" : "missing-action", actionGuid);
                }
                checkedActions++;

                if (action.FollowupActionGuids != null)
                {
                    for (int i = 0; i < action.FollowupActionGuids.Length; i++)
                    {
                        long f = action.FollowupActionGuids[i];
                        if (f > 0 && !visitedActions.Contains(f)) queue.Enqueue((f, true));
                    }
                }

                if (action.SpawnEntityGuids != null)
                {
                    for (int i = 0; i < action.SpawnEntityGuids.Length; i++)
                    {
                        long spawnEntityGuid = action.SpawnEntityGuids[i];
                        if (spawnEntityGuid <= 0) continue;
                        if (reader.IsGuidStripped(spawnEntityGuid) || IsKnownStrippedGuid(spawnEntityGuid))
                        {
                            return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "stripped-spawn-entity-guid", spawnEntityGuid);
                        }
                        CaretakerEntitySnapshot spawnedEnt = reader.ReadEntity(spawnEntityGuid);
                        if (spawnedEnt == null || spawnedEnt.Guid != spawnEntityGuid)
                        {
                            return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "missing-spawn-entity", spawnEntityGuid);
                        }
                        if (spawnedEnt.ViewDataGuid > 0)
                        {
                            CaretakerViewSnapshot sv = reader.ReadView(spawnedEnt.ViewDataGuid);
                            if (sv == null || !sv.ExistsInSimulation)
                            {
                                return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "missing-spawn-entity-view", spawnedEnt.ViewDataGuid);
                            }
                        }
                        if (spawnEntityGuid == TentaclePopupEntityGuid) verifiedTentaclePopup = true;
                        checkedSpawns++;
                    }
                }

                if (action.SpawnMinions != null)
                {
                    for (int i = 0; i < action.SpawnMinions.Length; i++)
                    {
                        CaretakerMinionSpawnRef m = action.SpawnMinions[i];
                        if (m.MinionNpcGuid > 0)
                        {
                            if (reader.IsGuidStripped(m.MinionNpcGuid) || IsKnownStrippedGuid(m.MinionNpcGuid))
                            {
                                return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "stripped-spawn-minion-guid", m.MinionNpcGuid);
                            }
                            CaretakerNpcSnapshot minionNpc = reader.ReadNpc(m.MinionNpcGuid);
                            if (minionNpc == null || minionNpc.Guid != m.MinionNpcGuid)
                            {
                                return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "missing-spawn-minion-npc", m.MinionNpcGuid);
                            }
                            CaretakerEntitySnapshot minionEnt = reader.ReadEntity(minionNpc.EntityGuid);
                            if (minionEnt == null || minionEnt.Guid != minionNpc.EntityGuid)
                            {
                                return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "missing-spawn-minion-entity", minionNpc.EntityGuid);
                            }
                            if (m.MinionNpcGuid == RabbitSkeetoNpcGuid) verifiedRabbitSkeeto = true;
                            checkedSpawns++;
                        }
                        if (m.ActionOnSpawnGuid > 0)
                        {
                            if (reader.IsGuidStripped(m.ActionOnSpawnGuid) || IsKnownStrippedGuid(m.ActionOnSpawnGuid))
                            {
                                return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "stripped-spawn-action-guid", m.ActionOnSpawnGuid);
                            }
                            if (!visitedActions.Contains(m.ActionOnSpawnGuid)) queue.Enqueue((m.ActionOnSpawnGuid, true));
                        }
                    }
                }

                if (action.ProjectileGuids != null)
                {
                    for (int i = 0; i < action.ProjectileGuids.Length; i++)
                    {
                        long proj = action.ProjectileGuids[i];
                        if (proj <= 0) continue;
                        if (reader.IsGuidStripped(proj) || IsKnownStrippedGuid(proj) || !reader.ProjectileExists(proj))
                        {
                            return Fail(npcDisplay, view, CaretakerPreflightStage.Projectiles, "missing-or-stripped-projectile", proj);
                        }
                    }
                }
            }

            if (!verifiedRabbitSkeeto)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "missing-required-rabbit-skeeto-spawn", RabbitSkeetoNpcGuid);
            }
            if (!verifiedTentaclePopup)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.Spawns, "missing-required-tentacle-popup-spawn", TentaclePopupEntityGuid);
            }

            // 7. Hit / Death (Generic path: collision or damage receiver required; resolver reactions verified if present)
            if (!entity.HasCollisionShape && entity.DamageReceiverCount <= 0)
            {
                return Fail(npcDisplay, view, CaretakerPreflightStage.HitDeath, "entity-missing-collision-or-damage-receiver", entity.Guid);
            }
            if (entity.DamageResolverGuid > 0)
            {
                if (reader.IsGuidStripped(entity.DamageResolverGuid))
                {
                    return Fail(npcDisplay, view, CaretakerPreflightStage.HitDeath, "stripped-damage-resolver", entity.DamageResolverGuid);
                }
                CaretakerDamageResolverSnapshot resolver = reader.ReadDamageResolver(entity.DamageResolverGuid);
                if (resolver == null || resolver.Guid != entity.DamageResolverGuid)
                {
                    return Fail(npcDisplay, view, CaretakerPreflightStage.HitDeath, "damage-resolver-unreadable", entity.DamageResolverGuid);
                }
                if (!VerifyReactionIfSet(resolver.DefaultHitReactionGuid, reader, out long missingHit))
                    return Fail(npcDisplay, view, CaretakerPreflightStage.HitDeath, "missing-default-hit-reaction", missingHit);
                if (!VerifyReactionIfSet(resolver.StaggerHitReactionGuid, reader, out long missingStag))
                    return Fail(npcDisplay, view, CaretakerPreflightStage.HitDeath, "missing-stagger-hit-reaction", missingStag);
                if (!VerifyReactionIfSet(resolver.DeathHitReactionGuid, reader, out long missingDeath))
                    return Fail(npcDisplay, view, CaretakerPreflightStage.HitDeath, "missing-death-hit-reaction", missingDeath);
            }

            string avatarDisplay = !string.IsNullOrWhiteSpace(view.AvatarName)
                ? view.AvatarName
                : (view.IsRootInstantiated ? ExpectedAvatarName : "deferred:" + ExpectedAvatarName);

            return new CaretakerPreflightResult
            {
                Key = CandidateKey,
                NpcGuid = CaretakerNpcGuid,
                NpcDisplay = npcDisplay,
                ViewDisplay = view.ViewGuid + ":" + view.PrefabName,
                AvatarDisplay = avatarDisplay,
                CostumeDisplay = ExpectedCostumeSummary,
                Passed = true,
                FailedStage = CaretakerPreflightStage.None,
                Reason = "ok",
                CheckedActions = checkedActions,
                CheckedSpawns = checkedSpawns,
            };
        }

        private static bool VerifyReactionIfSet(long guid, ICaretakerAssetReader reader, out long missingGuid)
        {
            if (guid <= 0)
            {
                missingGuid = 0L;
                return true;
            }
            if (reader.IsGuidStripped(guid) || IsKnownStrippedGuid(guid) || reader.ReadAction(guid) == null)
            {
                missingGuid = guid;
                return false;
            }
            missingGuid = 0L;
            return true;
        }

        private static CaretakerPreflightResult Fail(
            string npcDisplay,
            CaretakerViewSnapshot view,
            CaretakerPreflightStage stage,
            string reason,
            long missingGuid)
        {
            return new CaretakerPreflightResult
            {
                Key = CandidateKey,
                NpcGuid = CaretakerNpcGuid,
                NpcDisplay = npcDisplay,
                ViewDisplay = view != null ? view.ViewGuid + ":" + (string.IsNullOrEmpty(view.PrefabName) ? "-" : view.PrefabName) : ExpectedViewPrefabName,
                AvatarDisplay = view != null && !string.IsNullOrEmpty(view.AvatarName) ? view.AvatarName : ExpectedAvatarName,
                CostumeDisplay = ExpectedCostumeSummary,
                Passed = false,
                FailedStage = stage,
                Reason = missingGuid != 0 ? reason + ":" + missingGuid : reason,
                MissingGuid = missingGuid,
            };
        }
    }

    public sealed class CaretakerSandboxStateMachine
    {
        private readonly HashSet<long> _consumedRequestIds = new HashSet<long>();

        public long CurrentSessionGeneration { get; private set; }
        public IntPtr BoundGamePointer { get; private set; }
        public IntPtr BoundStoragePointer { get; private set; }
        public ActiveCaretakerSession Active { get; private set; }
        public string Status { get; private set; } = "untested";
        public bool HasActive => Active != null;

        public void ResetForNewSession(long newGeneration, IntPtr gamePointer, IntPtr storagePointer)
        {
            CurrentSessionGeneration = newGeneration;
            BoundGamePointer = gamePointer;
            BoundStoragePointer = storagePointer;
            Active = null;
            Status = "untested";
            _consumedRequestIds.Clear();
        }

        public void BindFramePointers(IntPtr gamePointer, IntPtr storagePointer)
        {
            if (BoundGamePointer == IntPtr.Zero && gamePointer != IntPtr.Zero) BoundGamePointer = gamePointer;
            if (BoundStoragePointer == IntPtr.Zero && storagePointer != IntPtr.Zero) BoundStoragePointer = storagePointer;
        }

        public bool TryBeginConsumeRequest(CaretakerSimRequest req, CaretakerSessionContext ctx, out string rejectReason)
        {
            if (req.RequestId <= 0)
            {
                rejectReason = "invalid-request-id";
                return false;
            }
            if (!_consumedRequestIds.Add(req.RequestId))
            {
                rejectReason = "request-already-consumed";
                return false;
            }
            if (!ctx.IsConfirmedReady)
            {
                rejectReason = "excavation-mode-not-confirmed-ready";
                return false;
            }
            if (!ctx.IsOfflineSolo || ctx.PlayerConnectedCount > 1)
            {
                rejectReason = "non-offline-or-multiplayer-blocked";
                return false;
            }
            if (!ctx.IsVerifiedFrame)
            {
                rejectReason = "unverified-frame-blocked";
                return false;
            }
            if (ctx.GamePointer == IntPtr.Zero || ctx.StoragePointer == IntPtr.Zero)
            {
                rejectReason = "missing-game-or-storage-pointer";
                return false;
            }
            if (req.SessionGeneration != CurrentSessionGeneration || ctx.SessionGeneration != CurrentSessionGeneration)
            {
                rejectReason = "session-generation-mismatch";
                return false;
            }
            if (BoundGamePointer != IntPtr.Zero && ctx.GamePointer != BoundGamePointer)
            {
                rejectReason = "cross-world-game-pointer-mismatch";
                return false;
            }
            if (BoundStoragePointer != IntPtr.Zero && ctx.StoragePointer != BoundStoragePointer)
            {
                rejectReason = "cross-world-storage-pointer-mismatch";
                return false;
            }
            if (req.Kind == CaretakerRequestKind.SoloSpawn && Active != null)
            {
                rejectReason = "solo-active-cap-reached";
                return false;
            }

            rejectReason = "ok";
            return true;
        }

        public void RecordPreflightResult(CaretakerPreflightResult result)
        {
            if (result == null) return;
            if (Status == "solo_passed" && result.Passed) return;
            Status = result.Passed ? "preflight_pass" : "preflight_fail";
        }

        public bool RecordSpawned(long sessionGeneration, ulong primaryEntityRaw)
        {
            if (primaryEntityRaw == 0 || sessionGeneration != CurrentSessionGeneration || Active != null)
                return false;

            Active = new ActiveCaretakerSession
            {
                SessionGeneration = sessionGeneration,
                PrimaryEntityRaw = primaryEntityRaw,
            };
            Status = "solo_active";
            return true;
        }

        public bool RecordDerivative(ulong entityRaw)
        {
            if (Active == null || entityRaw == 0 || entityRaw == Active.PrimaryEntityRaw)
                return false;
            if (!Active.DerivativeEntityRaws.Contains(entityRaw))
            {
                Active.DerivativeEntityRaws.Add(entityRaw);
                Active.DerivativesObserved++;
                return true;
            }
            return false;
        }

        public bool IsTrackedEntity(ulong entityRaw)
        {
            if (Active == null || entityRaw == 0) return false;
            return Active.PrimaryEntityRaw == entityRaw || Active.DerivativeEntityRaws.Contains(entityRaw);
        }

        public bool PruneAndCheckCompleted(Func<ulong, bool> entityExists, Func<ulong, bool> entityIsAlive)
        {
            if (Active == null || entityExists == null || entityIsAlive == null) return false;

            for (int i = Active.DerivativeEntityRaws.Count - 1; i >= 0; i--)
            {
                ulong d = Active.DerivativeEntityRaws[i];
                if (!entityExists(d) || !entityIsAlive(d))
                {
                    Active.DerivativeEntityRaws.RemoveAt(i);
                    Active.DerivativesCleared++;
                }
            }

            if (!entityExists(Active.PrimaryEntityRaw) || !entityIsAlive(Active.PrimaryEntityRaw))
            {
                Active.PrimaryDeadOrGone = true;
            }

            if (Active.PrimaryDeadOrGone && Active.DerivativeEntityRaws.Count == 0)
            {
                Status = "solo_passed";
                Active = null;
                return true;
            }
            return false;
        }

        public ulong[] TakeEntitiesToClear()
        {
            if (Active == null) return Array.Empty<ulong>();
            var list = new List<ulong>(1 + Active.DerivativeEntityRaws.Count);
            for (int i = Active.DerivativeEntityRaws.Count - 1; i >= 0; i--)
            {
                list.Add(Active.DerivativeEntityRaws[i]);
            }
            list.Add(Active.PrimaryEntityRaw);
            Status = Active.PrimaryDeadOrGone ? "solo_passed" : "solo_cleared";
            Active = null;
            return list.ToArray();
        }
    }
}
