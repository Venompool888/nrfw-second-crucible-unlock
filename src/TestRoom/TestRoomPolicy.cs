using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace TestRoom
{
    internal enum WaveMode
    {
        Manual = 0,
        AutoRefillOnEmpty = 1,
        TimedWave = 2,
    }

    internal enum ElevatorPhase
    {
        Idle = 0,
        Preparing = 1,
        Delivering = 2,
        Docking = 3,
        Cooldown = 4,
    }

    internal enum RoomLifecycleState
    {
        Idle = 0,
        TeleportingIn = 1,
        AwaitingViewBuild = 2,
        Active = 3,
        Suspended = 4,
        HeroDead = 5,
        AwaitingRespawnForReturn = 6,
        CleanupPending = 7,
        ReturningOut = 8,
        SessionDisabled = 9,
    }

    internal enum OwnedEntityKind
    {
        StaticGeometry = 1,
        NpcPawn = 2,
        AiController = 3,
        InteractionController = 4,
    }

    internal enum OwnedEntityLifecycleStage
    {
        Provisional = 0,
        Live = 1,
        Corpse = 2,
        PendingCleanup = 3,
    }

    internal readonly struct SessionIdentity : IEquatable<SessionIdentity>
    {
        public IntPtr GamePtr { get; }
        public IntPtr StoragePtr { get; }
        public int Epoch { get; }

        public SessionIdentity(IntPtr gamePtr, IntPtr storagePtr, int epoch)
        {
            GamePtr = gamePtr;
            StoragePtr = storagePtr;
            Epoch = epoch;
        }

        public bool IsValid => GamePtr != IntPtr.Zero && StoragePtr != IntPtr.Zero;
        public bool Equals(SessionIdentity other) => GamePtr == other.GamePtr && StoragePtr == other.StoragePtr && Epoch == other.Epoch;
        public override bool Equals(object obj) => obj is SessionIdentity other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(GamePtr, StoragePtr, Epoch);
    }

    internal enum GeometryCleanupStage
    {
        None = 0,
        Allocated = 1,
        BroadphaseAttempted = 2,
        BroadphaseRegistered = 3,
        BroadphaseRemoved = 4,
        FlagsDisabled = 5,
        DestroyRequested = 6,
    }

    internal enum GeometryStepOutcome
    {
        Confirmed = 0,
        AlreadyAbsent = 1,
        FailedOrUnavailable = 2,
    }

    internal enum GeometryDestroyOutcome
    {
        QueuedOrPending = 0,
        AlreadyGone = 1,
        Failed = 2,
    }

    internal interface IGeometryCleanupOps
    {
        bool? TryEntityExists(ulong entityRaw);
        GeometryStepOutcome TryRemoveFromStaticBroadphase(ulong entityRaw);
        GeometryStepOutcome TryDisablePhysicsFlags(ulong entityRaw);
        GeometryDestroyOutcome TryRequestDestroy(ulong entityRaw);
    }

    // Shared stage-enforcing cleanup protocol used identically by native production cleanup and fault-injection tests (R4-P0-02, R5-P0-02 & R21-P1-08).
    internal static class GeometryCleanupProtocol
    {
        public static void Execute(OwnedEntityEntry entry, RoomOwnershipRegistry reg, IGeometryCleanupOps ops)
        {
            if (entry.EntityRaw == 0UL || ops == null)
                return;

            if (reg != null && reg.IsProtectedHeroInActiveOrMatchingArchive(entry.EntityRaw))
            {
                reg.ConfirmDestroyed(entry.EntityRaw);
                return;
            }

            reg?.MarkPendingCleanup(entry.EntityRaw);

            bool? preExists = ops.TryEntityExists(entry.EntityRaw);
            if (!preExists.HasValue)
                return;
            if (!preExists.Value)
            {
                reg?.ConfirmDestroyed(entry.EntityRaw);
                return;
            }

            GeometryCleanupStage stage = entry.CleanupStage != GeometryCleanupStage.None
                ? entry.CleanupStage
                : GeometryCleanupStage.Allocated;

            if (stage == GeometryCleanupStage.BroadphaseAttempted || stage == GeometryCleanupStage.BroadphaseRegistered)
            {
                GeometryStepOutcome bp = ops.TryRemoveFromStaticBroadphase(entry.EntityRaw);
                // R6-P0-03: Never assume BroadphaseAttempted + AlreadyAbsent proves broadphase removal; require Confirmed proof.
                if (bp != GeometryStepOutcome.Confirmed)
                    return;

                stage = GeometryCleanupStage.BroadphaseRemoved;
                reg?.SetCleanupStage(entry.EntityRaw, stage);
            }

            if (stage < GeometryCleanupStage.FlagsDisabled)
            {
                GeometryStepOutcome pf = ops.TryDisablePhysicsFlags(entry.EntityRaw);
                if (pf != GeometryStepOutcome.Confirmed && pf != GeometryStepOutcome.AlreadyAbsent)
                    return;

                stage = GeometryCleanupStage.FlagsDisabled;
                reg?.SetCleanupStage(entry.EntityRaw, stage);
            }

            if (stage < GeometryCleanupStage.DestroyRequested)
            {
                GeometryDestroyOutcome dr = ops.TryRequestDestroy(entry.EntityRaw);
                if (dr == GeometryDestroyOutcome.AlreadyGone)
                {
                    reg?.ConfirmDestroyed(entry.EntityRaw);
                    return;
                }
                if (dr != GeometryDestroyOutcome.QueuedOrPending)
                    return;

                stage = GeometryCleanupStage.DestroyRequested;
                reg?.SetCleanupStage(entry.EntityRaw, stage);
            }

            bool? postExists = ops.TryEntityExists(entry.EntityRaw);
            if (postExists.HasValue && !postExists.Value)
                reg?.ConfirmDestroyed(entry.EntityRaw);
        }
    }

    internal enum NpcLivenessStatus
    {
        Missing = 0,
        Alive = 1,
        Dead = 2,
        Unknown = 3,
    }

    internal readonly struct OwnedEntityEntry
    {
        public ulong EntityRaw { get; }
        public OwnedEntityKind Kind { get; }
        public ulong ParentPawnRaw { get; }
        public OwnedEntityLifecycleStage Stage { get; }
        public GeometryCleanupStage CleanupStage { get; }
        public bool HasBroadphase => CleanupStage is GeometryCleanupStage.BroadphaseAttempted or GeometryCleanupStage.BroadphaseRegistered;

        public bool Provisional => Stage == OwnedEntityLifecycleStage.Provisional;
        public bool PendingCleanup => Stage == OwnedEntityLifecycleStage.PendingCleanup;

        public OwnedEntityEntry(
            ulong entityRaw,
            OwnedEntityKind kind,
            ulong parentPawnRaw = 0UL,
            OwnedEntityLifecycleStage stage = OwnedEntityLifecycleStage.Live,
            bool hasBroadphase = false,
            GeometryCleanupStage cleanupStage = GeometryCleanupStage.None)
        {
            EntityRaw = entityRaw;
            Kind = kind;
            ParentPawnRaw = parentPawnRaw;
            Stage = stage;
            CleanupStage = cleanupStage != GeometryCleanupStage.None
                ? cleanupStage
                : (hasBroadphase ? GeometryCleanupStage.BroadphaseRegistered : GeometryCleanupStage.Allocated);
        }

        public OwnedEntityEntry WithStage(OwnedEntityLifecycleStage stage) =>
            new(EntityRaw, Kind, ParentPawnRaw, stage, HasBroadphase, CleanupStage);

        public OwnedEntityEntry WithBroadphase(bool hasBroadphase) =>
            new(EntityRaw, Kind, ParentPawnRaw, Stage, hasBroadphase,
                hasBroadphase ? GeometryCleanupStage.BroadphaseRegistered : GeometryCleanupStage.BroadphaseRemoved);

        public OwnedEntityEntry WithCleanupStage(GeometryCleanupStage cleanupStage) =>
            new(EntityRaw, Kind, ParentPawnRaw, Stage, cleanupStage is GeometryCleanupStage.BroadphaseAttempted or GeometryCleanupStage.BroadphaseRegistered, cleanupStage);

        public OwnedEntityEntry WithProvisional(bool provisional) =>
            new(EntityRaw, Kind, ParentPawnRaw, provisional ? OwnedEntityLifecycleStage.Provisional : OwnedEntityLifecycleStage.Live, HasBroadphase, CleanupStage);

        public OwnedEntityEntry WithPendingCleanup(bool pendingCleanup) =>
            new(EntityRaw, Kind, ParentPawnRaw, pendingCleanup ? OwnedEntityLifecycleStage.PendingCleanup : Stage, HasBroadphase, CleanupStage);
    }

    internal sealed class ArchivedSessionOwnership
    {
        public IntPtr GamePtr { get; }
        public IntPtr StoragePtr { get; }
        public HashSet<ulong> DirectOwnedRaws { get; }
        public HashSet<ulong> OwnedPawnRaws { get; }
        public HashSet<ulong> NonControllerRaws { get; }
        public HashSet<ulong> AncestryCapableRaws { get; }
        public HashSet<ulong> RetainedAncestryRaws { get; }
        private readonly HashSet<ulong> _protectedHeroRaws;
        public IReadOnlyCollection<ulong> ProtectedHeroRaws => _protectedHeroRaws;

        public ArchivedSessionOwnership(
            IntPtr gamePtr,
            IntPtr storagePtr,
            HashSet<ulong> direct,
            HashSet<ulong> pawns,
            HashSet<ulong> nonControllerRaws = null,
            HashSet<ulong> ancestryCapableRaws = null,
            HashSet<ulong> retainedAncestryRaws = null,
            IEnumerable<ulong> protectedHeroRaws = null)
        {
            GamePtr = gamePtr;
            StoragePtr = storagePtr;
            DirectOwnedRaws = direct;
            OwnedPawnRaws = pawns;
            NonControllerRaws = nonControllerRaws != null
                ? new HashSet<ulong>(nonControllerRaws)
                : new HashSet<ulong>(pawns);
            AncestryCapableRaws = ancestryCapableRaws != null
                ? new HashSet<ulong>(ancestryCapableRaws)
                : new HashSet<ulong>(pawns);
            RetainedAncestryRaws = retainedAncestryRaws != null
                ? new HashSet<ulong>(retainedAncestryRaws)
                : new HashSet<ulong>();
            _protectedHeroRaws = protectedHeroRaws != null
                ? new HashSet<ulong>(protectedHeroRaws)
                : new HashSet<ulong>();
        }

        public bool IsProtectedHero(ulong entityRaw) => entityRaw != 0UL && _protectedHeroRaws.Contains(entityRaw);

        internal HashSet<ulong> CopyProtectedHeroRaws() => new HashSet<ulong>(_protectedHeroRaws);
    }

    internal sealed class SaveOwnershipSnapshot
    {
        public IntPtr GamePtr { get; }
        public IntPtr StoragePtr { get; }
        public int SessionGeneration { get; }
        public HashSet<ulong> DirectOwnedRaws { get; }
        public HashSet<ulong> OwnedPawnRaws { get; }
        public HashSet<ulong> AncestryCapableRaws { get; }
        private readonly HashSet<ulong> _protectedHeroRaws;
        public IReadOnlyCollection<ulong> ProtectedHeroRaws => _protectedHeroRaws;
        public IReadOnlyList<ArchivedSessionOwnership> ArchivedSessions { get; }
        private readonly IReadOnlyList<(IntPtr GamePtr, IntPtr StoragePtr, HashSet<ulong> Heroes)> _archivedProtectedHeroes;

        public SaveOwnershipSnapshot(
            IntPtr gamePtr,
            IntPtr storagePtr,
            int sessionGeneration,
            HashSet<ulong> directOwnedRaws,
            HashSet<ulong> ownedPawnRaws,
            IReadOnlyList<ArchivedSessionOwnership> archivedSessions = null,
            HashSet<ulong> ancestryCapableRaws = null,
            IEnumerable<ulong> protectedHeroRaws = null,
            IReadOnlyList<(IntPtr GamePtr, IntPtr StoragePtr, HashSet<ulong> Heroes)> archivedProtectedHeroes = null)
        {
            GamePtr = gamePtr;
            StoragePtr = storagePtr;
            SessionGeneration = sessionGeneration;
            DirectOwnedRaws = directOwnedRaws;
            OwnedPawnRaws = ownedPawnRaws;
            AncestryCapableRaws = ancestryCapableRaws ?? ownedPawnRaws;
            _protectedHeroRaws = protectedHeroRaws != null ? new HashSet<ulong>(protectedHeroRaws) : new HashSet<ulong>();
            ArchivedSessions = archivedSessions ?? Array.Empty<ArchivedSessionOwnership>();
            _archivedProtectedHeroes = archivedProtectedHeroes ?? Array.Empty<(IntPtr, IntPtr, HashSet<ulong>)>();
        }

        public bool IsProtectedHeroForSession(IntPtr frameGamePtr, IntPtr frameStoragePtr, ulong entityRaw)
        {
            if (entityRaw == 0UL || frameGamePtr == IntPtr.Zero || frameStoragePtr == IntPtr.Zero)
                return false;
            if (GamePtr != IntPtr.Zero && StoragePtr != IntPtr.Zero &&
                frameGamePtr == GamePtr && frameStoragePtr == StoragePtr &&
                _protectedHeroRaws.Contains(entityRaw))
            {
                return true;
            }
            for (int i = 0; i < ArchivedSessions.Count; i++)
            {
                ArchivedSessionOwnership arch = ArchivedSessions[i];
                if (frameGamePtr == arch.GamePtr && frameStoragePtr == arch.StoragePtr && arch.IsProtectedHero(entityRaw))
                    return true;
            }
            for (int i = 0; i < _archivedProtectedHeroes.Count; i++)
            {
                var entry = _archivedProtectedHeroes[i];
                if (frameGamePtr == entry.GamePtr && frameStoragePtr == entry.StoragePtr && entry.Heroes.Contains(entityRaw))
                    return true;
            }
            return false;
        }

        public static readonly SaveOwnershipSnapshot Empty = new(IntPtr.Zero, IntPtr.Zero, 0, new HashSet<ulong>(), new HashSet<ulong>(), Array.Empty<ArchivedSessionOwnership>());

        public bool IsEmpty => DirectOwnedRaws.Count == 0 && OwnedPawnRaws.Count == 0 && AncestryCapableRaws.Count == 0 && ArchivedSessions.Count == 0;

        public bool HasAnyAncestryForSave(IntPtr frameGamePtr, IntPtr frameStoragePtr)
        {
            bool incompletePtrs = frameGamePtr == IntPtr.Zero || frameStoragePtr == IntPtr.Zero;
            if (GamePtr != IntPtr.Zero && StoragePtr != IntPtr.Zero &&
                (incompletePtrs || (frameGamePtr == GamePtr && frameStoragePtr == StoragePtr)) &&
                (OwnedPawnRaws.Count > 0 || AncestryCapableRaws.Count > 0))
            {
                return true;
            }
            for (int i = 0; i < ArchivedSessions.Count; i++)
            {
                ArchivedSessionOwnership arch = ArchivedSessions[i];
                if ((incompletePtrs || (frameGamePtr == arch.GamePtr && frameStoragePtr == arch.StoragePtr)) &&
                    (arch.OwnedPawnRaws.Count > 0 || arch.AncestryCapableRaws.Count > 0 || arch.RetainedAncestryRaws.Count > 0))
                {
                    return true;
                }
            }
            return false;
        }

        public bool IsEntityProtected(
            IntPtr frameGamePtr,
            IntPtr frameStoragePtr,
            int currentSessionGen,
            ulong entityRaw,
            ulong parentOrInstigatorRaw = 0UL)
        {
            if (frameGamePtr == IntPtr.Zero || frameStoragePtr == IntPtr.Zero)
                return false;
            if (GamePtr == IntPtr.Zero || StoragePtr == IntPtr.Zero)
                return false;
            if (frameGamePtr != GamePtr || frameStoragePtr != StoragePtr || currentSessionGen != SessionGeneration)
                return false;
            if (entityRaw != 0UL && DirectOwnedRaws.Contains(entityRaw))
                return true;
            if (parentOrInstigatorRaw != 0UL && OwnedPawnRaws.Contains(parentOrInstigatorRaw))
                return true;
            return false;
        }

        public bool IsEntityProtected(IntPtr frameGamePtr, int currentSessionGen, ulong entityRaw, ulong parentOrInstigatorRaw = 0UL) =>
            IsEntityProtected(frameGamePtr, StoragePtr, currentSessionGen, entityRaw, parentOrInstigatorRaw);

        // R4-P0-01 & R21-P0-03: Authoritative save protection for BeforeStoreEntitySaveData: checks active + unretired archived sessions,
        // ignores mutable global generation counters, fails closed on Zero pointers, and checks both Minion & Projectile links.
        public bool IsEntityProtectedFailClosed(
            IntPtr frameGamePtr,
            IntPtr frameStoragePtr,
            ulong entityRaw,
            ulong parentOrInstigatorRaw = 0UL) =>
            IsEntityProtectedFailClosed(frameGamePtr, frameStoragePtr, entityRaw, parentOrInstigatorRaw, 0UL);

        public bool IsEntityProtectedFailClosed(
            IntPtr frameGamePtr,
            IntPtr frameStoragePtr,
            ulong entityRaw,
            ulong parentOrInstigatorRaw,
            ulong secondaryParentOrInstigatorRaw)
        {
            if (entityRaw == 0UL && parentOrInstigatorRaw == 0UL && secondaryParentOrInstigatorRaw == 0UL)
                return false;

            bool incompletePtrs = frameGamePtr == IntPtr.Zero || frameStoragePtr == IntPtr.Zero;

            if (GamePtr != IntPtr.Zero && StoragePtr != IntPtr.Zero &&
                (incompletePtrs || (frameGamePtr == GamePtr && frameStoragePtr == StoragePtr)))
            {
                if (entityRaw != 0UL && DirectOwnedRaws.Contains(entityRaw))
                    return true;
                if (parentOrInstigatorRaw != 0UL && (OwnedPawnRaws.Contains(parentOrInstigatorRaw) || AncestryCapableRaws.Contains(parentOrInstigatorRaw)))
                    return true;
                if (secondaryParentOrInstigatorRaw != 0UL && (OwnedPawnRaws.Contains(secondaryParentOrInstigatorRaw) || AncestryCapableRaws.Contains(secondaryParentOrInstigatorRaw)))
                    return true;
            }

            for (int i = 0; i < ArchivedSessions.Count; i++)
            {
                ArchivedSessionOwnership arch = ArchivedSessions[i];
                if (incompletePtrs || (frameGamePtr == arch.GamePtr && frameStoragePtr == arch.StoragePtr))
                {
                    if (entityRaw != 0UL && arch.DirectOwnedRaws.Contains(entityRaw))
                        return true;
                    if (parentOrInstigatorRaw != 0UL && (arch.OwnedPawnRaws.Contains(parentOrInstigatorRaw) || arch.AncestryCapableRaws.Contains(parentOrInstigatorRaw) || arch.RetainedAncestryRaws.Contains(parentOrInstigatorRaw)))
                        return true;
                    if (secondaryParentOrInstigatorRaw != 0UL && (arch.OwnedPawnRaws.Contains(secondaryParentOrInstigatorRaw) || arch.AncestryCapableRaws.Contains(secondaryParentOrInstigatorRaw) || arch.RetainedAncestryRaws.Contains(secondaryParentOrInstigatorRaw)))
                        return true;
                }
            }

            return false;
        }
    }

    internal sealed class RoomOwnershipRegistry
    {
        private readonly Dictionary<ulong, OwnedEntityEntry> _entries = new();
        private readonly HashSet<ulong> _protectedDescendants = new();
        private readonly HashSet<ulong> _pendingRetireAncestryRaws = new();
        private readonly HashSet<ulong> _retiredAbsentControllerRaws = new();
        private readonly HashSet<ulong> _retiredPawnRaws = new();
        private readonly HashSet<ulong> _retiredNonControllerRaws = new();
        private readonly HashSet<ulong> _protectedHeroRaws = new();
        private readonly Dictionary<ulong, bool> _observedLivingArchivedKinds = new();
        private readonly Dictionary<(IntPtr GamePtr, IntPtr StoragePtr), HashSet<ulong>> _archivedProtectedHeroesBySession = new();
        private readonly List<ArchivedSessionOwnership> _archivedSessions = new();
        private readonly object _registrySync = new();
        private volatile SaveOwnershipSnapshot _publishedSnapshot = SaveOwnershipSnapshot.Empty;
        private IntPtr _gamePtr;
        private IntPtr _storagePtr;
        private int _sessionGen;

        public int TotalCount
        {
            get { lock (_registrySync) { return _entries.Count; } }
        }

        public SaveOwnershipSnapshot PublishedSnapshot => _publishedSnapshot;

        public SessionIdentity Session
        {
            get { lock (_registrySync) { return new(_gamePtr, _storagePtr, _sessionGen); } }
        }

        public bool HasAnyPendingCleanup
        {
            get
            {
                lock (_registrySync)
                {
                    foreach (var kv in _entries)
                        if (kv.Value.PendingCleanup) return true;
                    return false;
                }
            }
        }

        public int ArchivedSessionCount
        {
            get { lock (_registrySync) { return _archivedSessions.Count; } }
        }

        public void BeginSession(IntPtr gamePtr, int sessionGen) =>
            BeginSession(gamePtr, new IntPtr(gamePtr != IntPtr.Zero ? 1 : 0), sessionGen);

        public void BeginSession(IntPtr gamePtr, IntPtr storagePtr, int sessionGen)
        {
            lock (_registrySync)
            {
                // R37-P0-01: Persist active verified hero identities independently of whether any owned entities require archiving.
                RecordArchivedProtectedHeroesLocked(_gamePtr, _storagePtr, _protectedHeroRaws);

                // R4-P0-01, R5-P0-01, R21-P0-03 & R23-P0-05B: Preserve ALL unretired entries, protected descendants, and non-destructive retained ancestry without eviction; merge by (GamePtr, StoragePtr).
                if ((_entries.Count > 0 || _protectedDescendants.Count > 0 || _pendingRetireAncestryRaws.Count > 0) && _gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
                {
                    int existingIdx = -1;
                    for (int i = 0; i < _archivedSessions.Count; i++)
                    {
                        if (_archivedSessions[i].GamePtr == _gamePtr && _archivedSessions[i].StoragePtr == _storagePtr)
                        {
                            existingIdx = i;
                            break;
                        }
                    }

                    var archDirect = existingIdx >= 0 ? new HashSet<ulong>(_archivedSessions[existingIdx].DirectOwnedRaws) : new HashSet<ulong>();
                    var archPawns = existingIdx >= 0 ? new HashSet<ulong>(_archivedSessions[existingIdx].OwnedPawnRaws) : new HashSet<ulong>();
                    var archNonCtrl = existingIdx >= 0 ? new HashSet<ulong>(_archivedSessions[existingIdx].NonControllerRaws) : new HashSet<ulong>();
                    var archAncestry = existingIdx >= 0 ? new HashSet<ulong>(_archivedSessions[existingIdx].AncestryCapableRaws) : new HashSet<ulong>();
                    var archRetained = existingIdx >= 0 ? new HashSet<ulong>(_archivedSessions[existingIdx].RetainedAncestryRaws) : new HashSet<ulong>();
                    var archHeroes = existingIdx >= 0 ? _archivedSessions[existingIdx].CopyProtectedHeroRaws() : new HashSet<ulong>();
                    archHeroes.UnionWith(_protectedHeroRaws);
                    foreach (var kv in _entries)
                    {
                        archDirect.Add(kv.Key);
                        if (kv.Value.Kind == OwnedEntityKind.NpcPawn)
                        {
                            archPawns.Add(kv.Key);
                            archAncestry.Add(kv.Key);
                        }
                        if (!IsControllerKind(kv.Value.Kind))
                            archNonCtrl.Add(kv.Key);
                    }
                    foreach (ulong descRaw in _protectedDescendants)
                    {
                        archDirect.Add(descRaw);
                        archNonCtrl.Add(descRaw);
                        archAncestry.Add(descRaw);
                    }
                    foreach (ulong retRaw in _pendingRetireAncestryRaws)
                        archRetained.Add(retRaw);

                    var merged = new ArchivedSessionOwnership(_gamePtr, _storagePtr, archDirect, archPawns, archNonCtrl, archAncestry, archRetained, archHeroes);
                    if (existingIdx >= 0)
                        _archivedSessions[existingIdx] = merged;
                    else
                        _archivedSessions.Add(merged);
                    RecordArchivedProtectedHeroesLocked(_gamePtr, _storagePtr, archHeroes);
                }

                _entries.Clear();
                _protectedDescendants.Clear();
                _pendingRetireAncestryRaws.Clear();
                _retiredAbsentControllerRaws.Clear();
                _retiredPawnRaws.Clear();
                _retiredNonControllerRaws.Clear();
                _protectedHeroRaws.Clear();
                _observedLivingArchivedKinds.Clear();
                _gamePtr = gamePtr;
                _storagePtr = storagePtr;
                _sessionGen = sessionGen > _sessionGen ? sessionGen : _sessionGen + 1;
                PublishSnapshotLocked();
            }
        }

        public static bool IsControllerKind(OwnedEntityKind kind) =>
            kind == OwnedEntityKind.AiController || kind == OwnedEntityKind.InteractionController;

        private bool HasConflictingArchivedNonControllerLocked(ulong entityRaw)
        {
            if (entityRaw == 0UL || _gamePtr == IntPtr.Zero || _storagePtr == IntPtr.Zero)
                return false;
            for (int i = 0; i < _archivedSessions.Count; i++)
            {
                ArchivedSessionOwnership arch = _archivedSessions[i];
                if (arch.GamePtr != _gamePtr || arch.StoragePtr != _storagePtr) continue;
                if (arch.OwnedPawnRaws.Contains(entityRaw) || arch.NonControllerRaws.Contains(entityRaw))
                    return true;
            }
            return false;
        }

        private bool HasUnresolvedArchivedEntityLocked(ulong entityRaw)
        {
            if (entityRaw == 0UL || _gamePtr == IntPtr.Zero || _storagePtr == IntPtr.Zero)
                return false;
            for (int i = 0; i < _archivedSessions.Count; i++)
            {
                ArchivedSessionOwnership arch = _archivedSessions[i];
                if (arch.GamePtr != _gamePtr || arch.StoragePtr != _storagePtr) continue;
                if (arch.DirectOwnedRaws.Contains(entityRaw) ||
                    arch.OwnedPawnRaws.Contains(entityRaw) ||
                    arch.NonControllerRaws.Contains(entityRaw))
                {
                    return true;
                }
            }
            return false;
        }

        public bool HasArchivedNonController(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
                return HasConflictingArchivedNonControllerLocked(entityRaw);
        }

        public bool HasUnresolvedArchivedEntity(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
                return HasUnresolvedArchivedEntityLocked(entityRaw);
        }

        public bool IsProtectedDescendant(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
                return _protectedDescendants.Contains(entityRaw);
        }

        public List<ulong> GetProtectedDescendants()
        {
            lock (_registrySync)
                return new List<ulong>(_protectedDescendants);
        }

        public bool HasAnyAncestrySources()
        {
            lock (_registrySync)
            {
                if (_protectedDescendants.Count > 0 || _pendingRetireAncestryRaws.Count > 0)
                    return true;
                foreach (var kv in _entries)
                {
                    if (kv.Value.Kind == OwnedEntityKind.NpcPawn)
                        return true;
                }
                if (_gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
                {
                    for (int i = 0; i < _archivedSessions.Count; i++)
                    {
                        var arch = _archivedSessions[i];
                        if (arch.GamePtr == _gamePtr && arch.StoragePtr == _storagePtr &&
                            (arch.OwnedPawnRaws.Count > 0 || arch.AncestryCapableRaws.Count > 0 || arch.RetainedAncestryRaws.Count > 0))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }
        }

        public bool HasAnyOwnedOrMatchingArchivedPawns() => HasAnyAncestrySources();

        private bool IsActiveSessionAncestryCapableLocked(ulong raw)
        {
            if (raw == 0UL) return false;
            if (_entries.TryGetValue(raw, out var e) && e.Kind == OwnedEntityKind.NpcPawn)
                return true;
            if (_protectedDescendants.Contains(raw) || _pendingRetireAncestryRaws.Contains(raw))
                return true;
            return false;
        }

        private bool IsAncestryCapableLocked(ulong raw)
        {
            if (IsActiveSessionAncestryCapableLocked(raw))
                return true;
            if (_gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
            {
                for (int i = 0; i < _archivedSessions.Count; i++)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr == _gamePtr && arch.StoragePtr == _storagePtr &&
                        (arch.OwnedPawnRaws.Contains(raw) || arch.AncestryCapableRaws.Contains(raw) || arch.RetainedAncestryRaws.Contains(raw)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // R22-P0-02: Never treat NonControllerRaws (e.g. StaticGeometry) as ancestry sources for summons/projectiles.
        public bool IsAncestryCapableInActiveOrMatchingArchive(ulong raw)
        {
            if (raw == 0UL) return false;
            lock (_registrySync)
                return IsAncestryCapableLocked(raw);
        }

        public bool IsOwnedOrMatchingArchivedPawnOrDescendant(ulong raw) =>
            IsAncestryCapableInActiveOrMatchingArchive(raw);

        public bool RegisterProtectedDescendant(ulong entityRaw, ulong protectedHeroRaw = 0UL)
        {
            if (entityRaw == 0UL || (protectedHeroRaw != 0UL && entityRaw == protectedHeroRaw))
                return false;
            lock (_registrySync)
            {
                if (IsProtectedHeroInActiveOrMatchingArchiveLocked(entityRaw) || _entries.ContainsKey(entityRaw) || HasUnresolvedArchivedEntityLocked(entityRaw))
                    return false;
                if (_protectedDescendants.Add(entityRaw))
                {
                    PublishSnapshotLocked();
                    return true;
                }
                return false;
            }
        }

        // R22-P0-03B & R23-P0-05C: Require non-zero exact session pointers, exact snapshot SessionGeneration,
        // and lock-revalidated active-session TestRoom ancestry before mutating _protectedDescendants.
        public bool RegisterProtectedDescendantIfSessionMatches(
            IntPtr frameGamePtr,
            IntPtr frameStoragePtr,
            int expectedSessionGeneration,
            ulong entityRaw,
            ulong parentOrInstigatorRaw,
            ulong secondaryParentOrInstigatorRaw = 0UL,
            ulong protectedHeroRaw = 0UL)
        {
            if (entityRaw == 0UL || (protectedHeroRaw != 0UL && entityRaw == protectedHeroRaw))
                return false;
            if (frameGamePtr == IntPtr.Zero || frameStoragePtr == IntPtr.Zero || expectedSessionGeneration <= 0)
                return false;
            lock (_registrySync)
            {
                if (_gamePtr == IntPtr.Zero || _storagePtr == IntPtr.Zero)
                    return false;
                if (frameGamePtr != _gamePtr || frameStoragePtr != _storagePtr || expectedSessionGeneration != _sessionGen)
                    return false;
                if (IsProtectedHeroInActiveOrMatchingArchiveLocked(entityRaw) || _entries.ContainsKey(entityRaw) || HasUnresolvedArchivedEntityLocked(entityRaw))
                    return false;
                bool hasMatchingActiveAncestry =
                    (parentOrInstigatorRaw != 0UL && IsActiveSessionAncestryCapableLocked(parentOrInstigatorRaw)) ||
                    (secondaryParentOrInstigatorRaw != 0UL && IsActiveSessionAncestryCapableLocked(secondaryParentOrInstigatorRaw));
                if (!hasMatchingActiveAncestry)
                    return false;
                if (_protectedDescendants.Add(entityRaw))
                {
                    PublishSnapshotLocked();
                    return true;
                }
                return false;
            }
        }

        // R31-P0-01: Atomically migrate a surviving protected descendant from matching session archive back into active _protectedDescendants.
        public bool RestoreSurvivingProtectedDescendantFromArchive(
            IntPtr gamePtr,
            IntPtr storagePtr,
            ulong entityRaw,
            ulong protectedHeroRaw = 0UL)
        {
            if (entityRaw == 0UL || gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero ||
                (protectedHeroRaw != 0UL && entityRaw == protectedHeroRaw))
            {
                return false;
            }
            lock (_registrySync)
            {
                if (_gamePtr != gamePtr || _storagePtr != storagePtr)
                    return false;
                if (IsProtectedHeroInActiveOrMatchingArchiveLocked(entityRaw) || _entries.ContainsKey(entityRaw) || HasArchivedPawnLocked(entityRaw))
                    return false;

                for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr != gamePtr || arch.StoragePtr != storagePtr) continue;
                    if (arch.DirectOwnedRaws.Contains(entityRaw) ||
                        arch.NonControllerRaws.Contains(entityRaw) ||
                        arch.AncestryCapableRaws.Contains(entityRaw) ||
                        arch.RetainedAncestryRaws.Contains(entityRaw))
                    {
                        var nextDirect = new HashSet<ulong>(arch.DirectOwnedRaws); nextDirect.Remove(entityRaw);
                        var nextNonCtrl = new HashSet<ulong>(arch.NonControllerRaws); nextNonCtrl.Remove(entityRaw);
                        var nextAncestry = new HashSet<ulong>(arch.AncestryCapableRaws); nextAncestry.Remove(entityRaw);
                        var nextRetained = new HashSet<ulong>(arch.RetainedAncestryRaws); nextRetained.Remove(entityRaw);
                        if (nextDirect.Count == 0 && arch.OwnedPawnRaws.Count == 0 && nextNonCtrl.Count == 0 && nextAncestry.Count == 0 && nextRetained.Count == 0)
                        {
                            RecordArchivedProtectedHeroesLocked(arch.GamePtr, arch.StoragePtr, arch.ProtectedHeroRaws);
                            _archivedSessions.RemoveAt(i);
                        }
                        else
                        {
                            _archivedSessions[i] = new ArchivedSessionOwnership(arch.GamePtr, arch.StoragePtr, nextDirect, arch.OwnedPawnRaws, nextNonCtrl, nextAncestry, nextRetained, arch.CopyProtectedHeroRaws());
                        }
                    }
                }

                _protectedDescendants.Add(entityRaw);
                PublishSnapshotLocked();
                return true;
            }
        }

        public bool RetireConfirmedAbsentDescendant(ulong entityRaw, bool retainAncestry = false)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
            {
                bool removedActiveDesc = _protectedDescendants.Remove(entityRaw);
                bool changed = removedActiveDesc;
                if (removedActiveDesc && retainAncestry)
                    _pendingRetireAncestryRaws.Add(entityRaw);
                if (_gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
                {
                    for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                    {
                        var arch = _archivedSessions[i];
                        if (arch.GamePtr != _gamePtr || arch.StoragePtr != _storagePtr) continue;
                        if (arch.OwnedPawnRaws.Contains(entityRaw)) continue;
                        bool hadAnc = arch.AncestryCapableRaws.Contains(entityRaw);
                        if (arch.DirectOwnedRaws.Contains(entityRaw) ||
                            arch.NonControllerRaws.Contains(entityRaw) ||
                            hadAnc ||
                            (!retainAncestry && arch.RetainedAncestryRaws.Contains(entityRaw)))
                        {
                            var nextDirect = new HashSet<ulong>(arch.DirectOwnedRaws);
                            nextDirect.Remove(entityRaw);
                            var nextNonCtrl = new HashSet<ulong>(arch.NonControllerRaws);
                            nextNonCtrl.Remove(entityRaw);
                            var nextAncestry = new HashSet<ulong>(arch.AncestryCapableRaws);
                            nextAncestry.Remove(entityRaw);
                            var nextRetained = new HashSet<ulong>(arch.RetainedAncestryRaws);
                            if (retainAncestry && hadAnc)
                                nextRetained.Add(entityRaw);
                            else if (!retainAncestry)
                                nextRetained.Remove(entityRaw);
                            if (nextDirect.Count == 0 && arch.OwnedPawnRaws.Count == 0 && nextNonCtrl.Count == 0 && nextAncestry.Count == 0 && nextRetained.Count == 0)
                            {
                                RecordArchivedProtectedHeroesLocked(arch.GamePtr, arch.StoragePtr, arch.ProtectedHeroRaws);
                                _archivedSessions.RemoveAt(i);
                            }
                            else
                            {
                                _archivedSessions[i] = new ArchivedSessionOwnership(arch.GamePtr, arch.StoragePtr, nextDirect, arch.OwnedPawnRaws, nextNonCtrl, nextAncestry, nextRetained, arch.CopyProtectedHeroRaws());
                            }
                            changed = true;
                        }
                    }
                }
                if (changed)
                {
                    if (!_entries.TryGetValue(entityRaw, out var activeEntry) || !IsControllerKind(activeEntry.Kind))
                    {
                        if (!HasArchivedPawnLocked(entityRaw))
                            _retiredNonControllerRaws.Add(entityRaw);
                    }
                    PublishSnapshotLocked();
                }
                return changed;
            }
        }

        private bool HasArchivedPawnLocked(ulong entityRaw)
        {
            if (entityRaw == 0UL || _gamePtr == IntPtr.Zero || _storagePtr == IntPtr.Zero) return false;
            for (int i = 0; i < _archivedSessions.Count; i++)
            {
                var arch = _archivedSessions[i];
                if (arch.GamePtr == _gamePtr && arch.StoragePtr == _storagePtr && arch.OwnedPawnRaws.Contains(entityRaw))
                    return true;
            }
            return false;
        }

        public void PromoteControllerLive(ulong entityRaw, ulong ownerPawnRaw = 0UL)
        {
            if (entityRaw == 0UL) return;
            lock (_registrySync)
            {
                if (IsExcludedFromControllerAdoptionLocked(entityRaw))
                    return;
                if (_entries.TryGetValue(entityRaw, out var e) && IsControllerKind(e.Kind))
                {
                    ulong parent = ownerPawnRaw != 0UL ? ownerPawnRaw : e.ParentPawnRaw;
                    _entries[entityRaw] = new OwnedEntityEntry(e.EntityRaw, e.Kind, parent, OwnedEntityLifecycleStage.Live, e.HasBroadphase, e.CleanupStage);
                    PublishSnapshotLocked();
                }
            }
        }

        public bool TryGet(ulong entityRaw, out OwnedEntityEntry entry)
        {
            if (entityRaw == 0UL) { entry = default; return false; }
            lock (_registrySync)
                return _entries.TryGetValue(entityRaw, out entry);
        }

        public void Register(ulong entityRaw, OwnedEntityKind kind, ulong parentPawnRaw = 0UL, bool provisional = false, bool hasBroadphase = false) =>
            _ = TryRegister(entityRaw, kind, parentPawnRaw, provisional, hasBroadphase);

        public bool TryRegister(ulong entityRaw, OwnedEntityKind kind, ulong parentPawnRaw = 0UL, bool provisional = false, bool hasBroadphase = false)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
            {
                if (IsProtectedHeroInActiveOrMatchingArchiveLocked(entityRaw))
                    return false;
                if (IsControllerKind(kind) &&
                    (IsExcludedFromControllerAdoptionLocked(entityRaw) ||
                     (_entries.TryGetValue(entityRaw, out var existing) && !IsControllerKind(existing.Kind)) ||
                     HasUnresolvedArchivedEntityLocked(entityRaw) ||
                     _protectedDescendants.Contains(entityRaw)))
                {
                    return false;
                }

                _entries[entityRaw] = new OwnedEntityEntry(
                    entityRaw,
                    kind,
                    parentPawnRaw,
                    provisional ? OwnedEntityLifecycleStage.Provisional : OwnedEntityLifecycleStage.Live,
                    hasBroadphase,
                    hasBroadphase ? GeometryCleanupStage.BroadphaseRegistered : GeometryCleanupStage.Allocated);
                PublishSnapshotLocked();
                return true;
            }
        }

        public bool TryRegisterLiveController(ulong entityRaw, OwnedEntityKind kind, ulong parentPawnRaw, ulong protectedHeroRaw = 0UL)
        {
            if (entityRaw == 0UL ||
                parentPawnRaw == 0UL ||
                entityRaw == parentPawnRaw ||
                !IsControllerKind(kind) ||
                (protectedHeroRaw != 0UL && entityRaw == protectedHeroRaw))
            {
                return false;
            }

            lock (_registrySync)
            {
                if (IsExcludedFromControllerAdoptionLocked(entityRaw) ||
                    (_entries.TryGetValue(entityRaw, out var existing) && !IsControllerKind(existing.Kind)) ||
                    HasUnresolvedArchivedEntityLocked(entityRaw) ||
                    _protectedDescendants.Contains(entityRaw))
                {
                    return false;
                }

                _entries[entityRaw] = new OwnedEntityEntry(
                    entityRaw,
                    kind,
                    parentPawnRaw,
                    OwnedEntityLifecycleStage.Live,
                    hasBroadphase: false,
                    GeometryCleanupStage.Allocated);
                PublishSnapshotLocked();
                return true;
            }
        }

        // R6-P1-01 & R19-P0-02: Preserves any existing live, cross-pawn, or non-controller owner without overwriting ParentPawnRaw or incompatible metadata.
        public bool TryRegisterExclusiveProvisionalController(ulong entityRaw, OwnedEntityKind kind, ulong ownerPawnRaw, ulong protectedHeroRaw = 0UL)
        {
            if (entityRaw == 0UL ||
                ownerPawnRaw == 0UL ||
                entityRaw == ownerPawnRaw ||
                !IsControllerKind(kind) ||
                (protectedHeroRaw != 0UL && entityRaw == protectedHeroRaw))
            {
                return false;
            }
            lock (_registrySync)
            {
                if (IsExcludedFromControllerAdoptionLocked(entityRaw) ||
                    HasUnresolvedArchivedEntityLocked(entityRaw) ||
                    _protectedDescendants.Contains(entityRaw))
                {
                    return false;
                }

                if (_entries.TryGetValue(entityRaw, out var existing) &&
                    (!IsControllerKind(existing.Kind) ||
                     !existing.Provisional ||
                     (existing.ParentPawnRaw != 0UL && existing.ParentPawnRaw != ownerPawnRaw)))
                {
                    return false;
                }

                _entries[entityRaw] = new OwnedEntityEntry(
                    entityRaw,
                    kind,
                    ownerPawnRaw,
                    OwnedEntityLifecycleStage.Provisional,
                    hasBroadphase: false,
                    GeometryCleanupStage.Allocated);
                PublishSnapshotLocked();
                return true;
            }
        }

        // R6-P0-01: When a strictly newer CreateSystems epoch reuses the exact heap (GamePtr, StoragePtr) pair,
        // retire ONLY that stale pointer-pair archive while keeping all other unretired sessions intact.
        public bool RetireArchivedPointerPair(IntPtr gamePtr, IntPtr storagePtr)
        {
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero) return false;
            lock (_registrySync)
            {
                bool removed = false;
                for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                {
                    if (_archivedSessions[i].GamePtr == gamePtr && _archivedSessions[i].StoragePtr == storagePtr)
                    {
                        _archivedSessions.RemoveAt(i);
                        removed = true;
                    }
                }
                if (removed)
                    PublishSnapshotLocked();
                return removed;
            }
        }

        // R8-P0-02: Retire matching archived session ONLY when every owned entity in that archive is confirmed absent from the live Frame.
        public bool RetireArchivedPointerPairIfAllAbsent(IntPtr gamePtr, IntPtr storagePtr, Func<ulong, bool> entityExists)
        {
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero || entityExists == null) return false;
            lock (_registrySync)
            {
                bool removed = false;
                for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr != gamePtr || arch.StoragePtr != storagePtr) continue;

                    bool anyAlive = false;
                    foreach (ulong raw in arch.DirectOwnedRaws)
                    {
                        if (entityExists(raw)) { anyAlive = true; break; }
                    }
                    if (!anyAlive)
                    {
                        _archivedSessions.RemoveAt(i);
                        removed = true;
                    }
                }
                if (removed)
                    PublishSnapshotLocked();
                return removed;
            }
        }

        // R9-P0-02 / R24-P0-03: Retire ONLY the specified migrated/confirmed-absent entity raws from matching (GamePtr, StoragePtr) archives,
        // optionally transferring retired OwnedPawnRaws / AncestryCapableRaws into RetainedAncestryRaws until complete descendant discovery finishes.
        public bool RetireSpecificArchivedEntities(IntPtr gamePtr, IntPtr storagePtr, IEnumerable<ulong> entityRaws, bool preserveAsRetainedAncestry = false)
        {
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero || entityRaws == null) return false;
            var toRemove = new HashSet<ulong>();
            foreach (ulong raw in entityRaws)
            {
                if (raw != 0UL) toRemove.Add(raw);
            }
            if (toRemove.Count == 0) return false;

            lock (_registrySync)
            {
                bool changed = false;
                for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr != gamePtr || arch.StoragePtr != storagePtr) continue;

                    bool hit = false;
                    foreach (ulong raw in toRemove)
                    {
                        if (arch.DirectOwnedRaws.Contains(raw) || arch.OwnedPawnRaws.Contains(raw) || arch.NonControllerRaws.Contains(raw) || arch.AncestryCapableRaws.Contains(raw) || arch.RetainedAncestryRaws.Contains(raw))
                        {
                            hit = true;
                            break;
                        }
                    }
                    if (!hit) continue;

                    var nextDirect = new HashSet<ulong>(arch.DirectOwnedRaws);
                    nextDirect.ExceptWith(toRemove);
                    var nextPawns = new HashSet<ulong>(arch.OwnedPawnRaws);
                    nextPawns.ExceptWith(toRemove);
                    var nextNonCtrl = new HashSet<ulong>(arch.NonControllerRaws);
                    nextNonCtrl.ExceptWith(toRemove);
                    var nextAncestry = new HashSet<ulong>(arch.AncestryCapableRaws);
                    nextAncestry.ExceptWith(toRemove);
                    var nextRetained = new HashSet<ulong>(arch.RetainedAncestryRaws);
                    if (preserveAsRetainedAncestry)
                    {
                        foreach (ulong raw in toRemove)
                        {
                            if (arch.OwnedPawnRaws.Contains(raw) || arch.AncestryCapableRaws.Contains(raw))
                                nextRetained.Add(raw);
                        }
                    }
                    else
                    {
                        nextRetained.ExceptWith(toRemove);
                    }

                    if (nextDirect.Count == 0 && nextPawns.Count == 0 && nextNonCtrl.Count == 0 && nextAncestry.Count == 0 && nextRetained.Count == 0)
                    {
                        RecordArchivedProtectedHeroesLocked(arch.GamePtr, arch.StoragePtr, arch.ProtectedHeroRaws);
                        _archivedSessions.RemoveAt(i);
                    }
                    else
                    {
                        _archivedSessions[i] = new ArchivedSessionOwnership(arch.GamePtr, arch.StoragePtr, nextDirect, nextPawns, nextNonCtrl, nextAncestry, nextRetained, arch.CopyProtectedHeroRaws());
                    }
                    changed = true;
                }
                if (changed)
                    PublishSnapshotLocked();
                return changed;
            }
        }

        // R23-P0-05B/C: Explicitly strip a verified local hero from matching retained ancestry as well as archives.
        public bool PurgeHeroFromAllAncestry(IntPtr gamePtr, IntPtr storagePtr, ulong heroRaw, bool includeActiveSession)
        {
            if (heroRaw == 0UL || gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero)
                return false;
            lock (_registrySync)
            {
                bool changed = false;
                if (includeActiveSession && gamePtr == _gamePtr && storagePtr == _storagePtr)
                {
                    if (_protectedHeroRaws.Add(heroRaw))
                        changed = true;
                    if (_pendingRetireAncestryRaws.Remove(heroRaw))
                        changed = true;
                    if (_protectedDescendants.Remove(heroRaw))
                        changed = true;
                    if (_entries.Remove(heroRaw))
                        changed = true;
                }
                for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr != gamePtr || arch.StoragePtr != storagePtr) continue;
                    if (arch.DirectOwnedRaws.Contains(heroRaw) ||
                        arch.OwnedPawnRaws.Contains(heroRaw) ||
                        arch.NonControllerRaws.Contains(heroRaw) ||
                        arch.AncestryCapableRaws.Contains(heroRaw) ||
                        arch.RetainedAncestryRaws.Contains(heroRaw) ||
                        !arch.IsProtectedHero(heroRaw))
                    {
                        var nextDirect = new HashSet<ulong>(arch.DirectOwnedRaws); nextDirect.Remove(heroRaw);
                        var nextPawns = new HashSet<ulong>(arch.OwnedPawnRaws); nextPawns.Remove(heroRaw);
                        var nextNonCtrl = new HashSet<ulong>(arch.NonControllerRaws); nextNonCtrl.Remove(heroRaw);
                        var nextAncestry = new HashSet<ulong>(arch.AncestryCapableRaws); nextAncestry.Remove(heroRaw);
                        var nextRetained = new HashSet<ulong>(arch.RetainedAncestryRaws); nextRetained.Remove(heroRaw);
                        var nextHeroes = arch.CopyProtectedHeroRaws(); nextHeroes.Add(heroRaw);
                        RecordArchivedProtectedHeroesLocked(arch.GamePtr, arch.StoragePtr, nextHeroes);
                        if (nextDirect.Count == 0 && nextPawns.Count == 0 && nextNonCtrl.Count == 0 && nextAncestry.Count == 0 && nextRetained.Count == 0)
                            _archivedSessions.RemoveAt(i);
                        else
                            _archivedSessions[i] = new ArchivedSessionOwnership(arch.GamePtr, arch.StoragePtr, nextDirect, nextPawns, nextNonCtrl, nextAncestry, nextRetained, nextHeroes);
                        changed = true;
                    }
                }
                // R38-P0-01: Record verified hero identities into durable pointer-scoped history even on fresh
                // pre-bind pointer pairs with zero prior owned entities or archived buckets, without altering IsEmpty.
                if (!_archivedProtectedHeroesBySession.TryGetValue((gamePtr, storagePtr), out var archHeroesSet))
                {
                    archHeroesSet = new HashSet<ulong>();
                    _archivedProtectedHeroesBySession[(gamePtr, storagePtr)] = archHeroesSet;
                }
                if (archHeroesSet.Add(heroRaw))
                    changed = true;
                if (changed)
                    PublishSnapshotLocked();
                return changed;
            }
        }

        public bool FlushRetainedAncestryAfterCompleteScan(IntPtr gamePtr, IntPtr storagePtr)
        {
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero) return false;
            lock (_registrySync)
            {
                bool changed = false;
                if (gamePtr == _gamePtr && storagePtr == _storagePtr && _pendingRetireAncestryRaws.Count > 0)
                {
                    _pendingRetireAncestryRaws.Clear();
                    changed = true;
                }
                for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr != gamePtr || arch.StoragePtr != storagePtr || arch.RetainedAncestryRaws.Count == 0)
                        continue;
                    if (arch.DirectOwnedRaws.Count == 0 && arch.OwnedPawnRaws.Count == 0 && arch.NonControllerRaws.Count == 0 && arch.AncestryCapableRaws.Count == 0)
                    {
                        RecordArchivedProtectedHeroesLocked(arch.GamePtr, arch.StoragePtr, arch.ProtectedHeroRaws);
                        _archivedSessions.RemoveAt(i);
                    }
                    else
                    {
                        _archivedSessions[i] = new ArchivedSessionOwnership(arch.GamePtr, arch.StoragePtr, arch.DirectOwnedRaws, arch.OwnedPawnRaws, arch.NonControllerRaws, arch.AncestryCapableRaws, null, arch.CopyProtectedHeroRaws());
                    }
                    changed = true;
                }
                if (changed)
                    PublishSnapshotLocked();
                return changed;
            }
        }

        // R9-P0-01 / R9-P0-02 / Sec 4.2: Retire ONLY individual archived entities where tryEntityExists(raw) returns false;
        // preserve every entry whose query returns true (exists) or null (threw/unknown, fail closed) and report anyQueryThrew.
        public bool HasArchivedEntitiesForSession(IntPtr gamePtr, IntPtr storagePtr)
        {
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero) return false;
            lock (_registrySync)
            {
                for (int i = 0; i < _archivedSessions.Count; i++)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr == gamePtr &&
                        arch.StoragePtr == storagePtr &&
                        (arch.DirectOwnedRaws.Count > 0 || arch.OwnedPawnRaws.Count > 0))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public bool RetireArchivedEntitiesConfirmedAbsent(IntPtr gamePtr, IntPtr storagePtr, Func<ulong, bool?> tryEntityExists) =>
            RetireArchivedEntitiesConfirmedAbsent(gamePtr, storagePtr, tryEntityExists, out _, retainConfirmedAbsentAncestry: true);

        public bool RetireArchivedEntitiesConfirmedAbsent(IntPtr gamePtr, IntPtr storagePtr, Func<ulong, bool?> tryEntityExists, out bool anyQueryThrew, bool retainConfirmedAbsentAncestry = true, bool recordObservedBoundSessionRetirements = false)
        {
            anyQueryThrew = false;
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero || tryEntityExists == null) return false;
            var probeCache = new Dictionary<ulong, bool?>();
            bool? Probe(ulong raw, ref bool threwFlag)
            {
                if (raw == 0UL) return false;
                if (!probeCache.TryGetValue(raw, out bool? res))
                {
                    res = tryEntityExists(raw);
                    probeCache[raw] = res;
                }
                if (!res.HasValue) threwFlag = true;
                return res;
            }

            lock (_registrySync)
            {
                bool trackBoundSurvivors = recordObservedBoundSessionRetirements && gamePtr == _gamePtr && storagePtr == _storagePtr;
                bool changed = false;
                for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr != gamePtr || arch.StoragePtr != storagePtr) continue;

                    HashSet<ulong> nextRetained = retainConfirmedAbsentAncestry && arch.RetainedAncestryRaws.Count > 0
                        ? new HashSet<ulong>(arch.RetainedAncestryRaws)
                        : null;

                    HashSet<ulong> nextDirect = null;
                    foreach (ulong raw in arch.DirectOwnedRaws)
                    {
                        if (Probe(raw, ref anyQueryThrew) == false)
                        {
                            nextDirect ??= new HashSet<ulong>(arch.DirectOwnedRaws);
                            nextDirect.Remove(raw);
                        }
                    }

                    HashSet<ulong> nextPawns = null;
                    foreach (ulong raw in arch.OwnedPawnRaws)
                    {
                        bool? ex = Probe(raw, ref anyQueryThrew);
                        if (ex == true && trackBoundSurvivors)
                        {
                            _observedLivingArchivedKinds[raw] = true;
                        }
                        else if (ex == false)
                        {
                            nextPawns ??= new HashSet<ulong>(arch.OwnedPawnRaws);
                            nextPawns.Remove(raw);
                            if (trackBoundSurvivors && _observedLivingArchivedKinds.Remove(raw))
                                _retiredPawnRaws.Add(raw);
                            if (retainConfirmedAbsentAncestry)
                            {
                                nextRetained ??= new HashSet<ulong>(arch.RetainedAncestryRaws);
                                nextRetained.Add(raw);
                            }
                        }
                    }

                    HashSet<ulong> nextNonCtrl = null;
                    foreach (ulong raw in arch.NonControllerRaws)
                    {
                        bool? ex = Probe(raw, ref anyQueryThrew);
                        if (ex == true && trackBoundSurvivors)
                        {
                            if (!_observedLivingArchivedKinds.ContainsKey(raw))
                                _observedLivingArchivedKinds[raw] = false;
                        }
                        else if (ex == false)
                        {
                            nextNonCtrl ??= new HashSet<ulong>(arch.NonControllerRaws);
                            nextNonCtrl.Remove(raw);
                            if (trackBoundSurvivors && _observedLivingArchivedKinds.TryGetValue(raw, out bool wasPawn))
                            {
                                _observedLivingArchivedKinds.Remove(raw);
                                if (wasPawn || arch.OwnedPawnRaws.Contains(raw))
                                    _retiredPawnRaws.Add(raw);
                                else
                                    _retiredNonControllerRaws.Add(raw);
                            }
                        }
                    }

                    HashSet<ulong> nextAncestry = null;
                    foreach (ulong raw in arch.AncestryCapableRaws)
                    {
                        if (Probe(raw, ref anyQueryThrew) == false)
                        {
                            nextAncestry ??= new HashSet<ulong>(arch.AncestryCapableRaws);
                            nextAncestry.Remove(raw);
                            if (retainConfirmedAbsentAncestry)
                            {
                                nextRetained ??= new HashSet<ulong>(arch.RetainedAncestryRaws);
                                nextRetained.Add(raw);
                            }
                        }
                    }

                    if (nextDirect == null && nextPawns == null && nextNonCtrl == null && nextAncestry == null) continue;

                    var finalDirect = nextDirect ?? arch.DirectOwnedRaws;
                    var finalPawns = nextPawns ?? arch.OwnedPawnRaws;
                    var finalNonCtrl = nextNonCtrl ?? arch.NonControllerRaws;
                    var finalAncestry = nextAncestry ?? arch.AncestryCapableRaws;
                    var finalRetained = nextRetained ?? arch.RetainedAncestryRaws;
                    if (finalDirect.Count == 0 && finalPawns.Count == 0 && finalNonCtrl.Count == 0 && finalAncestry.Count == 0 && finalRetained.Count == 0)
                    {
                        RecordArchivedProtectedHeroesLocked(arch.GamePtr, arch.StoragePtr, arch.ProtectedHeroRaws);
                        _archivedSessions.RemoveAt(i);
                    }
                    else
                    {
                        _archivedSessions[i] = new ArchivedSessionOwnership(arch.GamePtr, arch.StoragePtr, finalDirect, finalPawns, finalNonCtrl, finalAncestry, finalRetained, arch.CopyProtectedHeroRaws());
                    }
                    changed = true;
                }
                if (changed)
                    PublishSnapshotLocked();
                return changed;
            }
        }

        // R8-P0-02: Capture/restore active entries across zero-pointer CreateSystems with full CleanupStage preserved.
        public List<OwnedEntityEntry> ExportEntriesSnapshot()
        {
            lock (_registrySync)
                return new List<OwnedEntityEntry>(_entries.Values);
        }

        public void RestorePendingCleanupEntries(IEnumerable<OwnedEntityEntry> entries)
        {
            if (entries == null) return;
            lock (_registrySync)
            {
                bool changed = false;
                foreach (var e in entries)
                {
                    if (e.EntityRaw == 0UL || IsProtectedHeroInActiveOrMatchingArchiveLocked(e.EntityRaw)) continue;
                    if (IsControllerKind(e.Kind) && IsExcludedFromControllerAdoptionLocked(e.EntityRaw)) continue;
                    _entries[e.EntityRaw] = e.WithStage(OwnedEntityLifecycleStage.PendingCleanup);
                    changed = true;
                }
                if (changed)
                    PublishSnapshotLocked();
            }
        }

        public void SetCleanupStage(ulong entityRaw, GeometryCleanupStage stage)
        {
            if (entityRaw == 0UL) return;
            lock (_registrySync)
            {
                if (_entries.TryGetValue(entityRaw, out var e))
                {
                    _entries[entityRaw] = e.WithCleanupStage(stage);
                    PublishSnapshotLocked();
                }
            }
        }

        public void MarkBroadphaseRegistered(ulong entityRaw, bool registered = true) =>
            SetCleanupStage(entityRaw, registered ? GeometryCleanupStage.BroadphaseRegistered : GeometryCleanupStage.BroadphaseRemoved);

        public void MarkCorpse(ulong pawnRaw)
        {
            if (pawnRaw == 0UL) return;
            lock (_registrySync)
            {
                if (_entries.TryGetValue(pawnRaw, out var e) && e.Stage != OwnedEntityLifecycleStage.PendingCleanup)
                {
                    _entries[pawnRaw] = e.WithStage(OwnedEntityLifecycleStage.Corpse);
                    PublishSnapshotLocked();
                }
            }
        }

        public void PromotePawnGraph(ulong pawnRaw, ulong aiCtrlRaw, ulong interactCtrlRaw)
        {
            lock (_registrySync)
            {
                if (pawnRaw != 0UL && !IsProtectedHeroInActiveOrMatchingArchiveLocked(pawnRaw) && _entries.TryGetValue(pawnRaw, out var p))
                    _entries[pawnRaw] = p.WithStage(OwnedEntityLifecycleStage.Live);
                if (aiCtrlRaw != 0UL && aiCtrlRaw != pawnRaw &&
                    (!_entries.TryGetValue(aiCtrlRaw, out var exAi) || IsControllerKind(exAi.Kind)) &&
                    !IsExcludedFromControllerAdoptionLocked(aiCtrlRaw) &&
                    !HasUnresolvedArchivedEntityLocked(aiCtrlRaw) &&
                    !_protectedDescendants.Contains(aiCtrlRaw))
                {
                    _entries[aiCtrlRaw] = new OwnedEntityEntry(aiCtrlRaw, OwnedEntityKind.AiController, pawnRaw, OwnedEntityLifecycleStage.Live);
                }
                if (interactCtrlRaw != 0UL && interactCtrlRaw != pawnRaw && interactCtrlRaw != aiCtrlRaw &&
                    (!_entries.TryGetValue(interactCtrlRaw, out var exIc) || IsControllerKind(exIc.Kind)) &&
                    !IsExcludedFromControllerAdoptionLocked(interactCtrlRaw) &&
                    !HasUnresolvedArchivedEntityLocked(interactCtrlRaw) &&
                    !_protectedDescendants.Contains(interactCtrlRaw))
                {
                    _entries[interactCtrlRaw] = new OwnedEntityEntry(interactCtrlRaw, OwnedEntityKind.InteractionController, pawnRaw, OwnedEntityLifecycleStage.Live);
                }
                PublishSnapshotLocked();
            }
        }

        public void MarkPendingCleanup(ulong entityRaw)
        {
            if (entityRaw == 0UL) return;
            lock (_registrySync)
            {
                if (_entries.TryGetValue(entityRaw, out var e))
                {
                    _entries[entityRaw] = e.WithStage(OwnedEntityLifecycleStage.PendingCleanup);
                    PublishSnapshotLocked();
                }
            }
        }

        public void MarkAllPendingCleanup()
        {
            lock (_registrySync)
            {
                var keys = new List<ulong>(_entries.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    ulong k = keys[i];
                    _entries[k] = _entries[k].WithStage(OwnedEntityLifecycleStage.PendingCleanup);
                }
                PublishSnapshotLocked();
            }
        }

        public void ConfirmDestroyed(ulong entityRaw) => ConfirmDestroyedRetainingAncestry(entityRaw, retainAncestry: false);

        public void ConfirmDestroyedRetainingAncestry(ulong entityRaw, bool retainAncestry)
        {
            if (entityRaw == 0UL) return;
            lock (_registrySync)
            {
                if (_entries.TryGetValue(entityRaw, out var removedEntry) && _entries.Remove(entityRaw))
                {
                    if (removedEntry.Kind == OwnedEntityKind.NpcPawn)
                    {
                        _retiredPawnRaws.Add(entityRaw);
                        if (retainAncestry)
                            _pendingRetireAncestryRaws.Add(entityRaw);
                    }
                    else if (IsControllerKind(removedEntry.Kind))
                    {
                        _retiredAbsentControllerRaws.Add(entityRaw);
                    }
                    else
                    {
                        _retiredNonControllerRaws.Add(entityRaw);
                    }
                    PublishSnapshotLocked();
                }
            }
        }

        private bool IsExcludedFromControllerAdoptionLocked(ulong entityRaw) =>
            entityRaw != 0UL &&
            (_retiredAbsentControllerRaws.Contains(entityRaw) ||
             _retiredPawnRaws.Contains(entityRaw) ||
             _retiredNonControllerRaws.Contains(entityRaw) ||
             IsProtectedHeroInActiveOrMatchingArchiveLocked(entityRaw));

        public bool IsRetiredPawn(ulong pawnRaw)
        {
            if (pawnRaw == 0UL) return false;
            lock (_registrySync)
                return _retiredPawnRaws.Contains(pawnRaw);
        }

        public bool IsRetiredNonController(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
                return _retiredNonControllerRaws.Contains(entityRaw);
        }

        public void ProtectHeroIdentity(ulong heroRaw)
        {
            if (heroRaw == 0UL) return;
            lock (_registrySync)
            {
                if (_protectedHeroRaws.Add(heroRaw))
                    PublishSnapshotLocked();
            }
        }

        public bool IsProtectedHero(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
                return _protectedHeroRaws.Contains(entityRaw);
        }

        public bool IsExcludedFromControllerAdoption(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
                return IsExcludedFromControllerAdoptionLocked(entityRaw);
        }

        public HashSet<ulong> ExportRetiredNonControllers()
        {
            lock (_registrySync)
                return new HashSet<ulong>(_retiredNonControllerRaws);
        }

        public void ImportRetiredNonControllers(IEnumerable<ulong> entityRaws)
        {
            if (entityRaws == null) return;
            lock (_registrySync)
            {
                foreach (ulong raw in entityRaws)
                {
                    if (raw != 0UL)
                        _retiredNonControllerRaws.Add(raw);
                }
            }
        }

        public HashSet<ulong> ExportProtectedHeroes()
        {
            lock (_registrySync)
                return new HashSet<ulong>(_protectedHeroRaws);
        }

        public void ImportProtectedHeroes(IEnumerable<ulong> heroRaws)
        {
            if (heroRaws == null) return;
            lock (_registrySync)
            {
                bool changed = false;
                foreach (ulong raw in heroRaws)
                {
                    if (raw != 0UL && _protectedHeroRaws.Add(raw))
                        changed = true;
                }
                if (changed)
                    PublishSnapshotLocked();
            }
        }

        internal event Action<IntPtr, IntPtr, ulong> ProtectedHeroRetiredForSession;

        // R33-P1-01, R34-P1-01 & R35-P1-01: Retire a confirmed-absent historical protected hero identity from both the ACTIVE session
        // and matching-pointer archived sessions (while never touching activeHeroRaw or foreign pointer pairs), and notify listeners
        // (outside _registrySync) so Coordinator invalidates its session-scoped durable hero history.
        public bool RetireConfirmedAbsentProtectedHero(ulong entityRaw, ulong activeHeroRaw = 0UL)
        {
            if (entityRaw == 0UL || (activeHeroRaw != 0UL && entityRaw == activeHeroRaw))
                return false;
            bool changed;
            IntPtr retiredGamePtr;
            IntPtr retiredStoragePtr;
            lock (_registrySync)
            {
                retiredGamePtr = _gamePtr;
                retiredStoragePtr = _storagePtr;
                changed = _protectedHeroRaws.Remove(entityRaw);
                if (_gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
                {
                    if (_archivedProtectedHeroesBySession.TryGetValue((_gamePtr, _storagePtr), out var archHeroSet) &&
                        archHeroSet.Remove(entityRaw))
                    {
                        if (archHeroSet.Count == 0)
                            _archivedProtectedHeroesBySession.Remove((_gamePtr, _storagePtr));
                        changed = true;
                    }
                    for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                    {
                        var arch = _archivedSessions[i];
                        if (arch.GamePtr != _gamePtr || arch.StoragePtr != _storagePtr || !arch.IsProtectedHero(entityRaw))
                            continue;
                        var nextHeroes = arch.CopyProtectedHeroRaws();
                        nextHeroes.Remove(entityRaw);
                        if (arch.DirectOwnedRaws.Count == 0 &&
                            arch.OwnedPawnRaws.Count == 0 &&
                            arch.NonControllerRaws.Count == 0 &&
                            arch.AncestryCapableRaws.Count == 0 &&
                            arch.RetainedAncestryRaws.Count == 0 &&
                            nextHeroes.Count == 0)
                        {
                            _archivedSessions.RemoveAt(i);
                        }
                        else
                        {
                            _archivedSessions[i] = new ArchivedSessionOwnership(
                                arch.GamePtr,
                                arch.StoragePtr,
                                arch.DirectOwnedRaws,
                                arch.OwnedPawnRaws,
                                arch.NonControllerRaws,
                                arch.AncestryCapableRaws,
                                arch.RetainedAncestryRaws,
                                nextHeroes);
                        }
                        changed = true;
                    }
                }
                if (changed)
                    PublishSnapshotLocked();
            }
            if (changed && retiredGamePtr != IntPtr.Zero && retiredStoragePtr != IntPtr.Zero)
                ProtectedHeroRetiredForSession?.Invoke(retiredGamePtr, retiredStoragePtr, entityRaw);
            return changed;
        }

        private void RecordArchivedProtectedHeroesLocked(IntPtr gamePtr, IntPtr storagePtr, IEnumerable<ulong> heroes)
        {
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero || heroes == null)
                return;
            HashSet<ulong> target = null;
            foreach (ulong heroRaw in heroes)
            {
                if (heroRaw == 0UL) continue;
                if (target == null && !_archivedProtectedHeroesBySession.TryGetValue((gamePtr, storagePtr), out target))
                {
                    target = new HashSet<ulong>();
                    _archivedProtectedHeroesBySession[(gamePtr, storagePtr)] = target;
                }
                target.Add(heroRaw);
            }
        }

        private bool IsProtectedHeroInActiveOrMatchingArchiveLocked(ulong entityRaw)
        {
            if (entityRaw == 0UL)
                return false;
            if (_protectedHeroRaws.Contains(entityRaw))
                return true;
            if (_gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
            {
                if (_archivedProtectedHeroesBySession.TryGetValue((_gamePtr, _storagePtr), out var archHeroSet) &&
                    archHeroSet.Contains(entityRaw))
                {
                    return true;
                }
                for (int i = 0; i < _archivedSessions.Count; i++)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr == _gamePtr && arch.StoragePtr == _storagePtr && arch.IsProtectedHero(entityRaw))
                        return true;
                }
            }
            return false;
        }

        public bool IsProtectedHeroInActiveOrMatchingArchive(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            lock (_registrySync)
                return IsProtectedHeroInActiveOrMatchingArchiveLocked(entityRaw);
        }

        public HashSet<ulong> ExportProtectedHeroesForActiveOrMatchingArchive()
        {
            lock (_registrySync)
            {
                var merged = new HashSet<ulong>(_protectedHeroRaws);
                if (_gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
                {
                    if (_archivedProtectedHeroesBySession.TryGetValue((_gamePtr, _storagePtr), out var archHeroSet) &&
                        archHeroSet.Count > 0)
                    {
                        merged.UnionWith(archHeroSet);
                    }
                    for (int i = 0; i < _archivedSessions.Count; i++)
                    {
                        var arch = _archivedSessions[i];
                        if (arch.GamePtr == _gamePtr && arch.StoragePtr == _storagePtr && arch.ProtectedHeroRaws.Count > 0)
                            merged.UnionWith(arch.ProtectedHeroRaws);
                    }
                }
                return merged;
            }
        }

        // R34-P0-01 & R36-P1-01: Preserve unconverted archive-only living observations AND their pawn/non-controller classification across repeated matching resets.
        public bool HasObservedLivingArchivedNonControllers()
        {
            lock (_registrySync)
                return _observedLivingArchivedKinds.Count > 0;
        }

        public Dictionary<ulong, bool> ExportObservedLivingArchivedKinds()
        {
            lock (_registrySync)
                return new Dictionary<ulong, bool>(_observedLivingArchivedKinds);
        }

        public void ImportObservedLivingArchivedKinds(IReadOnlyDictionary<ulong, bool> observedKinds)
        {
            if (observedKinds == null) return;
            lock (_registrySync)
            {
                foreach (var kv in observedKinds)
                {
                    if (kv.Key == 0UL) continue;
                    if (_observedLivingArchivedKinds.TryGetValue(kv.Key, out bool existingPawn))
                        _observedLivingArchivedKinds[kv.Key] = existingPawn || kv.Value;
                    else
                        _observedLivingArchivedKinds[kv.Key] = kv.Value;
                }
            }
        }

        public bool HasArchivedPawn(IntPtr gamePtr, IntPtr storagePtr, ulong entityRaw)
        {
            if (entityRaw == 0UL || gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero)
                return false;
            lock (_registrySync)
            {
                for (int i = 0; i < _archivedSessions.Count; i++)
                {
                    var arch = _archivedSessions[i];
                    if (arch.GamePtr == gamePtr && arch.StoragePtr == storagePtr && arch.OwnedPawnRaws.Contains(entityRaw))
                        return true;
                }
                return false;
            }
        }

        public HashSet<ulong> ExportRetiredPawns()
        {
            lock (_registrySync)
                return new HashSet<ulong>(_retiredPawnRaws);
        }

        public void ImportRetiredPawns(IEnumerable<ulong> pawnRaws)
        {
            if (pawnRaws == null) return;
            lock (_registrySync)
            {
                foreach (ulong raw in pawnRaws)
                {
                    if (raw != 0UL)
                        _retiredPawnRaws.Add(raw);
                }
            }
        }

        public void RecordRetiredAbsentController(ulong controllerRaw)
        {
            if (controllerRaw == 0UL) return;
            lock (_registrySync)
                _retiredAbsentControllerRaws.Add(controllerRaw);
        }

        public bool IsRetiredAbsentController(ulong controllerRaw)
        {
            if (controllerRaw == 0UL) return false;
            lock (_registrySync)
                return _retiredAbsentControllerRaws.Contains(controllerRaw);
        }

        public HashSet<ulong> ExportRetiredAbsentControllers()
        {
            lock (_registrySync)
                return new HashSet<ulong>(_retiredAbsentControllerRaws);
        }

        public void ImportRetiredAbsentControllers(IEnumerable<ulong> controllerRaws)
        {
            if (controllerRaws == null) return;
            lock (_registrySync)
            {
                foreach (ulong raw in controllerRaws)
                {
                    if (raw != 0UL)
                        _retiredAbsentControllerRaws.Add(raw);
                }
            }
        }

        public bool RetireConfirmedAbsentController(ulong controllerRaw)
        {
            if (controllerRaw == 0UL) return false;
            lock (_registrySync)
            {
                // R30-P0-02: Never record a controller tombstone or alter non-controller entries when candRaw is actively registered as NpcPawn/StaticGeometry or is a protected descendant/hero.
                if ((_entries.TryGetValue(controllerRaw, out var existing) && !IsControllerKind(existing.Kind)) ||
                    _protectedDescendants.Contains(controllerRaw) ||
                    IsProtectedHeroInActiveOrMatchingArchiveLocked(controllerRaw))
                {
                    return false;
                }

                _retiredAbsentControllerRaws.Add(controllerRaw);
                bool changed = false;
                if (existing.EntityRaw != 0UL && IsControllerKind(existing.Kind))
                {
                    if (_entries.Remove(controllerRaw))
                        changed = true;
                }

                if (_gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero)
                {
                    for (int i = _archivedSessions.Count - 1; i >= 0; i--)
                    {
                        var arch = _archivedSessions[i];
                        if (arch.GamePtr != _gamePtr || arch.StoragePtr != _storagePtr) continue;

                        if (arch.OwnedPawnRaws.Contains(controllerRaw) || arch.NonControllerRaws.Contains(controllerRaw))
                            continue;

                        if (arch.DirectOwnedRaws.Contains(controllerRaw))
                        {
                            var nextDirect = new HashSet<ulong>(arch.DirectOwnedRaws);
                            nextDirect.Remove(controllerRaw);
                            if (nextDirect.Count == 0 && arch.OwnedPawnRaws.Count == 0 && arch.NonControllerRaws.Count == 0 && arch.AncestryCapableRaws.Count == 0 && arch.RetainedAncestryRaws.Count == 0)
                            {
                                RecordArchivedProtectedHeroesLocked(arch.GamePtr, arch.StoragePtr, arch.ProtectedHeroRaws);
                                _archivedSessions.RemoveAt(i);
                            }
                            else
                            {
                                _archivedSessions[i] = new ArchivedSessionOwnership(arch.GamePtr, arch.StoragePtr, nextDirect, arch.OwnedPawnRaws, arch.NonControllerRaws, arch.AncestryCapableRaws, arch.RetainedAncestryRaws, arch.CopyProtectedHeroRaws());
                            }
                            changed = true;
                        }
                    }
                }

                if (changed)
                    PublishSnapshotLocked();
                return changed;
            }
        }

        // R18-P0-02, R19-P0-01 & R19-P0-02: Validate controller identity & existence before PromotePawnGraph can publish/export dangling or contradictory IDs.
        public static bool TryValidateProvisionalControllerExistence(
            ulong controllerRaw,
            bool ownedExclusively,
            ulong parentPawnRaw,
            Func<ulong, bool?> probeExists,
            RoomOwnershipRegistry reg,
            out ulong commitRaw,
            out bool confirmedPresent,
            ulong protectedHeroRaw = 0UL)
        {
            if (controllerRaw == 0UL ||
                controllerRaw == parentPawnRaw ||
                (protectedHeroRaw != 0UL && controllerRaw == protectedHeroRaw) ||
                probeExists == null)
            {
                commitRaw = 0UL;
                confirmedPresent = false;
                return true;
            }

            if (reg != null &&
                ((reg.TryGet(controllerRaw, out var existingEntry) && !IsControllerKind(existingEntry.Kind)) ||
                 reg.HasArchivedNonController(controllerRaw) ||
                 reg.IsProtectedDescendant(controllerRaw) ||
                 reg.IsExcludedFromControllerAdoption(controllerRaw)))
            {
                commitRaw = 0UL;
                confirmedPresent = false;
                return true;
            }

            bool? exists = probeExists(controllerRaw);
            if (!exists.HasValue)
            {
                commitRaw = 0UL;
                confirmedPresent = false;
                return false;
            }

            if (!exists.Value)
            {
                commitRaw = 0UL;
                confirmedPresent = false;
                reg?.RetireConfirmedAbsentController(controllerRaw);
                return true;
            }

            confirmedPresent = true;
            // R21-P0-01: Never keep exclusive provisional ownership over an entity with an unresolved matching archive obligation.
            commitRaw = (ownedExclusively && (reg == null || !reg.HasUnresolvedArchivedEntity(controllerRaw)))
                ? controllerRaw
                : 0UL;
            return true;
        }

        public IEnumerable<OwnedEntityEntry> SnapshotEntries()
        {
            lock (_registrySync) { return new List<OwnedEntityEntry>(_entries.Values); }
        }

        public List<OwnedEntityEntry> GetCorpseEntries()
        {
            var list = new List<OwnedEntityEntry>();
            lock (_registrySync)
            {
                foreach (var kv in _entries)
                {
                    if (kv.Value.Kind == OwnedEntityKind.NpcPawn && kv.Value.Stage == OwnedEntityLifecycleStage.Corpse)
                        list.Add(kv.Value);
                }
            }
            return list;
        }

        // Authoritative destruction order: InteractionController -> AiController -> NpcPawn -> StaticGeometry.
        public List<OwnedEntityEntry> GetOrderedCleanupEntries(bool includeOrphanProvisional = true)
        {
            var list = new List<OwnedEntityEntry>();
            lock (_registrySync)
            {
                foreach (var kv in _entries)
                {
                    if (kv.Value.PendingCleanup || (includeOrphanProvisional && kv.Value.Provisional))
                        list.Add(kv.Value);
                }
            }
            list.Sort((a, b) => Priority(a.Kind).CompareTo(Priority(b.Kind)));
            return list;

            static int Priority(OwnedEntityKind k) => k switch
            {
                OwnedEntityKind.InteractionController => 0,
                OwnedEntityKind.AiController => 1,
                OwnedEntityKind.NpcPawn => 2,
                _ => 3,
            };
        }

        public (int LivingPawns, int CorpsePawns, int StaticBoxes, int PendingCleanup) GetCounts()
        {
            int living = 0, corpse = 0, boxes = 0, pending = 0;
            lock (_registrySync)
            {
                foreach (var kv in _entries)
                {
                    var e = kv.Value;
                    if (e.PendingCleanup)
                    {
                        pending++;
                        continue;
                    }
                    if (e.Kind == OwnedEntityKind.NpcPawn)
                    {
                        if (e.Stage == OwnedEntityLifecycleStage.Corpse) corpse++;
                        else if (e.Stage == OwnedEntityLifecycleStage.Live || e.Stage == OwnedEntityLifecycleStage.Provisional) living++;
                    }
                    else if (e.Kind == OwnedEntityKind.StaticGeometry)
                    {
                        boxes++;
                    }
                }
            }
            return (living, corpse, boxes, pending);
        }

        public SaveOwnershipSnapshot BuildImmutableSaveSnapshot()
        {
            lock (_registrySync) { return _publishedSnapshot; }
        }

        private void PublishSnapshotLocked()
        {
            IReadOnlyList<ArchivedSessionOwnership> archived = _archivedSessions.Count == 0
                ? Array.Empty<ArchivedSessionOwnership>()
                : _archivedSessions.ToArray();

            (IntPtr GamePtr, IntPtr StoragePtr, HashSet<ulong> Heroes)[] archivedHeroesSnap = _archivedProtectedHeroesBySession.Count == 0
                ? Array.Empty<(IntPtr, IntPtr, HashSet<ulong>)>()
                : BuildArchivedProtectedHeroesSnapshotLocked();

            if (_gamePtr == IntPtr.Zero || _storagePtr == IntPtr.Zero || (_entries.Count == 0 && _protectedDescendants.Count == 0 && _pendingRetireAncestryRaws.Count == 0))
            {
                bool includeActiveHeroes = _gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero && _protectedHeroRaws.Count > 0;
                _publishedSnapshot = (archived.Count == 0 && !includeActiveHeroes && archivedHeroesSnap.Length == 0)
                    ? SaveOwnershipSnapshot.Empty
                    : new SaveOwnershipSnapshot(
                        _gamePtr,
                        _storagePtr,
                        _sessionGen,
                        new HashSet<ulong>(),
                        new HashSet<ulong>(),
                        archived,
                        null,
                        _gamePtr != IntPtr.Zero && _storagePtr != IntPtr.Zero ? new HashSet<ulong>(_protectedHeroRaws) : null,
                        archivedHeroesSnap);
                return;
            }

            var direct = new HashSet<ulong>();
            var pawns = new HashSet<ulong>();
            var ancestry = new HashSet<ulong>();
            foreach (var kv in _entries)
            {
                direct.Add(kv.Key);
                if (kv.Value.Kind == OwnedEntityKind.NpcPawn)
                {
                    pawns.Add(kv.Key);
                    ancestry.Add(kv.Key);
                }
            }
            foreach (ulong descRaw in _protectedDescendants)
            {
                direct.Add(descRaw);
                ancestry.Add(descRaw);
            }
            foreach (ulong retRaw in _pendingRetireAncestryRaws)
                ancestry.Add(retRaw);
            _publishedSnapshot = new SaveOwnershipSnapshot(_gamePtr, _storagePtr, _sessionGen, direct, pawns, archived, ancestry, new HashSet<ulong>(_protectedHeroRaws), archivedHeroesSnap);
        }

        private (IntPtr GamePtr, IntPtr StoragePtr, HashSet<ulong> Heroes)[] BuildArchivedProtectedHeroesSnapshotLocked()
        {
            var list = new List<(IntPtr, IntPtr, HashSet<ulong>)>(_archivedProtectedHeroesBySession.Count);
            foreach (var kv in _archivedProtectedHeroesBySession)
            {
                if (kv.Value.Count > 0)
                    list.Add((kv.Key.GamePtr, kv.Key.StoragePtr, new HashSet<ulong>(kv.Value)));
            }
            return list.Count == 0 ? Array.Empty<(IntPtr, IntPtr, HashSet<ulong>)>() : list.ToArray();
        }
    }

    internal static class NavAdmissionPolicy
    {
        public const double MaxFinalHorizDriftMeters = 1.75;
        public const double MaxFinalVertDriftMeters = 1.25;

        public static bool ValidateFinalSpawnPlacement(
            double dockX, double dockY, double dockZ,
            double navX, double navY, double navZ,
            bool scopeValidAndMatchesRoom,
            bool navValidAtFinalPos,
            out string rejectReason)
        {
            if (!scopeValidAndMatchesRoom)
            {
                rejectReason = "chunk-scope-mismatch-or-invalid";
                return false;
            }
            if (!navValidAtFinalPos)
            {
                rejectReason = "no-active-navmesh-at-final-pos";
                return false;
            }
            double dx = navX - dockX;
            double dy = navY - dockY;
            double dz = navZ - dockZ;
            double horizSq = dx * dx + dz * dz;
            if (horizSq > MaxFinalHorizDriftMeters * MaxFinalHorizDriftMeters || Math.Abs(dy) > MaxFinalVertDriftMeters)
            {
                rejectReason = string.Create(CultureInfo.InvariantCulture,
                    $"final-nav-drift-too-large(dXZ={Math.Sqrt(horizSq):0.00}m,dY={dy:0.00}m)");
                return false;
            }

            rejectReason = null;
            return true;
        }

        // Strict complete-entity-graph NavData admission (prevents both SearchPath & UpdateTargetMem watchdogs).
        public static bool EvaluateNavigationGraph(
            bool indicesValid,
            bool pawnIsNavConsumer,
            bool pawnHasValidNav,
            bool hasController,
            bool controllerIsNavConsumer,
            bool controllerHasValidNav,
            out string rejectReason)
        {
            if (!indicesValid)
            {
                rejectReason = "nav-component-indices-unavailable";
                return false;
            }
            if (pawnIsNavConsumer && !pawnHasValidNav)
            {
                rejectReason = "pawn-missing-valid-navdata";
                return false;
            }
            if (hasController && controllerIsNavConsumer && !controllerHasValidNav)
            {
                rejectReason = "controller-missing-valid-navdata";
                return false;
            }

            rejectReason = null;
            return true;
        }
    }

    internal readonly struct ElevatorStepEvent
    {
        public ElevatorPhase Phase { get; }
        public float NormalizedHeight01 { get; }
        public bool SpawnDue { get; }
        public uint WwiseCueId { get; }

        public ElevatorStepEvent(ElevatorPhase phase, float normalizedHeight01, bool spawnDue, uint wwiseCueId)
        {
            Phase = phase;
            NormalizedHeight01 = normalizedHeight01;
            SpawnDue = spawnDue;
            WwiseCueId = wwiseCueId;
        }
    }

    internal sealed class TestRoomConfig
    {
        public bool Enabled { get; set; } = true;
        public string HostChunkId { get; set; } = TestRoomCatalog.DefaultHostChunkId;
        public string DefaultPresetId { get; set; } = "dummy_unarmed";
        public int MaxActiveSpawns { get; set; } = 6;
        public float TimedWaveIntervalSeconds { get; set; } = 10f;
        public bool EnableHud { get; set; } = true;
        public bool EnableAudio { get; set; } = true;
        public bool EnableExperimentalSlowMo { get; set; } = false;
        public bool EmergencyExitEnabled { get; set; } = true;
        public bool AllowSurvivalSession { get; set; } = false;
        public bool BuildGuardStrict { get; set; } = false;
        public int SanitizedFieldCount { get; set; }

        public TestRoomConfig Clone() => new()
        {
            Enabled = Enabled,
            HostChunkId = HostChunkId,
            DefaultPresetId = DefaultPresetId,
            MaxActiveSpawns = MaxActiveSpawns,
            TimedWaveIntervalSeconds = TimedWaveIntervalSeconds,
            EnableHud = EnableHud,
            EnableAudio = EnableAudio,
            EnableExperimentalSlowMo = EnableExperimentalSlowMo,
            EmergencyExitEnabled = EmergencyExitEnabled,
            AllowSurvivalSession = AllowSurvivalSession,
            BuildGuardStrict = BuildGuardStrict,
            SanitizedFieldCount = SanitizedFieldCount,
        };
    }

    internal sealed class PressurePlateStateMachine
    {
        private readonly Dictionary<int, bool> _wasInside = new();
        private readonly Dictionary<int, bool> _requiresExit = new();
        private readonly Dictionary<int, float> _cooldownEndTime = new();
        private readonly Dictionary<int, float> _enterStartTime = new();

        public const float ExitHysteresisMeters = 0.25f;
        public const float DefaultCooldownSec = 0.85f;
        public const float ReturnHoldRequiredSec = 0.45f;
        public const float VerticalHalfBandMeters = 0.85f;

        public void ResetAll()
        {
            _wasInside.Clear();
            _requiresExit.Clear();
            _cooldownEndTime.Clear();
            _enterStartTime.Clear();
        }

        public void ReleasePressOnly()
        {
            var keys = new List<int>(_wasInside.Keys);
            for (int i = 0; i < keys.Count; i++)
                _wasInside[keys[i]] = false;
            _enterStartTime.Clear();
        }

        public bool IsVisuallyDepressed(int plateIndex) =>
            _wasInside.TryGetValue(plateIndex, out bool inside) && inside;

        public float GetCooldownRemaining(int plateIndex, float simTimeSec)
        {
            if (!_cooldownEndTime.TryGetValue(plateIndex, out float until))
                return 0f;
            float rem = until - simTimeSec;
            return rem > 0f ? rem : 0f;
        }

        public bool EvaluatePlate(
            int plateIndex,
            PressurePlateSpec spec,
            float relHeroX,
            float relHeroY,
            float relHeroZ,
            bool isHeroGrounded,
            bool suppressAll,
            float simTimeSec)
        {
            if (suppressAll)
            {
                _wasInside[plateIndex] = false;
                _enterStartTime.Remove(plateIndex);
                return false;
            }

            float dx = MathF.Abs(relHeroX - spec.Dx);
            float dy = MathF.Abs(relHeroY - spec.Dy);
            float dz = MathF.Abs(relHeroZ - spec.Dz);

            bool strictlyInside = isHeroGrounded
                && dx <= spec.HalfX
                && dz <= spec.HalfZ
                && dy <= VerticalHalfBandMeters;

            bool withinHysteresis = dx <= spec.HalfX + ExitHysteresisMeters
                && dz <= spec.HalfZ + ExitHysteresisMeters
                && dy <= VerticalHalfBandMeters + 0.35f;

            _wasInside.TryGetValue(plateIndex, out bool prevInside);
            _requiresExit.TryGetValue(plateIndex, out bool mustExit);

            if (!withinHysteresis)
            {
                mustExit = false;
                _requiresExit[plateIndex] = false;
            }

            _wasInside[plateIndex] = strictlyInside;

            if (!strictlyInside)
            {
                _enterStartTime.Remove(plateIndex);
                return false;
            }

            if (mustExit)
                return false;

            if (simTimeSec < (_cooldownEndTime.TryGetValue(plateIndex, out float until) ? until : 0f))
                return false;

            float requiredHold = spec.Action == PressurePlateAction.ReturnToOrigin ? ReturnHoldRequiredSec : 0f;
            if (requiredHold > 0f)
            {
                if (!_enterStartTime.TryGetValue(plateIndex, out float startT))
                {
                    _enterStartTime[plateIndex] = simTimeSec;
                    return false;
                }
                if (simTimeSec - startT < requiredHold)
                    return false;
            }
            else if (prevInside)
            {
                return false;
            }

            _requiresExit[plateIndex] = true;
            _enterStartTime.Remove(plateIndex);
            _cooldownEndTime[plateIndex] = simTimeSec + DefaultCooldownSec;
            return true;
        }
    }

    internal sealed class ElevatorStateMachine
    {
        public const float PreparingDurationSec = 0.30f;
        public const float DeliveringDurationSec = 1.65f;
        public const float DockingDurationSec = 0.20f;
        public const float CooldownDurationSec = 0.70f;

        public ElevatorPhase Phase { get; private set; } = ElevatorPhase.Idle;
        public float ElapsedInPhaseSec { get; private set; }
        public float NormalizedHeight01 { get; private set; } = 1.0f;
        public string PendingPresetId { get; private set; } = "";
        public int CompletedDeliveries { get; private set; }

        public bool IsBusy => Phase != ElevatorPhase.Idle;

        public void Reset(out bool requiresStopAudio)
        {
            requiresStopAudio = Phase is ElevatorPhase.Preparing or ElevatorPhase.Delivering;
            Phase = ElevatorPhase.Idle;
            ElapsedInPhaseSec = 0f;
            NormalizedHeight01 = 1.0f;
            PendingPresetId = "";
        }

        public void Reset() => Reset(out _);

        public bool TryStartDelivery(string presetId, out uint startCueId)
        {
            if (Phase != ElevatorPhase.Idle || string.IsNullOrWhiteSpace(presetId))
            {
                startCueId = 0u;
                return false;
            }

            Phase = ElevatorPhase.Preparing;
            ElapsedInPhaseSec = 0f;
            NormalizedHeight01 = 1.0f;
            PendingPresetId = presetId;
            startCueId = TestRoomCatalog.WwiseElevatorStartEventId;
            return true;
        }

        public ElevatorStepEvent Step(float dtSec)
        {
            if (dtSec < 0f || !float.IsFinite(dtSec))
                dtSec = 0f;

            if (Phase == ElevatorPhase.Idle)
            {
                NormalizedHeight01 = 1.0f;
                return new ElevatorStepEvent(Phase, NormalizedHeight01, false, 0u);
            }

            ElapsedInPhaseSec += dtSec;
            uint cue = 0u;
            bool spawnDue = false;

            switch (Phase)
            {
                case ElevatorPhase.Preparing:
                    NormalizedHeight01 = 1.0f;
                    if (ElapsedInPhaseSec >= PreparingDurationSec)
                    {
                        Phase = ElevatorPhase.Delivering;
                        ElapsedInPhaseSec = 0f;
                        cue = TestRoomCatalog.WwiseElevatorMoveEventId;
                    }
                    break;

                case ElevatorPhase.Delivering:
                {
                    float t = Math.Clamp(ElapsedInPhaseSec / DeliveringDurationSec, 0f, 1f);
                    float smooth = t * t * (3f - 2f * t);
                    NormalizedHeight01 = 1f - smooth;
                    if (ElapsedInPhaseSec >= DeliveringDurationSec)
                    {
                        Phase = ElevatorPhase.Docking;
                        ElapsedInPhaseSec = 0f;
                        NormalizedHeight01 = 0f;
                        spawnDue = true;
                        CompletedDeliveries++;
                        cue = TestRoomCatalog.WwiseElevatorStopEventId;
                    }
                    break;
                }

                case ElevatorPhase.Docking:
                    NormalizedHeight01 = 0f;
                    if (ElapsedInPhaseSec >= DockingDurationSec)
                    {
                        Phase = ElevatorPhase.Cooldown;
                        ElapsedInPhaseSec = 0f;
                        cue = TestRoomCatalog.WwiseCruciblePoolActivateId;
                    }
                    break;

                case ElevatorPhase.Cooldown:
                {
                    float t = Math.Clamp(ElapsedInPhaseSec / CooldownDurationSec, 0f, 1f);
                    NormalizedHeight01 = t * t * (3f - 2f * t);
                    if (ElapsedInPhaseSec >= CooldownDurationSec)
                    {
                        Phase = ElevatorPhase.Idle;
                        ElapsedInPhaseSec = 0f;
                        NormalizedHeight01 = 1.0f;
                        PendingPresetId = "";
                    }
                    break;
                }
            }

            return new ElevatorStepEvent(Phase, NormalizedHeight01, spawnDue, cue);
        }
    }

    internal sealed class WaveSchedulerPolicy
    {
        public WaveMode Mode { get; private set; } = WaveMode.Manual;
        public float TimeSinceLastWaveSec { get; private set; }
        public float QuietLockoutRemainingSec { get; private set; }

        public void Reset()
        {
            Mode = WaveMode.Manual;
            TimeSinceLastWaveSec = 0f;
            QuietLockoutRemainingSec = 0f;
        }

        // R2-P1-06: Explicit Clear precedence prevents immediate auto-refill/timed delivery on the same or immediate ticks.
        public void NotifyClearAndPause(float quietSec = 3.0f)
        {
            TimeSinceLastWaveSec = 0f;
            QuietLockoutRemainingSec = MathF.Max(QuietLockoutRemainingSec, quietSec);
        }

        public WaveMode CycleMode()
        {
            Mode = Mode switch
            {
                WaveMode.Manual => WaveMode.AutoRefillOnEmpty,
                WaveMode.AutoRefillOnEmpty => WaveMode.TimedWave,
                _ => WaveMode.Manual,
            };
            TimeSinceLastWaveSec = 0f;
            QuietLockoutRemainingSec = 0f;
            return Mode;
        }

        public bool ShouldTriggerAutoSpawn(
            float dtSec,
            float timedIntervalSec,
            int activeLivingSpawns,
            int maxActiveSpawns,
            bool elevatorBusy,
            bool cleanupPending = false)
        {
            if (dtSec > 0f && float.IsFinite(dtSec))
            {
                if (QuietLockoutRemainingSec > 0f)
                {
                    QuietLockoutRemainingSec = MathF.Max(0f, QuietLockoutRemainingSec - dtSec);
                    return false;
                }
                if (!cleanupPending)
                    TimeSinceLastWaveSec += dtSec;
            }

            if (cleanupPending || QuietLockoutRemainingSec > 0f || elevatorBusy || activeLivingSpawns >= maxActiveSpawns)
                return false;

            switch (Mode)
            {
                case WaveMode.AutoRefillOnEmpty:
                    if (activeLivingSpawns == 0 && TimeSinceLastWaveSec >= 1.25f)
                    {
                        TimeSinceLastWaveSec = 0f;
                        return true;
                    }
                    return false;

                case WaveMode.TimedWave:
                    if (TimeSinceLastWaveSec >= Math.Max(3.0f, timedIntervalSec))
                    {
                        TimeSinceLastWaveSec = 0f;
                        return true;
                    }
                    return false;

                default:
                    return false;
            }
        }
    }

    internal sealed class CliffRecoveryPolicy
    {
        public const int MaxConsecutiveFailures = 4;
        public const int MaxConsecutiveAttempts = 5;
        public const float RetryCooldownSec = 0.75f;

        private bool _hasAnchor;
        private float _anchorX;
        private float _anchorY;
        private float _anchorZ;
        private int _consecutiveTriggerCount;
        private int _consecutiveFailures;
        private float _nextAllowedAttemptSec;

        public bool HasSafeAnchor => _hasAnchor;
        public (float X, float Y, float Z) SafeAnchor => (_anchorX, _anchorY, _anchorZ);
        public int RecoveryCount { get; private set; }
        public int FailedAttemptCount => _consecutiveFailures;
        public bool Exhausted { get; private set; }

        public void Reset(float fallbackX, float fallbackY, float fallbackZ)
        {
            _hasAnchor = true;
            _anchorX = fallbackX;
            _anchorY = fallbackY;
            _anchorZ = fallbackZ;
            _consecutiveTriggerCount = 0;
            _consecutiveFailures = 0;
            _nextAllowedAttemptSec = 0f;
            RecoveryCount = 0;
            Exhausted = false;
        }

        public void ObserveHeroPosition(
            float worldX,
            float worldY,
            float worldZ,
            float anchorWorldX,
            float anchorWorldY,
            float anchorWorldZ,
            CliffRecoverySpec spec,
            bool isGrounded,
            float groundNormalY)
        {
            if (!float.IsFinite(worldX) || !float.IsFinite(worldY) || !float.IsFinite(worldZ))
                return;

            float relX = worldX - anchorWorldX;
            float relY = worldY - anchorWorldY;
            float relZ = worldZ - anchorWorldZ;

            bool onBridgeDeck = relX >= spec.BridgeMinDx && relX <= spec.BridgeMaxDx
                && relZ >= spec.BridgeMinDz && relZ <= spec.BridgeMaxDz;

            if (isGrounded && groundNormalY >= 0.82f && !onBridgeDeck && relY >= -0.35f)
            {
                _hasAnchor = true;
                _anchorX = worldX;
                _anchorY = worldY;
                _anchorZ = worldZ;
                _consecutiveTriggerCount = 0;
                _consecutiveFailures = 0;
                _nextAllowedAttemptSec = 0f;
                Exhausted = false;
            }
        }

        public bool ShouldRecover(
            float worldX,
            float worldY,
            float worldZ,
            float anchorWorldX,
            float anchorWorldY,
            float anchorWorldZ,
            CliffRecoverySpec spec,
            out float targetX,
            out float targetY,
            out float targetZ) =>
            ShouldRecover(worldX, worldY, worldZ, anchorWorldX, anchorWorldY, anchorWorldZ, spec, -1f, out targetX, out targetY, out targetZ);

        public bool ShouldRecover(
            float worldX,
            float worldY,
            float worldZ,
            float anchorWorldX,
            float anchorWorldY,
            float anchorWorldZ,
            CliffRecoverySpec spec,
            float nowSec,
            out float targetX,
            out float targetY,
            out float targetZ)
        {
            float relX = worldX - anchorWorldX;
            float relY = worldY - anchorWorldY;
            float relZ = worldZ - anchorWorldZ;

            // Transformed recovery zone follows any room rotation/translation cleanly (fixes P1-16).
            bool inRecoveryZone = relX >= spec.RecoveryMinDx && relX <= spec.RecoveryMaxDx
                && relZ >= spec.RecoveryMinDz && relZ <= spec.RecoveryMaxDz;
            bool fallen = (inRecoveryZone && relY <= spec.ThresholdDropDy) || (relY <= -6.0f);

            if (!fallen)
            {
                // R18-P1-01: Airborne !fallen only suppresses trigger on this tick; cooldown/failures/exhaustion reset ONLY on affirmative safe ground or lifecycle reset.
                targetX = targetY = targetZ = 0f;
                return false;
            }

            if (Exhausted || (nowSec >= 0f && nowSec < _nextAllowedAttemptSec))
            {
                targetX = targetY = targetZ = 0f;
                return false;
            }

            _consecutiveTriggerCount++;
            RecoveryCount++;
            if (nowSec >= 0f)
                _nextAllowedAttemptSec = nowSec + RetryCooldownSec;
            if (_consecutiveTriggerCount >= MaxConsecutiveAttempts)
                Exhausted = true;

            if (!_hasAnchor || _consecutiveTriggerCount >= 2)
            {
                targetX = anchorWorldX + spec.SafeFallbackDx;
                targetY = anchorWorldY + spec.SafeFallbackDy;
                targetZ = anchorWorldZ + spec.SafeFallbackDz;
            }
            else
            {
                targetX = _anchorX;
                targetY = _anchorY + 0.15f;
                targetZ = _anchorZ;
            }
            return true;
        }

        public bool RecordAttemptResult(bool succeeded, float nowSec)
        {
            if (succeeded)
            {
                _consecutiveFailures = 0;
                if (nowSec >= 0f)
                    _nextAllowedAttemptSec = nowSec + RetryCooldownSec;
                return Exhausted;
            }

            _consecutiveFailures++;
            if (nowSec >= 0f)
                _nextAllowedAttemptSec = nowSec + RetryCooldownSec;
            if (_consecutiveFailures >= MaxConsecutiveFailures)
            {
                Exhausted = true;
                return true;
            }
            return Exhausted;
        }
    }

    internal readonly struct HeroAssistCapabilities
    {
        public bool HealthAssistSupported { get; }
        public bool HealthRestoreSupported { get; }
        public bool FocusAssistSupported { get; }
        public bool StaminaAssistSupported { get; }
        public bool StaminaRestoreSupported { get; }

        public HeroAssistCapabilities(
            bool healthAssist,
            bool healthRestore,
            bool focusAssist,
            bool staminaAssist,
            bool staminaRestore)
        {
            HealthAssistSupported = healthAssist;
            HealthRestoreSupported = healthRestore;
            FocusAssistSupported = focusAssist;
            StaminaAssistSupported = staminaAssist;
            StaminaRestoreSupported = staminaRestore;
        }

        public bool CanToggleGod => HealthAssistSupported;
        public bool CanToggleFocusStamina => FocusAssistSupported || StaminaAssistSupported;
    }

    [Flags]
    internal enum AssistFieldMask
    {
        None = 0,
        IgnoreDamage = 1 << 0,
        HealthInfinite = 1 << 1,
        FocusInfinite = 1 << 2,
        StaminaInfinite = 1 << 3,
        GodMask = IgnoreDamage | HealthInfinite,
        FocusStaminaMask = FocusInfinite | StaminaInfinite,
        All = GodMask | FocusStaminaMask,
    }

    internal sealed class EntityAssistRecord
    {
        public ulong EntityRaw { get; }
        public int? OrigIgnoreDamage { get; private set; }
        public int? OrigHealthInfinite { get; private set; }
        public int? OrigFocusInfinite { get; private set; }
        public int? OrigStaminaInfinite { get; private set; }

        public EntityAssistRecord(ulong entityRaw) => EntityRaw = entityRaw;

        public AssistFieldMask OwnedMask
        {
            get
            {
                AssistFieldMask m = AssistFieldMask.None;
                if (OrigIgnoreDamage.HasValue) m |= AssistFieldMask.IgnoreDamage;
                if (OrigHealthInfinite.HasValue) m |= AssistFieldMask.HealthInfinite;
                if (OrigFocusInfinite.HasValue) m |= AssistFieldMask.FocusInfinite;
                if (OrigStaminaInfinite.HasValue) m |= AssistFieldMask.StaminaInfinite;
                return m;
            }
        }

        public bool IsEmpty => OwnedMask == AssistFieldMask.None;
        public bool OwnsGod => (OwnedMask & AssistFieldMask.GodMask) != 0;
        public bool OwnsFocusOrStamina => (OwnedMask & AssistFieldMask.FocusStaminaMask) != 0;

        public void AcquireField(AssistFieldMask field, int origVal)
        {
            if (origVal != 0) return;
            switch (field)
            {
                case AssistFieldMask.IgnoreDamage: if (!OrigIgnoreDamage.HasValue) OrigIgnoreDamage = origVal; break;
                case AssistFieldMask.HealthInfinite: if (!OrigHealthInfinite.HasValue) OrigHealthInfinite = origVal; break;
                case AssistFieldMask.FocusInfinite: if (!OrigFocusInfinite.HasValue) OrigFocusInfinite = origVal; break;
                case AssistFieldMask.StaminaInfinite: if (!OrigStaminaInfinite.HasValue) OrigStaminaInfinite = origVal; break;
            }
        }

        public void ReleaseMask(AssistFieldMask mask)
        {
            if ((mask & AssistFieldMask.IgnoreDamage) != 0) OrigIgnoreDamage = null;
            if ((mask & AssistFieldMask.HealthInfinite) != 0) OrigHealthInfinite = null;
            if ((mask & AssistFieldMask.FocusInfinite) != 0) OrigFocusInfinite = null;
            if ((mask & AssistFieldMask.StaminaInfinite) != 0) OrigStaminaInfinite = null;
        }

        public EntityAssistRecord Clone() => new(EntityRaw)
        {
            OrigIgnoreDamage = OrigIgnoreDamage,
            OrigHealthInfinite = OrigHealthInfinite,
            OrigFocusInfinite = OrigFocusInfinite,
            OrigStaminaInfinite = OrigStaminaInfinite,
        };
    }

    // R4-P1-06: Per-entity & per-field assist ownership tracker. Never applies one entity's baseline or flags onto another entity.
    internal sealed class HeroAssistTracker
    {
        private readonly Dictionary<ulong, EntityAssistRecord> _records = new();
        private ulong _activeEntityRaw;

        public bool GodModeRequested { get; private set; }
        public bool InfiniteFocusStaminaRequested { get; private set; }

        public ulong OwnedHeroRaw
        {
            get
            {
                if (_activeEntityRaw != 0UL && _records.ContainsKey(_activeEntityRaw))
                    return _activeEntityRaw;
                foreach (ulong key in _records.Keys) return key;
                return 0UL;
            }
        }

        public int? OrigIgnoreDamage => TryGetActive(out var r) ? r.OrigIgnoreDamage : null;
        public int? OrigHealthInfinite => TryGetActive(out var r) ? r.OrigHealthInfinite : null;
        public int? OrigFocusInfinite => TryGetActive(out var r) ? r.OrigFocusInfinite : null;
        public int? OrigStaminaInfinite => TryGetActive(out var r) ? r.OrigStaminaInfinite : null;

        private bool TryGetActive(out EntityAssistRecord rec)
        {
            ulong raw = OwnedHeroRaw;
            if (raw != 0UL && _records.TryGetValue(raw, out rec))
                return true;
            rec = null;
            return false;
        }

        private EntityAssistRecord GetOrCreate(ulong entityRaw)
        {
            if (!_records.TryGetValue(entityRaw, out var rec))
            {
                rec = new EntityAssistRecord(entityRaw);
                _records[entityRaw] = rec;
            }
            return rec;
        }

        public bool ToggleGodMode()
        {
            GodModeRequested = !GodModeRequested;
            return GodModeRequested;
        }

        public bool ToggleInfiniteFocusStamina()
        {
            InfiniteFocusStaminaRequested = !InfiniteFocusStaminaRequested;
            return InfiniteFocusStaminaRequested;
        }

        public void EnsureHeroEntity(ulong heroRaw)
        {
            if (heroRaw != 0UL)
                _activeEntityRaw = heroRaw;
        }

        public void RecordBaselineAndAcquire(ulong entityRaw, AssistFieldMask field, int originalValue)
        {
            if (entityRaw == 0UL || originalValue != 0) return;
            _activeEntityRaw = entityRaw;
            GetOrCreate(entityRaw).AcquireField(field, originalValue);
        }

        public void ReleaseField(ulong entityRaw, AssistFieldMask mask)
        {
            if (entityRaw == 0UL || !_records.TryGetValue(entityRaw, out var rec)) return;
            rec.ReleaseMask(mask);
            if (rec.IsEmpty)
                _records.Remove(entityRaw);
        }

        public void RemoveEntity(ulong entityRaw)
        {
            if (entityRaw != 0UL)
                _records.Remove(entityRaw);
        }

        public List<ulong> GetOwnedEntityRaws() => new(_records.Keys);

        public bool TryGetEntityRecord(ulong entityRaw, out EntityAssistRecord record) =>
            _records.TryGetValue(entityRaw, out record);

        public bool OwnsGodFor(ulong entityRaw) =>
            entityRaw != 0UL && _records.TryGetValue(entityRaw, out var rec) && rec.OwnsGod;

        public bool OwnsFocusOrStaminaFor(ulong entityRaw) =>
            entityRaw != 0UL && _records.TryGetValue(entityRaw, out var rec) && rec.OwnsFocusOrStamina;

        // Backward-compatible convenience helpers used by legacy single-entity tests
        public void AcquireIgnoreDamage(int originalValue) { if (_activeEntityRaw != 0UL) RecordBaselineAndAcquire(_activeEntityRaw, AssistFieldMask.IgnoreDamage, originalValue); }
        public void AcquireHealthInfinite(int originalValue) { if (_activeEntityRaw != 0UL) RecordBaselineAndAcquire(_activeEntityRaw, AssistFieldMask.HealthInfinite, originalValue); }
        public void AcquireFocusInfinite(int originalValue) { if (_activeEntityRaw != 0UL) RecordBaselineAndAcquire(_activeEntityRaw, AssistFieldMask.FocusInfinite, originalValue); }
        public void AcquireStaminaInfinite(int originalValue) { if (_activeEntityRaw != 0UL) RecordBaselineAndAcquire(_activeEntityRaw, AssistFieldMask.StaminaInfinite, originalValue); }
        public void ReleaseGodOwnership() => ReleaseField(OwnedHeroRaw, AssistFieldMask.GodMask);
        public void ReleaseFocusStaminaOwnership() => ReleaseField(OwnedHeroRaw, AssistFieldMask.FocusStaminaMask);

        public bool OwnsGod => _activeEntityRaw != 0UL ? OwnsGodFor(_activeEntityRaw) : HasAnyOwnedGod();
        public bool OwnsFocusOrStamina => _activeEntityRaw != 0UL ? OwnsFocusOrStaminaFor(_activeEntityRaw) : HasAnyOwnedFocusStamina();
        public bool HasAnyOwnedOverride => _records.Count > 0;

        private bool HasAnyOwnedGod()
        {
            foreach (var rec in _records.Values) if (rec.OwnsGod) return true;
            return false;
        }

        private bool HasAnyOwnedFocusStamina()
        {
            foreach (var rec in _records.Values) if (rec.OwnsFocusOrStamina) return true;
            return false;
        }

        public void DisableRequestsKeepOwnership()
        {
            GodModeRequested = false;
            InfiniteFocusStaminaRequested = false;
        }

        public void ClearAll()
        {
            GodModeRequested = false;
            InfiniteFocusStaminaRequested = false;
            _activeEntityRaw = 0UL;
            _records.Clear();
        }

        // R7-P0-01: Export/import unresolved obligations across zero-pointer CreateSystems until simulation continuity is confirmed.
        public Dictionary<ulong, EntityAssistRecord> ExportRecordsCopy()
        {
            var copy = new Dictionary<ulong, EntityAssistRecord>(_records.Count);
            foreach (var kv in _records)
            {
                if (!kv.Value.IsEmpty)
                    copy[kv.Key] = kv.Value.Clone();
            }
            return copy;
        }

        public void ImportRecords(Dictionary<ulong, EntityAssistRecord> records)
        {
            DisableRequestsKeepOwnership();
            _records.Clear();
            _activeEntityRaw = 0UL;
            if (records == null) return;
            foreach (var kv in records)
            {
                if (!kv.Value.IsEmpty)
                {
                    _records[kv.Key] = kv.Value.Clone();
                    if (_activeEntityRaw == 0UL) _activeEntityRaw = kv.Key;
                }
            }
        }
    }

    internal sealed class PresentationGenerationGuard
    {
        public int ActiveGen { get; private set; }
        public int RetiredWatermarkGen { get; private set; }

        public void Reset()
        {
            ActiveGen = 0;
            RetiredWatermarkGen = Math.Max(RetiredWatermarkGen, 1);
        }

        public bool TryAcceptBuild(int gen)
        {
            if (gen <= 0 || gen <= RetiredWatermarkGen || gen <= ActiveGen)
                return false;
            ActiveGen = gen;
            return true;
        }

        public bool Retire(int gen)
        {
            if (gen > RetiredWatermarkGen)
                RetiredWatermarkGen = gen;
            if (ActiveGen <= RetiredWatermarkGen)
            {
                bool wasActive = ActiveGen != 0;
                ActiveGen = 0;
                return wasActive;
            }
            return false;
        }

        public bool CanDispatchAudio(int gen) => gen > 0 && ActiveGen > 0 && gen == ActiveGen;
    }

    // R6-P0-01: Pure callback provenance gate — rejects frames straddling CreateSystems or trailing minAcceptedEpoch.
    internal static class SessionEpochGate
    {
        public static bool IsTickEpochValid(int entryEpoch, int currentEpoch, int minAcceptedEpoch) =>
            entryEpoch > 0 && entryEpoch == currentEpoch && entryEpoch >= minAcceptedEpoch;
    }

    // R6-P0-02: Single authoritative save-guard unpatch gate — requires drain confirmation BEFORE snapshot emptiness check.
    internal static class ShutdownSaveGuardPolicy
    {
        public static bool TryAuthorizeSaveGuardUnpatch(Func<bool> waitDrained, Func<bool> isSnapshotEmpty)
        {
            if (waitDrained == null || isSnapshotEmpty == null) return false;
            if (!waitDrained()) return false;
            return isSnapshotEmpty();
        }
    }

    internal enum WhisperRowKind
    {
        Native = 0,
        Virtual = 1,
        Unknown = 2,
    }

    internal static class MenuVirtualRowPolicy
    {
        public static bool ShouldBlockNativeCall(bool isRecognizedVirtualRow) => isRecognizedVirtualRow;

        // R6-P1-05: Pure tri-state identity classification ensures uncertain/null rows on injected screens fail closed as Unknown.
        public static WhisperRowKind ClassifyRowIdentity(
            bool screenMayHoldVirtualRows,
            bool infoWrapperPresent,
            bool idReadSucceeded,
            long whisperPureId,
            bool matchesTrackedVirtualPointer)
        {
            if (idReadSucceeded && whisperPureId == TestRoomCatalog.VirtualWhisperPureId)
                return WhisperRowKind.Virtual;
            if (matchesTrackedVirtualPointer)
                return idReadSucceeded ? WhisperRowKind.Unknown : WhisperRowKind.Virtual;
            if ((!infoWrapperPresent || !idReadSucceeded) && screenMayHoldVirtualRows)
                return WhisperRowKind.Unknown;
            return WhisperRowKind.Native;
        }

        // R5-P1-NEW: Tri-state classification ensures Unknown blocks unsafe native teleport WITHOUT triggering TestRoom entry.
        public static void EvaluateTeleportDispatch(WhisperRowKind rowKind, out bool blockNativeCall, out bool authorizeTestRoomEntry)
        {
            switch (rowKind)
            {
                case WhisperRowKind.Virtual:
                    blockNativeCall = true;
                    authorizeTestRoomEntry = true;
                    break;
                case WhisperRowKind.Unknown:
                    blockNativeCall = true;
                    authorizeTestRoomEntry = false;
                    break;
                default:
                    blockNativeCall = false;
                    authorizeTestRoomEntry = false;
                    break;
            }
        }

        public static long ResolveSingleInjectionCategory(
            long sacramentCategoryId,
            long requestedCategoryId,
            ISet<long> mapKeys,
            IReadOnlyList<long> orderedCategoryButtons)
        {
            if (mapKeys == null || orderedCategoryButtons == null || orderedCategoryButtons.Count == 0)
                return 0L;

            bool ContainsButton(long id)
            {
                for (int i = 0; i < orderedCategoryButtons.Count; i++)
                    if (orderedCategoryButtons[i] == id) return true;
                return false;
            }

            if (sacramentCategoryId != 0L && mapKeys.Contains(sacramentCategoryId) && ContainsButton(sacramentCategoryId))
                return sacramentCategoryId;

            if (requestedCategoryId != 0L && mapKeys.Contains(requestedCategoryId) && ContainsButton(requestedCategoryId))
                return requestedCategoryId;

            for (int i = 0; i < orderedCategoryButtons.Count; i++)
            {
                long id = orderedCategoryButtons[i];
                if (id != 0L && mapKeys.Contains(id))
                    return id;
            }
            return 0L;
        }
    }

    internal sealed class TimeScaleOwnerPolicy
    {
        public float? OwnedScale { get; private set; }
        public bool PendingRestoreAfterPause { get; private set; }

        public float ComputeNextScale(
            bool insideActiveRoom,
            bool experimentalSlowMoEnabled,
            int presetIndex,
            float currentEngineScale,
            out bool shouldWrite,
            out string conflictReason)
        {
            conflictReason = null;

            // Never clobber a genuine game pause or cutscene stop (<= 0.001f).
            if (currentEngineScale <= 0.001f)
            {
                shouldWrite = false;
                return currentEngineScale;
            }

            // If we exited/retired while paused, restore 1.0x cleanly once unpaused if nobody else claimed slow-mo.
            if (PendingRestoreAfterPause)
            {
                PendingRestoreAfterPause = false;
                if (OwnedScale.HasValue && MathF.Abs(currentEngineScale - OwnedScale.Value) <= 0.005f)
                {
                    OwnedScale = null;
                    shouldWrite = true;
                    return 1.0f;
                }
                OwnedScale = null;
                shouldWrite = false;
                return currentEngineScale;
            }

            if (!insideActiveRoom || !experimentalSlowMoEnabled || presetIndex == 0)
            {
                if (OwnedScale.HasValue && MathF.Abs(currentEngineScale - OwnedScale.Value) <= 0.005f)
                {
                    OwnedScale = null;
                    shouldWrite = true;
                    return 1.0f;
                }
                OwnedScale = null;
                shouldWrite = false;
                return currentEngineScale;
            }

            int idx = ((presetIndex % TestRoomPolicy.SlowMoPresets.Length) + TestRoomPolicy.SlowMoPresets.Length) % TestRoomPolicy.SlowMoPresets.Length;
            float desired = Math.Clamp(TestRoomPolicy.SlowMoPresets[idx], 0.2f, 1.0f);

            bool externalOwnerPresent = !OwnedScale.HasValue && MathF.Abs(currentEngineScale - 1.0f) > 0.005f;
            bool hijackedByExternal = OwnedScale.HasValue && MathF.Abs(currentEngineScale - OwnedScale.Value) > 0.005f && MathF.Abs(currentEngineScale - 1.0f) > 0.005f;
            if (externalOwnerPresent || hijackedByExternal)
            {
                OwnedScale = null;
                shouldWrite = false;
                conflictReason = "external-timescale-owner-active";
                return currentEngineScale;
            }

            if (MathF.Abs(currentEngineScale - desired) > 0.002f)
            {
                OwnedScale = desired;
                shouldWrite = true;
                return desired;
            }

            OwnedScale = desired;
            shouldWrite = false;
            return desired;
        }

        public float ReleaseOnTeardown(float currentEngineScale, out bool shouldWrite)
        {
            if (OwnedScale.HasValue && currentEngineScale <= 0.001f)
            {
                // Keep OwnedScale & arm pending restore once native pause ends.
                PendingRestoreAfterPause = true;
                shouldWrite = false;
                return currentEngineScale;
            }

            PendingRestoreAfterPause = false;
            if (OwnedScale.HasValue && MathF.Abs(currentEngineScale - OwnedScale.Value) <= 0.005f)
            {
                OwnedScale = null;
                shouldWrite = true;
                return 1.0f;
            }
            OwnedScale = null;
            shouldWrite = false;
            return currentEngineScale;
        }

        public void Reset()
        {
            OwnedScale = null;
            PendingRestoreAfterPause = false;
        }
    }

    internal sealed class TestRoomCircuitBreaker
    {
        private readonly string _name;
        private readonly int _maxErrors;
        private int _count;

        public TestRoomCircuitBreaker(string name, int maxErrors = 6)
        {
            _name = name;
            _maxErrors = Math.Max(1, maxErrors);
        }

        public bool IsTripped => _count >= _maxErrors;
        public int ErrorCount => _count;

        public bool Record(Exception ex, Action<string> logError)
        {
            _count++;
            if (_count <= 3 || _count == _maxErrors)
            {
                logError?.Invoke($"[breaker:{_name}] err#{_count}/{_maxErrors} {ex?.GetType().Name}: {ex?.Message}");
            }
            return IsTripped;
        }

        public void Reset() => _count = 0;
    }

    internal static class TestRoomPolicy
    {
        public static readonly float[] SlowMoPresets = { 1.0f, 0.5f, 0.25f };

        public static TestRoomConfig NormalizeConfig(TestRoomConfig raw)
        {
            raw ??= new TestRoomConfig();
            int sanitized = 0;

            HostChunkSpec host = TestRoomCatalog.ResolveHostChunk(raw.HostChunkId);
            if (!string.Equals(host.Id, raw.HostChunkId, StringComparison.OrdinalIgnoreCase))
                sanitized++;

            int presetIdx = TestRoomCatalog.FindPresetIndex(raw.DefaultPresetId);
            string normPresetId = TestRoomCatalog.GetPresetByIndex(presetIdx).Id;
            if (!string.Equals(normPresetId, raw.DefaultPresetId, StringComparison.OrdinalIgnoreCase))
                sanitized++;

            int maxSpawns = raw.MaxActiveSpawns;
            if (maxSpawns < 1 || maxSpawns > 24)
            {
                maxSpawns = Math.Clamp(maxSpawns <= 0 ? 6 : maxSpawns, 1, 24);
                sanitized++;
            }

            float waveInterval = raw.TimedWaveIntervalSeconds;
            if (!float.IsFinite(waveInterval) || waveInterval < 3f || waveInterval > 120f)
            {
                waveInterval = float.IsFinite(waveInterval) ? Math.Clamp(waveInterval, 3f, 120f) : 10f;
                sanitized++;
            }

            return new TestRoomConfig
            {
                Enabled = raw.Enabled,
                HostChunkId = host.Id,
                DefaultPresetId = normPresetId,
                MaxActiveSpawns = maxSpawns,
                TimedWaveIntervalSeconds = waveInterval,
                EnableHud = raw.EnableHud,
                EnableAudio = raw.EnableAudio,
                EnableExperimentalSlowMo = raw.EnableExperimentalSlowMo,
                EmergencyExitEnabled = raw.EmergencyExitEnabled,
                AllowSurvivalSession = raw.AllowSurvivalSession,
                BuildGuardStrict = raw.BuildGuardStrict,
                SanitizedFieldCount = sanitized,
            };
        }

        // Strict JSON parsing (P2-07): rejects comments, trailing commas, duplicate keys, unknown keys, or wrong types (fail-closed Enabled=false).
        public static bool TryParseConfigJson(string json, out TestRoomConfig config, out string error)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                config = NormalizeConfig(new TestRoomConfig { Enabled = false });
                error = "Config JSON is empty.";
                return false;
            }

            try
            {
                using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                });

                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    config = NormalizeConfig(new TestRoomConfig { Enabled = false });
                    error = "Config root must be a JSON object.";
                    return false;
                }

                var cfg = new TestRoomConfig();
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (!seenKeys.Add(prop.Name))
                    {
                        config = NormalizeConfig(new TestRoomConfig { Enabled = false });
                        error = $"Duplicate config key '{prop.Name}'.";
                        return false;
                    }

                    JsonElement v = prop.Value;
                    switch (prop.Name)
                    {
                        case "Enabled":
                            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                                return FailType(prop.Name, out config, out error);
                            cfg.Enabled = v.GetBoolean();
                            break;
                        case "HostChunkId":
                            if (v.ValueKind != JsonValueKind.String)
                                return FailType(prop.Name, out config, out error);
                            cfg.HostChunkId = v.GetString();
                            break;
                        case "DefaultPresetId":
                            if (v.ValueKind != JsonValueKind.String)
                                return FailType(prop.Name, out config, out error);
                            cfg.DefaultPresetId = v.GetString();
                            break;
                        case "MaxActiveSpawns":
                            if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int mv))
                                return FailType(prop.Name, out config, out error);
                            cfg.MaxActiveSpawns = mv;
                            break;
                        case "TimedWaveIntervalSeconds":
                            if (v.ValueKind != JsonValueKind.Number || !v.TryGetSingle(out float wv))
                                return FailType(prop.Name, out config, out error);
                            cfg.TimedWaveIntervalSeconds = wv;
                            break;
                        case "EnableHud":
                            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                                return FailType(prop.Name, out config, out error);
                            cfg.EnableHud = v.GetBoolean();
                            break;
                        case "EnableAudio":
                            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                                return FailType(prop.Name, out config, out error);
                            cfg.EnableAudio = v.GetBoolean();
                            break;
                        case "EnableExperimentalSlowMo":
                            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                                return FailType(prop.Name, out config, out error);
                            cfg.EnableExperimentalSlowMo = v.GetBoolean();
                            break;
                        case "EmergencyExitEnabled":
                            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                                return FailType(prop.Name, out config, out error);
                            cfg.EmergencyExitEnabled = v.GetBoolean();
                            break;
                        case "AllowSurvivalSession":
                            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                                return FailType(prop.Name, out config, out error);
                            cfg.AllowSurvivalSession = v.GetBoolean();
                            break;
                        case "BuildGuardStrict":
                            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                                return FailType(prop.Name, out config, out error);
                            cfg.BuildGuardStrict = v.GetBoolean();
                            break;
                        default:
                            config = NormalizeConfig(new TestRoomConfig { Enabled = false });
                            error = $"Unknown config key '{prop.Name}'.";
                            return false;
                    }
                }

                config = NormalizeConfig(cfg);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                config = NormalizeConfig(new TestRoomConfig { Enabled = false });
                error = "Malformed config JSON: " + ex.Message;
                return false;
            }

            static bool FailType(string field, out TestRoomConfig c, out string err)
            {
                c = NormalizeConfig(new TestRoomConfig { Enabled = false });
                err = $"Invalid JSON type for field '{field}'.";
                return false;
            }
        }

        public static TestRoomConfig ParseConfigJson(string json)
        {
            TryParseConfigJson(json, out TestRoomConfig cfg, out _);
            return cfg;
        }

        public static string SerializeConfigJson(TestRoomConfig cfg)
        {
            cfg = NormalizeConfig(cfg);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{{\n" +
                $"  \"Enabled\": {(cfg.Enabled ? "true" : "false")},\n" +
                $"  \"HostChunkId\": \"{EscapeJson(cfg.HostChunkId)}\",\n" +
                $"  \"DefaultPresetId\": \"{EscapeJson(cfg.DefaultPresetId)}\",\n" +
                $"  \"MaxActiveSpawns\": {cfg.MaxActiveSpawns},\n" +
                $"  \"TimedWaveIntervalSeconds\": {cfg.TimedWaveIntervalSeconds:0.##},\n" +
                $"  \"EnableHud\": {(cfg.EnableHud ? "true" : "false")},\n" +
                $"  \"EnableAudio\": {(cfg.EnableAudio ? "true" : "false")},\n" +
                $"  \"EnableExperimentalSlowMo\": {(cfg.EnableExperimentalSlowMo ? "true" : "false")},\n" +
                $"  \"EmergencyExitEnabled\": {(cfg.EmergencyExitEnabled ? "true" : "false")},\n" +
                $"  \"AllowSurvivalSession\": {(cfg.AllowSurvivalSession ? "true" : "false")},\n" +
                $"  \"BuildGuardStrict\": {(cfg.BuildGuardStrict ? "true" : "false")}\n" +
                $"}}\n");
        }

        public static bool CanMutateRoomSimulation(
            bool pluginEnabled,
            bool frameVerified,
            bool gateAllows,
            int connectedPlayers,
            bool sessionMatches,
            bool heroValid)
        {
            return pluginEnabled && frameVerified && gateAllows && connectedPlayers <= 1 && sessionMatches && heroValid;
        }

        public static float ClampEffectiveTimeScale(bool insideRoom, bool experimentalSlowMoEnabled, int slowMoPresetIndex, float currentEngineScale)
        {
            if (!insideRoom || !experimentalSlowMoEnabled)
                return 1.0f;
            if (currentEngineScale <= 0.001f)
                return currentEngineScale;
            int idx = ((slowMoPresetIndex % SlowMoPresets.Length) + SlowMoPresets.Length) % SlowMoPresets.Length;
            return Math.Clamp(SlowMoPresets[idx], 0.2f, 1.0f);
        }

        public static string FormatWaveModeName(WaveMode mode) => mode switch
        {
            WaveMode.AutoRefillOnEmpty => "清场自动补怪",
            WaveMode.TimedWave => "定时刷怪波次",
            _ => "手动踩板单发",
        };

        // Mirrors native HealthComponent.RestoreFullHP / StaminaComponent.RestoreFull FP cap clamping:
        // restored = clamp(maxRaw, 0, (maxRaw * capRaw + 0x8000) >> 16), falling back to maxRaw if capRaw <= 0.
        public static long ComputeClampedRestoreRaw(long maxRaw, long capRaw)
        {
            if (maxRaw <= 0L) return 0L;
            if (capRaw <= 0L || capRaw >= 65536L) return maxRaw;
            decimal prod = (decimal)maxRaw * (decimal)capRaw + 32768m;
            long capped = (long)Math.Floor(prod / 65536m);
            if (capped < 0L) return 0L;
            return Math.Min(maxRaw, capped);
        }

        private static string EscapeJson(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    internal enum EntityNavProbeOutcome
    {
        Evaluated = 0,
        Absent = 1,
        Faulted = 2,
    }

    // R21-P1-06 & R21-P2-02: Shared pure controller existence & secondary nav probe arbitration used identically by native & test bridges.
    internal static class ControllerProbePolicy
    {
        public static bool ResolveLiveControllerRef(
            ulong candRaw,
            ulong pawnRaw,
            ulong heroRaw,
            ulong excludeRaw,
            Func<ulong, bool?> probeExists,
            RoomOwnershipRegistry reg,
            out ulong resolvedRaw,
            out bool retiredAbsent)
        {
            resolvedRaw = 0UL;
            retiredAbsent = false;
            if (candRaw == 0UL || candRaw == pawnRaw || (heroRaw != 0UL && candRaw == heroRaw) || (excludeRaw != 0UL && candRaw == excludeRaw))
                return true;

            // R18-T02, R19-T01, R28-P0-01 & R30-P0-02/P0-03: Kind-aware pre-probe exclusion:
            // never probe existence or apply controller-absence semantics to an owned NpcPawn, StaticGeometry,
            // protected descendant, archived non-controller, retired non-controller/pawn/controller, or protected hero.
            if (reg != null &&
                ((reg.TryGet(candRaw, out var existingEntry) && !RoomOwnershipRegistry.IsControllerKind(existingEntry.Kind)) ||
                 reg.HasArchivedNonController(candRaw) ||
                 reg.IsProtectedDescendant(candRaw) ||
                 reg.IsExcludedFromControllerAdoption(candRaw) ||
                 reg.IsProtectedHeroInActiveOrMatchingArchive(candRaw)))
            {
                return true;
            }

            bool? ex = probeExists != null ? probeExists(candRaw) : null;
            if (!ex.HasValue)
                return false;

            if (!ex.Value)
            {
                retiredAbsent = reg != null && reg.RetireConfirmedAbsentController(candRaw);
                return true;
            }

            resolvedRaw = candRaw;
            return true;
        }

        public static bool EvaluateAuditNavigation(
            ulong pawnRaw,
            ref ulong ctrlRaw,
            Func<ulong, (EntityNavProbeOutcome Outcome, bool IsConsumer, bool HasNav)> probeNav,
            RoomOwnershipRegistry reg,
            bool indicesValid,
            out NpcLivenessStatus overrideLiveness,
            out bool navValid,
            out string rejectReason)
        {
            overrideLiveness = NpcLivenessStatus.Alive;
            navValid = false;
            rejectReason = "";
            if (probeNav == null || pawnRaw == 0UL)
            {
                overrideLiveness = NpcLivenessStatus.Missing;
                return false;
            }

            var (pawnOutcome, pawnConsumer, pawnNav) = probeNav(pawnRaw);
            if (pawnOutcome == EntityNavProbeOutcome.Absent)
            {
                overrideLiveness = NpcLivenessStatus.Missing;
                return false;
            }
            if (pawnOutcome == EntityNavProbeOutcome.Faulted)
            {
                overrideLiveness = NpcLivenessStatus.Unknown;
                rejectReason = "pawn-nav-probe-fault";
                return false;
            }

            bool hasCtrl = ctrlRaw != 0UL;
            bool ctrlConsumer = false;
            bool ctrlNav = false;
            if (hasCtrl)
            {
                var (ctrlOutcome, cCons, cNav) = probeNav(ctrlRaw);
                if (ctrlOutcome == EntityNavProbeOutcome.Absent)
                {
                    reg?.RetireConfirmedAbsentController(ctrlRaw);
                    ctrlRaw = 0UL;
                    hasCtrl = false;
                }
                else if (ctrlOutcome == EntityNavProbeOutcome.Faulted)
                {
                    overrideLiveness = NpcLivenessStatus.Unknown;
                    rejectReason = "controller-nav-probe-fault";
                    return false;
                }
                else
                {
                    ctrlConsumer = cCons;
                    ctrlNav = cNav;
                }
            }

            navValid = NavAdmissionPolicy.EvaluateNavigationGraph(
                indicesValid, pawnConsumer, pawnNav, hasCtrl, ctrlConsumer, ctrlNav, out rejectReason);
            return true;
        }
    }

    internal enum NonGeometryDestroyOutcome
    {
        AlreadyGone = 0,
        QueuedOrPending = 1,
        FailedOrUnavailable = 2,
    }

    // R30-P1-01: Shared pure non-geometry cleanup state machine handling DestroyResult.EntityDoesNotExist deterministically.
    internal static class NonGeometryCleanupPolicy
    {
        public static bool ExecuteNonGeometryCleanup(
            OwnedEntityEntry entry,
            ulong activeHeroRaw,
            RoomOwnershipRegistry reg,
            Func<ulong, bool?> probeExists,
            Func<ulong, NonGeometryDestroyOutcome> requestDestroy)
        {
            if (entry.EntityRaw == 0UL)
                return false;

            if ((activeHeroRaw != 0UL && entry.EntityRaw == activeHeroRaw) ||
                (reg != null && reg.IsProtectedHeroInActiveOrMatchingArchive(entry.EntityRaw)))
            {
                reg?.ConfirmDestroyed(entry.EntityRaw);
                return false;
            }

            reg?.MarkPendingCleanup(entry.EntityRaw);

            bool retainAncestry = entry.Kind == OwnedEntityKind.NpcPawn;
            bool? preExists = probeExists != null ? probeExists(entry.EntityRaw) : null;
            if (preExists.HasValue && !preExists.Value)
            {
                reg?.ConfirmDestroyedRetainingAncestry(entry.EntityRaw, retainAncestry);
                return true;
            }
            if (!preExists.HasValue)
                return false;

            NonGeometryDestroyOutcome outcome = requestDestroy != null
                ? requestDestroy(entry.EntityRaw)
                : NonGeometryDestroyOutcome.FailedOrUnavailable;

            if (outcome == NonGeometryDestroyOutcome.AlreadyGone)
            {
                reg?.ConfirmDestroyedRetainingAncestry(entry.EntityRaw, retainAncestry);
                return true;
            }

            if (outcome != NonGeometryDestroyOutcome.QueuedOrPending)
                return false;

            bool? postExists = probeExists != null ? probeExists(entry.EntityRaw) : null;
            if (postExists.HasValue && !postExists.Value)
            {
                reg?.ConfirmDestroyedRetainingAncestry(entry.EntityRaw, retainAncestry);
                return true;
            }
            return false;
        }
    }

    internal enum AllocationAdmissionOutcome
    {
        Admitted = 0,
        RejectedProtectedHeroCollision = 1,
        RejectedAndCleanupConfirmed = 2,
        RejectedCleanupPending = 3,
    }

    // R32-P1-01 & R33-P1-01: Shared provisional allocation admission & non-abandonment protocol.
    // Never destroys a pre-existing or existence-uncertain protected hero; if a positively confirmed-absent historical hero raw
    // is reclaimed by a brand-new native allocation, reclaims active registration under PendingCleanup supervision so no native entity is abandoned.
    // Reports RejectedAndCleanupConfirmed ONLY when cleanup is verified complete and removed from reg; otherwise leaves PendingCleanup supervised.
    internal static class AllocationAdmissionPolicy
    {
        public static HashSet<ulong> SnapshotConfirmedAbsentHistoricalHeroes(
            RoomOwnershipRegistry reg,
            ulong activeHeroRaw,
            Func<ulong, bool?> probeEntityExists)
        {
            var confirmedAbsent = new HashSet<ulong>();
            if (reg == null || probeEntityExists == null)
                return confirmedAbsent;

            HashSet<ulong> heroes = reg.ExportProtectedHeroesForActiveOrMatchingArchive();
            foreach (ulong heroRaw in heroes)
            {
                if (heroRaw == 0UL || (activeHeroRaw != 0UL && heroRaw == activeHeroRaw))
                    continue;
                bool? exists = null;
                try { exists = probeEntityExists(heroRaw); }
                catch { exists = null; }
                if (exists.HasValue && !exists.Value)
                    confirmedAbsent.Add(heroRaw);
            }
            return confirmedAbsent;
        }

        public static AllocationAdmissionOutcome AdmitProvisionalAllocation(
            ulong allocatedRaw,
            OwnedEntityKind kind,
            ulong activeHeroRaw,
            RoomOwnershipRegistry reg,
            bool confirmedAbsentBeforeAllocation,
            Func<OwnedEntityEntry, bool> cleanupNonHeroAllocation,
            bool deferCleanupToCallerRollback = false)
        {
            if (allocatedRaw == 0UL || reg == null)
                return AllocationAdmissionOutcome.RejectedProtectedHeroCollision;

            if (activeHeroRaw != 0UL && allocatedRaw == activeHeroRaw)
                return AllocationAdmissionOutcome.RejectedProtectedHeroCollision;

            if (reg.IsProtectedHeroInActiveOrMatchingArchive(allocatedRaw))
            {
                if (!confirmedAbsentBeforeAllocation)
                    return AllocationAdmissionOutcome.RejectedProtectedHeroCollision;

                reg.RetireConfirmedAbsentProtectedHero(allocatedRaw, activeHeroRaw);
                if (!reg.TryRegister(allocatedRaw, kind, parentPawnRaw: 0UL, provisional: true, hasBroadphase: false))
                {
                    if (reg.IsProtectedHeroInActiveOrMatchingArchive(allocatedRaw))
                        return AllocationAdmissionOutcome.RejectedProtectedHeroCollision;
                    if (deferCleanupToCallerRollback)
                        return AllocationAdmissionOutcome.RejectedCleanupPending;
                    bool nonRegCleaned = cleanupNonHeroAllocation != null &&
                        cleanupNonHeroAllocation(new OwnedEntityEntry(
                            allocatedRaw,
                            kind,
                            0UL,
                            OwnedEntityLifecycleStage.PendingCleanup,
                            cleanupStage: GeometryCleanupStage.Allocated)) &&
                        !reg.TryGet(allocatedRaw, out _);
                    return nonRegCleaned
                        ? AllocationAdmissionOutcome.RejectedAndCleanupConfirmed
                        : AllocationAdmissionOutcome.RejectedCleanupPending;
                }

                reg.MarkPendingCleanup(allocatedRaw);
                if (deferCleanupToCallerRollback)
                    return AllocationAdmissionOutcome.RejectedCleanupPending;

                bool cleaned = cleanupNonHeroAllocation != null &&
                    cleanupNonHeroAllocation(new OwnedEntityEntry(
                        allocatedRaw,
                        kind,
                        0UL,
                        OwnedEntityLifecycleStage.PendingCleanup,
                        cleanupStage: GeometryCleanupStage.Allocated)) &&
                    !reg.TryGet(allocatedRaw, out _);
                return cleaned
                    ? AllocationAdmissionOutcome.RejectedAndCleanupConfirmed
                    : AllocationAdmissionOutcome.RejectedCleanupPending;
            }

            if (reg.TryRegister(allocatedRaw, kind, parentPawnRaw: 0UL, provisional: true, hasBroadphase: false))
                return AllocationAdmissionOutcome.Admitted;

            if (reg.IsProtectedHeroInActiveOrMatchingArchive(allocatedRaw))
                return AllocationAdmissionOutcome.RejectedProtectedHeroCollision;

            if (deferCleanupToCallerRollback)
                return AllocationAdmissionOutcome.RejectedCleanupPending;

            bool confirmed = cleanupNonHeroAllocation != null &&
                cleanupNonHeroAllocation(new OwnedEntityEntry(
                    allocatedRaw,
                    kind,
                    0UL,
                    OwnedEntityLifecycleStage.PendingCleanup,
                    cleanupStage: GeometryCleanupStage.Allocated)) &&
                !reg.TryGet(allocatedRaw, out _);
            return confirmed
                ? AllocationAdmissionOutcome.RejectedAndCleanupConfirmed
                : AllocationAdmissionOutcome.RejectedCleanupPending;
        }
    }

    // R21-P2-01 & R23-P0-03: Shared failed-spawn rollback policy; authorizes immediate pawn cleanup ONLY when
    // controller & descendant discovery are complete and no exclusive controllers remain in reg.
    internal static class SpawnRollbackPolicy
    {
        public static bool ExecuteFailedSpawnRollback(
            ulong pawnRaw,
            ulong aiCtrlRaw,
            bool aiOwnedExclusively,
            ulong interactCtrlRaw,
            bool interactOwnedExclusively,
            ulong heroRaw,
            RoomOwnershipRegistry reg,
            Action<OwnedEntityEntry> cleanupAction,
            bool controllerDiscoveryComplete = true,
            bool descendantDiscoveryComplete = true,
            bool pawnIdentityTerminated = false)
        {
            if (pawnRaw == 0UL || reg == null || cleanupAction == null)
                return false;

            bool heroProtected = reg.IsProtectedHeroInActiveOrMatchingArchive(pawnRaw) || (heroRaw != 0UL && pawnRaw == heroRaw);
            if (interactOwnedExclusively &&
                interactCtrlRaw != 0UL &&
                interactCtrlRaw != pawnRaw &&
                interactCtrlRaw != aiCtrlRaw &&
                (heroRaw == 0UL || interactCtrlRaw != heroRaw) &&
                !reg.IsProtectedHeroInActiveOrMatchingArchive(interactCtrlRaw) &&
                reg.TryGet(interactCtrlRaw, out var existingIc) &&
                existingIc.Kind == OwnedEntityKind.InteractionController &&
                existingIc.ParentPawnRaw == pawnRaw &&
                existingIc.Provisional)
            {
                reg.MarkPendingCleanup(interactCtrlRaw);
                cleanupAction(new OwnedEntityEntry(interactCtrlRaw, OwnedEntityKind.InteractionController, pawnRaw, OwnedEntityLifecycleStage.PendingCleanup));
            }

            if (aiOwnedExclusively &&
                aiCtrlRaw != 0UL &&
                aiCtrlRaw != pawnRaw &&
                (heroRaw == 0UL || aiCtrlRaw != heroRaw) &&
                !reg.IsProtectedHeroInActiveOrMatchingArchive(aiCtrlRaw) &&
                reg.TryGet(aiCtrlRaw, out var existingC) &&
                existingC.Kind == OwnedEntityKind.AiController &&
                existingC.ParentPawnRaw == pawnRaw &&
                existingC.Provisional)
            {
                reg.MarkPendingCleanup(aiCtrlRaw);
                cleanupAction(new OwnedEntityEntry(aiCtrlRaw, OwnedEntityKind.AiController, pawnRaw, OwnedEntityLifecycleStage.PendingCleanup));
            }

            if (pawnIdentityTerminated || heroProtected)
            {
                reg.ConfirmDestroyedRetainingAncestry(pawnRaw, retainAncestry: !heroProtected);
                bool icDone = !interactOwnedExclusively || interactCtrlRaw == 0UL || !reg.TryGet(interactCtrlRaw, out _);
                bool aiDone = !aiOwnedExclusively || aiCtrlRaw == 0UL || !reg.TryGet(aiCtrlRaw, out _);
                return icDone && aiDone;
            }

            reg.MarkPendingCleanup(pawnRaw);
            bool icCleared = !interactOwnedExclusively || interactCtrlRaw == 0UL || !reg.TryGet(interactCtrlRaw, out _);
            bool aiCleared = !aiOwnedExclusively || aiCtrlRaw == 0UL || !reg.TryGet(aiCtrlRaw, out _);
            if (!controllerDiscoveryComplete || !descendantDiscoveryComplete || !icCleared || !aiCleared)
                return false;

            cleanupAction(new OwnedEntityEntry(pawnRaw, OwnedEntityKind.NpcPawn, 0UL, OwnedEntityLifecycleStage.PendingCleanup));
            return true;
        }
    }

    // R21-P1-09: Tracks committed Unity room root liveness on the main thread so silent root destruction fires NotifyPresentationLost once.
    internal sealed class PresentationHealthGuard
    {
        private readonly object _sync = new();
        private int _activeCommittedGen;
        private int _lastReportedLostGen;

        public void MarkBuildCommitted(int gen)
        {
            lock (_sync)
            {
                if (gen > 0)
                {
                    _activeCommittedGen = gen;
                    _lastReportedLostGen = 0;
                }
            }
        }

        public void MarkRetiredOrReset(int gen = 0)
        {
            lock (_sync)
            {
                if (gen <= 0 || gen == _activeCommittedGen)
                    _activeCommittedGen = 0;
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _activeCommittedGen = 0;
                _lastReportedLostGen = 0;
            }
        }

        public bool EvaluateRootHealth(int activeGen, bool rootAlive, out int lostGen)
        {
            lostGen = 0;
            lock (_sync)
            {
                if (activeGen <= 0 || _activeCommittedGen != activeGen)
                    return false;
                if (rootAlive)
                    return false;
                if (_lastReportedLostGen == activeGen)
                    return false;
                _lastReportedLostGen = activeGen;
                _activeCommittedGen = 0;
                lostGen = activeGen;
                return true;
            }
        }
    }

    internal readonly struct DescendantLinkCandidate
    {
        public readonly ulong EntityRaw;
        public readonly ulong MinionParentRaw;
        public readonly ulong ProjectileInstigatorRaw;

        public DescendantLinkCandidate(ulong entityRaw, ulong minionParentRaw, ulong projectileInstigatorRaw)
        {
            EntityRaw = entityRaw;
            MinionParentRaw = minionParentRaw;
            ProjectileInstigatorRaw = projectileInstigatorRaw;
        }
    }

    // R22-P0-02: Bounded fixed-point descendant closure independent of FrameBase.GetAllEntityRefs enumeration order.
    internal static class DescendantDiscoveryPolicy
    {
        public static int RegisterTransitiveDescendants(
            IReadOnlyList<DescendantLinkCandidate> candidates,
            RoomOwnershipRegistry reg,
            ulong heroRaw)
        {
            if (candidates == null || candidates.Count == 0 || reg == null || !reg.HasAnyAncestrySources())
                return 0;

            int registered = 0;
            int maxPasses = candidates.Count;
            for (int pass = 0; pass < maxPasses; pass++)
            {
                bool anyAddedThisPass = false;
                for (int i = 0; i < candidates.Count; i++)
                {
                    DescendantLinkCandidate c = candidates[i];
                    if (c.EntityRaw == 0UL || (heroRaw != 0UL && c.EntityRaw == heroRaw))
                        continue;

                    if ((c.MinionParentRaw != 0UL && reg.IsAncestryCapableInActiveOrMatchingArchive(c.MinionParentRaw)) ||
                        (c.ProjectileInstigatorRaw != 0UL && reg.IsAncestryCapableInActiveOrMatchingArchive(c.ProjectileInstigatorRaw)))
                    {
                        if (reg.RegisterProtectedDescendant(c.EntityRaw, heroRaw))
                        {
                            registered++;
                            anyAddedThisPass = true;
                        }
                    }
                }
                if (!anyAddedThisPass)
                    break;
            }

            return registered;
        }
    }

    internal enum PawnControllerProbeStatus
    {
        Absent = 0,
        CompatiblePawn = 1,
        IncompatibleEntity = 2,
        FaultedOrUnavailable = 3,
    }

    internal enum ComponentProbeStatus
    {
        ConfirmedAbsent = 0,
        Present = 1,
        IndexUnavailable = 2,
        EntityReadFaultOrNull = 3,
    }

    // R23-P1-02 / R24-P0-05: Distinguish confirmed absence, present pointer, unresolved global index, and per-entity read fault or contradictory null pointer.
    internal static class ComponentAvailabilityPolicy
    {
        public static ComponentProbeStatus EvaluatePointerRead(bool indexResolved, bool hasComponent, bool pointerNonNull)
        {
            if (!indexResolved)
                return ComponentProbeStatus.IndexUnavailable;
            if (!hasComponent)
                return ComponentProbeStatus.ConfirmedAbsent;
            return pointerNonNull ? ComponentProbeStatus.Present : ComponentProbeStatus.EntityReadFaultOrNull;
        }
    }

    internal readonly struct SaveEntityProbeResult
    {
        public readonly ComponentProbeStatus MinionStatus;
        public readonly ulong MinionParentRaw;
        public readonly ComponentProbeStatus ProjStatus;
        public readonly ulong ProjInstigatorRaw;

        public SaveEntityProbeResult(
            ComponentProbeStatus minionStatus,
            ulong minionParentRaw,
            ComponentProbeStatus projStatus,
            ulong projInstigatorRaw)
        {
            MinionStatus = minionStatus;
            MinionParentRaw = minionParentRaw;
            ProjStatus = projStatus;
            ProjInstigatorRaw = projInstigatorRaw;
        }
    }

    // R26-P0-01 / R26-P1-02: Encodes process-lifetime Quantum ECS component-index latch semantics.
    // Room entry & NPC allocation require both indices to be positively latched; once latched, indices remain immutable
    // across session transitions and isolated from transient native resolver exceptions.
    internal sealed class DescendantIndexLatch
    {
        private readonly object _sync = new();
        private int _minionIdx;
        private int _projectileIdx;

        public bool AreBothReady
        {
            get
            {
                lock (_sync)
                    return _minionIdx > 0 && _projectileIdx > 0;
            }
        }

        public int MinionIndex
        {
            get
            {
                lock (_sync)
                    return _minionIdx;
            }
        }

        public int ProjectileIndex
        {
            get
            {
                lock (_sync)
                    return _projectileIdx;
            }
        }

        public (int MinionIdx, int ProjectileIdx, bool BothReady) ResolveOrLatched(Func<int> minionResolver, Func<int> projectileResolver)
        {
            lock (_sync)
            {
                if (_minionIdx <= 0 && minionResolver != null)
                {
                    int resolved = SaveComponentProbeHelper.TryResolveComponentIndex(minionResolver);
                    if (resolved > 0)
                        _minionIdx = resolved;
                }
                if (_projectileIdx <= 0 && projectileResolver != null)
                {
                    int resolved = SaveComponentProbeHelper.TryResolveComponentIndex(projectileResolver);
                    if (resolved > 0)
                        _projectileIdx = resolved;
                }
                return (_minionIdx, _projectileIdx, _minionIdx > 0 && _projectileIdx > 0);
            }
        }
    }

    // R25-P0-01 / R25-P1-02: Shared isolated component-index lookup and Minion/Projectile probe helper usable in both native simulation and managed tests.
    internal static class SaveComponentProbeHelper
    {
        public static int TryResolveComponentIndex(Func<int> resolver)
        {
            if (resolver == null) return 0;
            try
            {
                int idx = resolver();
                return idx > 0 ? idx : 0;
            }
            catch
            {
                return 0;
            }
        }

        public static SaveEntityProbeResult ProbeMinionAndProjectile(
            Func<int> resolveMinionIdx,
            Func<int, (bool Has, bool PtrNonNull, ulong ParentRaw)> readMinion,
            Func<int> resolveProjIdx,
            Func<int, (bool Has, bool PtrNonNull, ulong InstigatorRaw)> readProj)
        {
            ComponentProbeStatus mStatus;
            ulong mp = 0UL;
            int mIdx = TryResolveComponentIndex(resolveMinionIdx);
            if (mIdx <= 0)
            {
                mStatus = ComponentProbeStatus.IndexUnavailable;
            }
            else if (readMinion == null)
            {
                mStatus = ComponentProbeStatus.EntityReadFaultOrNull;
            }
            else
            {
                try
                {
                    var (hasMinion, ptrNonNull, parentRaw) = readMinion(mIdx);
                    mStatus = ComponentAvailabilityPolicy.EvaluatePointerRead(true, hasMinion, ptrNonNull);
                    if (mStatus == ComponentProbeStatus.Present)
                        mp = parentRaw;
                }
                catch
                {
                    mStatus = ComponentProbeStatus.EntityReadFaultOrNull;
                }
            }

            ComponentProbeStatus pStatus;
            ulong pi = 0UL;
            int pIdx = TryResolveComponentIndex(resolveProjIdx);
            if (pIdx <= 0)
            {
                pStatus = ComponentProbeStatus.IndexUnavailable;
            }
            else if (readProj == null)
            {
                pStatus = ComponentProbeStatus.EntityReadFaultOrNull;
            }
            else
            {
                try
                {
                    var (hasProj, ptrNonNull, instigatorRaw) = readProj(pIdx);
                    pStatus = ComponentAvailabilityPolicy.EvaluatePointerRead(true, hasProj, ptrNonNull);
                    if (pStatus == ComponentProbeStatus.Present)
                        pi = instigatorRaw;
                }
                catch
                {
                    pStatus = ComponentProbeStatus.EntityReadFaultOrNull;
                }
            }

            return new SaveEntityProbeResult(mStatus, mp, pStatus, pi);
        }
    }

    // R23-P0-05A / R24-P0-05 / R24-P1-02: Independent Minion/Projectile save-time probing + bounded multi-hop walk + fail-closed suppression on per-entity faults or hop/queue budget exhaustion without blocking when an unrelated index is absent.
    internal static class SaveAncestryProbePolicy
    {
        public static bool EvaluateSaveProtection(
            SaveOwnershipSnapshot snap,
            IntPtr frameGamePtr,
            IntPtr frameStoragePtr,
            ulong entityRaw,
            ulong heroRaw,
            Func<ulong, SaveEntityProbeResult> probeEntity,
            out IReadOnlyList<(ulong Entity, ulong ParentA, ulong ParentB)> registrationChain,
            int maxHops = 8)
        {
            registrationChain = Array.Empty<(ulong, ulong, ulong)>();
            if (snap == null || snap.IsEmpty || entityRaw == 0UL)
                return false;

            bool activeSessionMatch = frameGamePtr != IntPtr.Zero &&
                frameStoragePtr != IntPtr.Zero &&
                snap.GamePtr != IntPtr.Zero &&
                snap.StoragePtr != IntPtr.Zero &&
                snap.GamePtr == frameGamePtr &&
                snap.StoragePtr == frameStoragePtr;
            bool isHero = (activeSessionMatch && heroRaw != 0UL && entityRaw == heroRaw) ||
                          snap.IsProtectedHeroForSession(frameGamePtr, frameStoragePtr, entityRaw);
            if (isHero)
                return false;

            if (snap.IsEntityProtectedFailClosed(frameGamePtr, frameStoragePtr, entityRaw))
                return true;

            if (probeEntity == null)
                return false;

            var visited = new HashSet<ulong> { entityRaw };
            var queue = new Queue<(ulong Raw, int Depth)>();
            var parentMap = new Dictionary<ulong, (ulong PrevChild, ulong MinParent, ulong ProjParent)>();
            queue.Enqueue((entityRaw, 0));

            bool anyEntityReadFault = false;
            bool budgetExhaustedWithUnresolvedEdges = false;
            int boundedHops = Math.Clamp(maxHops, 1, 16);

            for (int iter = 0; iter < 256 && queue.Count > 0; iter++)
            {
                var (cur, depth) = queue.Dequeue();
                SaveEntityProbeResult res = probeEntity(cur);
                if (res.MinionStatus == ComponentProbeStatus.EntityReadFaultOrNull ||
                    res.ProjStatus == ComponentProbeStatus.EntityReadFaultOrNull)
                {
                    anyEntityReadFault = true;
                }

                ulong mp = res.MinionParentRaw;
                ulong pi = res.ProjInstigatorRaw;
                bool mMatch = mp != 0UL && snap.IsEntityProtectedFailClosed(frameGamePtr, frameStoragePtr, 0UL, mp, 0UL);
                bool pMatch = pi != 0UL && snap.IsEntityProtectedFailClosed(frameGamePtr, frameStoragePtr, 0UL, 0UL, pi);
                if (mMatch || pMatch)
                {
                    var chain = new List<(ulong Entity, ulong ParentA, ulong ParentB)>();
                    chain.Add((cur, mMatch ? mp : 0UL, pMatch ? pi : 0UL));
                    ulong walker = cur;
                    for (int k = 0; k < boundedHops && parentMap.TryGetValue(walker, out var link); k++)
                    {
                        chain.Add((link.PrevChild, link.MinParent, link.ProjParent));
                        walker = link.PrevChild;
                    }
                    registrationChain = chain;
                    return true;
                }

                bool hasUnseenMp = mp != 0UL && !(activeSessionMatch && heroRaw != 0UL && mp == heroRaw) && !snap.IsProtectedHeroForSession(frameGamePtr, frameStoragePtr, mp) && !visited.Contains(mp);
                bool hasUnseenPi = pi != 0UL && !(activeSessionMatch && heroRaw != 0UL && pi == heroRaw) && !snap.IsProtectedHeroForSession(frameGamePtr, frameStoragePtr, pi) && !visited.Contains(pi);
                if (depth + 1 >= boundedHops)
                {
                    if (hasUnseenMp || hasUnseenPi)
                        budgetExhaustedWithUnresolvedEdges = true;
                    continue;
                }

                if (hasUnseenMp && visited.Add(mp))
                {
                    parentMap[mp] = (cur, mp, 0UL);
                    queue.Enqueue((mp, depth + 1));
                }
                if (hasUnseenPi && visited.Add(pi))
                {
                    parentMap[pi] = (cur, 0UL, pi);
                    queue.Enqueue((pi, depth + 1));
                }
            }

            if (queue.Count > 0)
                budgetExhaustedWithUnresolvedEdges = true;

            if ((anyEntityReadFault || budgetExhaustedWithUnresolvedEdges) && !isHero && snap.HasAnyAncestryForSave(frameGamePtr, frameStoragePtr))
                return true;

            return false;
        }
    }
}
