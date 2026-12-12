using UnityEngine;
using TieShanKao;
using Il2CppMoon.Forsaken;
using System.Text.Json;
using Bones=Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Transform>;

static void Check(bool ok,string text){if(!ok)throw new Exception(text);}
var take=new Motion(File.OpenRead("src/TieShanKao/Assets/TieShanKao.motion"));
// A minimal synthetic rig exercises re-parenting without shipping any game models.
// With a local bindings export, replay its actual transforms and garment mappings instead.
static JsonDocument SyntheticFixture(Motion take)
{
 var bones=new List<object>();
 void Add(string name,string? parent,float x=0,float y=0) =>
  bones.Add(new { name,parent,position=new[]{x,y,0f},rotation=new[]{0f,0f,0f,1f} });
 Add("root_JNT",null);
 foreach(var name in take.Bones) {
  var parent=name switch {
   "armR1_mainJoint3_JNT"=>"armR1_mainJoint2_JNT",
   "armR1_mainJoint2_JNT"=>"armR1_mainJoint1_JNT",
   "armR1_mainJoint1_JNT"=>"shoulderR1_base1_JNT",
   "shoulderR1_base1_JNT"=>take.Bones[3],
   _=> "root_JNT"
  };
  Add(name,parent,name.StartsWith("armR") ? .25f : 0f,name==take.Bones[3] ? 1f : 0f);
 }
 Add("armR1_mainJoint3_SKN","armR1_mainJoint3_JNT",.05f);
 var bindings=new {
  gloves_MDL=new[]{"armR1_mainJoint2_JNT","armR1_mainJoint3_SKN"},
  pants_MDL=take.Bones.Take(3).ToArray(),
  torso_MDL=take.Bones
 };
 return JsonSerializer.SerializeToDocument(new { bones, bindings });
}
using var fixture=args.Length == 0 ? SyntheticFixture(take) : JsonDocument.Parse(File.ReadAllBytes(args[0]));
var d=fixture.RootElement;
var nodes=new Dictionary<string,Transform>();
foreach(var bone in d.GetProperty("bones").EnumerateArray()){
 var key=bone.GetProperty("name").GetString()!;
 var node=nodes[key]=new GameObject(key).transform;
 var parent=bone.GetProperty("parent").GetString();
 if(parent!=null)node.SetParent(nodes[parent],false,false);
 var p=bone.GetProperty("position");var q=bone.GetProperty("rotation");
 node.localPosition=new(-p[0].GetSingle(),p[1].GetSingle(),p[2].GetSingle());
 node.localRotation=new(q[0].GetSingle(),-q[1].GetSingle(),-q[2].GetSingle(),q[3].GetSingle());
}
var hero=new HeroView();
var skins=new Dictionary<string,SkinnedMeshRenderer>();
var originals=new Dictionary<SkinnedMeshRenderer,Bones>();
var other=new SkinnedMeshRenderer{bones=new Bones(1)};
var spare=new GameObject("other player").transform;
var b0=new Bones(1);b0[0]=spare;other.bones=b0;UnityEngine.Object.World.Add(other);
foreach(var binding in d.GetProperty("bindings").EnumerateObject()){
 var data=binding.Value;
 var mesh=skins[binding.Name]=new SkinnedMeshRenderer();
 var array=new Bones(data.GetArrayLength());
 for(int j=0;j<array.Length;j++){
  var bone=data[j].GetString()!;
  array[j]=nodes.GetValueOrDefault(bone)??new GameObject(bone).transform;
 }
 originals[mesh]=array;
 mesh.bones=array;
 if(binding.Name!="gloves_MDL")hero.transform.renderers.Add(mesh);
 UnityEngine.Object.World.Add(mesh);
}
var left=hero.LeftHandItemView.LeftWeaponRenderer;
var right=hero.RightHandItemView.RightWeaponRenderer;
var hidden=new Renderer{enabled=false};
hero.LeftHandItemView.renderers.AddRange(new[]{left,hidden});
var root=nodes["root_JNT"];
var src=take.Bones.Select(k=>nodes[k]).ToArray();
var buffer=new Quaternion[src.Length];
foreach(var count in new[]{901,234}){
 using(var rig=new DisplayRig(hero,root,src,true,Console.WriteLine)){
  Check(!left.enabled && !right.enabled && !hidden.enabled,"hidden both");
  var wrist=skins["gloves_MDL"].bones[1];var live=nodes["armR1_mainJoint3_SKN"];
  Check(wrist!=live && wrist.name=="TSK."+live.name,"distinct skeleton");
  var start=live.position;
  var originalHip=src[0].localPosition;
  var originalRotation=src[0].localRotation;
  float max=0;
  for(int i=0;i<count;i++){
   float seconds=i/75f;
   take.Sample(seconds,buffer,out var hip,out _,out _);
   if(i==150)right.enabled=true;
   rig.Apply(seconds,1,hip,buffer);
   Check(!left.enabled && !right.enabled && !hidden.enabled,"keep both hands empty");
   Check(src[0].localRotation==originalRotation && src[0].localPosition==originalHip,"do not write live");
   Check(live.position==start,"live untouched");
   Check(other.bones[0]==spare,"unrelated skin unchanged");
   max=Math.Max(max,Vector3.Distance(wrist.position,start));
  }
  Console.WriteLine($"Max independent hand travel {max:F3}m");
  Check(max>.4f,"arm movement");
 }
 Check(left.enabled&&right.enabled&&!hidden.enabled,"restore original visibility");
 foreach(var (mesh,bones) in originals)Check(mesh.bones.Values.SequenceEqual(bones.Values),"restore");
}
using(var rig=new DisplayRig(hero,root,src,false,Console.WriteLine)){
 Check(left.enabled&&right.enabled,"preference");
 var skin=skins["pants_MDL"];var changed=skin.bones;changed[0]=spare;skin.bones=changed;
}
Check(skins["pants_MDL"].bones[0]==spare,"respect another binding");
Console.WriteLine("PASS: full playback, interruption, visibility, unrelated avatar, concurrent binding");
