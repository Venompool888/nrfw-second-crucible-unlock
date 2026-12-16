using System;
using System.Collections.Generic;
namespace Il2CppQuantum;

internal struct AssetGuid { public long Value; public bool IsDynamic => Value < 0; }
internal struct Ref { public AssetGuid Id; public static implicit operator Ref(long v) => new() { Id = new() { Value = v } }; }
internal class AssetObject
{
    private static int next;
    public IntPtr Pointer = new(++next);
    public AssetGuid Guid;
    public T TryCast<T>() where T : AssetObject => this as T;
}
internal class ActionData : AssetObject { public TimelineActionData TimelineData = new(); public List<TimelineActionData> States = new(); }
internal class EntityData : AssetObject { }
internal class ProjectileData : EntityData { }
internal record QuantumWeaponCollider(Ref ColliderIdRef, bool IsOptional);
internal class WeaponColliderData : AssetObject { public HashSet<long> Keys = new(); public object GetCollider(Ref id) => Keys.Contains(id.Id.Value) ? this : null; }
internal class NpcData : AssetObject { public Ref EntityDataAssetRef { get; set; } }
internal class NpcEntityData : EntityData { public Ref ColliderData { get; set; } }
internal class TimelineActionData { public List<QuantumWeaponCollider> WeaponColliders = new(); public List<Spawn> SpawnEntityEvents = new(); public List<Shot> ProjectileEvents = new(); }
internal record Spawn(Ref entityToSpawn);
internal record Shot(Ref OverrideProjectile);
internal class PairedActionData : ActionData { public BakedData Baked = new(); }
internal class BakedData { public List<QuantumWeaponCollider> WeaponColliders = new(); public Actor AttackerData {get;set;} public Actor AttackerMissedData {get;set;} public Actor VictimData {get;set;} public Actor[] AttackerAlternateEndingsData; }
internal class Actor { public TimelineActionData TimelineData = new(); }
internal class RangedAttackData : ActionData { public Ref ProjectileData {get;set;} }
internal class PhaseTransitioningProjectileAttackData : ActionData { public Ref ProjectileData {get;set;} }
internal class GrenadeThrowActionData : ActionData { public Ref ProjectileData {get;set;} }
internal class BowAttackData : ActionData { public Ref OverrideProjectile {get;set;} }
internal class BowMultishotAttackData : ActionData { public Ref OverrideProjectile {get;set;} }
internal class Assets : Dictionary<long,AssetObject>
{
    public bool Fault; public int Reads;
    public AssetObject GetAsset(AssetGuid id) { ++Reads; if (Fault) throw new InvalidOperationException("injected getter failure"); return GetValueOrDefault(id.Value); }
    private AssetObject GetValueOrDefault(long id) => TryGetValue(id, out var a) ? a : null;
    public AssetObject FindAsset(AssetGuid id) => GetAsset(id);
}
internal class Context { public Assets ResourceManager = new(); }
internal class Slot { public Dictionary<long,int> m_lookup = new(); public List<EntityData> m_storage = new(); }
internal class Storage { public Slot m_storageEntityData = new(); }
internal struct FP { public long RawValue; }
internal struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; }
internal struct RaisedMinionComponent { public FP MaxDistanceBeforeTeleport, EnemySearchRadius, FollowStartDistance; }
internal static unsafe class EntityRefExtensions
{
    public static bool ExistsAndNotPendingDestruction(EntityRef e, Frame f) => f.Raised;
    public static bool Has<T>(EntityRef e, Frame f) { ++f.Probes; if (e.Raw == 2) throw new Exception("injected component fault"); return f.Raised; }
    public static T* Get<T>(EntityRef e, Frame f) where T : unmanaged => (T*)f.Component;
}
internal class Frame { public bool Raised, Offline, BadVerified; public int Probes, Reads; public IntPtr Component; public FP TimeSinceStart;
    public bool IsVerified { get { ++Reads; return !BadVerified ? true : throw new Exception("injected verified fault"); } }
 public Context Context = new(); public Storage InstanceDataStorage = new(); public Assets DynamicAssetDB = new(); }
