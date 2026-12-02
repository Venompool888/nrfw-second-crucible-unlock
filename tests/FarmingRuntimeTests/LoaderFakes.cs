using System.Reflection;
using Il2CppQuantum;
namespace HarmonyLib
{
    public class Harmony {public static readonly Dictionary<string,int> Counts=new(); readonly string owner; public Harmony(string id)=>owner=id;public void UnpatchSelf()=>Counts.Remove(owner); public void Patch(MethodInfo method,HarmonyMethod prefix=null,HarmonyMethod postfix=null)=>Counts[owner]=Counts.GetValueOrDefault(owner)+1; }public class HarmonyMethod {public HarmonyMethod(MethodInfo m){}}
}
namespace MelonLoader
{
    class MelonInfoAttribute:Attribute {public MelonInfoAttribute(Type type,string name,string version,string author){}}class MelonGameAttribute:Attribute{public MelonGameAttribute(string a,string b){}}class MelonAdditionalDependenciesAttribute:Attribute {public MelonAdditionalDependenciesAttribute(string id){}}
    public class MelonMod {public class Logger {public void Warning(string msg){}}public Logger LoggerInstance=new();public HarmonyLib.Harmony HarmonyInstance;public void Unregister(string message,bool silent){}public virtual void OnUpdate(){}public virtual void OnApplicationQuit(){} public virtual void OnInitializeMelon(){}public virtual void OnDeinitializeMelon(){} }
    class MelonPreferences_Entry<T>{public T Value;}class Category {public MelonPreferences_Entry<T> CreateEntry<T>(string k,T v,string description)=>new(){Value=v};}static class MelonPreferences{public static Category CreateCategory(string k,string v)=>new();public static void Save(){}}static class MelonLogger {public static void Msg(string line){} }
}
namespace MelonLoader.Utils {static class MelonEnvironment {public static string UserDataDirectory=>AppContext.BaseDirectory;public static string ModsDirectory=>"";}}
namespace Nrfw
{
    static class ExcavationModeGate {public static bool Ready=true;public static bool Check(Action<string> log)=>true;public static bool IsConfirmedOfflineSession(IntPtr g,IntPtr s,bool offline)=>Ready&&offline;}
    class ResolverViews {public static IntPtr? Live;public IntPtr? LiveStorage(Il2CppMoon.TheLoop.ViewFrame captured=null)=>Live;public void Bind(string name,Action pump,Func<IntPtr> storage,Func<Il2Cpp.RuntimeAssetResolutionContext> ctx,Action<Action<Il2Cpp.HeroItemDataAsset,Action<Action,Func<bool>,Action>>> enumerate){}public void Finish(){}public void Retire(ViewOwnership rows,Action destroy)=>destroy();}
}
namespace Farming
{
    static class ExcavationHubBridge {public static bool HubControlled=true;} static class FarmingBuildGuard{public static void Verify(string path,Action<string> log){}public static string ReadBuildMetadata()=>"fake";}
    public sealed partial class FarmingMod
    {
        static readonly Nrfw.ResolverViews Releases=new(); static FarmingSession _toolViewSession; static Il2Cpp.RuntimeAssetResolutionContext _toolViewContext;
        class ToolView { public CustomToolState Tool; public Il2Cpp.HeroItemDataAsset Wrapper; public Nrfw.ViewOwnership Rows=new(); } static readonly Dictionary<long,ToolView> ToolViews=new();
        static void RetireToolViews(){}static void PumpToolViews(){}static void EnsureInitialWaterFill(Frame f,EntityRef hero,FarmingSession session){}
        static void RegisterCustomTools(Frame f,InstanceDataStorageSystem storage,FarmingSession session){foreach(var tool in FarmingPolicy.CustomTools)session.Tools.Add(tool.ItemGuid,new(){Spec=tool,Asset=new(){Guid=MakeGuid(tool.ItemGuid)},ViewReady=true});}
    }
}
