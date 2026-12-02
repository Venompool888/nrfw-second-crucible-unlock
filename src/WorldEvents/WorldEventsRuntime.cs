using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Il2Cppframeworks.weather;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Events;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace WorldEvents
{
    internal sealed record RuntimeTelemetrySnapshot(bool HasSimulation, bool IsOffline, int RealmDifficulty,
        int VanillaRealmDifficulty, string Clock24, string PersistentClock, int TimeOfDayEnum, float TimeSpeed,
        int WeatherEnum, bool HasWeatherManager, int CalendarEventCount, string RegionName, int ExperienceScaledCount, int LootScaledCount)
    {
        internal static readonly RuntimeTelemetrySnapshot Empty = new(false,false,1,1,"--:--","--:--",0,1,0,false,0,"未知区域",0,0);
    }

    internal static unsafe partial class WorldEventsRuntime
    {
        internal enum Site { Frame, Time, Frozen, Difficulty, Weather, Rules, Telemetry, Experience, Loot, CalendarXp, Tags, Calendar,
            View, ViewRestore, Dispose, Setup, End, Update, Gui, Hotkey, Commands, DifficultyRestore, RulesRestore, WeatherRestore, Count }
        private static HookFailures[] NewGuards()
        {
            var guards = new HookFailures[(int)Site.Count];
            for (int i=0; i<guards.Length; i++) guards[i]=new();
            return guards;
        }
        private static volatile HookFailures[] _guards = NewGuards();
        internal static HookFailures Guard(Site site) => _guards[(int)site];
        internal static void Failed(Site site, Exception error)
        {
            try { var line = Guard(site).Fail(site.ToString(), error); if (line != null) Log(line); } catch { }
        }
        private static readonly ConcurrentQueue<string> Messages = new();
        private static Action<string> _log;
        private static void Log(string message) { if (Messages.Count < 256) Messages.Enqueue(message); }
        private static void Flush() { while (Messages.TryDequeue(out var line)) { try { _log?.Invoke(line); } catch { } } }
        private static HarmonyLib.Harmony _harmony;
        private static volatile bool _installed, _unloading;
        private static int _mainThread;
        public static bool IsInstalled => _installed;
        private static readonly object ConfigLock = new();
        private static volatile DirectorSettings _settings = new(new());
        internal static DirectorSettings Settings => _settings;
        public static WorldEventsConfig SnapshotConfig() => _settings.Edit();
        public static void LoadInitialConfig(WorldEventsConfig cfg) { lock (ConfigLock) _settings = new(cfg); }
        public static void UpdateConfig(Action<WorldEventsConfig> edit)
        {
            lock (ConfigLock) { var draft = _settings.Edit(); edit(draft); _settings = new(draft); }
        }
        private static volatile RuntimeTelemetrySnapshot _telemetry = RuntimeTelemetrySnapshot.Empty;
        public static RuntimeTelemetrySnapshot Telemetry => _telemetry;
        private static volatile DirectorSession _session = new(0,false,0);
        private static volatile bool _started;
        private static MoonQuantumGame _game;
        private enum ActionKind { Jump, Preset, Region, Difficulty, Reset }
        private sealed record Command(DirectorSession Source, ActionKind Kind, ClockJumpTarget Jump, WeatherPresetDefinition Preset);
        private static readonly ConcurrentQueue<Command> Requests = new();
        private static void Queue(ActionKind kind, ClockJumpTarget jump = default, WeatherPresetDefinition preset = default)
        {
            var session = _session;
            if (!session.Accepts(session) || Requests.Count >= 64) { Log($"[world-events] DROP {kind} epoch={session.Epoch} offline={session.Offline} hero={session.Hero}"); return; }
            Requests.Enqueue(new(session, kind, jump, preset));
        }
        public static void RequestClockJump(ClockJumpTarget target) => Queue(ActionKind.Jump,target);
        public static void RequestApplyWeatherPreset(string id)
        {
            var preset=WorldEventsPolicy.GetWeatherPreset(id);
            if (preset.Kind==WeatherPresetKind.RegionDefault) RequestRestoreRegionDefault(); else Queue(ActionKind.Preset,preset:preset);
        }
        public static void RequestRestoreRegionDefault() => Queue(ActionKind.Region);
        public static void RequestRestoreVanillaDifficulty() => Queue(ActionKind.Difficulty);
        public static void RequestResetAllToVanilla() => Queue(ActionKind.Reset);
        private static int _saveRequested;
        internal static bool TakePreferenceSave() => Interlocked.Exchange(ref _saveRequested,0)!=0;

        public static bool Install(Action<string> log)
        {
            _mainThread=Environment.CurrentManagedThreadId; _log=log;
            _harmony=new HarmonyLib.Harmony("NRFW.WorldEvents");
            try
            {
                Patch(typeof(SystemSetup), nameof(SystemSetup.CreateSystems), new[] { typeof(RuntimeConfig),typeof(SimulationConfig) }, postfix:nameof(AfterCreateSystems), returns:typeof(Il2CppReferenceArray<SystemBase>));
                Patch(typeof(MoonQuantumGame), "OnDestroy", Type.EmptyTypes, prefix:nameof(BeforeGameDestroy));
                Patch(typeof(GameSystem), nameof(GameSystem.Update), new[]{typeof(Frame)}, postfix:nameof(AfterGameSystemUpdate));
                Patch(typeof(GameSystem), nameof(GameSystem.UpdateTimeOfDay), new[]{typeof(Frame)}, prefix:nameof(BeforeUpdateTimeOfDay),postfix:nameof(AfterUpdateTimeOfDay));
                Patch(typeof(PayloadsSystem.ExperiencePayloadSystem),nameof(PayloadsSystem.ExperiencePayloadSystem.ResolveRequest),new[]{typeof(Frame),typeof(PayloadRequestMeta).MakeByRefType(),typeof(ExperiencePayloadRequest).MakeByRefType()},prefix:nameof(BeforeExperienceResolve),returns:typeof(PayloadResponse));
                Patch(typeof(LootSystem),nameof(LootSystem.GetLootCountModifier),new[]{typeof(Frame),typeof(EntityRef)},postfix:nameof(AfterGetLootCountModifier),returns:typeof(FP));
                Patch(typeof(EventCalendarService),nameof(EventCalendarService.GetActiveXpMultiplier),new[]{typeof(Il2CppSystem.DateTime)},postfix:nameof(AfterGetActiveXpMultiplier),returns:typeof(int));
                Patch(typeof(EventCalendarService),nameof(EventCalendarService.IsEventActive),new[]{typeof(string),typeof(Il2CppSystem.DateTime)},postfix:nameof(AfterIsEventActive),returns:typeof(bool));
                Patch(typeof(WeatherManager),nameof(WeatherManager.Tick),new[]{typeof(ViewFrame),typeof(Frame)},postfix:nameof(AfterWeatherManagerTick));
                Patch(typeof(WeatherManager),nameof(WeatherManager.Dispose),new[]{typeof(ViewFrame)},prefix:nameof(BeforeWeatherManagerDispose));
                _installed=true; _unloading=false;
                Log($"[world-events] installed {WorldEventsPolicy.Hooks.Length} Harmony hooks cleanly"); Flush(); return true;
            }
            catch(Exception e) { _harmony.UnpatchSelf(); _installed=false; Log("[world-events] DISABLED install: "+e); Flush(); return false; }
        }
        private static void Patch(Type target, string name, Type[] args, string prefix=null, string postfix=null, Type returns=null)
        {
            const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
            var method=target.GetMethod(name,flags,null,args,null);
            if(method==null || method.ReturnType!=(returns??typeof(void))) throw new MissingMethodException(target.FullName,name);
            HarmonyMethod Callback(string n) => n==null ? null : new HarmonyMethod(typeof(WorldEventsRuntime).GetMethod(n,BindingFlags.NonPublic|BindingFlags.Static) ?? throw new MissingMethodException(n));
            _harmony.Patch(method,prefix:Callback(prefix),postfix:Callback(postfix));
        }
        public static void Uninstall()
        {
            _unloading=true;
            try { ReleaseView(); } catch(Exception e) { Failed(Site.ViewRestore,e); }
            try { RemoveCalendar(); } catch(Exception e) { Failed(Site.Calendar,e); }
            // No frame or writable simulation config crosses onto the loader thread.
            if (!_started) FinishUnload();
            Flush();
        }
        private static void FinishUnload() { _installed=false; _harmony?.UnpatchSelf(); }
        private static void PublishMode(bool offline, ulong hero)
        {
            var s=_session;
            if(s.Offline!=offline || s.Hero!=hero) _session=new(s.Epoch,offline,hero);
        }
        private static void DropPending(string reason)
        {
            while(Requests.TryDequeue(out var request)) Log($"[world-events] DROP {request.Kind} epoch={request.Source.Epoch} reason={reason}");
        }
        private static void ResetSessionBaselines(bool start)
        {
            _session=new(_session.Epoch+1,false,0); _started=start; _game=null;
            DropPending("session"); _telemetry=RuntimeTelemetrySnapshot.Empty;
            _guards=NewGuards(); _experienceScaledCount=_lootScaledCount=_telemetryTicks=0;
            _baseline=false; _regionRequested=_difficultyApplied=_weatherApplied=_speedApplied=false; _frozen=-1;
            _vanillaDifficulty=RealmDifficulty.MediumPathOfCinders;
            _hasView=false; _calendarCount=0;
            DifficultyFlag.ResetSession(); HitFlag.ResetSession();
            RestoreShared();
            Log($"[world-events] session epoch={_session.Epoch} started={start} baselines reset");
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            try { if (Nrfw.ProcessLifetime.IsQuitting) return; if (_installed && __result!=null) { ResetSessionBaselines(!_unloading); if (_unloading) FinishUnload(); } }
            catch(Exception e) { Failed(Site.Setup,e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeGameDestroy(MoonQuantumGame __instance)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_installed || __instance == null || _game == null || _game.Pointer != __instance.Pointer) return;
                try
                {
                    var last = __instance.Frames?.Verified;
                    if (last != null && last._globals != null && last.IsVerified && last.Game?.Pointer == __instance.Pointer)
                    {
                        var data = last.GameComponent;
                        if (data != null) RestoreFrame(last, data);
                    }
                }
                finally { ResetSessionBaselines(false); if (_unloading) FinishUnload(); }
            }
            catch(Exception e) { Failed(Site.End,e); }
        }
        private static bool IsFrameOffline(Frame frame) => frame?.Game?.IsOffline == true;
        private static bool Active(Site site) => _installed && !_unloading && _started && !Guard(site).Disabled;
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGameSystemUpdate(GameSystem __instance, Frame __0)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_installed || !_started || Guard(Site.Frame).Disabled && !_unloading) return;
                FrameTick(__instance,__0); Guard(Site.Frame).Success();
            }
            catch(Exception e) { PublishMode(false,0); DropPending("frame unavailable"); Failed(Site.Frame,e); }
        }
        private static void FrameTick(GameSystem system, Frame f)
        {
            if (f==null || f._globals==null || system==null) { PublishMode(false,0); DropPending("no frame"); return; }
            bool offline=IsFrameOffline(f);
            if (!offline) { PublishMode(false,0); DropPending("not offline"); }
            if (!f.IsVerified) return;
            var data=f.GameComponent;
            if(data==null) { PublishMode(false,0); DropPending("no game data"); return; }
            // A temporarily unavailable getter revokes permission, not the identity used by teardown.
            var owner = f.Game;
            if (owner != null && _game != null && owner.Pointer != _game.Pointer) return;
            if (owner != null) _game = owner;
            if (_unloading) { RestoreFrame(f,data); ResetSessionBaselines(false); FinishUnload(); return; }
            if(!offline || !_settings.EnableDirector)
            {
                PublishMode(offline,0); DropPending("inactive"); RestoreFrame(f,data);
            }
            else
            {
                RunCommands(system,f,data);
                TickDifficulty(f,data); TickWeather(f,data); TickRules(f,data);
            }
            if (++_telemetryTicks%10==0) TickTelemetry(f,data,offline);
        }
        private static void SelectPreset(string id) => UpdateConfig(c => { c.WeatherOverrideEnabled = true; c.WeatherPresetId = id; });

        private static void RunCommands(GameSystem system, Frame f, GameData* data)
        {
            try
            {
                if(Guard(Site.Commands).Disabled) return;
                var hero=f.GetPlayerHero((PlayerRef)0); PublishMode(true,hero.IsValid ? hero.Raw : 0);
                while(Requests.TryDequeue(out var r))
                {
                    if(!_session.Accepts(r.Source)) { Log($"[world-events] DROP {r.Kind} epoch={r.Source.Epoch} role/session changed"); continue; }
                    switch(r.Kind)
                    {
                        case ActionKind.Jump: ExecuteClockJump(system,f,data,r.Jump,_settings.FreezeTime); break;
                        case ActionKind.Preset:
                            if (r.Preset.QdbAssetGuid > 0)
                            {
                                if (!_weatherApplied) _vanillaWeather = data->Weather;
                                _weatherApplied = true;
                                ApplyPreset(system, f, r.Preset.QdbAssetGuid);
                            }
                            SelectPreset(r.Preset.Id); break;
                        case ActionKind.Region: UpdateConfig(c=>{c.WeatherOverrideEnabled=false;c.WeatherPresetId=WorldEventsPolicy.DefaultWeatherPresetId;}); _regionRequested=true; break;
                        case ActionKind.Difficulty: UpdateConfig(c=>c.DifficultyOverrideEnabled=false); break;
                        case ActionKind.Reset: UpdateConfig(c=>c.ResetToVanilla()); _regionRequested=true; Interlocked.Exchange(ref _saveRequested,1); break;
                    }
                }
                Guard(Site.Commands).Success();
            }
            catch(Exception e) { PublishMode(true,0); DropPending("command context unavailable"); Failed(Site.Commands,e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeExperienceResolve(Frame __0, ref ExperiencePayloadRequest __2)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if(!Active(Site.Experience)) return;
                var cfg=_settings;
                if(cfg.EnableDirector && !WorldEventsPolicy.IsVanillaMultiplier(cfg.XpMultiplier) && IsFrameOffline(__0) && __2.Amount.RawValue>0)
                { __2.Amount=new FP {RawValue=WorldEventsPolicy.ScaleFixedPointRaw(__2.Amount.RawValue,cfg.XpMultiplier)}; Interlocked.Increment(ref _experienceScaledCount); }
                Guard(Site.Experience).Success();
            }
            catch(Exception e) { Failed(Site.Experience,e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetLootCountModifier(Frame __0, ref FP __result)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if(!Active(Site.Loot)) return;
                var cfg=_settings;
                if(cfg.EnableDirector && !WorldEventsPolicy.IsVanillaMultiplier(cfg.LootCountMultiplier) && IsFrameOffline(__0) && __result.RawValue>0)
                { __result=new FP{RawValue=WorldEventsPolicy.ScaleFixedPointRaw(__result.RawValue,cfg.LootCountMultiplier)}; Interlocked.Increment(ref _lootScaledCount); }
                Guard(Site.Loot).Success();
            }
            catch(Exception e) { Failed(Site.Loot,e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetActiveXpMultiplier(ref int __result)
        {
            try { if (Nrfw.ProcessLifetime.IsQuitting) return; if(!Active(Site.CalendarXp)) return; var cfg=_settings; if(_session.Offline && cfg.EnableDirector && !WorldEventsPolicy.IsVanillaMultiplier(cfg.XpMultiplier)) __result=Math.Max(__result,WorldEventsPolicy.ToCalendarIntXpMultiplier(cfg.XpMultiplier)); Guard(Site.CalendarXp).Success(); }
            catch(Exception e) { Failed(Site.CalendarXp,e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterIsEventActive(string __0, ref bool __result)
        {
            try { if (Nrfw.ProcessLifetime.IsQuitting) return; if(!Active(Site.Tags)) return; var cfg=_settings; if(!__result && _session.Offline && cfg.EnableDirector && cfg.Matches(__0)) __result=true; Guard(Site.Tags).Success(); }
            catch(Exception e) { Failed(Site.Tags,e); }
        }
    }
}
