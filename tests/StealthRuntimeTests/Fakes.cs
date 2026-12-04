// Managed stand-ins only. No runtime assembly resolver, Unity references or game DLLs.
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
namespace UnityEngine
{
    public class Component : Il2CppObjectBase { }
    public class Renderer : Component { }
}
namespace MelonLoader
{
    public abstract class MelonMod { public virtual void OnUpdate() { } }
    public class Entry { public string Value = ""; }
    public static class MelonPreferences
    {
        public static int Calls; public static bool Fail;
        public static void Save() { Calls++; if (Fail) throw new InvalidOperationException("Save"); }
    }
}
namespace Il2CppInterop.Runtime.InteropTypes
{
    public class Il2CppObjectBase
    {
        static int serial; public IntPtr Pointer = new(++serial);
        public T TryCast<T>() where T : class => this as T;
        public Type GetIl2CppType() => GetType();
    }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> : Il2CppObjectBase, IEnumerable<T>
    {
        readonly T[] data; public Il2CppReferenceArray(int size) { data = new T[size]; }
        public Il2CppReferenceArray(T[] items) { data = items; }
        public int Length => data.Length;
        public T this[int i] { get => data[i]; set => data[i] = value; }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)data).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
namespace Il2CppInterop.Runtime { public static class Il2CppType { public static Type Of<T>() => typeof(T); } }
namespace Il2CppPhoton.Deterministic { public struct FP { public long RawValue; } public struct FPVector3 { public FP X, Y, Z; } }
namespace Il2CppMoon.TheLoop
{
    public class ViewFrame
    {
        public static ViewFrame Active; public bool IsDisposed, ThrowPlayers; public PlayerViews Bound = new();
        public (int,PlayerViews) Players => ThrowPlayers ? throw new InvalidOperationException("Players") : (0,Bound);
    }
    public class PlayerViews
    {
        public Frame Frame; public EntityRef Hero = new() { Raw = 7 };
        public bool TryGetLocalPlayerRef(out PlayerRef player) { player = new() { _index = 1 }; return true; }
        public bool TryGetBoundHeroEntity(out Frame f, out EntityRef hero) { f = Frame; hero = Hero; return f != null; }
    }
}
namespace Il2CppMoon.Forsaken
{
    public class GameObject
    {
        public string name = "";
        public Il2CppObjectBase GetComponent(Type t) => null;
        public Il2CppObjectBase AddComponent(Type t) => null;
        public Il2CppReferenceArray<UnityEngine.Component> GetComponentsInChildren(Type t, bool includeInactive) => new(0);
    }
    public class EntityView : Il2CppObjectBase { public GameObject gameObject = new(); }
    public class HeroView : EntityView { }
    public class InvisibilityVisualEffect : EntityView
    {
        public bool enabled, m_isInvisible;
        public float m_currentAlpha = 1f;
        public EntityView m_entityView;
        public List<UnityEngine.Renderer> m_renderers = new();
        public void RefreshRenderers() { }
        public void SetInvisible(bool invisible, float alpha, float fade) { m_isInvisible = invisible; m_currentAlpha = alpha; }
        public void ApplyAlphaToRenderers(float alpha) { m_currentAlpha = alpha; }
    }
    public static class EntityViewTracker { public static bool TryGetByEntityRef(EntityRef e, out EntityView view) { view = null; return false; } }
    public enum ShaderPropertyIdFloat { DitheredAlpha }
    public static class ShaderApi { public static bool HasProperty(UnityEngine.Renderer r, ShaderPropertyIdFloat p) => true; }
    public class TimelineActionView : Il2CppObjectBase { public object Timeline, EffectiveTimeline, m_runningTimeline; }
    public class InvisibilityActionView : TimelineActionView { }
    public static class Core { public static Il2Cpp.RuntimeAssetResolutionContext AssetCtx = new(); }
}
namespace Il2Cpp { public class RuntimeAssetResolutionContext : Il2CppObjectBase { public List<AssetObject> m_allAssets = new(); } }
namespace Il2CppQuantum
{
    public struct PlayerRef { public int _index; }
    public struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; }
    public struct RuntimeCharacterReference { public int Raw; public bool IsValid => Raw != 0; }
    public class Game : Il2CppObjectBase { public bool Offline = true; public bool ThrowOffline; public bool IsOffline => ThrowOffline ? throw new InvalidOperationException("IsOffline") : Offline; }
    public class Frame
    {
        public bool ThrowVerified, Verified = true; public int VerifiedReads;
        public bool IsVerified { get { VerifiedReads++; return ThrowVerified ? throw new InvalidOperationException("IsVerified") : Verified; } }
        public Game Game = new(); public Storage InstanceDataStorage = new(); public Dictionary<long,AssetObject> Assets = new();
        public ulong CurrentHero = 7;
        public EntityRef GetPlayerHero(PlayerRef p) => new() { Raw = CurrentHero };
        public EntityRef GetPlayerController(PlayerRef p) => new() { Raw = 17 };
        public int Character = 1; public string Name = "测试角色 A"; public IntPtr Controller;
        public FP DeltaTime = new() { RawValue = 1092 };
        public FrameEvents Events = new();
        public class FrameEvents { public EventInvisibilityDeactivated InvisibilityDeactivated(EntityRef e, AssetGuid g, FPVector3 p) => new(); }
        public bool Has(EntityRef e, int idx) => Controller != IntPtr.Zero;
        public unsafe void* GetPointer(EntityRef e, int idx) => Controller.ToPointer();
    }
    public static class RuntimeCharacterDataAPI { public static bool TryGetCharacterRef(Frame f, EntityRef hero, out RuntimeCharacterReference c) { c = new() { Raw = f.Character }; return c.IsValid; } }
    public static class SavesAPIReferenceExtensions { public static string GetName(RuntimeCharacterReference c, Frame f) => f.Name; }
    public struct AssetGuid { public long Value; }
    public class AssetObject : Il2CppObjectBase
    {
        public long Id; public bool ThrowGuid;
        public AssetGuid Guid => ThrowGuid ? throw new InvalidOperationException("Guid") : new() { Value = Id };
    }
    public class SystemBase : Il2CppObjectBase { public SystemBase[] _children; public bool Enabled; public bool IsEnabledInHierarchy(Frame f) => Enabled; public void Enable(Frame f) => Enabled = true; }
    public class InvisibilitySystem : SystemBase { }
    public class Damage { public bool ThrowHit; public EntityRef HitEntity => ThrowHit ? throw new InvalidOperationException("HitEntity") : default; }
    public enum DamagePayloadResponseType { Taken = 2 }
    public class DamageResponse { public DamagePayloadResponseType Type; public FP AmountTaken, PoiseDamageTaken, StaggerTaken; }
    public class EventInvisibilityActivated { public EntityRef Entity; }
    public class EventInvisibilityDeactivated { public EntityRef Entity; }
    public class ActionData : AssetObject { }
    public class InvisibilityActionData : ActionData
    {
        public FP FocusDrainPerSecond, MinimumDuration;
        public bool BreakOnDamage, BreakOnAttack;
        public bool IsCurrentlyInvisible(Frame f, EntityRef e) => false;
        public void SetInvisible(Frame f, EntityRef e, bool invisible) { }
    }
    public struct AiTargetableComponent { public static bool IsInvisible(Frame f, EntityRef e) => false; }
    [Flags] public enum HeroComponentFlags { None = 0 }
    public struct HeroComponent { public HeroComponentFlags Flags; }
    public struct PayloadProxyGroup { }
    public static class PayloadProxyAPI { public static PayloadProxyGroup GetEmpty() => default; }
    public struct FocusComponent
    {
        public bool InfiniteEnabled;
        public FP Amount;
        public FP Drain(Frame f, PayloadProxyGroup p, EntityRef e, FP amount) => amount;
    }
    public struct Transform3D { public FPVector3 Position; }
    public struct AssetRefHeroItemData { public AssetGuid Id; } public struct AssetRefActionData { public AssetGuid Id; }
    public class HeroRuneData : AssetObject { public bool CanBeDropped, IsUtility = true; public AssetRefActionData[] Actions; }
    public class Slot { public Dictionary<long,int> m_lookup = new(); }
    public class Storage { public Slot m_storageItemAttachments = new(), m_storageRuntimeActivity = new(); public ActivityRef Resolve(RuntimeActivityId id) => new(); }
    public class ActivityRef { public ActivityRef Get(Frame f) => this; public EntityRef GetInventoryEntity(Frame f) => default; }
    public struct RuntimeActivityId { public long InternalId; }
    public struct RuneDataRef { public int m_index; public bool IsDefault => m_index == 0; }
    public static class RunesAPI { public static int Calls; public static RuneDataRef GetRune(Frame f, AssetRefHeroItemData item) { Calls++; return new() { m_index = f.InstanceDataStorage.m_storageItemAttachments.m_lookup[item.Id.Value] }; } }
    public enum ItemRarity { White } public enum NewInventoryItemSource { Loot }
    public static class ItemsAPI { public static bool Fail; public static int Creates; public static EntityRef Create(Frame f, HeroRuneData d, int count, ItemRarity rarity, NewInventoryItemSource src) { Creates++; return new() { Raw = Fail ? 0UL : 9UL }; } }
    public static class InventoryAPI
    {
        public static bool Bag = true, Added = true, PutInBag = true; public static int Count;
        public static EntityRef GetInventoryEntity(Frame f, EntityRef e) => Bag ? e : default;
        public static int GetItemMatchingCount(Frame f, EntityRef e, AssetRefHeroItemData id, bool recursive) => Count;
        public static bool DirectlyAddItemToInventoryOrDropAsBag(Frame f, EntityRef e, EntityRef item, NewInventoryItemSource src, bool b) { if (Added && PutInBag) Count++; return Added; }
        public static void TransferCount(Frame f, EntityRef shelf, EntityRef item, int count, NewInventoryItemSource src, bool a, bool b, bool c) { }
    }
    public class ConditionCollection { public Il2CppReferenceArray<Il2CppObjectBase> WorldEvents, Quests, QuestSteps, Activities, Boons, HasItems, HasModifiers, TimesOfDay; public (int Gold,int Extra) HasGold; }
    public class VendorTableData : AssetObject { public class VendorTableItem : Il2CppObjectBase { public PersistentItemInstance Item; public ConditionCollection Conditions; } public Il2CppReferenceArray<VendorTableItem> Items; }
    public class PersistentItemInstance { public AssetRefHeroItemData ItemData; public int Level; public PersistentStackData Stack; public PersistentDurabilityData Durability; }
    public struct PersistentStackData { public int Count; } public struct PersistentDurabilityData { public int Durability; }
    public enum PluginInstanceDebugFlags { } public struct PlayerControllerComponent { public PluginData PluginInstanceData; } public struct PluginData { public PluginInstanceDebugFlags DebugFlags; }
    public static class ComponentTypeId { public static int GetComponentIndex(string name) => 1; }
    public class IAssetResolutionContext { } public class AiControllerData : AssetObject { public PerceptionData PerceptionData; } public class CritterAiControllerData : AiControllerData { }
    public class PerceptionData { public FP GroupAlertRadius, HearingRadius, HearingRadiusLoud, VisionRadius; }
    public enum WeaponClass { } public enum FinisherType { Riposte } public struct AssetRefFinisherPairedActionData { public AssetGuid Id; }
    public class FinisherPairedActionData : AssetObject { public FinisherType Type; }
    public class FinisherWeaponConfig : AssetObject { public class WeaponFinisherPair : Il2CppObjectBase { public WeaponClass Class; public AssetRefFinisherPairedActionData PairedAction; } public Il2CppReferenceArray<WeaponFinisherPair> FinisherPairs; }
}
