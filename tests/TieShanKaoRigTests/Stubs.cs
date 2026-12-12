global using Vector3=System.Numerics.Vector3;
global using Quaternion=System.Numerics.Quaternion;
using UnityEngine;
using Bones=Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Transform>;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays {
 public class Il2CppReferenceArray<T> {
   public T[] Values;
   public Il2CppReferenceArray(int n){Values=new T[n];}
   public T this[int i]{get=>Values[i];set=>Values[i]=value;}
   public int Length=>Values.Length;
   public Il2CppReferenceArray<T> Clone()=>new(Length){Values=(T[])Values.Clone()};
 }
}
namespace Il2CppMoon.Forsaken{
 public class HeroView{
  public HeroItemView LeftHandItemView=new HeroWeaponView(), RightHandItemView=new HeroWeaponView();
  public HeroView AvatarView=>this;
  public Transform transform=new GameObject("hero").transform;
  public GameObject ModelGroup=>transform.gameObject;
  public Transform? RightHandWeaponSocket=new GameObject("armR1_hand_weapon_socket").transform;
  public Transform? LeftHandWeaponSocket=new GameObject("armL1_hand_weapon_socket").transform;
  public Transform? LeftHandShieldSocket=new GameObject("armL1_forearm_shield_socket").transform;
  public Transform? LeftHandCrossbowSocket=new GameObject("armL1_hand_crossbow_socket").transform;
 }
 public class HeroItemView:Component{public T? TryCast<T>() where T:class=>this as T;}
 public class HeroWeaponView: HeroItemView{
  public Renderer LeftWeaponRenderer=new(),RightWeaponRenderer=new();
  public Transform? RightHandWeaponTransform, LeftHandWeaponTransform;
 }
 public class HeroShieldView: HeroItemView{
  public GameObject? Shield, FxHook;
  public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Renderer>? m_meshRenderers;
 }
}
namespace UnityEngine{
 public class Object{
  public static List<Object> World=new();
  static int id; public IntPtr Pointer=new(++id);
  public static T[] FindObjectsOfType<T>()=>World.OfType<T>().ToArray();
  public static void Destroy(GameObject go){go.activeInHierarchy=false;}
 }
 public enum HideFlags {HideAndDontSave}
 public class GameObject:Object{
   public Transform transform; public string name;
   public bool activeInHierarchy=true; public HideFlags hideFlags;
   public GameObject(string n){transform=new Transform(this);name=n;World.Add(this);}
 }
 public class Component:Object{
   public GameObject gameObject;public string name=>gameObject.name;
   public List<Renderer> renderers=new();
   public T[] GetComponentsInChildren<T>(bool inactive)=>renderers.OfType<T>().ToArray();
   public Component(GameObject? go=null){gameObject=go??new GameObject("part");}
 }
 public class Transform:Component{
   public Transform? parent;
   public Vector3 localPosition,localScale=Vector3.One;
   public Quaternion localRotation=Quaternion.Identity;
   public Transform(GameObject go):base(go){}
   public Vector3 position=>parent==null?localPosition:Vector3.Transform(localPosition,parent.rotation)+parent.position;
   public Quaternion rotation=>parent==null?localRotation:parent.rotation*localRotation;
   public Vector3 lossyScale=>localScale;
   public void SetParent(Transform p,bool _) => throw new NotSupportedException("Method unstripping failed");
   public void SetParent(Transform p,bool _,bool __) => parent=p;
   public bool IsChildOf(Transform root)=>this==root||(parent?.IsChildOf(root)??false);
   public void SetPositionAndRotation(Vector3 v,Quaternion q)=>SetLocalPositionAndRotation(v,q);
   public void SetLocalPositionAndRotation(Vector3 v,Quaternion q){localPosition=v;localRotation=q;}
 }
 public class Renderer:Component{public bool enabled=true;}
 public class SkinnedMeshRenderer:Renderer{
   public Transform? rootBone;
   public object sharedMesh=new();
   private Bones _bones=new(0);
   public Bones bones {get=>_bones.Clone();set=>_bones=value.Clone();}
 }
}
