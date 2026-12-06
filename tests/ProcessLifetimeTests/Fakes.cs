using Il2Cpp;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Nrfw;

// Count even failed reads: a catch in production must not hide a poison access.
internal static class Engine
{
    internal static int Calls;
    internal static void Touch() => Calls++;
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T>
    {
        private static long _serial;
        private readonly IntPtr _pointer = (IntPtr)Interlocked.Increment(ref _serial);
        public IntPtr Pointer { get { Engine.Touch(); return _pointer; } }
        internal readonly T[] Data;
        public Il2CppReferenceArray(T[] items) { Engine.Touch(); Data = items; }
        public int Length { get { Engine.Touch(); return Data.Length; } }
        public T this[int i] { get { Engine.Touch(); return Data[i]; } }
    }
}
namespace Il2CppQuantum
{
    public class Proxy
    {
        internal IntPtr Address;
        public IntPtr Pointer { get { Engine.Touch(); return Address; } }
    }
    public record struct AssetGuid(long Value);
    public class AssetObject : Proxy { }
    public class Game : Proxy { public bool IsOffline => true; }
    public class Frame { public Game Game { get { Engine.Touch(); return new(); } } public Proxy InstanceDataStorage => new(); }
    public class VendorTableData : Proxy
    {
        public class VendorTableItem : Proxy { }
        internal Il2CppReferenceArray<VendorTableItem> Raw;
        internal bool FailBefore, FailAfter, FailRead, LoseReadAfterWrite, IgnoreWrite;
        public Il2CppReferenceArray<VendorTableItem> Items
        {
            get { Engine.Touch(); if (FailRead) throw new IOException(); return Raw; }
            set { Engine.Touch(); if (FailBefore) throw new IOException(); if (IgnoreWrite) return; Raw = value; if (LoseReadAfterWrite) FailRead = true; if (FailAfter) throw new IOException(); }
        }
    }
}
namespace Il2Cpp
{
    public class AssetBase : Proxy { public AssetGuid AssetGuid; }
    public class HeroItemDataAsset : AssetBase { }
    public class RuntimeAssetResolutionContext : Proxy
    {
        public Dictionary<AssetGuid, AssetBase> m_loadedWrappers = new();
        public Dictionary<AssetGuid, AssetObject> m_assetByGuid = new();
        public Dictionary<AssetGuid, bool> m_wrappersBeingLoaded = new();
    }
}
namespace Il2CppMoon.TheLoop
{
    public class Handle { public bool SessionHasManualDestructionInProgress() => false; public bool GameStarted => true; public Game Game => new(); }
    public class Handler { public Handle CurrentlyBoundHandle => new(); }
    public class ViewFrame
    {
        public static ViewFrame Active { get { Engine.Touch(); return new(); } }
        public bool IsDisposed => false;
        public Tuple<Handler> SessionHandler => Tuple.Create(new Handler());
        public Frame GetQtnVerified() => new();
    }
}
namespace Il2CppMoon.Forsaken { public static class Core { public static RuntimeAssetResolutionContext AssetCtx => new(); } }
namespace Nrfw { internal static class ExcavationModeGate { internal static bool IsConfirmedOfflineSession(IntPtr game, IntPtr storage, bool offline) => offline; } }
namespace MelonLoader
{
    public abstract class MelonMod { public virtual void OnApplicationQuit() { } public virtual void OnDeinitializeMelon() { } }
    public static class MelonCoroutines
    {
        internal static readonly List<System.Collections.IEnumerator> Started = new();
        public static void Start(System.Collections.IEnumerator it) => Started.Add(it);
    }
}
namespace NRFWWeapons
{
    public sealed partial class WeaponsMod : MelonLoader.MelonMod
    {
        internal static bool _enabled;
        internal static readonly ResolverViews Releases = new(_ => { }, _ => { });
        internal static int Retires, Unpatches, Flushes;
        private sealed class Owner { internal void UnpatchSelf() => Unpatches++; }
        private static readonly Owner _textHarmony = new(), _simHarmony = new();
        private static void RetireWeaponViews() { Engine.Touch(); Retires++; }
        internal static int SoftChainDisposals;
        private static void DisposeAllNunchakuSoftChains(bool clearMeshCache) { Engine.Touch(); SoftChainDisposals++; }
        private static void Flush() => Flushes++;
        private static void Write(string _) { }
    }
}
