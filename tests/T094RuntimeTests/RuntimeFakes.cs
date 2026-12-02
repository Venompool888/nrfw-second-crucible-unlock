using Il2CppQuantum;
using Il2CppPhoton.Deterministic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace UnityEngine { static class Time { internal static float timeScale; } static class Application { internal static bool isFocused=true; } }
namespace Il2CppMoon.Forsaken { class PlayerCamera { internal View m_playerControllerView=new(); internal float CinematicWeight; } class View { internal bool OverlayBlockingInput; } }
namespace HarmonyLib { class Harmony {} }
namespace Il2CppMoon.TheLoop { class ViewFrame {} }
namespace Il2CppInterop.Runtime.InteropTypes.Arrays { class Il2CppReferenceArray<T> { static int next; internal IntPtr Pointer=(IntPtr)(++next); internal T[] Items; internal int Length=>Items.Length; internal Il2CppReferenceArray(int n=0){Items=new T[n];} internal T this[int i]{get=>Items[i];set=>Items[i]=value;} } }
namespace Il2Cpp
{
    class MoonRenderPipelineAsset
    {
        internal bool UIEnabled, DamageVignetteEnabled, DebugUIEnabled, ShowRevision, ShowServerRegion;
        private bool _watermark;
        internal bool Throw;
        internal bool WatermarkEnabled { get => _watermark; set { if (Throw) { Throw = false; throw new Exception("watermark"); } _watermark = value; } }
    }
}
namespace Il2CppPhoton.Deterministic
{
    struct FP { public long RawValue; }
    struct FPVector3 { public FP X,Y,Z; }
    interface IBitStream { IntPtr Pointer {get;} }
    class BitStream : IBitStream
    {
        private static int _next;
        public IntPtr Pointer { get; } = (IntPtr)(++_next);
        internal byte[] Data; internal int Capacity, Offset; internal bool Reading;
        internal bool ThrowOnCommit, ThrowDone;
        private int _position;
        internal int Position { get=>_position; set { if (ThrowOnCommit) throw new Exception("commit"); _position=value; } }
        internal bool Done => !ThrowDone ? _position == Capacity*8 : throw new Exception("Done");
        internal bool Overflowing => _position > Capacity*8;
        internal BitStream(byte[] data,int capacity,int offset) { Data=data; Capacity=capacity; Offset=offset; }
        internal ushort ReadUShort() { int n=Offset+Position/8; Position+=16; return BitConverter.ToUInt16(Data,n); }
        internal T Cast<T>() => (T)(object)this;
    }
}
namespace Il2CppQuantum
{
    class SystemSetup {} class RuntimeConfig {} class SimulationConfig {} class SystemBase {} class CommandProcessingSystem {}
    class FrameSerializer { internal int Mode; internal bool InputMode; internal IBitStream Stream; internal FrameSerializer(int mode, Frame f, IBitStream stream) { Mode=mode; Stream=stream; } }
    class CheatPlayerCommand
    {
        internal int Cheat; internal PlayerCheatData Data = new();
        internal void SerializeCommand(BitStream b, FrameSerializer s) { if (!ReferenceEquals(b,s.Stream)) throw new Exception("wrong serializer stream"); Cheat=b.ReadUShort(); }
    }
    class PlayerCheatData { internal SpawnEnemyCheatData SpawnEnemyData = new(); internal DestroyData DestroyEntityData = new(); }
    class DestroyData { internal EntityRef Entity; }
    class SpawnEnemyCheatData { internal FPVector3 Position; internal FP AngleRotation; internal AssetRefNpcData NPC; }
    struct EntityRef { internal ulong Raw; internal bool IsValid => Raw != 0; }
    struct PlayerRef { internal int _index; internal bool IsValid => _index > 0; public static implicit operator PlayerRef(int i) => new(){_index=i+1}; public static implicit operator int(PlayerRef r)=>r._index-1; }
    struct AssetGuid { internal long Value; } struct AssetRefNpcData { internal AssetGuid Id; } struct AssetRefWorldSpawnPointData { internal AssetGuid Id; }
    enum BossBattleState { Unavailable,Inactive,Pending,Resetting,Defeated }
    class BossBattleDirectorStrategyData { internal AssetGuid Guid; }
    class BossBattleDirector
    {
        internal IntPtr Pointer = (IntPtr)15; internal AssetRefNpcData StrategyData; internal BossBattleState State; internal int Resets;
        internal BossBattleState GetBattleState(Frame f)=>State;
        internal void DestroyAllAssociatedEnemiesForRespawn(Frame f) {} internal void ResetDestructiblesInArena(Frame f) {}
        internal void SetState(Frame f,BossBattleState s,EntityRef e){ State=s; Resets++; }
    }
    class NpcInstanceData { internal AssetRefNpcData SpawnerOverride; }
    class NpcSpawnerData { internal enum SpawnFlags { ForceSpawn } internal static void DespawnAllEntitiesForSpawner(Frame f, EntityRef e){} }
    class BossEnemySpawnerOverride : NpcSpawnerData
    {
        internal AssetGuid Guid; internal int Spawns; internal void Respawn(Frame f,EntityRef e) {Spawns++;}
        internal bool TrySpawnEntityForSpawner(Frame f,EntityRef e,SpawnFlags flags)=>true;
    }
    struct TransformComponent { internal FPVector3 RawPosition,Forward; internal FP Rotation; }
    class ComponentTypeId { internal static int GetComponentIndex(string s)=>1; }
    enum EnemyDifficulty { Normal }
    class MoonQuantumGame { internal bool IsOffline=true; }
    class Frame
    {
        internal Context Context = new();
        internal string Fault=""; internal bool Verified=true; internal int Number, GetterCalls, PlayerCount=1, Connected=1;
        internal bool IsVerified {get {GetterCalls++; return Fault=="verified"?throw new Exception("verified getter"):Verified;} }
        internal MoonQuantumGame World=new(); internal MoonQuantumGame Game=>Fault=="game"?throw new Exception("game getter"):World;
        internal int PlayerConnectedCount=>Fault=="players"?throw new Exception("players getter"):Connected;
        internal EntityRef Hero=new(){Raw=42}; internal EntityRef GetPlayerHero(PlayerRef p)=>Hero;
        internal bool Exists(EntityRef e)=>e.IsValid; internal int Destroyed; internal void Destroy(EntityRef e)=>Destroyed++;
        internal bool Has(EntityRef e,int i)=>false; internal unsafe void* GetPointer(EntityRef e,int i)=>throw new Exception("unexpected pointer access");
    }
    class TeleportAPI
    {
        internal static int Calls; internal const int BaseHeroTpResetFlags=1;
        internal static bool IsTeleporting(Frame f,PlayerRef p)=>false;
        internal static void TeleportToSpawnPoint(Frame f,PlayerRef p,AssetRefWorldSpawnPointData a,string s,int flags,bool b,int n,bool c)=>Calls++;
        internal static void TeleportToPosition(Frame f,PlayerRef p,FPVector3 pos,FP rot,string s,bool b,bool c,int flags,AssetRefNpcData a,int n)=>Calls++;
    }
    class StreamingAPI {internal static EntityRef FindScopeEntityForChunkContainingEntity(Frame f,EntityRef e)=>e;}
    class SpawningAPI
    {
        internal static FPVector3 SnapPositionToGround(Frame f,FPVector3 p)=>p;
        internal static EntityRef SpawnEntity(Frame f,AssetRefNpcData a,FPVector3 p,FP rot,EntityRef e,EnemyDifficulty d)=>new(){Raw=88};
        internal static bool FailCull; internal static void AddDespawnOnCulledComponent(Frame f,EntityRef e){if(FailCull) throw new Exception("cull");}
    }
}
namespace SandboxTools
{
    static class NpcPreflight { internal static string Miss; internal static string Inspect(Frame f,long id)=>Miss; }
    public sealed partial class SandboxToolsMod
    {
        static bool _enabled=true, PositionVisible=false;
        static float _requestedTimeScale=1, _savedTimeScale; static bool _timeScaleOverrideActive;
        static Il2CppMoon.Forsaken.PlayerCamera camera=new();
        static Il2CppMoon.Forsaken.PlayerCamera FindLocalPlayerCamera()=>camera;
        static bool IsAnyMenuOpen(Il2CppMoon.Forsaken.PlayerCamera c)=>false;
        internal void OnUpdate()=>MonitorTimeScale();
        internal static void Slow()=>SetRequestedTimeScale(0.25f);
        internal static void Safety(bool visible){ PositionVisible=visible;MonitorTimeScale(); }
        static readonly SandboxSettings _settings=SandboxToolsPolicy.NormalizeSettings(true,true,"F10","F11",16,3);
        internal static readonly List<string> Logs=new();
        static void Log(string s)=>Logs.Add(s); static void Warn(string s)=>Logs.Add(s); static void SetStatus(string s){}
        static void RecordRuntimeError(string s,Exception e)=>Nrfw.HookFaults.Fail(s,e,Log);
        internal static void NewWorld(){var arr=new Il2CppReferenceArray<SystemBase>();AfterCreateSystems(ref arr);}
        internal static void Tick(Frame f)=>AfterEndOfFrame(f);
        internal static bool Queue()=>EnqueueTeleportSpot(SandboxToolsPolicy.GetSafeReturnSpot());
        internal static Action LatePublish(){var r=new SimRequest(SimRequestKind.TeleportSpot,"test",1);return ()=>PendingSimRequests.Enqueue(r);}
        internal static bool Origin()=>EnqueueTeleportOrigin();
        internal static bool Dispatch(Frame f,BitStream b)=>BeforeDispatchPlayerCommand(null,f,0,b,new(0,f,b));
        internal static bool Spawn(Frame f)=>SpawnNonPersistentNpc(f,f.Hero,new(),default,default,"test").IsValid;
        internal static int Tracked=>TrackedSpawns.Count;
    }
}
namespace BossRematch
{
    class BossRematchConfig {internal sealed record Settings(bool Auto,int Cooldown,string[] Keys,int Groups=-1,bool Grabs=true); internal Settings Current=new(false,10,Array.Empty<string>());}
    static class BossRematchLog
    {
        internal static readonly List<string> Logs=new(); internal static void Write(string s)=>Logs.Add(s);
        internal static void Patch(HarmonyLib.Harmony owner,Type t,string m,Type[] args,Type type,string prefix=null,string postfix=null,Type expectedReturnType=null){}
    }
}
