using System;
using System.Collections.Generic;
using System.Globalization;

namespace SandboxTools
{
    public enum PreflightStage
    {
        None = 0,
        Registry = 1,
        Npc = 2,
        Entity = 3,
        Controller = 4,
        Weapon = 5,
        View = 6,
        Actions = 7,
        Followups = 8,
        Spawns = 9,
        Projectiles = 10,
        Colliders = 11,
        HitDeath = 12,
        Isolation = 13,
    }

    public sealed class PreflightNpcInfo
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public bool IsHumanoid { get; init; }
        public long EntityGuid { get; init; }
        public long ControllerGuid { get; init; }
        public long ViewDataOverrideGuid { get; init; }
        public long TeamGuid { get; init; }
    }

    public sealed class PreflightEntityInfo
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public bool IsHumanoid { get; init; }
        public long ViewDataGuid { get; init; }
        public long DamageResolverGuid { get; init; }
        public bool HasCollisionShape { get; init; }
        public int DamageReceiverCount { get; init; }
    }

    public sealed class PreflightControllerInfo
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public bool IsHumanoid { get; init; }
        public long MainWeaponGuid { get; init; }
        public long OffhandWeaponGuid { get; init; }
        public long[] ActionGuids { get; init; } = Array.Empty<long>();
    }

    public sealed class PreflightWeaponInfo
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public long WeaponColliderDataGuid { get; init; }
        public long[] ActionGuids { get; init; } = Array.Empty<long>();
        public long[] ReactionActionGuids { get; init; } = Array.Empty<long>();
    }

    public sealed class PreflightViewInfo
    {
        public long ViewGuid { get; init; }
        public string ViewName { get; init; } = "";
        public bool ExistsInSimulation { get; init; }
        public bool WrapperLoaded { get; init; }
        public bool PrefabResolved { get; init; }
        public string PrefabName { get; init; } = "";
        public string AvatarName { get; init; } = "";
        public string CostumeSummary { get; init; } = "";
        public int? CostumeVariation { get; init; }
        public int? CostumeWearableCount { get; init; }
        public string[] SubNodeNames { get; init; } = Array.Empty<string>();
        public string[] ActiveSubNodeNames { get; init; } = Array.Empty<string>();
    }

    public readonly struct PreflightSpawnMinionRef
    {
        public long MinionNpcGuid { get; }
        public long ActionOnSpawnGuid { get; }

        public PreflightSpawnMinionRef(long minionNpcGuid, long actionOnSpawnGuid)
        {
            MinionNpcGuid = minionNpcGuid;
            ActionOnSpawnGuid = actionOnSpawnGuid;
        }
    }

    public readonly struct PreflightColliderRef
    {
        public long ColliderIdGuid { get; }
        public bool IsOptional { get; }

        public PreflightColliderRef(long colliderIdGuid, bool isOptional)
        {
            ColliderIdGuid = colliderIdGuid;
            IsOptional = isOptional;
        }
    }

    public sealed class PreflightActionInfo
    {
        public long Guid { get; init; }
        public string Name { get; init; } = "";
        public long[] FollowupActionGuids { get; init; } = Array.Empty<long>();
        public long[] SpawnEntityGuids { get; init; } = Array.Empty<long>();
        public PreflightSpawnMinionRef[] SpawnMinions { get; init; } = Array.Empty<PreflightSpawnMinionRef>();
        public long[] ProjectileGuids { get; init; } = Array.Empty<long>();
        public PreflightColliderRef[] WeaponColliders { get; init; } = Array.Empty<PreflightColliderRef>();
    }

    public sealed class PreflightDamageResolverInfo
    {
        public long Guid { get; init; }
        public long DefaultHitReactionGuid { get; init; }
        public long StaggerHitReactionGuid { get; init; }
        public long DeathHitReactionGuid { get; init; }
    }

    public interface ICandidateAssetReader
    {
        bool IsGuidStripped(long guid);
        PreflightNpcInfo ReadNpc(long npcGuid);
        PreflightEntityInfo ReadEntity(long entityGuid);
        PreflightControllerInfo ReadController(long controllerGuid);
        PreflightWeaponInfo ReadWeapon(long weaponGuid);
        PreflightViewInfo ReadView(long viewGuid, long fallbackEntityViewGuid);
        PreflightActionInfo ReadAction(long actionGuid);
        bool ProjectileExists(long projectileGuid);
        bool WeaponColliderDataExists(long weaponColliderDataGuid);
        bool HasWeaponCollider(long weaponColliderDataGuid, long colliderIdGuid);
        PreflightDamageResolverInfo ReadDamageResolver(long damageResolverGuid);
    }

    public sealed class PreflightResult
    {
        public string Key { get; init; } = "";
        public long NpcGuid { get; init; }
        public string NpcDisplay { get; init; } = "";
        public string ViewDisplay { get; init; } = "";
        public string AvatarDisplay { get; init; } = "";
        public string CostumeDisplay { get; init; } = "";
        public bool Passed { get; init; }
        public PreflightStage FailedStage { get; init; }
        public string Reason { get; init; } = "";
        public long MissingGuid { get; init; }
        public int CheckedActions { get; init; }
        public int CheckedFollowups { get; init; }
        public int CheckedSpawns { get; init; }
        public int CheckedProjectiles { get; init; }
        public int CheckedColliders { get; init; }
        public string[] VerifiedMinionKeys { get; init; } = Array.Empty<string>();
    }

    public static class CandidatePreflightFormatter
    {
        public static string FormatStructuredLog(string op, PreflightResult result, string overrideResult = null, string overrideReason = null)
        {
            string safeOp = SanitizeToken(op, "preflight");
            string key = SanitizeToken(result?.Key, "-");
            string npc = SanitizeToken(result?.NpcDisplay, "-");
            string view = SanitizeToken(result?.ViewDisplay, "-");
            string avatar = SanitizeToken(result?.AvatarDisplay, "-");
            string costume = SanitizeToken(result?.CostumeDisplay, "-");
            string res = SanitizeToken(overrideResult ?? (result?.Passed == true ? "pass" : "fail"), "fail");
            string reason = SanitizeToken(overrideReason ?? result?.Reason, "-");
            return string.Create(
                CultureInfo.InvariantCulture,
                $"[candidate] op={safeOp} key={key} npc={npc} view={view} avatar={avatar} costume={costume} result={res} reason={reason}");
        }

        private static string SanitizeToken(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            return value.Trim().Replace('\r', '_').Replace('\n', '_').Replace(' ', '_');
        }
    }

    /// <summary>
    /// Pure-managed full-chain read-only preflight engine:
    /// NPC -> Entity -> Controller (+ Weapons) -> View (Avatar/Costume) -> Actions & Follow-ups ->
    /// Spawns & Minions / Projectiles -> Colliders -> Hit/Death.
    /// </summary>
    public static class CandidatePreflightEngine
    {
        private const int MaxMinionRecursionDepth = 3;

        public static PreflightResult Verify(CandidateSpec spec, ICandidateAssetReader reader)
        {
            if (spec == null)
            {
                return Fail(null, null, PreflightStage.Registry, "null-candidate-spec", 0L);
            }
            if (reader == null)
            {
                return Fail(spec, null, PreflightStage.Registry, "null-asset-reader", 0L);
            }

            var visitedNpcs = new HashSet<long>();
            return VerifyCore(spec, reader, visitedNpcs, 0);
        }

        private static PreflightResult VerifyCore(
            CandidateSpec spec,
            ICandidateAssetReader reader,
            HashSet<long> visitedNpcs,
            int depth)
        {
            string npcDisplay = spec.NpcAssetName + ":" + spec.NpcGuid;
            string defaultViewDisplay = spec.ExpectedViewGuid > 0
                ? spec.ExpectedViewGuid + ":" + spec.Costume.PrefabName
                : spec.Costume.PrefabName;

            if (!visitedNpcs.Add(spec.NpcGuid))
            {
                return Fail(spec, null, PreflightStage.Registry, "cyclic-npc-reference", spec.NpcGuid);
            }

            if (reader.IsGuidStripped(spec.NpcGuid) || CandidateRegistry.IsKnownStrippedGuid(spec.NpcGuid))
            {
                return Fail(spec, null, PreflightStage.Npc, "stripped-npc-guid", spec.NpcGuid);
            }

            // 1. NPC
            PreflightNpcInfo npc = reader.ReadNpc(spec.NpcGuid);
            if (npc == null || npc.Guid != spec.NpcGuid)
            {
                return Fail(spec, null, PreflightStage.Npc, "npc-missing-or-guid-mismatch", spec.NpcGuid);
            }
            bool expectedHumanoid = spec.Kind == CandidateKind.Humanoid;
            if (npc.IsHumanoid != expectedHumanoid)
            {
                return Fail(spec, null, PreflightStage.Npc, "npc-kind-mismatch", spec.NpcGuid);
            }
            if (npc.TeamGuid <= 0)
            {
                return Fail(spec, null, PreflightStage.Npc, "npc-missing-team", spec.NpcGuid);
            }
            if (npc.EntityGuid != spec.EntityGuid || npc.ControllerGuid != spec.ControllerGuid)
            {
                return Fail(spec, null, PreflightStage.Npc, "npc-entity-or-controller-guid-mismatch", spec.NpcGuid);
            }
            for (int i = 0; i < spec.IsolatedForbiddenNpcGuids.Length; i++)
            {
                if (spec.IsolatedForbiddenNpcGuids[i] == npc.Guid)
                {
                    return Fail(spec, null, PreflightStage.Isolation, "forbidden-isolated-npc", npc.Guid);
                }
            }

            // 2. Entity
            if (reader.IsGuidStripped(npc.EntityGuid) || CandidateRegistry.IsKnownStrippedGuid(npc.EntityGuid))
            {
                return Fail(spec, null, PreflightStage.Entity, "stripped-entity-guid", npc.EntityGuid);
            }
            PreflightEntityInfo entity = reader.ReadEntity(npc.EntityGuid);
            if (entity == null || entity.Guid != npc.EntityGuid)
            {
                return Fail(spec, null, PreflightStage.Entity, "entity-missing", npc.EntityGuid);
            }
            if (entity.IsHumanoid != expectedHumanoid)
            {
                return Fail(spec, null, PreflightStage.Entity, "entity-kind-mismatch", entity.Guid);
            }
            long effectiveViewGuid = npc.ViewDataOverrideGuid > 0 ? npc.ViewDataOverrideGuid : entity.ViewDataGuid;
            if (effectiveViewGuid <= 0)
            {
                return Fail(spec, null, PreflightStage.Entity, "entity-missing-view-data", entity.Guid);
            }
            if (spec.ExpectedViewGuid > 0 && effectiveViewGuid != spec.ExpectedViewGuid)
            {
                return Fail(spec, null, PreflightStage.View, "unexpected-view-guid", effectiveViewGuid);
            }

            // 3. View (incl. Avatar & Costume & Forbidden Sub-Avatars)
            PreflightViewInfo view = reader.ReadView(effectiveViewGuid, entity.ViewDataGuid);
            if (view == null || !view.ExistsInSimulation)
            {
                return Fail(spec, view, PreflightStage.View, "simulation-view-missing", effectiveViewGuid);
            }
            if (!view.WrapperLoaded || !view.PrefabResolved)
            {
                return Fail(spec, view, PreflightStage.View, "unity-view-wrapper-or-prefab-unresolved", effectiveViewGuid);
            }
            if (!string.Equals(view.PrefabName, spec.Costume.PrefabName, StringComparison.Ordinal))
            {
                return Fail(spec, view, PreflightStage.View, "wrong-view-prefab-root", effectiveViewGuid);
            }
            if (!string.Equals(view.AvatarName, spec.Costume.AvatarName, StringComparison.Ordinal))
            {
                return Fail(spec, view, PreflightStage.View, "wrong-avatar", effectiveViewGuid);
            }
            if (expectedHumanoid)
            {
                if (string.IsNullOrWhiteSpace(view.CostumeSummary))
                {
                    return Fail(spec, view, PreflightStage.View, "humanoid-missing-costume", effectiveViewGuid);
                }
                if (spec.Costume.ExpectedWearablePrefixes.Length > 0 && view.CostumeWearableCount == 0)
                {
                    return Fail(spec, view, PreflightStage.View, "humanoid-empty-costume-wearables", effectiveViewGuid);
                }
                if (spec.Costume.ExpectedVariation.HasValue &&
                    view.CostumeVariation != spec.Costume.ExpectedVariation.Value)
                {
                    return Fail(spec, view, PreflightStage.View, "wrong-costume-variation", effectiveViewGuid);
                }
            }
            if (spec.Costume.ForbiddenSubAvatarNames.Length > 0)
            {
                for (int i = 0; i < spec.Costume.ForbiddenSubAvatarNames.Length; i++)
                {
                    string forbidden = spec.Costume.ForbiddenSubAvatarNames[i];
                    if (ContainsIgnoreCase(view.ActiveSubNodeNames, forbidden))
                    {
                        return Fail(spec, view, PreflightStage.Isolation, "forbidden-sub-avatar-active:" + forbidden, effectiveViewGuid);
                    }
                }
            }

            // 4. Controller (+ Weapons)
            if (reader.IsGuidStripped(npc.ControllerGuid) || CandidateRegistry.IsKnownStrippedGuid(npc.ControllerGuid))
            {
                return Fail(spec, view, PreflightStage.Controller, "stripped-controller-guid", npc.ControllerGuid);
            }
            PreflightControllerInfo controller = reader.ReadController(npc.ControllerGuid);
            if (controller == null || controller.Guid != npc.ControllerGuid)
            {
                return Fail(spec, view, PreflightStage.Controller, "controller-missing", npc.ControllerGuid);
            }
            if (controller.IsHumanoid != expectedHumanoid)
            {
                return Fail(spec, view, PreflightStage.Controller, "controller-kind-mismatch", controller.Guid);
            }

            var seedActions = new List<long>();
            var weaponColliderDataGuids = new List<long>();

            if (controller.ActionGuids != null)
            {
                for (int i = 0; i < controller.ActionGuids.Length; i++)
                {
                    if (controller.ActionGuids[i] > 0)
                    {
                        seedActions.Add(controller.ActionGuids[i]);
                    }
                }
            }

            if (seedActions.Count < spec.ExpectedMinControllerActions)
            {
                return Fail(spec, view, PreflightStage.Controller, "controller-actions-below-minimum", controller.Guid);
            }

            for (int i = 0; i < spec.ExpectedRequiredActionGuids.Length; i++)
            {
                long requiredAction = spec.ExpectedRequiredActionGuids[i];
                if (!seedActions.Contains(requiredAction))
                {
                    return Fail(spec, view, PreflightStage.Controller, "missing-expected-ai-action", requiredAction);
                }
            }

            if (expectedHumanoid)
            {
                if (controller.MainWeaponGuid != spec.MainWeaponGuid || controller.OffhandWeaponGuid != spec.OffhandWeaponGuid)
                {
                    return Fail(spec, view, PreflightStage.Weapon, "controller-weapon-guid-mismatch", controller.MainWeaponGuid);
                }

                if (!VerifyWeapon(spec.MainWeaponGuid, reader, seedActions, weaponColliderDataGuids, out string weaponErr, out long missingWeaponGuid))
                {
                    return Fail(spec, view, PreflightStage.Weapon, weaponErr, missingWeaponGuid);
                }

                if (spec.OffhandWeaponGuid > 0 &&
                    !VerifyWeapon(spec.OffhandWeaponGuid, reader, seedActions, weaponColliderDataGuids, out string offErr, out long missingOffGuid))
                {
                    return Fail(spec, view, PreflightStage.Weapon, offErr, missingOffGuid);
                }
            }
            else if (controller.MainWeaponGuid != 0 || controller.OffhandWeaponGuid != 0)
            {
                return Fail(spec, view, PreflightStage.Controller, "generic-controller-has-humanoid-weapon", controller.MainWeaponGuid);
            }

            // 5. Actions & Follow-ups + 6. Spawns/Projectiles + 7. Colliders
            if (seedActions.Count == 0)
            {
                return Fail(spec, view, PreflightStage.Actions, "no-actions-configured", controller.Guid);
            }

            var visitedActions = new HashSet<long>();
            var queue = new Queue<(long Guid, bool IsFollowup)>();
            for (int i = 0; i < seedActions.Count; i++)
            {
                queue.Enqueue((seedActions[i], false));
            }

            int checkedActions = 0;
            int checkedFollowups = 0;
            int checkedSpawns = 0;
            int checkedProjectiles = 0;
            int checkedColliders = 0;

            while (queue.Count > 0)
            {
                var (actionGuid, isFollowup) = queue.Dequeue();
                if (actionGuid <= 0 || !visitedActions.Add(actionGuid)) continue;

                if (reader.IsGuidStripped(actionGuid) || CandidateRegistry.IsKnownStrippedGuid(actionGuid))
                {
                    return Fail(spec, view, isFollowup ? PreflightStage.Followups : PreflightStage.Actions, "stripped-action-guid", actionGuid);
                }

                PreflightActionInfo action = reader.ReadAction(actionGuid);
                if (action == null || action.Guid != actionGuid)
                {
                    return Fail(spec, view, isFollowup ? PreflightStage.Followups : PreflightStage.Actions,
                        isFollowup ? "missing-followup-action" : "missing-action", actionGuid);
                }

                checkedActions++;
                if (isFollowup) checkedFollowups++;

                // Follow-ups
                if (action.FollowupActionGuids != null)
                {
                    for (int i = 0; i < action.FollowupActionGuids.Length; i++)
                    {
                        long fGuid = action.FollowupActionGuids[i];
                        if (fGuid > 0 && !visitedActions.Contains(fGuid))
                        {
                            queue.Enqueue((fGuid, true));
                        }
                    }
                }

                // SpawnEntityEvents
                if (action.SpawnEntityGuids != null)
                {
                    for (int i = 0; i < action.SpawnEntityGuids.Length; i++)
                    {
                        long spawnEntityGuid = action.SpawnEntityGuids[i];
                        if (spawnEntityGuid <= 0) continue;
                        if (reader.IsGuidStripped(spawnEntityGuid) || CandidateRegistry.IsKnownStrippedGuid(spawnEntityGuid))
                        {
                            return Fail(spec, view, PreflightStage.Spawns, "stripped-spawn-entity-guid", spawnEntityGuid);
                        }
                        PreflightEntityInfo spawnedEntity = reader.ReadEntity(spawnEntityGuid);
                        if (spawnedEntity == null || spawnedEntity.Guid != spawnEntityGuid)
                        {
                            return Fail(spec, view, PreflightStage.Spawns, "missing-spawn-entity", spawnEntityGuid);
                        }
                        if (spawnedEntity.ViewDataGuid > 0)
                        {
                            PreflightViewInfo spawnView = reader.ReadView(spawnedEntity.ViewDataGuid, spawnedEntity.ViewDataGuid);
                            if (spawnView == null || !spawnView.ExistsInSimulation)
                            {
                                return Fail(spec, view, PreflightStage.Spawns, "missing-spawn-entity-view", spawnedEntity.ViewDataGuid);
                            }
                        }
                        checkedSpawns++;
                    }
                }

                // SpawnMinionEvents
                if (action.SpawnMinions != null)
                {
                    for (int i = 0; i < action.SpawnMinions.Length; i++)
                    {
                        PreflightSpawnMinionRef m = action.SpawnMinions[i];
                        if (m.MinionNpcGuid > 0)
                        {
                            if (reader.IsGuidStripped(m.MinionNpcGuid) || CandidateRegistry.IsKnownStrippedGuid(m.MinionNpcGuid))
                            {
                                return Fail(spec, view, PreflightStage.Spawns, "stripped-spawn-minion-guid", m.MinionNpcGuid);
                            }
                            PreflightNpcInfo minionNpc = reader.ReadNpc(m.MinionNpcGuid);
                            if (minionNpc == null || minionNpc.Guid != m.MinionNpcGuid)
                            {
                                return Fail(spec, view, PreflightStage.Spawns, "missing-spawn-minion-npc", m.MinionNpcGuid);
                            }
                            if (depth < MaxMinionRecursionDepth && !visitedNpcs.Contains(m.MinionNpcGuid))
                            {
                                PreflightEntityInfo minionEntity = reader.ReadEntity(minionNpc.EntityGuid);
                                if (minionEntity == null || minionEntity.Guid != minionNpc.EntityGuid)
                                {
                                    return Fail(spec, view, PreflightStage.Spawns, "missing-spawn-minion-entity", minionNpc.EntityGuid);
                                }
                            }
                            checkedSpawns++;
                        }
                        if (m.ActionOnSpawnGuid > 0)
                        {
                            if (reader.IsGuidStripped(m.ActionOnSpawnGuid) || CandidateRegistry.IsKnownStrippedGuid(m.ActionOnSpawnGuid))
                            {
                                return Fail(spec, view, PreflightStage.Spawns, "stripped-spawn-action-guid", m.ActionOnSpawnGuid);
                            }
                            if (!visitedActions.Contains(m.ActionOnSpawnGuid))
                            {
                                queue.Enqueue((m.ActionOnSpawnGuid, true));
                            }
                        }
                    }
                }

                // ProjectileEvents
                if (action.ProjectileGuids != null)
                {
                    for (int i = 0; i < action.ProjectileGuids.Length; i++)
                    {
                        long projGuid = action.ProjectileGuids[i];
                        if (projGuid <= 0) continue;
                        if (reader.IsGuidStripped(projGuid) || CandidateRegistry.IsKnownStrippedGuid(projGuid))
                        {
                            return Fail(spec, view, PreflightStage.Projectiles, "stripped-projectile-guid", projGuid);
                        }
                        if (!reader.ProjectileExists(projGuid))
                        {
                            return Fail(spec, view, PreflightStage.Projectiles, "missing-projectile", projGuid);
                        }
                        checkedProjectiles++;
                    }
                }

                // Colliders
                if (action.WeaponColliders != null)
                {
                    for (int i = 0; i < action.WeaponColliders.Length; i++)
                    {
                        PreflightColliderRef col = action.WeaponColliders[i];
                        if (col.ColliderIdGuid <= 0) continue;

                        bool foundCollider = false;
                        for (int w = 0; w < weaponColliderDataGuids.Count; w++)
                        {
                            if (reader.HasWeaponCollider(weaponColliderDataGuids[w], col.ColliderIdGuid))
                            {
                                foundCollider = true;
                                break;
                            }
                        }
                        if (!foundCollider && !col.IsOptional)
                        {
                            return Fail(spec, view, PreflightStage.Colliders, "missing-weapon-collider-id", col.ColliderIdGuid);
                        }
                        checkedColliders++;
                    }
                }
            }

            // 8. Hit / Death
            if (!entity.HasCollisionShape || entity.DamageReceiverCount <= 0)
            {
                return Fail(spec, view, PreflightStage.HitDeath, "entity-missing-collision-or-damage-receiver", entity.Guid);
            }
            if (entity.DamageResolverGuid <= 0 || reader.IsGuidStripped(entity.DamageResolverGuid))
            {
                return Fail(spec, view, PreflightStage.HitDeath, "entity-missing-damage-resolver", entity.DamageResolverGuid);
            }
            PreflightDamageResolverInfo resolver = reader.ReadDamageResolver(entity.DamageResolverGuid);
            if (resolver == null || resolver.Guid != entity.DamageResolverGuid)
            {
                return Fail(spec, view, PreflightStage.HitDeath, "damage-resolver-unreadable", entity.DamageResolverGuid);
            }
            if (!VerifyOptionalReaction(resolver.DefaultHitReactionGuid, true, reader, out string hitErr, out long missingHit))
            {
                return Fail(spec, view, PreflightStage.HitDeath, hitErr, missingHit);
            }
            if (!VerifyOptionalReaction(resolver.StaggerHitReactionGuid, false, reader, out string stagErr, out long missingStag))
            {
                return Fail(spec, view, PreflightStage.HitDeath, stagErr, missingStag);
            }
            if (!VerifyOptionalReaction(resolver.DeathHitReactionGuid, false, reader, out string deathErr, out long missingDeath))
            {
                return Fail(spec, view, PreflightStage.HitDeath, deathErr, missingDeath);
            }

            return new PreflightResult
            {
                Key = spec.Key,
                NpcGuid = spec.NpcGuid,
                NpcDisplay = npcDisplay,
                ViewDisplay = view.ViewGuid > 0 ? view.ViewGuid + ":" + view.PrefabName : defaultViewDisplay,
                AvatarDisplay = string.IsNullOrWhiteSpace(view.AvatarName) ? spec.Costume.AvatarName : view.AvatarName,
                CostumeDisplay = string.IsNullOrWhiteSpace(view.CostumeSummary) ? spec.Costume.Summary : view.CostumeSummary,
                Passed = true,
                FailedStage = PreflightStage.None,
                Reason = "ok",
                MissingGuid = 0L,
                CheckedActions = checkedActions,
                CheckedFollowups = checkedFollowups,
                CheckedSpawns = checkedSpawns,
                CheckedProjectiles = checkedProjectiles,
                CheckedColliders = checkedColliders,
            };
        }

        private static bool VerifyWeapon(
            long weaponGuid,
            ICandidateAssetReader reader,
            List<long> seedActions,
            List<long> colliderDataGuids,
            out string error,
            out long missingGuid)
        {
            if (weaponGuid <= 0 || reader.IsGuidStripped(weaponGuid) || CandidateRegistry.IsKnownStrippedGuid(weaponGuid))
            {
                error = "missing-or-stripped-weapon";
                missingGuid = weaponGuid;
                return false;
            }
            PreflightWeaponInfo weapon = reader.ReadWeapon(weaponGuid);
            if (weapon == null || weapon.Guid != weaponGuid)
            {
                error = "weapon-unreadable";
                missingGuid = weaponGuid;
                return false;
            }
            if (weapon.WeaponColliderDataGuid > 0)
            {
                if (!reader.WeaponColliderDataExists(weapon.WeaponColliderDataGuid))
                {
                    error = "missing-weapon-collider-data";
                    missingGuid = weapon.WeaponColliderDataGuid;
                    return false;
                }
                if (!colliderDataGuids.Contains(weapon.WeaponColliderDataGuid))
                {
                    colliderDataGuids.Add(weapon.WeaponColliderDataGuid);
                }
            }
            if (weapon.ActionGuids != null)
            {
                for (int i = 0; i < weapon.ActionGuids.Length; i++)
                {
                    if (weapon.ActionGuids[i] > 0) seedActions.Add(weapon.ActionGuids[i]);
                }
            }
            if (weapon.ReactionActionGuids != null)
            {
                for (int i = 0; i < weapon.ReactionActionGuids.Length; i++)
                {
                    if (weapon.ReactionActionGuids[i] > 0) seedActions.Add(weapon.ReactionActionGuids[i]);
                }
            }
            error = "";
            missingGuid = 0L;
            return true;
        }

        private static bool VerifyOptionalReaction(
            long actionGuid,
            bool required,
            ICandidateAssetReader reader,
            out string error,
            out long missingGuid)
        {
            if (actionGuid <= 0)
            {
                if (required)
                {
                    error = "missing-default-hit-reaction";
                    missingGuid = 0L;
                    return false;
                }
                error = "";
                missingGuid = 0L;
                return true;
            }
            if (reader.IsGuidStripped(actionGuid) || CandidateRegistry.IsKnownStrippedGuid(actionGuid))
            {
                error = "stripped-hit-or-death-reaction";
                missingGuid = actionGuid;
                return false;
            }
            PreflightActionInfo action = reader.ReadAction(actionGuid);
            if (action == null || action.Guid != actionGuid)
            {
                error = "missing-hit-or-death-reaction";
                missingGuid = actionGuid;
                return false;
            }
            error = "";
            missingGuid = 0L;
            return true;
        }

        private static bool ContainsIgnoreCase(string[] items, string target)
        {
            if (items == null || string.IsNullOrEmpty(target)) return false;
            for (int i = 0; i < items.Length; i++)
            {
                if (string.Equals(items[i], target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static PreflightResult Fail(
            CandidateSpec spec,
            PreflightViewInfo view,
            PreflightStage stage,
            string reason,
            long missingGuid)
        {
            string key = spec?.Key ?? "-";
            string npc = spec != null ? spec.NpcAssetName + ":" + spec.NpcGuid : "-";
            string viewDisplay = view != null
                ? view.ViewGuid + ":" + (string.IsNullOrEmpty(view.PrefabName) ? "-" : view.PrefabName)
                : (spec != null ? spec.Costume.PrefabName : "-");
            string avatar = view != null && !string.IsNullOrEmpty(view.AvatarName)
                ? view.AvatarName
                : (spec?.Costume.AvatarName ?? "-");
            string costume = view != null && !string.IsNullOrEmpty(view.CostumeSummary)
                ? view.CostumeSummary
                : (spec?.Costume.Summary ?? "-");
            return new PreflightResult
            {
                Key = key,
                NpcGuid = spec?.NpcGuid ?? 0L,
                NpcDisplay = npc,
                ViewDisplay = viewDisplay,
                AvatarDisplay = avatar,
                CostumeDisplay = costume,
                Passed = false,
                FailedStage = stage,
                Reason = missingGuid != 0 ? reason + ":" + missingGuid : reason,
                MissingGuid = missingGuid,
            };
        }
    }
}
