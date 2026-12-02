using System;
using System.Collections.Generic;
using System.Reflection;
namespace HarmonyLib
{
    public class Harmony { public int Releases; public Harmony(string id){} public void UnpatchSelf()=>Releases++; public void Patch(MethodInfo m,HarmonyMethod prefix=null,HarmonyMethod postfix=null){} }
    public class HarmonyMethod { public HarmonyMethod(MethodInfo m){} }
}
namespace MelonLoader
{
    public class MelonInfoAttribute:Attribute { public MelonInfoAttribute(Type t,string n,string v,string a){} }
    public class MelonGameAttribute:Attribute { public MelonGameAttribute(string a,string b){} }
    public class MelonAdditionalDependenciesAttribute:Attribute { public MelonAdditionalDependenciesAttribute(string s){} }
    public class MelonLogger { public static readonly List<string> Lines=new(); public void Warning(string msg){} public static void Msg(string msg)=>Lines.Add(msg); }
    public class MelonMod
    {
        public virtual void OnApplicationQuit(){} public virtual void OnInitializeMelon(){} public virtual void OnUpdate(){} public virtual void OnGUI(){} public virtual void OnDeinitializeMelon(){}
        public HarmonyLib.Harmony HarmonyInstance=>null; public MelonLogger LoggerInstance=>null; public void Unregister(string s,bool silent){}
    }
    public class MelonPreferences_Entry<T> { public T Value; }
    public class MelonPreferences { public static MelonPreferences CreateCategory(string a,string b)=>new(); public MelonPreferences_Entry<T> CreateEntry<T>(string n,T v,string description)=>new(){Value=v}; public static bool FailSave; public static void Save(){ if(FailSave) throw new Exception("fake preference save"); } }
}
namespace MelonLoader.Utils { public static class MelonEnvironment { public static string UserDataDirectory=>throw new NotSupportedException(); public static string ModsDirectory=>throw new NotSupportedException(); } }
namespace Nrfw { static class ExcavationModeGate { public static bool Check(Action<string> warning)=>false; } }
namespace Il2CppMoon.TheLoop { }
namespace Allies
{
    static class AlliesBuildGuard { public static bool TryVerify(string path,out string msg) {msg=null; return false;} }
    public sealed partial class AlliesMod { private static int _damageBlockLogs,_areAlliesLogs; private static bool _damageProtectionActive=true; private static void InstallDamageProtection(){} private static void StopDamageProtection(){} private static void AfterAreAllies(){} }
}
namespace UnityEngine
{
    public struct Rect { public Rect(float x,float y,float w,float h){} }
    public enum HideFlags {DontSave}
    public class Object { public HideFlags hideFlags; public static void Destroy(Object obj){} }
    public class GUISkin { }
    public static class GUI { public static GUISkin skin=>null; public static bool ThrowBox; public static void Box(Rect r,string s){ if(ThrowBox) throw new Exception("fake GUI binding"); } public static void Label(Rect r,string s){} public static bool Button(Rect r,string s)=>GUILayout.Button(s); }
    public static class GUILayout
    {
        public static string Click; public static bool Button(string label,params object[] options) { if(label!=Click)return false; Click=null; return true; }
        public static void Label(string s){} public static void Space(float i){} public static void BeginHorizontal(){} public static void EndHorizontal(){} public static object Width(float w)=>null;
    }
}
