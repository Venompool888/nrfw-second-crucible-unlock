using System.Reflection;
using Il2CppQuantum;
using UnityEngine;
using UnityEngine.EventSystems;
using Nrfw.Ui;
using Options = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.GUILayoutOption>;

namespace MelonLoader
{
    public class MelonInfoAttribute:Attribute { public MelonInfoAttribute(Type t,string n,string v,string a){} }
    public class MelonGameAttribute:Attribute { public MelonGameAttribute(string a,string b){} }
    public class MelonAdditionalDependenciesAttribute:Attribute { public MelonAdditionalDependenciesAttribute(string s){} }
    public class MelonBase { public static List<MelonBase> RegisteredMelons = new(){new()}; public (Assembly Assembly,int Index) MelonAssembly => (typeof(Program).Assembly,0); }
    public class MelonMod : MelonBase { public virtual void OnApplicationQuit(){} public virtual void OnInitializeMelon(){} public virtual void OnLateInitializeMelon(){} public virtual void OnDeinitializeMelon(){} public virtual void OnUpdate(){} public virtual void OnGUI(){} public Log LoggerInstance=new(); public HarmonyLib.Harmony HarmonyInstance=new("fake"); public void Unregister(string s,bool silent){} }
    public class Log { public void Warning(string s){} }
    public class MelonPreferences_Entry<T> { public T Value; }
    public class Category { public MelonPreferences_Entry<T> CreateEntry<T>(string s,T v,string description)=>new(){Value=v}; }
    public static class MelonPreferences { public static Category CreateCategory(string s,string n)=>new(); public static void Save(){} }
    public static class MelonLogger { public static List<string> Lines=new(); public static void Msg(string s)=>Lines.Add(s); }
}
namespace MelonLoader.Utils { public class MelonEnvironment { public static string UserDataDirectory=>""; public static string ModsDirectory=>""; } }
namespace Nrfw { static class ExcavationModeGate { public static bool Check(Action<string> log)=>true; } }
namespace Il2CppQuantum
{
    public struct Input { public int Buttons; }
    public class Frame { public bool IsVerified,IsAuthoritativeVerified; public MoonQuantumGame Game; public int PlayerCount; public EntityRef GetPlayerHero(int i)=>default; }
    public class MoonQuantumGame { public bool IsOffline; } public struct EntityRef { public ulong Raw; public bool IsValid=>Raw!=0; }
    public static class LevelSystem { public static int GetLevel(Frame f,EntityRef e)=>1; }
    public class SystemBase{} public class SystemSetup{} public class RuntimeConfig{} public class SimulationConfig{} public class EndOfFrameSystem{}
}
namespace Il2CppMoon.TheLoop { public class Session { public bool GameStarted=true; public IntPtr Pointer=(IntPtr)1; } public class ViewFrame { public static ViewFrame Active=new(); public Session Session=new(); public Session GetQtnSession()=>Session; } }
namespace Il2CppMoon.Forsaken { public class PlayerControllerView{} public class QuantumLocalInputSource { public void Clear(){} } }
namespace Il2CppInterop.Runtime { public static class Il2CppType { public static Type Of<T>()=>typeof(T); } }
namespace UnityEngine
{
    public enum CursorLockMode { None, Locked } public static class Cursor { public static bool visible; public static CursorLockMode lockState; }
    public enum HideFlags { DontSave } public enum EventType { Repaint } public class Event { public static Event current=new(); public EventType type; }
    public class Object { static int next; public readonly IntPtr Pointer=(IntPtr)(++next); public static void DontDestroyOnLoad(Object o){} public T TryCast<T>() where T:class => this as T; }
    public class GameObject:Object { public bool activeSelf=true; public HideFlags hideFlags; public GameObject(string name){} public UnityEngine.UI.Button Button = new(); public void Click()=>Button.onClick.Submit(); public EventSystem System; public void SetActive(bool value){activeSelf=value; if(System!=null && (value || EventSystem.current==System)) EventSystem.current=value?System:null;} }
    public partial class GUI { public static Color color{set{}} public static Color backgroundColor{set{}} public static Color contentColor{set{}} }
    public partial class GUILayoutUtility { public static void EndLayoutGroup(){} }
    public partial class GUILayout {
        public static void DoLabel(GUIContent c,GUIStyle s,Options o){} public static void DoButton(GUIContent c,GUIStyle s,Options o){}
        public static void DoToggle(bool b,GUIContent c,GUIStyle s,Options o){} public static void DoHorizontalSlider(float a,float b,float c,GUIStyle s,GUIStyle t,Options o){}
        public static void DoTextField(string t,int m,bool b,GUIStyle s,Options o){} public static void Space(float f){} public static void FlexibleSpace(){}
        public static void BeginHorizontal(GUIContent c,GUIStyle s,Options o){} public static void BeginVertical(GUIContent c,GUIStyle s,Options o){}
        public static void BeginScrollView(Vector2 v,bool x,bool y,GUIStyle s,GUIStyle t,GUIStyle u,Options o){} public static void EndScrollView(){} public static void EndScrollView(bool b){}
        public static void Width(float f){} public static void Height(float f){} public static void ExpandWidth(bool b){}
    }
}
namespace UnityEngine.UI { public struct Navigation { public enum Mode { None, Automatic } public Mode mode; } public class ClickEvent { Action listener; public void AddListener(Action a)=>listener+=a; public void Submit()=>listener?.Invoke(); } public class Button { public Navigation navigation; public ClickEvent onClick=new(); } }
namespace UnityEngine.EventSystems {
    public class EventSystem : UnityEngine.Object { public static EventSystem current; public static List<EventSystem> m_EventSystems=new(); public bool sendNavigationEvents; public GameObject currentSelectedGameObject,gameObject; public BaseInputModule currentInputModule; public void MoveTo(GameObject next){if(sendNavigationEvents && currentSelectedGameObject?.Button.navigation.mode==UnityEngine.UI.Navigation.Mode.Automatic && next.Button.navigation.mode==UnityEngine.UI.Navigation.Mode.Automatic) SetSelectedGameObject(next);} public void SetSelectedGameObject(GameObject go)=>currentSelectedGameObject=go; public BaseInputModule GetComponent(Type t)=>currentInputModule; }
    public class BaseInputModule:UnityEngine.Object{} public class StandaloneInputModule:BaseInputModule{}
}
namespace Il2CppMoon.Forsaken.RewiredInput { public class ForsakenStandaloneInputModule:BaseInputModule { public bool allowMouseInput; } }
namespace Nrfw.Ui {
    public class UguiCanvasRoot { public bool IsAlive=true; }
    public static class UguiCanvasHelper {
        internal static bool Throw, HasCjkFont=true; internal static void ReleaseResources(){}
        public static UguiCanvasRoot CreateOverlayCanvas(string n,int sortingOrder,bool interactive)=>Throw?throw new Exception("canvas creation"):new();
        public static T AddComp<T>(GameObject go) where T:new(){ var component=new T(); if(component is EventSystem es){es.gameObject=go; EventSystem.current=go.System=es;} return component; }
    }
}
namespace ExcavationHub {
    static class PublicBuildGate { public static void Verify(string p,Action<string> log){} } static class ArchaeologyCodexCatalog { public static object[] All=Array.Empty<object>(); }
    public partial class ExcavationHubMod {
        internal static bool Focus=true, B, RefreshFails; internal static int Key;
        static bool IsKeyDown(int vk)=>vk==Key; static bool IsGameWindowFocused()=>Focus; static bool PadCancelPressed()=>B;
        static UguiCanvasRoot _hubCanvas; static bool _canvasInitLogged; static GameObject _hubModalRoot,_toastModalRoot,_overviewRoot,_archRoot,_dockedRoot;
        static string _activeCategory=HubPolicy.CatOverview,_builtCategory="",_lastCapturedSignature; static int _lastRegistryCount; static long _nextSlowRefreshTick;
        static void BuildHubModal(){_hubModalRoot=new("modal"); _firstHubButton=new("close"); UguiButtonInput.Bind(_firstHubButton.Button,()=>SetHubOpen(false));}
        static void BuildWelcomeToastModal()=>_toastModalRoot=new("toast"); static void ShowPane(GameObject go){} static void RebuildOverviewContent(){} static void RefreshOverviewSummaries(){} static void RefreshLeftRail(){}
        static void RefreshTopAndBottomChrome(){if(RefreshFails)throw new InvalidOperationException("refresh");}
        static void SyncArchaeologyPane(){} static void SyncDockedCategoryPane(){} static bool IsWelcomeToastEligible()=>false;
        static DockedModuleEntry ResolveCurrentlySelectedDockedModule()=>Registry.FindByTabId("squad"); internal static string Toast; static void SetToast(string s)=>Toast=s; static void DestroyHubCanvasUi(){RestoreEventSystemMouse(); _hubCanvas=null; _hubModalRoot=null;}
        internal static void Boot(){_enabled=true; ImguiCaptureBridge.Report=SetToast;}
        internal static bool MenusPass=>BeforeBlockMenuShortcut() && BeforeProcessEscapeMenu();
        internal static int Poll(int value){var input=new Il2CppQuantum.Input{Buttons=value}; AfterPoll(ref input);return input.Buttons;}
        internal static void NewWorld(){var result=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<SystemBase>(); AfterCreateSystems(ref result);}
        internal static GameObject Widget(CapturedNode node){var go=new GameObject("action"); UguiButtonInput.Bind(go.Button,BindCapturedAction(node)); return go;}
    }
}
