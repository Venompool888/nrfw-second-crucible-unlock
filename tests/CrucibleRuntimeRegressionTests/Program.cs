using System.Reflection;
using CrucibleUnlock;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using P = CrucibleUnlock.FifthTrialPolicy;

int checks=0;
void Check(bool ok,string message){ if(!ok)throw new Exception(message);++checks; }
void Call(Type t,string name,params object[] args)=>t.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,args);
var f=new Frame(); f.Game.Pointer=(IntPtr)123;
var assets=f.Context.ResourceManager.Assets;
void Add(long guid,AssetObject a){a.Guid=new(){Value=guid};assets[guid]=a;}
Add(P.FifthPlaylistGuid,new InfiniteDungeonPlaylist{PlaylistType=4,SpawnPoint=P.SpawnPointGuid,Entries=new(){new(){SpecificFloor=P.BossFloorGuid,Nuggets=new Ref[]{P.BossRushHordeNuggetGuid}},new(){RandomizedFromType=true,FloorType=4}}});
Add(P.BossFloorGuid,new InfiniteDungeonFloorData());Add(P.BossRushHordeNuggetGuid,new NuggetData());Add(P.SpawnPointGuid,new WorldSpawnPointData());Add(P.RuleDirectorStrategyGuid,new InfiniteDungeonHordePlaylistRuleDirectorStrategyData());Add(P.WaveSpawnerDataGuid,new EnemyWaveSpawnerData());
foreach(var d in P.BossDirectors) Add(d.StrategyGuid,new BossBattleDirectorStrategyData{ZoneGuid=d.ZoneGuid});
var arena=new InfiniteDungeonFloorData();Add(ArenaF1Policy.ArenaF1FloorGuid,arena);
var boon=new BoonData();Add(HiddenBoonPolicy.Whitelist[0].Guid,boon);
string isolation="pending";
CrucibleExpansionRuntime.Configure(new(){EnableFifthTrial=true,EnableArenaF1=true,EnableHiddenBoons=true});
CrucibleExpansionRuntime.Install(()=>isolation=="ready");FifthTrialEntry.Install(CrucibleExpansionRuntime.ResolveReadyFifthPlaylist,_=>{},_=>{});
void Begin()=>Call(typeof(TrialSession),"Begin",f);
void Init()=>Call(typeof(CrucibleExpansionRuntime),"AfterInit",f);
bool Ready()=>CrucibleExpansionRuntime.ResolveReadyFifthPlaylist(f)!=null;
Begin();Init();Check(!Ready() && (int)arena.FloorType==0 && boon.Weight.RawValue==0,"pending wrote expansion assets");
isolation="failed";Call(typeof(CrucibleExpansionRuntime),"DeferredInit",f);Check(!Ready() && (int)arena.FloorType==0,"failed gate opened");
isolation="ready";Call(typeof(CrucibleExpansionRuntime),"DeferredInit",f);Check(Ready() && (int)arena.FloorType==2 && boon.Weight.RawValue>0,"deferred ready not applied");
var storage=f.InstanceDataStorage;f.InstanceDataStorage=null;Init();Check(!Ready(),"missing storage approved");f.InstanceDataStorage=storage;Init();Check(Ready(),"storage retry failed");
var saved=assets[P.ExecutionerStrategyGuid];assets.Remove(P.ExecutionerStrategyGuid);Check(!Ready(),"current frame lacks director");assets[P.ExecutionerStrategyGuid]=saved;Check(!Ready(),"failed proof still published");Init();Check(Ready(),"retry did not verify");
Begin();assets.Remove(P.ExecutionerStrategyGuid);Init();Check(!Ready(),"same addresses after failed OnInit");assets[P.ExecutionerStrategyGuid]=saved;Init();Check(Ready(),"new epoch did not open");
var director=new InfiniteDungeonHordePlaylistRuleDirector();f.Identities[8]=P.WaveSpawnerInstanceGuid;f.Identities[9]=123;f.Identities[10]=P.WaveSpawnerInstanceGuid;
void Floor()=>Call(typeof(FifthTrialEntry),"AfterHordeFloorStarted",director,f,0);
bool nativeCompletes=false;
void Wave(int n,ulong e,bool final=false){object[] args={director,f,(EntityRef)e,n,new QBoolean{Value=final},false};
    bool run=(bool)typeof(FifthTrialEntry).GetMethod("BeforeHordeWaveCleared",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,args)!;
    if(run && final && nativeCompletes) InfiniteDungeonAPI.FinishCurrentRoom(f);
    Call(typeof(FifthTrialEntry),"AfterHordeWaveCleared",f,args[5]);}
Floor();for(int i=0;i<6;i++)Wave(i,8);++f.RunStart;Wave(6,8,true);Check(f.Finishes==0,"another run reused prior progress");
Floor();for(int i=0;i<7;i++)Wave(0,8);Check(f.Finishes==0,"seven duplicate notifications");
for(int i=1;i<6;i++)Wave(i,8);Wave(5,8);Wave(6,9,true);Wave(6,10,true);Wave(6,8,false);Check(f.Finishes==0,"foreign spawner, duplicate or missing final flag");
f.IsVerified=false;Wave(6,8,true);Check(f.Finishes==0,"prediction advanced ledger");f.IsVerified=true;Wave(6,8,true);Wave(6,8,true);Check(f.Finishes==1,"valid final must finish exactly once");
nativeCompletes=true;f.Finished=false;Floor();Wave(0,8);Wave(6,8,true);Check(f.Finishes==1,"premature final reached native completion");
for(int i=1;i<7;i++) Wave(i,8,i==6);Check(f.Finishes==2,"native completed without double settlement");
nativeCompletes=false;f.Finishes=1;f.Finished=false;Floor();Wave(0,8);Begin();Init();for(int i=1;i<7;i++)Wave(i,8,i==6);Check(f.Finishes==1,"cross-session completion");
Floor();for(int i=0;i<6;i++)Wave(i,8);isolation="failed";Wave(6,8,true);Check(f.Finishes==1 && !FifthTrialEntry.Enabled && !Ready(),"runtime gate failure");
BowgunInputRepair.Route(f,1);Check(BowgunInputRepair.Match(f,2,1,true),"matching route");Check(!BowgunInputRepair.Match(f,2,3,true)&&!BowgunInputRepair.Match(f,2,1,false)&&!BowgunInputRepair.Match(f,3,1,true),"other hero, hand or item");f.Item=3;Check(!BowgunInputRepair.Match(f,2,1,true),"unequipped old item");f.Item=2;Begin();Check(!BowgunInputRepair.Match(f,2,1,true),"same raws in next epoch");
BowgunInputRepair.Route(f,1);
var kb=new QuantumLocalInputSource{m_revisedInput=new RevisedInput{Style=CurrentInputStyle.KeyboardAndMouse},m_input=new Input{GameplayInputSent=true}};
BowgunInputRepair.EnableKeyboard(true);BowgunInputRepair.Poll(kb,f);Check(kb.m_input.Attack && kb.m_input.Offhand && (int)kb.m_input.Modifiers==2048 && BowgunInputRepair.Match(f,2,1,true),"keyboard input not committed to native value field");
kb.m_input=new Input{GameplayInputSent=true};kb.m_cancellingMenu=true;BowgunInputRepair.Poll(kb,f);Check(!kb.m_input.Attack && !BowgunInputRepair.Match(f,2,1,true),"menu did not cancel");
kb.m_cancellingMenu=false;kb.m_revisedInput.CinematicLock=true;BowgunInputRepair.Poll(kb,f);Check(!kb.m_input.Offhand,"cinematic route");
kb.m_revisedInput.CinematicLock=false;f.Armament=13;BowgunInputRepair.Poll(kb,f);Check(!kb.m_input.Attack && (int)kb.m_input.Modifiers==0,"foreign offhand input mutated");
f.Armament=BowgunInputPolicy.ArmamentGuid;BowgunInputRepair.EnableKeyboard(false);BowgunInputRepair.Poll(kb,f);Check(!kb.m_input.Attack,"disabled keyboard extension routed");
var pad=new RevisedInput();var original=new InvalidOperationException("original");
try{BowgunInputRepair.Hud(f,1,()=>{Check(!BowgunInputRepair.Read(pad)&&BowgunInputRepair.Read(pad,3),"HUD read scope");BowgunInputRepair.Hud(f,4,()=>Check(BowgunInputRepair.Read(pad),"nested foreign hero"));Check(!BowgunInputRepair.Read(pad),"nested scope restoration");throw original;});}catch(Exception e){Check(ReferenceEquals(e,original),"original exception lost");}
Check(BowgunInputRepair.Read(pad),"normal input suppressed after throw");int before=TrialRepairLog.Records.Count;pad.Broken=true;BowgunInputRepair.Hud(f,1,()=>{for(int i=0;i<600;i++)Check(BowgunInputRepair.Read(pad),"getter exception leaked or suppressed");});Check(TrialRepairLog.Records.Count-before<=3,"getter errors flooded log");
EchoCapRepair.Install(); InfiniteDungeonAPI.Source=TrialRepairPolicy.PlaylistGuid;
void Raise(ulong e){f.Caps[e]=16;Call(typeof(EchoCapRepair),"BeforeRoll",f,(EntityRef)e);}void Restore()=>Call(typeof(EchoCapRepair),"AfterRunStatus",f,false);
Raise(1);Raise(2);Check(f.Caps[1]==2000&&f.Caps[2]==2000,"verified caps not raised");f.Dead.Add(1);Restore();Check(f.Caps[1]==2000&&f.Caps[2]==16,"dead entity prevented restore");Raise(2);Begin();Restore();Check(f.Caps[2]==2000,"stale restore in another generation");f.IsVerified=false;Raise(3);Check(f.Caps[3]==16,"prediction retained mutation");
before=TrialRepairLog.Records.Count;
for(int i=0;i<10;i++){var w=new WeaponStaticData();BowgunInputRepair.Class(w);Check((int)w.Class==21,"class writes stopped at log budget");}
var foreign=new WeaponStaticData{Class=(WeaponClass)9};BowgunInputRepair.Class(foreign);Check((int)foreign.Class==9 && TrialRepairLog.Records.Count-before==8,"foreign class or unbounded logging");
boon.Weight=Il2CppPhoton.Deterministic.FP.FromRaw(123);f.IsVerified=true;Call(typeof(CrucibleExpansionRuntime),"DeferredInit",f);
Check((int)arena.FloorType==0 && boon.Weight.RawValue==123,"revocation failed or overwrote third-party weight");
var budget=new VisualCloneAttempt();int built=0,destroyed=0;
for(int t=0;t<3600;t+=16) if(budget.TryBegin(t)) { ++built; try {VisualCloneAttempt.Prepare(new object(), _=>throw new InvalidOperationException(), _=>++destroyed);}catch(InvalidOperationException){} }
Check(built==3 && destroyed==built,"clone failure leaked or retried every render frame");int puts=0; bool applied=false;
Check(!AssetWritePolicy.Ensure(()=>applied,()=>++puts),"failed write reported success");
try {AssetWritePolicy.Ensure(()=>applied,()=>{++puts;applied=true;throw new InvalidOperationException();});}catch(InvalidOperationException){}
Check(AssetWritePolicy.Ensure(()=>applied,()=>++puts)&&puts==2,"partial write duplicated on retry");
Console.WriteLine($"PASS: {checks} real-source runtime assertions; managed fakes only.");
