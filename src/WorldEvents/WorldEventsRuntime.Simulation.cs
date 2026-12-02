using System;
using System.Runtime.CompilerServices;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;

namespace WorldEvents
{
    internal static unsafe partial class WorldEventsRuntime
    {
        private static readonly GameFlagToggleGuard HitFlag = new(WorldEventsPolicy.MoonGameFlagDisableHitReactions);
        private static readonly GameFlagToggleGuard DifficultyFlag = new(WorldEventsPolicy.MoonGameFlagUseRealmDifficultyOverride);
        private static bool _baseline, _difficultyApplied, _weatherApplied, _speedApplied, _regionRequested;
        private static long _speed, _frozen=-1;
        private static RealmDifficulty _vanillaDifficulty, _vanillaUser;
        private static WeatherType _vanillaWeather;
        private static RuntimeConfigUserData _user;
        private static SimulationConfig _rules;
        private static bool _death, _tools, _stamina;
        private static int _experienceScaledCount, _lootScaledCount, _telemetryTicks;

        private static void RestoreUser()
        {
            if (_user==null) return;
            _user.RealmDifficultyOverride=_vanillaUser; _user=null;
        }
        private static void RestoreRules()
        {
            if(_rules==null) return;
            _rules.Game.EnableDeathItemDrop=_death;
            _rules.FarmableResources.DestroyBrokenTools=_tools;
            _rules.Stats.AllowNegativeStamina=_stamina;
            _rules=null;
        }
        private static void RestoreShared() { try { RestoreUser(); } finally { RestoreRules(); } }
        private static void RestoreFrame(Frame f, GameData* data)
        {
            TickDifficulty(f,data,false); TickWeather(f,data,false); TickRules(f,data,false);
            if(_speedApplied) { data->TimeOfDaySpeed=new FP{RawValue=_speed}; _speedApplied=false; _frozen=-1; }
        }
        private static void TickDifficulty(Frame f, GameData* data, bool enabled=true)
        {
            var site = Site.Difficulty;
            try
            {
                var cfg=_settings;
                if (Guard(site).Disabled) enabled = false;
                bool apply=enabled && cfg.DifficultyOverrideEnabled;
                if (!enabled || (!apply && _difficultyApplied)) site = Site.DifficultyRestore;
                if (Guard(site).Disabled) return;
                if(!_baseline && enabled) { _vanillaDifficulty=RealmDifficultyAPI.GetRealmDifficulty(f); _baseline=true; }
                if(apply)
                {
                    var user=f.RuntimeConfig?.User;
                    if(user==null) return;
                    if (_user != null && _user.Pointer != user.Pointer) RestoreUser();
                    if(_user==null) { _vanillaUser=user.RealmDifficultyOverride; _user=user; }
                    _difficultyApplied=true;
                    var desired=(RealmDifficulty)cfg.RealmDifficulty;
                    data->Flags=(MoonGameFlags)DifficultyFlag.Apply((int)data->Flags,true,true);
                    if(user.RealmDifficultyOverride!=desired) user.RealmDifficultyOverride=desired;
                    if(RealmDifficultyAPI.GetRealmDifficulty(f)!=desired) RealmDifficultyAPI.SetRealmDifficulty(f,desired);
                }
                else if(_difficultyApplied)
                {
                    RestoreUser(); data->Flags=(MoonGameFlags)DifficultyFlag.Apply((int)data->Flags,false,false);
                    if(RealmDifficultyAPI.GetRealmDifficulty(f)!=_vanillaDifficulty) RealmDifficultyAPI.SetRealmDifficulty(f,_vanillaDifficulty);
                    _difficultyApplied=false; Log($"[module-a] difficulty restored effective={_vanillaDifficulty} user={_vanillaUser}");
                }
                Guard(site).Success();
            }
            catch(Exception e) { Failed(site,e); }
        }
        private static void TickRules(Frame f, GameData* data, bool enabled=true)
        {
            var site = Site.Rules;
            try
            {
                var cfg=_settings;
                if (Guard(site).Disabled) enabled = false;
                if (!enabled || !(cfg.EnableDeathItemDrop || cfg.DestroyBrokenTools || cfg.AllowNegativeStamina || cfg.DisableHitReactions)) site = Site.RulesRestore;
                if (Guard(site).Disabled) return;
                if(enabled && (cfg.EnableDeathItemDrop || cfg.DestroyBrokenTools || cfg.AllowNegativeStamina))
                {
                    var sim=f.SimulationConfig;
                    if(sim?.Game!=null && sim.FarmableResources!=null && sim.Stats!=null)
                    {
                        if (_rules != null && _rules.Pointer != sim.Pointer) RestoreRules();
                        if(_rules==null) { _death=sim.Game.EnableDeathItemDrop; _tools=sim.FarmableResources.DestroyBrokenTools; _stamina=sim.Stats.AllowNegativeStamina; _rules=sim; }
                        sim.Game.EnableDeathItemDrop=_death || cfg.EnableDeathItemDrop;
                        sim.FarmableResources.DestroyBrokenTools=_tools || cfg.DestroyBrokenTools;
                        sim.Stats.AllowNegativeStamina=_stamina || cfg.AllowNegativeStamina;
                    }
                }
                else RestoreRules();
                if ((enabled && cfg.DisableHitReactions) || HitFlag.OverrideActive)
                    data->Flags=(MoonGameFlags)HitFlag.Apply((int)data->Flags,enabled && cfg.DisableHitReactions,true);
                Guard(site).Success();
            }
            catch(Exception e) { Failed(site,e); }
        }
        private static void TickWeather(Frame f, GameData* data, bool enabled=true)
        {
            var site = Site.Weather;
            try
            {
                var cfg=_settings;
                if (Guard(site).Disabled) enabled = false;
                bool apply=enabled && cfg.WeatherOverrideEnabled && cfg.Weather.Kind!=WeatherPresetKind.RegionDefault;
                if (!apply) site = Site.WeatherRestore;
                if (Guard(site).Disabled) return;
                if(apply || _weatherApplied || _regionRequested)
                {
                    if(!_weatherApplied) _vanillaWeather=data->Weather;
                    var desired=apply ? (WeatherType)cfg.Weather.WeatherTypeValue : _vanillaWeather;
                    var old=data->Weather;
                    if(apply) _weatherApplied=true;
                    if(old!=desired) { data->Weather=desired; f.Signals.WeatherTypeChanged(old,desired); }
                    if(!apply)
                    {
                        // Only publish an epoch. The manager and its snapshot never cross this boundary.
                        System.Threading.Interlocked.Exchange(ref _viewRestoreEpoch,_session.Epoch);
                        if(enabled) { var node=PlayerNode(f); if(node!=null) AmbienceStateAPI.ForceEvaluateAmbienceState(f,node); }
                        _weatherApplied=false; Log($"[module-b] region default epoch={_session.Epoch} weather={desired}; view restore posted");
                    }
                    _regionRequested=false;
                }
                Guard(site).Success();
            }
            catch(Exception e) { Failed(site,e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeUpdateTimeOfDay(Frame __0)
        {
            try { if (Nrfw.ProcessLifetime.IsQuitting) return; if(!Active(Site.Time)) return; SetSpeed(__0); Guard(Site.Time).Success(); }
            catch(Exception e) { _frozen=-1; Failed(Site.Time,e); }
        }
        private static void SetSpeed(Frame f)
        {
            _frozen=-1;
            if(f==null || f._globals==null || !IsFrameOffline(f) || !f.IsVerified) return;
            var cfg=_settings;
            bool apply=cfg.EnableDirector && !WorldEventsPolicy.IsVanillaTimeSpeed(cfg.TimeSpeedMultiplier,cfg.FreezeTime);
            if(!apply && !_speedApplied) return;
            var data=f.GameComponent; if(data==null) return;
            if(apply)
            {
                if(!_speedApplied) _speed=data->TimeOfDaySpeed.RawValue;
                _speedApplied=true;
                if(cfg.FreezeTime || cfg.TimeSpeedMultiplier<=0.0001f) _frozen=data->TimeOfDay.RawValue;
                var basis=data->DefaultTimeOfDaySpeedScale.RawValue;
                if(basis<=0) basis=_speed>0 ? _speed : WorldEventsPolicy.FpOneRaw;
                data->TimeOfDaySpeed=new FP{RawValue=WorldEventsPolicy.ScaleSpeedFixedPointRaw(basis,cfg.TimeSpeedMultiplier,cfg.FreezeTime)};
            }
            else { data->TimeOfDaySpeed=new FP{RawValue=_speed}; _speedApplied=false; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateTimeOfDay(Frame __0)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if(!Active(Site.Frozen)) return;
                if(_frozen>=0 && __0!=null && __0._globals!=null && IsFrameOffline(__0) && __0.IsVerified && __0.GameComponent!=null)
                    __0.GameComponent->TimeOfDay=new FP{RawValue=_frozen};
                Guard(Site.Frozen).Success();
            }
            catch(Exception e) { Failed(Site.Frozen,e); }
        }
        private static RuntimeStreamingNode PlayerNode(Frame f)
        {
            var hero=f.GetPlayerHero((PlayerRef)0);
            return !hero.IsValid ? null : StreamingAPI.GetNodeContainingEntity(f,hero,StreamingNodeKind.Chunk) ?? StreamingAPI.GetNodeContainingEntity(f,hero,StreamingNodeKind.Area);
        }
        private static void TickTelemetry(Frame f, GameData* data, bool offline)
        {
            try
            {
                if(Guard(Site.Telemetry).Disabled) return;
                var range=FpToDouble(data->TimeOfDayRange);
                if(range<=0.0001 && f.SimulationConfig?.TimeOfDay!=null) range=FpToDouble(f.SimulationConfig.TimeOfDay.DefaultTimeOfDayRange);
                var pc=TimeAPI.GetCurrentTime(f);
                _telemetry=new(true,offline,(int)RealmDifficultyAPI.GetRealmDifficulty(f),(int)_vanillaDifficulty,
                    WorldEventsPolicy.FormatClock24(FpToDouble(data->TimeOfDay),range),$"{pc.Hour:00}:{pc.Minute:00}",
                    (int)data->TimeOfDayType,(float)FpToDouble(data->TimeOfDaySpeed),(int)data->Weather,_hasView,_calendarCount,
                    PlayerNode(f)?.Name ?? "未知区域",_experienceScaledCount,_lootScaledCount);
                Guard(Site.Telemetry).Success();
            }
            catch(Exception e) { Failed(Site.Telemetry,e); }
        }
        private static double FpToDouble(FP value) => value.RawValue / 65536.0;
        private static void ExecuteClockJump(GameSystem system, Frame f, GameData* data, ClockJumpTarget target, bool freeze)
        {
            var times=f.SimulationConfig?.TimeOfDay;
            var range=FpToDouble(data->TimeOfDayRange);
            if(range<=0.0001 && times!=null) range=FpToDouble(times.DefaultTimeOfDayRange);
            var time=WorldEventsPolicy.ComputeClockTarget(target,
                FpToDouble(times?.DawnStart ?? system.EvaluateStartTime(f,TimeOfDay.Dawn)),
                FpToDouble(times?.DayStart ?? system.EvaluateStartTime(f,TimeOfDay.Day)),
                FpToDouble(times?.DuskStart ?? system.EvaluateStartTime(f,TimeOfDay.Dusk)),
                FpToDouble(times?.NightStart ?? system.EvaluateStartTime(f,TimeOfDay.Night)),range);
            var fp=new FP{RawValue=(long)Math.Round(Math.Clamp(time,-33554432,33554432)*65536.0)};
            var old=data->TimeOfDayType; var phase=GameSystem.EvaluateTimeOfDay(f,fp);
            data->TimeOfDay=fp; data->TimeOfDayType=phase;
            if(old!=phase) f.Signals.TimeOfDayTypeChanged(old,phase);
            if(freeze) _frozen=fp.RawValue;
            Log($"[module-b] jumped clock epoch={_session.Epoch} target={target} time={WorldEventsPolicy.FormatClock24(time,range)}");
        }
        private static void ApplyPreset(GameSystem system, Frame f, long guid)
        {
            var resolver=f.Game?.AssetResolver;
            var preset=resolver==null ? null : new AssetRefTimeOfDayPresetData(new AssetGuid(guid)).Get(resolver);
            if(preset==null) { Log($"[module-b] skipped unresolved preset guid={guid}"); return; }
            system.ApplyTimeOfDayPreset(f,preset,"NRFWWorldEvents");
            Log($"[module-b] applied QDB preset guid={guid}");
        }
    }
}
