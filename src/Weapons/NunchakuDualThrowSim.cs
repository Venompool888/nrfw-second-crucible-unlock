using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWWeapons
{
    public sealed unsafe partial class WeaponsMod
    {
        private sealed class RegisteredDualThrowRune
        {
            internal HeroRuneData Item;
            internal MeleeAttackData Action;
            internal ProjectileData RightProjectile;
            internal ProjectileData LeftProjectile;
            internal volatile bool ViewReady;
            internal bool ShelfChecked;
            internal bool GrantChecked;
        }

        private sealed record DualThrowReadyRecord(
            IntPtr Storage,
            IntPtr RightClonePtr,
            IntPtr LeftClonePtr,
            TimelineActionData Timeline);

        private sealed class DualBoomerangSimState
        {
            internal int SideSign;
            internal bool Returning;
            internal bool Caught;
            internal bool HasOutboundDir;
            internal double OutboundDirX;
            internal double OutboundDirZ;
            internal int StopFailures;
            internal long TurnTimeRaw;
            internal long LastStateTimeRaw;
        }

        private const int DualThrowQuarantineLimit = 10;
        private const int DualThrowQuarantineFrames = 600;
        private const int DualThrowQuarantineLogLimit = 8;

        private static int _dtProjectileIdx = -1;
        private static int _dtTransformIdx = -1;
        private static int _dtActionIdx = -1;

        private static volatile DualThrowReadyRecord _dualThrowReady;
        private static readonly Dictionary<ulong, DualBoomerangSimState> DualSimStates = new();
        private static readonly Dictionary<ulong, long> DualQuarantine = new();
        private static long _dualQuarantineFrameClock;
        private static int _dualQuarantineLogs;
        private static int _dualGuardLogs;
        private static bool _dualFlightDisabled;

        private static void InstallDualThrowSimHooks(HarmonyLib.Harmony harmony)
        {
            VerifyDualThrowComponentLayouts();

            PatchPrefix(harmony, typeof(ProjectileData), "UpdateReleasedProjectile",
                new[] { typeof(Frame), typeof(EntityRef), typeof(FP) },
                nameof(BeforeUpdateReleasedProjectile), typeof(void));
            PatchPostfix(harmony, typeof(ProjectileData), "ShouldMissileStop",
                new[] { typeof(Frame), typeof(EntityRef) },
                nameof(AfterShouldMissileStop), typeof(bool));
            PatchPostfix(harmony, typeof(ActionData), "GetProjectileData",
                new[] { typeof(Frame), typeof(EntityRef), typeof(ActionProjectileEvent) },
                nameof(AfterGetProjectileData), typeof(ProjectileData));

            PatchPostfix(harmony, typeof(ProjectileView), "OnBoundToEntity",
                new[] { typeof(Frame), typeof(EntityRef) },
                nameof(AfterDualThrowProjectileBound), typeof(void));
            PatchPostfix(harmony, typeof(ProjectileView), "OnProjectileReleased",
                Type.EmptyTypes,
                nameof(AfterDualThrowProjectileReleased), typeof(void));
            PatchPostfix(harmony, typeof(ProjectileView), "OnUpdate",
                new[] { typeof(ViewFrame), typeof(Frame), typeof(EntityRef), typeof(float) },
                nameof(AfterDualThrowProjectileUpdate), typeof(void));
            PatchPrefix(harmony, typeof(ProjectileView), "OnProjectileStopped",
                new[] { typeof(ProjectileStopData) },
                nameof(BeforeDualThrowProjectileCleanup), typeof(void));
            PatchPrefix(harmony, typeof(ProjectileView), "OnUnboundFromEntity",
                Type.EmptyTypes,
                nameof(BeforeDualThrowProjectileCleanup), typeof(void));
            PatchPrefix(harmony, typeof(ProjectileView), "OnReturnedToPool",
                Type.EmptyTypes,
                nameof(BeforeDualThrowProjectileCleanup), typeof(void));
        }

        private static void VerifyDualThrowComponentLayouts()
        {
            if (sizeof(EntityRef) != 8 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.DamageId)).ToInt32() != 0x0C ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.State)).ToInt32() != 0x14 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.Data)).ToInt32() != 0x20 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.InstigatorRef)).ToInt32() != 0x30 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.StateTime)).ToInt32() != 0x60 ||
                Marshal.OffsetOf<ProjectileComponent>(nameof(ProjectileComponent.Velocity)).ToInt32() != 0xB0 ||
                Marshal.OffsetOf<TransformComponent>(nameof(TransformComponent.RawPosition)).ToInt32() != 0x08 ||
                Marshal.OffsetOf<ActionComponent>(nameof(ActionComponent.CurrentExecutionRequestId)).ToInt32() != 0x14)
            {
                throw new InvalidOperationException("Quantum ProjectileComponent/TransformComponent/ActionComponent layout mismatch.");
            }
        }

        private static void ResetDualThrowSession()
        {
            _dualThrowReady = null;
            _dualFlightDisabled = false;
            _dualQuarantineFrameClock = 0;
            _dualQuarantineLogs = 0;
            _dualGuardLogs = 0;
            DualQuarantine.Clear();
            DualSimStates.Clear();
            ResetDualThrowViewState();
        }

        private static void ResetDualThrowRuntimeState()
        {
            ResetDualThrowSession();
            _dtProjectileIdx = _dtTransformIdx = _dtActionIdx = -1;
        }

        private static void EnsureDualThrowComponentIndices()
        {
            if (_dtProjectileIdx <= 0)
                _dtProjectileIdx = ComponentTypeId.GetComponentIndex("ProjectileComponent");
            if (_dtTransformIdx <= 0)
                _dtTransformIdx = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (_dtActionIdx <= 0)
                _dtActionIdx = ComponentTypeId.GetComponentIndex("ActionComponent");
        }

        private static void TryRegisterNunchakuDualThrowRune(
            Frame f,
            InstanceDataStorageSystem storage,
            WeaponSession session)
        {
            try
            {
                var reg = RegisterNunchakuDualThrowRune(f, storage);
                session.DualThrowRune = reg;
            }
            catch (Exception e)
            {
                _dualThrowReady = null;
                Write("rune " + NunchakuDualThrowPolicy.RuneKey + " SIM NOT READY: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static RegisteredDualThrowRune RegisterNunchakuDualThrowRune(
            Frame f,
            InstanceDataStorageSystem storage)
        {
            var runeGuid = MakeGuid(NunchakuDualThrowPolicy.RuneItemGuid);
            var itemDataGuid = MakeGuid(NunchakuDualThrowPolicy.RuneItemDataGuid);
            var actionGuid = MakeGuid(NunchakuDualThrowPolicy.RuneActionGuid);
            var rightProjGuid = MakeGuid(NunchakuDualThrowPolicy.RightProjectileGuid);
            var leftProjGuid = MakeGuid(NunchakuDualThrowPolicy.LeftProjectileGuid);

            var dyn = f.DynamicAssetDB ?? throw new InvalidOperationException("DynamicAssetDB missing");
            if (dyn.FindAsset(runeGuid) != null ||
                dyn.FindAsset(actionGuid) != null ||
                dyn.FindAsset(rightProjGuid) != null ||
                dyn.FindAsset(leftProjGuid) != null)
                throw new InvalidOperationException("dual-throw dynamic asset GUID collision");

            if (storage.m_storageRuneData.m_lookup.ContainsKey(runeGuid.Value))
                throw new InvalidOperationException("RuneData GUID collision");
            if (storage.m_storageItemData.m_lookup.ContainsKey(itemDataGuid.Value))
                throw new InvalidOperationException("ItemData GUID collision");
            if (storage.m_storageCommodityData.m_lookup.ContainsKey(runeGuid.Value))
                throw new InvalidOperationException("CommodityData GUID collision");
            if (storage.m_storageItemAttachments.m_lookup.ContainsKey(runeGuid.Value))
                throw new InvalidOperationException("ItemAttachments GUID collision");

            var entitySlot = storage.m_storageEntityData ?? throw new InvalidOperationException("m_storageEntityData missing");
            if (entitySlot.m_lookup == null || entitySlot.m_storage == null)
                throw new InvalidOperationException("EntityData lookup/storage missing");
            if (!entitySlot.m_lookup.ContainsKey(NunchakuDualThrowPolicy.ThrowAxeProjectileTemplateGuid))
                throw new InvalidOperationException("throwAxeProjectileTemplate not exported in EntityData storage");
            if (entitySlot.m_lookup.ContainsKey(rightProjGuid.Value) || entitySlot.m_lookup.ContainsKey(leftProjGuid.Value))
                throw new InvalidOperationException("EntityData projectile GUID collision");

            // Verify shipped Fire Throw template attachments & assets.
            var tmplRuneGuid = MakeGuid(NunchakuDualThrowPolicy.TemplateFireThrowRuneGuid);
            var tmplAttachments = storage.Resolve(new ItemAttachmentsId { InternalId = tmplRuneGuid.Value }).Get(f);
            if (tmplAttachments == null || tmplAttachments.Guid.Value != tmplRuneGuid.Value ||
                tmplAttachments.RuneData.IsDefault || tmplAttachments.ItemData.IsDefault || tmplAttachments.CommodityData.IsDefault)
                throw new InvalidOperationException("template Fire Throw attachments missing/invalid");

            var tmplCommodity = tmplAttachments.CommodityData.Get(f)
                ?? throw new InvalidOperationException("template Fire Throw CommodityData missing");

            var tmplRuneAsset = Asset<HeroRuneData>(f, NunchakuDualThrowPolicy.TemplateFireThrowRuneGuid)
                ?? throw new InvalidOperationException("template HeroRuneData missing: " + NunchakuDualThrowPolicy.TemplateFireThrowRuneGuid);
            var tmplActionAsset = Asset<MeleeAttackData>(f, NunchakuDualThrowPolicy.TemplateFireThrowActionGuid)
                ?? throw new InvalidOperationException("template MeleeAttackData missing: " + NunchakuDualThrowPolicy.TemplateFireThrowActionGuid);
            var bodyAnim = Asset<QuantumAnimationData>(f, NunchakuDualThrowPolicy.BaseMartialBodyAnimGuid)
                ?? throw new InvalidOperationException("base martial QuantumAnimationData missing: " + NunchakuDualThrowPolicy.BaseMartialBodyAnimGuid);
            var tmplProjAsset = Asset<ProjectileData>(f, NunchakuDualThrowPolicy.ThrowAxeProjectileTemplateGuid)
                ?? throw new InvalidOperationException("template throwAxe ProjectileData missing: " + NunchakuDualThrowPolicy.ThrowAxeProjectileTemplateGuid);

            using var publication = new ArmamentPublication(Write);

            // 1. Clone and publish Right & Left blazing boomerang ProjectileData + register in EntityData storage.
            var rightProj = BuildBlazingBoomerangProjectile(f, tmplProjAsset, "NRFW/Weapons/NunchakuDualThrow/RightProjectile");
            var leftProj = BuildBlazingBoomerangProjectile(f, tmplProjAsset, "NRFW/Weapons/NunchakuDualThrow/LeftProjectile");

            publication.Publish(f, rightProj, rightProjGuid);
            publication.Publish(f, leftProj, leftProjGuid);

            RegisterProjectileInEntityStorage(f, storage, publication, rightProjGuid.Value, rightProj, "Right");
            RegisterProjectileInEntityStorage(f, storage, publication, leftProjGuid.Value, leftProj, "Left");

            // 2. Clone and rebuild MeleeAttackData timeline with martial footwork, dual windup guard colliders, and twin projectile launches.
            var actionClone = CloneAsset(f, tmplActionAsset, "NRFW/Weapons/NunchakuDualThrow/Action");
            ConfigureDualThrowAction(actionClone, bodyAnim);
            publication.Publish(f, actionClone, actionGuid);

            // 3. Clone HeroRuneData exclusively for WeaponClass.Nunchaku (32).
            var runeClone = CloneAsset(f, tmplRuneAsset, "NRFW/Weapons/NunchakuDualThrow/Item");
            var actionRefs = new Il2CppStructArray<AssetRefActionData>(1);
            actionRefs[0] = new AssetRefActionData { Id = actionGuid };
            runeClone.Actions = actionRefs;

            var compatClasses = new Il2CppStructArray<WeaponClass>(1);
            compatClasses[0] = (WeaponClass)WeaponsPolicy.WeaponClassNunchaku;
            runeClone.CompatibleClasses = compatClasses;
            runeClone.IsUtility = false;
            runeClone.IsUnextractable = false;
            runeClone.DropLevel = NunchakuDualThrowPolicy.RuneDropLevel;
            runeClone.BaseItemValue = NunchakuDualThrowPolicy.RuneBaseItemValue;
            runeClone.ThomasApproved = true;
            runeClone.CanBeDropped = false;
            runeClone.CanBeSold = true;
            runeClone.CanBeDestroyed = true;
            runeClone.CraftingIngredients = new Il2CppReferenceArray<ItemReagentData>(0);
            runeClone.RequiredLearnedRecipe = default;
            publication.Publish(f, runeClone, runeGuid);

            // 4. Register RuneData, ItemData, CommodityData, and ItemAttachments in InstanceDataStorageSystem.
            var oldItem = new AssetRefHeroItemData { Id = runeGuid };
            var runeData = new RuneData
            {
                Guid = runeGuid,
                Path = "NRFW/Weapons/NunchakuDualThrow/Rune",
                OldData = new AssetRefHeroRuneData { Id = runeGuid },
                Actions = actionRefs,
                CompatibleClasses = compatClasses,
                IsUtility = false,
            };
            var itemData = new ItemData { Guid = itemDataGuid, OldItemData = oldItem };
            var commodity = CloneCommodityData(runeGuid, tmplCommodity, NunchakuDualThrowPolicy.RuneBaseItemValue);
            var attachments = new ItemAttachments { Guid = runeGuid, OldItemId = oldItem };

            publication.BeforeRow(storage.m_storageRuneData, runeGuid.Value, runeData);
            attachments.RuneData = storage.Add(runeData);
            if (storage.Resolve(new RuneDataId { InternalId = runeGuid.Value }).Get(f)?.Pointer != runeData.Pointer ||
                attachments.RuneData.Get(f)?.Pointer != runeData.Pointer)
                throw new InvalidOperationException("RuneData Add readback failed");

            publication.BeforeRow(storage.m_storageItemData, itemDataGuid.Value, itemData);
            attachments.ItemData = storage.Add(itemData);
            if (storage.Resolve(new ItemDataId { InternalId = itemDataGuid.Value }).Get(f)?.Pointer != itemData.Pointer ||
                attachments.ItemData.Get(f)?.Pointer != itemData.Pointer)
                throw new InvalidOperationException("ItemData Add readback failed");

            publication.BeforeRow(storage.m_storageCommodityData, runeGuid.Value, commodity);
            attachments.CommodityData = storage.Add(commodity);
            if (storage.Resolve(new CommodityDataId { InternalId = runeGuid.Value }).Get(f)?.Pointer != commodity.Pointer ||
                attachments.CommodityData.Get(f)?.Pointer != commodity.Pointer)
                throw new InvalidOperationException("CommodityData Add readback failed");

            publication.BeforeRow(storage.m_storageItemAttachments, runeGuid.Value, attachments);
            var attached = storage.Add(attachments).Get(f);
            if (attached?.Pointer != attachments.Pointer ||
                storage.Resolve(new ItemAttachmentsId { InternalId = runeGuid.Value }).Get(f)?.Pointer != attachments.Pointer)
                throw new InvalidOperationException("ItemAttachments Add readback failed");

            var getRuneRef = RunesAPI.GetRune(f, oldItem);
            var resolvedRune = getRuneRef.IsDefault ? null : getRuneRef.Get(f);
            if (resolvedRune == null ||
                resolvedRune.Guid.Value != runeGuid.Value ||
                resolvedRune.OldData.Id.Value != runeGuid.Value ||
                resolvedRune.Actions == null || resolvedRune.Actions.Length != 1 ||
                resolvedRune.Actions[0].Id.Value != actionGuid.Value)
                throw new InvalidOperationException("RunesAPI.GetRune verification failed");

            publication.Commit();
            _dualThrowReady = new DualThrowReadyRecord(
                storage.Pointer, rightProj.Pointer, leftProj.Pointer, actionClone.TimelineData);

            Write("rune " + NunchakuDualThrowPolicy.RuneKey + " SIM READY I=" + HexId(runeGuid.Value) +
                  " A=" + HexId(actionGuid.Value) +
                  " projR=" + HexId(rightProjGuid.Value) + " projL=" + HexId(leftProjGuid.Value) +
                  " class=" + WeaponsPolicy.WeaponClassNunchaku);

            return new RegisteredDualThrowRune
            {
                Item = runeClone,
                Action = actionClone,
                RightProjectile = rightProj,
                LeftProjectile = leftProj,
            };
        }

        private static ProjectileData BuildBlazingBoomerangProjectile(Frame f, ProjectileData template, string path)
        {
            var clone = CloneAsset(f, template, path);
            clone.Mode = ProjectileMode.Linear;
            clone.Speed = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.OutboundInitialSpeed));
            clone.Lifetime = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.ProjectileLifetimeSeconds));
            clone.Gravity = FP._0;
            clone.Allow3DRotation = false;
            clone.AlignToVelocity = false;
            clone.ExplodeOnExpiration = false;
            clone.BreaksBlock = true;
            clone.HitResponse = new ProjectileCollisionResponse
            {
                ResponseType = ProjectileCollisionResponseType.Pierce,
            };
            clone.BlockResponse = new ProjectileCollisionResponse
            {
                ResponseType = ProjectileCollisionResponseType.Stop,
            };

            var strikes = clone.StrikeDamageData;
            if (strikes != null && strikes.Length > 0)
            {
                double scaledFactor = System.Math.Clamp(
                    (1.0 + NunchakuDualThrowPolicy.PerHitCompoundingModifier) * WeaponsPolicy.ClampDamageScale(_damageScale),
                    0.20, 4.0);
                double compounding = scaledFactor - 1.0;

                var d0 = strikes[0];
                d0.BaseDamage = FP._0;
                d0.DamagePercentageModifier = FP._0;
                d0.DamageCompoundingPercentageModifier = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(compounding));
                d0.FocusGainOnHitPercentageModifier = FP.FromRaw(-NunchakuDualThrowPolicy.RawFpOne);
                d0.BasePoiseOffset = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.PerHitBasePoiseOffset));
                d0.KickbackMulti = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.PerHitKickbackMulti));
                d0.DamageSchool = DamageSchool.Heat;
                d0.VisualType = DamageVisualType.Fire;
                d0.DestroyDestructible = true;
                strikes[0] = d0;
            }
            return clone;
        }

        private static void RegisterProjectileInEntityStorage(
            Frame f,
            InstanceDataStorageSystem storage,
            ArmamentPublication publication,
            long guid,
            ProjectileData clone,
            string sideLabel)
        {
            var slot = storage.m_storageEntityData;
            var lookup = slot.m_lookup;
            var list = slot.m_storage;
            EntityData asEntity = clone;
            publication.BeforeRow(slot, guid, asEntity);
            var added = storage.Add(asEntity);
            if (!lookup.TryGetValue(guid, out int idx) || idx != added.m_index ||
                !NunchakuDualThrowPolicy.IsValidStorageIndex(idx, list.Count) ||
                list[idx - 1]?.Pointer != clone.Pointer)
                throw new InvalidOperationException(sideLabel + " EntityData Add readback mismatch");

            var resolved = storage.Resolve(new EntityDataId { InternalId = guid }).Get(f);
            if (resolved == null || resolved.Pointer != clone.Pointer)
                throw new InvalidOperationException(sideLabel + " EntityData Resolve readback mismatch");
        }

        private static void ConfigureDualThrowAction(MeleeAttackData action, QuantumAnimationData bodyAnim)
        {
            FP durationFp = MakeFp(NunchakuDualThrowPolicy.TotalDurationSeconds);
            FP activeStartFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.StartupFrames));
            FP recoveryStartFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.StartupFrames + NunchakuDualThrowPolicy.ActiveFrames));
            FP guardStartFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.WindupGuardStartFrame));
            FP guardEndFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.WindupGuardEndFrame));
            FP queueFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.QueueWindowFrame));
            FP interruptActFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.InterruptActionFrame));
            FP interruptMoveFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.InterruptMoveFrame));
            FP interruptAllFp = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(NunchakuDualThrowPolicy.InterruptAllFrame));

            var currentCost = action.Cost;
            var costHelpers = currentCost?.Costs;
            if (costHelpers != null && costHelpers.Length > 0 &&
                costHelpers[0]?.Entries != null && costHelpers[0].Entries.Count > 0)
            {
                var helper = costHelpers[0];
                helper.Resource = Il2Cpp.ResourceType.Focus;
                var costEntry = helper.Entries[0];
                costEntry.Mode = CostMode.Flat;
                costEntry.Amount = FP.FromRaw(NunchakuDualThrowPolicy.FocusCostRaw);
                helper.Entries[0] = costEntry;
            }

            var anims = action.Animations;
            if (anims != null)
            {
                for (int i = 0; i < anims.Count; ++i)
                {
                    var entry = anims[i];
                    if (entry == null) continue;
                    entry.Animation = new AssetRefQuantumAnimationData { Id = MakeGuid(NunchakuDualThrowPolicy.BaseMartialBodyAnimGuid) };
                    entry.FrameCount = NunchakuDualThrowPolicy.TotalFrames;
                }
            }

            var segments = action.Segments;
            if (segments != null && segments.Count >= 3)
            {
                // Never assign DurationTime (native setter truncates FrameCount by 1).
                segments[0].FrameCount = NunchakuDualThrowPolicy.StartupFrames;
                segments[0].RetimingFrames = 0;
                segments[1].FrameCount = NunchakuDualThrowPolicy.ActiveFrames;
                segments[1].RetimingFrames = 0;
                segments[2].FrameCount = NunchakuDualThrowPolicy.RecoveryFrames;
                segments[2].RetimingFrames = 0;
            }

            var dmgCfg = action.DamageConfig;
            if (dmgCfg != null)
            {
                var dmg = dmgCfg.Damage;
                dmg.DamageSchool = DamageSchool.Heat;
                dmg.VisualType = DamageVisualType.Fire;
                dmg.FocusGainOnHitPercentageModifier = FP.FromRaw(-NunchakuDualThrowPolicy.RawFpOne);
                dmgCfg.Damage = dmg;
                dmgCfg.BreaksBlock = true;
            }

            var tl = action.TimelineData ?? throw new InvalidOperationException("TimelineData missing on cloned Fire Throw action");
            tl.Duration = durationFp;

            var atkSections = tl.AttackSections;
            atkSections.ActiveStartTime = activeStartFp;
            atkSections.RecoveryStartTime = recoveryStartFp;
            tl.AttackSections = atkSections;

            var states = tl.StateInfos;
            if (states != null)
            {
                for (int i = 0; i < states.Length; ++i)
                {
                    if (states[i] != null) states[i].End = durationFp;
                }
            }

            var curves = tl.Curves;
            if (curves != null)
            {
                for (int i = 0; i < curves.Count; ++i)
                {
                    var curveSec = curves[i];
                    if (curveSec == null) continue;
                    if (curveSec.End.RawValue > durationFp.RawValue)
                    {
                        curveSec.End = durationFp;
                        curveSec.WindowEndTime = durationFp;
                    }
                }
            }

            var sections = tl.Sections;
            if (sections != null)
            {
                sections.Clear();
                sections.Add(MakeActionSection(QuantumActionSectionId.AllowActionQueueing, queueFp, durationFp));
                sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByAction, interruptActFp, durationFp));
                sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByNextAttack, interruptActFp, durationFp));
                sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByMovement, interruptMoveFp, durationFp));
                sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByAll, interruptAllFp, durationFp));
            }

            if (bodyAnim != null && tl.RmCurve != null)
                CopyCurveKeys(bodyAnim.RootMotion, tl.RmCurve, durationFp, NunchakuDualThrowPolicy.TotalDurationSeconds);

            // Point-blank blazing whirl guard colliders on BOTH hands (f9..f19) right before release.
            PatchWeaponColliderList(
                tl.WeaponColliders, bodyAnim, guardStartFp, guardEndFp,
                durationFp, NunchakuDualThrowPolicy.TotalDurationSeconds, includeLeftHand: true);
            if (tl.WeaponColliders != null)
            {
                for (int i = 0; i < tl.WeaponColliders.Count; ++i)
                {
                    var wc = tl.WeaponColliders[i];
                    if (wc == null) continue;
                    var sd = wc.StrikeData;
                    sd.DamageSchool = DamageSchool.Heat;
                    sd.VisualType = DamageVisualType.Fire;
                    sd.DamageCompoundingPercentageModifier = MakeFp(-0.65);
                    sd.FocusGainOnHitPercentageModifier = FP.FromRaw(-NunchakuDualThrowPolicy.RawFpOne);
                    wc.StrikeData = sd;
                }
            }

            // Twin crossing boomerang projectile launches: Right hand @ f20, Left hand @ f22!
            var projEvents = tl.ProjectileEvents ?? throw new InvalidOperationException("ProjectileEvents list missing on cloned Fire Throw action");
            projEvents.Clear();
            projEvents.Add(BuildTwinThrowProjectileEvent(
                releaseFrame: NunchakuDualThrowPolicy.RightReleaseFrame,
                projectileGuid: NunchakuDualThrowPolicy.RightProjectileGuid,
                boneId: (CharacterBoneId)WeaponsPolicy.CharacterBoneRightHandSocket,
                lateralOffset: +NunchakuDualThrowPolicy.HandSocketLateralOffset));
            projEvents.Add(BuildTwinThrowProjectileEvent(
                releaseFrame: NunchakuDualThrowPolicy.LeftReleaseFrame,
                projectileGuid: NunchakuDualThrowPolicy.LeftProjectileGuid,
                boneId: (CharacterBoneId)WeaponsPolicy.CharacterBoneLeftHandSocket,
                lateralOffset: -NunchakuDualThrowPolicy.HandSocketLateralOffset));
        }

        private static ActionProjectileEvent BuildTwinThrowProjectileEvent(
            int releaseFrame,
            long projectileGuid,
            CharacterBoneId boneId,
            double lateralOffset)
        {
            FP t = FP.FromRaw(NunchakuDualThrowPolicy.FrameToRawFp(releaseFrame));
            return new ActionProjectileEvent
            {
                SpawnTime = t,
                ReleaseTime = t,
                WindowsStartTime = t,
                WindowEndTime = t,
                OverrideProjectile = new AssetRefProjectileData
                {
                    Id = MakeGuid(projectileGuid),
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = boneId,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3
                    {
                        X = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(lateralOffset)),
                        Y = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.HandSocketHeightOffset)),
                        Z = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(0.30)),
                    },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = true,
                    UseSpawnDirectionAsFallback = true,
                    SpawnDirection = new FPVector3 { Z = FP._1 },
                },
                FollowSpawnTransform = false,
                TargetGroup = DamageTargetGroup.Enemies,
                TargetMode = ActionProjectileTargetMode.ActionTarget,
                DirectionSettings = new ActionProjectileDirectionSettings
                {
                    Enabled = true,
                    IncludeMovement = true,
                    TargetSnapConeAngle = FP.FromRaw(45L * NunchakuDualThrowPolicy.RawFpOne),
                    HorizontalAngleMax = FP.FromRaw(30L * NunchakuDualThrowPolicy.RawFpOne),
                },
                BehaviorOverride = new BehaviorOverrideSettings
                {
                    PierceThroughEnemies = true,
                    SpeedMultiplier = FP._1,
                },
                Charge = FP.FromRaw(-NunchakuDualThrowPolicy.RawFpOne),
            };
        }

        private static void VerifyDualThrowRuneInFrame(Frame f, RegisteredDualThrowRune reg)
        {
            var runeGuid = MakeGuid(NunchakuDualThrowPolicy.RuneItemGuid);
            var actGuid = MakeGuid(NunchakuDualThrowPolicy.RuneActionGuid);
            if (f.DynamicAssetDB.FindAsset(runeGuid)?.Pointer != reg.Item.Pointer ||
                f.DynamicAssetDB.FindAsset(actGuid)?.Pointer != reg.Action.Pointer)
                throw new InvalidOperationException("rune/action asset identity changed");

            var r = RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = runeGuid });
            if (r.IsDefault || r.Get(f)?.Actions?[0].Id.Value != actGuid.Value)
                throw new InvalidOperationException("GetRune readback mismatch");

            var storage = f.InstanceDataStorage;
            if (storage.Resolve(new EntityDataId { InternalId = NunchakuDualThrowPolicy.RightProjectileGuid }).Get(f)?.Pointer != reg.RightProjectile.Pointer ||
                storage.Resolve(new EntityDataId { InternalId = NunchakuDualThrowPolicy.LeftProjectileGuid }).Get(f)?.Pointer != reg.LeftProjectile.Pointer)
                throw new InvalidOperationException("EntityData projectile lookup mismatch");
        }

        // ---- Twin Boomerang Simulation & Safety Hooks -----------------------------------------

        private static void TickDualThrowQuarantine(Frame f)
        {
            if (DualQuarantine.Count == 0 || f == null || !f.IsVerified || !IsOfflineFrame(f)) return;
            if (++_dualQuarantineFrameClock % 60 != 0) return;

            int removed = 0;
            foreach (var (raw, deadline) in DualQuarantine)
            {
                if (EntityRefExtensions.ExistsAndNotPendingDestruction(new EntityRef { Raw = raw }, f))
                {
                    if (_dualQuarantineFrameClock < deadline) continue;
                    DisableDualFlight("expired");
                    return;
                }
                DualQuarantine.Remove(raw);
                DualSimStates.Remove(raw);
                ++removed;
            }
            if (removed > 0 && _dualQuarantineLogs < DualThrowQuarantineLogLimit)
            {
                ++_dualQuarantineLogs;
                Write("dual-throw quarantine evicted=" + removed + " remaining=" + DualQuarantine.Count);
            }
        }

        private static void DisableDualFlight(string reason)
        {
            _dualFlightDisabled = true;
            int count = DualQuarantine.Count;
            DualQuarantine.Clear();
            DualSimStates.Clear();
            var prev = _dualThrowReady;
            _dualThrowReady = null;
            try { prev?.Timeline?.ProjectileEvents?.Clear(); } catch { }
            Write("dual-throw quarantine evicted=" + count + " reason=" + reason + "; projectile events detached until next world");
        }

        private static bool BeforeUpdateReleasedProjectile(ProjectileData __instance, Frame __0, EntityRef __1, FP __2)
        {
            bool stopAttempted = false;
            DualBoomerangSimState state = null;
            try
            {
                if (!_enabled || __instance == null || __0 == null || !__1.IsValid)
                    return true;

                long projGuid = __instance.Guid.Value;
                if (!NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(projGuid))
                    return true;

                if (_dualFlightDisabled || DualQuarantine.ContainsKey(__1.Raw))
                    return false;

                EnsureDualThrowComponentIndices();
                if (_dtProjectileIdx <= 0 || _dtTransformIdx <= 0 ||
                    !__0.Has(__1, _dtProjectileIdx) || !__0.Has(__1, _dtTransformIdx))
                    return true;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _dtProjectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _dtTransformIdx);
                if (proj == null || projTf == null || proj->State != ProjectileState.Released)
                    return true;

                if (!__0.IsVerified || !IsOfflineFrame(__0))
                    return true;

                int sideSign = NunchakuDualThrowPolicy.GetProjectileSideSign(projGuid);
                state = GetOrCreateDualSimState(__0, __1.Raw, sideSign);

                if (!state.HasOutboundDir)
                {
                    double vx0 = proj->Velocity.X.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
                    double vz0 = proj->Velocity.Z.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
                    double len = System.Math.Sqrt(vx0 * vx0 + vz0 * vz0);
                    if (len > 1e-4)
                    {
                        state.OutboundDirX = vx0 / len;
                        state.OutboundDirZ = vz0 / len;
                        state.HasOutboundDir = true;
                    }
                }

                long curTimeRaw = proj->StateTime.RawValue;
                if (curTimeRaw < state.LastStateTimeRaw)
                {
                    // Quantum predicted-frame rollback recovery.
                    state.Caught = false;
                    if (curTimeRaw < state.TurnTimeRaw)
                        state.TurnTimeRaw = NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.OutboundTurnSeconds);
                    state.Returning = curTimeRaw >= state.TurnTimeRaw;
                }
                state.LastStateTimeRaw = curTimeRaw;

                if (state.Caught)
                {
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                long maxRaw = NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.MaxFlightSeconds);
                if (curTimeRaw >= maxRaw)
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                if (!state.Returning && curTimeRaw >= state.TurnTimeRaw)
                {
                    state.Returning = true;
                    proj->DamageId += 1;
                }

                if (!TryGetOwnerHandTarget(
                        __0, proj->InstigatorRef, sideSign,
                        state.OutboundDirX, state.OutboundDirZ,
                        out double handX, out double handY, out double handZ))
                {
                    if (!state.Returning)
                    {
                        proj->Velocity.Y = FP._0;
                        return true;
                    }
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                double stateTimeSec = curTimeRaw / (double)NunchakuDualThrowPolicy.RawFpOne;
                double turnTimeSec = state.TurnTimeRaw / (double)NunchakuDualThrowPolicy.RawFpOne;
                double curX = projTf->RawPosition.X.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
                double curY = projTf->RawPosition.Y.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
                double curZ = projTf->RawPosition.Z.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;

                NunchakuDualThrowPolicy.ComputeTwinBoomerangVelocity(
                    stateTimeSec, state.Returning, turnTimeSec,
                    curX, curY, curZ,
                    handX, handY, handZ,
                    state.OutboundDirX, state.OutboundDirZ,
                    sideSign, NunchakuDualThrowPolicy.CatchRadius,
                    out double vx, out double vy, out double vz,
                    out bool shouldCatch);

                if (shouldCatch)
                {
                    state.Caught = true;
                    stopAttempted = true;
                    __instance.StopProjectile(__0, __1, ProjectileStopReason.Expired, projTf->RawPosition, default);
                    return false;
                }

                proj->Velocity = new FPVector3
                {
                    X = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(vx)),
                    Y = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(vy)),
                    Z = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(vz)),
                };
            }
            catch (Exception e)
            {
                if (stopAttempted && state != null && ++state.StopFailures == 3)
                {
                    if (DualQuarantine.Count == 0) _dualQuarantineFrameClock = 0;
                    DualQuarantine[__1.Raw] = _dualQuarantineFrameClock + DualThrowQuarantineFrames;
                    if (_dualQuarantineLogs < DualThrowQuarantineLogLimit)
                    {
                        ++_dualQuarantineLogs;
                        Write("dual-throw stop quarantined entity=" + __1.Raw + " attempts=3");
                    }
                    if (DualQuarantine.Count >= DualThrowQuarantineLimit)
                        DisableDualFlight("capacity");
                }
                ReportError("dual-throw-sim", e);
            }

            return !stopAttempted;
        }

        private static void AfterShouldMissileStop(ProjectileData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            try
            {
                if (!_enabled || __instance == null || __0 == null || !__1.IsValid)
                    return;

                long projGuid = __instance.Guid.Value;
                if (!NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(projGuid))
                    return;

                EnsureDualThrowComponentIndices();
                if (_dtProjectileIdx <= 0 || _dtTransformIdx <= 0 ||
                    !__0.Has(__1, _dtProjectileIdx) || !__0.Has(__1, _dtTransformIdx))
                    return;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _dtProjectileIdx);
                var projTf = (TransformComponent*)__0.GetPointer(__1, _dtTransformIdx);
                if (proj == null || projTf == null) return;

                if (!__0.IsVerified || !IsOfflineFrame(__0)) return;
                if (_dualFlightDisabled || DualQuarantine.ContainsKey(__1.Raw)) return;

                int sideSign = NunchakuDualThrowPolicy.GetProjectileSideSign(projGuid);
                var state = GetOrCreateDualSimState(__0, __1.Raw, sideSign);
                if (state.Returning)
                {
                    // Never allow static geometry/slopes to trap a returning blazing nunchuck.
                    __result = false;
                    return;
                }

                if (!__result) return;

                // Outbound nunchuck struck wall/obstacle: bounce into immediate boomerang return!
                state.Returning = true;
                if (proj->StateTime.RawValue < state.TurnTimeRaw)
                    state.TurnTimeRaw = proj->StateTime.RawValue;
                proj->DamageId += 1;

                if (TryGetOwnerHandTarget(
                        __0, proj->InstigatorRef, sideSign,
                        state.OutboundDirX, state.OutboundDirZ,
                        out double handX, out double handY, out double handZ))
                {
                    double curX = projTf->RawPosition.X.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
                    double curY = projTf->RawPosition.Y.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
                    double curZ = projTf->RawPosition.Z.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
                    double dx = handX - curX;
                    double dy = handY - curY;
                    double dz = handZ - curZ;
                    double distSq = dx * dx + dy * dy + dz * dz;
                    if (distSq <= NunchakuDualThrowPolicy.CatchRadius * NunchakuDualThrowPolicy.CatchRadius || distSq <= 1e-6)
                    {
                        state.Caught = true;
                        __result = true;
                        return;
                    }
                    double invDist = NunchakuDualThrowPolicy.ReturnStartSpeed / System.Math.Sqrt(distSq);
                    proj->Velocity = new FPVector3
                    {
                        X = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(dx * invDist)),
                        Y = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(dy * invDist)),
                        Z = FP.FromRaw(NunchakuDualThrowPolicy.SecondsToRawFp(dz * invDist)),
                    };
                }
                else
                {
                    proj->Velocity.X = FP.FromRaw(-proj->Velocity.X.RawValue);
                    proj->Velocity.Y = FP._0;
                    proj->Velocity.Z = FP.FromRaw(-proj->Velocity.Z.RawValue);
                }

                __result = false;
            }
            catch (Exception e)
            {
                ReportError("dual-throw-wall-bounce", e);
            }
        }

        private static void AfterGetProjectileData(Frame __0, ActionProjectileEvent __2, ref ProjectileData __result)
        {
            try
            {
                if (__0 == null || __2 == null) return;
                long overrideGuid = __2.OverrideProjectile.Id.Value;
                if (!NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(overrideGuid))
                    return;

                var known = _dualThrowReady;
                try
                {
                    bool storageReady = known != null && known.Storage == __0.InstanceDataStorage?.Pointer;
                    IntPtr expectedPtr = overrideGuid == NunchakuDualThrowPolicy.LeftProjectileGuid
                        ? (known?.LeftClonePtr ?? IntPtr.Zero)
                        : (known?.RightClonePtr ?? IntPtr.Zero);
                    bool matches = expectedPtr != IntPtr.Zero && __result != null && __result.Pointer == expectedPtr;
                    if (!NunchakuDualThrowPolicy.NeedsProjectileFallback(storageReady, matches))
                        return;
                }
                catch (Exception e)
                {
                    ReportError("dual-throw-guard-check", e);
                }

                var fallback = Asset<ProjectileData>(__0, NunchakuDualThrowPolicy.ThrowAxeProjectileTemplateGuid);
                if (fallback != null) __result = fallback;
                if (Interlocked.Increment(ref _dualGuardLogs) <= 5)
                    Write("WARN dual-throw guard fallback applied=" + (fallback != null) + " guid=" + HexId(overrideGuid));
            }
            catch (Exception e)
            {
                ReportError("dual-throw-guard", e);
            }
        }

        private static DualBoomerangSimState GetOrCreateDualSimState(Frame f, ulong entityRaw, int sideSign)
        {
            if (!DualSimStates.TryGetValue(entityRaw, out var state))
            {
                if (DualSimStates.Count >= 96)
                {
                    foreach (var raw in new List<ulong>(DualSimStates.Keys))
                    {
                        if (!EntityRefExtensions.ExistsAndNotPendingDestruction(new EntityRef { Raw = raw }, f))
                            DualSimStates.Remove(raw);
                    }
                }
                state = new DualBoomerangSimState
                {
                    SideSign = sideSign,
                    TurnTimeRaw = NunchakuDualThrowPolicy.SecondsToRawFp(NunchakuDualThrowPolicy.OutboundTurnSeconds),
                };
                DualSimStates[entityRaw] = state;
            }
            return state;
        }

        private static bool TryGetOwnerHandTarget(
            Frame f,
            EntityRef owner,
            int sideSign,
            double fallbackFwdX,
            double fallbackFwdZ,
            out double targetX,
            out double targetY,
            out double targetZ)
        {
            targetX = targetY = targetZ = 0.0;
            if (!owner.IsValid || _dtTransformIdx <= 0 || !f.Has(owner, _dtTransformIdx) ||
                !EntityRefExtensions.ExistsAndNotPendingDestruction(owner, f))
                return false;

            var tf = (TransformComponent*)f.GetPointer(owner, _dtTransformIdx);
            if (tf == null) return false;

            double ox = tf->RawPosition.X.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
            double oy = tf->RawPosition.Y.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
            double oz = tf->RawPosition.Z.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;

            FPVector3 fwdFp = tf->Forward;
            double fx = fwdFp.X.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
            double fz = fwdFp.Z.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne;
            if (fx * fx + fz * fz < 1e-4)
            {
                fx = fallbackFwdX;
                fz = fallbackFwdZ;
            }

            NunchakuDualThrowPolicy.ComputeOwnerHandTarget(
                ox, oy, oz, fx, fz, sideSign,
                out targetX, out targetY, out targetZ);
            return true;
        }
    }
}
