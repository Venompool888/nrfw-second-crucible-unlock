using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
namespace UnityEngine
{
    class Object:Il2CppSystem.Object
    {
        public static readonly HashSet<Object> Live=new(); public string name {set=>Fault.Hit("mesh-name");} public static void DontDestroyOnLoad(Object o)=>Fault.Hit("persistent");
        public static void Destroy(Object o){if(o is GameObject g)foreach(var child in g.Children.ToArray())Destroy(child);Live.Remove(o);}
        public static T Instantiate<T>(T o,Transform parent)where T:Il2Cpp.FarmableCropView,new(){var v=new T();v.transform.parent=parent;return v;}
    }
    class Transform {readonly GameObject owner;public Transform(GameObject g)=>owner=g;public Transform parent {set{Fault.Hit("parent");value.owner.Children.Add(owner);}}public Vector3 position,localPosition,localScale;public Quaternion rotation,localRotation;}
    class GameObject:Object {public List<GameObject> Children=new();public Transform transform;public GameObject(string n){Live.Add(this);transform=new(this);}public T AddComponent<T>()where T:new(){Fault.Hit("component");return new T();}}
    class Mesh:Object {public Mesh()=>Live.Add(this); public Il2CppStructArray<Vector3> vertices,normals;public Il2CppStructArray<Vector2> uv; public Il2CppStructArray<int> triangles;public void RecalculateBounds()=>Fault.Hit("bounds");}
    class Material:Object {static int created;readonly int id;public static void Reset()=>created=0;public Material(Shader s){Live.Add(this);id=++created;}public bool HasProperty(string key)=>Fault.Read("material-"+id,true);public void SetColor(string k,Color c){}public Color color; public HideFlags hideFlags;}
    enum HideFlags {DontSave} class Shader {public static Shader Find(string k)=>new();} class MeshFilter {public Mesh sharedMesh;}class MeshRenderer {public Material sharedMaterial; public Transform transform;}
    struct Vector2 {public Vector2(float x,float y){}}struct Vector3 {public Vector3(float x,float y,float z){} public static Vector3 zero,up,one;}struct Color {public Color(float r,float g,float b,float a){}} struct Quaternion {public static Quaternion identity;public static Quaternion Euler(float a,float b,float c)=>default;}
}
namespace Il2Cpp
{
    class HeroItemDataAsset { public AssetGuid AssetGuid=>Fault.Read("guid",new AssetGuid{Value=Farming.FarmingPolicy.FarmHoeItemGuid}); }
    class RuntimeAssetResolutionContext:Il2CppSystem.Object {public int Reads;public bool TryFindWrapperImpl(AssetGuid id,out Il2CppSystem.Object o,bool b){Reads++;o=null;return false;}}
    class FarmableCropDataAsset:Il2CppSystem.Object {public FarmableCropView CropView;}
    class FarmableCropView:UnityEngine.Object {public UnityEngine.GameObject gameObject=new("crop"); public UnityEngine.Transform transform=>gameObject.transform;public void Harvest(){}public void SetState(FarmableTileState a,FarmableTileState b){} }
}
namespace Il2CppMoon.Forsaken {static class Core {public static Il2Cpp.RuntimeAssetResolutionContext AssetCtx=new();}}
namespace Il2CppMoon.TheLoop
{
    class ViewFrame {public static ViewFrame Active=new(); public bool IsDisposed; public (int,PlayersApi) Players=>(0,new());}
    class PlayersApi { public static ulong Hero=1;public bool TryGetBoundHeroEntity(out EntityRef e){Fault.Hit("hero");e=new(){Raw=Hero};return e.IsValid;}}
}
