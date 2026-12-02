using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace WorldExtrasRuntimeTests
{
    internal static class Inject
    {
        internal static int Steps, ThrowAt, Writes;
        internal static void Step() { if (++Steps == ThrowAt) throw new InvalidOperationException("build stage " + Steps); }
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
    using WorldExtrasRuntimeTests;
    public class List<T> : System.Collections.Generic.List<T>
    {
        public new void Clear() { Inject.Step(); ++Inject.Writes; base.Clear(); }
        public new void Add(T t) { Inject.Step(); ++Inject.Writes; base.Add(t); }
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
    public class WhisperUpgradeScreen { public void OnEnable() { } }
    public enum CompendiumItemCategory { Rune = 6, UtilityRune = 9 }
    public enum CompendiumCategory { Items = 3 }
    public class PlayerUIContext { }
    public class CompendiumItemCollectionController : Native { public Dictionary<CompendiumItemCategory, int> CollectionViewData = new(); }
    public class CompendiumCategoryButton { public CompendiumCategory Category; public Native CollectionController; public UnityEngine.GameObject gameObject = new(); }
    public class CompendiumCategoriesContainer
    {
        public UnityEngine.GameObject gameObject = new();
        public Dictionary<CompendiumCategory, CompendiumCategoryButton> m_categoryButtons = new();
        public void Initialize(PlayerUIContext c) { }
    }
    public class CompendiumScreen { public CompendiumCategoriesContainer CategoriesContainer; public void Show() { } }
}
