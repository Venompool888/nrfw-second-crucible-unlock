using System.Runtime.InteropServices;
using Il2CppPhoton.Deterministic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Il2CppSystem
{
    class Object { static int next; public IntPtr Pointer = (IntPtr)Interlocked.Increment(ref next); public T TryCast<T>() where T:class => this as T; }
    struct Nullable<T> where T:struct { public Nullable(T value) {} }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    class Il2CppStructArray<T> { readonly T[] items; public Il2CppStructArray(int n) => items=new T[n]; public T this[int i] { get=>items[i]; set=>items[i]=value; } public int Length=>items.Length; }
    class Il2CppReferenceArray<T>:Il2CppSystem.Object { readonly T[] items; public Il2CppReferenceArray(int n)=>items=new T[n]; public Il2CppReferenceArray(T[] data)=>items=data; public int Length=>items.Length; public T this[int i] {get=>items[i];set=>items[i]=value;} }
}
namespace Il2CppPhoton.Deterministic { struct FP { public long RawValue; } struct FPVector2 { public FP X,Y; } struct FPVector3 { public FP X,Y,Z; } }
namespace Il2CppQuantum
{
    struct AssetGuid { public long Value; }
    class AssetObject:Il2CppSystem.Object { public AssetGuid Guid; }
    class EntityData:AssetObject {} class FarmableGroundData:EntityData { public FP PatchSize; public void OnUpdateEntityInstance(Frame f,FP dt,EntityRef e){} }
    struct EntityRef { public ulong Raw; public bool IsValid=>Raw!=0; }
    struct Ptr { public int Offset; }
    struct AssetRefEntityData { public AssetGuid Id; } struct AssetRefFarmableGroundData { public AssetGuid Id; }
    struct TransformComponent { public FPVector3 RawPosition; public FP Rotation; public FPVector2 GetForward2D()=>default; }
    struct HeroComponent { public bool IsInCombat()=>Fault.Read("combat",false); }
    struct FarmableGroundComponent { public int TilesLength; public Ptr TilesMemory; public FP GrowthRateMultiplier; }
    struct LinkedEntityComponent { public DataRef DataIndex; public long Id; }
    struct InteractableComponent { public bool IsInteractable; public void SyncTriggerPosition(Frame f)=>Fault.Hit("trigger-position"); public void SetTriggerShapeConfig(Frame f, ref PhysicsShapeConfig shape)=>Fault.Hit("shape"); }
    struct PhysicsShapeConfig { public PhysicsColliderType ColliderType; public FPVector3 BoxExtents,Center; } enum PhysicsColliderType { Box }
    enum FarmableTileState { Untilled,Empty,Seed,Harvestable }
    struct FarmableTile { public FarmableTileState State; public AssetRefEntityData CropData; public FP StateTimer,WaterLevel; }
    class FarmableGroundStaticInstanceData:Il2CppSystem.Object { public AssetRefEntityData EntityDataLink; public AssetRefFarmableGroundData Settings; public long InstanceGuid; public string Name; public FPVector3 Position; public FP Rotation; public bool DisableSerialization; public Il2CppStructArray<FPVector2> TileLocationsByIndex; public int ToolDurabilityDamagePerUse; }
    struct DataRef { public int Index; public FarmableGroundStaticInstanceData Get(Frame f)=>f.InstanceDataStorage.m_storageLinkedEntityInstanceData.m_storage[Index-1]; }
    class InstanceDataStorageSystem:Il2CppSystem.Object
    {
        public class Storage<T> { public Dictionary<long,int> m_lookup=new(); public List<T> m_storage=new(); public int Add(long k,T v){int i=m_storage.Count+1;m_lookup.Add(k,i);Fault.Hit("partial-add");m_storage.Add(v);return i;} }
        public Storage<FarmableGroundStaticInstanceData> m_storageLinkedEntityInstanceData=new(); public Storage<EntityData> m_storageEntityData=new(); public Storage<Activity> m_storageRuntimeActivity;
        public DataRef Add(FarmableGroundStaticInstanceData v)=>new(){Index=m_storageLinkedEntityInstanceData.Add(v.InstanceGuid,v)};
        public Activity Resolve(RuntimeActivityId id)=>m_storageRuntimeActivity.m_storage[m_storageRuntimeActivity.m_lookup[id.InternalId]-1];
    }
    static class ComponentTypeId {public static int GetComponentIndex(string s)=>s switch {"HeroComponent"=>1,"TransformComponent"=>2,"LinkedEntityComponent"=>3,"FarmableGroundComponent"=>4,"InteractableComponent"=>5,_=>6};}
    class Game:Il2CppSystem.Object { public bool IsOffline=true; }
    class Resources:Il2CppSystem.Object {public Dictionary<long,AssetObject> Assets=new(); public AssetObject GetAsset(AssetGuid id)=>Assets.GetValueOrDefault(id.Value);}
    class Context {public Resources ResourceManager=new();}
    class Db:Resources {public AssetObject FindAsset(AssetGuid id)=>GetAsset(id);public void DisposeAsset(AssetGuid id)=>Assets.Remove(id.Value);}
    unsafe class Heap {public void* Void(Ptr p)=>null;}
    unsafe class Frame:IDisposable
    {
        public InstanceDataStorageSystem InstanceDataStorage=new(); public Game Game=new(); public int Number; public bool Verified=true,Alive=true; public bool IsVerified=>Fault.Read("verified",Verified);
        public Context Context=new(); public Db DynamicAssetDB=new(); public void AddAsset(AssetObject o,AssetGuid id){o.Guid=id; DynamicAssetDB.Assets.Add(id.Value,o);} public Heap Heap=new();
        public HashSet<ulong> Entities=new(){1,2},Pending=new(); public HashSet<int> Missing=new(); public int Creates,Destroys,Allocations,TransferCalls; public bool Preallocated;
        public Dictionary<(ulong,long),int> Counts=new();public Dictionary<ulong,(long Guid,int Count)> Items=new();
        readonly Dictionary<(ulong,int),IntPtr> comps=new(); public bool Has(EntityRef e,int idx)=>Exists(e)&&!Missing.Contains(idx);
        public void* GetPointer(EntityRef e,int idx){var k=(e.Raw,idx);if(!comps.TryGetValue(k,out var p)){ p=(IntPtr)NativeMemory.AllocZeroed(128);comps[k]=p;}return (void*)p;}
        public void Set(EntityRef e,LinkedEntityComponent c){*(LinkedEntityComponent*)GetPointer(e,3)=c;Fault.Hit("bind");}
        public Ptr HeapAllocateAndClear(int bytes){Fault.Hit("heap");++Allocations;return new Ptr{Offset=1};}
        public bool Exists(EntityRef e)=>Entities.Contains(e.Raw);public void Destroy(EntityRef e){Destroys++;Pending.Add(e.Raw);}
        public void EndDestroy(){Entities.ExceptWith(Pending);Pending.Clear();}
        public void Dispose(){foreach(var p in comps.Values) NativeMemory.Free((void*)p);}
    }
    static class InstantiationAPI { public static unsafe EntityRef Create(Frame f,EntityRef owner,EntityData d,FPVector3 p,FP yaw,Il2CppSystem.Nullable<long> id,bool b,int predicted){var e=new EntityRef{Raw=(ulong)(50+ ++f.Creates)};f.Entities.Add(e.Raw);if(f.Preallocated){var c=(FarmableGroundComponent*)f.GetPointer(e,4);c->TilesMemory.Offset=7;c->TilesLength=9;}return e;} }
    static class EntityRefExtensions {public static bool ExistsAndNotPendingDestruction(EntityRef e,Frame f)=>f.Exists(e)&&!f.Pending.Contains(e.Raw);}
    static class AiUtils { public static bool ExistsAlive(Frame f,EntityRef e)=>f.Alive&&EntityRefExtensions.ExistsAndNotPendingDestruction(e,f); }
    struct RuntimeCharacterReference {} static class RuntimeCharacterDataAPI {public static bool Available=true;public static bool TryGetCharacterRef(Frame f,EntityRef e,out RuntimeCharacterReference c){c=default;return Available;}}
    static class InfiniteDungeonAPI { public static bool IsPlayerInsideCrucibleArea(Frame f,RuntimeCharacterReference r)=>Fault.Read("trial",false);public static bool IsPlayerInActiveRun(Frame f,RuntimeCharacterReference r)=>false; }
    static class SavesAPIReferenceExtensions {public static string GetName(RuntimeCharacterReference c,Frame f)=>"";}
    class RuntimeConfig {} class SimulationConfig {} class SystemSetup { public static Il2CppReferenceArray<SystemBase> CreateSystems(RuntimeConfig a,SimulationConfig b)=>new(0); } class InitializeContentSystem { public void OnInit(Frame f){} } class EndOfFrameSystem { public void Update(Frame f){} } class SystemBase {}
    class HeroItemData:AssetObject {} class ToolItemData:HeroItemData {} struct AssetRefHeroItemData {public AssetGuid Id;} enum ItemRarity{White} enum NewInventoryItemSource{Loot}
    class ConditionCollection {} class VendorTableData:AssetObject {public Il2CppReferenceArray<VendorTableItem> Items; public class VendorTableItem:Il2CppSystem.Object {public PersistentItemInstance Item;public ConditionCollection Conditions;}}
    class RewardVendorTableData:VendorTableData {public AssetRefEntityData[] AdditionalTables;}
    class PersistentItemInstance {public AssetRefHeroItemData ItemData;public int Level;public PersistentStackData Stack;public PersistentDurabilityData Durability;}
    class PersistentStackData {public int Count;} class PersistentDurabilityData {public int Durability;}
    struct RuntimeActivityId {public long InternalId;} class Activity {public EntityRef Shelf;public Activity Get(Frame f)=>this;public EntityRef GetInventoryEntity(Frame f)=>Shelf;}
    static class ItemsAPI { public static EntityRef Create(Frame f,HeroItemData d,int n,ItemRarity r,NewInventoryItemSource s){var e=new EntityRef{Raw=(ulong)(1000+f.Items.Count)};f.Items.Add(e.Raw,(d.Guid.Value,n));f.Entities.Add(e.Raw);return e;} }
    static class InventoryAPI {public static EntityRef GetInventoryEntity(Frame f,EntityRef e)=>e;public static int GetItemMatchingCount(Frame f,EntityRef e,AssetRefHeroItemData id,bool recurse)=>f.Counts.GetValueOrDefault((e.Raw,id.Id.Value));public static void TransferCount(Frame f,EntityRef shelf,EntityRef item,int n,NewInventoryItemSource s,bool a,bool b,bool c){f.TransferCalls++;Fault.Hit("transfer");var k=(shelf.Raw,f.Items[item.Raw].Guid);f.Counts[k]=f.Counts.GetValueOrDefault(k)+n;}public static bool DirectlyAddItemToInventoryOrDropAsBag(Frame f,EntityRef hero,EntityRef item,NewInventoryItemSource s,bool b)=>true;}
}
internal static class Fault
{
    internal static string Site; internal static int Hits; internal static void Hit(string site){if(Site==site){Hits++;throw new InvalidOperationException(site);}} internal static T Read<T>(string site,T value){Hit(site);return value;}
}
