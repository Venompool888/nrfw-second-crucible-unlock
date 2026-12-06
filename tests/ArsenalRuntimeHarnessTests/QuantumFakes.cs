using Il2CppPhoton.Deterministic;

namespace Il2CppPhoton.Deterministic
{
    internal struct FP { public long RawValue; public static FP FromRaw(long n) => new() { RawValue = n }; public static FP _0 => default; public static FP _1 => FromRaw(65536); public static FP _2 => FromRaw(131072); }
    internal struct FPVector3 { public FP X, Y, Z; }
    internal struct FPQuaternion { public FP W; }
}
namespace Il2CppSystem.Collections.Generic { internal class List<T> : System.Collections.Generic.List<T> { } }
namespace Il2Cpp { internal class NamespaceMarker { } }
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
    }
    internal enum ProjectileState { Released = 1 }
    internal enum ProjectileMode { Linear = 1 }
    internal enum ProjectileStopReason { Expired = 2 }
    internal enum ProjectileCollisionResponseType { Stop, Pierce }
    internal struct ProjectileCollisionResponse { public ProjectileCollisionResponseType ResponseType; }
    internal enum DamageSchool { None = 0, Physical = 9 }
    internal enum DamageVisualType { None = 0, CrushLight = 4, CrushHeavy = 5 }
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
    internal class ActionData : AssetObject { public TimelineActionData TimelineData = new(); }
    internal class TimelineActionData { public Il2CppSystem.Collections.Generic.List<ActionProjectileEvent> ProjectileEvents = new(); }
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
