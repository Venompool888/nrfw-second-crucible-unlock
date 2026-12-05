using System.Reflection;
using WorldEvents;
using Il2CppQuantum;
using Il2Cppframeworks.weather;
using Il2CppMoon.Forsaken.Events;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;

unsafe class Program
{
    delegate void Loot(Frame f, ref FP amount);
    static T Hook<T>(string name) where T:Delegate => typeof(WorldEventsRuntime).GetMethod(name, BindingFlags.Static|BindingFlags.NonPublic)!.CreateDelegate<T>();
    static void Check(bool value, string assertion) { if(!value) throw new Exception(assertion); }
    static void Call(string name, params object[] args) => typeof(WorldEventsRuntime).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,args);
    static int Main()
    {
        var logs = new List<string>();
        Check(WorldEventsRuntime.Install(logs.Add),"install");
        var tick=Hook<Action<GameSystem,Frame>>("AfterGameSystemUpdate"); var loot=Hook<Loot>("AfterGetLootCountModifier");
        var view=Hook<Action<WeatherManager,Frame>>("AfterWeatherManagerTick"); var dispose=Hook<Action<WeatherManager>>("BeforeWeatherManagerDispose");
        GameData data=default; data.TimeOfDayRange.RawValue=65536*24;
        var system=new GameSystem(); var f=new Frame{GameComponent=&data};
        f.Game.Frames.Verified=f;
        void Setup()=>Call("AfterCreateSystems",new Il2CppReferenceArray<SystemBase>());
        void Tick()=>tick(system,f);
        void Pump(int n=1) { for(int i=0;i<n;i++) WorldEventsRuntime.PumpMainThread(); }
        bool Logged(string text)=>logs.Any(s=>s.Contains(text));
        int passed=0,failed=0;
        void Scenario(string name, Action test) { try { Setup(); WorldEventsRuntime.LoadInitialConfig(new()); test(); Console.WriteLine("PASS: "+name); passed++; } catch(Exception e) { Console.WriteLine("FAIL: "+name+" "+e.Message); failed++; } }
        Scenario("predicted -> verified",()=>{Tick(); WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Noon); int before=logs.Count; f.Verified=false; Tick(); Pump(); Check(!logs.Skip(before).Any(s=>s.Contains("jumped clock")),"prediction consumed jump"); f.Verified=true; Tick(); Pump(); Check(Logged("jumped clock"),"verified did not consume");});
        Scenario("1800 ticks: throwing getter, independent loot, session and stale request",()=>{
            f.Verified=true; Tick(); WorldEventsRuntime.UpdateConfig(c=>c.LootCountMultiplier=2); f.ThrowVerified=true; int start=logs.Count;
            for(int i=0;i<1800;i++) {
                if(i==900) { f.ThrowVerified=false; Setup(); Check(!WorldEventsRuntime.Telemetry.HasSimulation,"old telemetry"); Tick(); WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dusk); Setup(); Tick(); }
                Tick(); FP result=new(){RawValue=65536}; loot(f,ref result); Check(result.RawValue==131072,"independent loot"); Pump();
            }
            var lines=logs.Skip(start).ToArray(); Check(lines.Count(s=>s.Contains("DISABLED"))==1 && lines.Any(s=>s.Contains("suppressed=")) && lines.Any(s=>s.Contains("verified getter")) && lines.Length<30,"breaker/log bound"); Check(!lines.Any(s=>s.Contains("jumped clock")) && lines.Any(s=>s.Contains("DROP")),"old request crossed reset"); Check(WorldEventsRuntime.Telemetry.HasSimulation,"session did not recover"); });
        Scenario("role/online guard",()=>{Tick(); WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dawn); f.Hero++; int start=logs.Count; Tick(); Pump(); WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dawn); f.Game.IsOffline=false; Tick(); f.Game.IsOffline=true; Tick(); Pump(); Check(!logs.Skip(start).Any(s=>s.Contains("jumped clock")),"role/online replay");});
        Scenario("calendar delayed DB, replacement, online removal",()=>{Tick(); WorldEventsRuntime.UpdateConfig(c=>c.EventSpawnTags="one,two"); EventCalendarService.ActiveDatabase=null; Pump(120); var a=EventCalendarService.ActiveDatabase=new(); Pump(120); Check(a.Events.Count==1,"lost registration"); var b=EventCalendarService.ActiveDatabase=new(); Pump(120); Check(a.Events.Count==0 && b.Events.Count==1,"DB identity"); f.Game.IsOffline=false; Tick(); Pump(120); Check(b.Events.Count==0,"online retained event"); f.Game.IsOffline=true;});
        Scenario("view ownership, replacement, stale dispose and restore",()=>{Tick(); var a=new WeatherManager(); var b=new WeatherManager(); b.CurrentWeather.Temperature=17; b.CurrentWeather.CloudCover=3; WorldEventsRuntime.RequestApplyWeatherPreset("weather_storm"); Tick(); view(a,f); view(b,f); dispose(a); Check(!b.AllowCycling,"not applied"); WorldEventsRuntime.RequestRestoreRegionDefault(); Task.Run(Tick).Wait(); Check(!b.AllowCycling,"simulation touched view"); Pump(120); Check(b.AllowCycling && b.ForceDynamicWeather && b.CurrentWeather.Temperature==17 && b.CurrentWeather.CloudCover==3,"view rollback incomplete");});
        Scenario("difficulty and shared configs restored on exit",()=>{f.RuntimeConfig.User.RealmDifficultyOverride=RealmDifficulty.Easy; WorldEventsRuntime.UpdateConfig(c=>{c.RealmDifficulty=2;c.DifficultyOverrideEnabled=true;c.AllowNegativeStamina=true;}); Tick(); Check(f.Difficulty==RealmDifficulty.Hard && f.SimulationConfig.Stats.AllowNegativeStamina,"not applied"); WorldEventsRuntime.RequestRestoreVanillaDifficulty(); Tick(); Check(f.Difficulty==RealmDifficulty.MediumPathOfCinders && f.RuntimeConfig.User.RealmDifficultyOverride==RealmDifficulty.Easy,"user override not restored"); Call("BeforeGameDestroy",f.Game); Pump(); Check(!f.SimulationConfig.Stats.AllowNegativeStamina && !WorldEventsRuntime.Telemetry.HasSimulation,"menu retained state");});
        Scenario("hot loot has zero steady-state managed allocation",()=>{WorldEventsRuntime.UpdateConfig(c=>c.LootCountMultiplier=2); FP amount=default; for(int i=0;i<100;i++) loot(f,ref amount); long start=GC.GetAllocatedBytesForCurrentThread(); for(int i=0;i<1800;i++){amount.RawValue=65536;loot(f,ref amount);} Check(GC.GetAllocatedBytesForCurrentThread()==start,"hot allocations");});
        Scenario("steady configuration does not allocate on unsampled simulation ticks",()=>{
            for(int i=0;i<20;i++) Tick();
            long start=GC.GetAllocatedBytesForCurrentThread(); for(int i=0;i<9;i++) Tick();
            long bytes=GC.GetAllocatedBytesForCurrentThread()-start; Check(bytes==0,$"unsampled frame allocated {bytes} bytes"); });
        Scenario("atomic telemetry and immutable config under concurrent read",()=>{
            var ready=new ManualResetEventSlim(); int done=0, reads=0;
            var reader=Task.Run(()=>{ ready.Set(); do { var t=WorldEventsRuntime.Telemetry; var c=WorldEventsRuntime.Settings;
                Check(!t.HasSimulation || t.WeatherEnum==t.RealmDifficulty,"mixed telemetry");
                Check(c.XpMultiplier==c.LootCountMultiplier,"mixed config"); reads++;
            } while(Volatile.Read(ref done)==0); });
            ready.Wait();
            try { for(int i=0;i<1800;i++) { int bit=(i/10)%2; f.GameComponent->Weather=(WeatherType)bit; f.Difficulty=(RealmDifficulty)bit;
                if(i%10==0) WorldEventsRuntime.UpdateConfig(c=>c.LootCountMultiplier=c.XpMultiplier=bit+1); Tick(); }
            } finally { Volatile.Write(ref done,1); reader.GetAwaiter().GetResult(); }
            Check(reads>0,"no reader"); });
        Scenario("disabled director rolls back speed, flags and weather before serializer",()=>{
            f.GameComponent->Flags=0; f.GameComponent->Weather=WeatherType.Clear; f.GameComponent->TimeOfDaySpeed.RawValue=1234;
            var speed=Hook<Action<Frame>>("BeforeUpdateTimeOfDay"); Tick();
            WorldEventsRuntime.UpdateConfig(c=>{c.DisableHitReactions=true;c.FreezeTime=true;c.WeatherPresetId="weather_storm";c.WeatherOverrideEnabled=true;}); speed(f); Tick();
            Check((int)f.GameComponent->Flags!=0 && f.GameComponent->TimeOfDaySpeed.RawValue==0 && f.GameComponent->Weather==WeatherType.Storm,"override missing");
            WorldEventsRuntime.UpdateConfig(c=>c.EnableDirector=false); Tick();
            Check((int)f.GameComponent->Flags==0 && f.GameComponent->TimeOfDaySpeed.RawValue==1234 && f.GameComponent->Weather==WeatherType.Clear,"director off failed rollback");
            WorldEventsRuntime.UpdateConfig(c=>c.EnableDirector=true); speed(f); Tick(); Call("BeforeGameDestroy",f.Game);
            Check((int)f.GameComponent->Flags==0 && f.GameComponent->TimeOfDaySpeed.RawValue==1234 && f.GameComponent->Weather==WeatherType.Clear,"destroy did not restore last verified frame"); });
        Scenario("null game revokes pending jump; late destroy cannot clear live session",()=>{
            Tick(); var live=f.Game; WorldEventsRuntime.RequestClockJump(ClockJumpTarget.Dusk); f.Game=null; Tick(); f.Game=live;
            Call("BeforeGameDestroy",new MoonQuantumGame()); int start=logs.Count; for(int i=0;i<12;i++) Tick(); Pump();
            Check(WorldEventsRuntime.Telemetry.HasSimulation && !logs.Skip(start).Any(s=>s.Contains("jumped clock")),"stale permission or stale destroy"); });
        Console.WriteLine($"WorldEventsRuntimeTests: {passed} passed, {failed} failed."); return failed==0?0:1;
    }
}
