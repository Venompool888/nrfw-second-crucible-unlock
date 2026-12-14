using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using Nrfw;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Registers private DynamicAssetDB clones and InstanceDataStorageSystem entries for
    /// The Winged Mother boss encounter and Bat Parasite summons (T-175).
    /// Zero mutation of shipped QDB assets (preserving friendly Necromancy spider_bat 100%).
    /// </summary>
    internal static class WingedMotherAssets
    {
        private sealed class StorageOwnership
        {
            public readonly Dictionary<long, AssetObject> Assets = new();
            public readonly Dictionary<long, Tree> Trees = new();
            public readonly Dictionary<long, RuntimeNpcAttachments> Blocks = new();
        }

        private static readonly object Sync = new();
        private static readonly Dictionary<IntPtr, StorageOwnership> OwnersByStorage = new();
        private static readonly WingedMotherCircuitBreaker Breaker = new("assets", maxErrors: 5);

        private static volatile bool _ready;
        private static volatile bool _parasiteKillFallZeroed;
        private static long _activeStoragePtr;
        private static AssetObject _privatePincerGrabAsset;
        private static AssetObject _privateFrenzyProjectileAsset;
        private static ActionData _shippedFrenzyProjectileAction;
        private static bool _hooksInstalled;

        internal static bool IsReady => _ready;
        internal static bool IsParasiteKillFallZeroed => _parasiteKillFallZeroed;
        internal static long ActiveStoragePtr => Volatile.Read(ref _activeStoragePtr);

        internal static AssetObject GetPrivatePincerGrabAsset()
        {
            lock (Sync) return _privatePincerGrabAsset;
        }

        internal static AssetObject GetPrivateFrenzyProjectileAsset()
        {
            lock (Sync) return _privateFrenzyProjectileAsset;
        }

        internal static ActionData GetShippedFrenzyProjectileAction()
        {
            lock (Sync) return _shippedFrenzyProjectileAction;
        }

        internal static void InstallHooks(HarmonyLib.Harmony owner)
        {
            if (_hooksInstalled) return;
            WingedMotherLog.Patch(
                owner,
                typeof(InitializeContentSystem),
                "OnInit",
                new[] { typeof(Frame) },
                typeof(WingedMotherAssets),
                postfix: nameof(AfterContentInit),
                expectedReturnType: typeof(void));
            _hooksInstalled = true;
            WingedMotherLog.Info("[assets] installed InitializeContentSystem.OnInit postfix");
        }

        internal static void ResetSession()
        {
            lock (Sync)
            {
                _ready = false;
                _parasiteKillFallZeroed = false;
                Volatile.Write(ref _activeStoragePtr, 0L);
                _privatePincerGrabAsset = null;
                _privateFrenzyProjectileAsset = null;
                _shippedFrenzyProjectileAction = null;
                OwnersByStorage.Clear();
                Breaker.Reset();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterContentInit(Frame __0)
        {
            if (__0 == null || Breaker.IsTripped) return;
            if (!WingedMotherConfig.Current.Enabled) return;
            try
            {
                EnsureReady(__0);
            }
            catch (Exception ex)
            {
                Breaker.Record("InitializeContentSystem.OnInit", ex);
            }
        }

        internal static bool EnsureReady(Frame f)
        {
            if (f == null || Breaker.IsTripped) return false;
            if (!WingedMotherConfig.Current.Enabled) return false;
            if (!FrameWriteGate.Allows(f)) return false;

            var storage = f.InstanceDataStorage;
            if (storage == null || storage.Pointer == IntPtr.Zero) return false;
            long storagePtr = storage.Pointer.ToInt64();

            if (_ready && Volatile.Read(ref _activeStoragePtr) == storagePtr)
                return true;

            lock (Sync)
            {
                if (_ready && Volatile.Read(ref _activeStoragePtr) == storagePtr)
                    return true;

                try
                {
                    if (!OwnersByStorage.TryGetValue(storage.Pointer, out var owned))
                    {
                        owned = new StorageOwnership();
                        OwnersByStorage[storage.Pointer] = owned;
                    }

                    RegisterAllAssetsLocked(f, storage, owned);

                    Volatile.Write(ref _activeStoragePtr, storagePtr);
                    _ready = true;
                    return true;
                }
                catch (Exception ex)
                {
                    _ready = false;
                    Breaker.Record("EnsureReady", ex);
                    return false;
                }
            }
        }

        private static void RegisterAllAssetsLocked(Frame f, InstanceDataStorageSystem storage, StorageOwnership owned)
        {
            var cfg = WingedMotherConfig.Current;
            int maxParasites = Math.Clamp(
                cfg.MaxLiveParasites,
                WingedMotherCatalog.MinMaxLiveParasites,
                WingedMotherCatalog.MaxMaxLiveParasites);

            // Cache shipped 360 Frenzy Projectile action for EntityView.GetActionView remapping.
            var shippedFrenzy = FindShippedAsset<ActionData>(f, WingedMotherCatalog.FrenzyProjectileAction);
            if (shippedFrenzy == null)
                throw new InvalidOperationException("Shipped spiderBat360FrenzyProjectileAttackData missing: " + WingedMotherCatalog.FrenzyProjectileAction);
            _shippedFrenzyProjectileAction = shippedFrenzy;

            // 1. Private cloned falling boulder ProjectileData + 360 Frenzy Projectile action
            //    (sets Speed = 0.01 m/s to prevent 14,400x Div0 at ProjectileData.UpdateReleasedProjectile @ 0x5B4FB4D,
            //     clears Allow3DRotation & AlignToVelocity for LookRotation @ 0x5B4FE4A safety,
            //     and sets WeaponColliders[12].IsProjectile = true).
            bool frenzyFixed = false;
            if (cfg.EnableFrenzyProjectileFix)
            {
                var projAsset = FindDynamicAsset<ProjectileData>(f, WingedMotherCatalog.PrivateFallingProjectileDataGuid);
                if (projAsset == null)
                {
                    var clonedProj = DeepCloneAsset<ProjectileData>(f, WingedMotherCatalog.FallingProjectileData, "spiderBatFallingProjectileData");
                    // Shipped spiderBatFallingProjectileData has Speed == 0, which divides by zero at
                    // ProjectileData.UpdateReleasedProjectile @ 0x5B4FB4D (idiv [r12+0x60]) before gravity runs.
                    // RawValue = 655 (0.01 m/s) gives exact speedRatio = (655 << 16) / 655 = 65536 (1.0)
                    // with ~1.3 cm horizontal drift over the ~1.3 s drop while letting Gravity = 10.0 drop boulders cleanly.
                    clonedProj.Speed = new FP { RawValue = 655L };
                    clonedProj.Allow3DRotation = false;
                    clonedProj.AlignToVelocity = false;
                    RegisterDynamicAsset(f, owned, clonedProj, WingedMotherCatalog.PrivateFallingProjectileDataGuid, "nrfw/winged_mother/falling_projectile");
                    projAsset = clonedProj;
                }
                else
                {
                    if (projAsset.Speed.RawValue == 0L)
                        projAsset.Speed = new FP { RawValue = 655L };
                    owned.Assets[WingedMotherCatalog.PrivateFallingProjectileDataGuid] = projAsset;
                }

                // InstantiationAPI.Create (@ 0x5F50ED2) resolves ProjectileData via InstanceDataStorageSystem.Resolve(EntityDataId)
                // and throws InstanceDataLookupException on a miss; DynamicAssetDB alone is not enumerated by native export.
                EnsureInStorage(WingedMotherCatalog.PrivateFallingProjectileDataGuid, (EntityData)projAsset, LookupEntityData, x => storage.Add(x), storage);
                var resolvedProj = storage.Resolve(new EntityDataId { InternalId = WingedMotherCatalog.PrivateFallingProjectileDataGuid }).Get(f);
                if (resolvedProj == null || resolvedProj.Pointer != projAsset.Pointer)
                    throw new InvalidOperationException("Native Resolve readback mismatch for PrivateFallingProjectileDataGuid");

                long projViewGuid = projAsset.ViewData.Id.Value != 0L
                    ? projAsset.ViewData.Id.Value
                    : WingedMotherCatalog.FallingProjectileViewData;
                if (projViewGuid != 0L)
                {
                    var projViewData = FindAnyAsset<EntityViewData>(f, projViewGuid);
                    if (projViewData != null)
                        EnsureInStorage(projViewGuid, projViewData, LookupView, x => storage.Add(x), storage);
                }

                var existingFrenzy = FindDynamicAsset<PhaseTransitioningProjectileAttackData>(f, WingedMotherCatalog.PrivateFrenzyProjectileActionGuid);
                if (existingFrenzy == null)
                {
                    var clonedFrenzy = DeepCloneAsset<PhaseTransitioningProjectileAttackData>(f, WingedMotherCatalog.FrenzyProjectileAction, "spiderBat360FrenzyProjectile");
                    frenzyFixed = ApplyFrenzyProjectileFix(clonedFrenzy);
                    RegisterDynamicAsset(f, owned, clonedFrenzy, WingedMotherCatalog.PrivateFrenzyProjectileActionGuid, "nrfw/winged_mother/frenzy_projectile");
                    _privateFrenzyProjectileAsset = clonedFrenzy;
                }
                else
                {
                    owned.Assets[WingedMotherCatalog.PrivateFrenzyProjectileActionGuid] = existingFrenzy;
                    _privateFrenzyProjectileAsset = existingFrenzy;
                    frenzyFixed = true;
                }
            }
            else
            {
                _privateFrenzyProjectileAsset = null;
            }

            // 2. Private cloned Pincer Grab PairedActionData (restores LockActor/ApplyDamage/etc. sections).
            bool pincerFixed = false;
            if (cfg.EnablePincerGrabFix)
            {
                var existingGrab = FindDynamicAsset<PairedActionData>(f, WingedMotherCatalog.PrivatePincerGrabActionGuid);
                if (existingGrab == null)
                {
                    var clonedGrab = DeepCloneAsset<PairedActionData>(f, WingedMotherCatalog.PincerGrabAction, "spiderBatPincerGrab");
                    ApplyPincerGrabFix(clonedGrab);
                    RegisterDynamicAsset(f, owned, clonedGrab, WingedMotherCatalog.PrivatePincerGrabActionGuid, "nrfw/winged_mother/pincer_grab");
                    _privatePincerGrabAsset = clonedGrab;
                    pincerFixed = true;
                }
                else
                {
                    owned.Assets[WingedMotherCatalog.PrivatePincerGrabActionGuid] = existingGrab;
                    _privatePincerGrabAsset = existingGrab;
                    pincerFixed = true;
                }
            }
            else
            {
                _privatePincerGrabAsset = null;
            }

            // 3. Private cloned Winged Mother AI Controller (unmutes Spawning group, fixes OwnMinionCount, remaps actions).
            bool jumpBackWired = false;
            var bossAi = FindDynamicAsset<SpiderBatBossAiControllerData>(f, WingedMotherCatalog.PrivateBossAiGuid);
            if (bossAi == null)
            {
                bossAi = DeepCloneAsset<SpiderBatBossAiControllerData>(f, WingedMotherCatalog.SpiderBatBossAiController, "spiderBatBossAiController");
                jumpBackWired = ConfigureBossAiController(bossAi, maxParasites, frenzyFixed, pincerFixed, cfg.EnableJumpBackRestoration);
                RegisterDynamicAsset(f, owned, bossAi, WingedMotherCatalog.PrivateBossAiGuid, "nrfw/winged_mother/boss_ai");
            }
            else
            {
                owned.Assets[WingedMotherCatalog.PrivateBossAiGuid] = bossAi;
                jumpBackWired = FindActionSelection(bossAi.ActionList?.ActionGroups, WingedMotherCatalog.JumpBackAction) != null;
            }

            // 4. Private cloned Winged Mother NpcGenericData (keeps shipped spiderBatBossData & spiderBatBossViewData).
            var bossNpc = FindDynamicAsset<NpcGenericData>(f, WingedMotherCatalog.PrivateBossNpcGuid);
            if (bossNpc == null)
            {
                bossNpc = DeepCloneAsset<NpcGenericData>(f, WingedMotherCatalog.NpcSpiderBatBoss, "npcSpiderBatBoss");
                ConfigureBossNpcData(bossNpc);
                RegisterDynamicAsset(f, owned, bossNpc, WingedMotherCatalog.PrivateBossNpcGuid, "nrfw/winged_mother/boss_npc");
            }
            else
            {
                owned.Assets[WingedMotherCatalog.PrivateBossNpcGuid] = bossNpc;
            }

            // 5. Private cloned Bat Parasite EntityData (KillFallHeight = 0, IsBoss = false).
            var parasiteEntity = FindDynamicAsset<GenericNpcEntityData>(f, WingedMotherCatalog.PrivateParasiteEntityDataGuid);
            if (parasiteEntity == null)
            {
                parasiteEntity = DeepCloneAsset<GenericNpcEntityData>(f, WingedMotherCatalog.DonorPlaguedBoomerWormData, "plaguedBoomerWormData");
                parasiteEntity.KillFallHeight = default;
                parasiteEntity.IsBoss = false;
                RegisterDynamicAsset(f, owned, parasiteEntity, WingedMotherCatalog.PrivateParasiteEntityDataGuid, "nrfw/winged_mother/parasite_entity");
            }
            else
            {
                owned.Assets[WingedMotherCatalog.PrivateParasiteEntityDataGuid] = parasiteEntity;
            }
            _parasiteKillFallZeroed = parasiteEntity.KillFallHeight.RawValue == 0L;

            // 6. Private cloned Bat Parasite AI Controller (FirstCombatActionDelay = 0..0.4s).
            var parasiteAi = FindDynamicAsset<AiControllerData>(f, WingedMotherCatalog.PrivateParasiteAiGuid);
            if (parasiteAi == null)
            {
                parasiteAi = DeepCloneAsset<AiControllerData>(f, WingedMotherCatalog.DonorPlaguedBoomerWormAi, "plaguedBoomerWormAi");
                ConfigureParasiteAiController(parasiteAi);
                RegisterDynamicAsset(f, owned, parasiteAi, WingedMotherCatalog.PrivateParasiteAiGuid, "nrfw/winged_mother/parasite_ai");
            }
            else
            {
                owned.Assets[WingedMotherCatalog.PrivateParasiteAiGuid] = parasiteAi;
            }

            // 7. Private cloned Bat Parasite NpcGenericData (clear SpawnRate, NativeRegions, Loot).
            var parasiteNpc = FindDynamicAsset<NpcGenericData>(f, WingedMotherCatalog.PrivateParasiteNpcGuid);
            if (parasiteNpc == null)
            {
                parasiteNpc = DeepCloneAsset<NpcGenericData>(f, WingedMotherCatalog.DonorNpcPlaguedBoomerWorm, "npcPlaguedBoomerWorm");
                ConfigureParasiteNpcData(parasiteNpc);
                RegisterDynamicAsset(f, owned, parasiteNpc, WingedMotherCatalog.PrivateParasiteNpcGuid, "nrfw/winged_mother/parasite_npc");
            }
            else
            {
                owned.Assets[WingedMotherCatalog.PrivateParasiteNpcGuid] = parasiteNpc;
            }

            // Register dependencies, compiled BehaviorTrees, and RuntimeNpcAttachments in InstanceDataStorageSystem.
            RegisterNpcGraphInStorage(f, storage, owned, bossNpc, WingedMotherCatalog.SpiderBatBossEntityData, bossAi, "boss");
            RegisterNpcGraphInStorage(f, storage, owned, parasiteNpc, WingedMotherCatalog.PrivateParasiteEntityDataGuid, parasiteAi, "parasite");

            WingedMotherLog.Diag("PROVENANCE",
                "assets_ready bossNpc=0x" + WingedMotherCatalog.PrivateBossNpcGuid.ToString("X16") +
                " bossAi=0x" + WingedMotherCatalog.PrivateBossAiGuid.ToString("X16") +
                " [NATIVE_BUG_FIX:spawningUnmuted=" + (maxParasites > 0) + ",ownMinionCountCap=" + maxParasites +
                ",frenzyProjectileFix=" + frenzyFixed + ",boulderSpeed=0.01,backLeftStompCd=5.0s,aiRandomRange=0..1,frenzySharedCd=A1,summonSharedCd=A2]" +
                " [MOD_COMPLETION:pincerGrabFix=" + pincerFixed + ",bossPoiseAffix=enemyAffixPoiseDamage3Medium]" +
                " [RESTORED_NATIVE_ASSET:jumpBack=" + jumpBackWired + ",parasiteCombatSpeed=" + WingedMotherCatalog.ParasiteCombatSpeed.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "]" +
                " [MOD_SUBSTITUTION:parasiteNpc=0x" + WingedMotherCatalog.PrivateParasiteNpcGuid.ToString("X16") +
                ",parasiteKillFallZeroed=" + _parasiteKillFallZeroed + "]");
        }

        private static bool ApplyFrenzyProjectileFix(PhaseTransitioningProjectileAttackData frenzy)
        {
            frenzy.ProjectileData = new AssetRefProjectileData
            {
                Id = new AssetGuid { Value = WingedMotherCatalog.PrivateFallingProjectileDataGuid }
            };

            bool patched = false;
            if (PatchProjectileColliderList(frenzy.TimelineData))
                patched = true;

            var states = frenzy.States;
            if (states != null)
            {
                for (int i = 0; i < states.Count; ++i)
                {
                    var st = states[i];
                    if (st != null && (frenzy.TimelineData == null || st.Pointer != frenzy.TimelineData.Pointer))
                    {
                        if (PatchProjectileColliderList(st))
                            patched = true;
                    }
                }
            }

            if (!patched)
                WingedMotherLog.Warn("[assets] spiderBat360FrenzyProjectileAttackData had no WeaponCollider[12] to set IsProjectile=true");
            return patched;
        }

        private static bool PatchProjectileColliderList(TimelineActionData tl)
        {
            var colliders = tl?.WeaponColliders;
            if (colliders == null || colliders.Count == 0) return false;

            int idx = colliders.Count > 12 ? 12 : colliders.Count - 1;
            var target = colliders[idx];
            if (target == null) return false;

            var cloned = target.Clone();
            cloned.IsProjectile = true;
            colliders[idx] = cloned;
            return true;
        }

        private static void ApplyPincerGrabFix(PairedActionData grab)
        {
            var baked = grab.Baked ?? throw new InvalidOperationException("PairedActionData.Baked missing on cloned pincerGrab");

            // AttackerData: StateInfos[0].End = 5.88333s (Raw=385570), TimeOffset = 0
            if (baked.AttackerData?.TimelineData != null)
            {
                var tl = baked.AttackerData.TimelineData;
                tl.Duration = new FP { RawValue = 385570L }; // 5.88333s
                var secs = new Il2CppSystem.Collections.Generic.List<ActionSection2>();
                secs.Add(MakeSection(QuantumActionSectionId.LockActor, 0L, 385570L, -1));
                secs.Add(MakeSection(QuantumActionSectionId.Invincibility, 83012L, 316757L, -1)); // 1.26666s..4.83333s
                secs.Add(MakeSection(QuantumActionSectionId.DisableDynamicCollision, 83012L, 316757L, -1));
                secs.Add(MakeSection(QuantumActionSectionId.ApplyDamage, 235930L, 262144L, -1)); // 3.600s..4.000s
                secs.Add(MakeSection(QuantumActionSectionId.SynchronizeRotation, 83012L, 111411L, -1)); // 1.26666s..1.700s
                tl.Sections = secs;
            }

            // AttackerMissedData: TimeOffset = 1.26666s, Duration = 1.500s (Raw=98304)
            if (baked.AttackerMissedData?.TimelineData != null)
            {
                var tl = baked.AttackerMissedData.TimelineData;
                tl.Duration = new FP { RawValue = 98304L }; // 1.500s
                var secs = new Il2CppSystem.Collections.Generic.List<ActionSection2>();
                secs.Add(MakeSection(QuantumActionSectionId.LockActor, 0L, 98304L, -1));
                secs.Add(MakeSection(QuantumActionSectionId.InterruptibleByMovement, 85197L, 98304L, -1)); // 1.300s..1.500s
                tl.Sections = secs;
            }

            // VictimData: StateInfos[0].End = 3.56667s (Raw=233745), TimeOffset = 1.26666s
            if (baked.VictimData?.TimelineData != null)
            {
                var tl = baked.VictimData.TimelineData;
                tl.Duration = new FP { RawValue = 233745L }; // 3.56667s
                var secs = new Il2CppSystem.Collections.Generic.List<ActionSection2>();
                secs.Add(MakeSection(QuantumActionSectionId.LockActor, 0L, 233745L, -1));
                secs.Add(MakeSection(QuantumActionSectionId.Invincibility, 0L, 233745L, -1));
                secs.Add(MakeSection(QuantumActionSectionId.DisableDynamicCollision, 0L, 209715L, -1)); // 0..3.200s
                secs.Add(MakeSection(QuantumActionSectionId.MoveToIdealPosition, 0L, 32768L, -1)); // 0..0.500s
                secs.Add(MakeSection(QuantumActionSectionId.SynchronizeRotation, 0L, 32768L, -1)); // 0..0.500s
                tl.Sections = secs;
            }

            // Match chickenBatGrabData (4141261882829452600) strike modifier if shipped is 0.
            var strike = grab.Strike;
            if (strike.DamageCompoundingPercentageModifier.RawValue == 0L)
            {
                strike.DamageCompoundingPercentageModifier = new FP { RawValue = 49152L }; // 0.75
                grab.Strike = strike;
            }
        }

        private static ActionSection2 MakeSection(QuantumActionSectionId id, long startRaw, long endRaw, int mask)
        {
            var start = new FP { RawValue = startRaw };
            var end = new FP { RawValue = endRaw };
            return new ActionSection2
            {
                Id = id,
                Start = start,
                End = end,
                WindowsStartTime = start,
                WindowEndTime = end,
                Mask = (ActionType)mask,
            };
        }

        private static bool ConfigureBossAiController(
            SpiderBatBossAiControllerData ai,
            int maxParasites,
            bool remapFrenzyProjectile,
            bool remapPincerGrab,
            bool enableJumpBack)
        {
            var groups = ai.ActionList?.ActionGroups;
            if (groups == null || groups.Length < 2)
                throw new InvalidOperationException("spiderBatBossAiControllerData ActionGroups layout unexpected: count=" + (groups?.Length ?? -1));

            // 1. Group 0: remap private FrenzyProjectile & PincerGrab GUIDs, and optionally append JumpBack.
            var group0 = groups[0];
            var actions0 = group0?.Actions;
            if (actions0 == null)
                throw new InvalidOperationException("spiderBatBossAiControllerData ActionGroups[0].Actions is null");

            for (int i = 0; i < actions0.Length; ++i)
            {
                var sel = actions0[i];
                if (sel == null) continue;
                long actGuid = sel.Data.Id.Value;
                if (remapFrenzyProjectile && actGuid == WingedMotherCatalog.FrenzyProjectileAction)
                    sel.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = WingedMotherCatalog.PrivateFrenzyProjectileActionGuid } };
                else if (remapPincerGrab && actGuid == WingedMotherCatalog.PincerGrabAction)
                    sel.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = WingedMotherCatalog.PrivatePincerGrabActionGuid } };
            }

            bool jumpBackAdded = false;
            if (enableJumpBack)
            {
                ActionSelection srcJumpBack = FindActionSelection(ai.OverwhelmedConfig?.ActionList?.ActionGroups, WingedMotherCatalog.JumpBackAction);
                if (srcJumpBack != null && FindActionSelection(groups, WingedMotherCatalog.JumpBackAction) == null)
                {
                    // Allocate a fresh ActionSelection + ActionSelectionParams copy so OverwhelmedConfig stays untouched (LOW-1).
                    var jumpBackCopy = CloneJumpBackForGroup0(srcJumpBack);
                    var combined = new ActionSelection[actions0.Length + 1];
                    for (int i = 0; i < actions0.Length; ++i) combined[i] = actions0[i];
                    combined[actions0.Length] = jumpBackCopy;
                    var newArray = BuildActionSelectionArray(combined);
                    SetGroupReferenceField(groups, 0, "Actions", newArray.Pointer);
                    jumpBackAdded = true;
                }
            }

            // 2. Group 1 ("Copied from legacy / Spawning"): unmute (only when maxParasites > 0) & fix OwnMinionCount(860) native bug!
            var group1 = groups[1];
            if (group1 == null || group1.DebugParams == null)
                throw new InvalidOperationException("spiderBatBossAiControllerData ActionGroups[1].DebugParams is null");

            // Respect MaxLiveParasites == 0 by keeping Group 1 muted instead of silently promoting 0 to 1 (H-4 / MEDIUM-2).
            group1.DebugParams.Mute = maxParasites <= 0;

            var conds1 = group1.Conditions;
            if (conds1 == null || conds1.Length < 2)
                throw new InvalidOperationException("spiderBatBossAiControllerData ActionGroups[1].Conditions unexpected length");

            bool fixedOwnMinion = false;
            for (int i = 0; i < conds1.Length; ++i)
            {
                if ((int)conds1[i].Parameter == 860) // OwnMinionCount
                {
                    conds1[i] = new ConditionData
                    {
                        Parameter = (ConditionType)860,
                        Flags = 0,
                        PackedBits = 0, // Native CheckOwnMinionCount (0x5F98F00) evaluates count < Fp0
                        Fp0 = new FP { RawValue = (long)maxParasites * 65536L },
                        Fp1 = default,
                    };
                    fixedOwnMinion = true;
                }
            }
            if (!fixedOwnMinion)
                throw new InvalidOperationException("OwnMinionCount(860) condition not found on ActionGroups[1]");

            // 3. Phase 44 Ruling 4: Moon-native AI utility calibration across Group 0 & Group 1.
            //    ActionUtilitySelector.SortByUtility (@ 0x5BADFA0) is deterministic descending argmax with first-index
            //    tie-break (jge). Shipped spiderBatBossAiControllerData omitted RandomRange(10) additives, VariationFrac,
            //    and CooldownChannel wiring, locking [0] claw_swipe_right (1.5s CD) <-> [3] lunge_and_bite (2.0s CD) into
            //    a 62% ping-pong loop that mathematically starved 6/19 native moves.
            TuneBossActionGroup(groups[0]?.Actions);
            TuneBossActionGroup(groups[1]?.Actions);

            return jumpBackAdded;
        }

        private static void TuneBossActionGroup(Il2CppReferenceArray<ActionSelection> actions)
        {
            if (actions == null) return;
            for (int i = 0; i < actions.Length; ++i)
            {
                var sel = actions[i];
                if (sel?.SelectionParams == null) continue;
                TuneBossActionSelection(sel);
            }
        }

        private static void TuneBossActionSelection(ActionSelection sel)
        {
            var sp = sel.SelectionParams;
            long shippedGuid = WingedMotherCatalog.ResolveShippedActionGuid(sel.Data.Id.Value);

            const double VariationFrac = 0.30; // RawValue = 19661, matching shipped working bosses
            double? newBaseWeight = null;
            double? newCooldownSec = null;
            double clearancePenaltyY = 0.0;
            CooldownChannel? sharedChannel = null;
            double sharedMinDelaySec = 0.0;
            double? newMinDist = null;

            switch (shippedGuid)
            {
                case WingedMotherCatalog.ClawSwipeRightAction:
                    newBaseWeight = 1.0;
                    newCooldownSec = 5.0; // Breaks 2.23s > 1.5s ping-pong with LungeAndBite
                    break;
                case WingedMotherCatalog.LungeAndBiteAction:
                    newBaseWeight = 1.0;
                    newCooldownSec = 5.0; // Breaks 2.23s > 2.0s ping-pong with ClawSwipeRight
                    break;
                case WingedMotherCatalog.BackLeftLegStompAction:
                    // Native bug: shipped with BaseCooldown = 0.0s (vs mirror backRightLegStomp = 5.0s).
                    newCooldownSec = WingedMotherCatalog.BackLegStompFixedCooldownSec;
                    break;
                case WingedMotherCatalog.Spin360Action:
                    newBaseWeight = WingedMotherCatalog.Spin360TunedWeight; // 1.15 so close-range 360 spin competes cleanly
                    break;
                case WingedMotherCatalog.VerticalClawSlapAction:
                    newBaseWeight = 1.1;
                    break;
                case WingedMotherCatalog.ThreeHitComboAction:
                    newBaseWeight = 1.25;
                    break;
                case WingedMotherCatalog.WingAirBlastAction:
                    newBaseWeight = 1.3;
                    break;
                case WingedMotherCatalog.WingSlamAoeAction:
                    newBaseWeight = 10.0; // Preserve signature aerial opener & 30s periodic slam
                    break;
                case WingedMotherCatalog.PincerGrabAction:
                    // Run-4 polish: trim from W=1.6/CD=22s to W=1.30/CD=26s so grab remains a signature threat
                    // without locking the player in cutscenes 4x per 2.3-min fight.
                    newBaseWeight = WingedMotherCatalog.PincerGrabTunedWeight;
                    newCooldownSec = WingedMotherCatalog.PincerGrabTunedCooldownSec;
                    newMinDist = 4.5; // vs CombatConfig.AcceptanceDist = 4.0m (native 5.0m rarely matched in melee)
                    break;
                case WingedMotherCatalog.FrenzyNormalAction:
                    newBaseWeight = 0.9;
                    newCooldownSec = 14.0;
                    sharedChannel = CooldownChannel.A1;
                    sharedMinDelaySec = 14.0;
                    break;
                case WingedMotherCatalog.FrenzyProjectileAction:
                    newBaseWeight = 1.3;
                    newCooldownSec = 14.0;
                    sharedChannel = CooldownChannel.A1;
                    sharedMinDelaySec = 14.0;
                    break;
                case WingedMotherCatalog.Jump180RepositionAction:
                    newBaseWeight = 0.95;
                    newCooldownSec = 14.0;
                    break;
                case WingedMotherCatalog.JumpBackAction:
                    newBaseWeight = 0.95;
                    newCooldownSec = 14.0;
                    break;
                case WingedMotherCatalog.SpawnParasitesAction:
                    newBaseWeight = 1.35;
                    // Update Clearance(7m) additive Key0.Y from -1.0 -> -3.0 so 1.35 + Rand[0..1.0] - 3.0 <= -0.65 < 0
                    // when front clearance is <7m (preserving native cliff/wall safety invariant).
                    clearancePenaltyY = -3.0;
                    // Run-4 polish: share CooldownChannel.A2 (MinDelay 10s ± 30%) with ScreamAction to prevent
                    // back-to-back 11.5s double-summon stalls (e.g. scream -> egg-lay immediately at 2/3 minions).
                    sharedChannel = CooldownChannel.A2;
                    sharedMinDelaySec = WingedMotherCatalog.SummonSharedMinDelaySec;
                    break;
                case WingedMotherCatalog.ScreamAction:
                    newBaseWeight = 1.35;
                    newCooldownSec = WingedMotherCatalog.ScreamTunedCooldownSec;
                    sharedChannel = CooldownChannel.A2;
                    sharedMinDelaySec = WingedMotherCatalog.SummonSharedMinDelaySec;
                    break;
            }

            if (newBaseWeight.HasValue)
                sp.BaseWeight = FpFromDouble(newBaseWeight.Value);

            var cd = sp.Cooldown;
            if (cd == null)
            {
                cd = new ActionSelectionParams.CooldownSettings();
                sp.Cooldown = cd;
            }
            var bc = cd.BaseCooldown;
            if (newCooldownSec.HasValue)
                bc.BaseValue = FpFromDouble(newCooldownSec.Value);
            bc.VariationFrac = FpFromDouble(VariationFrac);
            cd.BaseCooldown = bc;

            if (sharedChannel.HasValue)
            {
                cd.ReceiveChannels = sharedChannel.Value;
                var evts = new Il2CppStructArray<CooldownEventData>(1);
                evts[0] = new CooldownEventData
                {
                    Type = CooldownEventType.OnExit,
                    Target = CooldownEventTarget.Self, // SendLocalEvents @ 0x5BB3E50 broadcasts across this boss's own BT actions (Group=0 is cross-entity squad only)
                    Channels = sharedChannel.Value,
                    Operation = new CooldownOperation
                    {
                        Type = CooldownOperationType.MinDelay,
                        Value = FpFromDouble(sharedMinDelaySec),
                        VariationFrac = FpFromDouble(VariationFrac),
                    },
                };
                cd.CooldownEvents = evts;
            }

            if (newMinDist.HasValue)
                AdjustMinDistanceCondition(sp, newMinDist.Value);

            ApplyRandomRangeAdditive(sp, clearancePenaltyY);
        }

        private static void ApplyRandomRangeAdditive(ActionSelectionParams sp, double clearanceKey0YOverride)
        {
            var oldAdd = sp.Additives;
            int oldLen = oldAdd?.Length ?? 0;

            bool hasRandomRange = false;
            for (int i = 0; i < oldLen; ++i)
            {
                if (oldAdd[i].Parameter == WeightType.RandomRange)
                {
                    hasRandomRange = true;
                    break;
                }
            }

            int newLen = hasRandomRange ? oldLen : oldLen + 1;
            var newAdd = new Il2CppStructArray<WeightData>(newLen);
            var randEntry = new WeightData
            {
                Parameter = WeightType.RandomRange,
                PackedBits = 0,
                Key0 = new FPVector2 { X = default, Y = default },
                Key1 = new FPVector2 { X = FpFromDouble(1.0), Y = FpFromDouble(1.0) },
            };

            for (int i = 0; i < oldLen; ++i)
            {
                var entry = oldAdd[i];
                if (entry.Parameter == WeightType.RandomRange)
                {
                    entry = randEntry;
                }
                else if (clearanceKey0YOverride < 0.0 && entry.Parameter == WeightType.Clearance)
                {
                    var k0 = entry.Key0;
                    k0.Y = FpFromDouble(clearanceKey0YOverride);
                    entry.Key0 = k0;
                }
                newAdd[i] = entry;
            }

            if (!hasRandomRange)
                newAdd[oldLen] = randEntry;

            sp.Additives = newAdd;
        }

        private static void AdjustMinDistanceCondition(ActionSelectionParams sp, double newMinDist)
        {
            var conds = sp.Conditions;
            if (conds == null || conds.Length == 0) return;

            var updated = new Il2CppStructArray<ConditionData>(conds.Length);
            for (int c = 0; c < conds.Length; ++c)
            {
                var cond = conds[c];
                if ((int)cond.Parameter == 200 && (cond.PackedBits & 1) != 0) // Distance with lower bound >= Fp0
                    cond.Fp0 = FpFromDouble(newMinDist);
                updated[c] = cond;
            }
            sp.Conditions = updated;
        }

        private static FP FpFromDouble(double value) => new FP { RawValue = (long)Math.Round(value * 65536.0) };

        private static ActionSelection CloneJumpBackForGroup0(ActionSelection src)
        {
            var copy = new ActionSelection
            {
                DebugParams = src.DebugParams != null
                    ? new ActionDebugParams
                    {
                        Name = src.DebugParams.Name,
                        Mute = false,
                        Solo = false,
                        UseColor = src.DebugParams.UseColor,
                        Color = src.DebugParams.Color,
                    }
                    : null,
                Data = src.Data,
                ActionId = src.ActionId,
                ComboParams = src.ComboParams,
            };

            var sp = src.SelectionParams;
            if (sp != null)
            {
                var cdCopy = new ActionSelectionParams.CooldownSettings();
                if (sp.Cooldown != null)
                {
                    cdCopy.Flags = sp.Cooldown.Flags;
                    var bc = sp.Cooldown.BaseCooldown;
                    bc.BaseValue = FpFromDouble(14.0);
                    bc.VariationFrac = FpFromDouble(0.30);
                    cdCopy.BaseCooldown = bc;
                    cdCopy.ReceiveChannels = sp.Cooldown.ReceiveChannels;
                    cdCopy.CooldownEvents = sp.Cooldown.CooldownEvents;
                }
                else
                {
                    cdCopy.BaseCooldown = new VariableCooldown
                    {
                        BaseValue = FpFromDouble(14.0),
                        VariationFrac = FpFromDouble(0.30),
                    };
                }

                var oldConds = sp.Conditions;
                int oldLen = oldConds?.Length ?? 0;
                var newConds = new Il2CppStructArray<ConditionData>(oldLen + 1);
                for (int c = 0; c < oldLen; ++c) newConds[c] = oldConds[c];
                newConds[oldLen] = new ConditionData
                {
                    Parameter = (ConditionType)200, // Distance
                    Flags = 0,
                    PackedBits = 2, // <= Fp1
                    Fp0 = default,
                    Fp1 = new FP { RawValue = 5L * 65536L },
                };

                copy.SelectionParams = new ActionSelectionParams
                {
                    SelectionChance = sp.SelectionChance,
                    Cooldown = cdCopy,
                    Conditions = newConds,
                    BaseWeight = FpFromDouble(0.95),
                    Additives = sp.Additives, // TuneBossActionSelection allocates a fresh Il2CppStructArray<WeightData> with RandomRange[0..1.0]
                    Multipliers = sp.Multipliers,
                    ForceValidateTarget = sp.ForceValidateTarget,
                };
            }

            return copy;
        }

        private static ActionSelection FindActionSelection(Il2CppReferenceArray<ActionSelectionGroup> groups, long actionGuid)
        {
            if (groups == null) return null;
            for (int g = 0; g < groups.Length; ++g)
            {
                var actions = groups[g]?.Actions;
                if (actions == null) continue;
                for (int a = 0; a < actions.Length; ++a)
                {
                    var sel = actions[a];
                    if (sel != null && sel.Data.Id.Value == actionGuid)
                        return sel;
                }
            }
            return null;
        }

        private static void ConfigureBossNpcData(NpcGenericData npc)
        {
            npc.EntityData = new AssetRefEntityData { Id = new AssetGuid { Value = WingedMotherCatalog.SpiderBatBossEntityData } };
            npc.ControllerData = new AssetRefAiControllerData { Id = new AssetGuid { Value = WingedMotherCatalog.PrivateBossAiGuid } };
            npc.ViewDataOverride = new AssetRefEntityViewData { Id = new AssetGuid { Value = 0L } };
            npc.TeamData = new AssetRefTeamData { Id = new AssetGuid { Value = WingedMotherCatalog.TeamEnemies } };
            npc.SpawnRate = default;
            npc.NativeRegions = new Il2CppSystem.Collections.Generic.List<GameplayBalanceRegions>();
            ClearAllLootCollections(npc);

            // Phase 8 [MOD_COMPLETION]: Append enemyAffixPoiseDamage3Medium (+3.0 PoiseDamage) matching shipped heavy bosses.
            AppendBossAffixIfMissing(npc, WingedMotherCatalog.EnemyAffixPoiseDamage3Medium);
        }

        private static void AppendBossAffixIfMissing(NpcGenericData npc, long affixGuid)
        {
            var existing = npc.AdditionalAffixes;
            int oldLen = existing?.Length ?? 0;
            for (int i = 0; i < oldLen; ++i)
            {
                if (existing[i].Id.Value == affixGuid)
                    return;
            }

            var updated = new Il2CppStructArray<AssetRefAffixData>(oldLen + 1);
            for (int i = 0; i < oldLen; ++i)
                updated[i] = existing[i];
            updated[oldLen] = new AssetRefAffixData { Id = new AssetGuid { Value = affixGuid } };
            npc.AdditionalAffixes = updated;
        }

        private static void ConfigureParasiteAiController(AiControllerData ai)
        {
            if (ai.UnlockActions != null)
                ai.UnlockActions.Actions = new Il2CppReferenceArray<UnlockActionSelection>(0);
            ai.AffixMoveset = new AssetRefAffixMovesetData();

            var combat = ai.GetCombatConfig;
            if (combat != null)
            {
                combat.FirstCombatActionDelay = new FPVector2
                {
                    X = default,
                    Y = new FP { RawValue = 26214L }, // 0.4s
                };
                // Phase 8 [RESTORED_NATIVE_ASSET]: Raise MainCombatSpeed to 2.0 so native batParasiteWalkAlt blends at ~67%.
                combat.MainCombatSpeed = new FP { RawValue = (long)Math.Round(WingedMotherCatalog.ParasiteCombatSpeed * 65536.0) };
            }
        }

        private static void ConfigureParasiteNpcData(NpcGenericData npc)
        {
            npc.EntityData = new AssetRefEntityData { Id = new AssetGuid { Value = WingedMotherCatalog.PrivateParasiteEntityDataGuid } };
            npc.ControllerData = new AssetRefAiControllerData { Id = new AssetGuid { Value = WingedMotherCatalog.PrivateParasiteAiGuid } };
            npc.TeamData = new AssetRefTeamData { Id = new AssetGuid { Value = WingedMotherCatalog.TeamEnemies } };
            npc.SpawnRate = default;
            npc.NativeRegions = new Il2CppSystem.Collections.Generic.List<GameplayBalanceRegions>();
            ClearAllLootCollections(npc);
        }

        private static void RegisterNpcGraphInStorage(
            Frame f,
            InstanceDataStorageSystem storage,
            StorageOwnership owned,
            NpcGenericData npc,
            long entityDataGuid,
            AiControllerData ai,
            string label)
        {
            long npcGuid = npc.Guid.Value;
            long aiGuid = ai.Guid.Value;

            var entityData = FindAnyAsset<EntityData>(f, entityDataGuid)
                ?? throw new InvalidOperationException("Missing EntityData for " + label + ": " + entityDataGuid);
            var viewGuid = npc.GetViewData().Id.Value;
            if (viewGuid == 0L)
            {
                var withView = entityData.TryCast<EntityDataWithViewData>();
                if (withView != null) viewGuid = withView.ViewData.Id.Value;
            }
            if (viewGuid != 0L)
            {
                var viewData = FindAnyAsset<EntityViewData>(f, viewGuid);
                if (viewData != null) EnsureInStorage(viewGuid, viewData, LookupView, x => storage.Add(x), storage);
            }

            EnsureInStorage(entityDataGuid, entityData, LookupEntityData, x => storage.Add(x), storage);
            EnsureInStorage(aiGuid, (ControllerData)ai, LookupController, x => storage.Add(x), storage);
            // ControllerData derives EntityData; SpawningAPI.SpawnEntity resolves controller in EntityData storage too.
            EnsureInStorage(aiGuid, (EntityData)ai, LookupEntityData, x => storage.Add(x), storage);
            EnsureInStorage(npcGuid, (NpcData)npc, LookupNpc, x => storage.Add(x), storage);

            var raw = new SerializedNpcAttachments();
            npc.ExportNpcBlock(f, raw);
            raw.Id = npcGuid;
            raw.NpcData = new AssetRefNpcData { Id = new AssetGuid { Value = npcGuid } };

            if (raw.TeamData.Id.Value != 0L)
            {
                var team = FindAnyAsset<TeamData>(f, raw.TeamData.Id.Value);
                if (team != null) EnsureInStorage(raw.TeamData.Id.Value, team, LookupTeam, x => storage.Add(x), storage);
            }
            if (raw.InteractionController.Id.Value != 0L)
            {
                var ic = FindAnyAsset<InteractionControllerData>(f, raw.InteractionController.Id.Value);
                if (ic != null) EnsureInStorage(raw.InteractionController.Id.Value, ic, LookupInteraction, x => storage.Add(x), storage);
            }
            if (raw.Spawner.Id.Value != 0L)
            {
                var sp = FindAnyAsset<NpcSpawnerData>(f, raw.Spawner.Id.Value);
                if (sp != null) EnsureInStorage(raw.Spawner.Id.Value, sp, LookupSpawner, x => storage.Add(x), storage);
            }

            // Build & register compiled BehaviorTree explicitly (ControllerData.GetTreeRef throws if missing!).
            var existingTree = LookupTree(storage, aiGuid);
            if (existingTree == null)
            {
                var tree = ai.CreateBehaviorTree(f.Cast<IAssetResolutionContext>());
                if (tree == null || tree.RootNode == null || tree.InstanceMemorySize <= 0)
                    throw new InvalidOperationException("BehaviorTree build failed for " + label + " ai=0x" + aiGuid.ToString("X16"));
                tree.OwnerGuid = new AssetGuid { Value = aiGuid };
                owned.Trees[aiGuid] = tree;
                storage.Add(tree);
            }
            else
            {
                owned.Trees[aiGuid] = existingTree;
            }

            // Register RuntimeNpcAttachments block so SpawningAPI.SpawnEntity & SpawnMinion resolve it natively.
            var existingBlock = LookupBlock(storage, npcGuid);
            if (existingBlock == null)
            {
                var block = RuntimeNpcAttachments.FromSerializedNpcBlock(f, raw);
                if (block == null)
                    throw new InvalidOperationException("RuntimeNpcAttachments build failed for " + label + " npc=0x" + npcGuid.ToString("X16"));
                owned.Blocks[npcGuid] = block;
                storage.Add(block);
            }
            else
            {
                owned.Blocks[npcGuid] = existingBlock;
            }
        }

        private static T DeepCloneAsset<T>(Frame f, long sourceGuid, string label) where T : AssetObject
        {
            var source = FindShippedAsset<AssetObject>(f, sourceGuid);
            if (source == null || source.TryCast<T>() == null)
                throw new InvalidOperationException("Shipped source missing or wrong type for " + label + ": " + sourceGuid);

            var serializer = f.Context?.AssetSerializer
                ?? throw new InvalidOperationException("Frame AssetSerializer unavailable for " + label);
            var bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, source);
            var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
            if (clones == null || clones.Length != 1 || clones[0] == null || clones[0].Pointer == source.Pointer)
                throw new InvalidOperationException("Deep clone failed for " + label + ": " + sourceGuid);

            var typed = clones[0].TryCast<T>()
                ?? throw new InvalidOperationException("Deep clone type mismatch for " + label + ": " + sourceGuid);
            return typed;
        }

        private static void RegisterDynamicAsset(Frame f, StorageOwnership owned, AssetObject asset, long guid, string path)
        {
            if (!WingedMotherCatalog.IsPrivateDynamicGuid(guid))
                throw new InvalidOperationException("Refusing non-private DynamicAssetDB GUID: " + guid);

            asset.Path = path;
            // Native DynamicAssetDB.AddAsset(asset, explicitGuid) rejects assets whose Guid is nonzero.
            asset.Guid = new AssetGuid { Value = 0L };
            f.AddAsset(asset, new AssetGuid { Value = guid });
            owned.Assets[guid] = asset;
        }

        internal static T FindAnyAsset<T>(Frame f, long guid) where T : AssetObject
        {
            if (f == null || guid == 0L) return null;
            var ag = new AssetGuid { Value = guid };
            var dyn = f.DynamicAssetDB?.FindAsset(ag);
            if (dyn != null)
            {
                var castDyn = dyn.TryCast<T>();
                if (castDyn != null) return castDyn;
            }
            return f.Context?.ResourceManager?.GetAsset(ag)?.TryCast<T>();
        }

        private static T FindDynamicAsset<T>(Frame f, long guid) where T : AssetObject
        {
            if (f == null || guid == 0L) return null;
            return f.DynamicAssetDB?.FindAsset(new AssetGuid { Value = guid })?.TryCast<T>();
        }

        private static T FindShippedAsset<T>(Frame f, long guid) where T : AssetObject
        {
            if (f == null || guid == 0L) return null;
            return f.Context?.ResourceManager?.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();
        }

        // ---- GC-barrier-safe IL2CPP array & struct-field writers (matching EnemyRestorationNativeBackend.cs) ----

        private static Il2CppReferenceArray<ActionSelection> BuildActionSelectionArray(ActionSelection[] actions)
        {
            var result = new Il2CppReferenceArray<ActionSelection>(actions.Length);
            int elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(result.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("ActionSelection[] ABI mismatch: elementSize=" + elementSize);
            for (int i = 0; i < actions.Length; ++i)
            {
                if (actions[i] == null) throw new InvalidOperationException("Null ActionSelection at index " + i);
                IntPtr target = IntPtr.Add(result.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(result.Pointer, target, actions[i].Pointer);
            }
            return result;
        }

        private static void SetGroupReferenceField(
            Il2CppReferenceArray<ActionSelectionGroup> groups,
            int index,
            string fieldName,
            IntPtr valuePtr)
        {
            IntPtr groupClass = Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            uint alignment = 0;
            int valueSize = IL2CPP.il2cpp_class_value_size(groupClass, ref alignment);
            int elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(groups.Pointer));
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(groupClass, fieldName);
            if (field == IntPtr.Zero || valueSize <= 0 || valueSize != elementSize ||
                !IL2CPP.il2cpp_class_is_valuetype(groupClass))
                throw new InvalidOperationException("ActionSelectionGroup[] ABI mismatch for field " + fieldName);

            int offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
            if (offset < 0 || offset + IntPtr.Size > elementSize || index < 0 || index >= groups.Length)
                throw new InvalidOperationException("ActionSelectionGroup offset invalid for field " + fieldName);

            IntPtr target = IntPtr.Add(groups.Pointer, checked(4 * IntPtr.Size + index * elementSize + offset));
            IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer, target, valuePtr);
        }

        private static void ClearAllLootCollections(NpcData npc)
        {
            var emptyLoot = new Il2CppStructArray<AssetRefLootSourceData>(0);
            ClearLootField(npc, "LootCollection", emptyLoot);
            ClearLootField(npc, "LootCollectionTwoPlayer", emptyLoot);
            ClearLootField(npc, "LootCollectionThreePlayer", emptyLoot);
            ClearLootField(npc, "LootCollectionFourPlayer", emptyLoot);
        }

        private static void ClearLootField(NpcData npc, string fieldName, Il2CppStructArray<AssetRefLootSourceData> empty)
        {
            IntPtr outer = IL2CPP.il2cpp_class_get_field_from_name(Il2CppClassPointerStore<NpcData>.NativeClassPtr, fieldName);
            IntPtr lootClass = Il2CppClassPointerStore<LootSource>.NativeClassPtr;
            IntPtr inner = IL2CPP.il2cpp_class_get_field_from_name(lootClass, "Sources");
            uint alignment = 0;
            int size = IL2CPP.il2cpp_class_value_size(lootClass, ref alignment);
            if (outer == IntPtr.Zero || inner == IntPtr.Zero || size <= 0 || !IL2CPP.il2cpp_class_is_valuetype(lootClass))
                throw new InvalidOperationException("NpcData loot field ABI mismatch: " + fieldName);

            int innerOffset = checked((int)IL2CPP.il2cpp_field_get_offset(inner)) - 2 * IntPtr.Size;
            if (innerOffset < 0 || innerOffset + IntPtr.Size > size)
                throw new InvalidOperationException("LootSource.Sources offset invalid");

            int offset = checked((int)IL2CPP.il2cpp_field_get_offset(outer) + innerOffset);
            IL2CPP.il2cpp_gc_wbarrier_set_field(npc.Pointer, IntPtr.Add(npc.Pointer, offset), empty.Pointer);
        }

        // ---- InstanceDataStorageSystem lookup helpers ----

        private static void EnsureInStorage<T>(
            long id,
            T data,
            Func<InstanceDataStorageSystem, long, T> lookup,
            Action<T> add,
            InstanceDataStorageSystem storage) where T : Il2CppObjectBase
        {
            var existing = lookup(storage, id);
            if (existing != null)
            {
                if (existing.Pointer != data.Pointer)
                    throw new InvalidOperationException("Storage identity collision for guid=" + id + " type=" + typeof(T).Name);
                return;
            }
            add(data);
        }

        private static NpcData LookupNpc(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageNpcData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static ControllerData LookupController(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageControllerData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static EntityData LookupEntityData(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageEntityData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static EntityViewData LookupView(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageEntityViewData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static TeamData LookupTeam(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageTeamData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static InteractionControllerData LookupInteraction(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageInteractionControllerData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static NpcSpawnerData LookupSpawner(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageNpcSpawnerData;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static Tree LookupTree(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageTree;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }

        private static RuntimeNpcAttachments LookupBlock(InstanceDataStorageSystem s, long id)
        {
            var st = s?.m_storageRuntimeNpcAttachments;
            if (st == null || st.m_lookup == null || st.m_storage == null) return null;
            return st.m_lookup.TryGetValue(id, out int idx) && idx >= 1 && idx <= st.m_storage.Count ? st.m_storage[idx - 1] : null;
        }
    }
}
