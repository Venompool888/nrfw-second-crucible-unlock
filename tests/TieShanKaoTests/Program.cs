using System.Reflection;
using System.Numerics;
using System.Text.Json;
using TieShanKao;
using Il2CppMoon.Forsaken;
using UnityEngine;

static void Test(bool ok,string label) {if(!ok)throw new Exception(label);}
// Optionally check the source export retained locally by the animator.
using var export = args.Length == 0 ? null : JsonDocument.Parse(File.ReadAllBytes(args[0]));
var source=export?.RootElement;
var rows=source?.GetProperty("clip").GetProperty("tracks").EnumerateArray().ToDictionary(t=>t.GetProperty("name").GetString()!,t=>t.GetProperty("values").EnumerateArray().Select(x=>x.GetSingle()).ToArray());
var path=Path.GetFullPath("src/TieShanKao/bin/Release/TieShanKao.dll");
var artifact=Assembly.LoadFile(path);
Test(artifact.GetManifestResourceNames().OrderBy(n=>n).SequenceEqual(new[]{"ball.png","dance.bin","icon.png"}),"assets");
var clip=new Motion(artifact.GetManifestResourceStream("dance.bin")!);
var pose=new Quaternion[clip.Bones.Length];
float worst=0;
for(int i=0;i<=900;i++){
 var t=i/75f;
 bool active=clip.Sample(t,pose,out var root,out var center,out var spin);
 Test(active==(i<668),"visibility at "+i);
 void TestQuaternion(string name,Quaternion q){
  if (rows == null) {
   var expected = name == "Basketball" ? clip.Spins[i] :
       clip.Rotations[i * clip.Bones.Length + Array.IndexOf(clip.Bones, name)];
   Test(1 - Math.Abs(Quaternion.Dot(q, expected)) < .000001f, "rotation sample at "+i);
   return;
  }
  var p=rows[name+".quaternion"];
  var k=i*4;
  float diff=1-Math.Abs(Quaternion.Dot(q,new(p[k],-p[k+1],-p[k+2],p[k+3])));
  Test(diff<.000001f,"rotation at "+i);
 }
 void TestPosition(string name, Vector3 v) {
  if (rows == null) {
   var expected = name == "Basketball" ? clip.Centers[i] : clip.Hips[i];
   var error = Vector3.Distance(expected, v);
   worst = Math.Max(worst, error);
   Test(error < .0001f, "position sample at "+i);
   return;
  }
  var p=rows[name+".position"];int k=i*3;
  var err=Vector3.Distance(new(-p[k],p[k+1],p[k+2]),v);
  worst=Math.Max(worst,err);
  Test(err<.0001f,"position at "+i);
 }
 TestPosition(clip.Bones[0],root);TestPosition("Basketball",center);
 TestQuaternion("Basketball",spin);
 for(int j=0;j<pose.Length;j++) TestQuaternion(clip.Bones[j],pose[j]);
}
Test(clip.Hips.Max(p=>p.Y)-clip.Hips.Min(p=>p.Y)>.1f,"hip movement");
Test(clip.Centers.Max(p=>p.Y)-clip.Centers.Min(p=>p.Y)>.4f,"ball movement");
var shoulder=Array.IndexOf(clip.Bones,"shoulderR1_base1_JNT");
Test(shoulder>=0 && Enumerable.Range(668,233).Any(i=>
 Math.Abs(Quaternion.Dot(clip.Rotations[668*21+shoulder],clip.Rotations[i*21+shoulder])) < .995f),"right shoulder movement");
Console.WriteLine(rows == null ? "Comparing against embedded keys." : "Comparing against original studio export.");
Console.WriteLine($"PASS 901 keys, 21 rotation tracks, hip and ball, max deviation {worst} m.");
var owner=new TieMod();var wheel=new Wheel(owner);wheel.Install();
var view=new GestureScreen();var page=view.CurrentPage;
var slot=page.Up;var old=slot.icon.sprite;view.EmptyGestureIcon=old;
var s=BindingFlags.Static|BindingFlags.NonPublic;
object? Fire(string hook,params object[] args)=>typeof(Wheel).GetMethod(hook,s)!.Invoke(null,args);
void Update()=>Fire("Refresh",view);
view.m_selectedSlot=slot;
Update();Test(slot.icon.sprite==owner.Icon&&view.GestureName.text=="铁山靠","highlight");
Test((bool)Fire("Confirm",view)! ==false&&owner.count==1&&view.closed&&slot.icon.sprite==old,"confirm and restore");
slot.Gesture=new object();page.UpRight.icon.sprite=null;
Update();Test(slot.icon.sprite==old&&page.UpRight.icon.sprite==owner.Icon,"skip equipped");
Test((bool)Fire("Press",view,slot)! ==true&&owner.count==1,"pass through");
Fire("Hide",view);
Test(page.UpRight.icon.sprite==null,"hide cleanup");
page.Right.Callout=new object();Update();Test(page.UpRight.icon.sprite==null,"skip callout page");
page.Right.Callout=null;view.GestureSwapScreen.IsVisible=true;Update();Test(page.UpRight.icon.sprite==null,"swap guard");
view.GestureSwapScreen.IsVisible=false;Update();
page.UpRight.Gesture=new object();page.UpRight.icon.sprite=new Sprite();
var newIcon=page.UpRight.icon.sprite;
Test((bool)Fire("Press",view,page.UpRight)! ==true,"other gesture installed while open");
Update();Test(page.UpRight.icon.sprite==newIcon,"preserve new sprite");
foreach(var item in new[]{page.Up,page.Down,page.Left,page.Right,page.UpLeft,page.UpRight,page.DownLeft,page.DownRight}){item.Gesture=new object();item.icon.sprite=new Sprite();}
Update();Test((bool)Fire("Confirm",view)! ==true,"full page");
wheel.Shutdown();Console.WriteLine("PASS simulated slot, selection, original, replacement, callout, full wheel.");
namespace TieShanKao{
 public class TieMod{
   public readonly Sprite Icon=new();public int count;public void Request(object? hero)=>count++;
   public TieMod LoggerInstance=>this;public void Warning(string text)=>throw new Exception(text);
 }
}
namespace HarmonyLib {
 public class Harmony { public Harmony(string id){} public void Patch(MethodInfo m, HarmonyMethod? prefix=null, HarmonyMethod? postfix=null){} public void UnpatchSelf(){} }
 public class HarmonyMethod {public HarmonyMethod(Type t,string n){}}
}
namespace UnityEngine {
 public class Sprite{}
 public struct Color{public static Color white=>new();}
 public static class Time {public static int frameCount=>10;}
 public class GameObject {public bool activeSelf=true;public bool activeInHierarchy=>activeSelf; public void SetActive(bool a)=>activeSelf=a;}
}
namespace UnityEngine.UI{
 public class Image {public GameObject gameObject=new(); public Sprite? sprite=new(); public Color color=new(); public bool enabled=true;}
}
namespace Il2CppMoon.Forsaken {
 public class GestureSlot {public UnityEngine.UI.Image icon=new();public object? Gesture,Callout;public GameObject gameObject=new();}
 public class GesturePage {public GestureSlot Up=new(),Down=new(),Left=new(),Right=new(),UpRight=new(),UpLeft=new(),DownRight=new(),DownLeft=new();}
 public class GestureScreen {
 public GesturePage CurrentPage=new(); public GestureSlot? m_selectedSlot; public bool closed=false,IsVisible=true,isActiveAndEnabled=true;public Sprite? EmptyGestureIcon;
 public class Caption{ public string text="";} public Caption GestureName=new(); public class Swap {public bool IsVisible=false;} public Swap GestureSwapScreen=new();
 public GestureScreen Context=>this; public object HeroView=>this;public void RequestBackClose()=>closed=true;
 public void Hide(){} public void OnUpdateActiveScreen(float t){} public void OnSlotPressed(GestureSlot s){} public void ConfirmSelectedGesture(){}
 }
}
