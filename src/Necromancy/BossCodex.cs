using System;
using System.Collections.Generic;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Il2Cppframeworks.armaments;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private const long HealActionGuid = 2452854199486692768L;
        private static BossCodexView _bossCodexView;
        private static bool _bossCodexViewFailed, _bossCodexWaitLogged;
        private static int _codexParryRepairLogs;

        private sealed class BossCodexState
        {
            internal WeaponStaticData Item;
            internal RuntimeArmament Armament;
            internal volatile bool ViewReady;
            internal bool ArmamentViewMapped;
            internal bool CodexAttempted;
            internal bool PlainChecked;
        }

        private sealed class BossCodexView
        {
            internal BossCodexState Codex;
            internal WeaponStaticDataAsset Item;
            internal LocalizedMessage NameMsg;
            internal bool ItemListed;
            internal bool ContextDetached;
        }

        // Clones Tome of Healing into an independent off-hand Necromancy Codex with empty CraftingIngredients
        // and an empty RuntimeArmament action selection so slot 0 does not auto-bind the native Heal rune.
        private static void RegisterBossCodex(Frame f, InstanceDataStorageSystem storage, BossSession session)
        {
            var codexGuid = BossGuid(NecromancyPolicy.CodexItemGuid);
            var codexItemDataGuid = BossGuid(NecromancyPolicy.CodexItemDataGuid);
            var codexArmGuid = BossGuid(NecromancyPolicy.CodexArmamentGuid);

            if (f.DynamicAssetDB.FindAsset(codexGuid) != null || f.DynamicAssetDB.FindAsset(codexArmGuid) != null)
                throw new InvalidOperationException("codex dynamic asset GUID collision");
            if (storage.m_storageWeaponData.m_lookup.ContainsKey(codexGuid.Value))
                throw new InvalidOperationException("codex WeaponData GUID collision");
            if (storage.m_storageEquipmentData.m_lookup.ContainsKey(codexGuid.Value))
                throw new InvalidOperationException("codex EquipmentData GUID collision");
            if (storage.m_storageItemData.m_lookup.ContainsKey(codexItemDataGuid.Value))
                throw new InvalidOperationException("codex ItemData GUID collision");
            if (storage.m_storageCommodityData.m_lookup.ContainsKey(codexGuid.Value))
                throw new InvalidOperationException("codex CommodityData GUID collision");
            if (storage.m_storageItemAttachments.m_lookup.ContainsKey(codexGuid.Value))
                throw new InvalidOperationException("codex ItemAttachments GUID collision");
            if (storage.m_storageRuntimeArmament.m_lookup.ContainsKey(codexArmGuid.Value))
                throw new InvalidOperationException("codex RuntimeArmament GUID collision");

            var origGuid = BossGuid(NecromancyPolicy.TomeOfHealing);
            var original = storage.Resolve(new ItemAttachmentsId { InternalId = origGuid.Value }).Get(f);
            if (original == null || original.Guid.Value != origGuid.Value || original.OldItemId.Id.Value != origGuid.Value ||
                original.WeaponData.IsDefault || original.EquipmentData.IsDefault || original.ItemData.IsDefault ||
                original.CommodityData.IsDefault || !original.RuneData.IsDefault || !original.ArmorData.IsDefault ||
                !original.UpgradesData.IsDefault || original.ItemData.Get(f)?.OldItemData.Id.Value != origGuid.Value)
                throw new InvalidOperationException("shipped tomeOfHealing attachment shape mismatch");

            var origWeapon = original.WeaponData.Get(f);
            var origEquip = original.EquipmentData.Get(f);
            var origCommodity = original.CommodityData.Get(f);
            if (origWeapon == null || origEquip == null || origCommodity == null || origCommodity.Guid.Value != origGuid.Value)
                throw new InvalidOperationException("shipped tomeOfHealing storage data mismatch");

            var armamentSystem = f.ArmamentSystem ?? throw new InvalidOperationException("ArmamentSystem missing");
            var existingArmaments = armamentSystem.Armaments ?? throw new InvalidOperationException("ArmamentSystem.Armaments missing");
            RuntimeArmament origArmament = null;
            for (int idx = 0; idx < existingArmaments.Length; ++idx)
            {
                var candidate = existingArmaments[idx];
                if (candidate != null && candidate.Id.Value == NecromancyPolicy.TomeOfHealingArmamentGuid && candidate.Parent != null)
                {
                    origArmament = candidate;
                    break;
                }
            }
            if (origArmament == null) throw new InvalidOperationException("shipped tomeOfHealing RuntimeArmament missing");

            var codex = CloneBossAsset(f, Asset<WeaponStaticData>(f, NecromancyPolicy.TomeOfHealing), "NRFW/Necromancy/Codex/Item");
            codex.CraftingIngredients = new Il2CppReferenceArray<ItemReagentData>(0);
            f.AddAsset(codex, codexGuid);
            if (f.DynamicAssetDB.FindAsset(codexGuid)?.Pointer != codex.Pointer || codex.Guid.Value != codexGuid.Value ||
                codex.CraftingIngredients == null || codex.CraftingIngredients.Length != 0)
                throw new InvalidOperationException("codex WeaponStaticData AddAsset readback failed");

            var oldItem = new AssetRefHeroItemData { Id = codexGuid };
            var weaponData = new WeaponData { Guid = codexGuid, Class = origWeapon.Class };
            var equipData = new EquipmentData { Guid = codexGuid, EquipType = origEquip.EquipType };
            var itemData = new ItemData { Guid = codexItemDataGuid, OldItemData = oldItem };
            var commodity = CloneCommodityData(codexGuid, origCommodity);
            var attachments = new ItemAttachments { Guid = codexGuid, OldItemId = oldItem };

            attachments.WeaponData = storage.Add(weaponData);
            if (storage.Resolve(new WeaponDataId { InternalId = codexGuid.Value }).Get(f)?.Pointer != weaponData.Pointer ||
                attachments.WeaponData.Get(f)?.Pointer != weaponData.Pointer)
                throw new InvalidOperationException("codex WeaponData Add readback failed");

            attachments.EquipmentData = storage.Add(equipData);
            if (storage.Resolve(new EquipmentDataId { InternalId = codexGuid.Value }).Get(f)?.Pointer != equipData.Pointer ||
                attachments.EquipmentData.Get(f)?.Pointer != equipData.Pointer)
                throw new InvalidOperationException("codex EquipmentData Add readback failed");

            attachments.ItemData = storage.Add(itemData);
            var itemRead = storage.Resolve(new ItemDataId { InternalId = codexItemDataGuid.Value }).Get(f);
            if (itemRead?.Pointer != itemData.Pointer || itemRead.Guid.Value != codexItemDataGuid.Value ||
                itemRead.OldItemData.Id.Value != codexGuid.Value || attachments.ItemData.Get(f)?.Pointer != itemData.Pointer)
                throw new InvalidOperationException("codex ItemData Add readback failed");

            attachments.CommodityData = storage.Add(commodity);
            var commodityRead = storage.Resolve(new CommodityDataId { InternalId = codexGuid.Value }).Get(f);
            if (commodityRead?.Pointer != commodity.Pointer || commodityRead.Guid.Value != codexGuid.Value ||
                attachments.CommodityData.Get(f)?.Pointer != commodity.Pointer)
                throw new InvalidOperationException("codex CommodityData Add readback failed");

            var attached = storage.Add(attachments).Get(f);
            if (attached?.Pointer != attachments.Pointer || attached.Guid.Value != codexGuid.Value ||
                attached.OldItemId.Id.Value != codexGuid.Value ||
                storage.Resolve(new ItemAttachmentsId { InternalId = codexGuid.Value }).Get(f)?.Pointer != attachments.Pointer)
                throw new InvalidOperationException("codex ItemAttachments Add readback failed");

            var weapons = new Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData>();
            weapons.Add(new AssetRefWeaponStaticData { Id = codexGuid });
            var serializedPtr = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<SerializedArmament>.NativeClassPtr);
            if (serializedPtr == IntPtr.Zero) throw new InvalidOperationException("codex SerializedArmament allocation failed");
            var serialized = new SerializedArmament(serializedPtr)
            {
                Data = new AssetRefArmamentData { Id = codexArmGuid },
                Filter = default,
                ActionSelection = default,
                WeaponCollider = default,
                Weapons = weapons,
                ViewAssets = new Il2CppSystem.Collections.Generic.List<SerializedArmament.ViewAssetData>(),
            };
            long seedId = NecromancyPolicy.CodexSelectionSeedId;
            var codexArmament = new RuntimeArmament(f, serialized, origArmament.Parent, ref seedId);
            if (codexArmament.Id.Value != codexArmGuid.Value || codexArmament.Weapons == null ||
                codexArmament.Weapons.Count != 1 || codexArmament.Weapons[0].Id.Value != codexGuid.Value ||
                codexArmament.Parent?.Pointer != origArmament.Parent.Pointer)
                throw new InvalidOperationException("codex RuntimeArmament verification failed");

            if (codexArmament.RuntimeActionSelection != null)
            {
                var specials = codexArmament.GetCombo(f.Cast<IAssetResolutionContext>(), ArmamentActionType.Specials);
                int count = specials?.Length ?? 0;
                bool hasHeal = false;
                for (int s = 0; s < count; ++s)
                    if (specials[s]?.Action.Id.Value == HealActionGuid) hasHeal = true;
                Write("codex RuntimeActionSelection non-null specials=" + count + " hasHeal=" + hasHeal);
                if (hasHeal) throw new InvalidOperationException("codex RuntimeActionSelection contains heal.action");
            }

            var armRef = storage.Add(codexArmament);
            if (storage.Resolve(new RuntimeArmamentId { InternalId = codexArmGuid.Value }).Get(f)?.Pointer != codexArmament.Pointer ||
                armRef.Get(f)?.Pointer != codexArmament.Pointer)
                throw new InvalidOperationException("codex RuntimeArmament Add readback failed");

            var grownArmaments = new Il2CppReferenceArray<RuntimeArmament>(existingArmaments.Length + 1);
            for (int idx = 0; idx < existingArmaments.Length; ++idx) grownArmaments[idx] = existingArmaments[idx];
            grownArmaments[existingArmaments.Length] = codexArmament;
            armamentSystem.Armaments = grownArmaments;

            if (armamentSystem.m_weaponToArmamentRef?.Count > 0)
            {
                armamentSystem.RebuildWeaponToArmamentLookup(f);
                if (!armamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = codexGuid }, out var mappedRef) ||
                    mappedRef.IsDefault || mappedRef.Get(f)?.Pointer != codexArmament.Pointer)
                    throw new InvalidOperationException("codex TryGetArmamentRef readback failed");
            }

            session.Codex = new BossCodexState { Item = codex, Armament = codexArmament };
            Write("codex I=" + BossId(NecromancyPolicy.CodexItemGuid) + " SIM READY arm=" + BossId(NecromancyPolicy.CodexArmamentGuid));
        }

        private static string ReadBossCodex(Frame f, BossCodexState codex)
        {
            var codexGuid = BossGuid(NecromancyPolicy.CodexItemGuid);
            if (f.DynamicAssetDB.FindAsset(codexGuid)?.Pointer != codex.Item.Pointer)
                throw new InvalidOperationException("codex asset identity changed");
            var attachments = f.InstanceDataStorage.Resolve(new ItemAttachmentsId { InternalId = codexGuid.Value }).Get(f);
            if (attachments == null || attachments.OldItemId.Id.Value != codexGuid.Value)
                throw new InvalidOperationException("codex attachments missing");
            if (f.ArmamentSystem == null || !f.ArmamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = codexGuid }, out var armRef) ||
                armRef.IsDefault || armRef.Get(f)?.Id.Value != NecromancyPolicy.CodexArmamentGuid)
                throw new InvalidOperationException("codex armament lookup missing");
            return "(arm=ok)";
        }

        private static void PumpBossCodexView(BossSession session, RuntimeAssetResolutionContext ctx)
        {
            var codex = session.Codex;
            if (codex == null) return;

            if (!codex.ViewReady && !_bossCodexViewFailed)
            {
                if (!ctx.TryFindWrapperImpl(BossGuid(NecromancyPolicy.TomeOfHealing), out var tomeBase, true))
                {
                    if (!_bossCodexWaitLogged)
                    {
                        _bossCodexWaitLogged = true;
                        Write("codex VIEW waiting for shipped tomeOfHealing wrapper");
                    }
                    return;
                }
                try
                {
                    var tomeWrapper = tomeBase?.TryCast<WeaponStaticDataAsset>();
                    if (tomeWrapper == null || tomeWrapper.AssetGuid.Value != NecromancyPolicy.TomeOfHealing)
                        throw new InvalidOperationException("shipped tomeOfHealing wrapper type/GUID mismatch");
                    var codexGuid = BossGuid(NecromancyPolicy.CodexItemGuid);

                    var cloned = UnityObject.Instantiate(tomeWrapper);
                    if (cloned == null) throw new InvalidOperationException("codex wrapper clone failed");
                    cloned.AssetGuid = codexGuid;
                    cloned.hideFlags = HideFlags.DontSave;
                    ApplyBossCodexIcon(cloned);
                    var codexView = new BossCodexView { Codex = codex, Item = cloned };
                    var nameMsg = CloneBossCodexNameMsg(tomeWrapper);
                    if (nameMsg != null) { cloned.ItemNameMsg = nameMsg; codexView.NameMsg = nameMsg; }

                    lock (BossViewContextLock)
                    {
                        if (_bossSession != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                        {
                            if (codexView.NameMsg != null) UnityObject.Destroy(codexView.NameMsg);
                            UnityObject.Destroy(cloned);
                            return;
                        }
                        if (ctx.m_assetByGuid.ContainsKey(codexGuid) || ctx.m_loadedWrappers.ContainsKey(codexGuid) ||
                            ctx.m_wrappersBeingLoaded?.ContainsKey(codexGuid) == true)
                        {
                            _bossCodexView = codexView;
                            throw new InvalidOperationException("codex resolver GUID collision " + BossId(codexGuid.Value));
                        }

                        _bossCodexView = codexView;
                        ctx.m_assetByGuid.Add(codexGuid, codex.Item);
                        ctx.m_loadedWrappers.Add(codexGuid, cloned);
                        ctx.m_allAssets.Add(codex.Item);
                        codexView.ItemListed = true;
                        VerifyBossWrapper(ctx, codexGuid, cloned, codex.Item);
                        codex.ViewReady = true;
                    }
                    Write("codex VIEW READY item TryFindWrapperImpl verified");
                }
                catch (Exception e)
                {
                    _bossCodexViewFailed = true;
                    Write("codex VIEW NOT READY: " + e.GetType().Name + ": " + e.Message);
                    try { RemoveBossCodexView(ctx); }
                    catch (Exception cleanup) { BossError("codex VIEW rollback", cleanup); }
                }
            }

            if (codex.ViewReady && !codex.ArmamentViewMapped)
                TryMapCodexArmamentView(codex);
        }

        private static LocalizedMessage CloneBossCodexNameMsg(WeaponStaticDataAsset template)
        {
            if (template.ItemNameMsg == null)
            {
                Write("codex NAME-MSG missing on template");
                return null;
            }
            var msg = UnityObject.Instantiate(template.ItemNameMsg);
            if (msg == null) throw new InvalidOperationException("codex ItemNameMsg clone failed");
            msg.hideFlags = HideFlags.DontSave;
            string en = BossRunePolicy.CodexNameEn;
            string zh = _bossEnglish ? en : BossRunePolicy.CodexNameZh;
            msg.Id = "nrfw.necromancy.codex.Name";
            msg.English = en;
            msg.SimplifiedChinese = zh;
            msg.TraditionalChinese = zh;
            msg.French = en;
            msg.Italian = en;
            msg.German = en;
            msg.Spanish = en;
            msg.BrazilianPortuguese = en;
            msg.Korean = en;
            msg.Russian = en;
            msg.Japanese = en;
            msg.Polish = en;
            Write("codex NAME-MSG cloned zh=" + zh + " en=" + en);
            return msg;
        }

        private static void ApplyBossCodexIcon(WeaponStaticDataAsset wrapper)
        {
#if BOSS_RUNE_PNG
            var sprite = LoadBossIcon(NecromancyPolicy.CodexItemGuid, BossRunePolicy.CodexIconFile, "codex");
            if (sprite == null) return;
            wrapper.ItemIcon = sprite;
            wrapper.ItemTexture = sprite;
#endif
        }

        private static void TryMapCodexArmamentView(BossCodexState codex)
        {
            var viewFrame = ViewFrame.Active;
            if (viewFrame == null || viewFrame.IsDisposed) return;
            var viewsLookup = viewFrame.ArmamentViews.Item1?.ViewsLookup;
            if (viewsLookup == null) return;
            var tomeArmRef = new AssetRefArmamentData { Id = BossGuid(NecromancyPolicy.TomeOfHealingArmamentGuid) };
            if (!viewsLookup.TryGetValue(tomeArmRef, out var tomeArmView) || tomeArmView == null) return;
            var codexArmRef = new AssetRefArmamentData { Id = BossGuid(NecromancyPolicy.CodexArmamentGuid) };
            if (!viewsLookup.ContainsKey(codexArmRef)) viewsLookup.Add(codexArmRef, tomeArmView);
            codex.ArmamentViewMapped = true;
            Write("codex ARMAMENT-VIEW mapped");
        }

        private static void RemoveBossCodexView(RuntimeAssetResolutionContext ctx)
        {
            BossCodexView codexView;
            lock (BossViewContextLock)
            {
                codexView = _bossCodexView;
                _bossCodexView = null;
                if (codexView?.Codex != null)
                {
                    codexView.Codex.ViewReady = false;
                    codexView.Codex.ArmamentViewMapped = false;
                }
                if (ctx != null && codexView != null && !codexView.ContextDetached)
                {
                    DetachBossWrapperFromContext(ctx, codexView.Codex?.Item, codexView.Item, codexView.ItemListed);
                    codexView.ContextDetached = true;
                    codexView.ItemListed = false;
                }
            }
            if (codexView != null) DestroyBossCodexViewResources(codexView);
        }

        private static void DestroyBossCodexViewResources(BossCodexView codexView)
        {
            try
            {
                if (codexView.Item != null) { UnityObject.Destroy(codexView.Item); codexView.Item = null; }
            }
            catch (Exception e) { BossError("codex VIEW destroy", e); }
            try
            {
                if (codexView.NameMsg != null) { UnityObject.Destroy(codexView.NameMsg); codexView.NameMsg = null; }
            }
            catch (Exception e) { BossError("codex NAME-MSG destroy", e); }
            try
            {
                var viewFrame = ViewFrame.Active;
                var viewsLookup = viewFrame != null && !viewFrame.IsDisposed ? viewFrame.ArmamentViews.Item1?.ViewsLookup : null;
                viewsLookup?.Remove(new AssetRefArmamentData { Id = BossGuid(NecromancyPolicy.CodexArmamentGuid) });
            }
            catch (Exception e) { BossError("codex ARMAMENT-VIEW remove", e); }
        }

        // Public 22928553 tomeOfHealingView.prefab lost its old FieldID=0 link (-371295843) when reparented onto
        // HeroSecondaryItemView (-1870387706), leaving actions/parry (ParryActionView + parryBase + parrySuccess)
        // with null Animator references. Rebind those MoonReference<MoonAnimator> entries to the active resolver
        // right before ParryActionView.OnStartView runs so left-hand tome parry swings normally.
        private static void BeforeCodexParryStart(ParryActionView __instance)
        {
            try
            {
                if (!_enabled || !_bossEnabled || __instance == null) return;
                if (__instance.QuantumAsset?.AssetGuid.Value != NecromancyPolicy.SmallShieldParryActionGuid) return;
                var secView = __instance.GetComponentInParent(Il2CppType.Of<HeroSecondaryItemView>(), true)?.TryCast<HeroSecondaryItemView>();
                if (secView == null) return;

                bool hasGuid = false;
                int heroAnimGuid = 0;
                var items = secView.m_dataResolver?.SerializedDataItems;
                if (items != null)
                {
                    for (int i = 0; i < items.Count; ++i)
                    {
                        var item = items[i];
                        if (item.DataLinkItem?.FieldID == 0) { heroAnimGuid = item.Guid; hasGuid = true; break; }
                    }
                }
                var resolver = secView.m_dataResolver?.TryCast<IMoonTypeResolver>();
                var heroAnimator = secView.HeroAnimator;
                if ((!hasGuid || resolver == null) && heroAnimator == null) return;

                var refs = new List<MoonReference<MoonAnimator>>();
                var seen = new HashSet<IntPtr>();
                void AddRef(MoonReference<MoonAnimator> animRef)
                {
                    if (animRef != null && seen.Add(animRef.Pointer)) refs.Add(animRef);
                }
                AddRef(__instance.Animator);

                var visited = new HashSet<IntPtr>();
                var playerType = Il2CppType.Of<ForsakenAnimationPlayer>();
                void CollectPlayers(Transform root)
                {
                    if (root == null || !visited.Add(root.Pointer)) return;
                    var player = root.gameObject?.GetComponent(playerType)?.TryCast<ForsakenAnimationPlayer>();
                    if (player != null) AddRef(player.Animator);
                    int count = root.childCount;
                    for (int i = 0; i < count; ++i) CollectPlayers(root.GetChild(i));
                }
                CollectPlayers(__instance.transform);
                CollectPlayers(__instance.BaseTimeline?.transform);
                CollectPlayers(__instance.SuccessTimeline?.transform);

                int fixedCount = 0, resolvedCount = 0;
                foreach (var animRef in refs)
                {
                    if (animRef.CanResolve(null)) { ++resolvedCount; continue; }
                    if (hasGuid && resolver != null) animRef.SetResolver(resolver, secView, heroAnimGuid);
                    if (!animRef.CanResolve(null) && heroAnimator != null) animRef.SetStaticValue(heroAnimator);
                    if (animRef.CanResolve(null)) ++resolvedCount;
                    ++fixedCount;
                }
                if (fixedCount > 0 && Interlocked.Increment(ref _codexParryRepairLogs) <= 10)
                    Write("codex PARRY-VIEW repaired fixed=" + fixedCount + "/" + refs.Count +
                          " resolved=" + resolvedCount + " guid=" + (hasGuid ? heroAnimGuid.ToString() : "static"));
            }
            catch (Exception e) { BossError("codex parry", e); }
        }
    }
}
