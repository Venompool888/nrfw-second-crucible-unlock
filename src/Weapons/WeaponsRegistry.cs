using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWWeapons
{
    public sealed partial class WeaponsMod
    {
        private static readonly HashSet<IntPtr> InitializedStorages = new();
        private static volatile WeaponSession _session;
        private static int _readWithoutSessionLogs;

        private sealed class WeaponSession
        {
            internal IntPtr Storage;
            internal IntPtr Manager;
            internal readonly Dictionary<long, RegisteredWeapon> Weapons = new();
            internal readonly Dictionary<long, AssetObject> SupportingAssets = new();
            internal RegisteredDualThrowRune DualThrowRune;
            internal int HeroFrames;
            internal bool ReadLogged;
            internal bool ViewContextWaitLogged;
            internal bool CoopSkipLogged, StockWritten, EleanorStockWritten;
        }

        private sealed class RegisteredWeapon
        {
            internal CustomWeaponSpec Spec;
            internal WeaponStaticData Item;
            internal RuntimeArmament Armament;
            internal ArmamentActionSelectionData CustomActionSelection;
            internal volatile bool ViewReady;
            internal bool ArmamentViewMapped;
            internal bool ShelfChecked;
            internal bool GrantChecked;
        }

        private static void ResetSession()
        {
            Nrfw.FrameWriteGate.RetireStock(Write);
            ResetDualThrowSession();
            _session = null;
            InitializedStorages.Clear();
            _readWithoutSessionLogs = 0;
        }

        private static WeaponSession SessionFor(Frame f)
        {
            var s = _session;
            return s != null && f?.InstanceDataStorage?.Pointer == s.Storage ? s : null;
        }

        private static void AfterContentInit(Frame __0)
        {
            try
            {
                if (!_enabled || __0 == null) return;
                var storage = __0.InstanceDataStorage ?? throw new InvalidOperationException("InstanceDataStorage missing");
                var manager = __0.Context.ResourceManager ?? throw new InvalidOperationException("frame ResourceManager missing");
                if (!InitializedStorages.Add(storage.Pointer)) return;

                // T-074: when the game's own InitializeContentSystem.Initialize failed, no armaments or item rows exist.
                // Registering weapons or stocking vendors on that frame only adds noise and half-built state.
                string upstream = ContentInitProblem(__0, storage);
                if (upstream != null)
                {
                    Write("content init FAILED upstream; skipping postfix (" + upstream + ")");
                    return;
                }

                EnsureBalanceConfigWeaponTypes(__0);
                if (_crossbowBowRunes) EnsureCrossbowRuneCompatibility(__0, storage);

                var session = new WeaponSession { Storage = storage.Pointer, Manager = manager.Pointer };
                bool hasNunchaku = _activeSpecs.Any(s => s.Family == WeaponFamily.Nunchaku);
                AssetRefWeaponColliderData nunchakuColliderRef = default;
                if (hasNunchaku)
                {
                    nunchakuColliderRef = EnsureNunchakuColliderData(__0, session);
                    EnsureNunchakuActionTimelines(__0);
                    EnsureNunchakuRiposteFinishers(__0);
                    if (_enableNunchakuFireThrowRune)
                        TryRegisterNunchakuDualThrowRune(__0, storage, session);
                }

                foreach (var spec in _activeSpecs)
                {
                    try
                    {
                        var reg = RegisterCustomWeapon(__0, storage, spec, nunchakuColliderRef);
                        session.Weapons[spec.ItemGuid] = reg;
                    }
                    catch (Exception e)
                    {
                        Write("weapon " + spec.Key + " SIM NOT READY: " + e.GetType().Name + ": " + e.Message);
                    }
                }

                _session = session;
                // Stock is deferred until the mode confirms this world's verified storage.
                Write("content init done: registered=" + session.Weapons.Count + "/" + _activeSpecs.Length +
                      " dualThrowRune=" + (session.DualThrowRune != null) +
                      " offline=" + IsOfflineFrame(__0));
            }
            catch (Exception e)
            {
                ReportError("content-init", e);
            }
        }

        private static RegisteredWeapon RegisterCustomWeapon(
            Frame f, InstanceDataStorageSystem storage, CustomWeaponSpec spec, AssetRefWeaponColliderData nunchakuColliderRef)
        {
            var itemGuid = MakeGuid(spec.ItemGuid);
            var itemDataGuid = MakeGuid(spec.ItemDataGuid);
            var armGuid = MakeGuid(spec.ArmamentGuid);

            if (f.DynamicAssetDB.FindAsset(itemGuid) != null || f.DynamicAssetDB.FindAsset(armGuid) != null)
                throw new InvalidOperationException("dynamic asset GUID collision " + HexId(spec.ItemGuid));
            if (storage.m_storageWeaponData.m_lookup.ContainsKey(itemGuid.Value))
                throw new InvalidOperationException("WeaponData GUID collision");
            if (storage.m_storageEquipmentData.m_lookup.ContainsKey(itemGuid.Value))
                throw new InvalidOperationException("EquipmentData GUID collision");
            if (storage.m_storageItemData.m_lookup.ContainsKey(itemDataGuid.Value))
                throw new InvalidOperationException("ItemData GUID collision");
            if (storage.m_storageCommodityData.m_lookup.ContainsKey(itemGuid.Value))
                throw new InvalidOperationException("CommodityData GUID collision");
            if (storage.m_storageItemAttachments.m_lookup.ContainsKey(itemGuid.Value))
                throw new InvalidOperationException("ItemAttachments GUID collision");
            if (storage.m_storageRuntimeArmament.m_lookup.ContainsKey(armGuid.Value))
                throw new InvalidOperationException("RuntimeArmament GUID collision");

            var templateGuid = MakeGuid(spec.TemplateWeaponGuid);
            var origAttachments = storage.Resolve(new ItemAttachmentsId { InternalId = templateGuid.Value }).Get(f);
            if (origAttachments == null || origAttachments.Guid.Value != templateGuid.Value ||
                origAttachments.WeaponData.IsDefault || origAttachments.EquipmentData.IsDefault ||
                origAttachments.ItemData.IsDefault || origAttachments.CommodityData.IsDefault)
                throw new InvalidOperationException("template attachments mismatch for " + spec.TemplateWeaponGuid);

            var origEquip = origAttachments.EquipmentData.Get(f);
            var origCommodity = origAttachments.CommodityData.Get(f);
            if (origEquip == null || origCommodity == null)
                throw new InvalidOperationException("template storage data missing");

            var armamentSystem = f.ArmamentSystem ?? throw new InvalidOperationException("ArmamentSystem missing");
            var existingArmaments = armamentSystem.Armaments ?? throw new InvalidOperationException("ArmamentSystem.Armaments missing");
            RuntimeArmament origArmament = null;
            for (int idx = 0; idx < existingArmaments.Length; ++idx)
            {
                var candidate = existingArmaments[idx];
                if (candidate != null && candidate.Id.Value == spec.TemplateArmamentGuid && candidate.Parent != null)
                {
                    origArmament = candidate;
                    break;
                }
            }
            if (origArmament == null)
                throw new InvalidOperationException("template RuntimeArmament missing: " + spec.TemplateArmamentGuid);

            var templateWeapon = Asset<WeaponStaticData>(f, spec.TemplateWeaponGuid)
                ?? throw new InvalidOperationException("template WeaponStaticData missing: " + spec.TemplateWeaponGuid);
            var cloned = CloneAsset(f, templateWeapon, "NRFW/Weapons/" + spec.Key + "/Item");

            // Patch identity, weapon class/type, backstab class, progression, and balanced stat multipliers.
            cloned.Class = (WeaponClass)spec.WeaponClass;
            cloned.BackstabClass = (WeaponClass)spec.WeaponClass;
            int defaultVisualType = WeaponsPolicy.ResolveDefaultDamageVisualType(spec);
            if (defaultVisualType > 0)
                cloned.DefaultDamageVisualType = (DamageVisualType)defaultVisualType;
            if (spec.Family == WeaponFamily.Nunchaku && nunchakuColliderRef.Id.Value != 0)
                cloned.WeaponCollider = nunchakuColliderRef;
            var itemType = cloned.ItemType;
            itemType.WeaponType = (WeaponType)spec.WeaponType;
            cloned.ItemType = itemType;
            cloned.HandType = (HandType)spec.HandType;
            cloned.BaseAttributes = (AttributeMask)spec.BaseAttributes;
            cloned.DropLevel = spec.DropLevel;
            cloned.BaseItemValue = spec.BaseItemValue;
            cloned.ThomasApproved = true;
            cloned.CanBeDropped = false;
            cloned.CanBeSold = true;
            cloned.CanBeDestroyed = true;
            cloned.CraftingIngredients = new Il2CppReferenceArray<ItemReagentData>(0);
            cloned.RequiredLearnedRecipe = default;
            ApplyWeaponStatScaling(cloned, spec);

            using var publication = new ArmamentPublication(Write);

            // Prepare native or customized ArmamentActionSelectionData.
            ArmamentActionSelectionData customSelection = null;
            var selectionGuid = MakeGuid(spec.EffectiveActionSelectionGuid);
            if (spec.CloneActionSelection)
            {
                if (f.DynamicAssetDB.FindAsset(selectionGuid) != null)
                    throw new InvalidOperationException("ActionSelection GUID collision " + HexId(selectionGuid.Value));
                var baseSelection = Asset<ArmamentActionSelectionData>(f, spec.BaseActionSelectionGuid)
                    ?? throw new InvalidOperationException("base ActionSelectionData missing: " + spec.BaseActionSelectionGuid);
                customSelection = CloneAsset(f, baseSelection, "NRFW/Weapons/" + spec.Key + "/Actions");
                ApplyActionOverrides(f, customSelection, spec);
                // T-074: a clone with a bad slot must never enter DynamicAssetDB.
                SelectionMapWriter.Validate(customSelection.SelectionData, spec.Key + ".actions");
                publication.Publish(f, customSelection, selectionGuid);
            }
            else
            {
                if (Asset<ArmamentActionSelectionData>(f, spec.BaseActionSelectionGuid) == null)
                    throw new InvalidOperationException("native ActionSelectionData missing: " + spec.BaseActionSelectionGuid);
            }

            publication.Publish(f, cloned, itemGuid);

            // Construct and verify the weapon's RuntimeArmament (our ActionSelection, the template's WeaponCollider + Parent filter)
            // BEFORE any storage row is added (T-074): if the armament cannot be built, no half-registered item rows remain.
            var weaponsList = new Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData>();
            weaponsList.Add(new AssetRefWeaponStaticData { Id = itemGuid });
            var serializedPtr = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<SerializedArmament>.NativeClassPtr);
            if (serializedPtr == IntPtr.Zero)
                throw new InvalidOperationException("SerializedArmament allocation failed");
            var effectiveCollider = spec.Family == WeaponFamily.Nunchaku && nunchakuColliderRef.Id.Value != 0
                ? nunchakuColliderRef
                : origArmament.WeaponCollider;
            var serialized = new SerializedArmament(serializedPtr)
            {
                Data = new AssetRefArmamentData { Id = armGuid },
                Filter = default,
                ActionSelection = new AssetRefArmamentActionSelectionData { Id = selectionGuid },
                WeaponCollider = effectiveCollider,
                Weapons = weaponsList,
                ViewAssets = new Il2CppSystem.Collections.Generic.List<SerializedArmament.ViewAssetData>(),
            };

            var parentFilter = spec.Family == WeaponFamily.Nunchaku
                ? FindArmamentFilter(armamentSystem, origArmament.Parent, WeaponsPolicy.NunchucksArmamentFilterGuid)
                : origArmament.Parent;
            long seedId = spec.SelectionSeedId;
            var armament = new RuntimeArmament(f, serialized, parentFilter, ref seedId);
            if (armament.Id.Value != armGuid.Value || armament.Weapons == null || armament.Weapons.Count != 1 ||
                armament.Weapons[0].Id.Value != itemGuid.Value || armament.Parent?.Pointer != parentFilter.Pointer)
                throw new InvalidOperationException("RuntimeArmament verification failed");

            var normalCombo = armament.GetCombo(f.Cast<IAssetResolutionContext>(), ArmamentActionType.NormalCombos);
            if (normalCombo == null || normalCombo.Length == 0)
                throw new InvalidOperationException("RuntimeArmament NormalCombos resolved empty");

            // Register the 5 item storage records.
            var oldItem = new AssetRefHeroItemData { Id = itemGuid };
            var weaponData = new WeaponData { Guid = itemGuid, Class = (WeaponClass)spec.WeaponClass };
            var equipData = new EquipmentData { Guid = itemGuid, EquipType = origEquip.EquipType };
            var itemData = new ItemData { Guid = itemDataGuid, OldItemData = oldItem };
            var commodity = CloneCommodityData(itemGuid, origCommodity, spec.BaseItemValue);
            var attachments = new ItemAttachments { Guid = itemGuid, OldItemId = oldItem };

            publication.BeforeRow(storage.m_storageWeaponData, itemGuid.Value, weaponData);
            attachments.WeaponData = storage.Add(weaponData);
            if (storage.Resolve(new WeaponDataId { InternalId = itemGuid.Value }).Get(f)?.Pointer != weaponData.Pointer)
                throw new InvalidOperationException("WeaponData Add readback failed");

            publication.BeforeRow(storage.m_storageEquipmentData, itemGuid.Value, equipData);
            attachments.EquipmentData = storage.Add(equipData);
            if (storage.Resolve(new EquipmentDataId { InternalId = itemGuid.Value }).Get(f)?.Pointer != equipData.Pointer)
                throw new InvalidOperationException("EquipmentData Add readback failed");

            publication.BeforeRow(storage.m_storageItemData, itemDataGuid.Value, itemData);
            attachments.ItemData = storage.Add(itemData);
            if (storage.Resolve(new ItemDataId { InternalId = itemDataGuid.Value }).Get(f)?.Pointer != itemData.Pointer)
                throw new InvalidOperationException("ItemData Add readback failed");

            publication.BeforeRow(storage.m_storageCommodityData, itemGuid.Value, commodity);
            attachments.CommodityData = storage.Add(commodity);
            if (storage.Resolve(new CommodityDataId { InternalId = itemGuid.Value }).Get(f)?.Pointer != commodity.Pointer)
                throw new InvalidOperationException("CommodityData Add readback failed");

            if (!origAttachments.UpgradesData.IsDefault)
                attachments.UpgradesData = origAttachments.UpgradesData;

            publication.BeforeRow(storage.m_storageItemAttachments, itemGuid.Value, attachments);
            var attached = storage.Add(attachments).Get(f);
            if (attached?.Pointer != attachments.Pointer ||
                storage.Resolve(new ItemAttachmentsId { InternalId = itemGuid.Value }).Get(f)?.Pointer != attachments.Pointer)
                throw new InvalidOperationException("ItemAttachments Add readback failed");

            // Register the verified RuntimeArmament.
            publication.BeforeRow(storage.m_storageRuntimeArmament, armGuid.Value, armament);
            var armRef = storage.Add(armament);
            if (storage.Resolve(new RuntimeArmamentId { InternalId = armGuid.Value }).Get(f)?.Pointer != armament.Pointer ||
                armRef.Get(f)?.Pointer != armament.Pointer)
                throw new InvalidOperationException("RuntimeArmament Add readback failed");

            var grown = new Il2CppReferenceArray<RuntimeArmament>(existingArmaments.Length + 1);
            for (int idx = 0; idx < existingArmaments.Length; ++idx) grown[idx] = existingArmaments[idx];
            grown[existingArmaments.Length] = armament;
            bool rebuild = armamentSystem.m_weaponToArmamentRef?.Count > 0;
            publication.Undo(() =>
            {
                if (armamentSystem.Armaments?.Pointer != grown.Pointer) return;
                armamentSystem.Armaments = existingArmaments;
                if (rebuild) armamentSystem.RebuildWeaponToArmamentLookup(f);
            });
            armamentSystem.Armaments = grown;

            if (armamentSystem.m_weaponToArmamentRef?.Count > 0)
            {
                armamentSystem.RebuildWeaponToArmamentLookup(f);
                if (!armamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = itemGuid }, out var mappedRef) ||
                    mappedRef.IsDefault || mappedRef.Get(f)?.Pointer != armament.Pointer)
                    throw new InvalidOperationException("TryGetArmamentRef readback failed");
            }

            publication.Commit();
            Write("weapon " + spec.Key + " SIM READY I=" + HexId(spec.ItemGuid) + " arm=" + HexId(spec.ArmamentGuid) +
                  " class=" + spec.WeaponClass + " wtype=" + spec.WeaponType +
                  " filter=" + parentFilter.Data.Id.Value + " normalCombo=" + normalCombo.Length);
            return new RegisteredWeapon
            {
                Spec = spec,
                Item = cloned,
                Armament = armament,
                CustomActionSelection = customSelection,
            };
        }

        private static void ApplyWeaponStatScaling(WeaponStaticData weapon, CustomWeaponSpec spec)
        {
            var mods = weapon.ItemCoreStatsModifiers;
            if (mods == null) return;

            double dmgScale = WeaponsPolicy.EffectiveDamageMultiplier(spec, _damageScale);
            ScaleStatMultiplier(mods, ItemStatType.Damage, dmgScale);
            ScaleStatMultiplier(mods, ItemStatType.AttackStaminaCost, spec.StaminaMultiplier);
        }

        private static void ScaleStatMultiplier(ItemCoreStatsModifiers mods, ItemStatType stat, double factor)
        {
            if (!mods.ContainsKey(stat)) return;
            var entry = mods[stat];
            long baseRaw = entry.ValueMultiplier.RawValue;
            if (baseRaw <= 0) baseRaw = 65536L;
            double combined = (baseRaw / 65536.0) * factor;
            entry.ValueMultiplier = new FP { RawValue = WeaponsPolicy.ToFpRaw(combined) };
            mods[stat] = entry;
        }

        private static ActionData ResolveActionData(Frame f, long actionId) =>
            f?.DynamicAssetDB?.FindAsset(MakeGuid(actionId))?.TryCast<ActionData>() ?? Asset<ActionData>(f, actionId);

        // T-074: every selection slot write goes through SelectionMapWriter (manual native set_Item + read-back). The generated
        // EnumMap indexer setter must never be used for this map: it stores the boxed object's class pointer in the slot.
        private static void ApplyActionOverrides(Frame f, ArmamentActionSelectionData selection, CustomWeaponSpec spec)
        {
            var map = selection.SelectionData ?? throw new InvalidOperationException("SelectionData missing on cloned ActionSelection");
            foreach (var ov in spec.ActionOverrides)
            {
                string label = spec.Key + "." + (ArmamentActionType)ov.ArmamentActionType;
                var refs = new Il2CppStructArray<AssetRefActionData>(ov.ActionGuids.Length);
                for (int i = 0; i < ov.ActionGuids.Length; ++i)
                {
                    long actionId = ov.ActionGuids[i];
                    if (ResolveActionData(f, actionId) == null)
                        throw new InvalidOperationException("missing ActionData " + actionId + " for " + spec.Key);
                    refs[i] = new AssetRefActionData { Id = MakeGuid(actionId) };
                }

                var actions = SelectionMapWriter.NewActions(map, refs, ov.ActionGuids.Length, label);
                SelectionMapWriter.Set(map, (ArmamentActionType)ov.ArmamentActionType, actions, label, ov.ActionGuids.Length);
            }
        }

        // Null when the game's own content init produced what the postfix builds on.
        private static string ContentInitProblem(Frame f, InstanceDataStorageSystem storage)
        {
            try
            {
                var armaments = f.ArmamentSystem?.Armaments;
                if (armaments == null || armaments.Length == 0) return "ArmamentSystem.Armaments empty";
                var attachments = storage.m_storageItemAttachments?.m_lookup;
                if (attachments == null || !attachments.ContainsKey(WeaponsPolicy.TemplateChippedDaggersGuid))
                    return "ItemAttachments table has no template row";
                return null;
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }

        // Ensures BalanceConfigData.Weapon.CoreStatModifiers has scaling rows for Nunchaku (34), Crossbow (23), and Katana (37).
        private static void EnsureBalanceConfigWeaponTypes(Frame f)
        {
            try
            {
                var balance = Asset<BalanceConfigData>(f, WeaponsPolicy.BalanceConfigGuid);
                var modifiers = balance?.Weapon?.CoreStatModifiers;
                if (modifiers == null)
                {
                    Write("balance fallback SKIP: BalanceConfigData.Weapon.CoreStatModifiers unavailable");
                    return;
                }

                int added = 0;
                foreach (var (targetId, fallbackId) in WeaponsPolicy.BalanceTypeFallbacks)
                {
                    var target = (WeaponType)targetId;
                    var fallback = (WeaponType)fallbackId;
                    if (modifiers.ContainsKey(target)) continue;
                    if (!modifiers.ContainsKey(fallback)) continue;
                    modifiers[target] = modifiers[fallback];
                    ++added;
                    Write("balance fallback: WeaponType=" + targetId + " copied from WeaponType=" + fallbackId);
                }
                if (added == 0) Write("balance check: WeaponTypes 23/34/37 already present in CoreStatModifiers");
            }
            catch (Exception e)
            {
                ReportError("balance-fallback", e);
            }
        }

        private static FP MakeFp(double seconds) =>
            new FP { RawValue = (long)Math.Round(seconds * 65536.0) };

        private static AssetRefWeaponColliderData EnsureNunchakuColliderData(Frame f, WeaponSession session)
        {
            var colliderGuid = MakeGuid(WeaponsPolicy.NunchakuColliderGuid);
            var existing = f.DynamicAssetDB.FindAsset(colliderGuid)?.TryCast<WeaponColliderData>();
            if (existing != null)
            {
                session.SupportingAssets[WeaponsPolicy.NunchakuColliderGuid] = existing;
                return new AssetRefWeaponColliderData { Id = colliderGuid };
            }

            var template = Asset<WeaponColliderData>(f, WeaponsPolicy.TemplateChippedDaggersColliderGuid);
            if (template == null)
            {
                Write("nunchaku collider SKIP: template WeaponColliderData missing");
                return default;
            }

            var cloned = CloneAsset(f, template, "NRFW/Weapons/Nunchaku/ColliderData");
            var cols = cloned.Colliders;
            if (cols != null)
            {
                var extents = new FPVector3
                {
                    X = MakeFp(WeaponsPolicy.NunchakuColliderExtentX),
                    Y = MakeFp(WeaponsPolicy.NunchakuColliderExtentY),
                    Z = MakeFp(WeaponsPolicy.NunchakuColliderExtentZ),
                };
                var offset = new FPVector3
                {
                    X = default,
                    Y = MakeFp(WeaponsPolicy.NunchakuColliderOffsetY),
                    Z = default,
                };
                for (int i = 0; i < cols.Length; ++i)
                {
                    var col = cols[i];
                    if (col == null) continue;
                    col.Extents = extents;
                    col.Offset = offset;
                }
            }

            f.AddAsset(cloned, colliderGuid);
            if (f.DynamicAssetDB.FindAsset(colliderGuid)?.Pointer != cloned.Pointer)
                throw new InvalidOperationException("WeaponColliderData AddAsset readback failed");

            session.SupportingAssets[WeaponsPolicy.NunchakuColliderGuid] = cloned;
            Write("nunchaku collider READY guid=" + HexId(WeaponsPolicy.NunchakuColliderGuid) +
                  " count=" + (cols?.Length ?? 0));
            return new AssetRefWeaponColliderData { Id = colliderGuid };
        }

        private static void EnsureNunchakuActionTimelines(Frame f)
        {
            int patched = 0;
            foreach (var spec in WeaponsPolicy.NunchakuActionTimelines)
            {
                var baseAction = Asset<MeleeAttackData>(f, spec.BaseActionGuid);
                if (baseAction == null)
                    throw new InvalidOperationException("missing base Nunchaku MeleeAttackData " + spec.BaseActionGuid);

                PatchMeleeAttackTimeline(f, baseAction, spec);
                ++patched;
            }
            if (patched > 0)
                Write("nunchaku action timelines repaired in-place=" + patched + "/" + WeaponsPolicy.NunchakuActionTimelines.Length);
        }

        private static RuntimeArmamentFilter FindArmamentFilter(
            ArmamentSystem armamentSystem, RuntimeArmamentFilter fallbackParent, long targetFilterGuid)
        {
            var filters = armamentSystem?.Filters;
            if (filters != null)
            {
                for (int i = 0; i < filters.Length; ++i)
                {
                    var candidate = filters[i];
                    if (candidate != null && candidate.Data.Id.Value == targetFilterGuid)
                        return candidate;
                }
            }

            if (fallbackParent == null) return null;

            var root = fallbackParent;
            for (int depth = 0; depth < 16 && root.Parent != null; ++depth)
                root = root.Parent;

            var visited = new HashSet<IntPtr>();
            var queue = new Queue<RuntimeArmamentFilter>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (cur == null || !visited.Add(cur.Pointer)) continue;
                if (cur.Data.Id.Value == targetFilterGuid)
                    return cur;
                var children = cur.Children;
                if (children == null) continue;
                for (int i = 0; i < children.Count; ++i)
                {
                    if (children[i] != null) queue.Enqueue(children[i]);
                }
            }

            Write("nunchaku armament filter fallback: target " + targetFilterGuid + " not found, keeping template parent");
            return fallbackParent;
        }

        private static void EnsureNunchakuRiposteFinishers(Frame f)
        {
            try
            {
                int added = 0;
                int already = 0;
                foreach (long cfgGuid in WeaponsPolicy.RiposteFinisherConfigGuids)
                {
                    var cfg = Asset<FinisherWeaponConfig>(f, cfgGuid);
                    var pairs = cfg?.FinisherPairs;
                    if (pairs == null || pairs.Length == 0) continue;

                    var classes = new int[pairs.Length];
                    AssetRefFinisherPairedActionData doubleDaggerAction = default;
                    bool hasNunchaku = false;
                    for (int i = 0; i < pairs.Length; ++i)
                    {
                        var pair = pairs[i];
                        if (pair == null) continue;
                        classes[i] = (int)pair.Class;
                        if ((int)pair.Class == WeaponsPolicy.WeaponClassNunchaku)
                            hasNunchaku = true;
                        if ((int)pair.Class == WeaponsPolicy.WeaponClassDoubleDagger)
                            doubleDaggerAction = pair.PairedAction;
                    }

                    if (!WeaponsPolicy.ShouldAddNunchakuRiposteFinisher(classes))
                    {
                        if (hasNunchaku) ++already;
                        continue;
                    }

                    var grown = new Il2CppReferenceArray<FinisherWeaponConfig.WeaponFinisherPair>(pairs.Length + 1);
                    for (int i = 0; i < pairs.Length; ++i)
                        grown[i] = pairs[i];
                    grown[pairs.Length] = new FinisherWeaponConfig.WeaponFinisherPair
                    {
                        Class = (WeaponClass)WeaponsPolicy.WeaponClassNunchaku,
                        PairedAction = doubleDaggerAction,
                    };
                    cfg.FinisherPairs = grown;
                    ++added;
                }
                Write("nunchaku riposte finishers ensured: added=" + added + " already=" + already + "/" + WeaponsPolicy.RiposteFinisherConfigGuids.Length);
            }
            catch (Exception e)
            {
                ReportError("nunchaku-riposte-finishers", e);
            }
        }

        private static void PatchMeleeAttackTimeline(Frame f, MeleeAttackData action, CustomActionTimelineSpec spec)
        {
            var durationFp = MakeFp(spec.DurationSeconds);
            var activeFp = MakeFp(spec.ActiveStartSeconds);
            var recoveryFp = MakeFp(spec.RecoveryStartSeconds);
            var colStartFp = MakeFp(spec.ColliderStartSeconds);
            var colEndFp = MakeFp(spec.ColliderEndSeconds);
            var queueFp = MakeFp(spec.QueueWindowStartSeconds);
            var nextAtkFp = MakeFp(spec.NextAttackWindowStartSeconds);
            var moveFp = MakeFp(spec.MovementInterruptStartSeconds);
            var allInterruptFp = MakeFp(WeaponsPolicy.ComputeInterruptibleByAllStartSeconds(spec));

            QuantumAnimationData anim = null;
            var anims = action.Animations;
            if (anims != null)
            {
                for (int i = 0; i < anims.Count; ++i)
                {
                    var animEntry = anims[i];
                    if (animEntry == null) continue;
                    if (anim == null && animEntry.Animation.Id.Value != 0L)
                        anim = Asset<QuantumAnimationData>(f, animEntry.Animation.Id.Value);
                    animEntry.FrameCount = spec.FrameCount;
                }
            }

            var tl = action.TimelineData;
            if (tl != null)
            {
                tl.Duration = durationFp;

                var atkSections = tl.AttackSections;
                atkSections.ActiveStartTime = activeFp;
                atkSections.RecoveryStartTime = recoveryFp;
                tl.AttackSections = atkSections;

                var states = tl.StateInfos;
                if (states != null)
                {
                    for (int i = 0; i < states.Length; ++i)
                    {
                        if (states[i] != null) states[i].End = durationFp;
                    }
                }

                var sections = tl.Sections;
                if (sections != null)
                {
                    sections.Clear();
                    sections.Add(MakeActionSection(QuantumActionSectionId.AllowActionQueueing, queueFp, durationFp));
                    sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByNextAttack, nextAtkFp, durationFp));
                    sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByAction, nextAtkFp, durationFp));
                    sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByMovement, moveFp, durationFp));
                    sections.Add(MakeActionSection(QuantumActionSectionId.InterruptibleByAll, allInterruptFp, durationFp));
                }

                if (anim != null && tl.RmCurve != null)
                    CopyCurveKeys(anim.RootMotion, tl.RmCurve, durationFp, spec.DurationSeconds);

                PatchWeaponColliderList(
                    tl.WeaponColliders, anim, colStartFp, colEndFp, durationFp, spec.DurationSeconds, spec.IncludeLeftHandCollider);
            }

            var segments = action.Segments;
            if (segments != null && segments.Count >= 3)
            {
                var (startFrames, activeFrames, recoveryFrames) = WeaponsPolicy.ComputeActionSegmentFrames(spec);
                // Do not assign seg.DurationTime: native set_DurationTime back-computes and truncates FrameCount.
                segments[0].FrameCount = startFrames;
                segments[0].RetimingFrames = 0;
                segments[1].FrameCount = activeFrames;
                segments[1].RetimingFrames = 0;
                segments[2].FrameCount = recoveryFrames;
                segments[2].RetimingFrames = 0;
            }

            var dmgCfg = action.DamageConfig;
            if (dmgCfg != null)
            {
                var dmg = dmgCfg.Damage;
                if ((int)dmg.VisualType != WeaponsPolicy.DamageVisualTypeCrushLight)
                {
                    dmg.VisualType = (DamageVisualType)WeaponsPolicy.DamageVisualTypeCrushLight;
                    dmgCfg.Damage = dmg;
                }
            }
        }

        private static ActionSection2 MakeActionSection(QuantumActionSectionId id, FP start, FP end) => new()
        {
            Id = id,
            Start = start,
            End = end,
            WindowsStartTime = start,
            WindowEndTime = end,
            Mask = ActionType.Everything,
        };

        private static int CopyCurveKeys<T>(
            CurveKeyStorage<T> src, CurveKeyStorage<T> dst, FP totalDuration, double durationSeconds)
            where T : new()
        {
            if (src == null || dst == null || src.Keys == null || src.Keys.Length == 0)
                return 0;

            var srcKeys = src.Keys;
            int count = srcKeys.Length;
            bool appendTail = count * (1.0 / 60.0) < durationSeconds - 1e-4;
            var converted = new Il2CppReferenceArray<CurveKeyValuePair<T>>(appendTail ? count + 1 : count);
            for (int i = 0; i < count; ++i)
            {
                FP time = (i == count - 1 && !appendTail)
                    ? totalDuration
                    : MakeFp(Math.Min(i / 60.0, durationSeconds));
                converted[i] = new CurveKeyValuePair<T>
                {
                    Time = time,
                    Value = srcKeys[i].Value,
                };
            }
            if (appendTail)
            {
                converted[count] = new CurveKeyValuePair<T>
                {
                    Time = totalDuration,
                    Value = srcKeys[count - 1].Value,
                };
            }
            dst.Keys = converted;
            return converted.Length;
        }

        private static void PatchWeaponColliderList(
            Il2CppSystem.Collections.Generic.List<QuantumWeaponCollider> colliders,
            QuantumAnimationData anim,
            FP startFp,
            FP endFp,
            FP totalDuration,
            double durationSeconds,
            bool includeLeftHand)
        {
            if (colliders == null || colliders.Count == 0) return;
            QuantumWeaponCollider primary = colliders[0];
            bool hasLeft = false;

            QuantumAnimationData.BoneInfo leftBone = null;
            bool hasLeftBone = anim != null &&
                               anim.GetBoneInfo((CharacterBoneId)WeaponsPolicy.CharacterBoneLeftHandSocket, out leftBone) &&
                               leftBone != null;

            for (int i = 0; i < colliders.Count; ++i)
            {
                var c = colliders[i];
                if (c == null) continue;
                c.StartTime = startFp;
                c.WindowsStartTime = startFp;
                c.EndTime = endFp;
                c.WindowEndTime = endFp;
                if ((int)c.BoneId == WeaponsPolicy.CharacterBoneLeftHandSocket)
                {
                    hasLeft = true;
                    if (hasLeftBone)
                        ApplyLeftHandBoneCurves(c, leftBone, totalDuration, durationSeconds);
                }
            }

            if (includeLeftHand && !hasLeft && primary != null)
            {
                var ptr = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<QuantumWeaponCollider>.NativeClassPtr);
                if (ptr != IntPtr.Zero)
                {
                    var left = new QuantumWeaponCollider(ptr)
                    {
                        BoneId = (CharacterBoneId)WeaponsPolicy.CharacterBoneLeftHandSocket,
                        ColliderIdRef = new AssetRefWeaponColliderID { Id = MakeGuid(WeaponsPolicy.LeftBladeColliderIdGuid) },
                        StartTime = startFp,
                        WindowsStartTime = startFp,
                        EndTime = endFp,
                        WindowEndTime = endFp,
                        PositionCurve = primary.PositionCurve,
                        DirectionCurve = primary.DirectionCurve,
                        RotationCurve = primary.RotationCurve,
                        SubDamageId = primary.SubDamageId,
                        UseAlternateStrikeData = primary.UseAlternateStrikeData,
                        StrikeData = primary.StrikeData,
                        IsProjectile = primary.IsProjectile,
                        IsOptional = primary.IsOptional,
                    };
                    if (hasLeftBone)
                        ApplyLeftHandBoneCurves(left, leftBone, totalDuration, durationSeconds);
                    colliders.Add(left);
                }
            }
        }

        private static void ApplyLeftHandBoneCurves(
            QuantumWeaponCollider collider,
            QuantumAnimationData.BoneInfo leftBone,
            FP totalDuration,
            double durationSeconds)
        {
            if (leftBone.Positions != null && leftBone.Positions.Keys != null && leftBone.Positions.Keys.Length > 0)
            {
                var posCurve = new FPVector3Curve();
                CopyCurveKeys(leftBone.Positions, posCurve, totalDuration, durationSeconds);
                collider.PositionCurve = posCurve;
            }
            if (leftBone.Rotations != null && leftBone.Rotations.Keys != null && leftBone.Rotations.Keys.Length > 0)
            {
                var rotCurve = new FPQuaternionCurve();
                CopyCurveKeys(leftBone.Rotations, rotCurve, totalDuration, durationSeconds);
                collider.RotationCurve = rotCurve;
            }
        }

        // Appends WeaponClass.Crossbow (30) to shipped Bow/Greatbow runes (excluding known mis-tagged shield runes) via Storage<RuneData>.m_lookup.
        private static void EnsureCrossbowRuneCompatibility(Frame f, InstanceDataStorageSystem storage)
        {
            try
            {
                var lookup = storage?.m_storageRuneData?.m_lookup;
                if (lookup == null)
                {
                    Write("crossbow rune compatibility SKIP: m_storageRuneData.m_lookup unavailable");
                    return;
                }

                var runeIds = new List<long>(lookup.Count);
                foreach (var kv in lookup)
                    runeIds.Add(kv.Key);

                int updated = 0;
                int skippedShield = 0;
                for (int i = 0; i < runeIds.Count; ++i)
                {
                    long runeGuid = runeIds[i];
                    var runtimeRune = storage.Resolve(new RuneDataId { InternalId = runeGuid }).Get(f);
                    if (runtimeRune == null || runtimeRune.IsUtility) continue;

                    long oldGuid = runtimeRune.OldData.Id.Value;
                    if (WeaponsPolicy.IsShieldMisTaggedRune(runeGuid) || WeaponsPolicy.IsShieldMisTaggedRune(oldGuid))
                    {
                        ++skippedShield;
                        continue;
                    }

                    HeroRuneData heroRune = oldGuid != 0L ? Asset<HeroRuneData>(f, oldGuid) : null;
                    if (heroRune != null && heroRune.IsUtility) continue;

                    var classes = runtimeRune.CompatibleClasses;
                    if (classes == null || classes.Length == 0)
                        classes = heroRune?.CompatibleClasses;
                    if (classes == null || classes.Length == 0) continue;

                    var ints = new int[classes.Length];
                    for (int c = 0; c < classes.Length; ++c) ints[c] = (int)classes[c];
                    if (!WeaponsPolicy.ShouldAddCrossbowCompatibility(ints, runeGuid)) continue;

                    var grown = new Il2CppStructArray<WeaponClass>(classes.Length + 1);
                    for (int c = 0; c < classes.Length; ++c) grown[c] = classes[c];
                    grown[classes.Length] = (WeaponClass)WeaponsPolicy.WeaponClassCrossbow;

                    runtimeRune.CompatibleClasses = grown;
                    if (heroRune != null) heroRune.CompatibleClasses = grown;
                    ++updated;
                }
                Write("crossbow rune compatibility: appended Crossbow(30) to " + updated +
                      " Bow/Greatbow rune(s) (scanned=" + runeIds.Count + ", excludedShield=" + skippedShield + ")");
            }
            catch (Exception e)
            {
                ReportError("crossbow-runes", e);
            }
        }

        private static T CloneAsset<T>(Frame f, T original, string path) where T : AssetObject
        {
            if (original == null) throw new InvalidOperationException("template missing: " + typeof(T).Name);
            var serializer = f.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer, IAssetSerializerExtensions.AssetToByteArray(serializer, original));
            var copy = copies?.Length == 1 ? copies[0]?.TryCast<T>() : null;
            if (copy == null || copy.Pointer == original.Pointer)
                throw new InvalidOperationException("deep clone failed: " + typeof(T).Name);
            copy.Path = path;
            copy.Guid = default;
            return copy;
        }

        private static CommodityData CloneCommodityData(AssetGuid guid, CommodityData source, int baseItemValue) => new()
        {
            Guid = guid,
            MaxItemsInStack = source.MaxItemsInStack,
            SalePrice = source.SalePrice,
            ItemValue = baseItemValue > 0 ? baseItemValue : source.ItemValue,
            CanBeSold = true,
            CanBeDestroyed = true,
            FilterType = source.FilterType,
        };

        private static void BeforeHeroLoad(Frame __0)
        {
            try
            {
                if (!_enabled || __0 == null) return;
                var session = SessionFor(__0);
                if (session?.ReadLogged == true) return;
                if (session != null) session.ReadLogged = true;
                else if (Interlocked.Increment(ref _readWithoutSessionLogs) > 1) return;

                var states = new List<string>();
                foreach (var spec in _activeSpecs)
                {
                    string state = "not-ready";
                    if (session != null && session.Weapons.TryGetValue(spec.ItemGuid, out var reg))
                    {
                        state = reg.ViewReady ? "sim+view-ready" : "sim-ready";
                        try
                        {
                            VerifyWeaponInFrame(__0, reg);
                            state += "(arm=ok)";
                        }
                        catch (Exception e)
                        {
                            state += "(" + e.Message + ")";
                        }
                    }
                    states.Add(spec.Key + "=" + HexId(spec.ItemGuid) + ":" + state);
                }
                if (_enableNunchakuFireThrowRune)
                {
                    string runeState = "not-ready";
                    if (session?.DualThrowRune != null)
                    {
                        runeState = session.DualThrowRune.ViewReady ? "sim+view-ready" : "sim-ready";
                        try
                        {
                            VerifyDualThrowRuneInFrame(__0, session.DualThrowRune);
                            runeState += "(rune=ok)";
                        }
                        catch (Exception e)
                        {
                            runeState += "(" + e.Message + ")";
                        }
                    }
                    states.Add(NunchakuDualThrowPolicy.RuneKey + "=" + HexId(NunchakuDualThrowPolicy.RuneItemGuid) + ":" + runeState);
                }
                Write("weapons READ frame=" + __0.Pointer + " storage=" + __0.InstanceDataStorage?.Pointer + "; " + string.Join(", ", states));
            }
            catch (Exception e)
            {
                ReportError("hero-load-read", e);
            }
        }

        private static void VerifyWeaponInFrame(Frame f, RegisteredWeapon reg)
        {
            var guid = MakeGuid(reg.Spec.ItemGuid);
            if (f.DynamicAssetDB.FindAsset(guid)?.Pointer != reg.Item.Pointer)
                throw new InvalidOperationException("asset identity changed");
            var att = f.InstanceDataStorage.Resolve(new ItemAttachmentsId { InternalId = guid.Value }).Get(f);
            if (att == null || att.OldItemId.Id.Value != guid.Value)
                throw new InvalidOperationException("attachments missing");
            if (f.ArmamentSystem == null || !f.ArmamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = guid }, out var armRef) ||
                armRef.IsDefault || armRef.Get(f)?.Id.Value != reg.Spec.ArmamentGuid)
                throw new InvalidOperationException("armament lookup missing");
        }
    }
}
