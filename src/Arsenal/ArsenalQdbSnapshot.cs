using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.Timeline;

namespace Arsenal;

/// <summary>
/// Captures vanilla QDB asset state and runtime ArmamentSystem baselines before any mutation
/// so an online room can revert cleanly if an unmodded peer joins mid-session, and re-apply
/// cleanly if the unmodded peer leaves.
/// </summary>
internal static class ArsenalQdbSnapshot
{
    private sealed class VendorTableSnapshot
    {
        public VendorTableData.VendorTableItem[] Items;
    }

    private sealed class HeroItemSnapshot
    {
        public bool ThomasApproved;
        public int DropLevel;
        public FP DropFrequency;
        public GameplayBalanceRegions[] DropRegions;
        public bool CanBeSold;
        public bool CanBeDestroyed;
        public bool CanBeDropped;
        public int BaseItemValue;
    }

    private sealed class PlagueWhipStaticSnapshot
    {
        public WeaponClass Class;
        public WeaponClass BackstabClass;
        public ItemType ItemType;
        public HandType HandType;
        public DamageSchool DamageSchool;
        public DamageVisualType DefaultDamageVisualType;
        public AttributeMask BaseAttributes;
        public bool AllowOffhandSpecials;
    }

    private sealed class HeroRuneSnapshot
    {
        public WeaponClass[] CompatibleClasses;
    }

    private sealed class EnchantmentSnapshot
    {
        public EnchantableItemType ItemType;
        public int DropLevel;
        public FP DropFrequency;
    }

    private sealed class ActionCostSnapshot
    {
        public MultiHeroActionCostHelper Cost;
        public MultiHeroActionCostHelper AdditionalCost;
        public bool HasCostEntry;
        public Il2Cpp.ResourceType CostResource;
        public CostMode CostMode;
        public FP CostAmount;
        public bool HasAddCostEntry;
        public Il2Cpp.ResourceType AddCostResource;
        public CostMode AddCostMode;
        public FP AddCostAmount;
    }

    private sealed class WeaponColliderEntrySnapshot
    {
        public WeaponColliderData.WeaponColliderType ColliderType;
        public FPVector3 Extents;
        public FPVector3 Offset;
        public FPQuaternion RotOffset;
        public WeaponColliderData.WeaponColliderOrigin Origin;
    }

    private sealed class ActionPolishSnapshot
    {
        public (int FrameCount, int RetimingFrames)[] Segments;
        public int? Animation0FrameCount;
        public FP PowerArmour;
        public bool UseProceduralInterrupts;
        public bool UseProceduralRTTMForPlayer;
        public bool UseProceduralAttackSections;
        public bool HasMeleeBlock;
        public bool HasBlock;
        public BlockingItemSizeType BlockingItemSize;
        public FP BlockHalfAngle;
        public bool HasDamageConfig;
        public bool BreaksBlock;
        public bool Parryable;
        public DamageBalanceData Damage;
        public FP TdDuration;
        public FP? TdState0End;
        public AttackSections TdAttackSections;
        public ActionSection2[] Sections;
        public QuantumTimeScaleRegion[] TimeScaleRegions;
        public FPCurveSection[] Curves;
        public CurveKeyValuePair<RootMotionCurveValue>[] RmKeys;
        public QuantumWeaponCollider[] WeaponColliders;
        public ActionSpawnEntityEvent[] SpawnEntityEvents;
        public ActionProjectileEvent[] ProjectileEvents;
    }

    private static readonly Dictionary<long, VendorTableSnapshot> VendorTables = new();
    private static readonly Dictionary<long, HeroItemSnapshot> HeroItems = new();
    private static readonly Dictionary<long, HeroRuneSnapshot> HeroRunes = new();
    private static readonly Dictionary<long, EnchantmentSnapshot> Enchantments = new();
    private static readonly Dictionary<long, AssetRefWeaponColliderData> WeaponColliderRefs = new();
    private static readonly Dictionary<long, WeaponColliderEntrySnapshot[]> ColliderDatas = new();
    private static readonly Dictionary<long, FinisherWeaponConfig.WeaponFinisherPair[]> FinisherConfigs = new();
    private static readonly Dictionary<long, ActionCostSnapshot> ActionCosts = new();
    private static readonly Dictionary<long, ActionPolishSnapshot> ActionPolishes = new();
    private static PlagueWhipStaticSnapshot _whipStaticSnapshot;
    private static long _whipStaticGuid;

    private static bool _balanceWhipAddedToModifiers;
    private static bool _balanceCaptured;

    private static int _originalArmamentsLength = -1;

    internal static void CaptureArmamentBaseline(ArmamentSystem sys)
    {
        if (sys?.Armaments == null)
        {
            return;
        }

        if (_originalArmamentsLength < 0)
        {
            _originalArmamentsLength = sys.Armaments.Length;
        }
    }

    internal static void ResetSessionBaseline()
    {
        _originalArmamentsLength = -1;
    }

    internal static void CaptureVendorTable(VendorTableData table)
    {
        if (table == null) return;
        long guid = table.Guid.Value;
        if (guid == 0L || VendorTables.ContainsKey(guid)) return;

        var src = table.Items;
        var copy = src != null ? new VendorTableData.VendorTableItem[src.Length] : Array.Empty<VendorTableData.VendorTableItem>();
        for (int i = 0; i < copy.Length; ++i)
        {
            copy[i] = src[i];
        }

        VendorTables[guid] = new VendorTableSnapshot { Items = copy };
    }

    internal static void CaptureHeroItem(HeroItemData item)
    {
        if (item == null) return;
        long guid = item.Guid.Value;
        if (guid == 0L || HeroItems.ContainsKey(guid)) return;

        GameplayBalanceRegions[] regions = Array.Empty<GameplayBalanceRegions>();
        if (item.DropRegion != null && item.DropRegion.Count > 0)
        {
            regions = new GameplayBalanceRegions[item.DropRegion.Count];
            for (int i = 0; i < regions.Length; ++i)
            {
                regions[i] = item.DropRegion[i];
            }
        }

        HeroItems[guid] = new HeroItemSnapshot
        {
            ThomasApproved = item.ThomasApproved,
            DropLevel = item.DropLevel,
            DropFrequency = item.DropFrequency,
            DropRegions = regions,
            CanBeSold = item.CanBeSold,
            CanBeDestroyed = item.CanBeDestroyed,
            CanBeDropped = item.CanBeDropped,
            BaseItemValue = item.BaseItemValue,
        };
    }

    internal static void CapturePlagueWhipStaticData(WeaponStaticData ws)
    {
        if (ws == null) return;
        CaptureHeroItem(ws);
        CaptureWeaponColliderRef(ws);
        long guid = ws.Guid.Value;
        if (guid == 0L || _whipStaticSnapshot != null) return;

        _whipStaticGuid = guid;
        _whipStaticSnapshot = new PlagueWhipStaticSnapshot
        {
            Class = ws.Class,
            BackstabClass = ws.BackstabClass,
            ItemType = ws.ItemType,
            HandType = ws.HandType,
            DamageSchool = ws.DamageSchool,
            DefaultDamageVisualType = ws.DefaultDamageVisualType,
            BaseAttributes = ws.BaseAttributes,
            AllowOffhandSpecials = ws.AllowOffhandSpecials,
        };
    }

    internal static void CaptureHeroRune(HeroRuneData rune)
    {
        if (rune == null) return;
        long guid = rune.Guid.Value;
        if (guid == 0L || HeroRunes.ContainsKey(guid)) return;

        var src = rune.CompatibleClasses;
        var copy = src != null ? new WeaponClass[src.Length] : Array.Empty<WeaponClass>();
        for (int i = 0; i < copy.Length; ++i)
        {
            copy[i] = src[i];
        }

        HeroRunes[guid] = new HeroRuneSnapshot { CompatibleClasses = copy };
    }

    internal static void CaptureEnchantment(EnchantmentData ench)
    {
        if (ench == null) return;
        long guid = ench.Guid.Value;
        if (guid == 0L || Enchantments.ContainsKey(guid)) return;

        Enchantments[guid] = new EnchantmentSnapshot
        {
            ItemType = ench.ItemType,
            DropLevel = ench.DropLevel,
            DropFrequency = ench.DropFrequency,
        };
    }

    internal static void CaptureWeaponColliderRef(WeaponStaticData ws)
    {
        if (ws == null) return;
        long guid = ws.Guid.Value;
        if (guid == 0L || WeaponColliderRefs.ContainsKey(guid)) return;

        WeaponColliderRefs[guid] = ws.WeaponCollider;
    }

    /// <summary>
    /// Restores any static WeaponStaticData.WeaponCollider that still holds a dynamic-namespace GUID
    /// (&lt; 0) missing from this session's DynamicAssetDB (e.g. Plague Whip's dynamic collider after
    /// returning to main menu and starting a new simulation), before ValidateAssets runs.
    /// </summary>
    internal static int RestoreDanglingDynamicWeaponColliders(Frame f)
    {
        if (f == null || WeaponColliderRefs.Count == 0) return 0;
        int restored = 0;
        var dyn = f.DynamicAssetDB;
        foreach (var kvp in WeaponColliderRefs)
        {
            var ws = ResolveAsset<WeaponStaticData>(f, kvp.Key);
            if (ws == null) continue;
            var current = ws.WeaponCollider;
            if (current.Id.Value < 0 && dyn?.FindAsset(current.Id) == null)
            {
                ws.WeaponCollider = kvp.Value;
                ++restored;
            }
        }
        return restored;
    }

    internal static void CaptureWeaponColliderData(WeaponColliderData data)
    {
        if (data == null || data.Colliders == null) return;
        long guid = data.Guid.Value;
        if (guid == 0L || ColliderDatas.ContainsKey(guid)) return;

        var arr = new WeaponColliderEntrySnapshot[data.Colliders.Length];
        for (int i = 0; i < arr.Length; ++i)
        {
            var c = data.Colliders[i];
            arr[i] = c == null
                ? null
                : new WeaponColliderEntrySnapshot
                {
                    ColliderType = c.ColliderType,
                    Extents = c.Extents,
                    Offset = c.Offset,
                    RotOffset = c.RotOffset,
                    Origin = c.Origin,
                };
        }

        ColliderDatas[guid] = arr;
    }

    internal static void CaptureFinisherConfig(FinisherWeaponConfig cfg)
    {
        if (cfg == null) return;
        long guid = cfg.Guid.Value;
        if (guid == 0L || FinisherConfigs.ContainsKey(guid)) return;

        var src = cfg.FinisherPairs;
        var copy = src != null ? new FinisherWeaponConfig.WeaponFinisherPair[src.Length] : Array.Empty<FinisherWeaponConfig.WeaponFinisherPair>();
        for (int i = 0; i < copy.Length; ++i)
        {
            copy[i] = src[i];
        }

        FinisherConfigs[guid] = copy;
    }

    internal static void CaptureActionFocusCost(ActionData action)
    {
        if (action == null) return;
        long guid = action.Guid.Value;
        if (guid == 0L || ActionCosts.ContainsKey(guid)) return;

        var snap = new ActionCostSnapshot
        {
            Cost = action.Cost,
            AdditionalCost = action.AdditionalCost,
        };
        var costs = action.Cost?.Costs;
        if (costs != null && costs.Length > 0 && costs[0]?.Entries != null && costs[0].Entries.Count > 0)
        {
            snap.HasCostEntry = true;
            snap.CostResource = costs[0].Resource;
            snap.CostMode = costs[0].Entries[0].Mode;
            snap.CostAmount = costs[0].Entries[0].Amount;
        }
        var addCosts = action.AdditionalCost?.Costs;
        if (addCosts != null && addCosts.Length > 0 && addCosts[0]?.Entries != null && addCosts[0].Entries.Count > 0)
        {
            snap.HasAddCostEntry = true;
            snap.AddCostResource = addCosts[0].Resource;
            snap.AddCostMode = addCosts[0].Entries[0].Mode;
            snap.AddCostAmount = addCosts[0].Entries[0].Amount;
        }

        ActionCosts[guid] = snap;
    }

    internal static void CaptureActionForPolish(ActionData action)
    {
        if (action == null) return;
        CaptureActionFocusCost(action);

        long guid = action.Guid.Value;
        if (guid == 0L || ActionPolishes.ContainsKey(guid)) return;

        var snap = new ActionPolishSnapshot
        {
            PowerArmour = action.PowerArmour,
            UseProceduralInterrupts = action.UseProceduralInterrupts,
            UseProceduralRTTMForPlayer = action.UseProceduralRTTMForPlayer,
            UseProceduralAttackSections = action.UseProceduralAttackSections,
        };

        if (action.Segments != null)
        {
            snap.Segments = new (int, int)[action.Segments.Count];
            for (int i = 0; i < action.Segments.Count; ++i)
            {
                var seg = action.Segments[i];
                snap.Segments[i] = seg != null ? (seg.FrameCount, seg.RetimingFrames) : (0, 0);
            }
        }
        else
        {
            snap.Segments = Array.Empty<(int, int)>();
        }

        if (action.Animations != null && action.Animations.Count > 0 && action.Animations[0] != null)
        {
            snap.Animation0FrameCount = action.Animations[0].FrameCount;
        }

        var melee = action.TryCast<MeleeAttackDataBase>();
        if (melee != null)
        {
            snap.HasMeleeBlock = true;
            snap.HasBlock = melee.HasBlock;
            snap.BlockingItemSize = melee.BlockingItemSize;
            snap.BlockHalfAngle = melee.BlockHalfAngle;
        }

        var dc = action.DamageConfig;
        if (dc != null)
        {
            snap.HasDamageConfig = true;
            snap.BreaksBlock = dc.BreaksBlock;
            snap.Parryable = dc.Parryable;
            snap.Damage = dc.Damage;
        }

        var td = action.TimelineData;
        if (td != null)
        {
            snap.TdDuration = td.Duration;
            if (td.StateInfos != null && td.StateInfos.Length > 0 && td.StateInfos[0] != null)
            {
                snap.TdState0End = td.StateInfos[0].End;
            }
            snap.TdAttackSections = td.AttackSections;
            snap.Sections = CopyList(td.Sections);
            snap.TimeScaleRegions = CopyList(td.TimeScaleRegions);
            snap.Curves = CopyList(td.Curves);
            if (td.RmCurve?.Keys != null)
            {
                var keys = td.RmCurve.Keys;
                snap.RmKeys = new CurveKeyValuePair<RootMotionCurveValue>[keys.Length];
                for (int i = 0; i < keys.Length; ++i)
                {
                    snap.RmKeys[i] = keys[i];
                }
            }
            snap.WeaponColliders = CopyList(td.WeaponColliders);
            snap.SpawnEntityEvents = CopyList(td.SpawnEntityEvents);
            snap.ProjectileEvents = CopyList(td.ProjectileEvents);
        }

        ActionPolishes[guid] = snap;
    }

    internal static void RecordBalanceWhipFallbackAdded(bool addedToModifiers)
    {
        if (_balanceCaptured) return;
        _balanceCaptured = true;
        _balanceWhipAddedToModifiers = addedToModifiers;
    }

    internal static int RevertAll(Frame f)
    {
        if (f == null) return 0;
        int reverted = 0;

        foreach (var kvp in VendorTables)
        {
            var table = ResolveAsset<VendorTableData>(f, kvp.Key);
            if (table == null) continue;
            if (table.Items == null && kvp.Value.Items.Length == 0) continue;
            var arr = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kvp.Value.Items.Length);
            for (int i = 0; i < kvp.Value.Items.Length; ++i)
            {
                arr[i] = kvp.Value.Items[i];
            }
            table.Items = arr;
            ++reverted;
        }

        foreach (var kvp in HeroItems)
        {
            var item = ResolveAsset<HeroItemData>(f, kvp.Key);
            if (item == null) continue;
            item.ThomasApproved = kvp.Value.ThomasApproved;
            item.DropLevel = kvp.Value.DropLevel;
            item.DropFrequency = kvp.Value.DropFrequency;
            if (item.DropRegion != null)
            {
                item.DropRegion.Clear();
                foreach (var r in kvp.Value.DropRegions)
                {
                    item.DropRegion.Add(r);
                }
            }
            item.CanBeSold = kvp.Value.CanBeSold;
            item.CanBeDestroyed = kvp.Value.CanBeDestroyed;
            item.CanBeDropped = kvp.Value.CanBeDropped;
            item.BaseItemValue = kvp.Value.BaseItemValue;
            ++reverted;
        }

        if (_whipStaticSnapshot != null && _whipStaticGuid != 0L)
        {
            var whipWs = ResolveAsset<WeaponStaticData>(f, _whipStaticGuid);
            if (whipWs != null)
            {
                whipWs.Class = _whipStaticSnapshot.Class;
                whipWs.BackstabClass = _whipStaticSnapshot.BackstabClass;
                whipWs.ItemType = _whipStaticSnapshot.ItemType;
                whipWs.HandType = _whipStaticSnapshot.HandType;
                whipWs.DamageSchool = _whipStaticSnapshot.DamageSchool;
                whipWs.DefaultDamageVisualType = _whipStaticSnapshot.DefaultDamageVisualType;
                whipWs.BaseAttributes = _whipStaticSnapshot.BaseAttributes;
                whipWs.AllowOffhandSpecials = _whipStaticSnapshot.AllowOffhandSpecials;
                ++reverted;
            }
        }

        foreach (var kvp in HeroRunes)
        {
            var rune = ResolveAsset<HeroRuneData>(f, kvp.Key);
            if (rune == null) continue;
            var arr = new Il2CppStructArray<WeaponClass>(kvp.Value.CompatibleClasses.Length);
            for (int i = 0; i < kvp.Value.CompatibleClasses.Length; ++i)
            {
                arr[i] = kvp.Value.CompatibleClasses[i];
            }
            rune.CompatibleClasses = arr;
            var storage = f.InstanceDataStorage;
            if (storage?.m_storageRuneData?.m_lookup?.ContainsKey(kvp.Key) == true)
            {
                var runtimeRune = storage.Resolve(new RuneDataId { InternalId = kvp.Key }).Get(f);
                if (runtimeRune != null)
                {
                    runtimeRune.CompatibleClasses = arr;
                }
            }
            ++reverted;
        }

        foreach (var kvp in Enchantments)
        {
            var ench = ResolveAsset<EnchantmentData>(f, kvp.Key);
            if (ench == null) continue;
            ench.ItemType = kvp.Value.ItemType;
            ench.DropLevel = kvp.Value.DropLevel;
            ench.DropFrequency = kvp.Value.DropFrequency;
            ++reverted;
        }

        foreach (var kvp in WeaponColliderRefs)
        {
            var ws = ResolveAsset<WeaponStaticData>(f, kvp.Key);
            if (ws == null) continue;
            ws.WeaponCollider = kvp.Value;
            ++reverted;
        }

        foreach (var kvp in ColliderDatas)
        {
            var data = ResolveAsset<WeaponColliderData>(f, kvp.Key);
            if (data?.Colliders == null) continue;
            int count = Math.Min(data.Colliders.Length, kvp.Value.Length);
            for (int i = 0; i < count; ++i)
            {
                var c = data.Colliders[i];
                var s = kvp.Value[i];
                if (c == null || s == null) continue;
                c.ColliderType = s.ColliderType;
                c.Extents = s.Extents;
                c.Offset = s.Offset;
                c.RotOffset = s.RotOffset;
                c.Origin = s.Origin;
            }
            ++reverted;
        }

        foreach (var kvp in FinisherConfigs)
        {
            var cfg = ResolveAsset<FinisherWeaponConfig>(f, kvp.Key);
            if (cfg == null) continue;
            var arr = new Il2CppReferenceArray<FinisherWeaponConfig.WeaponFinisherPair>(kvp.Value.Length);
            for (int i = 0; i < kvp.Value.Length; ++i)
            {
                arr[i] = kvp.Value[i];
            }
            cfg.FinisherPairs = arr;
            ++reverted;
        }

        foreach (var kvp in ActionPolishes)
        {
            var action = ResolveAsset<ActionData>(f, kvp.Key);
            if (action == null) continue;
            RestoreActionPolish(action, kvp.Value);
            ++reverted;
        }

        foreach (var kvp in ActionCosts)
        {
            var action = ResolveAsset<ActionData>(f, kvp.Key);
            if (action == null) continue;
            action.Cost = kvp.Value.Cost;
            action.AdditionalCost = kvp.Value.AdditionalCost;
            if (kvp.Value.HasCostEntry)
            {
                var costs = action.Cost?.Costs;
                if (costs != null && costs.Length > 0 && costs[0]?.Entries != null && costs[0].Entries.Count > 0)
                {
                    costs[0].Resource = kvp.Value.CostResource;
                    var entry = costs[0].Entries[0];
                    entry.Mode = kvp.Value.CostMode;
                    entry.Amount = kvp.Value.CostAmount;
                    costs[0].Entries[0] = entry;
                }
            }
            if (kvp.Value.HasAddCostEntry)
            {
                var addCosts = action.AdditionalCost?.Costs;
                if (addCosts != null && addCosts.Length > 0 && addCosts[0]?.Entries != null && addCosts[0].Entries.Count > 0)
                {
                    addCosts[0].Resource = kvp.Value.AddCostResource;
                    var entry = addCosts[0].Entries[0];
                    entry.Mode = kvp.Value.AddCostMode;
                    entry.Amount = kvp.Value.AddCostAmount;
                    addCosts[0].Entries[0] = entry;
                }
            }
            ++reverted;
        }

        RevertBalanceWhipFallback(f, ref reverted);
        RevertArmamentRegistration(f, ref reverted);

        return reverted;
    }

    internal static void RevertArmamentRegistration(Frame f, ref int reverted)
    {
        if (f == null || _originalArmamentsLength < 0) return;
        try
        {
            var sys = f.ArmamentSystem;
            if (sys == null || sys.Armaments == null) return;
            if (sys.Armaments.Length > _originalArmamentsLength)
            {
                var trimmed = new Il2CppReferenceArray<RuntimeArmament>(_originalArmamentsLength);
                for (int i = 0; i < _originalArmamentsLength; ++i)
                {
                    trimmed[i] = sys.Armaments[i];
                }
                sys.Armaments = trimmed;
                sys.RebuildWeaponToArmamentLookup(f);
                ++reverted;
            }
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("QdbSnapshot.RevertArmamentRegistration", ex);
        }
    }

    private static void RevertBalanceWhipFallback(Frame f, ref int reverted)
    {
        if (!_balanceCaptured || !_balanceWhipAddedToModifiers)
        {
            return;
        }

        try
        {
            var bal = ResolveAsset<BalanceConfigData>(f, ArsenalCatalog.BalanceConfigGuid);
            var modifiers = bal?.Weapon.CoreStatModifiers;
            if (modifiers == null) return;
            var whipType = (WeaponType)ArsenalCatalog.WeaponTypeWhip;
            if (modifiers.Remove(whipType))
            {
                ++reverted;
            }
            _balanceCaptured = false;
            _balanceWhipAddedToModifiers = false;
        }
        catch (Exception ex)
        {
            ArsenalErrors.Error("QdbSnapshot.RevertBalanceWhipFallback", ex);
        }
    }

    private static void RestoreActionPolish(ActionData action, ActionPolishSnapshot s)
    {
        if (action.Segments != null)
        {
            int count = Math.Min(action.Segments.Count, s.Segments.Length);
            for (int i = 0; i < count; ++i)
            {
                var seg = action.Segments[i];
                if (seg == null) continue;
                seg.FrameCount = s.Segments[i].FrameCount;
                seg.RetimingFrames = s.Segments[i].RetimingFrames;
            }
        }

        if (s.Animation0FrameCount.HasValue && action.Animations != null && action.Animations.Count > 0 && action.Animations[0] != null)
        {
            action.Animations[0].FrameCount = s.Animation0FrameCount.Value;
        }

        action.PowerArmour = s.PowerArmour;
        action.UseProceduralInterrupts = s.UseProceduralInterrupts;
        action.UseProceduralRTTMForPlayer = s.UseProceduralRTTMForPlayer;
        action.UseProceduralAttackSections = s.UseProceduralAttackSections;

        if (s.HasMeleeBlock)
        {
            var melee = action.TryCast<MeleeAttackDataBase>();
            if (melee != null)
            {
                melee.HasBlock = s.HasBlock;
                melee.BlockingItemSize = s.BlockingItemSize;
                melee.BlockHalfAngle = s.BlockHalfAngle;
            }
        }

        if (s.HasDamageConfig && action.DamageConfig != null)
        {
            action.DamageConfig.BreaksBlock = s.BreaksBlock;
            action.DamageConfig.Parryable = s.Parryable;
            action.DamageConfig.Damage = s.Damage;
        }

        var td = action.TimelineData;
        if (td == null) return;

        td.Duration = s.TdDuration;
        if (s.TdState0End.HasValue && td.StateInfos != null && td.StateInfos.Length > 0 && td.StateInfos[0] != null)
        {
            td.StateInfos[0].End = s.TdState0End.Value;
        }
        td.AttackSections = s.TdAttackSections;
        RestoreList(td.Sections, s.Sections);
        RestoreList(td.TimeScaleRegions, s.TimeScaleRegions);
        RestoreList(td.Curves, s.Curves);
        if (td.RmCurve != null && s.RmKeys != null)
        {
            var arr = new Il2CppReferenceArray<CurveKeyValuePair<RootMotionCurveValue>>(s.RmKeys.Length);
            for (int i = 0; i < s.RmKeys.Length; ++i)
            {
                arr[i] = s.RmKeys[i];
            }
            td.RmCurve.Keys = arr;
        }
        RestoreList(td.WeaponColliders, s.WeaponColliders);
        RestoreList(td.SpawnEntityEvents, s.SpawnEntityEvents);
        RestoreList(td.ProjectileEvents, s.ProjectileEvents);
    }

    private static T[] CopyList<T>(Il2CppSystem.Collections.Generic.List<T> list)
    {
        if (list == null) return null;
        var copy = new T[list.Count];
        for (int i = 0; i < copy.Length; ++i)
        {
            copy[i] = list[i];
        }
        return copy;
    }

    private static void RestoreList<T>(Il2CppSystem.Collections.Generic.List<T> list, T[] saved)
    {
        if (list == null || saved == null) return;
        list.Clear();
        for (int i = 0; i < saved.Length; ++i)
        {
            list.Add(saved[i]);
        }
    }

    private static T ResolveAsset<T>(Frame f, long guid) where T : AssetObject =>
        f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();
}
