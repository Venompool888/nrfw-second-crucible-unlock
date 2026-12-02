using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;

public class FakeNative
{
    private static long next;
    public IntPtr Pointer { get; set; } = new IntPtr(++next);
    public T TryCast<T>() where T : class => this as T;
}

public class FakeDictionary<K, V> : FakeNative
{
    private readonly Dictionary<K, V> items = new Dictionary<K, V>();
    public int FailAfterAdd;
    public int Count => items.Count;
    public V this[K key] { get => items[key]; set => items[key] = value; }
    public bool ContainsKey(K key) => items.ContainsKey(key);
    public bool TryGetValue(K key, out V value) => items.TryGetValue(key, out value);
    public bool Remove(K key) => items.Remove(key);
    public void Add(K key, V value)
    {
        items.Add(key, value);
        if (FailAfterAdd > 0 && --FailAfterAdd == 0)
            throw new InvalidOperationException("Injected post-add failure");
    }
}

public class FakeList<T> : FakeNative
{
    private readonly List<T> items = new List<T>();
    public int FailAfterAdd;
    public int Count => items.Count;
    public T this[int index] { get => items[index]; set => items[index] = value; }
    public void RemoveAt(int index) => items.RemoveAt(index);
    public void Add(T value)
    {
        items.Add(value);
        if (FailAfterAdd > 0 && --FailAfterAdd == 0)
            throw new InvalidOperationException("Injected post-add failure");
    }
}

namespace UnityEngine
{
    public enum HideFlags { DontSave }
    public class Object : FakeNative
    {
        public string name;
        public HideFlags hideFlags;
        public static int Destroyed;
        public static void Destroy(Object value) { ++Destroyed; }
    }
    public class ScriptableObject : Object
    {
        public static int Created;
        // Mirrors real Unity runtime behavior: instantiating an abstract ScriptableObject
        // subclass (such as Il2Cpp.ActionDataAsset in global-metadata.dat) returns null.
        public static T CreateInstance<T>() where T : ScriptableObject
        {
            if (typeof(T).IsAbstract) return null;
            ++Created;
            return (T)Activator.CreateInstance(typeof(T));
        }
    }
}

namespace Il2CppQuantum
{
    public struct AssetGuid { public long Value; }
    public struct EntityRef { public ulong Raw; }
    public class AssetObject : FakeNative
    {
        private AssetGuid guid;
        private string path;
        public int Writes;
        public AssetGuid Guid { get => guid; set { guid = value; ++Writes; } }
        public int PathReads;
        public string Path { get { ++PathReads; return path; } set { path = value; ++Writes; } }
    }
    public abstract class ActionData : AssetObject
    {
        public static int Created;
        protected ActionData() { ++Created; }
    }
    public abstract class MeleeAttackDataBase : ActionData { }
    public class MeleeAttackData : MeleeAttackDataBase { }
    public class RangedAttackData : ActionData { }
    public class AnimatedActionData : ActionData { }
    public class UnsupportedActionData : ActionData { }
}

namespace Il2Cpp
{
    public abstract class AssetBase : UnityEngine.ScriptableObject
    {
        public AssetGuid AssetGuid;
        public static Func<AssetGuid, AssetObject> Resolve;
        public AssetObject AssetObject => Resolve(AssetGuid);
    }
    public abstract class CommonActionDataAsset : AssetBase { }
    public abstract class ActionDataAsset : CommonActionDataAsset { }
    public abstract class MeleeAttackDataBaseAsset : ActionDataAsset { }
    public class MeleeAttackDataAsset : MeleeAttackDataBaseAsset { }
    public class RangedAttackDataAsset : ActionDataAsset { }
    public abstract class AnimatedActionDataCommonAsset : ActionDataAsset { }
    public abstract class AnimatedActionDataBaseAsset : AnimatedActionDataCommonAsset { }
    public class AnimatedActionDataAsset : AnimatedActionDataBaseAsset { }
    public class RuntimeAssetResolutionContext : FakeNative
    {
        public FakeDictionary<AssetGuid, AssetObject> m_assetByGuid = new FakeDictionary<AssetGuid, AssetObject>();
        public FakeDictionary<AssetGuid, AssetBase> m_loadedWrappers = new FakeDictionary<AssetGuid, AssetBase>();
        public FakeDictionary<AssetGuid, object> m_wrappersBeingLoaded = new FakeDictionary<AssetGuid, object>();
        public FakeList<AssetObject> m_allAssets = new FakeList<AssetObject>();
        public AssetObject FindAsset(AssetGuid guid) => m_assetByGuid.TryGetValue(guid, out var asset) ? asset : null;
    }
}

namespace Il2CppMoon.Forsaken
{
    public class ActionView : FakeNative { }
    public class EntityView : FakeNative
    {
        public EntityRef EntityRef;
        public FakeDictionary<AssetGuid, ActionView> m_actionViewMap = new FakeDictionary<AssetGuid, ActionView>();
    }
}

namespace CrucibleUnlock
{
    internal static class EnemyRestorationOwnerScope
    {
        public static EnemyRestorationProfile ResolvedProfile;
        internal static bool TryGetProfile(EntityView view, EnemyRestorationCatalog catalog, out EnemyRestorationProfile profile)
        {
            profile = ResolvedProfile;
            return view != null && catalog != null && profile != null;
        }
    }

    internal static class TrialRepairLog
    {
        public static readonly List<string> Logs = new List<string>();
        public static void Write(string text) => Logs.Add(text);
    }
}
