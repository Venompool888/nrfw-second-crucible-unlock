#pragma warning disable CS0649
using Il2CppPhoton.Deterministic;

namespace Il2CppPhoton.Deterministic
{
    internal struct FP { public long RawValue; public static FP FromRaw(long n) => new() { RawValue = n }; public static FP _0 => default; public static FP _1 => FromRaw(65536); public static FP _2 => FromRaw(131072); }
    internal struct FPVector3 { public FP X, Y, Z; }
    internal struct FPQuaternion { public FP W; }
}
namespace Il2CppSystem.Collections.Generic { internal class List<T> : System.Collections.Generic.List<T> { } }
namespace Il2Cpp {
    internal class NamespaceMarker { }
    internal enum ResourceType { Focus }
    internal enum CostMode { Flat }
    internal struct ActionCostEntry { public CostMode Mode; public FP Amount; }
    internal class HeroActionCostHelper { public ResourceType Resource; public System.Collections.Generic.List<ActionCostEntry> Entries = new(); }
    internal class MultiHeroActionCostHelper { public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<HeroActionCostHelper> Costs = new(0); }
}
namespace Il2CppQuantum.Timeline
{
    internal class ActionSegment { public int FrameCount; public int RetimingFrames; }
    internal class ActionAnimation { public int FrameCount; }
}
namespace Il2CppQuantum
{
    internal struct AssetGuid { public long Value; }
    internal class AssetObject
    {
        private static int next;
        public IntPtr Pointer { get; } = (IntPtr)(++next);
        public AssetGuid Guid;
        public string Path;
        public T TryCast<T>() where T : class => this as T;
    }
    internal class DynamicAssetDB
    {
        internal readonly Dictionary<long, AssetObject> ById = new();
        public AssetObject FindAsset(AssetGuid id) => ById.GetValueOrDefault(id.Value);
    }
    internal class ResourceManager
    {
        internal readonly Dictionary<long, AssetObject> Static = new();
        public AssetObject GetAsset(AssetGuid id) => Static.GetValueOrDefault(id.Value);
    }
    internal class Serializer { internal ProjectileData Source; }
    internal class Context { public ResourceManager ResourceManager = new(); public Serializer AssetSerializer = new(); }
    internal static class IAssetSerializerExtensions
    {
        public static byte[] AssetToByteArray(Serializer s, ProjectileData template) { s.Source = template; return new byte[] { 1 }; }
        public static AssetObject[] AssetsFromByteArray(Serializer s, byte[] bytes) => new[] { new ProjectileData { ViewData = s.Source.ViewData } };
    }
    internal struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; }
    internal struct AssetRefProjectileData { public AssetGuid Id; }
    internal struct EntityDataId { public long InternalId; }
    internal struct EntityDataRef
    {
        public int m_index;
        public EntityData Get(Frame f) => f.InstanceDataStorage.m_storageEntityData.m_storage[m_index - 1];
    }
    internal class EntityData : AssetObject { }
    internal class Storage<T>
    {
        public Dictionary<long, int> m_lookup = new(); public List<T> m_storage = new();
        public int Insert(long id, T item)
        {
            int index = m_storage.Count + 1;
            m_lookup.Add(id, index); // rejects duplicates before appending
            m_storage.Add(item);
            return index;
        }
    }
    internal partial class InstanceDataStorageSystem
    {
        public IntPtr Pointer;
        public Storage<EntityData> m_storageEntityData = new();
        public Storage<RuneData> m_storageRuneData = new();
        public int Adds, Resolves;
        public bool LoseLookup, ResolveTemplate, ThrowAfterInsert;
        public EntityDataRef Add(EntityData d)
        {
            ++Adds;
            var i = m_storageEntityData.Insert(d.Guid.Value, d);
            if (LoseLookup) m_storageEntityData.m_lookup.Remove(d.Guid.Value);
            if (ThrowAfterInsert) throw new InvalidOperationException("add after insertion");
            return new() { m_index = i };
        }
        public EntityDataRef Resolve(EntityDataId id)
        {
            ++Resolves;
            return new() { m_index = ResolveTemplate ? 1 : m_storageEntityData.m_lookup[id.InternalId] };
        }
        public RuneDataRef Resolve(RuneDataId id) => new() { Index = m_storageRuneData.m_lookup[id.InternalId] };
    }
    internal enum ProjectileState { Released = 1 }
    internal enum ProjectileMode { Linear = 1 }
    internal enum ProjectileStopReason { Expired = 2 }
    internal enum ProjectileCollisionResponseType { Stop, Pierce }
    internal struct ProjectileCollisionResponse { public ProjectileCollisionResponseType ResponseType; }
    internal enum DamageSchool { None = 0, Plague = 7, Physical = 9 }
    internal enum DamageVisualType { None = 0, SlashLight = 2, CrushLight = 4, CrushHeavy = 5 }
    internal enum WeaponClass { None = 0, StraightSword = 1, Whip = 33 }
    internal enum WeaponType { CurvedSword = 19, Whip = 36 }
    internal enum HandType { OneHandedMelee = 1 }
    internal enum AttributeMask { Dexterity = 8 }
    internal enum GameplayBalanceRegions { None }
    internal enum BlockingItemSizeType { Small = 1, Medium = 2, Great = 4 }
    internal enum EnchantableItemType { Weapon = 2 }
    internal struct ItemType { public WeaponType WeaponType; }
    internal struct AssetRefWeaponColliderData { public AssetGuid Id; }
    internal struct AssetRefWeaponStaticData { public AssetGuid Id; }
    internal struct AssetRefFinisherPairedActionData { public AssetGuid Id; }
    internal struct RuneDataId { public long InternalId; }
    internal struct RuneDataRef { public int Index; public RuneData Get(Frame f) => f.Storage.m_storageRuneData.m_storage[Index - 1]; }
    internal class RuneData : AssetObject { public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<WeaponClass> CompatibleClasses = new(0); }
    internal class HeroRuneData : HeroItemData { public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<WeaponClass> CompatibleClasses = new(0); }
    internal class EnchantmentData : AssetObject { public EnchantableItemType ItemType; public int DropLevel; public FP DropFrequency; }
    internal class WeaponStaticData : HeroItemData
    {
        public AssetRefWeaponColliderData WeaponCollider;
        public WeaponClass Class, BackstabClass;
        public ItemType ItemType;
        public HandType HandType;
        public DamageSchool DamageSchool;
        public DamageVisualType DefaultDamageVisualType;
        public AttributeMask BaseAttributes;
        public bool AllowOffhandSpecials;
    }
    internal class WeaponColliderData : AssetObject
    {
        internal enum WeaponColliderType { Box }
        internal enum WeaponColliderOrigin { Root }
        internal class WeaponCollider
        {
            public WeaponColliderType ColliderType;
            public FPVector3 Extents, Offset;
            public FPQuaternion RotOffset;
            public WeaponColliderOrigin Origin;
        }
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<WeaponCollider> Colliders = new(0);
    }
    internal class FinisherWeaponConfig : AssetObject
    {
        internal class WeaponFinisherPair { public WeaponClass Class; public AssetRefFinisherPairedActionData PairedAction; }
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<WeaponFinisherPair> FinisherPairs = new(0);
    }
    internal class BalanceConfigData : AssetObject
    {
        internal struct WeaponConfig
        {
            public Dictionary<WeaponType, int> CoreStatModifiers;
        }
        public WeaponConfig Weapon = new() { CoreStatModifiers = new Dictionary<WeaponType, int> { [WeaponType.CurvedSword] = 1 } };
    }
    internal class RuntimeArmament : AssetObject { public AssetGuid Id; }
    internal class ArmamentSystem
    {
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<RuntimeArmament> Armaments = new(0);
        public int LookupRebuilds;
        public void RebuildWeaponToArmamentLookup(Frame f) => ++LookupRebuilds;
    }
    internal struct DamageBalanceData { public FP Dummy; }
    internal class ActionDamageConfig { public bool BreaksBlock; public bool Parryable; public DamageBalanceData Damage; }
    internal class TimelineStateInfo { public FP End; }
    internal struct AttackSections { public FP ActiveStartTime; public FP RecoveryStartTime; }
    internal class ActionSection2 { }
    internal class QuantumTimeScaleRegion { }
    internal class FPCurveSection { }
    internal class CurveKeyValuePair<T> { }
    internal class RootMotionCurveValue { }
    internal class RootMotionCurve { public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<CurveKeyValuePair<RootMotionCurveValue>> Keys = new(0); }
    internal class QuantumWeaponCollider { }
    internal class ActionSpawnEntityEvent { }
    internal struct Strike { public FP BaseDamage, DamagePercentageModifier, BasePoiseOffset, KickbackMulti, DamageCompoundingPercentageModifier; public DamageSchool DamageSchool; public DamageVisualType VisualType; }
    internal class ProjectileData : EntityData
    {
        public AssetRefProjectileData ViewData;
        public ProjectileMode Mode; public FP Speed, Lifetime, Gravity;
        public bool Allow3DRotation, AlignToVelocity, ExplodeOnExpiration, BreaksBlock;
        public ProjectileCollisionResponse HitResponse, BlockResponse; public Strike[] StrikeDamageData = new Strike[1];
        public int Stops;
        public void StopProjectile(Frame f, EntityRef entity, ProjectileStopReason reason, FPVector3 pos, FPVector3 direction)
        { ++Stops; throw new InvalidOperationException("injected stop failure"); }
    }
    [Flags]
    internal enum DamageFlags { None = 1024, IgnoreEntityBaseDamage = 0x100000 }
    internal struct ProjectileComponent { public DamageFlags DamageFlags; public int DamageId; public ProjectileState State; public EntityRef FiringWeaponData; public FP StateTime; public EntityRef InstigatorRef; public FPVector3 Velocity; }
    internal struct TransformComponent { public FPVector3 RawPosition; }
    internal static class EquipmentAPI
    {
        public static EntityRef GetEquippedMainhand(Frame f, EntityRef hero) =>
            f != null && f.MainhandByHero.TryGetValue(hero.Raw, out var weapon) ? weapon : default;
    }
    internal static class ComponentTypeId { public static int GetComponentIndex(string name) => name == "TransformComponent" ? 2 : name == "NpcComponent" ? 3 : name == "HealthComponent" ? 4 : 1; }
    internal static class EntityRefExtensions { public static bool ExistsAndNotPendingDestruction(EntityRef e, Frame f) => f.Live.Contains(e.Raw); }
    internal static class AiUtils
    {
        public static bool ExistsAlive(Frame f, EntityRef e) => f.Live.Contains(e.Raw);
        public static bool AreEnemies(Frame f, EntityRef a, EntityRef b) => f.Hostiles.Contains(b.Raw);
    }
    internal class Game { public bool Offline = true, Fail; public bool IsOffline => Fail ? throw new Exception("offline getter") : Offline; }
    internal unsafe partial class Frame
    {
        public Context Context = new(); public DynamicAssetDB DynamicAssetDB = new();
        public InstanceDataStorageSystem Storage = new(); public bool FailStorage, FailVerified;
        public InstanceDataStorageSystem InstanceDataStorage => FailStorage ? throw new Exception("storage getter") : Storage;
        public ArmamentSystem ArmamentSystem = new();
        public int ActivePlayerCount = 1;
        public int VerifiedReads;
        public bool IsVerified { get { ++VerifiedReads; return FailVerified ? throw new Exception("verified getter") : true; } }
        public Game Game = new();
        public void AddAsset(AssetObject a, AssetGuid id) { a.Guid = id; DynamicAssetDB.ById.Add(id.Value, a); }
        public HashSet<ulong> Live = new();
        public HashSet<ulong> Npcs = new();
        public HashSet<ulong> Hostiles = new();
        public Dictionary<ulong, IntPtr> EntityTransforms = new();
        public Dictionary<ulong, IntPtr> EntityHealths = new();
        public Dictionary<ulong, EntityRef> MainhandByHero = new();
        public void GetAllEntityRefs(Il2CppSystem.Collections.Generic.List<EntityRef> output)
        {
            output.Clear();
            foreach (var r in Live) output.Add(new EntityRef { Raw = r });
        }
        // Only point at test-owned stack locals during a simulation test.
        public ProjectileComponent* Projectile; public TransformComponent* Transform; public TransformComponent* OwnerTransform;
        public bool Has(EntityRef e, int idx) => Live.Contains(e.Raw) &&
            (idx != 3 || Npcs.Contains(e.Raw)) &&
            (idx != 4 || EntityHealths.ContainsKey(e.Raw));
        public void* GetPointer(EntityRef e, int idx)
        {
            if (idx == 1) return (void*)Projectile;
            if (idx == 4) return EntityHealths.TryGetValue(e.Raw, out var hpPtr) ? (void*)hpPtr : null;
            if (EntityTransforms.TryGetValue(e.Raw, out var ptr)) return (void*)ptr;
            return e.Raw == 99 && OwnerTransform != null ? (void*)OwnerTransform : Transform;
        }
    }
    internal class ActionData : AssetObject
    {
        public TimelineActionData TimelineData = new();
        public Il2Cpp.MultiHeroActionCostHelper Cost = new();
        public Il2Cpp.MultiHeroActionCostHelper AdditionalCost = new();
        public Il2CppSystem.Collections.Generic.List<Il2CppQuantum.Timeline.ActionSegment> Segments = new();
        public Il2CppSystem.Collections.Generic.List<Il2CppQuantum.Timeline.ActionAnimation> Animations = new();
        public FP PowerArmour;
        public bool UseProceduralInterrupts, UseProceduralRTTMForPlayer, UseProceduralAttackSections;
        public ActionDamageConfig DamageConfig = new();
    }
    internal class MeleeAttackDataBase : ActionData
    {
        public bool HasBlock;
        public BlockingItemSizeType BlockingItemSize;
        public FP BlockHalfAngle;
    }
    internal class TimelineActionData
    {
        public Il2CppSystem.Collections.Generic.List<ActionProjectileEvent> ProjectileEvents = new();
        public Il2CppSystem.Collections.Generic.List<ActionSection2> Sections = new();
        public Il2CppSystem.Collections.Generic.List<QuantumTimeScaleRegion> TimeScaleRegions = new();
        public Il2CppSystem.Collections.Generic.List<FPCurveSection> Curves = new();
        public Il2CppSystem.Collections.Generic.List<QuantumWeaponCollider> WeaponColliders = new();
        public Il2CppSystem.Collections.Generic.List<ActionSpawnEntityEvent> SpawnEntityEvents = new();
        public FP Duration;
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TimelineStateInfo> StateInfos;
        public AttackSections AttackSections;
        public RootMotionCurve RmCurve = new();
    }
    internal enum CharacterBoneId { LeftHandWeaponSocket }
    internal enum SpawnPositioningType { PlayerPosition }
    internal enum SpawnOrientationType { PlayerOrientation }
    internal enum DamageTargetGroup { Enemies }
    internal enum ActionProjectileTargetMode { ActionTarget }
    internal struct SpawnTransformParams { public CharacterBoneId BoneId; public SpawnPositioningType PosType; public SpawnOrientationType OrientationType; public FPVector3 LocalPos, SpawnDirection; public FPQuaternion LocalRot; public bool UseSpawnDirection, UseSpawnDirectionAsFallback; }
    internal struct ActionProjectileDirectionSettings { public bool Enabled, IncludeMovement; public FP TargetSnapConeAngle, HorizontalAngleMax; }
    internal struct BehaviorOverrideSettings { public bool PierceThroughEnemies; public FP SpeedMultiplier; }
    internal class ActionProjectileEvent
    {
        public FP SpawnTime, ReleaseTime, WindowsStartTime, WindowEndTime, Charge;
        public AssetRefProjectileData OverrideProjectile; public SpawnTransformParams SpawnParams;
        public bool FollowSpawnTransform; public DamageTargetGroup TargetGroup; public ActionProjectileTargetMode TargetMode;
        public ActionProjectileDirectionSettings DirectionSettings; public BehaviorOverrideSettings BehaviorOverride;
    }
}
