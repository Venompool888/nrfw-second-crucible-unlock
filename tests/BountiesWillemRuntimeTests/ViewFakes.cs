using System.Reflection;
using Il2CppQuantum;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Il2CppSystem { public class Object { public static implicit operator Object(string _) => new(); } }
namespace UnityEngine
{
    public static class ThreadCheck
    {
        public static int Main, Violations, Created, Destroyed, Released, Loads; public static bool Done;
        public static void Check(){ if(Environment.CurrentManagedThreadId!=Main){Violations++;throw new InvalidOperationException("not Unity thread");} }
    }
    public class Object
    {
        public HideFlags hideFlags;
        public static T Instantiate<T>(T prefab,Vector3 p,Quaternion q) where T:Object,new(){ThreadCheck.Check();ThreadCheck.Created++;return new();}
        public static void Destroy(Object o){ThreadCheck.Check();ThreadCheck.Destroyed++;}
    }
    public enum HideFlags { DontSave }
    public class GameObject:Object { }
    public struct Quaternion { public static Quaternion identity=>default; }
    public struct Vector3 { public Vector3(float x,float y,float z){} }
    public struct Vector2 { }
    public struct Rect { public float x,y,width,height;public Rect(float x,float y,float w,float h){this.x=x;this.y=y;width=w;height=h;} }
    public class GUISkin { public object window=>null;public object font {get;set;} }
    public static class GUI { public static GUISkin skin=new(); }
    public static class Screen { public static int width=1000,height=1000; }
    public static class GUILayout
    {
        public static object Width(float _) => null; public static object Height(float _) => null;
        public static void BeginArea(Rect r,object style){} public static void EndArea(){}
        public static void BeginHorizontal(){} public static void EndHorizontal(){}
        public static Vector2 BeginScrollView(Vector2 p,object opt)=>p; public static void EndScrollView(){}
        public static void Label(string s){}public static void Space(float n){}public static void FlexibleSpace(){}
        public static bool Button(string s,params object[] opts)=>false;public static bool Toggle(bool b,string s)=>b;
    }
}
namespace UnityEngine.ResourceManagement.AsyncOperations
{
    public enum AsyncOperationStatus { Succeeded }
    public class AsyncOperationHandle<T> where T:new()
    {
        public bool IsDone {get {ThreadCheck.Check();return ThreadCheck.Done;} }
        public AsyncOperationStatus Status=>AsyncOperationStatus.Succeeded; public T Result=>new();
    }
}
namespace UnityEngine.AddressableAssets
{
    public static class Addressables
    {
        public static AsyncOperationHandle<T> LoadAssetAsync<T>(Il2CppSystem.Object key) where T:new(){ThreadCheck.Check();ThreadCheck.Loads++;return new();}
        public static void Release<T>(AsyncOperationHandle<T> h) where T:new(){ThreadCheck.Check();ThreadCheck.Released++;}
    }
}
namespace Il2CppMoon.TheLoop
{
    public class ViewFrame
    {
        public static ViewFrame Active=new(); public bool IsDisposed,Fault; public ulong Hero=1;
        public (int,ViewFrame) Players => Fault ? throw new Exception("players getter failed") : (0,this);
        public bool TryGetBoundHeroEntity(out EntityRef h){h=new(){Raw=Hero};return Hero!=0;}
    }
}
namespace HarmonyLib
{
    public class HarmonyMethod { public HarmonyMethod(MethodInfo method){if(method==null)throw new ArgumentNullException();} }
    public class Harmony
    {
        public static readonly Dictionary<string,int> Owners=new(); private readonly string id;
        public Harmony(string id){this.id=id;} public void UnpatchSelf()=>Owners.Remove(id);
        public void Patch(MethodInfo m,HarmonyMethod prefix=null,HarmonyMethod postfix=null)=>Owners[id]=Owners.GetValueOrDefault(id)+1;
    }
}
namespace MelonLoader
{
    public class MelonInfoAttribute:Attribute { public MelonInfoAttribute(Type t,string name,string version,string author){} }
    public class MelonGameAttribute:Attribute { public MelonGameAttribute(string a,string b){} }
    public class MelonAdditionalDependenciesAttribute:Attribute { public MelonAdditionalDependenciesAttribute(string a){} }
    public class MelonMod
    {
        public HarmonyLib.Harmony HarmonyInstance=new("fake-loader");public Logger LoggerInstance=new();public class Logger { public void Warning(string s){} }
        public void Unregister(string reason,bool silent){} public virtual void OnApplicationQuit(){} public virtual void OnInitializeMelon(){} public virtual void OnDeinitializeMelon(){} public virtual void OnGUI(){}public virtual void OnUpdate(){}
    }
    public class MelonPreferences_Entry<T> { public T Value; }
    public class MelonPreferences
    {
        public static MelonPreferences CreateCategory(string a,string b)=>new();
        public MelonPreferences_Entry<T> CreateEntry<T>(string key,T value,string description)=>new(){Value=value};
    }
    public static class MelonLogger { public static readonly List<string> Lines=new(); public static void Msg(string s)=>Lines.Add(s); }
}
namespace MelonLoader.Utils { public static class MelonEnvironment { public static string UserDataDirectory=>Path.Combine(AppContext.BaseDirectory,"nonexistent-test-directory"); public static string ModsDirectory=>""; } }
namespace Nrfw { public static class ExcavationModeGate { public static bool Check(Action<string> log)=>true; } }
namespace BountiesWillem
{
    internal static class BuildGuard { public static void Verify(string dir,Action<string> log){} }
    public sealed partial class BountiesWillemMod
    {
        internal static void NewWorld(){Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<SystemBase> a=null;AfterCreateSystems(ref a);}
        internal static void Sim(Frame f)=>AfterEndOfFrame(f);
        internal static bool Save(ulong raw)=>BeforeStoreEntitySaveData(null,new(){Raw=raw},default);
        internal static void Firebomb()=>_firebombVariantEnabled=true;
        internal static void ExpireCooldown()=>ActionCooldown.Reset();
    }
}
