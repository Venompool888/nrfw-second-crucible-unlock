#pragma warning disable CS0649 // Fake native storage starts zeroed.
using System.Reflection;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

class NativeObject { private static int _next; public IntPtr Pointer { get; } = (IntPtr)Interlocked.Increment(ref _next); }
namespace HarmonyLib {
    class Harmony { public Harmony(string id) {} public void UnpatchSelf() {} public void Patch(MethodInfo m, HarmonyMethod prefix, HarmonyMethod postfix) {} }
    class HarmonyMethod { public HarmonyMethod(MethodInfo m) {} }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays { class Il2CppReferenceArray<T> {} }
namespace Il2CppSystem { struct DateTime {} }
namespace Il2CppSystem.Collections.Generic { class List<T> : System.Collections.Generic.List<T> {} }
namespace Il2CppMoon.TheLoop { class ViewFrame {} }
namespace Il2CppPhoton.Deterministic { struct FP { public long RawValue; } }
namespace Il2CppQuantum.StreamingGraph { class RuntimeStreamingNode { public string Name => "test"; } }
namespace Il2CppQuantum {
    class RuntimeConfig { public RuntimeConfigUserData User = new(); }
    class RuntimeConfigUserData : NativeObject { public RealmDifficulty RealmDifficultyOverride; }
    class SimulationConfig : NativeObject {
        public class GameConfig { public bool EnableDeathItemDrop; }
        public class FarmableResourcesConfig { public bool DestroyBrokenTools; }
        public class StatsConfig { public bool AllowNegativeStamina; }
        public class Times { public FP DefaultTimeOfDaySpeedScale, DefaultTimeOfDayRange, DawnStart, DayStart, DuskStart, NightStart; }
        public GameConfig Game = new(); public FarmableResourcesConfig FarmableResources = new(); public StatsConfig Stats = new(); public Times TimeOfDay = new();
    }
    enum WeatherType { Clear, Storm=4 } enum RealmDifficulty { Easy, MediumPathOfCinders, Hard } enum TimeOfDay { Day,Dawn,Dusk,Night } enum MoonGameFlags {} enum StreamingNodeKind { Chunk,Area }
    struct GameData { public MoonGameFlags Flags; public FP TimeOfDaySpeed,TimeOfDayRange,DefaultTimeOfDaySpeedScale,TimeOfDay; public TimeOfDay TimeOfDayType; public WeatherType Weather; }
    class SystemBase {} class SystemSetup { public static Il2CppReferenceArray<SystemBase> CreateSystems(RuntimeConfig r,SimulationConfig s)=>new(); }
    class GameSystem { public void Update(Frame f) {} public void UpdateTimeOfDay(Frame f) {} public FP EvaluateStartTime(Frame f,TimeOfDay t)=>default; public static TimeOfDay EvaluateTimeOfDay(Frame f,FP t)=>TimeOfDay.Day; public void ApplyTimeOfDayPreset(Frame f,TimeOfDayPresetData p,string s) {} }
    class IAssetResolutionContext {} class MoonQuantumGame : NativeObject { public FramesContainer Frames=new(); public class FramesContainer { public Frame Verified; } public bool IsOffline=true; public IAssetResolutionContext AssetResolver=new(); public void OnDestroy() {} }
    struct PlayerRef { public static explicit operator PlayerRef(int i)=>default; } struct EntityRef { public ulong Raw; public bool IsValid=>Raw!=0; }
    unsafe class Frame { public MoonQuantumGame Game=new(); public bool ThrowVerified, Verified=true; public bool IsVerified=>ThrowVerified ? throw new InvalidOperationException("verified getter") : Verified; public GameData* GameComponent; public void* _globals=>GameComponent; public SimulationConfig SimulationConfig=new(); public RuntimeConfig RuntimeConfig=new(); public bool ThrowHero; public ulong Hero=1; public EntityRef GetPlayerHero(PlayerRef p)=>ThrowHero ? throw new InvalidOperationException("hero getter") : new(){Raw=Hero}; public FrameSignals Signals=new(); public class FrameSignals { public void WeatherTypeChanged(WeatherType a, WeatherType b) {} public void TimeOfDayTypeChanged(TimeOfDay a, TimeOfDay b) {} } public RealmDifficulty Difficulty=RealmDifficulty.MediumPathOfCinders; }
    static class RealmDifficultyAPI { public static RealmDifficulty GetRealmDifficulty(Frame f)=>f.Difficulty; public static void SetRealmDifficulty(Frame f,RealmDifficulty d)=>f.Difficulty=d; }
    class TimeOfDayPresetData { public int Time,Weather; } struct AssetGuid { public AssetGuid(long l) {} } struct AssetRefTimeOfDayPresetData { public AssetRefTimeOfDayPresetData(AssetGuid guid) {} public TimeOfDayPresetData Get(IAssetResolutionContext r)=>new(); }
    struct FPDateTime { public int Hour,Minute; } static class TimeAPI { public static FPDateTime GetCurrentTime(Frame f)=>default; }
    static class StreamingAPI { public static StreamingGraph.RuntimeStreamingNode GetNodeContainingEntity(Frame f,EntityRef e,StreamingNodeKind k)=>null; } static class AmbienceStateAPI { public static void ForceEvaluateAmbienceState(Frame f,StreamingGraph.RuntimeStreamingNode n) {} }
    struct PayloadResponse {} struct PayloadRequestMeta {} struct ExperiencePayloadRequest { public FP Amount; } class PayloadsSystem { public class ExperiencePayloadSystem { public PayloadResponse ResolveRequest(Frame f,ref PayloadRequestMeta m,ref ExperiencePayloadRequest r)=>default; } } class LootSystem { public FP GetLootCountModifier(Frame f,EntityRef e)=>default; }
}
namespace Il2Cppframeworks.weather {
    class WeatherSnapshot : NativeObject { public float WindStrength,Fogginess,Precipitation,CloudCover,Thunderness,Plagued,Temperature; }
    class WeatherManager : NativeObject { public bool AllowCycling=true,ForceDynamicWeather=true; public WeatherSnapshot CurrentWeather=new(); public int Owner=Environment.CurrentManagedThreadId, Updates; public void UpdateWeatherParameters() { if(Owner!=Environment.CurrentManagedThreadId) throw new Exception("wrong thread"); Updates++; } public void Tick(Il2CppMoon.TheLoop.ViewFrame v,Frame f) {} public void Dispose(Il2CppMoon.TheLoop.ViewFrame v) {} }
}
namespace Il2CppMoon.Forsaken.Events {
    class EventCalendarDatabase : NativeObject { public List<ScheduledEvent> Events=new(); public struct DateSpec { public int Year,Month,Day,Hour,Minute; } public class ScheduledEvent : NativeObject { public string Key,Name; public DateSpec StartUtc,EndUtc; public bool Enabled; public int XpMultiplier; public Il2CppSystem.Collections.Generic.List<string> EnabledSpawnTags; } }
    class EventCalendarService { public static EventCalendarDatabase ActiveDatabase; public bool IsEventActive(string k,Il2CppSystem.DateTime t)=>false; public int GetActiveXpMultiplier(Il2CppSystem.DateTime t)=>1; }
}
