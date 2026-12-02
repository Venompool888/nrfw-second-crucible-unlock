using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2Cppframeworks.weather;
using Il2CppMoon.Forsaken.Events;
using Il2CppQuantum;

namespace WorldEvents
{
    internal static unsafe partial class WorldEventsRuntime
    {
        // Main-thread ownership; only these scalar samples and the restore mailbox cross threads.
        private static volatile bool _hasView;
        private static volatile int _calendarCount;
        private static long _viewRestoreEpoch=-1, _viewEpoch;
        private static WeatherManager _manager;
        private static WeatherSnapshot _snapshot;
        private static bool _cycling, _dynamic;
        private static float _wind, _fog, _rain, _cloud, _thunder, _plague, _temperature;

        private static void ReleaseView()
        {
            if (_snapshot!=null)
            {
                _snapshot.WindStrength=_wind; _snapshot.Fogginess=_fog; _snapshot.Precipitation=_rain;
                _snapshot.CloudCover=_cloud; _snapshot.Thunderness=_thunder; _snapshot.Plagued=_plague; _snapshot.Temperature=_temperature;
                _manager.AllowCycling=_cycling; _manager.ForceDynamicWeather=_dynamic; _manager.UpdateWeatherParameters();
                Log($"[module-b] view restored epoch={_viewEpoch} cycling={_cycling} dynamic={_dynamic} temperature={_temperature}");
            }
            _manager=null; _snapshot=null; _hasView=false;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterWeatherManagerTick(WeatherManager __instance, Frame __1)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if(!Active(Site.View) || Environment.CurrentManagedThreadId!=_mainThread) return;
                ViewTick(__instance,__1); Guard(Site.View).Success();
            }
            catch(Exception e) { Failed(Site.View,e); }
        }
        private static void ViewTick(WeatherManager manager, Frame frame)
        {
            var session=_session; var cfg=_settings;
            if(_manager!=null && (manager==null || _manager.Pointer!=manager.Pointer || _viewEpoch!=session.Epoch)) ReleaseView();
            _hasView=manager!=null;
            if(manager==null || !session.Offline || !IsFrameOffline(frame) || frame.Game.Pointer!=_game?.Pointer || !cfg.EnableDirector || !cfg.WeatherOverrideEnabled || cfg.Weather.Kind==WeatherPresetKind.RegionDefault)
            { if(_snapshot!=null) ReleaseView(); return; }
            var snapshot=manager.CurrentWeather;
            if(_snapshot!=null && (snapshot==null || snapshot.Pointer!=_snapshot.Pointer)) ReleaseView();
            if(snapshot==null) return;
            if(_snapshot==null)
            {
                _cycling=manager.AllowCycling; _dynamic=manager.ForceDynamicWeather;
                _wind=snapshot.WindStrength; _fog=snapshot.Fogginess; _rain=snapshot.Precipitation; _cloud=snapshot.CloudCover;
                _thunder=snapshot.Thunderness; _plague=snapshot.Plagued; _temperature=snapshot.Temperature;
                _manager=manager; _viewEpoch=session.Epoch; _snapshot=snapshot; _hasView=true;
            }
            var p=cfg.Weather;
            manager.AllowCycling=false; manager.ForceDynamicWeather=false;
            snapshot.WindStrength=p.WindStrength; snapshot.Fogginess=p.Fogginess; snapshot.Precipitation=p.Precipitation;
            snapshot.CloudCover=p.CloudCover; snapshot.Thunderness=p.Thunderness; snapshot.Plagued=p.Plagued; snapshot.Temperature=p.Temperature;
            manager.UpdateWeatherParameters();
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeWeatherManagerDispose(WeatherManager __instance)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if(Environment.CurrentManagedThreadId!=_mainThread || _manager==null || _manager.Pointer!=__instance.Pointer) return;
                try { ReleaseView(); } finally { _manager=null; _snapshot=null; _hasView=false; }
                Guard(Site.Dispose).Success();
            }
            catch(Exception e) { Failed(Site.Dispose,e); }
        }

        private static EventCalendarDatabase _database;
        private static EventCalendarDatabase.ScheduledEvent _entry;
        private static DirectorSession _calendarSession;
        private static DirectorSettings _calendarSettings;
        private static int _pollDelay;
        public static void PumpMainThread()
        {
            try
            {
                if(!_installed || Environment.CurrentManagedThreadId!=_mainThread) return;
                var session=_session; var cfg=_settings;
                if(!Guard(Site.ViewRestore).Disabled)
                {
                    try
                    {
                        var posted=Interlocked.Exchange(ref _viewRestoreEpoch,-1);
                        if (_manager != null && (cfg.ReleaseView(_viewEpoch, session, posted) || Guard(Site.View).Disabled)) ReleaseView();
                        Guard(Site.ViewRestore).Success();
                    }
                    catch(Exception e) { Failed(Site.ViewRestore,e); }
                }
                if(!Guard(Site.Calendar).Disabled) PumpCalendar(session,cfg);
            }
            catch(Exception e) { Failed(Site.Calendar,e); }
            finally { Flush(); }
        }
        private static void RemoveCalendar()
        {
            if(_entry!=null && _database!=null && _database.Events!=null)
            {
                var events=_database.Events;
                for(int i=events.Count-1;i>=0;i--)
                    if(events[i]?.Pointer==_entry.Pointer) { events.RemoveAt(i); break; }
                Log($"[calendar] removed epoch={_calendarSession?.Epoch} events={events.Count}");
            }
            _entry=null; _database=null; _calendarCount=0;
        }
        private static void PumpCalendar(DirectorSession session, DirectorSettings cfg)
        {
            bool changed=!ReferenceEquals(_calendarSession,session) || !ReferenceEquals(_calendarSettings,cfg);
            if(!changed && _pollDelay-->0) return;
            // Poll identity/readiness at most once every 30 pumps; no deadline that loses a late DB.
            _pollDelay=29;
            if(changed) { RemoveCalendar(); _calendarSession=session; _calendarSettings=cfg; }
            var db=EventCalendarService.ActiveDatabase;
            if(_database!=null && (_database.Pointer!=db?.Pointer || db.Events==null)) RemoveCalendar();
            if(db==null || db.Events==null) return;
            _database=db;
            var events=db.Events;
            if (cfg.NeedsCalendar(session.Offline) && _entry == null)
            {
                var item=new EventCalendarDatabase.ScheduledEvent {
                    Key=WorldEventsPolicy.VirtualEventKey, Name="World Director Runtime Event",
                    StartUtc=new EventCalendarDatabase.DateSpec{Year=2000,Month=1,Day=1}, EndUtc=new EventCalendarDatabase.DateSpec{Year=2099,Month=12,Day=31,Hour=23,Minute=59},
                    Enabled=true, XpMultiplier=WorldEventsPolicy.ToCalendarIntXpMultiplier(cfg.XpMultiplier)
                };
                var tags=new Il2CppSystem.Collections.Generic.List<string>();
                for(int i=0;i<cfg.TagCount;i++) tags.Add(cfg.Tag(i));
                item.EnabledSpawnTags=tags; events.Add(item); _entry=item;
                Log($"[calendar] registered epoch={session.Epoch} tags={tags.Count} xp={item.XpMultiplier}");
            }
            _calendarCount=events.Count; Guard(Site.Calendar).Success();
        }
    }
}
