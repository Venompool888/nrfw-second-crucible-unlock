using System;
using System.Collections.Generic;
using System.Globalization;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Playmode;
using Il2CppMoon.Pooling;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using UnityEngine;

namespace SandboxTools
{
    internal static class ViewPreflightCache
    {
        // PoolingSystem.LoadPoolingData caches this WorldLUTAsset wrapper instead of publishing GeneratedLut.
        private const long OfficialWorldLutGuid = 8265928748392077239L;
        private static readonly object Gate = new object();
        private static readonly Dictionary<long, PreflightViewInfo> Snapshots = new Dictionary<long, PreflightViewInfo>();
        private static IntPtr _cachedCtxPointer;
        private static IntPtr _cachedPoolPointer;
        private static bool _initialWarmAttempted;

        internal static void Reset()
        {
            lock (Gate)
            {
                Snapshots.Clear();
                _cachedCtxPointer = IntPtr.Zero;
                _cachedPoolPointer = IntPtr.Zero;
                _initialWarmAttempted = false;
            }
        }

        internal static PreflightViewInfo TryGet(long viewGuid)
        {
            lock (Gate)
            {
                return Snapshots.TryGetValue(viewGuid, out PreflightViewInfo info) ? info : null;
            }
        }

        internal static bool HasWarmSnapshotForCandidates(IntPtr ctxPointer, IntPtr poolPointer)
        {
            lock (Gate)
            {
                return _initialWarmAttempted && _cachedCtxPointer == ctxPointer && _cachedPoolPointer == poolPointer;
            }
        }

        internal static void RefreshOnMainThread(IEnumerable<long> explicitViewGuids = null)
        {
            RuntimeAssetResolutionContext ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
            PoolingSystem pool = PoolingSystem.Active;
            IResourceManager rm = Core.ResourceManager;
            if (ctx == null || pool == null || rm == null) return;

            IntPtr ctxPtr = ctx.Pointer;
            IntPtr poolPtr = pool.Pointer;
            if (ctxPtr == IntPtr.Zero || poolPtr == IntPtr.Zero) return;

            lock (Gate)
            {
                if (_cachedCtxPointer != ctxPtr || _cachedPoolPointer != poolPtr)
                {
                    Snapshots.Clear();
                    _cachedCtxPointer = ctxPtr;
                    _cachedPoolPointer = poolPtr;
                    _initialWarmAttempted = false;
                }
            }

            if (!TryResolveWorldLut(ctx, out WorldLUTAsset lut))
                return;

            var targetViewGuids = new HashSet<long>();
            foreach (CandidateSpec spec in CandidateRegistry.Candidates)
            {
                long v = ResolveEffectiveViewGuidFromResourceManager(rm, spec.NpcGuid, spec.EntityGuid, spec.ExpectedViewGuid);
                if (v > 0) targetViewGuids.Add(v);
            }
            if (explicitViewGuids != null)
            {
                foreach (long v in explicitViewGuids)
                {
                    if (v > 0) targetViewGuids.Add(v);
                }
            }

            foreach (long viewGuid in targetViewGuids)
            {
                PreflightViewInfo snapshot = CaptureViewSnapshotMainThread(ctx, pool, rm, lut, viewGuid);
                lock (Gate)
                {
                    Snapshots[viewGuid] = snapshot;
                }
            }

            lock (Gate)
            {
                _initialWarmAttempted = true;
            }
        }

        private static bool TryResolveWorldLut(RuntimeAssetResolutionContext ctx, out WorldLUTAsset lut)
        {
            lut = InitializeQuantumAssetDatabase.GeneratedLut;
            if (lut != null) return true;
            if (ctx?.m_loadedWrappers == null) return false;
            var lutGuid = new AssetGuid { Value = OfficialWorldLutGuid };
            if (!ctx.m_loadedWrappers.TryGetValue(lutGuid, out AssetBase wrapper) || wrapper == null)
                return false;
            lut = wrapper.TryCast<WorldLUTAsset>();
            return lut != null && lut.AssetGuid.Value == OfficialWorldLutGuid;
        }

        private static long ResolveEffectiveViewGuidFromResourceManager(
            IResourceManager rm,
            long npcGuid,
            long fallbackEntityGuid,
            long expectedViewGuid)
        {
            if (expectedViewGuid > 0) return expectedViewGuid;

            try
            {
                AssetObject npcObj = rm.GetAsset(new AssetGuid { Value = npcGuid });
                if (npcObj != null)
                {
                    NpcHumanoidEnemyData humNpc = npcObj.TryCast<NpcHumanoidEnemyData>();
                    if (humNpc != null)
                    {
                        if (humNpc.ViewDataOverride.Id.Value > 0) return humNpc.ViewDataOverride.Id.Value;
                        long entGuid = humNpc.EntityDataAssetRef.Id.Value;
                        if (entGuid > 0) fallbackEntityGuid = entGuid;
                    }
                    else
                    {
                        NpcGenericData genNpc = npcObj.TryCast<NpcGenericData>();
                        if (genNpc != null)
                        {
                            if (genNpc.ViewDataOverride.Id.Value > 0) return genNpc.ViewDataOverride.Id.Value;
                            long entGuid = genNpc.EntityDataAssetRef.Id.Value;
                            if (entGuid > 0) fallbackEntityGuid = entGuid;
                        }
                    }
                }

                if (fallbackEntityGuid > 0)
                {
                    EntityDataWithViewData entObj = rm.GetAsset(new AssetGuid { Value = fallbackEntityGuid })?.TryCast<EntityDataWithViewData>();
                    if (entObj != null && entObj.ViewData.Id.Value > 0)
                    {
                        return entObj.ViewData.Id.Value;
                    }
                }
            }
            catch
            {
            }
            return 0L;
        }

        private static PreflightViewInfo CaptureViewSnapshotMainThread(
            RuntimeAssetResolutionContext ctx,
            PoolingSystem pool,
            IResourceManager rm,
            WorldLUTAsset lut,
            long viewGuid)
        {
            EntityViewData simView = rm.GetAsset(new AssetGuid { Value = viewGuid })?.TryCast<EntityViewData>();
            bool existsInSim = simView != null && simView.Pointer != IntPtr.Zero;
            string viewName = existsInSim ? (simView.Path ?? "") : "";

            if (!ctx.TryFindWrapperImpl(new AssetGuid { Value = viewGuid }, out AssetBase wrapperBase, true) || wrapperBase == null)
            {
                return new PreflightViewInfo
                {
                    ViewGuid = viewGuid,
                    ViewName = viewName,
                    ExistsInSimulation = existsInSim,
                    WrapperLoaded = false,
                    PrefabResolved = false,
                };
            }

            EntityViewDataAsset wrapper = wrapperBase.TryCast<EntityViewDataAsset>();
            if (wrapper == null)
            {
                return new PreflightViewInfo
                {
                    ViewGuid = viewGuid,
                    ViewName = viewName,
                    ExistsInSimulation = existsInSim,
                    WrapperLoaded = false,
                    PrefabResolved = false,
                };
            }

            if (string.IsNullOrEmpty(viewName))
            {
                viewName = wrapper.name ?? "";
            }

            PooledPrefabRef prefabRef = wrapper.ViewPrefabRef;
            bool prefabResolved = pool.TryResolvePrefab(prefabRef, out int poolIndex) &&
                                  pool.m_prefabs != null &&
                                  poolIndex >= 0 &&
                                  poolIndex < pool.m_prefabs.Length;

            string prefabName = "";
            string avatarName = "";
            var subNodes = new List<string>();
            var activeSubNodes = new List<string>();

            if (lut != null && lut.PooledPrefabs != null && lut.DebugNames != null)
            {
                int count = System.Math.Min(lut.PooledPrefabs.Length, lut.DebugNames.Length);
                var targetGuid = prefabRef.Guid;
                for (int i = 0; i < count; i++)
                {
                    var g = lut.PooledPrefabs[i].PrefabGuid;
                    if (g.m_data1 == targetGuid.m_data1 && g.m_data2 == targetGuid.m_data2)
                    {
                        prefabName = lut.DebugNames[i] ?? "";
                        break;
                    }
                }
            }

            if (prefabResolved)
            {
                PoolingSystem.PrefabData prefabData = pool.m_prefabs[poolIndex];
                GameObject root = prefabData?.RootInstance;
                if (root != null)
                {
                    if (string.IsNullOrEmpty(prefabName))
                    {
                        prefabName = root.name ?? "";
                    }

                    bool isHumanoidRoot = root.GetComponent(Il2CppType.Of<HumanoidEnemyView>()) != null;
                    bool isGenericRoot = root.GetComponent(Il2CppType.Of<GenericNpcEntityView>()) != null;
                    if (isHumanoidRoot) avatarName = "humanoidAvatar";
                    else if (isGenericRoot) avatarName = "genericNpcAvatar";

                    Transform rootTf = root.transform;
                    if (rootTf != null)
                    {
                        int childCount = rootTf.childCount;
                        for (int c = 0; c < childCount; c++)
                        {
                            Transform child = rootTf.GetChild(c);
                            if (child == null) continue;
                            GameObject childGo = child.gameObject;
                            if (childGo == null) continue;
                            string cn = childGo.name ?? "";
                            if (!string.IsNullOrEmpty(cn))
                            {
                                subNodes.Add(cn);
                                if (childGo.activeSelf) activeSubNodes.Add(cn);
                                if (cn.EndsWith("Avatar", StringComparison.OrdinalIgnoreCase) && childGo.activeSelf)
                                {
                                    avatarName = cn;
                                }
                            }
                        }
                    }
                }
                else if (string.IsNullOrEmpty(prefabName))
                {
                    prefabName = prefabData?.LoadKey ?? "";
                }
            }

            string costumeSummary = "";
            int? costumeVariation = null;
            int? costumeWearableCount = null;
            Il2CppReferenceArray<IEntityViewSettings> configs = wrapper.ViewConfigs;
            if (configs != null)
            {
                int itemCount = 0;
                int setCount = 0;
                bool hasCostumeSettings = false;
                for (int i = 0; i < configs.Length; i++)
                {
                    IEntityViewSettings item = configs[i];
                    if (item == null) continue;
                    HumanoidCostumeSettings costume = item.TryCast<HumanoidCostumeSettings>();
                    if (costume == null) continue;
                    hasCostumeSettings = true;

                    if (costume.WearableItems != null) itemCount += costume.WearableItems.Count;
                    if (costume.WearableSets != null) setCount += costume.WearableSets.Count;
                    if (costume.wearableFullSet != null)
                    {
                        setCount++;
                        if (costume.wearableFullSet.WearableVariationIndex != null &&
                            costume.wearableFullSet.WearableVariationIndex.Length > 0)
                        {
                            costumeVariation ??= (int)costume.wearableFullSet.WearableVariationIndex[0];
                        }
                    }
                    if (costume.WearableVariation != null && costume.WearableVariation.Length > 0)
                    {
                        costumeVariation = (int)costume.WearableVariation[0];
                    }
                }

                if (hasCostumeSettings)
                {
                    if (string.IsNullOrEmpty(avatarName)) avatarName = "humanoidAvatar";
                    costumeWearableCount = itemCount + setCount;
                    string varStr = costumeVariation.HasValue ? costumeVariation.Value.ToString(CultureInfo.InvariantCulture) : "none";
                    costumeSummary = string.Create(
                        CultureInfo.InvariantCulture,
                        $"items={itemCount},sets={setCount},var={varStr}");
                }
            }

            return new PreflightViewInfo
            {
                ViewGuid = viewGuid,
                ViewName = viewName,
                ExistsInSimulation = existsInSim,
                WrapperLoaded = true,
                PrefabResolved = prefabResolved,
                PrefabName = prefabName,
                AvatarName = avatarName,
                CostumeSummary = costumeSummary,
                CostumeVariation = costumeVariation,
                CostumeWearableCount = costumeWearableCount,
                SubNodeNames = subNodes.ToArray(),
                ActiveSubNodeNames = activeSubNodes.ToArray(),
            };
        }
    }

    internal sealed class SandboxCandidateAssetReader : ICandidateAssetReader
    {
        private readonly Frame _frame;
        private readonly IResourceManager _rm;

        public SandboxCandidateAssetReader(Frame frame)
        {
            _frame = frame ?? throw new ArgumentNullException(nameof(frame));
            _rm = frame.Context?.ResourceManager;
        }

        private AssetObject FindAsset(long guid)
        {
            if (guid <= 0) return null;
            var ag = new AssetGuid { Value = guid };
            AssetObject obj = _frame.DynamicAssetDB?.FindAsset(ag);
            if (obj == null && _rm != null)
            {
                obj = _rm.GetAsset(ag);
            }
            return obj;
        }

        public bool IsGuidStripped(long guid) => CandidateRegistry.IsKnownStrippedGuid(guid);

        public PreflightNpcInfo ReadNpc(long npcGuid)
        {
            AssetObject asset = FindAsset(npcGuid);
            if (asset == null) return null;

            NpcHumanoidEnemyData hum = asset.TryCast<NpcHumanoidEnemyData>();
            if (hum != null)
            {
                long entGuid = hum.EntityDataAssetRef.Id.Value;
                if (entGuid <= 0) entGuid = hum.EntityData.Id.Value;
                long ctrlGuid = hum.ControllerDataAssetRef.Id.Value;
                if (ctrlGuid <= 0) ctrlGuid = hum.ControllerData.Id.Value;
                return new PreflightNpcInfo
                {
                    Guid = hum.Guid.Value,
                    Name = hum.Path ?? "",
                    IsHumanoid = true,
                    EntityGuid = entGuid,
                    ControllerGuid = ctrlGuid,
                    ViewDataOverrideGuid = hum.ViewDataOverride.Id.Value,
                    TeamGuid = hum.TeamData.Id.Value,
                };
            }

            NpcGenericData gen = asset.TryCast<NpcGenericData>();
            if (gen != null)
            {
                long entGuid = gen.EntityDataAssetRef.Id.Value;
                if (entGuid <= 0) entGuid = gen.EntityData.Id.Value;
                long ctrlGuid = gen.ControllerDataAssetRef.Id.Value;
                if (ctrlGuid <= 0) ctrlGuid = gen.ControllerData.Id.Value;
                return new PreflightNpcInfo
                {
                    Guid = gen.Guid.Value,
                    Name = gen.Path ?? "",
                    IsHumanoid = false,
                    EntityGuid = entGuid,
                    ControllerGuid = ctrlGuid,
                    ViewDataOverrideGuid = gen.ViewDataOverride.Id.Value,
                    TeamGuid = gen.TeamData.Id.Value,
                };
            }

            return null;
        }

        public PreflightEntityInfo ReadEntity(long entityGuid)
        {
            AssetObject asset = FindAsset(entityGuid);
            if (asset == null) return null;

            EntityDataWithViewData withView = asset.TryCast<EntityDataWithViewData>();
            CharacterData ch = asset.TryCast<CharacterData>();
            if (ch != null)
            {
                return new PreflightEntityInfo
                {
                    Guid = ch.Guid.Value,
                    Name = ch.Path ?? "",
                    IsHumanoid = ch.IsHumanoid,
                    ViewDataGuid = withView != null ? withView.ViewData.Id.Value : 0L,
                    DamageResolverGuid = ch.DamageResolverData.Id.Value,
                    HasCollisionShape = ch.CollisionShapeConfig != null || ch.HasArticulatedCollisionShape,
                    DamageReceiverCount = ch.DamageReceiversConfigs?.Length ?? 0,
                };
            }

            if (withView != null)
            {
                return new PreflightEntityInfo
                {
                    Guid = withView.Guid.Value,
                    Name = withView.Path ?? "",
                    IsHumanoid = false,
                    ViewDataGuid = withView.ViewData.Id.Value,
                    DamageResolverGuid = 0L,
                    HasCollisionShape = false,
                    DamageReceiverCount = 0,
                };
            }

            return null;
        }

        public PreflightControllerInfo ReadController(long controllerGuid)
        {
            AiControllerData ai = FindAsset(controllerGuid)?.TryCast<AiControllerData>();
            if (ai == null) return null;

            var actionGuids = new List<long>();
            CollectActionList(ai.ActionList, actionGuids);
            CollectUnlockActions(ai.UnlockActions, actionGuids);

            long affixGuid = ai.AffixMoveset.Id.Value;
            if (affixGuid > 0)
            {
                AffixMovesetData affix = FindAsset(affixGuid)?.TryCast<AffixMovesetData>();
                if (affix?.ActionList?.Actions != null)
                {
                    var affixActions = affix.ActionList.Actions;
                    for (int i = 0; i < affixActions.Length; i++)
                    {
                        AffixActionSelection sel = affixActions[i];
                        if (sel?.Action != null)
                        {
                            if (sel.Action.Data.Id.Value > 0) actionGuids.Add(sel.Action.Data.Id.Value);
                            CollectComboParams(sel.Action.ComboParams, actionGuids);
                        }
                    }
                }
            }

            HumanoidEnemyAiControllerData humAi = ai.TryCast<HumanoidEnemyAiControllerData>();
            long mainWeapon = 0L;
            long offWeapon = 0L;
            bool isHumanoid = humAi != null;
            if (humAi != null)
            {
                mainWeapon = humAi.Weapon.Id.Value;
                offWeapon = humAi.OffHandItem.Id.Value;
                if (humAi.UnsheatheConfig != null && humAi.UnsheatheConfig.Enabled)
                {
                    long s = humAi.UnsheatheConfig.SheatheActionData.Id.Value;
                    long u = humAi.UnsheatheConfig.UnsheatheActionData.Id.Value;
                    if (s > 0) actionGuids.Add(s);
                    if (u > 0) actionGuids.Add(u);
                }
            }

            return new PreflightControllerInfo
            {
                Guid = ai.Guid.Value,
                Name = ai.Path ?? "",
                IsHumanoid = isHumanoid,
                MainWeaponGuid = mainWeapon,
                OffhandWeaponGuid = offWeapon,
                ActionGuids = actionGuids.ToArray(),
            };
        }

        public PreflightWeaponInfo ReadWeapon(long weaponGuid)
        {
            EnemyWeaponData w = FindAsset(weaponGuid)?.TryCast<EnemyWeaponData>();
            if (w == null) return null;

            var actionGuids = new List<long>();
            CollectActionList(w.ActionList, actionGuids);
            CollectUnlockActions(w.UnlockActions, actionGuids);

            var reactions = new List<long>();
            if (w.RecoilReaction.Id.Value > 0) reactions.Add(w.RecoilReaction.Id.Value);
            if (w.ParriedHitReaction.Id.Value > 0) reactions.Add(w.ParriedHitReaction.Id.Value);

            return new PreflightWeaponInfo
            {
                Guid = w.Guid.Value,
                Name = w.Path ?? "",
                WeaponColliderDataGuid = w.WeaponCollider.Id.Value,
                ActionGuids = actionGuids.ToArray(),
                ReactionActionGuids = reactions.ToArray(),
            };
        }

        public PreflightViewInfo ReadView(long viewGuid, long fallbackEntityViewGuid)
        {
            long targetGuid = viewGuid > 0 ? viewGuid : fallbackEntityViewGuid;
            if (targetGuid <= 0) return null;

            PreflightViewInfo cached = ViewPreflightCache.TryGet(targetGuid);
            if (cached != null) return cached;

            EntityViewData simView = FindAsset(targetGuid)?.TryCast<EntityViewData>();
            return new PreflightViewInfo
            {
                ViewGuid = targetGuid,
                ViewName = simView?.Path ?? "",
                ExistsInSimulation = simView != null && simView.Pointer != IntPtr.Zero,
                WrapperLoaded = false,
                PrefabResolved = false,
            };
        }

        public PreflightActionInfo ReadAction(long actionGuid)
        {
            ActionData action = FindAsset(actionGuid)?.TryCast<ActionData>();
            if (action == null) return null;

            var followups = new List<long>();
            MeleeAttackDataBase melee = action.TryCast<MeleeAttackDataBase>();
            if (melee != null)
            {
                if (melee.AutoFollowupAction.Id.Value > 0) followups.Add(melee.AutoFollowupAction.Id.Value);
                if (melee.RecoilReaction.Id.Value > 0) followups.Add(melee.RecoilReaction.Id.Value);
                if (melee.ParriedHitReaction.Id.Value > 0) followups.Add(melee.ParriedHitReaction.Id.Value);
            }

            var spawnEntities = new List<long>();
            var spawnMinions = new List<PreflightSpawnMinionRef>();
            var projectiles = new List<long>();
            var colliders = new List<PreflightColliderRef>();

            TimelineActionData tl = action.TimelineData;
            if (tl != null)
            {
                if (tl.SpawnEntityEvents != null)
                {
                    for (int i = 0; i < tl.SpawnEntityEvents.Count; i++)
                    {
                        ActionSpawnEntityEvent ev = tl.SpawnEntityEvents[i];
                        if (ev != null && ev.entityToSpawn.Id.Value > 0)
                        {
                            spawnEntities.Add(ev.entityToSpawn.Id.Value);
                        }
                    }
                }

                if (tl.SpawnMinionEvents != null)
                {
                    for (int i = 0; i < tl.SpawnMinionEvents.Count; i++)
                    {
                        SpawnMinionEvent ev = tl.SpawnMinionEvents[i];
                        if (ev != null)
                        {
                            spawnMinions.Add(new PreflightSpawnMinionRef(
                                ev.MinionToSpawn.Id.Value,
                                ev.ActionToPlayOnSpawn.Id.Value));
                        }
                    }
                }

                if (tl.ProjectileEvents != null)
                {
                    for (int i = 0; i < tl.ProjectileEvents.Count; i++)
                    {
                        ActionProjectileEvent ev = tl.ProjectileEvents[i];
                        if (ev != null && ev.OverrideProjectile.Id.Value > 0)
                        {
                            projectiles.Add(ev.OverrideProjectile.Id.Value);
                        }
                    }
                }

                if (tl.WeaponColliders != null)
                {
                    for (int i = 0; i < tl.WeaponColliders.Count; i++)
                    {
                        QuantumWeaponCollider wc = tl.WeaponColliders[i];
                        if (wc != null && wc.ColliderIdRef.Id.Value > 0)
                        {
                            colliders.Add(new PreflightColliderRef(wc.ColliderIdRef.Id.Value, wc.IsOptional));
                        }
                    }
                }
            }

            return new PreflightActionInfo
            {
                Guid = action.Guid.Value,
                Name = action.Path ?? "",
                FollowupActionGuids = followups.ToArray(),
                SpawnEntityGuids = spawnEntities.ToArray(),
                SpawnMinions = spawnMinions.ToArray(),
                ProjectileGuids = projectiles.ToArray(),
                WeaponColliders = colliders.ToArray(),
            };
        }

        public bool ProjectileExists(long projectileGuid) =>
            projectileGuid > 0 && FindAsset(projectileGuid) != null;

        public bool WeaponColliderDataExists(long weaponColliderDataGuid) =>
            weaponColliderDataGuid > 0 && FindAsset(weaponColliderDataGuid)?.TryCast<WeaponColliderData>() != null;

        public bool HasWeaponCollider(long weaponColliderDataGuid, long colliderIdGuid)
        {
            if (weaponColliderDataGuid <= 0 || colliderIdGuid <= 0) return false;
            WeaponColliderData data = FindAsset(weaponColliderDataGuid)?.TryCast<WeaponColliderData>();
            if (data == null || data.Colliders == null) return false;

            var arr = data.Colliders;
            for (int i = 0; i < arr.Length; i++)
            {
                WeaponColliderData.WeaponCollider wc = arr[i];
                if (wc != null && wc.ColliderID.Id.Value == colliderIdGuid)
                {
                    return true;
                }
            }
            return false;
        }

        public PreflightDamageResolverInfo ReadDamageResolver(long damageResolverGuid)
        {
            DamageResolverData dr = FindAsset(damageResolverGuid)?.TryCast<DamageResolverData>();
            if (dr == null) return null;

            return new PreflightDamageResolverInfo
            {
                Guid = dr.Guid.Value,
                DefaultHitReactionGuid = dr.DefaultHitReaction.Id.Value,
                StaggerHitReactionGuid = dr.StaggerHitReaction.Id.Value,
                DeathHitReactionGuid = dr.DeathHitReaction.Id.Value,
            };
        }

        private static void CollectActionList(ActionListContainer container, List<long> target)
        {
            if (container == null || container.ActionGroups == null) return;
            var groups = container.ActionGroups;
            for (int g = 0; g < groups.Length; g++)
            {
                var group = groups[g];
                var actions = group?.Actions;
                if (actions == null) continue;
                CollectActionSelections(actions, target);
            }
        }

        private static void CollectActionSelections(Il2CppReferenceArray<ActionSelection> actions, List<long> target)
        {
            if (actions == null) return;
            for (int a = 0; a < actions.Length; a++)
            {
                ActionSelection sel = actions[a];
                if (sel != null)
                {
                    if (sel.Data.Id.Value > 0) target.Add(sel.Data.Id.Value);
                    CollectComboParams(sel.ComboParams, target);
                }
            }
        }

        private static void CollectUnlockActions(UnlockActionListContainer container, List<long> target)
        {
            if (container == null || container.Actions == null) return;
            var arr = container.Actions;
            for (int i = 0; i < arr.Length; i++)
            {
                UnlockActionSelection u = arr[i];
                if (u?.Action != null)
                {
                    if (u.Action.Data.Id.Value > 0) target.Add(u.Action.Data.Id.Value);
                    CollectComboParams(u.Action.ComboParams, target);
                }
            }
        }

        private static void CollectComboParams(Il2CppReferenceArray<ComboParams> combos, List<long> target)
        {
            if (combos == null) return;
            for (int c = 0; c < combos.Length; c++)
            {
                ComboParams cp = combos[c];
                if (cp != null && cp.Action.Id.Value > 0)
                {
                    target.Add(cp.Action.Id.Value);
                }
            }
        }
    }
}
