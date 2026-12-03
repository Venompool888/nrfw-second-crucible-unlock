using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace WorldExtrasRuntimeTests
{
    internal static class Inject
    {
        internal static int Steps, ThrowAt, Writes;
        internal static bool CorruptInvoke, MismatchInvoke;
        internal static void Step() { if (++Steps == ThrowAt) throw new InvalidOperationException("build stage " + Steps); }
    }
}
namespace UnityEngine
{
    public class Sprite : Il2CppQuantum.Native { }
}
namespace Il2CppInterop.Runtime
{
    public static class Il2CppClassPointerStore<T>
    {
        public static IntPtr NativeClassPtr = IL2CPP.ClassFor(typeof(T));
    }
    public static class Il2CppException
    {
        public static void RaiseExceptionIfNecessary(IntPtr ex)
        {
            if (ex != IntPtr.Zero) throw new InvalidOperationException("fake il2cpp exception");
        }
    }
    public static unsafe class IL2CPP
    {
        internal static readonly IntPtr ViewClassPtr = (IntPtr)0x70001000L;
        internal static readonly IntPtr DictClassPtr = (IntPtr)0x70002000L;
        internal static readonly IntPtr TitleFieldPtr = (IntPtr)0x70003000L;
        internal static readonly IntPtr DictAddMethodPtr = (IntPtr)0x70004000L;
        private static readonly IntPtr DictAddNamePtr = Marshal.StringToHGlobalAnsi("Add");
        private static readonly ConcurrentDictionary<IntPtr, object> Objects = new();
        private static readonly ConcurrentDictionary<IntPtr, IntPtr> Classes = new();

        internal static IntPtr ClassFor(Type t) => t == typeof(Il2CppMoon.Forsaken.CompendiumCollectionViewData) ? ViewClassPtr : DictClassPtr;
        internal static void Register(IntPtr ptr, object obj, IntPtr cls)
        {
            Objects[ptr] = obj;
            Classes[ptr] = cls;
        }

        public static bool il2cpp_class_is_valuetype(IntPtr cls) => cls == ViewClassPtr;
        public static IntPtr il2cpp_object_get_class(IntPtr obj) => Classes.TryGetValue(obj, out var c) ? c : IntPtr.Zero;
        public static int il2cpp_class_instance_size(IntPtr cls) => cls == ViewClassPtr ? 72 : 64;
        public static IntPtr GetIl2CppField(IntPtr cls, string name) => cls == ViewClassPtr && name == "Title" ? TitleFieldPtr : IntPtr.Zero;
        public static uint il2cpp_field_get_offset(IntPtr field) => field == TitleFieldPtr ? 16u : 0u;
        public static IntPtr il2cpp_object_unbox(IntPtr obj) => il2cpp_object_get_class(obj) == ViewClassPtr ? IntPtr.Add(obj, 16) : IntPtr.Zero;
        public static IntPtr il2cpp_class_get_parent(IntPtr cls) => IntPtr.Zero;
        public static IntPtr il2cpp_class_get_method_from_name(IntPtr cls, string name, int args) => cls == DictClassPtr && name == "Add" && args == 2 ? DictAddMethodPtr : IntPtr.Zero;
        public static IntPtr il2cpp_method_get_name(IntPtr method) => method == DictAddMethodPtr ? DictAddNamePtr : IntPtr.Zero;
        public static uint il2cpp_method_get_param_count(IntPtr method) => method == DictAddMethodPtr ? 2u : 0u;

        public static IntPtr il2cpp_runtime_invoke(IntPtr method, IntPtr obj, void** args, ref IntPtr exc)
        {
            exc = IntPtr.Zero;
            if (method != DictAddMethodPtr || !Objects.TryGetValue(obj, out var target) ||
                target is not Il2CppSystem.Collections.Generic.Dictionary<Il2CppMoon.Forsaken.CompendiumItemCategory, Il2CppMoon.Forsaken.CompendiumCollectionViewData> dict)
                throw new InvalidOperationException("unexpected il2cpp_runtime_invoke target");

            var key = (Il2CppMoon.Forsaken.CompendiumItemCategory)(*(int*)args[0]);
            IntPtr payloadPtr = (IntPtr)args[1];
            IntPtr src = WorldExtrasRuntimeTests.Inject.CorruptInvoke ? IntPtr.Subtract(payloadPtr, 16) : payloadPtr;
            var copied = Il2CppMoon.Forsaken.CompendiumCollectionViewData.FromPayload(src);
            if (WorldExtrasRuntimeTests.Inject.MismatchInvoke) copied.SortOrder += 999;
            dict.NativeInsertUnboxed(key, copied);
            return IntPtr.Zero;
        }
    }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    using WorldExtrasRuntimeTests;
    public class Il2CppStructArray<T>
    {
        readonly T[] data;
        public Il2CppStructArray(int length) { Inject.Step(); data = new T[length]; }
        public int Length => data.Length;
        public T this[int i] { get { Inject.Step(); return data[i]; } set { Inject.Step(); ++Inject.Writes; data[i] = value; } }
    }
}
namespace Il2CppSystem.Collections.Generic
{
    using Il2CppInterop.Runtime;
    using Il2CppMoon.Forsaken;
    using WorldExtrasRuntimeTests;
    public class List<T> : System.Collections.Generic.List<T>
    {
        public new void Clear() { Inject.Step(); ++Inject.Writes; base.Clear(); }
        public new void Add(T t) { Inject.Step(); ++Inject.Writes; base.Add(t); }
    }
    public class Dictionary<TKey, TValue> : Native
    {
        private readonly System.Collections.Generic.Dictionary<TKey, TValue> _inner = new();
        public int ProxyAddCalls { get; private set; }
        public Dictionary() { IL2CPP.Register(Pointer, this, IL2CPP.DictClassPtr); }
        public bool ContainsKey(TKey key) => _inner.ContainsKey(key);
        public bool Remove(TKey key) => _inner.Remove(key);
        public TValue this[TKey key] => _inner[key];
        public void Add(TKey key, TValue value)
        {
            ++ProxyAddCalls;
            if (value is CompendiumCollectionViewData view)
            {
                // Reproduces Il2CppInterop's un-unboxed boxed-pointer bug: copies from boxed Pointer (+0) instead of +16.
                _inner.Add(key, (TValue)(object)CompendiumCollectionViewData.FromPayload(view.Pointer));
                return;
            }
            _inner.Add(key, value);
        }
        internal void SeedClean(TKey key, TValue value) => _inner[key] = value;
        internal void NativeInsertUnboxed(TKey key, TValue value) => _inner.Add(key, value);
    }
}
namespace Il2CppPhoton.Deterministic { public class DeterministicFrame { } public struct FP { public long RawValue; } }
namespace Il2CppQuantum
{
    using WorldExtrasRuntimeTests;
    public class Native
    {
        static int next;
        public IntPtr Pointer { get; } = (IntPtr)Interlocked.Increment(ref next);
        public T TryCast<T>() where T : class => this as T;
    }
    public class InitializeContentSystem { public void OnInit(Frame f) { } }
    public class MoonQuantumGame : Native { public bool IsOffline = true; public void OnGameStart(DeterministicFrame f) { } public void OnDestroy() { } }
    public class Frame
    {
        public MoonQuantumGame GameValue = new();
        public bool FailGame, FailVerified, Verified = true;
        public int GameFailures, VerifiedFailures;
        public MoonQuantumGame Game { get { if (FailGame) { ++GameFailures; throw new Exception("native Game getter"); } return GameValue; } }
        public bool IsVerified { get { if (FailVerified) { ++VerifiedFailures; throw new Exception("native IsVerified getter"); } return Verified; } }
        public SimulationConfig SimulationConfig = new();
        public FrameContext Context = new();
    }
    public class FrameContext { public ResourceManager ResourceManager = new(); }
    public class ResourceManager { public Native Asset = new HeroItemData(); public Native GetAsset(AssetGuid id) => Asset; }
    public class HeroItemData : Native { }
    public class SimulationConfig : Native
    {
        WhisperUpgradesConfig current = new();
        public int Publishes;
        public bool ThrowAfterStore;
        public WhisperUpgradesConfig WhisperUpgrades
        {
            get => current;
            set
            {
                Inject.Step(); ++Publishes; current = value;
                if (ThrowAfterStore) { ThrowAfterStore = false; throw new Exception("setter failed after store"); }
            }
        }
        public class WhisperUpgradesConfig : Native
        {
            Il2CppSystem.Collections.Generic.List<WhisperFeatureTier> tiers = new();
            Il2CppStructArray<FP> curve = new(1);
            object rest = new(); FP multiplier;
            public WhisperUpgradesConfig() { curve[0] = new FP { RawValue = 32L << 16 }; }
            public FP GlobalItemValueMultiplier { get => multiplier; set { Inject.Step(); multiplier = value; } }
            public object RestEffects { get => rest; set { Inject.Step(); rest = value; } }
            public Il2CppSystem.Collections.Generic.List<WhisperFeatureTier> FeatureTiers { get => tiers; set { Inject.Step(); tiers = value; } }
            public Il2CppStructArray<FP> ItemValueExpPerLevel { get => curve; set { Inject.Step(); curve = value; } }
            public class WhisperFeatureTier { public int AvailableAtWhisperLevel; public Il2CppStructArray<WhisperFeatureUpgrades> FeaturesAvailableInTier; }
        }
    }
    public struct AssetGuid { public long Value; }
    public struct EntityRef { public ulong Raw; }
    public struct AssetRefHeroItemData { public AssetGuid Id; }
    public struct WhisperUpgradeContributedItem { public AssetRefHeroItemData Item; public int Count; }
    public enum WhisperFeatureUpgrades { }
    public struct CerimWhisperInstanceData { public int Level; public FP CurrentLevelExp; }
    public interface IContentIntegrationContext { }
    public class BaseEcsPersistentData : Native { }
    public class CerimWhisperData
    {
        public class EcsPersistentData : BaseEcsPersistentData { public WhisperFeatureUpgrades UnlockedFeatures; public int Level; }
        public void LoadPersistentData(Frame f, IContentIntegrationContext c, EntityRef e, BaseEcsPersistentData p) { }
    }
    public static class CerimWhisperAPI
    {
        public static bool IsPrimaryWhisper(Frame f, EntityRef e) => true;
        public static FP GetExpValueForItem(Frame f, HeroItemData i) => new() { RawValue = 32L << 16 };
        public static unsafe void AddContributedItem(Frame f, EntityRef e, CerimWhisperInstanceData* p, WhisperUpgradeContributedItem i) { }
    }
}
namespace Il2CppMoon.TheLoop
{
    public class ViewFrame { public static ViewFrame Active; public bool IsDisposed; public Frame Frame; public Frame GetQtn() => Frame; }
}
namespace Il2CppMoon.Forsaken
{
    using System.Collections.Concurrent;
    using System.Runtime.InteropServices;
    using Il2CppInterop.Runtime;
    using Il2CppQuantum;

    public class WhisperUpgradeScreen { public void OnEnable() { } }
    public enum CompendiumItemCategory { Rune = 6, UtilityRune = 9 }
    public enum CompendiumCategory { Items = 3 }
    public enum CollectionLayout { List = 0, Grid = 1 }
    public enum CollectionLayoutFlags { None = 0, HideDropdown = 1, IncludeUnknown = 2 }
    public class PlayerUIContext { }
    public class LocalizedMessage : Native
    {
        private static readonly ConcurrentDictionary<IntPtr, LocalizedMessage> ByPtr = new();
        public LocalizedMessage() { ByPtr[Pointer] = this; }
        internal static LocalizedMessage Lookup(IntPtr p) => p == IntPtr.Zero ? null : ByPtr.TryGetValue(p, out var m) ? m : new ForeignPointerMessage(p);
        private sealed class ForeignPointerMessage : LocalizedMessage
        {
            internal ForeignPointerMessage(IntPtr p) { ForcedPtr = p; }
            internal IntPtr ForcedPtr { get; }
        }
        internal IntPtr RawPtr => this is ForeignPointerMessage f ? f.ForcedPtr : Pointer;
    }
    public sealed class CompendiumCollectionViewData : Native
    {
        private static readonly ConcurrentDictionary<IntPtr, UnityEngine.Sprite> Sprites = new();
        public new IntPtr Pointer { get; }
        public LocalizedMessage Title { get; set; }
        public LocalizedMessage Description { get; set; }
        public LocalizedMessage ExecuteEntryButtonLabel { get; set; }
        public UnityEngine.Sprite Icon { get; set; }
        public UnityEngine.Sprite Background { get; set; }
        public int SortOrder { get; set; }
        public CollectionLayout Layout { get; set; }
        public CollectionLayoutFlags LayoutFlags { get; set; }

        public CompendiumCollectionViewData()
        {
            Pointer = Marshal.AllocHGlobal(72);
            for (int i = 0; i < 72; i += 8) Marshal.WriteInt64(Pointer, i, 0);
            Marshal.WriteIntPtr(Pointer, 0, IL2CPP.ViewClassPtr);
            IL2CPP.Register(Pointer, this, IL2CPP.ViewClassPtr);
        }

        public void SyncBoxedMemory()
        {
            if (Icon != null) Sprites[Icon.Pointer] = Icon;
            if (Background != null) Sprites[Background.Pointer] = Background;
            Marshal.WriteIntPtr(Pointer, 16, Title?.RawPtr ?? IntPtr.Zero);
            Marshal.WriteIntPtr(Pointer, 24, Description?.RawPtr ?? IntPtr.Zero);
            Marshal.WriteIntPtr(Pointer, 32, ExecuteEntryButtonLabel?.RawPtr ?? IntPtr.Zero);
            Marshal.WriteIntPtr(Pointer, 40, Icon?.Pointer ?? IntPtr.Zero);
            Marshal.WriteIntPtr(Pointer, 48, Background?.Pointer ?? IntPtr.Zero);
            Marshal.WriteInt32(Pointer, 56, SortOrder);
            Marshal.WriteInt32(Pointer, 60, (int)Layout);
            Marshal.WriteInt32(Pointer, 64, (int)LayoutFlags);
        }

        public static CompendiumCollectionViewData FromPayload(IntPtr payloadPtr)
        {
            IntPtr t = Marshal.ReadIntPtr(payloadPtr, 0);
            IntPtr d = Marshal.ReadIntPtr(payloadPtr, 8);
            IntPtr l = Marshal.ReadIntPtr(payloadPtr, 16);
            IntPtr ic = Marshal.ReadIntPtr(payloadPtr, 24);
            IntPtr bg = Marshal.ReadIntPtr(payloadPtr, 32);
            var view = new CompendiumCollectionViewData
            {
                Title = LocalizedMessage.Lookup(t),
                Description = LocalizedMessage.Lookup(d),
                ExecuteEntryButtonLabel = LocalizedMessage.Lookup(l),
                Icon = ic != IntPtr.Zero && Sprites.TryGetValue(ic, out var iObj) ? iObj : null,
                Background = bg != IntPtr.Zero && Sprites.TryGetValue(bg, out var bObj) ? bObj : null,
                SortOrder = Marshal.ReadInt32(payloadPtr, 40),
                Layout = (CollectionLayout)Marshal.ReadInt32(payloadPtr, 44),
                LayoutFlags = (CollectionLayoutFlags)Marshal.ReadInt32(payloadPtr, 48),
            };
            view.SyncBoxedMemory();
            return view;
        }
    }
    public class CompendiumItemCollectionController : Native
    {
        public Il2CppSystem.Collections.Generic.Dictionary<CompendiumItemCategory, CompendiumCollectionViewData> CollectionViewData = new();
    }
    public class CompendiumCategoryButton { public CompendiumCategory Category; public Native CollectionController; public UnityEngine.GameObject gameObject = new(); }
    public class CompendiumCategoriesContainer
    {
        public UnityEngine.GameObject gameObject = new();
        public System.Collections.Generic.Dictionary<CompendiumCategory, CompendiumCategoryButton> m_categoryButtons = new();
        public void Initialize(PlayerUIContext c) { }
    }
    public class CompendiumScreen { public CompendiumCategoriesContainer CategoriesContainer; public void Show() { } }
}
