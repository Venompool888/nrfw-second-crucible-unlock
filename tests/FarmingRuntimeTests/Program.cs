using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Nrfw;
using UnityEngine;

namespace Farming;

public sealed partial class FarmingMod
{
    static int scenarios, passed;
    static void Expect(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    static void Scenario(string name,Action<Frame> test)
    {
        ++scenarios;
        using var f=new Frame();
        try
        {
            Start(f);test(f);passed++;Console.WriteLine("PASS " + name);
        }
        catch(Exception e){Console.WriteLine("FAIL " + name + ": " + e);}
        finally {Fault.Site=null;RetirePlotViews();}
    }
    static void Start(Frame f)
    {
        Fault.Site=null;Fault.Hits=0;RuntimeCharacterDataAPI.Available=true;PlayersApi.Hero=1;
        ExcavationModeGate.Ready=true;_enabled=true;_shopEnabled=false;Material.Reset();
        var systems=new Il2CppReferenceArray<SystemBase>(0);AfterCreateSystems(ref systems);
        long id=FarmingPolicy.FarmableGroundDataGuid;var ground=new FarmableGroundData{Guid=MakeGuid(id)};
        f.Context.ResourceManager.Assets[id]=ground;f.InstanceDataStorage.m_storageEntityData.Add(id,ground);
        foreach(var seed in FarmingPolicy.Seeds)f.Context.ResourceManager.Assets[seed.SeedGuid]=new HeroItemData{Guid=MakeGuid(seed.SeedGuid)};
        AfterContentInit(f);ResolverViews.Live=f.InstanceDataStorage.Pointer;CaptureHero();Ticks(f,FarmingPolicy.GrantSettleFrames+1);
        Expect(_session.Commands.Current?.Hero==1,"bound hero");
    }
    static void Ticks(Frame f,int n){for(int i=0;i<n;i++){f.Number++;AfterEndOfFrame(f);}}
    static void Spawn(Frame f){Expect(RequestSpawnPlotFromHub(),"queued");Ticks(f,1);}
    static void Shelf(Frame f,int level)
    {
        var target=f.InstanceDataStorage.m_storageRuntimeActivity??=new();
        target.Add(FarmingPolicy.GrinnichRestockActivities[level-1].ActivityGuid,new Activity{Shelf=new(){Raw=(ulong)(100+level)}});
    }
    public static int Main()
    {
        foreach(string site in new[]{"partial-add","bind","heap","trigger-position","shape"}) Scenario("plot rollback: "+site,f=>
        {
            Fault.Site=site;Spawn(f);Expect(Fault.Hits==1 && SpawnedPlotCount==0 && _session.Notices.IsEmpty,"no publication");
            if(site!="partial-add")Expect(f.Destroys==1 && f.Pending.Count==1 && f.InstanceDataStorage.m_storageLinkedEntityInstanceData.m_storage.Count==1,"queued destruction retains row");
            Fault.Site=null;f.EndDestroy();Ticks(f,1);
            Expect(f.Entities.Count==2 && _session.Rollback==null && f.InstanceDataStorage.m_storageLinkedEntityInstanceData.m_lookup.Count==0 && f.InstanceDataStorage.m_storageLinkedEntityInstanceData.m_storage.Count==0,"no orphan or static row");
            Spawn(f);Expect(SpawnedPlotCount==1,"healthy retry");
        });
        foreach (bool retire in new[] {false,true}) Scenario("Hub plot receipt follows issuing window; retire="+retire,f=>
        {
            var issuer=new System.Collections.Concurrent.ConcurrentQueue<string>(); var next=new System.Collections.Concurrent.ConcurrentQueue<string>();
            AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key,issuer);
            try {
                Expect(RequestSpawnPlotFromHub() && !RequestSpawnPlotFromHub() && issuer.IsEmpty,"duplicate or early success");
                AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key,next);
                if(retire){using var g=new Frame();Start(g);}else Ticks(f,1);
                Expect(next.IsEmpty && issuer.Count==1 && issuer.Single().Contains(retire?"拒绝":"成功") && f.Creates==(retire?0:1),"wrong receipt or stale spawn");
            } finally {AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key,null);}
        });
        foreach (string site in new[]{"plot-snapshot","pump-plot-views"}) Scenario("retirement survives fuse: "+site,f=>
        {
            Spawn(f);PumpPlotViews();var first=_session.Plots.Values.Single();var deadRoot=ActivePlotViews.Single().Root;Spawn(f);PumpPlotViews();Spawn(f);
            Expect(RequestSpawnPlotFromHub(),"accepted before fuse");
            for(int i=0;i<3;i++)Error(site,new Exception("injected"));
            f.Destroy(first.Entity);f.EndDestroy();Ticks(f,8);PumpPlotViews();
            Expect(_session.PlotCount==2 && _session.Notices.IsEmpty && ActivePlotViews.All(v=>!v.Record.Retired) && ActivePlotViews.Count==1 && !UnityEngine.Object.Live.Contains(deadRoot) && f.Creates==3,"lost cleanup or removed live view");
            for(int i=0;i<100;i++)Expect(!RequestSpawnPlotFromHub(),"accepted after fuse");
        });
        Scenario("retired plots cannot renew the session row budget",f=>
        {
            var slot=f.InstanceDataStorage.m_storageLinkedEntityInstanceData;
            Spawn(f);var foreign=new FarmableGroundStaticInstanceData();int index=slot.Add(777,foreign);
            var seen=new HashSet<long>();
            for(int i=0;i<MaxPlotRows;i++)
            {
                if(i>0)Spawn(f);var rec=_session.Plots.Values.Single();
                Expect(seen.Add(rec.InstanceGuid) && slot.m_storage.Count==i+2,"retired GUID or row reused");
                f.Destroy(rec.Entity);f.EndDestroy();Ticks(f,8);PumpPlotViews();
            }
            for(int i=0;i<100;i++)Spawn(f);
            Expect(f.Creates==64 && slot.m_lookup.Count==65 && slot.m_storage.Count==65 && _session.Plots.Count==0 && LastHubFeedback.Contains("上限"),"limit bypassed without live plots");
            Expect(slot.m_storage[index-1]==foreign && slot.m_lookup[777]==index,"foreign index changed");
            using var next=new Frame();Start(next);Spawn(next);
            Expect(next.Creates==1 && next.InstanceDataStorage.m_storageLinkedEntityInstanceData.m_storage.Count==1,"new session did not recover");
        });
        Scenario("stalled delivery backpressure without leaking rows",f=>
        {
            for(int i=0;i<MaxPlotRows+10;i++)
            {
                Spawn(f);foreach(var rec in _session.Plots.Values)f.Destroy(rec.Entity);f.EndDestroy();Ticks(f,4);
            }
            Expect(f.Creates==MaxPlotRows && _session.Notices.Count==MaxPlotRows && f.InstanceDataStorage.m_storageLinkedEntityInstanceData.m_storage.Count==MaxPlotRows,"unbounded delivery backlog");
            PumpPlotViews();Spawn(f);Expect(_session.Notices.IsEmpty && f.Creates==MaxPlotRows,"draining notices renewed the row budget");
        });
        Scenario("build faults use one diagnostic key",f=>
        {
            int before=Faults.Count;Fault.Site="bounds";
            for(int i=0;i<30;i++){Spawn(f);PumpPlotViews();}
            Expect(Faults.Count==before+1 && Faults.ContainsKey("build-plot-view"),"per-plot fault keys");
        });
        Scenario("sort table replacement releases only still-owned values",f=>
        {
            var ledger=new FarmSortRows();
            for(int i=1;i<=100;i++)
            {
                ledger.Select((IntPtr)i,e=>throw e);var map=new Dictionary<int,int>();
                foreach(int key in new[]{1,2})ledger.Rows.Insert(()=>map.Add(key,3),()=>map.TryGetValue(key,out int v)&&v==3,()=>map.Remove(key));
                map[2]=4;ledger.Select((IntPtr)i,e=>throw e);Expect(map.Count==2,"same map released");
                ledger.Select((IntPtr)(i+1),e=>throw e);Expect(map.Count==1 && map[2]==4 && ledger.Rows.Count==0,"old table retained or foreign value removed");
            }
        });
        Scenario("native tile allocation preserved",f=>{f.Preallocated=true;Spawn(f);Expect(f.Allocations==0&&SpawnedPlotCount==1,"never replace native memory");});
        foreach(string site in new[]{"persistent","mesh-name","bounds","material-1","material-2","material-3","parent","component"})Scenario("factory rollback: "+site,f=>
        {Spawn(f);Fault.Site=site;PumpPlotViews();Expect(Fault.Hits==1 && UnityEngine.Object.Live.Count==0 && ActivePlotViews.Count==0,"factory leaked owned objects");});
        Scenario("old views retire without tools; new notices survive",f=>
        {
            Spawn(f);PumpPlotViews();Expect(ActivePlotViews.Count==1 && UnityEngine.Object.Live.Count>0,"positive factory");
            var old=ActivePlotViews[0].Root;Spawn(f);using var g=new Frame();Start(g);Spawn(g);PumpPlotViews();
            Expect(ActivePlotViews.Count==1 && !UnityEngine.Object.Live.Contains(old) && ActivePlotViews[0].Record==_session.Plots.Values.Single(),"stale view or lost new notice");
            ResolverViews.Live=null;PumpPlotViews();Expect(ActivePlotViews.Count==1,"unknown not detached");ResolverViews.Live=IntPtr.Zero;PumpPlotViews();Expect(UnityEngine.Object.Live.Count==0,"menu leak");
        });
        foreach(string site in new[]{"trial","combat","missing-hero-component","missing-character"})Scenario("spawn denied: "+site,f=>
        {Fault.Site=site;if(site=="missing-hero-component")f.Missing.Add(1);if(site=="missing-character")RuntimeCharacterDataAPI.Available=false;Spawn(f);Expect(f.Creates==0,"unsafe spawn");Fault.Site=null;f.Missing.Clear();RuntimeCharacterDataAPI.Available=true;Ticks(f,1);Expect(f.Creates==0,"denied request replay");});
        foreach(string loss in new[]{"death","offline","pending","hero","world","capture"}) Scenario("queued plot and pack invalidated: "+loss,f=>
        {
            Expect(RequestSpawnPlotFromHub()&&RequestStarterPackFromHub(),"requests accepted");
            switch(loss){case "death":f.Alive=false;break;case "offline":f.Game.IsOffline=false;break;case "pending":ExcavationModeGate.Ready=false;break;case "hero":PlayersApi.Hero=2;CaptureHero();break;case "world":using(var g=new Frame()){Start(g);Expect(g.Creates==0&&g.Items.Count==0,"old command crossed world");}return;case "capture":Fault.Site="hero";CaptureHero();break;}
            Ticks(f,1);Fault.Site=null;f.Alive=f.Game.IsOffline=ExcavationModeGate.Ready=true;PlayersApi.Hero=1;CaptureHero();Ticks(f,120);
            Expect(f.Creates==0&&f.Items.Count==0,"old command revived");Spawn(f);Expect(f.Creates==1,"fresh command works");
        });
        Scenario("1800 verified getter failures, new generation recovers",f=>{Fault.Site="verified";Ticks(f,1800);Expect(Fault.Hits==3&&Blocked("end-of-frame")&&!RequestSpawnPlotFromHub(),"tick fuse");using var g=new Frame();Start(g);Spawn(g);Expect(g.Creates==1,"generation reset");});
        Scenario("1800 text errors: preserve original and isolate site",f=>{Fault.Site="guid";var wrapper=new HeroItemDataAsset();string result="original";for(int i=0;i<1800;i++)AfterItemGetName(wrapper,ref result);Expect(result=="original"&&Fault.Hits==3,"name fuse");Fault.Site=null;AfterItemGetDescription(wrapper,ref result);Expect(result!="original","unrelated site");using var g=new Frame();Start(g);result="original";AfterItemGetName(wrapper,ref result);Expect(result!="original","rebind name");});
        Scenario("install-unload-install: patch owners and persistent objects",f=>
        {
            var mod=new FarmingMod();mod.OnInitializeMelon();Expect(HarmonyLib.Harmony.Counts["NRFW.Farming"]==4,"four simulation hooks installed");
            _textHarmony.Patch(null);Spawn(f);PumpPlotViews();Expect(ActivePlotViews.Count==1,"live root");
            mod.OnDeinitializeMelon();Expect(HarmonyLib.Harmony.Counts.Count==0 && UnityEngine.Object.Live.Count==0 && !HasActiveHero && !RequestSpawnPlotFromHub(),"owner, root or request survived unload");
            mod.OnInitializeMelon();Expect(HarmonyLib.Harmony.Counts["NRFW.Farming"]==4,"duplicate/lost reinstall");mod.OnDeinitializeMelon();
        });
        Scenario("capture fault on 1800 Unity updates revokes binding",f=>
        {
            Fault.Site="hero";var mod=new FarmingMod();for(int i=0;i<1800;i++)mod.OnUpdate();
            Expect(Fault.Hits==3 && !HasActiveHero && !RequestSpawnPlotFromHub(),"capture fuse");
        });
        Scenario("1800 growth callbacks: offline, verified and fault gates",f=>
        {
            Spawn(f);var plot=_session.Plots.Values.Single();unsafe
            {
                var c=(FarmableGroundComponent*)f.GetPointer(plot.Entity,4);c->GrowthRateMultiplier=default;
                f.Verified=false;BeforeFarmableGroundUpdate(f,default,plot.Entity);Expect(c->GrowthRateMultiplier.RawValue==0,"unverified growth");
                f.Verified=true;ExcavationModeGate.Ready=false;BeforeFarmableGroundUpdate(f,default,plot.Entity);Expect(c->GrowthRateMultiplier.RawValue==0,"pending growth");
                ExcavationModeGate.Ready=true;BeforeFarmableGroundUpdate(f,default,plot.Entity);Expect(c->GrowthRateMultiplier.RawValue>0,"offline growth");
                Fault.Site="verified";for(int i=0;i<1800;i++)BeforeFarmableGroundUpdate(f,default,plot.Entity);Expect(Fault.Hits==3,"growth fuse");
            }
        });
        Scenario("immutable binding survives cross-thread ABA",f=>
        {
            var box=_session.Commands;var old=box.Current;using var barrier=new Barrier(2);
            var ui=Task.Run(()=>{box.Queue(true);barrier.SignalAndWait();box.Bind(0);box.Bind(old.Hero);barrier.SignalAndWait();});
            barrier.SignalAndWait();barrier.SignalAndWait();ui.GetAwaiter().GetResult();
            Expect(!box.Take(old).Plot && !box.Queue(true),"ABA revived old permission");
            box.Take(box.Current);Expect(box.Queue(true) && box.Take(box.Current).Plot,"new control interval");
        });
        Scenario("vendor inheritance preserves foreign rows and separate branches",f=>
        {
            var assets=f.Context.ResourceManager.Assets;
            var template=new VendorTableData.VendorTableItem{Conditions=new()};
            assets[FarmingPolicy.IlariaLevel1StockTableGuid]=new VendorTableData{Items=new(new[]{template})};
            var tables=FarmingPolicy.GrinnichStockTables.Select(x=>new RewardVendorTableData()).ToArray();
            for(int i=0;i<6;i++)assets[FarmingPolicy.GrinnichStockTables[i].TableGuid]=tables[i];
            var foreign=new VendorTableData.VendorTableItem{Item=new(){ItemData=new(){Id=MakeGuid(FarmingPolicy.FarmHoeItemGuid)}}};tables[0].Items=new(new[]{foreign});
            for(int i=3;i<6;i++)tables[i].AdditionalTables=new[]{new AssetRefEntityData{Id=MakeGuid(FarmingPolicy.GrinnichStockTables[i-1].TableGuid)}};
            StockGrinnichTables(f,_session,true);Expect(_session.StockWritten && tables.Take(3).All(t=>t.Items.Length==13) && tables.Skip(3).All(t=>t.Items==null),"expanded graph duplicates");
            FrameWriteGate.RetireStock(Write);Expect(tables[0].Items.Length==1 && tables[0].Items[0]==foreign,"destroyed foreign row");
        });
        Scenario("slow and partial shelves, checked deficits only",f=>
        {
            _shopEnabled=true;_session.StockWritten=true;Ticks(f,121);Expect(!_session.ShelvesToppedUp&&f.Items.Count==0,"null lookup is pending");
            Shelf(f,1);var seed=FarmingPolicy.Seeds[0];f.Counts[(101,seed.SeedGuid)]=1;Fault.Site="transfer";Ticks(f,60);Expect(!_session.ShelvesToppedUp&&f.Items.Count==13,"failed transfers retained");
            Fault.Site=null;Ticks(f,60);Expect(f.Items.Count==13 && f.Counts[(101,seed.SeedGuid)]==seed.ShopStackCount,"retry did not refill deficit or created duplicates");
            for(int n=2;n<=6;n++){Shelf(f,n);Ticks(f,60);}Expect(_session.ShelvesToppedUp && f.Items.Count==78,"all six shelves completed");int calls=f.TransferCalls;Ticks(f,1800);Expect(f.TransferCalls==calls,"no post-completion transfers");
        });
        Console.WriteLine($"FarmingRuntimeTests: {scenarios} scenarios, {passed} passed, {scenarios-passed} failed");return passed==scenarios?0:1;
    }
}
