using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
namespace HarmonyLib
{
    class Harmony {public string Id;public Harmony(string id){Id=id;}public void UnpatchSelf(){} }
}
namespace Il2CppSystem.Collections.Generic {class List<T>:System.Collections.Generic.List<T>{} }
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    class Il2CppStructArray<T>
    {
        readonly T[] items;public int Length=>items.Length;
        public Il2CppStructArray(int size){items=new T[size];}
        public T this[int i]{get=>items[i];set=>items[i]=value;}
    }
}
namespace Il2CppQuantum
{
    enum InfiniteDungeonPlaylistType {Roguelite=1,BossRush=2,Horde=3}
    enum InfiniteDungeonFloorType {Arena=2,Boss=3,Reward=4}
    struct AssetRefNuggetData {public AssetGuid Id;}
    struct AssetRefInfiniteDungeonFloorData {public AssetGuid Id;}
    struct AssetRefWorldSpawnPointData {public AssetGuid Id;}
    struct IntVector2 {public int X,Y;}
    class InfiniteDungeonFloorData:AssetObject{}
    class NuggetData:AssetObject{}
    class WorldSpawnPointData:AssetObject{}
    class InfiniteDungeonPlaylistEntry
    {
        public bool RandomizedFromType;public InfiniteDungeonFloorType FloorType;
        public AssetRefInfiniteDungeonFloorData SpecificFloor;public Il2CppStructArray<AssetRefNuggetData> Nuggets;
    }
    class InfiniteDungeonPlaylist:AssetObject
    {
        public Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry> Entries=new();
        public InfiniteDungeonPlaylistType PlaylistType;public AssetRefWorldSpawnPointData SpawnPoint;
        public bool DisableLootDrops,DisableHealingItemsUsage,DisableExperienceGain;
        public IntVector2 RespiteRoomRange;public long LootDropModifierRaw;public int BoonsPerShop;
        public Dictionary<string,int> ExtraLootSettings=new();
        public InfiniteDungeonPlaylist Copy()
        {
            var c=new InfiniteDungeonPlaylist{Guid=Guid,Path=Path,PlaylistType=PlaylistType,SpawnPoint=SpawnPoint,
                DisableLootDrops=DisableLootDrops,DisableHealingItemsUsage=DisableHealingItemsUsage,DisableExperienceGain=DisableExperienceGain,
                RespiteRoomRange=RespiteRoomRange,LootDropModifierRaw=LootDropModifierRaw,BoonsPerShop=BoonsPerShop,
                ExtraLootSettings=new Dictionary<string,int>(ExtraLootSettings)};
            foreach(var e in Entries)
            {
                var n=e.Nuggets==null?null:new Il2CppStructArray<AssetRefNuggetData>(e.Nuggets.Length);
                if(n!=null)for(int i=0;i<n.Length;i++)n[i]=e.Nuggets[i];
                c.Entries.Add(new InfiniteDungeonPlaylistEntry{RandomizedFromType=e.RandomizedFromType,FloorType=e.FloorType,SpecificFloor=e.SpecificFloor,Nuggets=n});
            }
            return c;
        }
    }
    class FakeDynamicDB
    {
        public readonly Dictionary<long,AssetObject> Assets=new();
        public AssetObject FindAsset(AssetGuid guid)=>Assets.TryGetValue(guid.Value,out var a)?a:null;
    }
    class FakeResourceManager : Il2CppObjectBase
    {
        public readonly Dictionary<long,AssetObject> Assets=new();
        public Dictionary<long,AssetObject> StaticDependencies;
        public AssetObject GetAsset(AssetGuid id)=>Assets.TryGetValue(id.Value,out var a)?a:StaticDependencies?.GetValueOrDefault(id.Value);
    }
    class FakeSerializer
    {
        // Original = the second-trial template that was cloned. Template faults apply
        // only to that clone; self-test faults apply only to other (private) assets.
        public InfiniteDungeonPlaylist Original;public bool Fail,ReturnOriginal,WrongCount,WrongReward;
        public bool DropPath,DropSpawnPoint,FailSelfTest;
        public int Writes,Reads;
        public readonly List<AssetObject> Written=new();
        public static bool IsTemplate(AssetObject a)=>a is InfiniteDungeonPlaylist p&&p.Guid.Value==CrucibleUnlock.ThirdTrialPolicy.TemplatePlaylistGuid;
        // Models the asset serializer / DynamicAssetDB.Deserialize: equal content, new identity.
        public static AssetObject CopyOf(AssetObject source)
        {
            switch(source)
            {
                case InfiniteDungeonPlaylist p:return p.Copy();
                case NpcData n:{var c=n.CloneWithNewIdentity<NpcData>();c.Export=n.Export.Copy();return c;}
                case HumanoidEnemyAiControllerData h:{var c=h.CloneWithNewIdentity<HumanoidEnemyAiControllerData>();c.Weapon=new(){Id=h.Weapon.Id};c.OffHandItem=new(){Id=h.OffHandItem.Id};return c;}
                default:return source.CloneWithNewIdentity<AssetObject>();
            }
        }
    }
    class FakeContext {public FakeResourceManager ResourceManager=new();public FakeSerializer AssetSerializer=new();}
    static class IAssetSerializerExtensions
    {
        public static byte[] AssetToByteArray(FakeSerializer serializer,AssetObject original)
        {
            serializer.Writes++;if(serializer.Fail)throw new InvalidOperationException("serializer write failure");
            serializer.Written.Add(original);
            if(FakeSerializer.IsTemplate(original))serializer.Original=(InfiniteDungeonPlaylist)original;
            return BitConverter.GetBytes(serializer.Written.Count-1);
        }
        public static AssetObject[] AssetsFromByteArray(FakeSerializer serializer,byte[] data)
        {
            serializer.Reads++;if(serializer.Fail)throw new InvalidOperationException("serializer read failure");
            var source=serializer.Written[BitConverter.ToInt32(data,0)];
            if(FakeSerializer.IsTemplate(source))
            {
                var copy=serializer.ReturnOriginal?(InfiniteDungeonPlaylist)source:((InfiniteDungeonPlaylist)source).Copy();
                if(serializer.WrongCount)copy.Entries.RemoveAt(0);
                if(serializer.WrongReward)copy.Entries[^1].FloorType=InfiniteDungeonFloorType.Boss;
                return new AssetObject[]{copy};
            }
            if(serializer.FailSelfTest)throw new InvalidOperationException("self-test serializer failure");
            var other=FakeSerializer.CopyOf(source);
            if(serializer.DropPath)other.Path=null;
            if(serializer.DropSpawnPoint&&other is InfiniteDungeonPlaylist lost)lost.SpawnPoint=default;
            return new AssetObject[]{other};
        }
    }
    struct NpcDataId {public long InternalId;}
    struct RuntimeNpcAttachmentsId {public long InternalId;}
    partial class InstanceDataStorageSystem
    {
        public readonly List<string> Events=new();
        public RuntimeRef<NpcData> Resolve(NpcDataId id)=>m_storageNpcData.m_lookup.TryGetValue(id.InternalId,out int i)?new RuntimeRef<NpcData>{Guid=id.InternalId,Index=i}:new();
        public RuntimeRef<RuntimeNpcAttachments> Resolve(RuntimeNpcAttachmentsId id)=>m_storageRuntimeNpcAttachments.m_lookup.TryGetValue(id.InternalId,out int i)?new RuntimeRef<RuntimeNpcAttachments>{Guid=id.InternalId,Index=i}:new();
    }
    partial class Frame
    {
        public Frame(){Context.ResourceManager.StaticDependencies=Assets;}
        public readonly FakeDynamicDB DynamicAssetDB=new();public readonly FakeContext Context=new();
        public long SourcePlaylist;public bool FailPlaylistAdd,FailPlaylistAfterAdd,WrongPlaylistReadback,DifferentPointerReadback;
        public int PlaylistAdds,FourthPlaylistAdds,PrivateAssetsPrepared;
        public int OfficialContentExports,OfficialPooledExports;
        // Deterministic frame identity values (T-043 memo key); never object identity.
        public int Number;public bool IsVerified;
        public void AddAsset(AssetObject value,AssetGuid guid)
        {
            bool third=guid.Value==CrucibleUnlock.ThirdTrialPolicy.PlaylistGuid;
            if(third&&(InstanceDataStorage.m_storageRuntimeNpcAttachments.m_storage.Count!=14||InstanceDataStorage.m_storageTree.m_storage.Count!=14))
                throw new InvalidOperationException("playlist before complete storage");
            InstanceDataStorage.Events.Add(third?"playlist":"fourth-playlist");
            if(FailPlaylistAdd)throw new InvalidOperationException("playlist Add failure");
            if(DynamicAssetDB.Assets.ContainsKey(guid.Value))throw new InvalidOperationException("dynamic DB duplicate");
            value.Guid=guid;DynamicAssetDB.Assets.Add(guid.Value,value);Assets[guid.Value]=value;
            if(third)PlaylistAdds++;else FourthPlaylistAdds++;
            if(WrongPlaylistReadback)((InfiniteDungeonPlaylist)value).Path="wrong-readback";
            if(DifferentPointerReadback)DynamicAssetDB.Assets[guid.Value]=((InfiniteDungeonPlaylist)value).Copy();
            if(FailPlaylistAfterAdd)throw new InvalidOperationException("playlist Add after insertion failure");
        }
    }
    class StartOfFrameSystem {public void OnInit(Frame frame){frame.InstanceDataStorage.Events.Add("official-start");} }
    class InitializeContentSystem
    {
        public void OnInit(Frame frame)
        {
            frame.InstanceDataStorage.Events.Add("official-content-begin");
            // Native ExportRandomAssets Add is deliberately NON-idempotent, even
            // if the exact same static Team object was already added by a mod.
            foreach(var team in frame.Assets.Values.OfType<TeamData>())frame.InstanceDataStorage.Add(team);
            frame.OfficialContentExports++;
            // Represents further unrelated official/pooled content exports that
            // must remain reachable after Team export succeeds.
            frame.InstanceDataStorage.Add(new NpcSpawnerData{Guid=new(){Value=883344455566L}});
            frame.OfficialPooledExports++;
            frame.InstanceDataStorage.Events.Add("official-content-complete");
        }
    }
    class InfiniteDungeonRoguelitePlaylistRuleDirector {public void UpdateActiveRun(Frame frame){} }
    static class InfiniteDungeonAPI {public static AssetRefInfiniteDungeonFloorData GetSourcePlaylist(Frame f)=>new(){Id=new(){Value=f.SourcePlaylist}};}
}
namespace CrucibleUnlock
{
    static partial class TrialRepairLog
    {
        internal sealed record Hook(Type TargetType,string Method,Type PatchType,string Prefix,string Postfix);
        internal static readonly List<Hook> Hooks=new();
        internal static void Patch(HarmonyLib.Harmony owner,Type type,string name,Type[] args,Type patchType,string prefix=null,string postfix=null)
        {
            if(type.GetMethod(name,args)==null)throw new MissingMethodException(name);
            Hooks.Add(new Hook(type,name,patchType,prefix,postfix));
        }
        internal static void Dispatch(Type type,string method,Frame frame,Action original)
        {
            original();
            foreach(var hook in Hooks.Where(h=>h.TargetType==type&&h.Method==method&&h.Postfix!=null))
                hook.PatchType.GetMethod(hook.Postfix,System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{frame});
        }
    }
    static class EnemyRestorationRuntime
    {
        public static EnemyRestorationCatalog Catalog;
        public static bool CurrentViewsReady;
        public static Action<Frame> Prepare;
        public static FakeResourceManager CurrentManager;
        public static readonly Dictionary<IntPtr,IntPtr[]> Published = new();
        public static bool FailPublish;
        public static int Publications;
        public static void PublishSimulationViews(Frame frame, bool requireStorage = false)
        {
            if(!requireStorage)throw new InvalidOperationException("Third publisher must check storage");
            if(FailPublish)throw new InvalidOperationException("injected publisher failure");
            if(!frame.DynamicAssetDB.Assets.ContainsKey(ThirdTrialPolicy.PlaylistGuid) ||
                frame.InstanceDataStorage.m_storageRuntimeNpcAttachments.m_storage.Count!=14 || frame.InstanceDataStorage.m_storageTree.m_storage.Count!=14)
                throw new InvalidOperationException("publish before full bootstrap");
            var pointers=Catalog.Profiles.Select(p=>frame.DynamicAssetDB.Assets[p.ViewGuid].Pointer).ToArray();
            foreach(var p in Catalog.Profiles)
            {
                var slot=frame.InstanceDataStorage.m_storageEntityViewData;
                if(!slot.m_lookup.TryGetValue(p.ViewGuid,out int index) || slot.m_storage[index-1].Pointer!=frame.DynamicAssetDB.Assets[p.ViewGuid].Pointer)
                    throw new InvalidOperationException("publish mismatched storage view");
            }
            if(Published.TryGetValue(frame.Context.ResourceManager.Pointer,out var prior))
            {if(!prior.SequenceEqual(pointers))throw new InvalidOperationException("same manager changed views");return;}
            Published.Add(frame.Context.ResourceManager.Pointer,pointers);Publications++;
            frame.InstanceDataStorage.Events.Add("publish");
        }
        public static bool IsSimulationViewsReady(Frame frame) => CurrentViewsReady && frame!=null &&
            frame.Context.ResourceManager.Pointer==CurrentManager?.Pointer && Published.ContainsKey(frame.Context.ResourceManager.Pointer);
        public static void EnsureSimulationAssets(Frame frame){Prepare(frame);}
        // The real lookup is compiled and tested in EnemyRestorationRuntimeTests. This fake
        // records the options ThirdTrialRuntime forwards and applies the same Path rule, so
        // a Path-less online copy resolves exactly when readiness dropped Path.
        public static readonly List<TrialContentOptions> LookupOptions=new();
        public static bool TryGetNpc(Frame f,string key,TrialContentOptions options,out AssetRefNpcData npc)
        {
            LookupOptions.Add(options);npc=null;
            var p=Catalog.Profiles.FirstOrDefault(x=>x.Key==key);if(p==null)return false;
            if(f.DynamicAssetDB.FindAsset(new(){Value=p.NpcGuid}) is not NpcData n||n.Guid.Value!=p.NpcGuid)return false;
            if(options.ComparePath&&n.Path!=p.Path("npc"))return false;
            npc=new AssetRefNpcData{Id=new(){Value=p.NpcGuid}};return true;
        }
    }
}
