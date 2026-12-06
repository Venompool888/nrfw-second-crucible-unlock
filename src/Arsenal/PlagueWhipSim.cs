using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace Arsenal;

public sealed partial class ArsenalMod
{
    private static RuntimeArmament _ownedWhipArmament;
    private static IntPtr _ownedWhipArmamentStorage;

    private static void ResetWhipSimOwnership()
    {
        _ownedWhipArmament = null;
        _ownedWhipArmamentStorage = IntPtr.Zero;
    }

    private static void EnsureWhipBalanceFallback(Frame f)
    {
        try
        {
            var balance = Asset<BalanceConfigData>(f, ArsenalCatalog.BalanceConfigGuid);
            var modifiers = balance?.Weapon.CoreStatModifiers;
            if (modifiers == null)
            {
                Write("balance fallback SKIP: CoreStatModifiers unavailable");
                return;
            }

            var target = (WeaponType)ArsenalCatalog.WeaponTypeWhip;
            var fallback = (WeaponType)ArsenalCatalog.WeaponTypeCurvedSword;
            if (modifiers.ContainsKey(target))
            {
                return;
            }
            if (!modifiers.ContainsKey(fallback))
            {
                Write("balance fallback SKIP: CurvedSword modifiers unavailable");
                return;
            }

            modifiers[target] = modifiers[fallback];
            ArsenalQdbSnapshot.RecordBalanceWhipFallbackAdded(addedToModifiers: true);
            Write("balance fallback: WeaponType=" + ArsenalCatalog.WeaponTypeWhip +
                  " copied from WeaponType=" + ArsenalCatalog.WeaponTypeCurvedSword);
        }
        catch (Exception e)
        {
            Error("whip-balance-fallback", e);
        }
    }

    private static void PatchPlagueWhipPrefix(Frame f)
    {
        var weapon = Asset<WeaponStaticData>(f, ArsenalCatalog.PlagueWhipItemGuid);
        if (weapon == null)
        {
            Write("WARN missing plagueWhip WeaponStaticData");
            return;
        }

        ArsenalQdbSnapshot.CapturePlagueWhipStaticData(weapon);

        weapon.ThomasApproved = true;
        weapon.CanBeDropped = true;
        weapon.CanBeSold = true;
        weapon.Class = (WeaponClass)ArsenalCatalog.WeaponClassWhip;
        weapon.BackstabClass = (WeaponClass)ArsenalCatalog.WeaponClassWhip;
        var itemType = weapon.ItemType;
        itemType.WeaponType = (WeaponType)ArsenalCatalog.WeaponTypeWhip;
        weapon.ItemType = itemType;
        weapon.HandType = (HandType)ArsenalCatalog.HandTypeOneHandedMelee;
        weapon.DamageSchool = (DamageSchool)ArsenalCatalog.DamageSchoolPlague;
        weapon.DefaultDamageVisualType = (DamageVisualType)ArsenalCatalog.DamageVisualSlashLight;
        weapon.BaseAttributes = (AttributeMask)ArsenalCatalog.AttrDexterity;
        if (weapon.DropLevel < ArsenalCatalog.PlagueWhipMinDropLevel)
        {
            weapon.DropLevel = ArsenalCatalog.PlagueWhipMinDropLevel;
        }
        weapon.AllowOffhandSpecials = true;

        var sweep = Asset<ActionData>(f, ArsenalCatalog.PlagueSweepActionGuid);
        if (sweep != null)
        {
            ArsenalQdbSnapshot.CaptureActionFocusCost(sweep);
            PatchActionFocusCost(f, ArsenalCatalog.PlagueSweepActionGuid, 25, "plagueSweep");
        }
        EnsureWhipRiposteFinishers(f);

        Write("plagueWhip prefix patched class=33 wtype=36 hand=1 dropLvl=" + weapon.DropLevel +
              " school=Plague visual=SlashLight");
    }

    private static void EnsureWhipRiposteFinishers(Frame f)
    {
        try
        {
            int added = 0;
            int already = 0;
            foreach (long cfgGuid in ArsenalCatalog.RiposteFinisherConfigGuids)
            {
                var cfg = Asset<FinisherWeaponConfig>(f, cfgGuid);
                var pairs = cfg?.FinisherPairs;
                if (pairs == null || pairs.Length == 0) continue;

                var classes = new int[pairs.Length];
                AssetRefFinisherPairedActionData swordAction = default;
                bool hasWhip = false;
                for (int i = 0; i < pairs.Length; ++i)
                {
                    var pair = pairs[i];
                    if (pair == null) continue;
                    classes[i] = (int)pair.Class;
                    if ((int)pair.Class == ArsenalCatalog.WeaponClassWhip)
                        hasWhip = true;
                    if ((int)pair.Class == ArsenalCatalog.WeaponClassStraightSword)
                        swordAction = pair.PairedAction;
                }

                if (!PlagueWhipPolicy.ShouldAddWhipRiposteFinisher(classes) || swordAction.Id.Value == 0)
                {
                    if (hasWhip) ++already;
                    continue;
                }

                ArsenalQdbSnapshot.CaptureFinisherConfig(cfg);
                var grown = new Il2CppReferenceArray<FinisherWeaponConfig.WeaponFinisherPair>(pairs.Length + 1);
                for (int i = 0; i < pairs.Length; ++i)
                    grown[i] = pairs[i];
                grown[pairs.Length] = new FinisherWeaponConfig.WeaponFinisherPair
                {
                    Class = (WeaponClass)ArsenalCatalog.WeaponClassWhip,
                    PairedAction = swordAction,
                };
                cfg.FinisherPairs = grown;
                ++added;
            }
            Write("plagueWhip riposte finishers ensured: added=" + added +
                  " already=" + already + "/" + ArsenalCatalog.RiposteFinisherConfigGuids.Length);
        }
        catch (Exception e)
        {
            Error("whip-riposte-finishers", e);
        }
    }

    private static void EnsureWhipPlagueRuneCompatibility(Frame f, InstanceDataStorageSystem storage)
    {
        try
        {
            int updated = 0;
            foreach (long runeGuid in ArsenalCatalog.WhipExtraPlagueRuneGuids)
            {
                var heroRune = Asset<HeroRuneData>(f, runeGuid);
                var classes = heroRune?.CompatibleClasses;
                if (classes == null || classes.Length == 0) continue;

                var ints = new int[classes.Length];
                for (int i = 0; i < classes.Length; ++i) ints[i] = (int)classes[i];
                if (!PlagueWhipPolicy.ShouldAddWhipRuneCompatibility(ints)) continue;

                ArsenalQdbSnapshot.CaptureHeroRune(heroRune);
                var grown = new Il2CppStructArray<WeaponClass>(classes.Length + 1);
                for (int i = 0; i < classes.Length; ++i) grown[i] = classes[i];
                grown[classes.Length] = (WeaponClass)ArsenalCatalog.WeaponClassWhip;
                heroRune.CompatibleClasses = grown;

                if (storage?.m_storageRuneData?.m_lookup?.ContainsKey(runeGuid) == true)
                {
                    var runtimeRune = storage.Resolve(new RuneDataId { InternalId = runeGuid }).Get(f);
                    if (runtimeRune != null) runtimeRune.CompatibleClasses = grown;
                }
                ++updated;
            }
            Write("plagueWhip plague-rune compat updated=" + updated + "/" + ArsenalCatalog.WhipExtraPlagueRuneGuids.Length);
        }
        catch (Exception e)
        {
            Error("whip-plague-runes", e);
        }
    }

    private static FP MakeWhipFp(double value) =>
        new FP { RawValue = (long)Math.Round(value * 65536.0) };

    private static AssetRefWeaponColliderData EnsurePlagueWhipColliderData(
        Frame f, AssetRefWeaponColliderData fallbackCollider, ArmamentPublication publication)
    {
        var colliderGuid = MakeGuid(ArsenalCatalog.PlagueWhipRuntimeColliderGuid);
        if (f.DynamicAssetDB.FindAsset(colliderGuid)?.TryCast<WeaponColliderData>() != null)
            return new AssetRefWeaponColliderData { Id = colliderGuid };

        var template = Asset<WeaponColliderData>(f, ArsenalCatalog.CoiledDawnColliderDataGuid)
            ?? (fallbackCollider.Id.Value != 0 ? Asset<WeaponColliderData>(f, fallbackCollider.Id.Value) : null);
        if (template == null)
        {
            Write("plagueWhip collider fallback: template WeaponColliderData missing");
            return fallbackCollider;
        }

        var cloned = CloneQuantumAsset(f, template, "NRFW/Arsenal/plagueWhip/ColliderData");
        var cols = cloned.Colliders;
        int scaled = 0;
        if (cols != null)
        {
            var bladeExtents = new FPVector3
            {
                X = MakeWhipFp(ArsenalCatalog.PlagueWhipBladeExtentX),
                Y = MakeWhipFp(ArsenalCatalog.PlagueWhipBladeExtentY),
                Z = MakeWhipFp(ArsenalCatalog.PlagueWhipBladeExtentZ),
            };
            var bladeOffset = new FPVector3
            {
                X = default,
                Y = MakeWhipFp(ArsenalCatalog.PlagueWhipBladeOffsetY),
                Z = default,
            };
            for (int i = 0; i < cols.Length; ++i)
            {
                var col = cols[i];
                if (col == null || !PlagueWhipPolicy.ShouldScaleWhipBladeCollider(col.ColliderID.Id.Value))
                    continue;
                col.Extents = bladeExtents;
                col.Offset = bladeOffset;
                ++scaled;
            }
        }

        publication.Publish(f, cloned, colliderGuid);
        Write("plagueWhip collider READY guid=0x" + ArsenalCatalog.PlagueWhipRuntimeColliderGuid.ToString("X") +
              " scaledBlade=" + scaled + "/" + (cols?.Length ?? 0));
        return new AssetRefWeaponColliderData { Id = colliderGuid };
    }

    private static bool TryRegisterPlagueWhipArmament(Frame f, InstanceDataStorageSystem storage)
    {
        try
        {
            var armamentSystem = f.ArmamentSystem ?? throw new InvalidOperationException("ArmamentSystem missing");
            var existingArmaments = armamentSystem.Armaments ?? throw new InvalidOperationException("ArmamentSystem.Armaments missing");
            ArsenalQdbSnapshot.CaptureArmamentBaseline(armamentSystem);

            var whipGuid = MakeGuid(ArsenalCatalog.PlagueWhipItemGuid);
            if (armamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = whipGuid }, out var existingRef) &&
                !existingRef.IsDefault)
            {
                Write("plagueWhip already has RuntimeArmament; keeping existing");
                return true;
            }

            var armGuid = MakeGuid(ArsenalCatalog.PlagueWhipRuntimeArmamentGuid);
            var selectionGuid = MakeGuid(ArsenalCatalog.PlagueWhipRuntimeActionSelectionGuid);
            var whipStatic = Asset<WeaponStaticData>(f, ArsenalCatalog.PlagueWhipItemGuid);

            // Clean re-apply path after an online peer-gate revert within the same Quantum storage.
            if (storage.m_storageRuntimeArmament?.m_lookup?.ContainsKey(armGuid.Value) == true)
            {
                if (_ownedWhipArmament == null || _ownedWhipArmamentStorage != storage.Pointer)
                    throw new InvalidOperationException("plagueWhip runtime armament GUID collision");

                var ctxReapply = f.Cast<IAssetResolutionContext>();
                int nRe = _ownedWhipArmament.GetCombo(ctxReapply, ArmamentActionType.NormalCombos)?.Length ?? 0;
                int sRe = _ownedWhipArmament.GetCombo(ctxReapply, ArmamentActionType.Specials)?.Length ?? 0;
                if (nRe == 0 || sRe == 0)
                    throw new InvalidOperationException("plagueWhip reapply combos empty");

                using var pubReapply = new ArmamentPublication(Write);
                AppendRuntimeArmament(f, armamentSystem, _ownedWhipArmament, whipGuid, pubReapply);
                pubReapply.Commit();
                if (whipStatic != null && _ownedWhipArmament.WeaponCollider.Id.Value != 0)
                {
                    ArsenalQdbSnapshot.CaptureWeaponColliderRef(whipStatic);
                    whipStatic.WeaponCollider = _ownedWhipArmament.WeaponCollider;
                }
                Write("plagueWhip ARMAMENT RE-APPLIED after online gate cleared");
                return true;
            }

            if (f.DynamicAssetDB.FindAsset(selectionGuid) != null)
                throw new InvalidOperationException("plagueWhip action selection GUID collision");

            RuntimeArmament templateArm = FindRuntimeArmament(existingArmaments, ArsenalCatalog.CoiledDawnArmamentGuid)
                ?? FindRuntimeArmament(existingArmaments, ArsenalCatalog.BloodRustedSwordArmamentGuid)
                ?? throw new InvalidOperationException("coiledDawn/bloodRustedSword RuntimeArmament missing");

            // Use Wakizashis (wide sweeping 1H combos) instead of CurvedSwords so it feels distinct from Sailor Cutlass.
            var baseSelection = Asset<ArmamentActionSelectionData>(f, ArsenalCatalog.WakizashisActionsGuid)
                ?? throw new InvalidOperationException("wakizashis.actions missing");
            var customSelection = CloneQuantumAsset(f, baseSelection, "NRFW/Arsenal/plagueWhip/Actions");
            var specialActions = BuildWhipSelectionActions(f, customSelection.SelectionData,
                new[] { ArsenalCatalog.PlagueSweepActionGuid, ArsenalCatalog.PlagueWhirlActionGuid, ArsenalCatalog.PlagueStrikeActionGuid },
                "plagueWhip.Specials");
            SelectionMapWriter.Set(customSelection.SelectionData, ArmamentActionType.Specials, specialActions, "plagueWhip.Specials", 3);
            SelectionMapWriter.Validate(customSelection.SelectionData, "plagueWhip.actions");

            using var publication = new ArmamentPublication(Write);
            publication.Publish(f, customSelection, selectionGuid);

            var whipColliderRef = EnsurePlagueWhipColliderData(f, templateArm.WeaponCollider, publication);

            var weaponsList = new Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData>();
            weaponsList.Add(new AssetRefWeaponStaticData { Id = whipGuid });

            var serialized = AllocateSerializedArmament(armGuid, selectionGuid, whipColliderRef, weaponsList);
            long seedId = ArsenalCatalog.PlagueWhipRuntimeSelectionSeedId;
            var whipArmament = new RuntimeArmament(f, serialized, templateArm.Parent, ref seedId);

            var ctx = f.Cast<IAssetResolutionContext>();
            int normalCount = whipArmament.GetCombo(ctx, ArmamentActionType.NormalCombos)?.Length ?? 0;
            int specialCount = whipArmament.GetCombo(ctx, ArmamentActionType.Specials)?.Length ?? 0;
            if (normalCount == 0 || specialCount == 0)
                throw new InvalidOperationException("plagueWhip combos empty normal=" + normalCount + " specials=" + specialCount);

            publication.BeforeRow(storage.m_storageRuntimeArmament, armGuid.Value, whipArmament);
            if (storage.Add(whipArmament).Get(f)?.Pointer != whipArmament.Pointer)
                throw new InvalidOperationException("whip armament readback failed");
            AppendRuntimeArmament(f, armamentSystem, whipArmament, whipGuid, publication);
            publication.Commit();

            _ownedWhipArmament = whipArmament;
            _ownedWhipArmamentStorage = storage.Pointer;

            if (whipStatic != null && whipColliderRef.Id.Value != 0)
            {
                ArsenalQdbSnapshot.CaptureWeaponColliderRef(whipStatic);
                whipStatic.WeaponCollider = whipColliderRef;
            }

            Write("plagueWhip ARMAMENT READY item=" + ArsenalCatalog.PlagueWhipItemGuid +
                  " arm=0x" + armGuid.Value.ToString("X") + " collider=0x" + whipColliderRef.Id.Value.ToString("X") +
                  " normal=" + normalCount + " specials=" + specialCount);
            return true;
        }
        catch (Exception e)
        {
            Error("plagueWhip-armament", e);
            return false;
        }
    }

    private static void VerifyRegisteredWhipArmament(ArmamentSystem armSys, Frame f)
    {
        armSys ??= f.ArmamentSystem;
        if (armSys == null) return;
        if (!armSys.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = MakeGuid(ArsenalCatalog.PlagueWhipItemGuid) }, out var armRef) || armRef.IsDefault)
        {
            Write("WARN plagueWhip TryGetArmamentRef missing");
            return;
        }
        var arm = armRef.Get(f);
        var ctx = f.Cast<IAssetResolutionContext>();
        int normal = arm?.GetCombo(ctx, ArmamentActionType.NormalCombos)?.Length ?? 0;
        int specials = arm?.GetCombo(ctx, ArmamentActionType.Specials)?.Length ?? 0;
        int parries = arm?.GetCombo(ctx, ArmamentActionType.Parries)?.Length ?? 0;
        long colliderId = arm?.WeaponCollider.Id.Value ?? 0;
        Write("plagueWhip VERIFIED arm=0x" + (arm?.Id.Value ?? 0).ToString("X") +
              " normal=" + normal + " specials=" + specials +
              " parries=" + parries + " collider=0x" + colliderId.ToString("X"));
    }

    private static Il2CppReferenceArray<ActionAndOverride> BuildWhipSelectionActions(
        Frame f, ArmamentActionSelectionSetNew map, long[] actionGuids, string label)
    {
        var refs = new Il2CppStructArray<AssetRefActionData>(actionGuids.Length);
        for (int i = 0; i < actionGuids.Length; ++i)
        {
            if (Asset<ActionData>(f, actionGuids[i]) == null)
                throw new InvalidOperationException("missing ActionData " + actionGuids[i] + " for " + label);
            refs[i] = new AssetRefActionData { Id = MakeGuid(actionGuids[i]) };
        }
        return SelectionMapWriter.NewActions(map, refs, actionGuids.Length, label);
    }

    private static RuntimeArmament FindRuntimeArmament(Il2CppReferenceArray<RuntimeArmament> armaments, long armamentGuid)
    {
        for (int i = 0; i < armaments.Length; ++i)
        {
            var c = armaments[i];
            if (c != null && c.Id.Value == armamentGuid && c.Parent != null)
                return c;
        }
        return null;
    }

    private static SerializedArmament AllocateSerializedArmament(
        AssetGuid armGuid,
        AssetGuid selectionGuid,
        AssetRefWeaponColliderData weaponCollider,
        Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData> weapons)
    {
        var ptr = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<SerializedArmament>.NativeClassPtr);
        if (ptr == IntPtr.Zero)
            throw new InvalidOperationException("SerializedArmament allocation failed");
        return new SerializedArmament(ptr)
        {
            Data = new AssetRefArmamentData { Id = armGuid },
            Filter = default,
            ActionSelection = new AssetRefArmamentActionSelectionData { Id = selectionGuid },
            WeaponCollider = weaponCollider,
            Weapons = weapons,
            ViewAssets = new Il2CppSystem.Collections.Generic.List<SerializedArmament.ViewAssetData>(),
        };
    }

    private static void AppendRuntimeArmament(
        Frame f, ArmamentSystem armamentSystem, RuntimeArmament armament, AssetGuid weaponGuid, ArmamentPublication publication)
    {
        var existing = armamentSystem.Armaments;
        var grown = new Il2CppReferenceArray<RuntimeArmament>(existing.Length + 1);
        for (int i = 0; i < existing.Length; ++i) grown[i] = existing[i];
        grown[existing.Length] = armament;
        bool rebuild = armamentSystem.m_weaponToArmamentRef?.Count > 0;
        publication.Undo(() =>
        {
            if (armamentSystem.Armaments?.Pointer != grown.Pointer) return;
            armamentSystem.Armaments = existing;
            if (rebuild) armamentSystem.RebuildWeaponToArmamentLookup(f);
        });
        armamentSystem.Armaments = grown;

        if (armamentSystem.m_weaponToArmamentRef?.Count > 0)
        {
            armamentSystem.RebuildWeaponToArmamentLookup(f);
            if (!armamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = weaponGuid }, out var mappedRef) ||
                mappedRef.IsDefault || mappedRef.Get(f)?.Pointer != armament.Pointer)
                throw new InvalidOperationException("TryGetArmamentRef readback failed for " + weaponGuid.Value);
        }
    }

    private static T CloneQuantumAsset<T>(Frame f, T original, string path) where T : AssetObject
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
}
