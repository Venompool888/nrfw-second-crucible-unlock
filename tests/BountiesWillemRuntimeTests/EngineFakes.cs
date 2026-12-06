using System.Runtime.InteropServices;
using Il2CppPhoton.Deterministic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays { public class Il2CppReferenceArray<T> { } public class Il2CppStringArray { public Il2CppStringArray(string[] s) { } } }
namespace Il2CppInterop.Runtime
{
    public static class Il2CppClassPointerStore<T> { public static IntPtr NativeClassPtr => (IntPtr)1; }
    public static class IL2CPP
    {
        public static IntPtr il2cpp_class_get_field_from_name(IntPtr _,string n) => (IntPtr)(n == "m_amount" ? 16 : 64);
        public static uint il2cpp_field_get_offset(IntPtr field) => (uint)(field.ToInt32()+2*IntPtr.Size);
    }
}
namespace Il2CppPhoton.Deterministic
{
    public struct FP { public long RawValue; }
    public struct FPVector3 { public FP X,Y,Z; }
}
namespace Il2CppQuantum
{
    public struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; }
    public struct AssetGuid { public long Value; public AssetGuid(long v) => Value=v; }
    public struct AssetRefNpcData { public AssetGuid Id; public AssetRefNpcData(AssetGuid id) => Id=id; }
    public struct AssetRefEnemyWeaponData { public AssetGuid Id; public AssetRefEnemyWeaponData(AssetGuid id) => Id=id; }
    public struct TransformComponent { public FPVector3 RawPosition; public (FP X,FP Y) GetForward2D() => (default,new FP { RawValue=65536 }); }
    public struct HumanoidEnemyComponent { public AssetRefEnemyWeaponData OffHandItem; }
    public struct InteractionControllerDataRef { public int Value; public bool IsDefault => Value==0; }
    public struct NpcAttachmentComponent { public InteractionControllerDataRef InteractionController; }
    public struct AssetRefHouseData { public AssetGuid Id; }
    public struct AssetRefRestedBonusData { public AssetGuid Id; }
    public struct HouseItemComponent { public AssetRefHouseData HouseData; }
    public struct DataRef { public int Value; public bool IsDefault => Value==0; public AssetObject Get(Frame f) => new HouseItemData(); }
    public struct EntityComponent { public DataRef Data; }
    public struct ComponentDataBuffer
    {
        public int Count;
        public EntityRef GetEntityRefByIndex(int i) => i>0 && i<=Count ? new(){Raw=(ulong)(100+i)} : throw new IndexOutOfRangeException();
    }
    public class HealthComponent { }
    public class AssetObject { public T TryCast<T>() where T:AssetObject => this as T; }
    public class NpcData:AssetObject { }
    public class EnemyWeaponData:AssetObject { }
    public class HouseItemData:AssetObject { public int ComfortValue=>1; public int ComfortCategory=>2; }
    public class ComfortConfigData:AssetObject
    {
        public int TotalCategories=>8; public int DuplicateDecayPercent=>70; public int VarietyBonusPercentPerCategory=>5;
        public int VarietyBonusPercentPerUniqueItem=>1; public int TierBonusPercentPerTierLevel=>1; public List<int> Grades=>null;
    }
    public class Assets
    {
        public HashSet<long> Missing = new();
        public AssetObject FindAsset(AssetGuid id) => null;
        public Assets ResourceManager => this;
        public AssetObject GetAsset(AssetGuid id) => Missing.Contains(id.Value) ? null : id.Value switch {
            BountiesWillem.BountiesWillemPolicy.ComfortConfigGuid => new ComfortConfigData(),
            2153780147211191147L or 2994312403203459819L => new EnemyWeaponData(), _ => new NpcData() };
    }
    public class RuntimeConfig { }
    public class SimulationConfig { public SimulationConfig Housing=>this; public AssetRefHouseData ComfortConfig=>default; }
    public class SystemBase { }
    public class SystemSetup { public static Il2CppReferenceArray<SystemBase> CreateSystems(RuntimeConfig r,SimulationConfig s)=>null; }
    public class EndOfFrameSystem { public void Update(Frame f) { } }
    public class GameSaveData { public void StoreEntitySaveData(Frame f,EntityRef e,AssetGuid g) { } }
    public class Game { public bool IsOffline=true; }
    public static class ComponentTypeId
    {
        public static int Attachment=4;
        public static int GetComponentIndex(string name) => name switch { "TransformComponent"=>1,"HealthComponent"=>2,"HumanoidEnemyComponent"=>3,"NpcAttachmentComponent"=>Attachment,"HeroComponent"=>5,"HouseItemComponent"=>6,"EntityComponent"=>7,_=>0 };
    }
    public enum EnemyDifficulty { Normal } public enum NewInventoryItemSource { Loot }
    public unsafe class Frame:IDisposable
    {
        public string BadGetter=""; public bool Verified=true; public Game Mode=new(); public ulong Hero=1;
        public bool IsVerified => BadGetter=="verified" ? throw new Exception("verified getter failed") : Verified;
        public Game Game => BadGetter=="game" ? throw new Exception("game getter failed") : Mode;
        public EntityRef GetPlayerHero(int _) => BadGetter=="hero" ? throw new Exception("hero getter failed") : new(){Raw=Hero};
        public Assets Context {get;}=new(); public Assets DynamicAssetDB=>Context; public SimulationConfig SimulationConfig=>new();
        public HashSet<ulong> Live=new(){1,2,3,101}; public List<ulong> DestroyOrder=new(); public int Spawned, FailSpawnAt, FailAddAt, AddCalls, GoldCalls, Gold, BufferCalls;
        public string GoldMode="", AttachmentMode=""; public bool FailDestroy, BadBuffer;
        public Action<EntityRef> OnAdd;
        private readonly Dictionary<(ulong,int),IntPtr> memory=new();
        public bool Has(EntityRef e,int index) => Live.Contains(e.Raw) && !(index==4 && AttachmentMode=="absent");
        public void* GetPointer(EntityRef e,int index)
        {
            if (index==4 && AttachmentMode=="null") return null;
            if (!memory.TryGetValue((e.Raw,index),out var p))
            {
                memory.Add((e.Raw,index),p=(IntPtr)NativeMemory.AllocZeroed(128));
                if(index==2){ ((long*)p)[2]=65536; ((long*)p)[8]=65536; }
                if(index==4) ((NpcAttachmentComponent*)p)->InteractionController.Value=17;
                if(index==5) ((long*)p)[4]=12;
                if(index==6) ((HouseItemComponent*)p)->HouseData.Id.Value=12;
                if(index==7) ((EntityComponent*)p)->Data.Value=1;
            }
            return (void*)p;
        }
        public void Kill(ulong id) => ((long*)GetPointer(new(){Raw=id},2))[2]=0;
        public ComponentDataBuffer* GetDataBuffer(int index)
        {
            BufferCalls++; if(index!=6 || BadBuffer) throw new Exception("furniture buffer unavailable");
            var p=(ComponentDataBuffer*)GetPointer(new(){Raw=1},8);p->Count=1;return p;
        }
        public void Dispose(){foreach(var p in memory.Values) NativeMemory.Free((void*)p);}
    }
    public static class StreamingAPI { public static EntityRef FindScopeEntityForChunkContainingEntity(Frame f,EntityRef h)=>new(){Raw=3}; }
    public static class IntegrationAPI { public static EntityRef GetRootIntegrationGroup(Frame f)=>new(){Raw=3}; }
    public static class Physics { public static bool TryProjectToFloor(Frame f,FPVector3 p,FP d,out FPVector3 hit){hit=p;return true;} }
    public static class SpawningAPI
    {
        public static EntityRef SpawnEntity(Frame f,AssetRefNpcData npc,FPVector3 p,FP y,EntityRef scope,EnemyDifficulty diff)
        { if(++f.Spawned==f.FailSpawnAt) throw new Exception("second spawn failed"); var e=new EntityRef {Raw=(ulong)(10+f.Spawned)}; f.Live.Add(e.Raw);return e; }
        public static FPVector3 SnapPositionToGround(Frame f,FPVector3 p)=>p;
        public static unsafe void AddDespawnOnCulledComponent(Frame f,EntityRef e)
        { f.OnAdd?.Invoke(e); if(++f.AddCalls==f.FailAddAt) throw new Exception("component add failed"); if(f.AttachmentMode=="changed") ((NpcAttachmentComponent*)f.GetPointer(e,4))->InteractionController.Value=5; }
    }
    public static class EntityRefExtensions
    {
        public static bool Exists(EntityRef e,Frame f)=>f.Live.Contains(e.Raw);
        public static bool ExistsAndNotPendingDestruction(EntityRef e,Frame f)=>Exists(e,f);
        public static void Destroy(EntityRef e,Frame f){ f.DestroyOrder.Add(e.Raw);if(f.FailDestroy)throw new Exception("destroy failed"); f.Live.Remove(e.Raw); }
    }
    public static class InventoryAPI
    {
        public static int AddGold(Frame f,EntityRef e,int amount,NewInventoryItemSource src,bool show)
        {f.GoldCalls++;if(f.GoldMode=="zero")return 0;f.Gold+=amount;if(f.GoldMode=="after-write")throw new Exception("event failed");return amount;}
    }
    public static class HousingAPI { public static bool IsInPlayerHouse(Frame f,EntityRef e)=>true; }
    public static class ComfortAPI
    {
        public class Result { public int BaseScore, CategoryVarietyBonus,ItemVarietyBonus,TierBonus,FinalComfortScore,ItemsPlaced,UniqueItemTypes,CategoriesFilled; }
        public class Grade { public string GradeName;public int MinComfortScore; }
        public static Result CalculateHouseComfort(Frame f,AssetRefHouseData h,ComfortConfigData c)=>new(){ItemsPlaced=1};
        public static Grade GetComfortGrade(Frame f,int score,ComfortConfigData c)=>new();
        public static Grade GetNextComfortGrade(Frame f,int score,ComfortConfigData c)=>null;
    }
}
