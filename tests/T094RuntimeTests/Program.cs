using BossRematch;
using Il2CppQuantum;
using Il2CppPhoton.Deterministic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SandboxTools;
using B = BossRematch.BossRematchRuntime;
using S = SandboxTools.SandboxToolsMod;

int passed=0;
void Test(string name,Action run){run();Console.WriteLine("PASS: "+name);passed++;}
void Require(bool value){if(!value)throw new Exception("unexpected runtime result");}
var f=new Frame();
Test("late producer, reused hero and increasing frame number",()=>{
    S.NewWorld(); S.Tick(f); var late=S.LatePublish(); Require(S.Queue());
    S.NewWorld(); late(); f.Number=500; S.Tick(f); Require(TeleportAPI.Calls==0 && !S.Origin());
    Require(S.Queue()); S.Tick(f); Require(TeleportAPI.Calls==1);
});
Test("offline unknown -> solo -> second player; role switch",()=>{
    S.NewWorld(); f.World=null; S.Tick(f); Require(!S.Queue()); f.World=new(); S.Tick(f); Require(S.Queue());
    f.Connected=2; S.Tick(f); Require(!S.Queue()); f.Connected=1; S.Tick(f); Require(S.Queue());
    f.Hero.Raw++; S.Tick(f); Require(TeleportAPI.Calls==1);
});
foreach(string fault in new[]{"verified","game","players"}) Test("sandbox 1800 ticks: "+fault,()=>{
    S.NewWorld(); S.Logs.Clear(); f.GetterCalls=0; f.Fault=fault;
    for(int i=0;i<1800;i++){f.Number++;S.Tick(f);}
    Require(f.GetterCalls==30 && S.Logs.Count==2 && S.Logs[0].Contains(" at ") && S.Logs[1].Contains("DISABLED; suppressed=29"));
    f.Fault=""; S.NewWorld(); S.Tick(f);Require(S.Queue());
});
Test("private decode cursor and serializer, following command intact",()=>{
    var b=new BitStream(new byte[]{0,17,0,0,0,1,0},6,1){Reading=true};
    Require(!S.Dispatch(f,b) && b.Position==32);Require(S.Dispatch(f,b) && b.Position==32);
    b=new(new byte[]{17,0},2,0){Reading=true}; Require(S.Dispatch(f,b)&&b.Position==0);
    b.ThrowDone=true; Require(S.Dispatch(f,b)&&b.Position==0);
    b=new(new byte[]{17,0,0,0},4,0){Reading=true,ThrowOnCommit=true};Require(S.Dispatch(f,b)&&b.Position==0);
});
Test("preflight rejection, cull failure rolls back, successful spawn tracked",()=>{
    NpcPreflight.Miss="missing";Require(!S.Spawn(f)&&S.Tracked==0);NpcPreflight.Miss=null;
    SpawningAPI.FailCull=true;try{S.Spawn(f);throw new Exception("expected cull failure");}catch(Exception e) when(e.Message=="cull"){}
    Require(f.Destroyed==1&&S.Tracked==0);SpawningAPI.FailCull=false;Require(S.Spawn(f)&&S.Tracked==1);S.NewWorld();Require(S.Tracked==0);
});
Test("mixed photo flags, mid-apply setter failure",()=>{
    var a=new Il2Cpp.MoonRenderPipelineAsset{UIEnabled=true,ShowRevision=true,WatermarkEnabled=true};
    var lease=new PhotoFlags(a);a.Throw=true;try{lease.Hide();throw new Exception("expected setter failure");}catch(Exception e) when(e.Message=="watermark"){}
    lease.Restore();Require(a.UIEnabled && !a.DebugUIEnabled && a.WatermarkEnabled && a.ShowRevision && !a.ShowServerRegion);
    lease.Hide();Require(!a.UIEnabled && !a.ShowRevision && !a.WatermarkEnabled);lease.Restore();Require(a.ShowRevision && a.UIEnabled && !a.DamageVignetteEnabled);
});
var boss=BossRematchPolicy.OverworldBosses.First(x=>x.SpawnerOverrideGuids.Length!=0);
var d=new BossBattleDirector{StrategyData=new(){Id=new(){Value=boss.PrimaryStrategyGuid}}};
var sp=new BossEnemySpawnerOverride{Guid=new(){Value=boss.SpawnerOverrideGuids[0]}};
void World()=>B.AfterCreateSystems(new Il2CppReferenceArray<SystemBase>());
void Director()=>B.AfterBossBattleDirectorUpdate(d,f);
void Spawner()=>B.AfterBossSpawnerUpdate(sp,f,default,new(){Raw=9});
B.Install(new HarmonyLib.Harmony(),new());
Test("director veto before spawner in either tick order",()=>{
    World(); d.State=BossBattleState.Pending; Director(); Spawner();Require(B.RequestManualReset(boss.Key,false));Spawner();Director();Spawner();Require(sp.Spawns==0 && d.Resets==0);
    Require(B.RequestManualReset(boss.Key,true));Spawner();Require(sp.Spawns==0);Director();Spawner();Spawner();Require(d.Resets==1 && sp.Spawns==1);
});
Test("stale boss request across create and across hero change",()=>{
    Require(B.RequestManualReset(boss.Key,true)); World();f.Number+=500;Director();Spawner();Require(d.Resets==1 && sp.Spawns==1);
    Require(B.RequestManualReset(boss.Key,true));f.Hero.Raw++;Director();Require(d.Resets==1);
});
Test("approved reset invalidated on loss of solo permission",()=>{
    Spawner();Require(B.RequestManualReset(boss.Key,true));Director();f.Connected=2;Spawner();f.Connected=1;Spawner();Require(sp.Spawns==1);
});
Test("boss 1800 ticks: failing director isolated from healthy spawner, new world re-arms",()=>{
    World();BossRematchLog.Logs.Clear();var bad=new Frame{Fault="verified"};
    for(int i=0;i<1800;i++){bad.Number++;B.AfterBossBattleDirectorUpdate(d,bad);Spawner();}
    Require(bad.GetterCalls==30 && BossRematchLog.Logs.Count==2 && BossRematchLog.Logs.Last().Contains("DISABLED; suppressed=29"));
    Require(B.GetStatus(boss.Key).SpawnerLoaded && !B.GetStatus(boss.Key).DirectorLoaded);World();Require(B.GetStatus(boss.Key)==null);Director();Require(B.GetStatus(boss.Key).DirectorLoaded);
});
Test("slow motion restores exact baseline on hidden page and focus loss",()=>{
    UnityEngine.Time.timeScale=0.75f;S.Slow();S.Safety(true);Require(UnityEngine.Time.timeScale==0.25f);S.Safety(false);Require(UnityEngine.Time.timeScale==0.75f);
    UnityEngine.Time.timeScale=0.5f;S.Slow();UnityEngine.Application.isFocused=false;S.Safety(true);Require(UnityEngine.Time.timeScale==0.5f);UnityEngine.Application.isFocused=true;
});
Test("OnInit empty host, rejected action, repeated init, reused address and teardown",()=>{
    var move=BossRematchPolicy.DeletedBossMoves[0]; long host=move.TargetControllerGuids[0]; var rm=f.Context.ResourceManager;
    var cfg=new BossRematchConfig(); MoveInjectionRuntime.Install(new(),cfg);
    var c=new AiControllerData();rm[host]=c;MoveInjectionRuntime.Init(f);
    int index=move.TargetGroupIndices[0];
    void Groups(AiControllerData a){a.ActionList.ActionGroups=new(index+1);for(int i=0;i<=index;i++)a.ActionList.ActionGroups[i]=new();}
    Groups(c); MovePreflight.Safe=false;MoveInjectionRuntime.Init(f);Require(c.ActionList.ActionGroups[index].Actions.Length==0);
    MovePreflight.Safe=true;MoveInjectionRuntime.Init(f);MoveInjectionRuntime.Init(f);
    var g=c.ActionList.ActionGroups[index]; Require(g.Actions.Items.Count(a=>a.Data.Id.Value==move.ActionGuid)==1);
    var other=new Il2CppQuantum.AiControl.ActionSelection();g.Actions=new(){Items=g.Actions.Items.Append(other).ToArray()};
    B.BeforeGameDestroy();Require(g.Actions.Length==1 && ReferenceEquals(other,g.Actions[0]));
    World();var c2=new AiControllerData{Pointer=c.Pointer};Groups(c2);rm[host]=c2;
    f.World.IsOffline=false;MoveInjectionRuntime.Init(f);Require(c2.ActionList.ActionGroups[index].Actions.Length==0);
    f.World.IsOffline=true;MoveInjectionRuntime.Init(f);Require(c2.ActionList.ActionGroups[index].Actions.Items.Any(a=>a.Data.Id.Value==move.ActionGuid));
});
Test("1800-frame replay: A -> menu -> B, delayed UI publication and rearmed circuit",()=>{
    int initial=TeleportAPI.Calls; Action delayed=null; S.NewWorld();
    for(int i=0;i<1800;i++)
    {
        f.Number=i; f.Fault=i>=300 && i<900 ? "verified" : "";
        if(i==299) delayed=S.LatePublish();
        if(i==900){S.NewWorld();delayed();}
        S.Tick(f);
        if(i==1200)Require(S.Queue());
    }
    Require(TeleportAPI.Calls==initial+1 && !Nrfw.HookFaults.Disabled("AfterEndOfFrame"));
});
Console.WriteLine($"T094 runtime scenarios: {passed}/{passed} PASS");
