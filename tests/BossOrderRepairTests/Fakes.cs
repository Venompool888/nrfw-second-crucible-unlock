using System;
using System.Collections.Generic;

namespace HarmonyLib
{
    class Harmony { public string Id; public Harmony(string id) { Id = id; } public void UnpatchSelf() { CrucibleUnlock.TrialRepairLog.Unpatched++; } }
}
namespace Il2CppSystem.Collections.Generic { class List<T> : System.Collections.Generic.List<T> { } }
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    class Il2CppStructArray<T>
    {
        readonly T[] items; public int Length => items.Length;
        public Il2CppStructArray(int size) { items = new T[size]; }
        public T this[int i] { get => items[i]; set => items[i] = value; }
    }
}
namespace Il2CppQuantum
{
    using Il2CppInterop.Runtime.InteropTypes.Arrays;
    struct AssetGuid { public long Value; }
    enum InfiniteDungeonFloorType { Arena = 2, Boss = 3, Reward = 4 }
    struct AssetRefNuggetData { public AssetGuid Id; }
    struct AssetRefInfiniteDungeonFloorData { public AssetGuid Id; }
    class AssetObject
    {
        static long _next = 1000;
        public readonly IntPtr Pointer = new IntPtr(++_next);
        public AssetGuid Guid;
        public T TryCast<T>() where T : class => this as T;
    }
    class InfiniteDungeonPlaylistEntry
    {
        public bool RandomizedFromType; public InfiniteDungeonFloorType FloorType;
        public AssetRefInfiniteDungeonFloorData SpecificFloor;
        public int NuggetWrites; public bool CorruptWrites;
        Il2CppStructArray<AssetRefNuggetData> _nuggets;
        public Il2CppStructArray<AssetRefNuggetData> Nuggets
        {
            get => _nuggets;
            set
            {
                NuggetWrites++;
                if (CorruptWrites && value != null && value.Length == 1 && value[0].Id.Value != Original)
                { var bad = new Il2CppStructArray<AssetRefNuggetData>(1); bad[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = 7 } }; _nuggets = bad; return; }
                _nuggets = value;
            }
        }
        public long Original;
        public string Marker = "native-field";
    }
    class InfiniteDungeonPlaylist : AssetObject
    {
        public Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry> Entries = new();
    }
    class FakeResourceManager
    {
        public readonly Dictionary<long, AssetObject> Assets = new();
        public AssetObject GetAsset(AssetGuid id) => Assets.TryGetValue(id.Value, out var a) ? a : null;
    }
    class FakeContext { public FakeResourceManager ResourceManager = new(); }
    class Frame { public readonly FakeContext Context = new(); }
    class InitializeContentSystem { public void OnInit(Frame frame) { } }
}
namespace CrucibleUnlock
{
    static class TrialRepairLog
    {
        public static readonly List<string> Lines = new();
        public static readonly List<string> Patches = new();
        public static int Unpatched;
        public static bool FailPatch;
        public static void Write(string text) { Lines.Add(text); }
        public static void Patch(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, Type patchType, string prefix = null, string postfix = null, Type returnType = null)
        {
            if (FailPatch) throw new InvalidOperationException("patch failure");
            Patches.Add(type.Name + "." + name + "/" + (prefix ?? "-") + "/" + (postfix ?? "-"));
        }
    }
}
