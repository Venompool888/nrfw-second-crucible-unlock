using System;
using System.Reflection;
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
        Check(f.Ctx.m_assetByGuid.Count==8 && f.Ctx.m_loadedWrappers.Count==8 && f.Ctx.m_allAssets.Count==0,"exact private8 registrations in resolver maps only, never m_allAssets");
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
        Check(EnemyRestorationWeaponViews.Ensure(f.Ctx, f.Catalog, f.Weapons, publishedSnapshot: true), "published weapon snapshot cached");
        int beforeHit = f.Weapons[1].PathReads;
        Check(EnemyRestorationWeaponViews.Ensure(f.Ctx, f.Catalog, f.Weapons, publishedSnapshot: true) &&
            f.Weapons[1].PathReads == beforeHit + 1, "published weapon hit validates ownership without rebuilding the canonical table");
        var changedWeapons = (EnemyWeaponData[])f.Weapons.Clone();
        changedWeapons[1] = null;
        Throws(() => EnemyRestorationWeaponViews.Ensure(f.Ctx, f.Catalog, changedWeapons, publishedSnapshot: true), "changed weapon snapshot revalidated");
        f.Ctx.m_loadedWrappers.Remove(f.Weapons[1].Guid);
        Throws(() => EnemyRestorationWeaponViews.Ensure(f.Ctx, f.Catalog, f.Weapons, publishedSnapshot: true), "cached weapon still checks live ownership");
        foreach(string failure in new[]{"null","length","missing","extra","guid","path","pointer","duplicatePointer","index","sourceType","sourceGuid","zeroPrefab","unpooled","root","warmRoot","childOnly","loadKey","assetFailure","assetCollision","wrapperCollision","pendingCollision","listGuid","listPath","dictionaryPostAdd","wrapperPostAdd","globalResolve"})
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
        foreach(string mutation in new[]{"canonical","source","sourcePrefab","wrapperPrefab","wrapperGuid","root","loadKey","globalResolve","pool","assets","wrappers","catalog","unpruned"})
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
                case "catalog":p.WeaponGuid=77;break;
                case "unpruned":p.BlockedActions=Array.Empty<long>();break;
            }
            Throws(()=>f.Ensure(),"owned mutation refuses READY: "+mutation);
        }
        // Bug B regression: m_allAssets is never written, and unrelated m_allAssets shifts never break ownership.
        f=new Fixture();
        var staticItem=new EnemyWeaponData{Guid=new AssetGuid{Value=42},Path="static/weapon"};
        var staticWrap=new EnemyWeaponDataAsset{AssetGuid=staticItem.Guid};
        f.Ctx.m_allAssets.Add(staticItem);
        f.Ctx.m_assetByGuid.Add(staticItem.Guid,staticItem);
        f.Ctx.m_loadedWrappers.Add(staticItem.Guid,staticWrap);
        f.Ctx.m_allAssets.FailAfterAdd=1;
        Check(f.Ensure()&&f.Ctx.m_allAssets.Count==1,"weapon Ensure never writes to m_allAssets");
        f.Ctx.m_allAssets.RemoveAt(0);
        Check(f.Ensure(),"weapon ownership survives m_allAssets shifts/removals (Bug B regression)");
        // Multi-session re-entry: RetireContext removes owned weapons, destroys wrappers, and lets Session 2 bind new pointers.
        int destroyedBefore=UnityEngine.Object.Destroyed;
        EnemyRestorationWeaponViews.RetireContext(f.Ctx);
        Check(UnityEngine.Object.Destroyed-destroyedBefore==8,"RetireContext destroys all 8 Session 1 weapon wrappers");
        Check(f.Ctx.m_assetByGuid.Count==1&&f.Ctx.m_assetByGuid[staticItem.Guid].Pointer==staticItem.Pointer&&
            f.Ctx.m_loadedWrappers.Count==1&&f.Ctx.m_loadedWrappers[staticItem.Guid].Pointer==staticWrap.Pointer,
            "RetireContext preserves unrelated static entries");
        var session2Weapons=new EnemyWeaponData[14];
        for(int i=0;i<14;++i)
            if(f.Catalog.Profiles[i].HasPrivateWeapon)
                session2Weapons[i]=new EnemyWeaponData{Guid=new AssetGuid{Value=f.Catalog.Profiles[i].PrivateWeaponGuid},Path=f.Catalog.Profiles[i].Path("weapon")};
        Check(EnemyRestorationWeaponViews.Ensure(f.Ctx,f.Catalog,session2Weapons,publishedSnapshot:true),
            "Session 2 binds fresh private weapons on reused context after RetireContext");
        Check(f.Ctx.m_assetByGuid[session2Weapons[1].Guid].Pointer==session2Weapons[1].Pointer&&f.Ctx.m_allAssets.Count==0,
            "Session 2 weapon resolves new pointer and leaves m_allAssets empty");
        // Foreign wrapper protection during RetireContext.
        var foreignWrap=new EnemyWeaponDataAsset{AssetGuid=session2Weapons[1].Guid};
        f.Ctx.m_loadedWrappers[session2Weapons[1].Guid]=foreignWrap;
        destroyedBefore=UnityEngine.Object.Destroyed;
        Throws(()=>EnemyRestorationWeaponViews.RetireContext(f.Ctx),"RetireContext refuses to remove foreign weapon wrapper");
        Check(f.Ctx.m_loadedWrappers[session2Weapons[1].Guid].Pointer==foreignWrap.Pointer&&
            UnityEngine.Object.Destroyed-destroyedBefore==7,
            "RetireContext retains foreign weapon wrapper and destroys only the 7 still-owned wrappers");
        // T-143: a resource manager reset keeps only the incoming resolver's ownership and root loads.
        f=new Fixture();Check(f.Ensure(),"keep fixture: first resolver ready");
        var incoming=new RuntimeAssetResolutionContext();
        foreach(var source in f.Ctx.Sources) incoming.Sources.Add(source.Key,source.Value);
        Check(EnemyRestorationWeaponViews.Ensure(incoming,f.Catalog,f.Weapons),"keep fixture: incoming resolver ready");
        var owners=(System.Collections.IDictionary)typeof(EnemyRestorationWeaponViews).GetField("Owners",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        var loads=(System.Collections.IDictionary)typeof(EnemyRestorationWeaponViews).GetField("Loads",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        Check(owners.Contains(f.Ctx.Pointer)&&owners.Contains(incoming.Pointer),"both resolvers are owned before reset");
        int loadOps=PoolingSystem.Active.Loads;
        EnemyRestorationWeaponViews.KeepContext(incoming.Pointer);
        Check(owners.Count==1&&owners.Contains(incoming.Pointer),"T-143: reset drops retired resolvers' weapon ownership records");
        bool incomingOnly=true;
        foreach(var key in loads.Keys) incomingOnly&=((ValueTuple<IntPtr,IntPtr,int>)key).Item1==incoming.Pointer;
        Check(loads.Count==8&&incomingOnly,"T-143: reset drops retired resolvers' weapon root loads");
        Check(EnemyRestorationWeaponViews.Ensure(incoming,f.Catalog,f.Weapons)&&PoolingSystem.Active.Loads==loadOps,"T-143: kept resolver stays idempotent without new root loads");
        Check(f.Ctx.m_loadedWrappers.Count==8,"T-143: reset does not touch the retired resolver's native caches");
        Console.WriteLine("EnemyRestorationWeaponViews pure orchestration tests: "+checks+" passed.");
    }
}
