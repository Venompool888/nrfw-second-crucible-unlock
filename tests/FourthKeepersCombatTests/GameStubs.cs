// Only the engine boundary is substituted. The linked mod drives the action layer and director.
using System.Runtime.InteropServices;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static CrucibleUnlock.FourthKeepersPolicy;

namespace Il2CppSystem
{
    record struct Nullable<T>(T Value);
}
namespace Il2CppSystem.Collections.Generic
{
    class List<T> : System.Collections.Generic.List<T>
    {
        public bool RejectAdd;
        public new void Add(T value)
        {
            if (RejectAdd) throw new InvalidOperationException("simulated interop write failure");
            base.Add(value);
        }
    }
}
namespace Il2CppPhoton.Deterministic
{
    record struct FP(long RawValue) { public static FP FromRaw(long value) => new(value); }
    record struct FPVector2(FP X, FP Y)
    {
        public FPVector2 Normalized
        {
            get
            {
                double length = Math.Sqrt((double)X.RawValue * X.RawValue + (double)Y.RawValue * Y.RawValue);
                return new(new((long)(X.RawValue * 65536 / length)), new((long)(Y.RawValue * 65536 / length)));
            }
        }
        public static FP Dot(FPVector2 a, FPVector2 b) => new((a.X.RawValue * b.X.RawValue + a.Y.RawValue * b.Y.RawValue) >> 16);
    }
    record struct FPVector3(FP X, FP Y, FP Z)
    {
        public static FPVector3 operator -(FPVector3 a, FPVector3 b) =>
            new(new(a.X.RawValue - b.X.RawValue), new(a.Y.RawValue - b.Y.RawValue), new(a.Z.RawValue - b.Z.RawValue));
    }
}
namespace Il2CppQuantum
{
    record struct EntityRef(ulong Raw);
    record struct TransformComponent(FPVector3 Position, FPVector3 Forward);
    struct AssetGuid { public long Value; }
    struct AssetRefPairedActionData { public AssetGuid Id; }
    struct AssetRefActionData { public AssetGuid Id; }
    class AssetObject { public T TryCast<T>() where T : class => this as T; }
    class AnimatedActionData : AssetObject
    {
        public bool MovementAllowedDuringAction;
        public TimelineActionData TimelineData = new();
        public List<TimelineActionData> States = new();
    }
    class PairedActionData : AssetObject
    {
        public class ActorBakedData
        {
            public FP TimeOffset;
            public TimelineActionData TimelineData;
        }
        public class BakedData
        {
            public ActorBakedData AttackerData, AttackerMissedData, VictimData;
        }
        public PairedActionData(bool shield)
        {
            FP contact = new(shield ? 56797 : 72089);
            Baked = new()
            {
                AttackerData = new() { TimelineData = new() { Duration = new(316757) } },
                VictimData = new() { TimelineData = new() { Duration = new(139810) }, TimeOffset = contact },
                AttackerMissedData = new() { TimelineData = new() { Duration = new(shield ? 131072 : 152917) }, TimeOffset = contact }
            };
        }
        public BakedData Baked;
        public PairedActionDummyActionData GetDummy(Frame f) => f.PairAction;
    }
    class PairedActionDummyActionData : AssetObject
    {
        public AssetGuid Guid = new() { Value = Frame.Dummy };
        public unsafe EntityRef GetDirector(Frame f, EntityRef e) => f.Actions[e.Raw].Director;
    }
    enum QuantumActionSectionId { }
    enum ActionType { }
    enum AiPointSearchMode { }
    enum AiPointSearchSource { }
    class ActionSection2 { public QuantumActionSectionId Id; public ActionType Mask; public FP Start, WindowsStartTime, End, WindowEndTime; }
    class AiPointSearchParams
    {
        public AiPointSearchSource Source;
        public AiPointSearchMode Mode;
        public bool OrientToTarget;
        public FP MinDist, MaxDist, MaxDistY, MaxDistFromTarget, MaxDistFromTargetY, AngleFromTargetFwd;
    }
    class QuantumTeleportRegion { public FP StartTime, WindowsStartTime, EndTime, WindowEndTime; public AiPointSearchParams AiSettings; }
    class TimelineActionData
    {
        public IntPtr Pointer = new(1);
        public FP Duration = new(53885);
        public Il2CppSystem.Collections.Generic.List<ActionSection2> Sections = new()
        {
            new() { Id = (QuantumActionSectionId)2, Mask = (ActionType)(-1), Start = new(65536), WindowsStartTime = new(65536),
                End = new(53885), WindowEndTime = new(53885) },
            new() { Id = (QuantumActionSectionId)7, Mask = (ActionType)(-1), End = new(26214), WindowEndTime = new(26214) }
        };
        public Il2CppSystem.Collections.Generic.List<QuantumTeleportRegion> TeleportRegions;
    }
    struct RuntimeDataKeepers { public FP CoordinatedDashTimestamp; }
    struct AiCoordinatorRuntimeData { public int Field; public RuntimeDataKeepers _Keepers; }
    [StructLayout(LayoutKind.Explicit, Size = 88)]
    struct AiCoordinatorComponent
    {
        [FieldOffset(0x0c)] public int Phase;
        [FieldOffset(0x10)] public int ZoneGuid;
        [FieldOffset(0x18)] public long StaticData;
        [FieldOffset(0x20)] public EntityRef First;
        [FieldOffset(0x28)] public EntityRef Second;
        [FieldOffset(0x30)] public EntityRef Third;
        [FieldOffset(0x40)] public EntityRef Owner;
        [FieldOffset(0x48)] public AiCoordinatorRuntimeData RuntimeData;
    }
    struct PawnComponent { public EntityRef ControllerRef; }
    struct AiControllerComponent { public EntityRef ControlledEntityRef, AttackTargetRef; public FP CombatActionAllowedTimestamp; public FPVector3 OverrideDestination; public FPVector2 OverrideOrientation; }
    struct ActionRuntime { public FPVector3 RootMotionScale, StartPosition; public FP Time, StateTimeCursor; }
    // Interop exposes an inline ValueType here. A C# fixed int[] would
    // itself decay to a pointer and change the address-of expression.
    struct ExecutionRequests { public int FixedElementField, Action; }
    struct ActionComponent
    {
        public byte ExclusiveLayerMask;
        public bool BlockActionExecution;
        public AssetRefActionData ActionLayerData;
        public EntityRef Director;
        public ActionRuntime ActionCtx;
        public ExecutionRequests CurrentExecutionRequestId;
        public static int ActionLayer => 1;
    }
    static class NavMeshAPI
    {
        public static bool TryGetNavMeshPosition(Frame f, FPVector3 request, out FPVector3 position, Il2CppSystem.Nullable<FP> radius)
        {
            f.NavCalls++;
            var result = f.Navigate(request);
            position = result.GetValueOrDefault();
            return result.HasValue;
        }
    }
    static class SpawningAPI
    {
        public static FPVector3 SnapPositionToGround(Frame f, FPVector3 point) => f.Ground(point);
    }
    [StructLayout(LayoutKind.Explicit, Size = 112)]
    struct PairedActionInstanceData
    {
        [FieldOffset(0x04)] public int AppliedDamageInstancesCount;
        [FieldOffset(0x0c)] public bool AttackerLocked;
        [FieldOffset(0x10)] public bool FailedLockVictim;
        [FieldOffset(0x18)] public bool ShouldLockVictim;
        [FieldOffset(0x1c)] public bool VictimLocked;
        [FieldOffset(0x24)] public bool WasVictimLocked;
        [FieldOffset(0x28)] public EntityRef Attacker;
        [FieldOffset(0x38)] public EntityRef Victim;
        [FieldOffset(0x48)] public FP Time;
    }
    struct PairedActionComponent { public AssetRefPairedActionData Data; public PairedActionInstanceData InstanceData; }
    static class BuildupAPI { public static bool IsFrozen(Frame f, EntityRef e) => f.Frozen == e; }
    static class StatsSystemUtility { public static bool IsInvincible(Frame f, EntityRef e) => f.Invincible == e; }
    class PairedActionSystem
    {
        public EntityRef ExecuteAction(Frame f, AssetRefPairedActionData action, EntityRef attacker, EntityRef victim, EntityRef weapon)
        {
            f.Attempts++;
            return f.Refuse ? default : f.Begin(action.Id.Value, attacker, victim);
        }
    }
    static class AiUtils
    {
        public static bool IsAiControlled(Frame f, EntityRef e) => e != f.Uncontrolled;
    }
    class FrameSignals
    {
        internal int Phase, Count;
        internal void OnAiCoordinatorPhaseChanged(EntityRef owner, int phase) { Phase = phase; Count++; }
    }
    unsafe class Frame
    {
        public const long Dummy = 4268272968983119117L;
        public bool IsVerified = true, Refuse;
        public EntityRef Frozen, Invincible, Dead, Standby, Uncontrolled, Destroyed;
        public bool FrontAlive;
        public readonly FrameSignals Signals = new();
        public readonly HashSet<EntityRef> Disabled = new();
        public int Number;
        public NativeRef Context = new();
        public EntityRef Survivor = new(1);
        public int Attempts, NavCalls;
        public Func<FPVector3, FPVector3?> Navigate = point => point with { Y = new(3643802) };
        public Func<FPVector3, FPVector3> Ground = point => point with { Y = new(3644129) };
        public FP TimeSinceStart;
        public AnimatedActionData Blink = new();
        public PairedActionDummyActionData PairAction = new();
        public PairedActionData GSGrab = new(false), SSGrab = new(true);
        public int Lookups;
        public EntityRef MissingAction;
        public PawnComponent* Pawns;
        public AiControllerComponent* Controllers;
        public ActionComponent* Actions;
        public PairedActionComponent* Directors;
        public TransformComponent? Shield;
        public TransformComponent Keeper = new(default, new(default, default, new(65536)));
        public TransformComponent Hero = new(new(default, default, new(65536)), default);
        public bool IsPlayerControlled(EntityRef e) => e.Raw == 3;
        public bool Has(EntityRef e, int i) => i switch
        {
            1 => e.Raw is 1 or 2 or 3 && e != MissingAction,
            2 => e.Raw is 4 or 5,
            3 => e.Raw is 1 or 2 && Pawns[e.Raw].ControllerRef.Raw != 0,
            4 => e.Raw is 1 or 2 or 6,
            _ => false
        };
        public void* GetPointer(EntityRef e, int i) => i switch
        {
            1 => Actions + e.Raw, 2 => Directors + e.Raw - 4, 3 => Pawns + e.Raw,
            4 => Controllers + e.Raw, _ => null
        };
        public T GetSystem<T>() where T : new() => new();
        public T FindAsset<T>(AssetGuid a) where T : class
        {
            Lookups++;
            return a.Value switch
            {
                KeepersBlinkGuid => Blink as T,
                GreatSwordGrabGuid => GSGrab as T,
                SwordShieldGrabGuid => SSGrab as T,
                Dummy => PairAction as T,
                _ => null
            };
        }
        public bool TryGet<T>(EntityRef e, out T value)
        {
            value = (T)(object)(e.Raw == 3 ? Hero : e.Raw == 2 ? Shield ?? Keeper : Keeper);
            return true;
        }
        public EntityRef Begin(long guid, EntityRef actor, EntityRef target)
        {
            var director = new EntityRef(actor.Raw + 3);
            ref var pair = ref Directors[actor.Raw - 1];
            pair = default;
            pair.Data.Id.Value = guid;
            pair.InstanceData = new() { Attacker = actor, Victim = target, AttackerLocked = true, ShouldLockVictim = true };
            Actions[actor.Raw].ActionLayerData.Id.Value = Dummy;
            Actions[actor.Raw].Director = director;
            return director;
        }
    }
}

namespace CrucibleUnlock
{
    static class TrialRepairLog
    {
        internal static readonly List<string> Entries = new();
        public static void Write(string message) => Entries.Add(message);
    }
    internal static partial class KeepersBossConfigRepair
    {
        public static bool TryIdentifyKeepersBoss(Frame f, EntityRef actor, out bool greatSword)
        {
            greatSword = actor.Raw == 1;
            return InCouncil && actor.Raw is 1 or 2;
        }
    }
    static partial class FourthKeepersRuntime
    {
        private const int MaxLogs = 40;
        private const int OffsetOwner = 64, OffsetAgents = 32, OffsetStaticData = 24, OffsetPhase = 12;
        internal static bool RouteActive = true;
        internal static bool IsKeeperStandingBy(Frame frame, EntityRef actor) => frame.Standby == actor;
        internal static bool IsCouncilMemberAlive(Frame frame, EntityRef actor) => IsAlive(frame, actor);
        private static int _guardLogs, _errorLogs;
        private static bool HasCoordinator(Frame f, EntityRef e) => false;
        private static bool IsKeeperDisabled(Frame f, EntityRef e) => false;
        private static bool CollectActiveFightingKeepers(Frame f, out EntityRef first, out EntityRef second, out EntityRef third, out int count)
        {
            first = f.Survivor;
            second = third = default;
            count = 1;
            return true;
        }
        private static int _lastObservedPhase, _faults;
        private const int MaxFaultsPerGame = 2;
        private static void SetActive(Frame f, EntityRef keeper, bool active)
        {
            if (active) f.Disabled.Remove(keeper);
            else f.Disabled.Add(keeper);
        }
        private static void DestroyCoordinator(Frame f, EntityRef owner) => f.Destroyed = owner;
        private static unsafe void ReportDiagnostics(Frame f, AiCoordinatorComponent* c, EntityRef owner, int phase, EntityRef* agents) { }
        private static int _actionIndex = 1, _pairedActionIndex = 2, _pawnIndex = 3, _controllerIndex = 4;
        private static ulong _soloKeeperRaw;
        private static bool Exists(Frame f, EntityRef e) => e != f.Destroyed && e.Raw is > 0 and <= 6;
        private static bool IsAlive(Frame f, EntityRef e) => (e.Raw is 1 or 2 or 3 || e.Raw == 6 && f.FrontAlive) && f.Dead != e;
        private static void Report(ref int counter, Frame f, string message)
        {
            if (!f.IsVerified || counter >= MaxLogs) return;
            counter++;
            TrialRepairLog.Write(message);
        }
    }
}
