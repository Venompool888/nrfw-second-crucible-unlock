using System.Reflection;
using ExcavationHub;
using UnityEngine;
using UnityEngine.EventSystems;
using Mod = ExcavationHub.ExcavationHubMod;

public static class ExcavationHubBridge
{
    public static bool HubControlled { get; set; }
    public static string Category => "sandbox_world";
    public static string TabId => "squad";
    public static string TabTitle => "Squad";
    public static Action Draw;
    public static void DrawHubContent(float width) => Draw();
}
internal static class Program
{
    static bool Button(string text)
    {
        object[] args = { new GUIContent { text=text }, null, null, false };
        typeof(ImguiCaptureBridge).GetMethod("BeforeDoButton", BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
        return (bool)args[3];
    }
    static int passed;
    static void Check(bool ok,string name) { if(!ok) throw new Exception(name); }
    static void Scenario(string name,Action run) { run(); passed++; Console.WriteLine("PASS " + name); }
    static void Released() => Check(Mod.MenusPass && Mod.Poll(37)==37 && !ExcavationHubBridge.HubControlled && !Cursor.visible && Cursor.lockState==CursorLockMode.Locked,"input or panel not released");
    static void Main()
    {
        var mod = new Mod(); Mod.Boot(); mod.OnLateInitializeMelon(); Cursor.lockState=CursorLockMode.Locked;
        void Open() { Mod.SetHubOpen(true); Check(!Mod.MenusPass && Mod.Poll(37)==0 && ExcavationHubBridge.HubControlled,"open failed: " + MelonLoader.MelonLogger.Lines.Last()); }
        void NextWorld() { Mod.NewWorld(); mod.OnUpdate(); }
        int critical() => MelonLoader.MelonLogger.Lines.Count(s=>s.StartsWith("CRITICAL"));
        Scenario("creation exception before ownership",()=>{Nrfw.Ui.UguiCanvasHelper.Throw=true; Mod.SetHubOpen(true); Released(); Check(critical()==1,"missing fault"); Nrfw.Ui.UguiCanvasHelper.Throw=false; Mod.SetHubOpen(true); Released(); NextWorld();});
        bool first=true; var hits=new List<string>();
        ExcavationHubBridge.Draw=()=>{if(first && Button("first"))hits.Add("first"); if(Button("recall"))hits.Add("recall"); if(Button("dismiss"))hits.Add("dismiss");};
        GameObject Widget(string id)=>Mod.Widget(ImguiCaptureBridge.LatestTree.Root.Children.Single(c=>c.Text==id));
        Scenario("fallback + selection + submit + B + menu",()=>{Open(); var es=EventSystem.current; Check(es.currentSelectedGameObject!=null,"no initial selection"); mod.OnGUI(); es.MoveTo(Widget("recall")); es.currentSelectedGameObject.Click(); mod.OnGUI(); Check(hits.SequenceEqual(new[]{"recall"}),"submit failed"); Mod.B=true; mod.OnUpdate(); Mod.B=false; Released(); Check(!es.gameObject.activeSelf,"fallback remained active");});
        var gameES=new EventSystem{gameObject=new("game"),currentSelectedGameObject=new("inventory"),currentInputModule=new Il2CppMoon.Forsaken.RewiredInput.ForsakenStandaloneInputModule()}; EventSystem.current=gameES;
        Scenario("layout drift",()=>{Open(); Check(EventSystem.current==gameES,"duplicate event system"); mod.OnGUI(); hits.Clear(); Widget("recall").Click(); first=false; mod.OnGUI(); Check(hits.SequenceEqual(new[]{"recall"}),"wrong action");});
        Scenario("two clicks FIFO",()=>{hits.Clear(); Widget("dismiss").Click(); Widget("recall").Click(); mod.OnGUI(); mod.OnGUI(); mod.OnGUI(); Check(hits.SequenceEqual(new[]{"dismiss","recall"}),"queue order or duplicates");});
        Scenario("ambiguous action rejected",()=>{var draw=ExcavationHubBridge.Draw; hits.Clear(); Widget("recall").Click(); ExcavationHubBridge.Draw=()=>{if(Button("recall"))hits.Add("impostor"); draw();}; mod.OnGUI(); Check(hits.Count==0 && Mod.Toast.Contains("拒绝"),"new duplicate stole queued click"); ExcavationHubBridge.Draw=draw; mod.OnGUI();});
        Scenario("focus loss + stale listener",()=>{var old=Widget("dismiss"); Mod.Focus=false; mod.OnUpdate(); Released(); Mod.Focus=true; Open(); mod.OnGUI(); hits.Clear(); old.Click(); mod.OnGUI(); Check(hits.Count==0,"stale action");});
        Scenario("fault releases panel and retries next world",()=>{Mod.RefreshFails=true; mod.OnUpdate(); Released(); mod.OnUpdate(); Check(critical()==2,"repeated fault"); Mod.RefreshFails=false; NextWorld(); Open();});
        Scenario("world boundary before main-thread pump",()=>{Mod.NewWorld(); Check(Mod.MenusPass && Mod.Poll(7)==7,"one extra blocked frame"); mod.OnUpdate(); Released();});
        Scenario("idle never closes; session teardown does",()=>{Open(); for(int i=0;i<1000;i++) mod.OnUpdate(); Check(!Mod.MenusPass,"idle timeout"); Il2CppMoon.TheLoop.ViewFrame.Active=null; mod.OnUpdate(); Released();});
        Scenario("Escape releases menu immediately",()=>{Open(); Mod.Key=HubPolicy.VkEscape; mod.OnUpdate(); Released(); Mod.Key=0; mod.OnUpdate();});
        Scenario("consumer receipts: rejected, failed, applied; old session ignored",()=>{Open(); var reply=Nrfw.Ui.HubActionReceipt.Capture("squad/recall"); foreach(string outcome in new[]{"拒绝","失败","成功"}) {reply(outcome); mod.OnUpdate(); Check(Mod.Toast=="squad/recall: "+outcome,"missing result");} Mod.SetHubOpen(false); Open(); reply("旧结果"); mod.OnUpdate(); Check(!Mod.Toast.Contains("旧结果"),"late receipt crossed sessions"); Mod.SetHubOpen(false);});
        Scenario("unload",()=>{Open(); mod.OnDeinitializeMelon(); Released(); Mod.SetHubOpen(true); Released();});
        Console.WriteLine($"{passed}/{passed} runtime scenarios passed");
    }
}
