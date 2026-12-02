using BountiesWillem;
using HarmonyLib;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;
using UnityEngine;
using Mod=BountiesWillem.BountiesWillemMod;

ThreadCheck.Main=Environment.CurrentManagedThreadId;
var mod=new Mod(); ExcavationHubBridge.HubControlled=true; mod.OnInitializeMelon();
int passed=0,failed=0;
void Expect(bool ok,string message){if(!ok)throw new Exception(message);}
void Sim(Frame f,int count=1)=>Task.Run(()=>{for(int i=0;i<count;i++)Mod.Sim(f);}).GetAwaiter().GetResult();
void New()=>Task.Run(Mod.NewWorld).GetAwaiter().GetResult();
void Request(string action,string key=null)=>Expect(ExcavationHubBridge.TryExecuteAction(action,key),"rejected: "+action);
void Run(string name,Action<Frame> test)
{
    using var f=new Frame();
    try
    {
        ComponentTypeId.Attachment=4; ViewFrame.Active=new(); ThreadCheck.Done=false;
        New(); Sim(f); mod.OnUpdate(); MelonLogger.Lines.Clear(); test(f); mod.OnUpdate();
        Expect(ThreadCheck.Violations==0,"Unity on simulation thread");Console.WriteLine("PASS "+name);passed++;
    }
    catch(Exception ex){failed++;Console.WriteLine("FAIL "+name+": "+ex);}
}
foreach(string getter in new[]{"verified","game","hero"}) Run("1800 frames: "+getter,f=>{
    Request("spawn_bounty","duo_bruisers"); f.BadGetter=getter;Sim(f,1800);mod.OnUpdate();
    Expect(f.Spawned==0 && MelonLogger.Lines.Count<=4 && MelonLogger.Lines.Count(x=>x.Contains("DISABLED end-of-frame"))==1 &&
        MelonLogger.Lines.Any(x=>x.Contains("getter failed")&&x.Contains("   at ")),"storm or no complete first stack");
    f.BadGetter="";New();Sim(f);mod.OnUpdate();Request("spawn_bounty","reaper_hammer");Sim(f);Expect(f.Spawned==1,"new session did not recover");
});
Run("1800 Players getter exceptions",f=>{ViewFrame.Active.Fault=true;for(int i=0;i<1800;i++)mod.OnUpdate();
    Expect(!ExcavationHubBridge.TryExecuteAction("summon_willem",null)&& MelonLogger.Lines.Count==2 && MelonLogger.Lines.Any(x=>x.Contains("DISABLED view")),"view storm/stale hero");});
foreach(var boundary in new[]{"session","hero","online","predicted"})Run("drop "+boundary,f=>{
    Request("spawn_bounty","duo_bruisers"); if(boundary=="session")New();if(boundary=="hero")f.Hero=2;
    if(boundary=="online")f.Mode.IsOffline=false;if(boundary=="predicted")f.Verified=false;
    Sim(f);f.Verified=true;f.Mode.IsOffline=true;Sim(f);mod.OnUpdate();
    Expect(f.Spawned==0&&MelonLogger.Lines.Any(x=>x.Contains("drop spawn_bounty")),"stale command executed or unlogged");
});
Run("culled is not dead",f=>{Request("spawn_bounty","duo_bruisers");Sim(f);f.Kill(11);f.Live.Remove(12);Sim(f,1800);Expect(f.GoldCalls==0&&!f.Live.Contains(11),"false completion");});
Run("payment refused then exactly once",f=>{Request("spawn_bounty","reaper_hammer");Sim(f);f.Kill(11);f.Hero=0;Sim(f);Expect(f.GoldCalls==0,"paid without hero");
    f.Hero=1;f.GoldMode="zero";Sim(f);Expect(!BountyHuntRuntime.CurrentSnapshot.Completed && !Mod.Save(11),"zero marked as paid");
    f.GoldMode="";Sim(f,1800);Expect(f.GoldCalls==2&&f.Gold==1500&&BountyHuntRuntime.CurrentSnapshot.Completed,"wrong reward count");});
Run("exception after gold write not replayed",f=>{Request("spawn_bounty","reaper_hammer");Sim(f);f.Kill(11);f.GoldMode="after-write";Sim(f,1800);
    Expect(f.GoldCalls==1&&!BountyHuntRuntime.CurrentSnapshot.Completed&&!Mod.Save(11),"ambiguous grant replayed");});
Run("instance firebomb and reverse rollback",f=>{Mod.Firebomb();Request("spawn_bounty","duo_bruisers");f.FailAddAt=2;var protectedIds=new List<ulong>();
    f.OnAdd=e=>{if(!Mod.Save(e.Raw))protectedIds.Add(e.Raw);};Sim(f);
    Expect(protectedIds.SequenceEqual(new ulong[]{11,12})&&f.DestroyOrder.SequenceEqual(new ulong[]{12,11})&&f.GoldCalls==0,"partial group escaped");});
Run("instance-only variant, hidden hunt does not publish each frame",f=>{
    Mod.Firebomb();Request("spawn_bounty","reaper_hammer");Sim(f);var snapshot=BountyHuntRuntime.CurrentSnapshot;
    unsafe { Expect(((HumanoidEnemyComponent*)f.GetPointer(new(){Raw=11},3))->OffHandItem.Id.Value==2153780147211191147L &&
        ((HumanoidEnemyComponent*)f.GetPointer(new(){Raw=2},3))->OffHandItem.Id.Value==0,"offhand not instance-local"); }
    Sim(f,1800);Expect(ReferenceEquals(snapshot,BountyHuntRuntime.CurrentSnapshot),"unsubscribed hunt kept publishing");
});
Run("persistent gold refusal is bounded",f=>{Request("spawn_bounty","reaper_hammer");Sim(f);f.Kill(11);f.GoldMode="zero";Sim(f,1800);mod.OnUpdate();
    Expect(f.GoldCalls==5&&f.Gold==0&&!BountyHuntRuntime.CurrentSnapshot.Completed&&MelonLogger.Lines.Count(x=>x.Contains("DISABLED bounty payment"))==1,"unbounded reward attempts");});
Run("failed destroy retains save isolation",f=>{Request("spawn_bounty","duo_bruisers");f.FailSpawnAt=2;f.FailDestroy=true;Sim(f);
    Expect(!Mod.Save(11)&&f.Live.Contains(11)&&BountyHuntRuntime.CurrentSnapshot.TotalTargets==0,"unfiltered partial spawn");f.FailDestroy=false;Sim(f);Expect(Mod.Save(11)&&!f.Live.Contains(11),"did not retry cleanup");});
foreach(string missing in new[]{"index","absent","null","changed","add-failed"})Run("interaction fail closed: "+missing,f=>{
    if(missing=="index")ComponentTypeId.Attachment=-1; f.AttachmentMode=missing;if(missing=="add-failed")f.FailAddAt=1;
    Request("summon_willem");Sim(f);mod.OnUpdate();Expect(!f.Live.Contains(11)&&!MelonLogger.Lines.Any(x=>x.Contains("interaction=verified-zero")),"unsafe Willem announced");});
Run("Willem destroy failure quarantined",f=>{Request("summon_willem");Sim(f);Expect(!Mod.Save(11),"not registered");
    Request("dismiss_willem");f.FailDestroy=true;Sim(f);Expect(!Mod.Save(11)&&f.Live.Contains(11),"filter lost");f.FailDestroy=false;Sim(f);Expect(Mod.Save(11)&&!f.Live.Contains(11),"still live");});
foreach(var order in new[]{"sim-first","main-first","new-world","supersede","menu"})Run("inflight preview: "+order,f=>{
    int creates=ThreadCheck.Created,releases=ThreadCheck.Released,loads=ThreadCheck.Loads;
    f.Context.Missing.Add(BountiesWillemPolicy.NpcWillemGuid);Request("summon_willem");Sim(f);mod.OnUpdate();Expect(ThreadCheck.Loads==loads+1,"load not started");ThreadCheck.Done=true;
    if(order=="new-world"){New();mod.OnUpdate();}
    else if(order=="menu"){ViewFrame.Active.IsDisposed=true;mod.OnUpdate();}
    else if(order=="supersede"){f.Context.Missing.Clear();Mod.ExpireCooldown();Request("summon_willem");Sim(f);mod.OnUpdate();Expect(!Mod.Save(11),"quantum replacement missing");}
    else{Request("dismiss_willem");if(order=="main-first")mod.OnUpdate();Sim(f);mod.OnUpdate();}
    Expect(ThreadCheck.Created==creates&&ThreadCheck.Released==releases+1,"stale load instantiated or not released");});
Run("visible preview recalled after sim consumes",f=>{f.Context.Missing.Add(BountiesWillemPolicy.NpcWillemGuid);ThreadCheck.Done=true;
    int c=ThreadCheck.Created,d=ThreadCheck.Destroyed,r=ThreadCheck.Released;Request("summon_willem");Sim(f);mod.OnUpdate();Request("dismiss_willem");Sim(f);mod.OnUpdate();mod.OnUpdate();
    Expect(ThreadCheck.Created==c+1&&ThreadCheck.Destroyed==d+1&&ThreadCheck.Released==r+1,"preview cleanup not exactly once");});
foreach (bool reset in new[] { false, true }) Run("Hub receipt stays with issuing window; reset=" + reset,f=>{
    var oldWindow = new System.Collections.Concurrent.ConcurrentQueue<string>();
    var nextWindow = new System.Collections.Concurrent.ConcurrentQueue<string>();
    AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key,oldWindow);
    try {
        f.Context.Missing.Add(BountiesWillemPolicy.NpcWillemGuid); Request("summon_willem"); Sim(f); mod.OnUpdate();
        Expect(oldWindow.IsEmpty,"load start was reported as success");
        Mod.ExpireCooldown(); Expect(!ExcavationHubBridge.TryExecuteAction("summon_willem",null),"pending Hub summon was overwritten");
        AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key,nextWindow);
        if(reset) New(); ThreadCheck.Done=true; mod.OnUpdate(); mod.OnUpdate();
        Expect(nextWindow.IsEmpty && oldWindow.Any(x=>x.Contains(reset ? "取消" : "已展示只读模型")),"late result missing or sent to wrong window");
        Expect(oldWindow.Count(x=>x.Contains(reset ? "取消" : "已展示只读模型"))==1,"duplicate terminal receipt");
    } finally { AppDomain.CurrentDomain.SetData(Nrfw.Ui.HubActionReceipt.Key,null); }
});
Run("housing only on demand; failed counts unknown",f=>{Sim(f,1800);Expect(f.BufferCalls==0,"hidden panel scanned");Request("refresh_comfort");Sim(f);
    Expect(f.BufferCalls==1&&HousingComfortRuntime.CurrentSnapshot.CountsByCategory[2]==1,"furniture index/body not read");f.BadBuffer=true;Request("refresh_comfort");Sim(f);
    Expect(HousingComfortRuntime.CurrentSnapshot.CountsByCategory==null,"partial result reported as success");});
Run("1800 continuous frames across reset, stale command and partial rollback",f=>{
    int observed=0;
    for(int frame=0;frame<1800;frame++)
    {
        if(frame==150)f.BadGetter="verified";
        if(frame==157){f.BadGetter="";New();}
        if(frame==300){Request("spawn_bounty","duo_bruisers");New();}
        if(frame==720){f.FailSpawnAt=2;f.FailDestroy=true;Request("spawn_bounty","duo_bruisers");}
        if(frame==722){Expect(!Mod.Save(11),"rollback lost save filter");f.FailDestroy=false;observed++;}
        if(frame==1020){New();f.Hero=ViewFrame.Active.Hero=2;}
        Mod.Sim(f);mod.OnUpdate();
    }
    Expect(observed==1 && f.Spawned==2 && f.GoldCalls==0 && !f.Live.Contains(11) && Mod.Save(11) && MelonLogger.Lines.Count<20,"mixed-session invariant");
});
Run("unload drains and unpatches only its owner",f=>{Harmony.Owners["other"]=7;Request("summon_willem");Sim(f);mod.OnDeinitializeMelon();
    Expect(!ExcavationHubBridge.TryExecuteAction("dismiss_willem",null)&&!Mod.Save(11),"unload released protection too soon");Sim(f);
    Expect(!f.Live.Contains(11)&&Harmony.Owners.Count==1&&Harmony.Owners["other"]==7,"wrong owner cleanup");mod.OnInitializeMelon();New();Sim(f);mod.OnUpdate();
    Expect(Harmony.Owners.Count==2&&Harmony.Owners.Values.Sum()==10,"duplicate patch after reload");mod.OnDeinitializeMelon();Expect(Harmony.Owners.Count==1,"idle unpatch failed");});
Console.WriteLine($"BountiesWillemRuntimeTests: {passed+failed} scenarios, {passed} passed, {failed} failed.");return failed==0?0:1;
