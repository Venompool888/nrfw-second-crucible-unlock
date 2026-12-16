using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppPhoton.Deterministic;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> { }
    public class Il2CppStringArray { public Il2CppStringArray(string[] names) { } }
}
namespace Il2CppInterop.Runtime
{
    public static class Il2CppClassPointerStore<T> { public static IntPtr NativeClassPtr => default; }
    public static class IL2CPP
    {
        public static IntPtr il2cpp_class_get_field_from_name(IntPtr p,string n) => default;
        public static int il2cpp_field_get_offset(IntPtr p) => 0;
    }
}
namespace Il2CppSystem.Collections.Generic { public class List<T> : System.Collections.Generic.List<T> { } }
namespace Il2CppPhoton.Deterministic { public struct FP { public long RawValue; } public struct FPVector3 { public FP X,Y,Z; } }
namespace Il2CppQuantum
{
    public struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; public static implicit operator EntityRef(ulong raw) => new() { Raw=raw }; }
    public struct AssetGuid { public long Value; }
    public struct AssetRefTeamData { public AssetGuid Id; }
    public struct AssetRefModifierData { public AssetGuid Id; }
    public struct AssetRefNpcData { public AssetGuid Id; }
    public struct AssetRefEntityData { public AssetGuid Id; }
    public class NpcData { public AssetGuid Guid; public AssetRefEntityData EntityDataAssetRef; }
    public class Slot<T> { public readonly Dictionary<long,int> m_lookup=new(); public readonly List<T> m_storage=new(); }
    public class Storage
    {
        public readonly Slot<NpcData> m_storageNpcData=new(); public readonly Slot<EntityData> m_storageEntityData=new();
        public Storage()
        {
            foreach(var a in Allies.AlliesPolicy.CombatAllies) Add(a.NpcGuid);
            foreach(var p in Allies.AlliesPolicy.PetDogs) Add(p.NpcGuid);
            m_storageEntityData.m_storage.Add(new(){Guid=new(){Value=42}}); m_storageEntityData.m_lookup.Add(42,1);
        }
        private void Add(long id){ m_storageNpcData.m_storage.Add(new(){Guid=new(){Value=id},EntityDataAssetRef=new(){Id=new(){Value=42}}}); m_storageNpcData.m_lookup.Add(id,m_storageNpcData.m_storage.Count); }
    }
    public struct BoolValue { public int Value; }
    public struct TeamComponent { public AssetRefTeamData Data; }
    public struct TransformComponent { public FP Rotation; public FPVector3 RawPosition; public void SetHasDiscontinuousMovement() { } }
    public struct NavMeshTrackerComponent { public BoolValue NavMeshDynamicSearch; }
    public struct DamageResolverComponent { public BoolValue IgnoreDamage; }
    public struct PawnComponent { public EntityRef ControllerRef; }
    public struct PathFollowingRequest { public FP SqrAcceptanceRadius; public PathFollowingRequest(FPVector3 dest) { SqrAcceptanceRadius=default; } }
    public struct PathFollowingComponent { public void SubmitRequest(Frame f,ref PathFollowingRequest req) { } }
    public struct AiControllerComponent { public bool HasAttackTarget(Frame f) => false; public void SetAttackTarget(Frame f,EntityRef e) { } }
    public static unsafe class AiUtils { public static bool TryGetAiControllerComponentFromPawn(Frame f,EntityRef e,out AiControllerComponent* ai) { ai=null; return false; } }
    public class HealthComponent { }
    public class BaseEcsPersistentData { }
    public class SystemBase { } public class SystemSetup { } public class EndOfFrameSystem { } public class TeamUtils { } public class EntitySerialization { }
    public class RuntimeConfig { } public class SimulationConfig { } public class EntityData { public AssetGuid Guid; }
    public enum EnemyDifficulty { Normal }
    public struct PayloadProxyGroup { public void RegisterProxy(Frame f,EntityRef hero) { } }
    public struct ScalingMeta { public static ScalingMeta Default => default; }
    public static class ModifierSystem { public static object AddModifier(Frame f,EntityRef hero, EntityRef source, AssetRefModifierData mod, PayloadProxyGroup proxy, ScalingMeta scaling) { f.Buffs++; return new(); } }
    public static class Physics { public static bool TryProjectToFloor(Frame f,FPVector3 pos,FP dist,out FPVector3 hit) { hit=default; return true; } }
    public static class ComponentTypeId
    {
        public static int GetComponentIndex(string name) => name switch { "HeroComponent"=>1, "TeamComponent"=>2, "TransformComponent"=>3,"NavMeshTrackerComponent"=>4,"DamageResolverComponent"=>5,"NpcComponent"=>6,_=>7 };
    }
    public static class EntityRefExtensions { public static bool ExistsAndNotPendingDestruction(EntityRef e, Frame f) => f.Exists(e) && f.Pending != e.Raw; }
    public static class StreamingAPI { public static EntityRef FindScopeEntityForChunkContainingEntity(Frame f,EntityRef hero) => f.Chunk; }
    public static class IntegrationAPI { public static EntityRef GetRootIntegrationGroup(Frame f) => f.Root; }
    public static class SpawningAPI
    {
        public static EntityRef SpawnEntity(Frame f,AssetRefNpcData npc,FPVector3 pos, FP rot, EntityRef scope, EnemyDifficulty diff)
        { f.Spawns++; f.UsedScope=scope.Raw; ulong raw=100UL+(ulong)f.Spawns; f.Entities.Add(raw); return raw; }
    }
    public class Game { public bool IsOffline=true; }
    // Pointers address only test-owned storage; no game metadata, ABI, or native detour is exercised here.
    public unsafe class Frame : IDisposable
    {
        public readonly HashSet<ulong> Entities=new(){1,2,3,4};
        public ulong Hero=1, Root=2, Chunk=3, Pending, UsedScope;
        public int Number, Reads, Spawns, Buffs, Destroys;
        public bool ThrowVerified, ThrowGame, ThrowDestroy, DelayDestroy, ThrowTeam, Verified=true, MissingHero;
        public Action DuringDestroy;
        public bool IsVerified { get { Reads++; return ThrowVerified ? throw new Exception("fake verified getter") : Verified; } }
        public readonly Game Session=new(); public bool NullGame;
        public Game Game => ThrowGame ? throw new Exception("fake game getter") : NullGame ? null : Session;
        public Storage InstanceDataStorage {get;}=new();
        public EntityRef GetPlayerHero(int index) => Hero;
        public bool Exists(EntityRef e) => Entities.Contains(e.Raw);
        public bool Has(EntityRef e,int index) => Exists(e) && index switch {1 => e.Raw==Hero && !MissingHero, 2 or 3 or 5 => true,6 => e.Raw==4 || e.Raw>=100,_=>false};
        private readonly Dictionary<(ulong,int), IntPtr> _memory=new();
        public void* GetPointer(EntityRef e,int index)
        {
            if (index==2 && ThrowTeam && e.Raw>=100) throw new Exception("post-spawn team fault");
            if (!Has(e,index)) return null;
            if (!_memory.TryGetValue((e.Raw,index),out var ptr))
            { ptr=Marshal.AllocHGlobal(96); new Span<byte>((void*)ptr,96).Clear(); _memory.Add((e.Raw,index),ptr); }
            return (void*)ptr;
        }
        public void Destroy(EntityRef e) { Destroys++; DuringDestroy?.Invoke(); if(ThrowDestroy) throw new Exception("fake destroy"); if(DelayDestroy) Pending=e.Raw; else Entities.Remove(e.Raw); }
        public void GetAllEntityRefs(Il2CppSystem.Collections.Generic.List<EntityRef> output) { foreach(ulong e in Entities) output.Add(e); }
        public void Dispose() { foreach(var ptr in _memory.Values) Marshal.FreeHGlobal(ptr); }
    }
}
