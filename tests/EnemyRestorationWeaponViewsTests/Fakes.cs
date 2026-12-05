using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppQuantum;
using Il2CppMoon;
using Il2CppMoon.Pooling;

public class FakeNative
{
    private static long next;
    public IntPtr Pointer { get; set; } = new IntPtr(++next);
    public T TryCast<T>() where T : class => this as T;
}
public class FakeDictionary<K,V> : FakeNative
{
    private readonly Dictionary<K,V> items = new Dictionary<K,V>();
    public int FailAfterAdd;
    public int Count => items.Count;
    public V this[K key] { get => items[key]; set => items[key] = value; }
    public bool ContainsKey(K key) => items.ContainsKey(key);
    public bool TryGetValue(K key, out V value) => items.TryGetValue(key, out value);
    public bool Remove(K key) => items.Remove(key);
    public void Add(K key,V value) { items.Add(key,value); if(FailAfterAdd>0 && --FailAfterAdd==0) throw new InvalidOperationException("Injected post-add failure"); }
}
public class FakeList<T> : FakeNative
{
    private readonly List<T> items=new List<T>();
    public int FailAfterAdd;
    public int Count=>items.Count;
    public T this[int index] {get=>items[index];set=>items[index]=value;}
    public void RemoveAt(int index)=>items.RemoveAt(index);
    public void Add(T value) {items.Add(value);if(FailAfterAdd>0 && --FailAfterAdd==0) throw new InvalidOperationException("Injected post-add failure");}
}
namespace UnityEngine
{
    public enum HideFlags {DontSave}
    public class Object:FakeNative {
        public bool NativeDestroyed;
        public static bool operator ==(Object a,Object b) => ReferenceEquals(a,b) || (a is null && b.NativeDestroyed) || (b is null && a.NativeDestroyed);
        public static bool operator !=(Object a,Object b) => !(a==b);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => base.GetHashCode();
        public string name;public HideFlags hideFlags;public static int Destroyed; public static GameObject Instantiate(GameObject source, Transform parent, bool world) => new GameObject(); public static void Destroy(Object value) {++Destroyed;}}
    public class Component:Object { public Transform transform; }
    public class Transform:Component { public GameObject gameObject; public Vector3 localScale,localPosition; public Quaternion localRotation; public int childCount; public Transform GetChild(int i)=>throw new IndexOutOfRangeException(); }
    public class ParticleSystem:Component { public void Play(bool children) {} public void Stop(bool children) {} }
    public struct Quaternion { public static Quaternion identity => default; }
    public struct Vector3 { public Vector3(float x,float y,float z) {} }
    public class GameObject:Object
    {
        public Component Component,Child;
        public Transform transform; public bool activeSelf; public void SetActive(bool value) => activeSelf=value;
        public Component[] GetComponents(Il2CppSystem.Type type)=>Array.Empty<Component>();
        public Component GetComponent(Type type)=>type.IsInstanceOfType(Component)?Component:null;
    }
    public class ScriptableObject:Object
    {
        public static int Created;
        public static T CreateInstance<T>() where T:ScriptableObject,new() {++Created;return new T();}
    }
}
namespace Il2CppSystem { public class Type { public static implicit operator Type(System.Type t)=>new Type(); } }
namespace Il2CppMoon.Forsaken
{
    public class EntityView:UnityEngine.Component {}
    public class HumanoidEnemyView:EntityView { public bool IsBoundToEntity; public ActionView CurrentActionLayerActionView; }
    public class ActionView { public Il2Cpp.AssetBase QuantumAsset; public float ActionViewTime; }
    public class SingleInstanceCascadeView {} public class ReactiveForceAnimator {}
}
namespace Il2CppMoon.Timeline { public class MoonTimeline {} }
namespace Il2CppMoon.Wwise { public class SoundHost {} public class WwiseSoundAnimator {} }
namespace CrucibleUnlock
{
    internal static class EnemyRestorationRuntime { internal static bool CurrentViewsReady => true; }
    internal static class EnemyRestorationOwnerScope { internal static bool TryGetProfile(Il2CppMoon.Forsaken.HumanoidEnemyView owner, EnemyRestorationCatalog catalog, out EnemyRestorationProfile profile) { profile = null; return false; } }
    internal static class TrialRepairLog { internal static void Write(string message) {} }
}
namespace Il2CppInterop.Runtime {public static class Il2CppType {public static Type Of<T>()=>typeof(T);}}
namespace Il2CppQuantum
{
    public struct AssetGuid {public long Value;}
    public class AssetObject:FakeNative
    {
        private AssetGuid guid; private string path;public int Writes;
        public AssetGuid Guid {get=>guid;set{guid=value;++Writes;}}
        public string Path {get=>path;set{path=value;++Writes;}}
    }
    public class EnemyWeaponData:AssetObject {public static int Created;public EnemyWeaponData(){++Created;}}
    public interface IAssetResolutionContext {AssetObject FindAsset(AssetGuid guid);}
}
namespace Il2CppMoon {public struct SerializableGuid {public ulong m_data1,m_data2;}}
namespace Il2CppMoon.Pooling
{
    public struct PooledPrefabRef {public SerializableGuid Guid;}
    public class PoolingSystem:FakeNative
    {
        public static PoolingSystem Active;
        public class PrefabData {public UnityEngine.GameObject RootInstance,Asset;public string LoadKey; public PooledPrefabRef Prefab;}
        public class Op {public PrefabData Data;public UnityEngine.GameObject Result=>Data.Asset;}
        public PrefabData[] m_prefabs;
        public bool Done=true;
        public int Loads;
        public bool TryResolvePrefab(PooledPrefabRef prefab,out int index)
        {
            index=Array.FindIndex(m_prefabs,p=>p.Prefab.Guid.m_data1==prefab.Guid.m_data1 && p.Prefab.Guid.m_data2==prefab.Guid.m_data2);
            return index>=0;
        }
        public Op LoadOpCreate(string key) {++Loads;return new Op{Data=Array.Find(m_prefabs,p=>p.LoadKey==key)};}
        public bool LoadOpDone(Op op)=>Done;
    }
}
namespace Il2Cpp
{
    public class EnemyItemDataBaseAsset:AssetBase {}
    public class EnemyWeaponView:UnityEngine.Component {}
    public class AssetBase:UnityEngine.ScriptableObject
    {
        public AssetGuid AssetGuid;
        public static Func<AssetGuid,AssetObject> Resolve;
        public AssetObject AssetObject=>Resolve(AssetGuid);
    }
    public class EnemyWeaponDataAsset:AssetBase
    {
        public PooledPrefabRef PrefabRef;
        public EnemyWeaponData Get(IAssetResolutionContext ctx)=>(EnemyWeaponData)ctx.FindAsset(AssetGuid);
    }
    public class RuntimeAssetResolutionContext:FakeNative,IAssetResolutionContext
    {
        public FakeDictionary<AssetGuid,AssetObject> m_assetByGuid=new FakeDictionary<AssetGuid,AssetObject>();
        public FakeDictionary<AssetGuid,AssetBase> m_loadedWrappers=new FakeDictionary<AssetGuid,AssetBase>();
        public FakeDictionary<AssetGuid,object> m_wrappersBeingLoaded=new FakeDictionary<AssetGuid,object>();
        public FakeList<AssetObject> m_allAssets=new FakeList<AssetObject>();
        public Dictionary<long,AssetBase> Sources=new Dictionary<long,AssetBase>();
        public bool TryFindWrapperImpl(AssetGuid guid,out AssetBase source,bool load)=>Sources.TryGetValue(guid.Value,out source);
        public T Cast<T>()=>(T)(object)this;
        public AssetObject FindAsset(AssetGuid guid)=>m_assetByGuid.TryGetValue(guid,out var asset)?asset:null;
    }
}
