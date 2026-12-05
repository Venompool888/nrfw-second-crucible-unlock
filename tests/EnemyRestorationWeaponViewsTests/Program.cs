using System;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppQuantum;
using Il2CppMoon;
using Il2CppMoon.Pooling;
using UnityEngine;

internal static class Program
{
    private static int checks;
    private static void Check(bool condition,string name) {if(!condition)throw new Exception("FAIL: "+name);++checks;}
    private static void Throws(Action act,string name)
    {
        try {act();}catch(InvalidOperationException){++checks;return;}catch(AggregateException){++checks;return;}
        throw new Exception("Expected failure: "+name);
    }
    private sealed class Fixture
    {
        public RuntimeAssetResolutionContext Ctx=new RuntimeAssetResolutionContext();
        public EnemyRestorationCatalog Catalog=new EnemyRestorationCatalog {Profiles=new EnemyRestorationProfile[14]};
        public EnemyWeaponData[] Weapons=new EnemyWeaponData[14];
        public Fixture()
        {
            var pool=new PoolingSystem {m_prefabs=new PoolingSystem.PrefabData[8]};
            PoolingSystem.Active=pool;
            AssetBase.Resolve=g=>Ctx.FindAsset(g);
            int slot=0;
            for(int i=0;i<14;++i)
            {
                var p=new EnemyRestorationProfile {
                    Index=i, IsGeneric=i==13, Key="profile"+i, WeaponGuid=i==13?0:1000+i,
                    OffhandGuid=i==8?3000+i:0,
                    PrivateWeaponSlot=i==8?"offhand":null,
                    ParriedHitReactionGuid=(i==0||i==5||i==10||i==11||i==12)?500+i:0,
                    BlockedActions=(i==1||i==8||i==9)?new long[]{200}:Array.Empty<long>()
                };
                Catalog.Profiles[i]=p;
                if(!p.HasPrivateWeapon)continue;
                Weapons[i]=new EnemyWeaponData{Guid=new AssetGuid{Value=p.PrivateWeaponGuid},Path=p.Path("weapon")};
                var prefab=new PooledPrefabRef{Guid=new SerializableGuid{m_data1=(ulong)(10+slot),m_data2=(ulong)(20+slot)}};
                long src=p.PrivateWeaponSourceGuid;
                Ctx.Sources.Add(src,new EnemyWeaponDataAsset{AssetGuid=new AssetGuid{Value=src},PrefabRef=prefab});
                pool.m_prefabs[slot]=new PoolingSystem.PrefabData{Prefab=prefab,LoadKey="weapon"+slot,Asset=new GameObject{Component=new EnemyWeaponView()}};
                ++slot;
            }
        }
        public bool Ensure()=>EnemyRestorationWeaponViews.Ensure(Ctx,Catalog,Weapons);
        public void Empty(string name)=>Check(Ctx.m_assetByGuid.Count==0 && Ctx.m_loadedWrappers.Count==0 && Ctx.m_allAssets.Count==0,name);
    }
    public static void Main()
    {
        var f=new Fixture();int created=EnemyWeaponData.Created;
        Check(f.Ensure(),"all eight canonical weapons ready");
        Check(f.Ctx.m_assetByGuid.Count==8 && f.Ctx.m_loadedWrappers.Count==8 && f.Ctx.m_allAssets.Count==8,"exact private8 registrations");
        foreach(int i in new[]{0,1,5,8,9,10,11,12})
        {
            var p=f.Catalog.Profiles[i];var data=f.Weapons[i];var source=(EnemyWeaponDataAsset)f.Ctx.Sources[p.PrivateWeaponSourceGuid];
            var wrapper=(EnemyWeaponDataAsset)f.Ctx.m_loadedWrappers[data.Guid];
            Check(wrapper.Pointer!=source.Pointer && wrapper.PrefabRef.Guid.m_data1==source.PrefabRef.Guid.m_data1 && wrapper.PrefabRef.Guid.m_data2==source.PrefabRef.Guid.m_data2,"copy exact official PrefabRef");
            Check(wrapper.Get(f.Ctx).Pointer==data.Pointer && wrapper.AssetObject.Pointer==data.Pointer,"both resolver paths return canonical pointer");
            Check(data.Writes==2 && source.AssetGuid.Value==p.PrivateWeaponSourceGuid,"no canonical or source writes");
        }
        Check(EnemyWeaponData.Created==created,"bridge creates zero simulation weapons");
        Check(f.Ensure() && PoolingSystem.Active.Loads==8,"idempotent registration and resource handles");
        f.Weapons=(EnemyWeaponData[])f.Weapons.Clone();Check(f.Ensure(),"array clone same pointers accepted");
        foreach(string failure in new[]{"null","length","missing","extra","guid","path","pointer","duplicatePointer","index","sourceType","sourceGuid","zeroPrefab","unpooled","root","warmRoot","childOnly","loadKey","assetFailure","assetCollision","wrapperCollision","pendingCollision","listGuid","listPath","dictionaryPostAdd","wrapperPostAdd","listPostAdd","globalResolve"})
        {
            f=new Fixture();var p=f.Catalog.Profiles[1];var guid=f.Weapons[1].Guid;var pool=PoolingSystem.Active;
            switch(failure)
            {
                case "null":f.Weapons=null;break;
                case "length":f.Weapons=new EnemyWeaponData[3];break;
                case "missing":f.Weapons[1]=null;break;
                case "extra":f.Weapons[2]=f.Weapons[1];break;
                case "guid":f.Weapons[1].Guid=new AssetGuid{Value=9};break;
                case "path":f.Weapons[1].Path="foreign";break;
                case "pointer":f.Weapons[1].Pointer=IntPtr.Zero;break;
                case "duplicatePointer":f.Weapons[8].Pointer=f.Weapons[1].Pointer;break;
                case "index":p.Index=8;break;
                case "sourceType":f.Ctx.Sources[p.PrivateWeaponSourceGuid]=new AssetBase{AssetGuid=new AssetGuid{Value=p.PrivateWeaponSourceGuid}};break;
                case "sourceGuid":f.Ctx.Sources[p.PrivateWeaponSourceGuid].AssetGuid=new AssetGuid{Value=99};break;
                case "zeroPrefab":((EnemyWeaponDataAsset)f.Ctx.Sources[p.PrivateWeaponSourceGuid]).PrefabRef=default;break;
                case "unpooled":pool.m_prefabs=Array.Empty<PoolingSystem.PrefabData>();break;
                case "root":pool.m_prefabs[1].Asset.Component=null;break;
                case "warmRoot":pool.m_prefabs[1].RootInstance=new GameObject();break;
                case "childOnly":pool.m_prefabs[1].Asset.Component=null;pool.m_prefabs[1].Asset.Child=new EnemyWeaponView();break;
                case "loadKey":pool.m_prefabs[1].LoadKey="";break;
                case "assetFailure":pool.m_prefabs[1].Asset=null;break;
                case "assetCollision":f.Ctx.m_assetByGuid.Add(guid,new EnemyWeaponData());break;
                case "wrapperCollision":f.Ctx.m_loadedWrappers.Add(guid,new EnemyWeaponDataAsset());break;
                case "pendingCollision":f.Ctx.m_wrappersBeingLoaded.Add(guid,new object());break;
                case "listGuid":f.Ctx.m_allAssets.Add(new EnemyWeaponData{Guid=guid,Path="foreign"});break;
                case "listPath":f.Ctx.m_allAssets.Add(new EnemyWeaponData{Guid=new AssetGuid{Value=8},Path=p.Path("weapon")});break;
                case "dictionaryPostAdd":f.Ctx.m_assetByGuid.FailAfterAdd=2;break;
                case "wrapperPostAdd":f.Ctx.m_loadedWrappers.FailAfterAdd=2;break;
                case "listPostAdd":f.Ctx.m_allAssets.FailAfterAdd=2;break;
                case "globalResolve":AssetBase.Resolve=g=>null;break;
            }
            Throws(()=>f.Ensure(),failure);
            if(failure=="assetCollision"||failure=="wrapperCollision"||failure=="listGuid"||failure=="listPath")
                Check(f.Ctx.m_assetByGuid.Count+f.Ctx.m_loadedWrappers.Count+f.Ctx.m_allAssets.Count==1,"foreign item preserved: "+failure);
            else f.Empty("no partial registrations: "+failure);
        }
        f=new Fixture();f.Ctx.Sources.Remove(f.Catalog.Profiles[1].PrivateWeaponSourceGuid);
        Check(!f.Ensure(),"source pending returns waiting");f.Empty("waiting source has no partial cache");
        f=new Fixture();PoolingSystem.Active.Done=false;
        Check(!f.Ensure(),"resource pending returns waiting");f.Empty("waiting root has no partial cache");
        PoolingSystem.Active.Done=true;Check(f.Ensure(),"resource completion registers safely");
        foreach(string mutation in new[]{"canonical","source","sourcePrefab","wrapperPrefab","wrapperGuid","root","loadKey","globalResolve","pool","assets","wrappers","list","catalog","unpruned"})
        {
            f=new Fixture();Check(f.Ensure(),"mutation fixture ready: "+mutation);
            var p=f.Catalog.Profiles[1];var source=(EnemyWeaponDataAsset)f.Ctx.Sources[p.PrivateWeaponSourceGuid];
            var wrapper=(EnemyWeaponDataAsset)f.Ctx.m_loadedWrappers[f.Weapons[1].Guid];
            switch(mutation)
            {
                case "canonical":f.Weapons[1]=new EnemyWeaponData{Guid=f.Weapons[1].Guid,Path=f.Weapons[1].Path};break;
                case "source":f.Ctx.Sources[p.PrivateWeaponSourceGuid]=new EnemyWeaponDataAsset{AssetGuid=source.AssetGuid,PrefabRef=source.PrefabRef};break;
                case "sourcePrefab":source.PrefabRef=default;break;
                case "wrapperPrefab":wrapper.PrefabRef=default;break;
                case "wrapperGuid":wrapper.AssetGuid=new AssetGuid{Value=7};break;
                case "root":PoolingSystem.Active.m_prefabs[1].Asset.Component=null;break;
                case "loadKey":PoolingSystem.Active.m_prefabs[1].LoadKey="mutated";break;
                case "globalResolve":AssetBase.Resolve=g=>null;break;
                case "pool":PoolingSystem.Active=new PoolingSystem();break;
                case "assets":f.Ctx.m_assetByGuid.Remove(f.Weapons[1].Guid);break;
                case "wrappers":f.Ctx.m_loadedWrappers.Remove(f.Weapons[1].Guid);break;
                case "list":f.Ctx.m_allAssets[0]=new EnemyWeaponData();break;
                case "catalog":p.WeaponGuid=77;break;
                case "unpruned":p.BlockedActions=Array.Empty<long>();break;
            }
            Throws(()=>f.Ensure(),"owned mutation refuses READY: "+mutation);
        }
        EnemyRestorationWeaponViews.Retire();
        for (int generation = 0; generation < 100; generation++)
        {
            f = new Fixture(); var pool = PoolingSystem.Active;
            int releases = UnityEngine.AddressableAssets.Addressables.Releases;
            pool.Done = false;
            Check(!f.Ensure() && !f.Ensure() && pool.Loads == 1, "pending is single flight");
            if (generation % 3 == 0) { pool.Done = true; Check(f.Ensure(), "pending completed"); }
            if (generation % 3 == 1)
            {
                pool.Done = true; pool.m_prefabs[0].Asset = null;
                Throws(() => f.Ensure(), "null op releases"); Throws(() => f.Ensure(), "failed slot latched");
                Check(pool.Loads == 1 && UnityEngine.AddressableAssets.Addressables.Releases == releases + 1, "failed op not retried");
            }
            int destroyed = UnityEngine.Object.Destroyed;
            var count = EnemyRestorationWeaponViews.Retire(); EnemyRestorationWeaponViews.Retire();
            Check(UnityEngine.Object.Destroyed == destroyed + (generation % 3 == 0 ? 8 : 0) &&
                UnityEngine.AddressableAssets.Addressables.Releases - releases == pool.Loads, "complete/failed/pending acquisitions balanced");
            f.Empty("retired three resolver tables empty");
        }
        f = new Fixture();
        var firePool = PoolingSystem.Active;
        firePool.m_prefabs[0].Prefab = new PooledPrefabRef { Guid = new SerializableGuid {
            m_data1 = EnemyRestorationFireVfxPolicy.FireCascadePrefabData1, m_data2 = EnemyRestorationFireVfxPolicy.FireCascadePrefabData2 } };
        for (int i = 0; i < 100; i++)
        {
            int released = UnityEngine.AddressableAssets.Addressables.Releases, loaded = firePool.Loads;
            firePool.Done = false;
            Check(!EnemyRestorationFireVfx.Ensure(f.Ctx), "pending fire template");
            firePool.m_prefabs[0].Asset = i % 3 == 1 ? null : new GameObject();
            if (i % 3 != 0)
            {
                firePool.Done = true;
                if (i % 3 == 1) Throws(() => EnemyRestorationFireVfx.Ensure(f.Ctx), "failed fire load released");
                Check(EnemyRestorationFireVfx.Ensure(f.Ctx) == (i % 3 == 2), "failed latched or ready");
            }
            EnemyRestorationFireVfx.StopWithoutUnityReads(); EnemyRestorationFireVfx.StopWithoutUnityReads();
            Check(UnityEngine.AddressableAssets.Addressables.Releases == released + (i % 3 == 1 ? 1 : 0), "reset defers owned fire handle");
            EnemyRestorationFireVfx.Retire(); EnemyRestorationFireVfx.Retire();
            Check(firePool.Loads == loaded + 1 && UnityEngine.AddressableAssets.Addressables.Releases == released + 1, "same fire key, exactly one release");
        }
        firePool.Done = true; firePool.m_prefabs[0].Asset = new GameObject();
        Check(EnemyRestorationFireVfx.Ensure(f.Ctx), "fire template ready for delayed destroy");
        var vfx = typeof(EnemyRestorationFireVfx);
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic;
        var tracker = vfx.GetNestedType("TrackedActor", fields);
        var actor = Activator.CreateInstance(tracker, true);
        var root = new GameObject();
        tracker.GetField("VfxRoot", fields | System.Reflection.BindingFlags.Instance).SetValue(actor, root);
        var actors = (System.Collections.IDictionary)vfx.GetField("Actors", fields | System.Reflection.BindingFlags.Static).GetValue(null);
        actors.Add((IntPtr)1, actor);
        int before = UnityEngine.AddressableAssets.Addressables.Releases;
        EnemyRestorationFireVfx.Retire();
        Check(!EnemyRestorationFireVfx.Ensure(f.Ctx) && UnityEngine.AddressableAssets.Addressables.Releases == before,
            "scheduled Destroy not yet complete: old template held, new load blocked");
        root.NativeDestroyed = true; EnemyRestorationFireVfx.DrainRetired();
        Check(UnityEngine.AddressableAssets.Addressables.Releases == before + 1 && EnemyRestorationFireVfx.Ensure(f.Ctx),
            "confirmed Unity destruction releases old template and opens next generation");
        EnemyRestorationFireVfx.Retire();
        Console.WriteLine("EnemyRestorationWeaponViews pure orchestration tests: "+checks+" passed.");
    }
}
