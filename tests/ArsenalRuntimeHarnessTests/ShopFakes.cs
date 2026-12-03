using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
namespace Il2CppInterop.Runtime.InteropTypes { internal class Il2CppObjectBase { } }
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    internal class Il2CppReferenceArray<T>
    {
        private readonly T[] values;
        public Il2CppReferenceArray(int n) => values = new T[n];
        public int Length => values.Length;
        public T this[int i] { get => values[i]; set => values[i] = value; }
    }
}
namespace Il2CppQuantum
{
    internal struct AssetRefHeroItemData { public AssetGuid Id; }
    internal struct AssetRefRewardVendorTableData { public AssetGuid Id; }
    internal interface IAssetResolutionContext { }
    internal class FakeAssetResolutionContext : IAssetResolutionContext
    {
        public Dictionary<long, ItemUpgradeTemplateData> Templates = new();
        public bool ThrowOnGet;
    }
    internal class ItemUpgradeTemplateLevelData { }
    internal class ItemUpgradeTemplateData : AssetObject
    {
        public Il2CppReferenceArray<ItemUpgradeTemplateLevelData> UpgradeLevels;
    }
    internal struct AssetRefItemUpgradeTemplateData
    {
        public AssetGuid Id;
        public ItemUpgradeTemplateData Get(IAssetResolutionContext ctx)
        {
            if (ctx is FakeAssetResolutionContext f)
            {
                if (f.ThrowOnGet) throw new Exception("template lookup error");
                return f.Templates.GetValueOrDefault(Id.Value);
            }
            return null;
        }
    }
    internal static class EconomyAPI
    {
        public static FP GetUpgradeIngredientsItemValue(IAssetResolutionContext ctx, HeroItemData item, int level) => default;
    }
    internal class HeroItemData : AssetObject { public AssetRefItemUpgradeTemplateData UpgradeTemplate; }
    internal class PersistentItemInstance { public AssetRefHeroItemData ItemData; public int Level; public PersistentStackData Stack; public PersistentDurabilityData Durability; }
    internal class PersistentStackData { public int Count; }
    internal class PersistentDurabilityData { public int Durability; }
    internal class ConditionCollection
    {
        public Il2CppReferenceArray<Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase> WorldEvents = new(0), Quests = new(0), QuestSteps = new(0), Activities = new(0), Boons = new(0), HasItems = new(0), HasModifiers = new(0), TimesOfDay = new(0);
        public (int Gold, int Other) HasGold => default;
    }
    internal class VendorTableData : AssetObject
    {
        internal class VendorTableItem { public PersistentItemInstance Item; public ConditionCollection Conditions = new(); }
        public Il2CppReferenceArray<VendorTableItem> Items;
    }
    internal class RewardVendorTableData : VendorTableData { public AssetRefRewardVendorTableData[] AdditionalTables; }
    internal struct RuntimeActivityId { public long InternalId; }
    internal struct RuntimeActivityRef { public int Index; public RuntimeActivity Get(Frame f) => f.Storage.m_storageRuntimeActivity.m_storage[Index-1]; }
    internal class RuntimeActivity { public EntityRef Shelf; public EntityRef GetInventoryEntity(Frame f) => Shelf; }
    internal partial class InstanceDataStorageSystem
    {
        public Storage<RuntimeActivity> m_storageRuntimeActivity;
        public RuntimeActivityRef Resolve(RuntimeActivityId id) => new() { Index = m_storageRuntimeActivity.m_lookup[id.InternalId] };
    }
    internal enum ItemRarity { White }
    internal enum NewInventoryItemSource { Loot }
    internal partial class Frame
    {
        public Dictionary<(ulong Shelf, long Item), int> Inventory = new();
        public Dictionary<ulong, long> Created = new(); public long FailTransfer;
    }
    internal static class InventoryAPI
    {
        public static EntityRef GetInventoryEntity(Frame f, EntityRef e) => e;
        public static int GetItemMatchingCount(Frame f, EntityRef shelf, AssetRefHeroItemData id, bool include) => f.Inventory.GetValueOrDefault((shelf.Raw, id.Id.Value));
        public static void TransferCount(Frame f, EntityRef shelf, EntityRef created, int n, NewInventoryItemSource source, bool a, bool b, bool c)
        {
            long id = f.Created[created.Raw];
            if (id == f.FailTransfer) throw new Exception("transfer");
            var key = (shelf.Raw, id);
            f.Inventory[key] = f.Inventory.GetValueOrDefault(key) + n;
        }
    }
    internal static class ItemsAPI
    {
        public static EntityRef Create(Frame f, HeroItemData data, int count, ItemRarity rarity, NewInventoryItemSource source)
        {
            ulong raw = (ulong)(f.Created.Count + 1); f.Created.Add(raw, data.Guid.Value); f.Live.Add(raw); return new() { Raw = raw };
        }
    }
}
