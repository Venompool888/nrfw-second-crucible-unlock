using System.Reflection;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays { public class Il2CppReferenceArray<T> {} public class Il2CppStringArray { public Il2CppStringArray(string[] s) {} } }
namespace HarmonyLib
{
    public class HarmonyMethod { public HarmonyMethod(MethodInfo m) {} }
    public class Harmony { public static int Hooks; public Harmony(string id) {} public void Patch(MethodInfo target, HarmonyMethod postfix) => Hooks++; public void UnpatchSelf() => Hooks = 0; }
}
namespace MelonLoader
{
    public class MelonInfoAttribute : Attribute { public MelonInfoAttribute(Type t,string n,string v,string a) {} }
    public class MelonGameAttribute : Attribute { public MelonGameAttribute(string a,string b) {} }
    public class MelonAdditionalDependenciesAttribute : Attribute { public MelonAdditionalDependenciesAttribute(string a) {} }
    public class MelonMod { public MelonLogger LoggerInstance = new(); public HarmonyLib.Harmony HarmonyInstance = new("fake"); public void Unregister(string s,bool silent) {} public virtual void OnApplicationQuit() {} public virtual void OnInitializeMelon() {} public virtual void OnDeinitializeMelon() {} public virtual void OnUpdate() {} public virtual void OnGUI() {} }
    public class MelonLogger { public static List<string> Lines = new(); public static void Msg(string m) => Lines.Add(m); public void Warning(string s) {} }
}
namespace MelonLoader.Utils { public static class MelonEnvironment { public static string UserDataDirectory, ModsDirectory; } }
namespace Nrfw { public static class ExcavationModeGate { public static bool Check(Action<string> log) => true; } }
namespace Classes { static class PublicBuildGate { public static void Verify(string dir, Action<string> log) {} } }
namespace Il2CppPhoton.Deterministic { public record struct FP(long Raw) { public static FP FromRaw(long n) => new(n); } }
namespace Il2CppQuantum
{
    public class RuntimeConfig {} public class SimulationConfig {} public class SystemBase {}
    public class SystemSetup { public static Il2CppReferenceArray<SystemBase> CreateSystems(RuntimeConfig r, SimulationConfig s) => new(); }
    public class EndOfFrameSystem { public void Update(Frame f) {} }
    public struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; }
    public enum StatType {} public enum StatModificationType {} public struct AttributeComponent {}
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size=0xB18)]
    public struct StatsComponent
    {
        public long Value; public int Added; public static int FailAt; public static int SIZE = 0xB18;
        public void Add(Frame f, StatType t, StatModificationType m, Il2CppPhoton.Deterministic.FP v)
        { Value += v.Raw; if (++Added == FailAt) throw new InvalidOperationException("injected Add after partial write"); }
    }
    public static class StatsSystem { public static int Refresh; public static void RequestStatsUpdate(Frame f, EntityRef e) => Refresh++; public static unsafe void ExtractStats(Frame f, EntityRef e, AttributeComponent* a, StatsComponent* s) {} }
    public static class LevelSystem { public static int GetLevel(Frame f, EntityRef e) => f.Level; }
    public record struct SaveId(ulong m_data1, ulong m_data2); public record struct Source(SaveId LocalSaveId);
    public class Table { public List<Source> Characters = new() { new(new SaveId(1,2)) }; }
    public class Shared { public Table CrossReferences = new(); }
    public class Frame
    {
        public bool ThrowVerified, Verified = true, ExistsNow = true; public int Level = 30, Index, PlayerCount = 4, Reads;
        public readonly List<int> Locals = new() {2};
        public List<int> GetLocalPlayers() => Locals;
        public bool IsVerified { get { Reads++; return ThrowVerified ? throw new InvalidOperationException("injected IsVerified") : Verified; } }
        public Frame Game => this; public bool IsOffline = true; public EntityRef Hero = new() {Raw=71}; public Shared Data = new();
        public Shared GetSharedVerifiedData() => Data; public EntityRef GetPlayerHero(int i) => i == 2 ? Hero : default; public bool Exists(EntityRef e) => ExistsNow && e.Raw == Hero.Raw;
    }
    public record struct RuntimeCharacterReference(int Index);
    public static class RuntimeCharacterDataAPI { public static bool TryGetCharacterRef(Frame f, EntityRef hero, out RuntimeCharacterReference r) { r = new(f.Index); return true; } }
}
namespace Il2CppMoon.Forsaken { public class CharacterClassScreenMain { public int m_lastSelectedClass; public void Show() {} } }
namespace Il2CppMoon.TheLoop
{
    public class ViewFrame { private static ViewFrame current = new(); public static bool ThrowActive; public static ViewFrame Active => ThrowActive ? throw new InvalidOperationException("injected ViewFrame.Active") : current; public bool IsDisposed; public (int, Players) Players = (0,new()); }
    public class Players { public bool TryGetBoundHeroEntity(out EntityRef hero) { hero = new() {Raw=71}; return true; } }
}
