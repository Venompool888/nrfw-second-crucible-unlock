using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace TestRoom
{
    internal sealed class TrackedNpcState
    {
        public ulong PawnRaw { get; }
        public ulong ControllerRaw { get; set; }
        public ulong InteractionControllerRaw { get; set; }
        public string PresetId { get; }
        public long NpcGuid { get; }
        public int UnknownLivenessCount { get; set; }

        public TrackedNpcState(ulong pawnRaw, ulong controllerRaw, ulong interactionControllerRaw, string presetId, long npcGuid)
        {
            PawnRaw = pawnRaw;
            ControllerRaw = controllerRaw;
            InteractionControllerRaw = interactionControllerRaw;
            PresetId = presetId;
            NpcGuid = npcGuid;
        }
    }

    internal sealed class RoomHudSnapshot
    {
        public int SessionGeneration;
        public int RoomGeneration;
        public RoomLifecycleState Lifecycle;
        public string HostId = "";
        public string HostDisplayName = "";
        public string ZoneName = "";
        public string PresetName = "";
        public string WaveModeName = "";
        public float WaveQuietRemainingSec;
        public ElevatorPhase ElevatorPhase;
        public float ElevatorHeight01;
        public int ActiveSpawns;
        public int CorpseSpawns;
        public int PendingCleanupCount;
        public int MaxSpawns;
        public bool GodMode;
        public bool InfiniteFocusStamina;
        public float SlowMoScale = 1.0f;
        public bool SlowMoEnabled;
        public bool EmergencyExitEnabled = true;
        public bool AnchorNavValidated;
        public bool DockNavValidated;
        public bool HasScope;
        public bool SurvivalModeDetected;
        public float ElevationMeters;
        public float SlopeDeg;
        public bool IsGrounded;
        public float NearestEnemyHorizMeters = -1f;
        public float NearestEnemyVertDelta;
        public string NearestPlateLabel = "";
        public float LayoutScale = 1.0f;
        public float CorridorWidthMeters = 2.0f;
        public float StealthWallWidthMeters = 6.5f;
        public string LastEvent = "";
    }

    internal sealed class RoomRenderBuildCommand
    {
        public int RoomGeneration;
        public TestRoomLayoutPlan Plan;
        public float AnchorX;
        public float AnchorY;
        public float AnchorZ;
        public string HostId;
    }

    internal sealed class RoomRenderUpdateSnapshot
    {
        public int RoomGeneration;
        public float ElevatorHeight01;
        public ElevatorPhase ElevatorPhase;
        public int DepressedPlateMask;
        public int ActiveAssistMask;
        public float AnchorX;
        public float AnchorY;
        public float AnchorZ;
    }

    internal struct NativeFrameState
    {
        public SessionIdentity Session;
        public int FrameNumber;
        public bool IsVerified;
        public bool GateAllows;
        public int ConnectedPlayers;
        public float SimTimeSec;
        public float DtSec;
        public bool RuntimeSurvivalEnabled;
        public bool HeroBoundValid;
        public ulong HeroRaw;
        public bool HeroExists;
        public bool HeroLivenessKnown;
        public bool HeroAlive;
        public bool PlayerRefValid;
        public bool IsTeleporting;
        public bool HasValidHeroTransform;
        public float HeroX;
        public float HeroY;
        public float HeroZ;
        public long HeroRotRaw;
        public bool IsGrounded;
        public float GroundNormalY;
        public ulong ScopeRaw;
        public bool ScopeValid;
        public bool HostChunkMatches;
        public bool HostChunkResolved;
        public bool DescendantInfraUnavailable;
    }

    internal interface ITestRoomPresentationSink
    {
        void EnqueueViewBuild(RoomRenderBuildCommand cmd);
        void EnqueueViewRetire(int gen, string reason);
        void EnqueueAudioCommand(bool isStopAll, int gen, uint eventId);
        void PublishRenderAndHud(RoomRenderUpdateSnapshot renderUpdate, RoomHudSnapshot hud);
        void LogInfo(string msg);
        void LogWarn(string msg);
        void LogError(string msg);
    }

    // Strictly per-tick frame-bound operations (R3-P0-02): implementations MUST be scoped to one verified frame + PlayerRef.
    internal interface ITestRoomNativeBridge
    {
        bool EntityExists(ulong entityRaw);
        bool TryCaptureHostFloor(HostChunkSpec host, float heroX, float heroY, float heroZ, out float anchorX, out float anchorY, out float anchorZ, out bool anchorNav);
        bool CheckNavAtPoint(float x, float y, float z);
        bool TryBuildGeometry(TestRoomLayoutPlan plan, float ax, float ay, float az, RoomOwnershipRegistry reg, out string failReason);
        void CleanupEntity(OwnedEntityEntry entry, RoomOwnershipRegistry reg);
        bool TryTeleportToHost(HostChunkSpec host);
        bool TryTeleportHero(float x, float y, float z, long rotRaw, string reason, bool resetMovement);
        bool TryTeleportToSacrament(string reason);
        bool TrySpawnNpc(TestRoomNpcPreset preset, float x, float y, float z, float yaw, ulong expectedScopeRaw, string source, RoomOwnershipRegistry reg, out ulong pawnRaw, out ulong ctrlRaw, out ulong interactCtrlRaw, out string failReason);
        void RefreshAndAuditNpc(TrackedNpcState npc, ulong heroRaw, float hx, float hy, float hz, RoomOwnershipRegistry reg, out NpcLivenessStatus liveness, out bool navValid, out ulong newCtrlRaw, out ulong newInteractRaw, out float horizMeters, out float vertDelta, out string rejectReason);
        PawnControllerProbeStatus ProbePawnCompatibility(ulong pawnRaw);
        PawnControllerProbeStatus ProbeExistingPawnCompatibility(ulong pawnRaw);
        PawnControllerProbeStatus ProbePawnControllers(ulong pawnRaw, RoomOwnershipRegistry reg, out ulong aiCtrlRaw, out ulong interactCtrlRaw);
        void ReadLiveControllers(ulong pawnRaw, RoomOwnershipRegistry reg, out ulong aiCtrlRaw, out ulong interactCtrlRaw);
        bool DiscoverOwnedDescendants(RoomOwnershipRegistry reg, ulong heroRaw);
        HeroAssistCapabilities QueryAssistCaps(ulong heroRaw);
        bool ReadAssistFlags(ulong heroRaw, out int ignoreDmg, out int hpInf, out int focusInf, out int stamInf, out AssistFieldMask presentMask);
        void WriteAssistFlagsTransactional(ulong heroRaw, int? ignoreDmg, int? hpInf, int? focusInf, int? stamInf, ref AssistFieldMask writtenSoFar);
        void ZeroHeroVelocity(ulong heroRaw);
        bool TryRestoreLivingHeroResources(ulong heroRaw, HeroAssistCapabilities caps, out string detail);
    }

    internal sealed class TestRoomCoordinator
    {
        public enum RequestKind
        {
            EnterTestRoom = 1,
            LeaveTestRoom = 2,
            EmergencyExit = 3,
        }

        public readonly struct EnterRequestToken
        {
            public int SessionGeneration { get; }
            public int RoomGeneration { get; }
            public long Sequence { get; }
            public bool IsValid => Sequence > 0L && SessionGeneration > 0;

            public EnterRequestToken(int sessionGeneration, int roomGeneration, long sequence)
            {
                SessionGeneration = sessionGeneration;
                RoomGeneration = roomGeneration;
                Sequence = sequence;
            }
        }

        private readonly struct QueuedRequest
        {
            public RequestKind Kind { get; }
            public EnterRequestToken Token { get; }

            public QueuedRequest(RequestKind kind, EnterRequestToken token = default)
            {
                Kind = kind;
                Token = token;
            }
        }

        private enum DeadRespawnSwapState
        {
            NotGranted = 0,
            Armed = 1,
            Consumed = 2,
        }

        private readonly struct OriginAnchor
        {
            public bool Valid { get; }
            public float X { get; }
            public float Y { get; }
            public float Z { get; }
            public long RotRaw { get; }

            public OriginAnchor(float x, float y, float z, long rotRaw)
            {
                Valid = true;
                X = x;
                Y = y;
                Z = z;
                RotRaw = rotRaw;
            }
        }

        private readonly ITestRoomPresentationSink _sink;
        private readonly ConcurrentQueue<QueuedRequest> _pendingRequests = new();

        public readonly TestRoomCircuitBreaker GameplayBreaker = new("simulation", 6);
        public readonly PressurePlateStateMachine PlateMachine = new();
        public readonly ElevatorStateMachine ElevatorMachine = new();
        public readonly WaveSchedulerPolicy WaveScheduler = new();
        public readonly CliffRecoveryPolicy CliffRecovery = new();
        public readonly HeroAssistTracker AssistTracker = new();
        public readonly RoomOwnershipRegistry Ownership = new();

        private readonly List<TrackedNpcState> _livingNpcs = new();
        private readonly object _stateLock = new();
        private volatile RoomHudSnapshot _latestHud = new();

        private TestRoomConfig _config;
        private bool _pluginEnabled = true;
        private bool _shuttingDown;
        private int _sessionGeneration = 1;
        private int _ownershipSessionGeneration = 1;
        private int _roomGeneration;
        private SessionIdentity _boundSession;
        private int _minAcceptedEpoch;
        private bool _awaitingPostCreateSystemsBind;
        private int _lastVerifiedFrameNumber = -1;
        private volatile bool _boundContinuityDisqualified;

        private volatile RoomLifecycleState _lifecycle = RoomLifecycleState.Idle;
        private float _stateElapsedSec;
        private float _heroUnboundSec;
        private int _groundedArrivalTicks;
        private bool _teleportSeenActive;
        private bool _returnTeleportIssued;
        private int _returnIssueAttempts;
        private bool _returnFallbackIssued;
        private bool _fallbackTeleportSeenActive;
        private bool _returnTransactionActive;
        private float _returnStageElapsedSec;
        private bool _awaitingRespawnTransactionActive;
        private bool _presentationRetiredForCurrentGen = true;
        private bool _returnAfterCleanup;
        private bool _returnCompletedNoTeleport;
        private int _returnCompletedNoTeleportAtomic;
        private bool _suspendAwaitingManualExit;
        private bool _presentationHealthy;
        private int _emergencyExitLatched;
        private int _pendingViewGen;
        private OriginAnchor _savedOrigin;
        private ulong _savedOriginOwnerHeroRaw;
        private bool _savedOriginReturnIntent;
        private DeadRespawnSwapState _deadRespawnSwapState;
        private int _hasSavedOriginAtomic;
        private IntPtr _stashedSimGamePtr;
        private IntPtr _stashedSimStoragePtr;
        private int _stashedLastFrameNumber = -1;
        private List<OwnedEntityEntry> _stashedOwnedEntries;
        private bool _stashedInitialHadOwned;
        private Dictionary<ulong, EntityAssistRecord> _stashedAssistRecords;
        private OriginAnchor _stashedSavedOrigin;
        private ulong _stashedOriginHeroRaw;
        private bool _stashedReturnIntent;
        private HashSet<ulong> _stashedPendingDiscoveryPawns;
        private HashSet<ulong> _stashedRetiredAbsentControllers;
        private HashSet<ulong> _stashedRetiredPawns;
        private HashSet<ulong> _stashedRetiredNonControllers;
        private HashSet<ulong> _stashedProtectedDescendants;
        private HashSet<ulong> _stashedProtectedHeroes;
        private Dictionary<ulong, bool> _stashedObservedLivingArchiveKinds;
        private const int MaxTrackedHeroSessions = 16;
        private readonly object _heroHistoryLock = new();
        private readonly Dictionary<(IntPtr GamePtr, IntPtr StoragePtr, int Epoch), HashSet<ulong>> _sessionVerifiedHeroes = new();
        private readonly Dictionary<(IntPtr GamePtr, IntPtr StoragePtr), HashSet<ulong>> _invalidatedStashHeroesByPtrs = new();
        private int _heroHistoryOverflowEpoch = -1;
        internal Action<List<OwnedEntityEntry>> OnCleanupWorklistCapturedForTest = null;

        internal bool HeroHistoryOverflowed
        {
            get
            {
                lock (_heroHistoryLock)
                    return _heroHistoryOverflowEpoch >= Volatile.Read(ref _minAcceptedEpoch);
            }
        }

        private void OnProtectedHeroRetiredForSession(IntPtr gamePtr, IntPtr storagePtr, ulong entityRaw)
        {
            if (entityRaw == 0UL || gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero)
                return;
            lock (_heroHistoryLock)
            {
                foreach (var kv in _sessionVerifiedHeroes)
                {
                    if (kv.Key.GamePtr == gamePtr && kv.Key.StoragePtr == storagePtr)
                        kv.Value.Remove(entityRaw);
                }
                var ptrKey = (gamePtr, storagePtr);
                if (!_invalidatedStashHeroesByPtrs.TryGetValue(ptrKey, out var invSet))
                {
                    invSet = new HashSet<ulong>();
                    _invalidatedStashHeroesByPtrs[ptrKey] = invSet;
                }
                invSet.Add(entityRaw);
            }
        }

        private HashSet<ulong> FilterOutInvalidatedStashHeroes(IntPtr gamePtr, IntPtr storagePtr, IEnumerable<ulong> candidateHeroes)
        {
            if (candidateHeroes == null)
                return null;
            var filtered = new HashSet<ulong>();
            if (gamePtr == IntPtr.Zero || storagePtr == IntPtr.Zero)
            {
                foreach (ulong h in candidateHeroes)
                {
                    if (h != 0UL) filtered.Add(h);
                }
                return filtered.Count > 0 ? filtered : null;
            }
            lock (_heroHistoryLock)
            {
                _invalidatedStashHeroesByPtrs.TryGetValue((gamePtr, storagePtr), out var invSet);
                foreach (ulong h in candidateHeroes)
                {
                    if (h != 0UL && (invSet == null || !invSet.Contains(h)))
                        filtered.Add(h);
                }
            }
            return filtered.Count > 0 ? filtered : null;
        }

        private void PruneStaleSessionVerifiedHeroesLocked(int minEpoch)
        {
            if (_heroHistoryOverflowEpoch >= 0 && _heroHistoryOverflowEpoch < minEpoch)
                _heroHistoryOverflowEpoch = -1;
            if (_sessionVerifiedHeroes.Count == 0)
                return;
            List<(IntPtr GamePtr, IntPtr StoragePtr, int Epoch)> staleKeys = null;
            foreach (var key in _sessionVerifiedHeroes.Keys)
            {
                if (key.Epoch < minEpoch)
                    (staleKeys ??= new List<(IntPtr, IntPtr, int)>()).Add(key);
            }
            if (staleKeys != null)
            {
                for (int i = 0; i < staleKeys.Count; i++)
                    _sessionVerifiedHeroes.Remove(staleKeys[i]);
            }
        }

        private void RecordSessionVerifiedHeroLocked(in SessionIdentity session, ulong heroRaw, int minEpoch, bool clearRetiredInvalidation = true)
        {
            if (!session.IsValid || heroRaw == 0UL || session.Epoch < minEpoch)
                return;
            lock (_heroHistoryLock)
            {
                PruneStaleSessionVerifiedHeroesLocked(minEpoch);
                if (clearRetiredInvalidation &&
                    _invalidatedStashHeroesByPtrs.TryGetValue((session.GamePtr, session.StoragePtr), out var invSet))
                {
                    invSet.Remove(heroRaw);
                    if (invSet.Count == 0)
                        _invalidatedStashHeroesByPtrs.Remove((session.GamePtr, session.StoragePtr));
                }
                var key = (session.GamePtr, session.StoragePtr, session.Epoch);
                if (!_sessionVerifiedHeroes.TryGetValue(key, out var set))
                {
                    // R34-P0-02: Never silently evict an eligible session's verified hero history.
                    // On capacity saturation, trip fail-closed epoch quarantine for unrecorded sessions until a strictly higher epoch begins.
                    if (_sessionVerifiedHeroes.Count >= MaxTrackedHeroSessions)
                    {
                        if (session.Epoch > _heroHistoryOverflowEpoch)
                        {
                            _heroHistoryOverflowEpoch = session.Epoch;
                            _sink.LogError("[coord] session hero history capacity saturated (" + MaxTrackedHeroSessions + ") at epoch=" + session.Epoch + "; unrecorded sessions will fail closed.");
                        }
                        return;
                    }
                    set = new HashSet<ulong>();
                    _sessionVerifiedHeroes[key] = set;
                }
                set.Add(heroRaw);
            }
        }

        private void RestoreSessionVerifiedHeroesLocked(in SessionIdentity session, int boundEpoch, int minEpoch)
        {
            HashSet<ulong> toImport = null;
            bool failClosedOverflow = false;
            int recordedOverflowEpoch = -1;
            lock (_heroHistoryLock)
            {
                PruneStaleSessionVerifiedHeroesLocked(minEpoch);
                if (!session.IsValid || boundEpoch <= 0)
                    return;
                var key = (session.GamePtr, session.StoragePtr, boundEpoch);
                if (_sessionVerifiedHeroes.TryGetValue(key, out var set))
                {
                    if (set.Count > 0)
                        toImport = new HashSet<ulong>(set);
                }
                else if (_heroHistoryOverflowEpoch >= minEpoch && boundEpoch <= _heroHistoryOverflowEpoch)
                {
                    failClosedOverflow = true;
                    recordedOverflowEpoch = _heroHistoryOverflowEpoch;
                }
            }
            if (toImport != null)
            {
                // Keep session key in _sessionVerifiedHeroes across same-epoch idle departures/returns (do not consume/erase).
                Ownership.ImportProtectedHeroes(toImport);
            }
            else if (failClosedOverflow)
            {
                _boundContinuityDisqualified = true;
                _disqualifiedSuspensionApplied = true;
                _lifecycle = RoomLifecycleState.SessionDisabled;
                _activeEnterToken = default;
                _lastStatusEvent = "安全隔离：跨会话受保护英雄追踪容量已满，请重新开启更高纪元或重开世界";
                _sink.LogError("[coord] fail-closed quarantine: unrecorded session bound at overflowed epoch=" + boundEpoch + " <= overflowEpoch=" + recordedOverflowEpoch + ".");
            }
        }

        public SessionIdentity BoundSession
        {
            get { lock (_stateLock) return _boundSession; }
        }
        private ulong _lastVerifiedHeroRaw;
        private bool _stashedContinuityDisqualified;
        private bool _continuityPendingResolution;
        private int _continuityDeferredLogCount;
        private bool _archiveProbePending;
        private int _assistReconcileErrorLogCount;
        private bool _hostArrivalConfirmed;
        private ulong _suspendEnteredScopeRaw;
        private bool _suspendEnteredPosValid;
        private float _suspendEnteredX;
        private float _suspendEnteredZ;
        private bool _fallbackBaselineCaptured;
        private ulong _fallbackStartScopeRaw;
        private bool _fallbackStartPosValid;
        private float _fallbackStartX;
        private float _fallbackStartZ;
        private ulong _activeTickHeroRaw;
        private bool _teleportDispatchedThisTick;
        private bool _returningOutTickedThisTick;
        private bool _descendantDiscoveryIncompleteThisTick;
        private bool _disqualifiedSuspensionApplied;
        private readonly HashSet<ulong> _deferredOrphanControllerRaws = new();
        private readonly HashSet<ulong> _pendingDiscoveryPawnRaws = new();
        private readonly HashSet<ulong> _pawnsRequiringPostAllocationDescendantScan = new();
        private HostChunkSpec _activeHost;
        private TestRoomLayoutPlan _activePlan;
        private ulong _expectedScopeRaw;
        private bool _anchorInitialized;
        private float _anchorX, _anchorY, _anchorZ;
        private bool _arrivalRefInitialized;
        private float _arrivalRefX, _arrivalRefY, _arrivalRefZ;
        private ulong _arrivalScopeRaw;
        private bool _anchorNavValid;
        private bool _dockNavValid;
        private bool _runtimeSurvivalDetected;
        private int _reconcileErrorLogCount;

        private void SetSavedOriginLocked(OriginAnchor anchor, ulong ownerHeroRaw, bool returnIntent = true)
        {
            _savedOrigin = anchor;
            _savedOriginOwnerHeroRaw = anchor.Valid ? ownerHeroRaw : 0UL;
            if (anchor.Valid && ownerHeroRaw != 0UL)
                Ownership.ProtectHeroIdentity(ownerHeroRaw);
            _savedOriginReturnIntent = anchor.Valid && returnIntent;
            _deadRespawnSwapState = DeadRespawnSwapState.NotGranted;
            Volatile.Write(ref _hasSavedOriginAtomic, anchor.Valid ? 1 : 0);
        }

        private void ClearSavedOriginLocked()
        {
            _savedOrigin = default;
            _savedOriginOwnerHeroRaw = 0UL;
            _savedOriginReturnIntent = false;
            _deadRespawnSwapState = DeadRespawnSwapState.NotGranted;
            Volatile.Write(ref _hasSavedOriginAtomic, 0);
        }

        private static bool IsHeroConfirmedAlive(in NativeFrameState fs) => fs.HeroLivenessKnown && fs.HeroAlive;
        private static bool IsHeroConfirmedDead(in NativeFrameState fs) => fs.HeroLivenessKnown && !fs.HeroAlive;

        private bool IsEvacuationOwnerValidLocked(in NativeFrameState fs) =>
            _savedOrigin.Valid &&
            _savedOriginOwnerHeroRaw != 0UL &&
            fs.HeroBoundValid &&
            fs.HeroExists &&
            fs.HeroRaw == _savedOriginOwnerHeroRaw;

        private void CancelStaleEvacuationOnHeroMismatchLocked(in NativeFrameState fs, string site)
        {
            string detail = !_savedOrigin.Valid || _savedOriginOwnerHeroRaw == 0UL
                ? "missing validated evacuation owner (originValid=" + _savedOrigin.Valid + ", owner=" + _savedOriginOwnerHeroRaw + ")"
                : "bound hero raw=" + fs.HeroRaw + " != origin owner=" + _savedOriginOwnerHeroRaw;
            _sink.LogWarn("[coord] cancelled stale automatic evacuation at " + site + ": " + detail + ".");
            Volatile.Write(ref _emergencyExitLatched, 0);
            SetReturnCompletedLocked(false);
            _returnAfterCleanup = false;
            _suspendAwaitingManualExit = false;
            _returnTeleportIssued = false;
            _returnTransactionActive = false;
            _returnStageElapsedSec = 0f;
            _awaitingRespawnTransactionActive = false;
            ClearSavedOriginLocked();
            AssistTracker.DisableRequestsKeepOwnership();
            PlateMachine.ResetAll();
            ElevatorMachine.Reset();
            WaveScheduler.Reset();
            _slowMoPresetIndex = 0;
            RetirePresentationOnceLocked("hero-mismatch:" + site);
            if (Ownership.TotalCount == 0 && _livingNpcs.Count == 0 && _deferredOrphanControllerRaws.Count == 0 && _pendingDiscoveryPawnRaws.Count == 0)
            {
                _presentationHealthy = false;
                _hostArrivalConfirmed = false;
                _activePlan = null;
                _expectedScopeRaw = 0UL;
                _anchorInitialized = false;
                _anchorX = _anchorY = _anchorZ = 0f;
                _arrivalRefInitialized = false;
                _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
                _arrivalScopeRaw = 0UL;
                _groundedArrivalTicks = 0;
                _teleportSeenActive = false;
                _pendingViewGen = 0;
                _lifecycle = RoomLifecycleState.Idle;
                _lastStatusEvent = "检测到角色切换，已取消旧位置自动返回";
            }
            else
            {
                _lifecycle = RoomLifecycleState.CleanupPending;
                _lastStatusEvent = "检测到角色切换，跳过旧位置自动返回并继续安全清理";
            }
            PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
        }

        private void SetReturnCompletedLocked(bool completed)
        {
            _returnCompletedNoTeleport = completed;
            Volatile.Write(ref _returnCompletedNoTeleportAtomic, completed ? 1 : 0);
        }

        private int _selectedPresetIndex;
        private int _slowMoPresetIndex;
        private long _enterTokenSeq;
        private EnterRequestToken _activeEnterToken;
        private long _lastEnterTokenMs;
        private string _lastStatusEvent = "就绪";

        public TestRoomCoordinator(ITestRoomPresentationSink sink, TestRoomConfig initialConfig = null)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _config = (initialConfig ?? new TestRoomConfig()).Clone();
            _selectedPresetIndex = TestRoomCatalog.FindPresetIndex(_config.DefaultPresetId);
            Ownership.ProtectedHeroRetiredForSession += OnProtectedHeroRetiredForSession;
            PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
        }

        public RoomLifecycleState Lifecycle => _lifecycle;
        public int MinAcceptedEpoch => Volatile.Read(ref _minAcceptedEpoch);
        public int SessionGeneration => Volatile.Read(ref _sessionGeneration);
        public int RoomGeneration => Volatile.Read(ref _roomGeneration);
        public int SlowMoPresetIndex => Volatile.Read(ref _slowMoPresetIndex);
        public SaveOwnershipSnapshot SaveSnapshot => Ownership.PublishedSnapshot;
        public RoomHudSnapshot LatestHud => _latestHud;
        public IReadOnlyList<TrackedNpcState> LivingNpcs => _livingNpcs;
        public bool IsInsideRoom => _lifecycle is RoomLifecycleState.TeleportingIn or RoomLifecycleState.AwaitingViewBuild or RoomLifecycleState.Active or RoomLifecycleState.HeroDead or RoomLifecycleState.AwaitingRespawnForReturn or RoomLifecycleState.ReturningOut;
        public bool ShouldPollEmergencyExit => IsInsideRoom || _lifecycle == RoomLifecycleState.Suspended || _lifecycle == RoomLifecycleState.CleanupPending || Ownership.TotalCount > 0 || _savedOrigin.Valid;
        public bool SurvivalModeDetected => _runtimeSurvivalDetected;

        public void SetConfiguration(TestRoomConfig config, bool pluginEnabled)
        {
            _config = (config ?? new TestRoomConfig()).Clone();
            _pluginEnabled = pluginEnabled;
            _selectedPresetIndex = TestRoomCatalog.FindPresetIndex(_config.DefaultPresetId);
        }

        public void BeginShutdown()
        {
            Volatile.Write(ref _shuttingDown, true);
            lock (_stateLock)
            {
                _activeEnterToken = default;
            }
            Volatile.Write(ref _emergencyExitLatched, 0);
            while (_pendingRequests.TryDequeue(out _)) { }
        }

        private bool IsActiveEnterTokenLiveLocked() =>
            _activeEnterToken.IsValid &&
            _activeEnterToken.SessionGeneration == Volatile.Read(ref _sessionGeneration) &&
            _activeEnterToken.RoomGeneration == Volatile.Read(ref _roomGeneration);

        public bool TryAcquireEnterToken(long nowMs, out string rejectReason) =>
            TryAcquireEnterToken(nowMs, out _, out rejectReason);

        public bool TryAcquireEnterToken(long nowMs, out EnterRequestToken token, out string rejectReason)
        {
            token = default;
            rejectReason = "";
            if (!_pluginEnabled || Volatile.Read(ref _shuttingDown))
            {
                rejectReason = "plugin disabled or shutting down";
                return false;
            }

            lock (_stateLock)
            {
                if (!IsActiveEnterTokenLiveLocked())
                    _activeEnterToken = default;

                if (_boundContinuityDisqualified || _lifecycle == RoomLifecycleState.SessionDisabled)
                {
                    rejectReason = "session continuity quarantined; reload save or start a fresh session to re-enter Test Room";
                    return false;
                }
                if (_lifecycle is RoomLifecycleState.TeleportingIn or RoomLifecycleState.AwaitingViewBuild or RoomLifecycleState.HeroDead or RoomLifecycleState.ReturningOut or RoomLifecycleState.CleanupPending or RoomLifecycleState.AwaitingRespawnForReturn or RoomLifecycleState.Suspended)
                {
                    rejectReason = "room transition already in progress (" + _lifecycle + ")";
                    return false;
                }
                if (nowMs - _lastEnterTokenMs < 650)
                {
                    rejectReason = "entry cooldown active";
                    return false;
                }
                if (IsActiveEnterTokenLiveLocked())
                {
                    rejectReason = "enter token already pending";
                    return false;
                }
                _lastEnterTokenMs = nowMs;
                long seq = ++_enterTokenSeq;
                token = new EnterRequestToken(Volatile.Read(ref _sessionGeneration), Volatile.Read(ref _roomGeneration), seq);
                _activeEnterToken = token;
                return true;
            }
        }

        public void ReleaseEnterToken(EnterRequestToken token)
        {
            if (!token.IsValid) return;
            lock (_stateLock)
            {
                if (_activeEnterToken.IsValid &&
                    _activeEnterToken.SessionGeneration == token.SessionGeneration &&
                    _activeEnterToken.RoomGeneration == token.RoomGeneration &&
                    _activeEnterToken.Sequence == token.Sequence)
                {
                    _activeEnterToken = default;
                    _lastEnterTokenMs = 0L;
                }
            }
        }

        public void QueueEnterRequest(EnterRequestToken token)
        {
            if (Volatile.Read(ref _shuttingDown) || !token.IsValid) return;
            _pendingRequests.Enqueue(new QueuedRequest(RequestKind.EnterTestRoom, token));
        }

        public void QueueRequest(RequestKind req)
        {
            if (Volatile.Read(ref _shuttingDown)) return;
            if (req == RequestKind.EnterTestRoom)
            {
                EnterRequestToken tok;
                lock (_stateLock)
                {
                    tok = IsActiveEnterTokenLiveLocked() ? _activeEnterToken : default;
                }
                if (tok.IsValid)
                    _pendingRequests.Enqueue(new QueuedRequest(RequestKind.EnterTestRoom, tok));
                return;
            }

            if (req == RequestKind.EmergencyExit)
            {
                RoomLifecycleState cur = _lifecycle;
                bool hasSavedOrigin = Volatile.Read(ref _hasSavedOriginAtomic) != 0;
                bool returnCompleted = Volatile.Read(ref _returnCompletedNoTeleportAtomic) != 0;
                if (!returnCompleted &&
                    cur != RoomLifecycleState.Idle &&
                    cur != RoomLifecycleState.SessionDisabled &&
                    cur != RoomLifecycleState.ReturningOut &&
                    cur != RoomLifecycleState.AwaitingRespawnForReturn &&
                    !(cur == RoomLifecycleState.CleanupPending && !hasSavedOrigin))
                {
                    Volatile.Write(ref _emergencyExitLatched, 1);
                }
            }
            _pendingRequests.Enqueue(new QueuedRequest(req));
        }

        public void NotifyViewBuildResult(int roomGen, bool success, string errorReason)
        {
            lock (_stateLock)
            {
                if (_lifecycle != RoomLifecycleState.AwaitingViewBuild || roomGen != _pendingViewGen)
                    return;

                if (success)
                {
                    _presentationHealthy = true;
                    _lifecycle = RoomLifecycleState.Active;
                    _stateElapsedSec = 0f;
                    _lastStatusEvent = _dockNavValid
                        ? "测试房已就绪 · 踩前方石板召唤升降梯出怪"
                        : "测试房已就绪（警告：升降梯落点 NavMesh 未覆盖，仅可安全环境演示）";
                    PublishSnapshot("", 0f, 0f, true, -1f, 0f, "");
                    return;
                }

                TriggerPresentationRecoveryLocked(roomGen, "view-build-failed: " + errorReason, "视觉渲染初始化失败，正在回滚场景实体");
            }
        }

        // R3-P1-04 & R4-P1-03: Accepted in AwaitingViewBuild, Active, AND HeroDead so presentation loss can never reactivate an invisible room.
        public void NotifyPresentationLost(int roomGen, string reason)
        {
            lock (_stateLock)
            {
                if (roomGen <= 0 || roomGen != Volatile.Read(ref _roomGeneration))
                    return;

                if (_lifecycle == RoomLifecycleState.HeroDead)
                {
                    QueueLivingPawnsForDiscoveryLocked();
                    Ownership.MarkAllPendingCleanup();
                    _livingNpcs.Clear();
                    PlateMachine.ResetAll();
                    ElevatorMachine.Reset();
                    WaveScheduler.Reset();
                    _slowMoPresetIndex = 0;
                    RetirePresentationOnceLocked(reason ?? "presentation-lost-while-dead");
                    _lastStatusEvent = "视觉表现层异常中断，角色复活后将自动安全退出";
                    PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
                    return;
                }

                if (_lifecycle != RoomLifecycleState.AwaitingViewBuild && _lifecycle != RoomLifecycleState.Active)
                    return;

                TriggerPresentationRecoveryLocked(roomGen, reason ?? "presentation-lost", "视觉表现层异常中断，正在安全回收并准备返回");
            }
        }

        private void RetirePresentationOnceLocked(string reason)
        {
            _presentationHealthy = false;
            if (_presentationRetiredForCurrentGen)
                return;

            int curGen = Volatile.Read(ref _roomGeneration);
            if (curGen > 0)
            {
                _presentationRetiredForCurrentGen = true;
                _sink.EnqueueAudioCommand(true, curGen, 0u);
                _sink.EnqueueViewRetire(curGen, reason);
                Interlocked.Increment(ref _roomGeneration);
                if (!IsActiveEnterTokenLiveLocked())
                    _activeEnterToken = default;
            }
        }

        private void TriggerPresentationRecoveryLocked(int roomGen, string reason, string statusMsg)
        {
            _sink.LogError("[coord] presentation failure gen=" + roomGen + ": " + reason + "; initiating CleanupPending + return.");
            QueueLivingPawnsForDiscoveryLocked();
            Ownership.MarkAllPendingCleanup();
            _livingNpcs.Clear();
            PlateMachine.ResetAll();
            ElevatorMachine.Reset();
            WaveScheduler.Reset();
            _slowMoPresetIndex = 0;

            RetirePresentationOnceLocked(reason);

            _returnAfterCleanup = _savedOrigin.Valid;
            _lifecycle = RoomLifecycleState.CleanupPending;
            _stateElapsedSec = 0f;
            _lastStatusEvent = statusMsg;
            PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
        }

        public void OnSystemsCreated(SessionIdentity newSession, string reason)
        {
            lock (_stateLock)
            {
                // R8-P0-01: Reject strictly obsolete positive epochs under _stateLock BEFORE mutating ANY coordinator state!
                int curMin = Volatile.Read(ref _minAcceptedEpoch);
                if (newSession.Epoch > 0 && newSession.Epoch < curMin)
                {
                    _sink.LogWarn("[coord] ignoring out-of-order stale OnSystemsCreated epoch " + newSession.Epoch + " < minAccepted=" + curMin + ".");
                    return;
                }

                _activeEnterToken = default;
                Volatile.Write(ref _emergencyExitLatched, 0);
                Volatile.Write(ref _shuttingDown, false);
                while (_pendingRequests.TryDequeue(out _)) { }

                int nextEpoch = Interlocked.Increment(ref _sessionGeneration);
                int oldRoomGen = Interlocked.Increment(ref _roomGeneration);

                bool sameSimPointers = newSession.IsValid && _boundSession.IsValid &&
                    newSession.GamePtr == _boundSession.GamePtr &&
                    newSession.StoragePtr == _boundSession.StoragePtr;

                // R8-P0-02, R9-P0-01, R10-P0-02, R11-P0-03/P1-03 & R34-P0-01: Unified stash-and-arbitrate across BOTH zero-ptr and matching nonzero-ptr resets!
                // Never include hasObservedArchiveSurvivors in hasActiveObligations so active-empty deferred stashes keep their stashed entries intact.
                bool hasObservedArchiveSurvivors = Ownership.HasObservedLivingArchivedNonControllers();
                bool hasActiveObligations = _boundSession.IsValid &&
                    (Ownership.TotalCount > 0 || AssistTracker.HasAnyOwnedOverride || (_savedOrigin.Valid && !_returnCompletedNoTeleport));
                bool preserveExistingMatchingStash =
                    (_stashedOwnedEntries != null ||
                     _stashedAssistRecords != null ||
                     _stashedInitialHadOwned ||
                     _stashedContinuityDisqualified ||
                     _stashedSavedOrigin.Valid ||
                     (_stashedObservedLivingArchiveKinds != null && _stashedObservedLivingArchiveKinds.Count > 0) ||
                     (_stashedLastFrameNumber >= 0 && _stashedSimGamePtr != IntPtr.Zero)) &&
                    _stashedSimGamePtr != IntPtr.Zero &&
                    (!newSession.IsValid ||
                     (newSession.GamePtr == _stashedSimGamePtr && newSession.StoragePtr == _stashedSimStoragePtr));

                if (hasActiveObligations)
                {
                    if (!newSession.IsValid ||
                        (newSession.GamePtr == _boundSession.GamePtr && newSession.StoragePtr == _boundSession.StoragePtr))
                    {
                        bool sameAsExistingStash = _stashedSimGamePtr == _boundSession.GamePtr && _stashedSimStoragePtr == _boundSession.StoragePtr;
                        _stashedSimGamePtr = _boundSession.GamePtr;
                        _stashedSimStoragePtr = _boundSession.StoragePtr;
                        _stashedLastFrameNumber = sameAsExistingStash
                            ? Math.Max(_stashedLastFrameNumber, _lastVerifiedFrameNumber)
                            : _lastVerifiedFrameNumber;
                        _stashedOwnedEntries = Ownership.TotalCount > 0 ? Ownership.ExportEntriesSnapshot() : null;
                        _stashedInitialHadOwned = Ownership.TotalCount > 0;
                        _stashedPendingDiscoveryPawns = _pendingDiscoveryPawnRaws.Count > 0
                            ? new HashSet<ulong>(_pendingDiscoveryPawnRaws)
                            : (sameAsExistingStash ? _stashedPendingDiscoveryPawns : null);
                        var expRetired = Ownership.ExportRetiredAbsentControllers();
                        if (sameAsExistingStash && _stashedRetiredAbsentControllers != null)
                            expRetired.UnionWith(_stashedRetiredAbsentControllers);
                        _stashedRetiredAbsentControllers = expRetired.Count > 0 ? expRetired : null;
                        var expRetiredPawns = Ownership.ExportRetiredPawns();
                        if (sameAsExistingStash && _stashedRetiredPawns != null)
                            expRetiredPawns.UnionWith(_stashedRetiredPawns);
                        _stashedRetiredPawns = expRetiredPawns.Count > 0 ? expRetiredPawns : null;
                        var expRetiredNonCtrl = Ownership.ExportRetiredNonControllers();
                        if (sameAsExistingStash && _stashedRetiredNonControllers != null)
                            expRetiredNonCtrl.UnionWith(_stashedRetiredNonControllers);
                        _stashedRetiredNonControllers = expRetiredNonCtrl.Count > 0 ? expRetiredNonCtrl : null;
                        var expDesc = new HashSet<ulong>(Ownership.GetProtectedDescendants());
                        if (sameAsExistingStash && _stashedProtectedDescendants != null)
                            expDesc.UnionWith(_stashedProtectedDescendants);
                        _stashedProtectedDescendants = expDesc.Count > 0 ? expDesc : null;
                        var expHeroes = Ownership.ExportProtectedHeroes();
                        if (_savedOrigin.Valid && _savedOriginOwnerHeroRaw != 0UL)
                            expHeroes.Add(_savedOriginOwnerHeroRaw);
                        if (_lastVerifiedHeroRaw != 0UL)
                            expHeroes.Add(_lastVerifiedHeroRaw);
                        if (AssistTracker.HasAnyOwnedOverride)
                        {
                            foreach (ulong aRaw in AssistTracker.GetOwnedEntityRaws())
                            {
                                if (aRaw != 0UL) expHeroes.Add(aRaw);
                            }
                        }
                        if (sameAsExistingStash && _stashedProtectedHeroes != null)
                            expHeroes.UnionWith(_stashedProtectedHeroes);
                        _stashedProtectedHeroes = FilterOutInvalidatedStashHeroes(_stashedSimGamePtr, _stashedSimStoragePtr, expHeroes);
                        var expObsArch = Ownership.ExportObservedLivingArchivedKinds();
                        if (sameAsExistingStash && _stashedObservedLivingArchiveKinds != null)
                        {
                            foreach (var kvObs in _stashedObservedLivingArchiveKinds)
                                expObsArch[kvObs.Key] = kvObs.Value || (expObsArch.TryGetValue(kvObs.Key, out bool curKind) && curKind);
                        }
                        _stashedObservedLivingArchiveKinds = expObsArch.Count > 0 ? expObsArch : null;
                        _stashedAssistRecords = AssistTracker.HasAnyOwnedOverride ? AssistTracker.ExportRecordsCopy() : null;
                        _stashedSavedOrigin = (_savedOrigin.Valid && !_returnCompletedNoTeleport) ? _savedOrigin : default;
                        _stashedOriginHeroRaw = (_savedOrigin.Valid && !_returnCompletedNoTeleport) ? (_savedOriginOwnerHeroRaw != 0UL ? _savedOriginOwnerHeroRaw : _lastVerifiedHeroRaw) : 0UL;
                        _stashedReturnIntent = _savedOrigin.Valid && !_returnCompletedNoTeleport && _savedOriginReturnIntent;
                        _stashedContinuityDisqualified = _boundContinuityDisqualified || (sameAsExistingStash && _stashedContinuityDisqualified);
                        _continuityDeferredLogCount = 0;
                        _continuityPendingResolution = newSession.IsValid;
                    }
                    else
                    {
                        ClearContinuityStashLocked();
                    }
                }
                else if (preserveExistingMatchingStash)
                {
                    // R10-T09, R11-T02/T06, R14-P0-02 & R24-P0-02: Preserve pending stash, controller tombstones, high-water frame, evacuation origin & sticky disqualification across repeated resets.
                    var preservedRetired = Ownership.ExportRetiredAbsentControllers();
                    if (preservedRetired.Count > 0)
                    {
                        _stashedRetiredAbsentControllers ??= new HashSet<ulong>();
                        _stashedRetiredAbsentControllers.UnionWith(preservedRetired);
                    }
                    var preservedPawns = Ownership.ExportRetiredPawns();
                    if (preservedPawns.Count > 0)
                    {
                        _stashedRetiredPawns ??= new HashSet<ulong>();
                        _stashedRetiredPawns.UnionWith(preservedPawns);
                    }
                    var preservedNonCtrl = Ownership.ExportRetiredNonControllers();
                    if (preservedNonCtrl.Count > 0)
                    {
                        _stashedRetiredNonControllers ??= new HashSet<ulong>();
                        _stashedRetiredNonControllers.UnionWith(preservedNonCtrl);
                    }
                    var preservedDesc = Ownership.GetProtectedDescendants();
                    if (preservedDesc.Count > 0)
                    {
                        _stashedProtectedDescendants ??= new HashSet<ulong>();
                        _stashedProtectedDescendants.UnionWith(preservedDesc);
                    }
                    var preservedHeroes = Ownership.ExportProtectedHeroes();
                    if (preservedHeroes.Count > 0 || _stashedProtectedHeroes != null)
                    {
                        var combinedHeroes = new HashSet<ulong>(preservedHeroes);
                        if (_stashedProtectedHeroes != null)
                            combinedHeroes.UnionWith(_stashedProtectedHeroes);
                        _stashedProtectedHeroes = FilterOutInvalidatedStashHeroes(_stashedSimGamePtr, _stashedSimStoragePtr, combinedHeroes);
                    }
                    var preservedObsArch = Ownership.ExportObservedLivingArchivedKinds();
                    if (preservedObsArch.Count > 0)
                    {
                        _stashedObservedLivingArchiveKinds ??= new Dictionary<ulong, bool>();
                        foreach (var kvObs in preservedObsArch)
                            _stashedObservedLivingArchiveKinds[kvObs.Key] = kvObs.Value || (_stashedObservedLivingArchiveKinds.TryGetValue(kvObs.Key, out bool prevKind) && prevKind);
                    }
                    if (_boundSession.IsValid && _boundSession.GamePtr == _stashedSimGamePtr && _boundSession.StoragePtr == _stashedSimStoragePtr)
                    {
                        _stashedLastFrameNumber = Math.Max(_stashedLastFrameNumber, _lastVerifiedFrameNumber);
                        _stashedContinuityDisqualified |= _boundContinuityDisqualified;
                    }
                    _continuityPendingResolution = newSession.IsValid;
                }
                else if (hasObservedArchiveSurvivors && _boundSession.IsValid &&
                         (!newSession.IsValid || (newSession.GamePtr == _boundSession.GamePtr && newSession.StoragePtr == _boundSession.StoragePtr)))
                {
                    ClearContinuityStashLocked();
                    _stashedSimGamePtr = _boundSession.GamePtr;
                    _stashedSimStoragePtr = _boundSession.StoragePtr;
                    _stashedLastFrameNumber = _lastVerifiedFrameNumber;
                    var expObsArchInit = Ownership.ExportObservedLivingArchivedKinds();
                    _stashedObservedLivingArchiveKinds = expObsArchInit.Count > 0 ? expObsArchInit : null;
                    var expRetiredPawnsObs = Ownership.ExportRetiredPawns();
                    _stashedRetiredPawns = expRetiredPawnsObs.Count > 0 ? expRetiredPawnsObs : null;
                    var expRetiredNonCtrlObs = Ownership.ExportRetiredNonControllers();
                    _stashedRetiredNonControllers = expRetiredNonCtrlObs.Count > 0 ? expRetiredNonCtrlObs : null;
                    var expHeroesObs = Ownership.ExportProtectedHeroes();
                    _stashedProtectedHeroes = FilterOutInvalidatedStashHeroes(_stashedSimGamePtr, _stashedSimStoragePtr, expHeroesObs);
                    _stashedContinuityDisqualified = _boundContinuityDisqualified;
                    _continuityPendingResolution = newSession.IsValid;
                }
                else
                {
                    ClearContinuityStashLocked();
                }

                AssistTracker.ClearAll();
                _archiveProbePending = newSession.IsValid;
                _assistReconcileErrorLogCount = 0;
                _lastVerifiedHeroRaw = 0UL;
                _hostArrivalConfirmed = false;
                _suspendEnteredScopeRaw = 0UL;
                _suspendEnteredPosValid = false;
                _suspendEnteredX = _suspendEnteredZ = 0f;
                _fallbackBaselineCaptured = false;
                _fallbackStartScopeRaw = 0UL;
                _fallbackStartPosValid = false;
                _fallbackStartX = _fallbackStartZ = 0f;
                _activeTickHeroRaw = 0UL;
                _teleportDispatchedThisTick = false;
                _returningOutTickedThisTick = false;
                _descendantDiscoveryIncompleteThisTick = false;

                _livingNpcs.Clear();
                _deferredOrphanControllerRaws.Clear();
                _pendingDiscoveryPawnRaws.Clear();
                _pawnsRequiringPostAllocationDescendantScan.Clear();
                // R34-P0-02: Snapshot active verified heroes into durable session-scoped history BEFORE BeginSession clears active _protectedHeroRaws.
                int minAccBeforeReset = Volatile.Read(ref _minAcceptedEpoch);
                if (_boundSession.IsValid && _boundSession.Epoch >= minAccBeforeReset)
                {
                    foreach (ulong prevHeroRaw in Ownership.ExportProtectedHeroes())
                        RecordSessionVerifiedHeroLocked(_boundSession, prevHeroRaw, minAccBeforeReset, clearRetiredInvalidation: false);
                }

                int nextOwnershipGen = Interlocked.Increment(ref _ownershipSessionGeneration);
                Ownership.BeginSession(newSession.GamePtr, newSession.StoragePtr, nextOwnershipGen);

                PlateMachine.ResetAll();
                ElevatorMachine.Reset();
                WaveScheduler.Reset();
                GameplayBreaker.Reset();

                int boundEpoch = newSession.Epoch > 0 ? newSession.Epoch : nextEpoch;
                if (boundEpoch > Volatile.Read(ref _minAcceptedEpoch))
                    Volatile.Write(ref _minAcceptedEpoch, boundEpoch);

                _boundSession = new SessionIdentity(newSession.GamePtr, newSession.StoragePtr, boundEpoch);
                _awaitingPostCreateSystemsBind = !newSession.IsValid;
                _lastVerifiedFrameNumber = -1;
                _boundContinuityDisqualified = false;
                _disqualifiedSuspensionApplied = false;
                _returnTransactionActive = false;
                _returnStageElapsedSec = 0f;
                _awaitingRespawnTransactionActive = false;
                _presentationRetiredForCurrentGen = true;
                _lifecycle = RoomLifecycleState.Idle;
                RestoreSessionVerifiedHeroesLocked(newSession, boundEpoch, Volatile.Read(ref _minAcceptedEpoch));
                _stateElapsedSec = 0f;
                _heroUnboundSec = 0f;
                _groundedArrivalTicks = 0;
                _teleportSeenActive = false;
                _returnTeleportIssued = false;
                _returnIssueAttempts = 0;
                _returnFallbackIssued = false;
                _fallbackTeleportSeenActive = false;
                _returnTransactionActive = false;
                _returnStageElapsedSec = 0f;
                _awaitingRespawnTransactionActive = false;
                _presentationRetiredForCurrentGen = true;
                _returnAfterCleanup = false;
                SetReturnCompletedLocked(false);
                _suspendAwaitingManualExit = false;
                _presentationHealthy = false;
                _anchorInitialized = false;
                _anchorX = _anchorY = _anchorZ = 0f;
                _arrivalRefInitialized = false;
                _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
                _arrivalScopeRaw = 0UL;
                _pendingViewGen = 0;
                ClearSavedOriginLocked();
                _activePlan = null;
                _expectedScopeRaw = 0UL;
                _anchorNavValid = false;
                _dockNavValid = false;
                _slowMoPresetIndex = 0;
                _selectedPresetIndex = TestRoomCatalog.FindPresetIndex(_config.DefaultPresetId);
                _lastStatusEvent = "会话已重置 (" + reason + ")";

                _sink.EnqueueAudioCommand(true, oldRoomGen, 0u);
                _sink.EnqueueViewRetire(oldRoomGen, reason);
                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
            }
        }

        // R6-P0-02: Terminal plugin shutdown archives unretired entities & clears transient state WITHOUT reopening _shuttingDown.
        public void OnTerminalShutdown(string reason)
        {
            lock (_stateLock)
            {
                Volatile.Write(ref _shuttingDown, true);
                _activeEnterToken = default;
                Volatile.Write(ref _emergencyExitLatched, 0);
                while (_pendingRequests.TryDequeue(out _)) { }

                int oldRoomGen = Interlocked.Increment(ref _roomGeneration);
                _livingNpcs.Clear();
                _deferredOrphanControllerRaws.Clear();
                _pendingDiscoveryPawnRaws.Clear();
                _pawnsRequiringPostAllocationDescendantScan.Clear();
                Ownership.BeginSession(IntPtr.Zero, IntPtr.Zero, Interlocked.Increment(ref _ownershipSessionGeneration));
                lock (_heroHistoryLock)
                {
                    _sessionVerifiedHeroes.Clear();
                    _invalidatedStashHeroesByPtrs.Clear();
                    _heroHistoryOverflowEpoch = -1;
                }
                PlateMachine.ResetAll();
                ElevatorMachine.Reset();
                WaveScheduler.Reset();
                AssistTracker.DisableRequestsKeepOwnership();
                ClearContinuityStashLocked();
                _archiveProbePending = false;
                _assistReconcileErrorLogCount = 0;
                _lastVerifiedHeroRaw = 0UL;
                _hostArrivalConfirmed = false;
                _suspendEnteredScopeRaw = 0UL;
                _suspendEnteredPosValid = false;
                _suspendEnteredX = _suspendEnteredZ = 0f;
                _fallbackBaselineCaptured = false;
                _fallbackStartScopeRaw = 0UL;
                _fallbackStartPosValid = false;
                _fallbackStartX = _fallbackStartZ = 0f;
                _activeTickHeroRaw = 0UL;
                _teleportDispatchedThisTick = false;
                _descendantDiscoveryIncompleteThisTick = false;

                _boundSession = default;
                _awaitingPostCreateSystemsBind = false;
                _lastVerifiedFrameNumber = -1;
                _boundContinuityDisqualified = false;
                _disqualifiedSuspensionApplied = false;
                _returnTransactionActive = false;
                _returnStageElapsedSec = 0f;
                _awaitingRespawnTransactionActive = false;
                _presentationRetiredForCurrentGen = true;
                _lifecycle = RoomLifecycleState.Idle;
                SetReturnCompletedLocked(false);
                _presentationHealthy = false;
                _anchorInitialized = false;
                _anchorX = _anchorY = _anchorZ = 0f;
                _arrivalRefInitialized = false;
                _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
                _arrivalScopeRaw = 0UL;
                _pendingViewGen = 0;
                ClearSavedOriginLocked();
                _activePlan = null;
                _expectedScopeRaw = 0UL;
                _lastStatusEvent = "插件卸载收尾 (" + reason + ")";

                _sink.EnqueueAudioCommand(true, oldRoomGen, 0u);
                _sink.EnqueueViewRetire(oldRoomGen, reason);
                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
            }
        }

        public void TickFrame(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (!_pluginEnabled || Volatile.Read(ref _shuttingDown) || !fs.IsVerified || bridge == null)
                return;

            lock (_stateLock)
            {
                if (Volatile.Read(ref _shuttingDown))
                    return;

                _teleportDispatchedThisTick = false;
                _descendantDiscoveryIncompleteThisTick = false;
                var tickProbeCache = new FrameProbeCache();
                int minEpoch = Volatile.Read(ref _minAcceptedEpoch);

                // R7-P0-01 & R8-P0-01: Reject strictly stale positive epochs BEFORE any state mutation (including _runtimeSurvivalDetected & incomplete-identity suspension!).
                if (fs.Session.Epoch > 0 && fs.Session.Epoch < minEpoch)
                {
                    _sink.LogWarn("[coord] rejecting stale session epoch " + fs.Session.Epoch + " < minAccepted=" + minEpoch + ".");
                    return;
                }

                // R4-P0-01: Fail closed on incomplete incoming session identity (never bypass foreign check on partial Zero pointers).
                if (!fs.Session.IsValid)
                {
                    if (_lifecycle != RoomLifecycleState.Idle &&
                        _lifecycle != RoomLifecycleState.SessionDisabled &&
                        _lifecycle != RoomLifecycleState.Suspended)
                    {
                        SuspendOnUnauthorizedFrame("incomplete-session-identity");
                    }
                    ClearEnterOnlyRequests();
                    return;
                }

                // R6-P0-01: Unconditional stale-epoch rejection (catches Epoch==0 too) BEFORE pointer-validity checks.
                if (fs.Session.Epoch < minEpoch)
                {
                    _sink.LogWarn("[coord] rejecting stale session epoch " + fs.Session.Epoch + " < minAccepted=" + minEpoch + ".");
                    return;
                }

                // R3-P0-02, R3-P1-08 & R5-P0-01: Reject foreign session frames (pointer OR epoch mismatch) BEFORE touching requests/latches.
                if (_boundSession.IsValid &&
                    (fs.Session.GamePtr != _boundSession.GamePtr ||
                     fs.Session.StoragePtr != _boundSession.StoragePtr ||
                     fs.Session.Epoch != _boundSession.Epoch))
                {
                    if (fs.Session.Epoch < _boundSession.Epoch)
                    {
                        _sink.LogWarn("[coord] ignoring stale session epoch " + fs.Session.Epoch + " < " + _boundSession.Epoch + ".");
                        return;
                    }
                    if (Ownership.TotalCount > 0 ||
                        AssistTracker.HasAnyOwnedOverride ||
                        HasUnresolvedStashedObligationsLocked() ||
                        (_lifecycle != RoomLifecycleState.Idle && _lifecycle != RoomLifecycleState.SessionDisabled) ||
                        _savedOrigin.Valid)
                    {
                        // R13-P0-02, R14-P1-03, R15-P1-01, R17-P0-01, R33-P0-02 & R33-P1-02: Preserve verified incoming foreign hero identity
                        // for later bind while stripping & protecting that hero in its own matching archive without contaminating the active session.
                        if (fs.HeroBoundValid && fs.HeroExists && fs.HeroRaw != 0UL)
                        {
                            RecordSessionVerifiedHeroLocked(fs.Session, fs.HeroRaw, minEpoch);
                            Ownership.PurgeHeroFromAllAncestry(fs.Session.GamePtr, fs.Session.StoragePtr, fs.HeroRaw, includeActiveSession: false);
                        }
                        if (Ownership.HasArchivedEntitiesForSession(fs.Session.GamePtr, fs.Session.StoragePtr))
                        {
                            Ownership.RetireArchivedEntitiesConfirmedAbsent(
                                fs.Session.GamePtr,
                                fs.Session.StoragePtr,
                                raw => QueryEntityExistsCached(bridge, raw, tickProbeCache),
                                out _);
                        }
                        _sink.LogWarn("[coord] ignoring foreign session frame without consuming original requests (owned=" + Ownership.TotalCount + ").");
                        return;
                    }
                    if (!fs.GateAllows || fs.ConnectedPlayers > 1)
                    {
                        // R12-P0-02, R13-P0-01/02, R14-P0-01/02 & R15-P0-01: Record matching stash evidence, prune confirmed-absent entities & strip verified hero with ZERO native writes.
                        ObserveUnauthorizedFrameEvidenceLocked(fs, bridge, tickProbeCache);
                        return;
                    }
                    OnSystemsCreated(fs.Session, "AuthorizedNewSession");
                }

                // Authorize bound session frame before any state mutation.
                if (!fs.GateAllows || fs.ConnectedPlayers > 1)
                {
                    // R12-P0-02, R13-P0-01/02, R14-P0-01/02 & R15-P0-01: Record matching high-water/absence/hero-collision evidence & strip hero from save suppression safely.
                    ObserveUnauthorizedFrameEvidenceLocked(fs, bridge, tickProbeCache);
                    if (_lifecycle != RoomLifecycleState.Idle &&
                        _lifecycle != RoomLifecycleState.SessionDisabled &&
                        _lifecycle != RoomLifecycleState.Suspended)
                    {
                        SuspendOnUnauthorizedFrame(fs.ConnectedPlayers > 1 ? "multiplayer-active" : "gate-revoked");
                    }
                    ClearEnterOnlyRequests();
                    return;
                }

                // R8-P0-01: Update runtime survival flag ONLY after epoch, foreign-session, and gate authorization succeed!
                _runtimeSurvivalDetected = fs.RuntimeSurvivalEnabled;
                _activeTickHeroRaw = fs.HeroRaw;
                try
                {
                    if (!_boundSession.IsValid && fs.Session.IsValid)
                    {
                        bool needResolve = _awaitingPostCreateSystemsBind ||
                                           _stashedSimGamePtr != IntPtr.Zero ||
                                           _stashedInitialHadOwned ||
                                           (_stashedOwnedEntries != null && _stashedOwnedEntries.Count > 0) ||
                                           (_stashedAssistRecords != null && _stashedAssistRecords.Count > 0) ||
                                           (_stashedObservedLivingArchiveKinds != null && _stashedObservedLivingArchiveKinds.Count > 0) ||
                                           _stashedSavedOrigin.Valid;
                        _awaitingPostCreateSystemsBind = false;

                        if (fs.Session.Epoch > Volatile.Read(ref _minAcceptedEpoch))
                            Volatile.Write(ref _minAcceptedEpoch, fs.Session.Epoch);
                        _boundSession = fs.Session;
                        Ownership.BeginSession(fs.Session.GamePtr, fs.Session.StoragePtr, Interlocked.Increment(ref _ownershipSessionGeneration));
                        RestoreSessionVerifiedHeroesLocked(fs.Session, fs.Session.Epoch, Volatile.Read(ref _minAcceptedEpoch));

                        if (needResolve)
                        {
                            _continuityPendingResolution = true;
                        }
                        else
                        {
                            _archiveProbePending = true;
                        }
                    }

                    // R9-P0-01..02, R10-P0-01..03 & R11-P0-01..03/P1-03: Resolve sticky tri-state continuity!
                    if (_continuityPendingResolution)
                    {
                        if (!ResolvePostCreateSystemsContinuityLocked(fs, bridge, tickProbeCache))
                        {
                            // R11-P0-02: Even when continuity defers, exclude a verified active hero from all matching ownership/archives!
                            ExcludeVerifiedHeroFromMatchingOwnershipLocked(fs);
                            return;
                        }
                    }

                    // R11-P0-02: Independently exclude positively identified local hero from ALL matching active and archived ownership records!
                    if (ExcludeVerifiedHeroFromMatchingOwnershipLocked(fs))
                        _boundContinuityDisqualified = true;
                    if (fs.HeroBoundValid && fs.HeroExists && fs.HeroRaw != 0UL)
                    {
                        _lastVerifiedHeroRaw = fs.HeroRaw;
                        Ownership.ProtectHeroIdentity(fs.HeroRaw);
                        if (_boundSession.IsValid)
                            RecordSessionVerifiedHeroLocked(_boundSession, fs.HeroRaw, Volatile.Read(ref _minAcceptedEpoch));
                    }

                    // Sec 4.2, R10-T10, R15-P0-01, R16-P0-01, R17-P0-01 & R23-P0-05B: Keep reading matching archives on EVERY eligible verified frame until positively retired,
                    // preserving non-destructive RetainedAncestryRaws until a complete DiscoverOwnedDescendants scan flushes it!
                    if (_boundSession.IsValid &&
                        (_archiveProbePending || Ownership.HasArchivedEntitiesForSession(_boundSession.GamePtr, _boundSession.StoragePtr)))
                    {
                        Ownership.RetireArchivedEntitiesConfirmedAbsent(
                            _boundSession.GamePtr,
                            _boundSession.StoragePtr,
                            raw => QueryEntityExistsCached(bridge, raw, tickProbeCache),
                            out bool stillThrowing,
                            retainConfirmedAbsentAncestry: true,
                            recordObservedBoundSessionRetirements: true);
                        _archiveProbePending = stillThrowing ||
                            Ownership.HasArchivedEntitiesForSession(_boundSession.GamePtr, _boundSession.StoragePtr);
                    }

                    // R15-P0-02, R16-P1-01 & R17-P1-02: Preserve high-water frame & sticky contradiction consistently,
                    // entering one-shot quarantine suspension and truthful SessionDisabled upon safe departure.
                    bool verifiedRewind = _lastVerifiedFrameNumber >= 0 && fs.FrameNumber < _lastVerifiedFrameNumber;
                    if (verifiedRewind)
                    {
                        if (!_boundContinuityDisqualified)
                        {
                            _boundContinuityDisqualified = true;
                            _sink.LogWarn("[coord] verified frame rewind detected (" + fs.FrameNumber + " < " + _lastVerifiedFrameNumber + "); disqualifying simulation continuity without native cleanup.");
                        }
                    }
                    else if (fs.FrameNumber > _lastVerifiedFrameNumber)
                    {
                        _lastVerifiedFrameNumber = fs.FrameNumber;
                    }

                    if (verifiedRewind || _boundContinuityDisqualified)
                    {
                        PruneConfirmedAbsentActiveOwnershipLocked(fs, bridge, tickProbeCache);
                        if (!_disqualifiedSuspensionApplied)
                        {
                            _disqualifiedSuspensionApplied = true;
                            if (_lifecycle == RoomLifecycleState.Idle)
                            {
                                _lifecycle = RoomLifecycleState.SessionDisabled;
                                _lastStatusEvent = "检测到帧回绕或实体冲突：本会话测试房已安全禁用，请重新加载存档后再次使用";
                                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
                            }
                            else if (_lifecycle != RoomLifecycleState.SessionDisabled &&
                                     !(_lifecycle == RoomLifecycleState.Suspended && _suspendAwaitingManualExit))
                            {
                                SuspendOnUnauthorizedFrame(verifiedRewind ? "verified-frame-rewind" : "continuity-disqualified");
                                _suspendAwaitingManualExit = true;
                                _suspendEnteredScopeRaw = fs.ScopeValid ? fs.ScopeRaw : 0UL;
                                _suspendEnteredPosValid = fs.HasValidHeroTransform;
                                _suspendEnteredX = fs.HeroX;
                                _suspendEnteredZ = fs.HeroZ;
                                ClearSavedOriginLocked();
                                _returnAfterCleanup = false;
                            }
                        }

                        bool hadExitReq = false;
                        _activeEnterToken = default;
                        Volatile.Write(ref _emergencyExitLatched, 0);
                        while (_pendingRequests.TryDequeue(out QueuedRequest qReq))
                        {
                            if (qReq.Kind == RequestKind.EmergencyExit || qReq.Kind == RequestKind.LeaveTestRoom)
                                hadExitReq = true;
                        }
                        if (hadExitReq)
                        {
                            _lastStatusEvent = "检测到帧回绕隔离状态：已禁止旧坐标自动传送，请使用游戏内低语传送离开";
                            PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
                        }

                        if (_lifecycle == RoomLifecycleState.Suspended &&
                            _suspendAwaitingManualExit &&
                            fs.HeroBoundValid &&
                            fs.HeroExists &&
                            !fs.IsTeleporting)
                        {
                            bool departed = EvaluateConfirmedDepartureLocked(fs, 65f, 0f, useHubOffset: false, out _, out _) ||
                                            (!_hostArrivalConfirmed && EvaluatePreArrivalSafeExitLocked(fs));
                            if (departed)
                            {
                                _suspendAwaitingManualExit = false;
                                _presentationHealthy = false;
                                _hostArrivalConfirmed = false;
                                _suspendEnteredScopeRaw = 0UL;
                                _suspendEnteredPosValid = false;
                                _suspendEnteredX = _suspendEnteredZ = 0f;
                                _anchorInitialized = false;
                                _anchorX = _anchorY = _anchorZ = 0f;
                                _arrivalRefInitialized = false;
                                _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
                                _arrivalScopeRaw = 0UL;
                                _lifecycle = RoomLifecycleState.SessionDisabled;
                                _activePlan = null;
                                _expectedScopeRaw = 0UL;
                                _anchorNavValid = false;
                                _dockNavValid = false;
                                _pendingViewGen = 0;
                                _lastStatusEvent = "已安全脱离回绕隔离场地；本会话已禁用测试房，请重新加载存档后再次进入";
                                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
                            }
                        }
                        return;
                    }

                    // R2-P1-01, R3-P1-08 & R15-P0-03: On hero-unbound frames, run strictly read-only confirmed-absent pruning BEFORE returning,
                    // without invoking native mutating pre-tick cleanup!
                    if (!fs.HeroBoundValid || !fs.HeroExists || !fs.PlayerRefValid)
                    {
                        PruneConfirmedAbsentActiveOwnershipLocked(fs, bridge, tickProbeCache);
                        if (_lifecycle != RoomLifecycleState.Idle && _lifecycle != RoomLifecycleState.SessionDisabled)
                        {
                            _heroUnboundSec += Math.Clamp(fs.DtSec, 0f, 0.25f);
                            if (_heroUnboundSec > 3.0f &&
                                _lifecycle != RoomLifecycleState.Suspended &&
                                _lifecycle != RoomLifecycleState.AwaitingRespawnForReturn &&
                                _lifecycle != RoomLifecycleState.CleanupPending)
                            {
                                SuspendOnUnauthorizedFrame("hero-binding-lost");
                            }
                        }
                        ClearEnterOnlyRequests();
                        return;
                    }

                    // R5-P1-01 & R6-P1-04: Discover current-frame controller dependencies safely once hero binding is valid.
                    RunSafePreTickReconciliationLocked(bridge, fs.HeroRaw);
                    if (_savedOrigin.Valid && _savedOriginOwnerHeroRaw != 0UL &&
                        (!fs.HeroBoundValid || fs.HeroRaw != _savedOriginOwnerHeroRaw))
                    {
                        ProbeAndInvalidateAbsentActiveOriginLocked(bridge, tickProbeCache);
                    }

                    _heroUnboundSec = 0f;

                    try
                    {
                        // R4-P1-06 & R10-P1-01: Continuously reconcile per-entity assist restorations; native faults stay contained without starving EmergencyExit.
                        ReconcileOwnedAssistsLocked(fs, bridge, releaseActiveHeroToo: _lifecycle != RoomLifecycleState.Active && _lifecycle != RoomLifecycleState.HeroDead);

                        DrainRequestsLocked(fs, bridge);

                        // R4-P1-05, R6-P1-02 & R7-P1-01: Enforce latched emergency exit ONLY when saved origin remains valid and return hasn't completed.
                        if (Volatile.Read(ref _emergencyExitLatched) != 0 &&
                            !_returnCompletedNoTeleport &&
                            _lifecycle != RoomLifecycleState.Idle &&
                            _lifecycle != RoomLifecycleState.SessionDisabled &&
                            _lifecycle != RoomLifecycleState.ReturningOut &&
                            _lifecycle != RoomLifecycleState.AwaitingRespawnForReturn &&
                            !(_lifecycle == RoomLifecycleState.CleanupPending && !_savedOrigin.Valid) &&
                            !(_lifecycle == RoomLifecycleState.Suspended && _suspendAwaitingManualExit))
                        {
                            BeginLeaveLocked(fs, bridge, isEmergency: true, userInitiated: true);
                        }

                        // R4-P1-04, R6-P1-03, R10-P1-03 & R11-P1-02: Authoritative manual suspension stays paused ahead of GameplayBreaker;
                        // NEVER accept departure while IsTeleporting, and require affirmative spatial/scope exit proof!
                        if (_lifecycle == RoomLifecycleState.Suspended && _suspendAwaitingManualExit)
                        {
                            bool departed = !fs.IsTeleporting &&
                                (EvaluateConfirmedDepartureLocked(fs, 65f, 0f, useHubOffset: false, out _, out _) ||
                                 (!_hostArrivalConfirmed && EvaluatePreArrivalSafeExitLocked(fs)));
                            if (departed && Ownership.TotalCount == 0)
                            {
                                _suspendAwaitingManualExit = false;
                                Volatile.Write(ref _emergencyExitLatched, 0);
                                SetReturnCompletedLocked(false);
                                _deferredOrphanControllerRaws.Clear();
                                _presentationHealthy = false;
                                _hostArrivalConfirmed = false;
                                _suspendEnteredScopeRaw = 0UL;
                                _suspendEnteredPosValid = false;
                                _suspendEnteredX = _suspendEnteredZ = 0f;
                                _fallbackBaselineCaptured = false;
                                _fallbackStartScopeRaw = 0UL;
                                _fallbackStartPosValid = false;
                                _fallbackStartX = _fallbackStartZ = 0f;
                                _anchorInitialized = false;
                                _anchorX = _anchorY = _anchorZ = 0f;
                                _arrivalRefInitialized = false;
                                _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
                                _arrivalScopeRaw = 0UL;
                                _lifecycle = RoomLifecycleState.Idle;
                                _activePlan = null;
                                ClearSavedOriginLocked();
                                _expectedScopeRaw = 0UL;
                                _anchorNavValid = false;
                                _dockNavValid = false;
                                _pendingViewGen = 0;
                                _lastStatusEvent = "已通过手动传送离开测试场地";
                                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
                            }
                            else
                            {
                                PublishSnapshot("", fs.HasValidHeroTransform ? fs.HeroY - _anchorY : 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                            }
                            return;
                        }

                        if (GameplayBreaker.IsTripped)
                        {
                            if (_lifecycle != RoomLifecycleState.Idle &&
                                _lifecycle != RoomLifecycleState.SessionDisabled &&
                                _lifecycle != RoomLifecycleState.CleanupPending &&
                                _lifecycle != RoomLifecycleState.ReturningOut &&
                                _lifecycle != RoomLifecycleState.AwaitingRespawnForReturn)
                            {
                                BeginCleanupPendingLocked(fs, bridge, "gameplay-breaker", returnHeroAfterCleanup: _savedOrigin.Valid);
                            }
                            if (_lifecycle == RoomLifecycleState.CleanupPending)
                                TickCleanupPendingLocked(fs, bridge);
                            else if (_lifecycle == RoomLifecycleState.AwaitingRespawnForReturn)
                                TickAwaitingRespawnForReturnLocked(fs, bridge);
                            else if (_lifecycle == RoomLifecycleState.ReturningOut)
                                TickReturningOutLocked(fs, bridge);
                            return;
                        }

                        switch (_lifecycle)
                        {
                            case RoomLifecycleState.Suspended:
                                BeginCleanupPendingLocked(fs, bridge, "resume-cleanup", returnHeroAfterCleanup: !_returnCompletedNoTeleport && _savedOrigin.Valid);
                                TickCleanupPendingLocked(fs, bridge);
                                break;

                            case RoomLifecycleState.TeleportingIn:
                                TickTeleportingInLocked(fs, bridge);
                                break;

                            case RoomLifecycleState.AwaitingViewBuild:
                                TickAwaitingViewBuildLocked(fs, bridge);
                                break;

                            case RoomLifecycleState.Active:
                                TickActiveRoomLocked(fs, bridge);
                                break;

                            case RoomLifecycleState.HeroDead:
                                TickHeroDeadLocked(fs, bridge);
                                break;

                            case RoomLifecycleState.AwaitingRespawnForReturn:
                                TickAwaitingRespawnForReturnLocked(fs, bridge);
                                break;

                            case RoomLifecycleState.CleanupPending:
                                TickCleanupPendingLocked(fs, bridge);
                                break;

                            case RoomLifecycleState.ReturningOut:
                                TickReturningOutLocked(fs, bridge);
                                break;
                        }
                    }
                    catch (Exception e)
                    {
                        if (GameplayBreaker.Record(e, _sink.LogError))
                            _sink.LogError("[coord] GameplayBreaker tripped; entering CleanupPending (cleanup executor remains active).");
                        EnterRecoveryAfterExceptionLocked(fs, "simulation-exception");
                    }
                }
                finally
                {
                    _activeTickHeroRaw = 0UL;
                    _teleportDispatchedThisTick = false;
                    _returningOutTickedThisTick = false;
                    _descendantDiscoveryIncompleteThisTick = false;
                }
            }
        }

        private void QueueLivingPawnsForDiscoveryLocked()
        {
            for (int i = 0; i < _livingNpcs.Count; i++)
            {
                if (_livingNpcs[i].PawnRaw != 0UL)
                    _pendingDiscoveryPawnRaws.Add(_livingNpcs[i].PawnRaw);
            }
        }

        private void EnterRecoveryAfterExceptionLocked(in NativeFrameState fs, string reason)
        {
            // Keep assist baseline if alive-restore isn't verified yet; do NOT invoke potentially throwing native cleanup inside catch!
            if (AssistTracker.HasAnyOwnedOverride)
                AssistTracker.DisableRequestsKeepOwnership();
            QueueLivingPawnsForDiscoveryLocked();
            Ownership.MarkAllPendingCleanup();
            _livingNpcs.Clear();
            PlateMachine.ResetAll();
            ElevatorMachine.Reset();
            WaveScheduler.Reset();
            _slowMoPresetIndex = 0;
            _returnAfterCleanup = _savedOrigin.Valid;

            RetirePresentationOnceLocked(reason);

            _lifecycle = RoomLifecycleState.CleanupPending;
            _stateElapsedSec = 0f;
            _lastStatusEvent = "异常安全恢复中 (" + reason + ")";
            _ = fs;
            PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
        }

        private void ClearEnterOnlyRequests()
        {
            int curSess = Volatile.Read(ref _sessionGeneration);
            int curRoom = Volatile.Read(ref _roomGeneration);
            var preserved = new List<QueuedRequest>();
            bool clearedMatchingPending = false;
            while (_pendingRequests.TryDequeue(out QueuedRequest req))
            {
                if (req.Kind == RequestKind.EnterTestRoom)
                {
                    if (req.Token.IsValid &&
                        _activeEnterToken.IsValid &&
                        req.Token.SessionGeneration == curSess &&
                        req.Token.RoomGeneration == curRoom &&
                        req.Token.SessionGeneration == _activeEnterToken.SessionGeneration &&
                        req.Token.RoomGeneration == _activeEnterToken.RoomGeneration &&
                        req.Token.Sequence == _activeEnterToken.Sequence)
                    {
                        clearedMatchingPending = true;
                    }
                    continue;
                }
                preserved.Add(req);
            }
            if (clearedMatchingPending)
                _activeEnterToken = default;
            for (int i = 0; i < preserved.Count; i++)
                _pendingRequests.Enqueue(preserved[i]);
        }

        private void DrainRequestsLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            bool hasEmergency = false;
            bool hasLeave = false;
            bool hasValidEnter = false;
            int curSess = Volatile.Read(ref _sessionGeneration);
            int curRoom = Volatile.Read(ref _roomGeneration);
            while (_pendingRequests.TryDequeue(out QueuedRequest req))
            {
                switch (req.Kind)
                {
                    case RequestKind.EmergencyExit:
                        hasEmergency = true;
                        break;
                    case RequestKind.LeaveTestRoom:
                        hasLeave = true;
                        break;
                    case RequestKind.EnterTestRoom:
                        if (req.Token.IsValid &&
                            _activeEnterToken.IsValid &&
                            req.Token.SessionGeneration == curSess &&
                            req.Token.RoomGeneration == curRoom &&
                            req.Token.SessionGeneration == _activeEnterToken.SessionGeneration &&
                            req.Token.RoomGeneration == _activeEnterToken.RoomGeneration &&
                            req.Token.Sequence == _activeEnterToken.Sequence)
                        {
                            hasValidEnter = true;
                            _activeEnterToken = default;
                        }
                        else
                        {
                            _sink.LogWarn("[coord] ignored stale cross-session/generation EnterTestRoom request.");
                        }
                        break;
                }
            }

            // R15-P1-03: Prioritize evacuation over enter/recenter and never dispatch competing teleports on the same tick.
            if (hasEmergency)
            {
                BeginLeaveLocked(fs, bridge, isEmergency: true, userInitiated: true);
                return;
            }
            if (hasLeave)
            {
                BeginLeaveLocked(fs, bridge, isEmergency: false, userInitiated: true);
                return;
            }
            if (hasValidEnter)
            {
                BeginEnterLocked(fs, bridge);
            }
        }

        private void SuspendOnUnauthorizedFrame(string reason)
        {
            AssistTracker.DisableRequestsKeepOwnership();
            PlateMachine.ResetAll();
            ElevatorMachine.Reset();
            WaveScheduler.Reset();
            _slowMoPresetIndex = 0;

            QueueLivingPawnsForDiscoveryLocked();
            Ownership.MarkAllPendingCleanup();

            RetirePresentationOnceLocked(reason);

            _lifecycle = RoomLifecycleState.Suspended;
            _stateElapsedSec = 0f;
            _lastStatusEvent = "测试房已挂起等待授权清理 (" + reason + ")";
            PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
        }

        private void BeginCleanupPendingLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, string reason, bool returnHeroAfterCleanup)
        {
            RestoreOwnedAssistsIfLivingHero(fs, bridge);
            CaptureLivingPawnControllersBeforeTeardownLocked(bridge, fs.HeroRaw);
            Ownership.MarkAllPendingCleanup();
            _livingNpcs.Clear();

            PlateMachine.ResetAll();
            ElevatorMachine.Reset();
            WaveScheduler.Reset();
            _slowMoPresetIndex = 0;
            _savedOriginReturnIntent = returnHeroAfterCleanup && _savedOrigin.Valid && _savedOriginReturnIntent;
            _returnAfterCleanup = !_awaitingRespawnTransactionActive && _savedOriginReturnIntent;

            RetirePresentationOnceLocked(reason);

            _lifecycle = RoomLifecycleState.CleanupPending;
            _stateElapsedSec = 0f;
            _lastStatusEvent = "清理回收测试实体 (" + reason + ")";
            RunCleanupExecutorLocked(bridge);
            PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
        }

        private void ConfirmEntityDestroyedLocked(ulong entityRaw, bool retainAncestry = false)
        {
            if (entityRaw == 0UL) return;
            Ownership.ConfirmDestroyedRetainingAncestry(entityRaw, retainAncestry);
            _deferredOrphanControllerRaws.Remove(entityRaw);
            _pendingDiscoveryPawnRaws.Remove(entityRaw);
            _pawnsRequiringPostAllocationDescendantScan.Remove(entityRaw);
        }

        // R28-P0-02: Terminally retire an owned NpcPawn across _livingNpcs, Ownership, and pending-discovery queues,
        // while preserving any genuinely owned child controller obligations in _deferredOrphanControllerRaws.
        private void RetireTrackedPawnTerminallyLocked(ulong pawnRaw, bool retainAncestry = true)
        {
            if (pawnRaw == 0UL) return;
            for (int i = _livingNpcs.Count - 1; i >= 0; i--)
            {
                TrackedNpcState npc = _livingNpcs[i];
                if (npc.PawnRaw == pawnRaw)
                {
                    if (npc.ControllerRaw != 0UL && npc.ControllerRaw != npc.PawnRaw)
                        _deferredOrphanControllerRaws.Add(npc.ControllerRaw);
                    if (npc.InteractionControllerRaw != 0UL && npc.InteractionControllerRaw != npc.PawnRaw)
                        _deferredOrphanControllerRaws.Add(npc.InteractionControllerRaw);
                    _livingNpcs.RemoveAt(i);
                }
            }
            foreach (OwnedEntityEntry owned in Ownership.SnapshotEntries())
            {
                if (owned.ParentPawnRaw == pawnRaw &&
                    RoomOwnershipRegistry.IsControllerKind(owned.Kind) &&
                    owned.EntityRaw != pawnRaw)
                {
                    _deferredOrphanControllerRaws.Add(owned.EntityRaw);
                }
            }
            ConfirmEntityDestroyedLocked(pawnRaw, retainAncestry);
        }

        private bool DiscoverOwnedDescendantsLocked(ITestRoomNativeBridge bridge, ulong protectedHeroRaw)
        {
            if (bridge == null) return false;
            return bridge.DiscoverOwnedDescendants(Ownership, protectedHeroRaw);
        }

        private void RunSafePreTickReconciliationLocked(ITestRoomNativeBridge bridge, ulong protectedHeroRaw = 0UL)
        {
            _descendantDiscoveryIncompleteThisTick = false;
            try
            {
                if (!DiscoverOwnedDescendantsLocked(bridge, protectedHeroRaw))
                {
                    _descendantDiscoveryIncompleteThisTick = true;
                    if (++_reconcileErrorLogCount <= 12)
                        _sink.LogWarn("[coord] descendant scan reported incomplete frame components.");
                }
                else
                {
                    _pawnsRequiringPostAllocationDescendantScan.Clear();
                    if (_boundSession.IsValid)
                    {
                        // R23-P0-05B: Flush prior-frame retained ancestry ONLY AFTER one complete descendant scan has captured any surviving children.
                        Ownership.FlushRetainedAncestryAfterCompleteScan(_boundSession.GamePtr, _boundSession.StoragePtr);
                    }
                }
            }
            catch (Exception e)
            {
                _descendantDiscoveryIncompleteThisTick = true;
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] descendant discovery fault contained: " + e.GetType().Name + ": " + e.Message);
            }
            try
            {
                ReconcilePendingDiscoveryPawnsLocked(bridge, protectedHeroRaw);
            }
            catch (Exception e)
            {
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] pending pawn discovery fault contained: " + e.GetType().Name + ": " + e.Message);
            }
            try
            {
                ReconcileMissingLivingPawnsLocked(bridge);
            }
            catch (Exception e)
            {
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] missing-pawn reconciliation fault contained: " + e.GetType().Name + ": " + e.Message);
            }
            try
            {
                ReconcileCorpsesLocked(bridge);
            }
            catch (Exception e)
            {
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] corpse reconciliation fault contained: " + e.GetType().Name + ": " + e.Message);
            }
            try
            {
                ReconcileConfirmedAbsentOwnedEntitiesLocked(bridge);
            }
            catch (Exception e)
            {
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] absent entity reconciliation fault contained: " + e.GetType().Name + ": " + e.Message);
            }
            try
            {
                ReconcileDeferredOrphanControllersLocked(bridge);
            }
            catch (Exception e)
            {
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] deferred orphan reconciliation fault contained: " + e.GetType().Name + ": " + e.Message);
            }
            try
            {
                ReconcileDetachedLiveControllersLocked(bridge);
            }
            catch (Exception e)
            {
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] detached live controller reconciliation fault contained: " + e.GetType().Name + ": " + e.Message);
            }
            try
            {
                RunCleanupExecutorLocked(bridge, protectedHeroRaw);
            }
            catch (Exception e)
            {
                if (++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] cleanup executor fault contained: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private void AdoptOrProtectDiscoveredControllerLocked(
            ulong ctrlRaw,
            OwnedEntityKind kind,
            ulong parentPawnRaw,
            ulong heroRaw,
            bool rescuePending)
        {
            if (ctrlRaw == 0UL || parentPawnRaw == 0UL || ctrlRaw == parentPawnRaw ||
                (heroRaw != 0UL && ctrlRaw == heroRaw) ||
                Ownership.IsProtectedHeroInActiveOrMatchingArchive(ctrlRaw))
            {
                return;
            }
            if (!Ownership.TryGet(parentPawnRaw, out var parentEntry) || parentEntry.Kind != OwnedEntityKind.NpcPawn)
                return;

            if (Ownership.TryGet(ctrlRaw, out var existing))
            {
                if (RoomOwnershipRegistry.IsControllerKind(existing.Kind) && rescuePending)
                    Ownership.PromoteControllerLive(ctrlRaw, parentPawnRaw);
                return;
            }

            Ownership.TryRegisterLiveController(ctrlRaw, kind, parentPawnRaw, heroRaw);
        }

        private void CaptureLivingPawnControllersBeforeTeardownLocked(ITestRoomNativeBridge bridge, ulong heroRaw)
        {
            if (bridge == null)
                return;
            try
            {
                if (DiscoverOwnedDescendantsLocked(bridge, heroRaw))
                {
                    _descendantDiscoveryIncompleteThisTick = false;
                    _pawnsRequiringPostAllocationDescendantScan.Clear();
                }
                else
                {
                    _descendantDiscoveryIncompleteThisTick = true;
                }
            }
            catch
            {
                _descendantDiscoveryIncompleteThisTick = true;
            }
            if (_livingNpcs.Count == 0)
                return;
            _ = CollectActiveControllersOnExistingLivingPawns(
                bridge, rescuePending: false, out _, adoptNewLive: true, queueIncompletePawns: true, heroRawOverride: heroRaw);
        }

        // R22-P0-01: Strictly revalidate PendingCleanup NpcPawn ownership and non-hero invariants before reading/marking controllers.
        private void ReconcilePendingDiscoveryPawnsLocked(ITestRoomNativeBridge bridge, ulong heroRaw)
        {
            if (bridge == null || _pendingDiscoveryPawnRaws.Count == 0)
                return;

            var snapshot = new List<ulong>(_pendingDiscoveryPawnRaws);
            for (int i = 0; i < snapshot.Count; i++)
            {
                ulong pawnRaw = snapshot[i];
                if (pawnRaw == 0UL || (heroRaw != 0UL && pawnRaw == heroRaw))
                {
                    _pendingDiscoveryPawnRaws.Remove(pawnRaw);
                    continue;
                }

                if (!Ownership.TryGet(pawnRaw, out var pawnEntry) ||
                    pawnEntry.Kind != OwnedEntityKind.NpcPawn ||
                    !pawnEntry.PendingCleanup)
                {
                    _pendingDiscoveryPawnRaws.Remove(pawnRaw);
                    continue;
                }

                PawnControllerProbeStatus probeStatus = bridge.ProbePawnControllers(pawnRaw, Ownership, out ulong liveAi, out ulong liveInteract);
                if (probeStatus == PawnControllerProbeStatus.Absent || probeStatus == PawnControllerProbeStatus.IncompatibleEntity)
                {
                    if (probeStatus == PawnControllerProbeStatus.IncompatibleEntity)
                        _sink.LogWarn("[coord] pending pawn raw=" + pawnRaw + " now lacks PawnComponent (incompatible replacement); revoking destructive ownership without cleanup.");
                    RetireTrackedPawnTerminallyLocked(pawnRaw, retainAncestry: true);
                    continue;
                }
                if (probeStatus != PawnControllerProbeStatus.CompatiblePawn)
                    continue;

                if (liveAi != 0UL && liveAi != pawnRaw && (heroRaw == 0UL || liveAi != heroRaw))
                {
                    AdoptOrProtectDiscoveredControllerLocked(liveAi, OwnedEntityKind.AiController, pawnRaw, heroRaw, rescuePending: false);
                    if (Ownership.TryGet(liveAi, out var aiEntry) &&
                        aiEntry.Kind == OwnedEntityKind.AiController &&
                        (aiEntry.ParentPawnRaw == pawnRaw || aiEntry.ParentPawnRaw == 0UL))
                    {
                        Ownership.MarkPendingCleanup(liveAi);
                    }
                }
                if (liveInteract != 0UL && liveInteract != pawnRaw && liveInteract != liveAi && (heroRaw == 0UL || liveInteract != heroRaw))
                {
                    AdoptOrProtectDiscoveredControllerLocked(liveInteract, OwnedEntityKind.InteractionController, pawnRaw, heroRaw, rescuePending: false);
                    if (Ownership.TryGet(liveInteract, out var interactEntry) &&
                        interactEntry.Kind == OwnedEntityKind.InteractionController &&
                        (interactEntry.ParentPawnRaw == pawnRaw || interactEntry.ParentPawnRaw == 0UL))
                    {
                        Ownership.MarkPendingCleanup(liveInteract);
                    }
                }
                _pendingDiscoveryPawnRaws.Remove(pawnRaw);
            }
        }

        private void RunCleanupExecutorLocked(ITestRoomNativeBridge bridge, ulong protectedHeroRaw = 0UL)
        {
            List<OwnedEntityEntry> worklist = Ownership.GetOrderedCleanupEntries(includeOrphanProvisional: true);
            if (worklist.Count == 0) return;
            OnCleanupWorklistCapturedForTest?.Invoke(worklist);

            bool discoveryIncomplete = false;
            HashSet<ulong> activeCtrlKeep = _livingNpcs.Count > 0
                ? CollectActiveControllersOnExistingLivingPawns(bridge, rescuePending: true, out discoveryIncomplete, adoptNewLive: true, queueIncompletePawns: false, heroRawOverride: protectedHeroRaw)
                : null;

            ulong heroGuard = protectedHeroRaw != 0UL ? protectedHeroRaw : _activeTickHeroRaw;
            for (int i = 0; i < worklist.Count; i++)
            {
                OwnedEntityEntry entry = worklist[i];
                // R29-P0-02: Revalidate copied worklist entry against authoritative Ownership after active discovery,
                // because active discovery may have terminally retired or altered this entity since worklist capture.
                if (!Ownership.TryGet(entry.EntityRaw, out var currentEntry) ||
                    currentEntry.Kind != entry.Kind ||
                    (!currentEntry.PendingCleanup && !currentEntry.Provisional))
                {
                    continue;
                }
                entry = currentEntry;

                if ((heroGuard != 0UL && entry.EntityRaw == heroGuard) || Ownership.IsProtectedHeroInActiveOrMatchingArchive(entry.EntityRaw))
                {
                    // R10-P0-03 & R30-P0-03: Defensive exclusion at the destructive cleanup boundary — NEVER destroy or save-suppress active or historical protected hero!
                    _sink.LogError("[coord] refused destructive cleanup on entity matching protected hero raw=" + entry.EntityRaw + ".");
                    ConfirmEntityDestroyedLocked(entry.EntityRaw);
                    continue;
                }

                // R22-P0-01, R23-P0-01, R23-P0-02, R23-P0-03 & R23-P0-04:
                // Universal NpcPawn destructive barrier across ALL teardown/retirement paths:
                // verify non-absent existence, complete descendant scan, and fresh ReadLiveControllers BEFORE pawn destruction,
                // cleaning up any non-shared controllers first.
                if (entry.Kind == OwnedEntityKind.NpcPawn)
                {
                    bool pawnExists;
                    try { pawnExists = bridge.EntityExists(entry.EntityRaw); }
                    catch
                    {
                        _pendingDiscoveryPawnRaws.Add(entry.EntityRaw);
                        continue;
                    }

                    if (!pawnExists)
                    {
                        RetireTrackedPawnTerminallyLocked(entry.EntityRaw, retainAncestry: true);
                        continue;
                    }

                    if (_descendantDiscoveryIncompleteThisTick || _pawnsRequiringPostAllocationDescendantScan.Contains(entry.EntityRaw))
                    {
                        _pendingDiscoveryPawnRaws.Add(entry.EntityRaw);
                        continue;
                    }

                    PawnControllerProbeStatus pawnProbe = bridge.ProbePawnControllers(entry.EntityRaw, Ownership, out ulong freshAi, out ulong freshInteract);
                    if (pawnProbe == PawnControllerProbeStatus.Absent || pawnProbe == PawnControllerProbeStatus.IncompatibleEntity)
                    {
                        if (pawnProbe == PawnControllerProbeStatus.IncompatibleEntity)
                            _sink.LogWarn("[coord] cleanup executor blocked on incompatible non-pawn entity raw=" + entry.EntityRaw + "; revoking destructive ownership without cleanup.");
                        RetireTrackedPawnTerminallyLocked(entry.EntityRaw, retainAncestry: true);
                        continue;
                    }
                    if (pawnProbe != PawnControllerProbeStatus.CompatiblePawn)
                    {
                        _pendingDiscoveryPawnRaws.Add(entry.EntityRaw);
                        continue;
                    }

                    _pendingDiscoveryPawnRaws.Remove(entry.EntityRaw);
                    if (freshAi != 0UL && freshAi != entry.EntityRaw && (heroGuard == 0UL || freshAi != heroGuard) && !Ownership.IsProtectedHeroInActiveOrMatchingArchive(freshAi))
                    {
                        AdoptOrProtectDiscoveredControllerLocked(freshAi, OwnedEntityKind.AiController, entry.EntityRaw, heroGuard, rescuePending: false);
                        if ((activeCtrlKeep == null || !activeCtrlKeep.Contains(freshAi)) &&
                            Ownership.TryGet(freshAi, out var freshAiEntry) &&
                            freshAiEntry.Kind == OwnedEntityKind.AiController &&
                            (freshAiEntry.ParentPawnRaw == entry.EntityRaw || freshAiEntry.ParentPawnRaw == 0UL))
                        {
                            Ownership.MarkPendingCleanup(freshAi);
                        }
                    }
                    if (freshInteract != 0UL && freshInteract != entry.EntityRaw && freshInteract != freshAi && (heroGuard == 0UL || freshInteract != heroGuard) && !Ownership.IsProtectedHeroInActiveOrMatchingArchive(freshInteract))
                    {
                        AdoptOrProtectDiscoveredControllerLocked(freshInteract, OwnedEntityKind.InteractionController, entry.EntityRaw, heroGuard, rescuePending: false);
                        if ((activeCtrlKeep == null || !activeCtrlKeep.Contains(freshInteract)) &&
                            Ownership.TryGet(freshInteract, out var freshIntEntry) &&
                            freshIntEntry.Kind == OwnedEntityKind.InteractionController &&
                            (freshIntEntry.ParentPawnRaw == entry.EntityRaw || freshIntEntry.ParentPawnRaw == 0UL))
                        {
                            Ownership.MarkPendingCleanup(freshInteract);
                        }
                    }

                    bool anyControllerStillOwned = false;
                    foreach (OwnedEntityEntry ownedCtrl in Ownership.SnapshotEntries())
                    {
                        if (!Ownership.TryGet(ownedCtrl.EntityRaw, out var curCtrl) ||
                            !RoomOwnershipRegistry.IsControllerKind(curCtrl.Kind) ||
                            Ownership.IsExcludedFromControllerAdoption(curCtrl.EntityRaw))
                        {
                            continue;
                        }
                        bool isPawnCtrl = (curCtrl.ParentPawnRaw == entry.EntityRaw ||
                             (freshAi != 0UL && curCtrl.EntityRaw == freshAi) ||
                             (freshInteract != 0UL && curCtrl.EntityRaw == freshInteract));
                        if (!isPawnCtrl) continue;
                        if ((heroGuard != 0UL && curCtrl.EntityRaw == heroGuard) || Ownership.IsProtectedHeroInActiveOrMatchingArchive(curCtrl.EntityRaw)) continue;
                        if (activeCtrlKeep != null && activeCtrlKeep.Contains(curCtrl.EntityRaw)) continue;
                        if (!discoveryIncomplete)
                        {
                            if (!curCtrl.PendingCleanup)
                                Ownership.MarkPendingCleanup(curCtrl.EntityRaw);
                            if (Ownership.TryGet(curCtrl.EntityRaw, out var latestCtrl) &&
                                RoomOwnershipRegistry.IsControllerKind(latestCtrl.Kind) &&
                                !Ownership.IsExcludedFromControllerAdoption(latestCtrl.EntityRaw))
                            {
                                bridge.CleanupEntity(latestCtrl, Ownership);
                            }
                        }
                        if (Ownership.TryGet(curCtrl.EntityRaw, out _))
                            anyControllerStillOwned = true;
                    }
                    if (anyControllerStillOwned)
                        continue;
                }

                bool isCtrl = entry.Kind == OwnedEntityKind.AiController || entry.Kind == OwnedEntityKind.InteractionController;
                if (isCtrl && Ownership.IsExcludedFromControllerAdoption(entry.EntityRaw))
                    continue;
                if (isCtrl && activeCtrlKeep != null && activeCtrlKeep.Contains(entry.EntityRaw))
                {
                    Ownership.PromoteControllerLive(entry.EntityRaw);
                    continue;
                }
                if (isCtrl && discoveryIncomplete)
                    continue;

                if (!Ownership.TryGet(entry.EntityRaw, out var verifiedEntry) ||
                    verifiedEntry.Kind != entry.Kind ||
                    (!verifiedEntry.PendingCleanup && !verifiedEntry.Provisional))
                {
                    continue;
                }
                if (isCtrl && Ownership.IsExcludedFromControllerAdoption(verifiedEntry.EntityRaw))
                    continue;
                entry = verifiedEntry;

                if (!entry.PendingCleanup)
                    Ownership.MarkPendingCleanup(entry.EntityRaw);
                bridge.CleanupEntity(entry, Ownership);
                if (!Ownership.TryGet(entry.EntityRaw, out _))
                    _pendingDiscoveryPawnRaws.Remove(entry.EntityRaw);
            }
        }

        // R5-P1-01, R6-P1-04, R11-P1-01 & R21-P0-02: Exception-safe LIVE controller discovery;
        // adopts newly discovered compatible controllers and propagates rescue decisions only when live discovery succeeds.
        private HashSet<ulong> CollectActiveControllersOnExistingLivingPawns(
            ITestRoomNativeBridge bridge,
            bool rescuePending,
            out bool discoveryIncomplete,
            bool adoptNewLive = true,
            bool queueIncompletePawns = false,
            ulong heroRawOverride = 0UL)
        {
            discoveryIncomplete = false;
            ulong heroGuard = heroRawOverride != 0UL ? heroRawOverride : _activeTickHeroRaw;
            var keep = new HashSet<ulong>();
            List<(TrackedNpcState Npc, bool Incompatible)> invalidLivingNpcs = null;
            for (int i = 0; i < _livingNpcs.Count; i++)
            {
                TrackedNpcState npc = _livingNpcs[i];
                if (!Ownership.TryGet(npc.PawnRaw, out var trackedPawnEntry) ||
                    trackedPawnEntry.Kind != OwnedEntityKind.NpcPawn ||
                    (rescuePending && trackedPawnEntry.PendingCleanup))
                {
                    continue;
                }
                bool retainCachedFallback = false;
                PawnControllerProbeStatus ctrlStatus = bridge.ProbePawnControllers(npc.PawnRaw, Ownership, out ulong liveAi, out ulong liveInteract);
                if (ctrlStatus == PawnControllerProbeStatus.CompatiblePawn)
                {
                    if (liveAi != 0UL && liveAi != npc.PawnRaw && liveAi != heroGuard && !Ownership.IsProtectedHeroInActiveOrMatchingArchive(liveAi))
                    {
                        keep.Add(liveAi);
                        if (adoptNewLive)
                            AdoptOrProtectDiscoveredControllerLocked(liveAi, OwnedEntityKind.AiController, npc.PawnRaw, heroGuard, rescuePending);
                        else if (rescuePending)
                            Ownership.PromoteControllerLive(liveAi, npc.PawnRaw);
                    }
                    if (liveInteract != 0UL && liveInteract != npc.PawnRaw && liveInteract != liveAi && liveInteract != heroGuard && !Ownership.IsProtectedHeroInActiveOrMatchingArchive(liveInteract))
                    {
                        keep.Add(liveInteract);
                        if (adoptNewLive)
                            AdoptOrProtectDiscoveredControllerLocked(liveInteract, OwnedEntityKind.InteractionController, npc.PawnRaw, heroGuard, rescuePending);
                        else if (rescuePending)
                            Ownership.PromoteControllerLive(liveInteract, npc.PawnRaw);
                    }
                    if (queueIncompletePawns)
                        _pendingDiscoveryPawnRaws.Remove(npc.PawnRaw);
                }
                else if (ctrlStatus == PawnControllerProbeStatus.Absent || ctrlStatus == PawnControllerProbeStatus.IncompatibleEntity)
                {
                    if (queueIncompletePawns)
                        _pendingDiscoveryPawnRaws.Remove(npc.PawnRaw);
                    invalidLivingNpcs ??= new List<(TrackedNpcState, bool)>();
                    invalidLivingNpcs.Add((npc, ctrlStatus == PawnControllerProbeStatus.IncompatibleEntity));
                }
                else
                {
                    retainCachedFallback = true;
                    discoveryIncomplete = true;
                    if (queueIncompletePawns && npc.PawnRaw != 0UL)
                        _pendingDiscoveryPawnRaws.Add(npc.PawnRaw);
                    if (++_reconcileErrorLogCount <= 12)
                        _sink.LogWarn("[coord] ProbePawnControllers fault/unavailable for pawn=" + npc.PawnRaw + " (status=" + ctrlStatus + ").");
                }

                // Retain cached refs ONLY when native existence/controller read threw (never override a successful live read!).
                if (retainCachedFallback)
                {
                    if (npc.ControllerRaw != 0UL && npc.ControllerRaw != npc.PawnRaw)
                        keep.Add(npc.ControllerRaw);
                    if (npc.InteractionControllerRaw != 0UL && npc.InteractionControllerRaw != npc.PawnRaw)
                        keep.Add(npc.InteractionControllerRaw);
                }
            }
            if (invalidLivingNpcs != null)
            {
                for (int i = 0; i < invalidLivingNpcs.Count; i++)
                {
                    TrackedNpcState invNpc = invalidLivingNpcs[i].Npc;
                    bool isIncompat = invalidLivingNpcs[i].Incompatible;
                    if (isIncompat && ++_reconcileErrorLogCount <= 12)
                        _sink.LogWarn("[coord] Retiring incompatible non-pawn entity raw=" + invNpc.PawnRaw + " during active controller collection.");
                    RetirePawnDependenciesLocked(invNpc, keep, discoveryIncomplete);
                    ConfirmEntityDestroyedLocked(invNpc.PawnRaw, retainAncestry: true);
                    _livingNpcs.Remove(invNpc);
                }
            }
            ScrubRetiredControllerCachesLocked();
            return keep;
        }

        // R4-P1-01 & R6-P1-04: Retires pawn & non-shared controllers cleanly when a tracked living pawn disappears outside combat.
        private void ClearContinuityStashLocked()
        {
            _stashedSimGamePtr = IntPtr.Zero;
            _stashedSimStoragePtr = IntPtr.Zero;
            _stashedLastFrameNumber = -1;
            _stashedOwnedEntries = null;
            _stashedInitialHadOwned = false;
            _stashedPendingDiscoveryPawns = null;
            _stashedRetiredAbsentControllers = null;
            _stashedRetiredPawns = null;
            _stashedRetiredNonControllers = null;
            _stashedProtectedDescendants = null;
            _stashedProtectedHeroes = null;
            _stashedObservedLivingArchiveKinds = null;
            _stashedAssistRecords = null;
            _stashedSavedOrigin = default;
            _stashedOriginHeroRaw = 0UL;
            _stashedReturnIntent = false;
            _stashedContinuityDisqualified = false;
            _continuityPendingResolution = false;
            _continuityDeferredLogCount = 0;
        }

        // R11-P0-02, R12-P0-02, R22-P0-03A & R23-P0-05C: Independently exclude a verified active hero raw from matching archives/retained ancestry,
        // and clear active/descendant entries ONLY when the frame belongs to _boundSession (GamePtr, StoragePtr, Epoch)!
        private bool ExcludeVerifiedHeroFromMatchingOwnershipLocked(in NativeFrameState fs)
        {
            if (!fs.Session.IsValid || !fs.HeroBoundValid || !fs.HeroExists || fs.HeroRaw == 0UL)
                return false;

            bool sameBoundSession = _boundSession.IsValid &&
                _boundSession.GamePtr == fs.Session.GamePtr &&
                _boundSession.StoragePtr == fs.Session.StoragePtr &&
                _boundSession.Epoch == fs.Session.Epoch;
            bool hadActiveHeroEntry = sameBoundSession && Ownership.TryGet(fs.HeroRaw, out _);
            if (hadActiveHeroEntry)
                _sink.LogError("[coord] removing active hero raw=" + fs.HeroRaw + " from active ownership registry.");

            if (sameBoundSession)
                Ownership.ProtectHeroIdentity(fs.HeroRaw);
            Ownership.PurgeHeroFromAllAncestry(fs.Session.GamePtr, fs.Session.StoragePtr, fs.HeroRaw, includeActiveSession: sameBoundSession);
            if (sameBoundSession)
            {
                _deferredOrphanControllerRaws.Remove(fs.HeroRaw);
                _pendingDiscoveryPawnRaws.Remove(fs.HeroRaw);
                _pawnsRequiringPostAllocationDescendantScan.Remove(fs.HeroRaw);
            }
            return hadActiveHeroEntry;
        }

        private bool HasUnresolvedStashedObligationsLocked() =>
            (_continuityPendingResolution || _awaitingPostCreateSystemsBind) &&
            ((_stashedOwnedEntries != null && _stashedOwnedEntries.Count > 0) ||
             (_stashedAssistRecords != null && _stashedAssistRecords.Count > 0) ||
             (_stashedObservedLivingArchiveKinds != null && _stashedObservedLivingArchiveKinds.Count > 0) ||
             _stashedSavedOrigin.Valid);

        // R34-P0-01, R35-P0-01 & R36-P1-01: Convert any previously observed living archive-only entity confirmed absent
        // across BOTH bound deferrals AND unauthorized matching frames in the zero-pointer gap BEFORE archive pruning can erase the matching archive entry.
        private void ConvertConfirmedAbsentStashedObservedArchiveLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, FrameProbeCache probeCache)
        {
            if (_stashedObservedLivingArchiveKinds == null ||
                _stashedObservedLivingArchiveKinds.Count == 0 ||
                _stashedContinuityDisqualified ||
                (!_continuityPendingResolution && !_awaitingPostCreateSystemsBind) ||
                _stashedSimGamePtr == IntPtr.Zero ||
                fs.Session.GamePtr != _stashedSimGamePtr ||
                fs.Session.StoragePtr != _stashedSimStoragePtr ||
                (_stashedLastFrameNumber >= 0 && fs.FrameNumber < _stashedLastFrameNumber))
            {
                return;
            }

            List<(ulong Raw, bool IsPawn)> confirmedAbsentObs = null;
            foreach (var kvObs in _stashedObservedLivingArchiveKinds)
            {
                bool? ex = QueryEntityExistsCached(bridge, kvObs.Key, probeCache);
                if (ex.HasValue && !ex.Value)
                    (confirmedAbsentObs ??= new List<(ulong Raw, bool IsPawn)>()).Add((kvObs.Key, kvObs.Value));
            }
            if (confirmedAbsentObs == null)
                return;

            for (int i = 0; i < confirmedAbsentObs.Count; i++)
            {
                var (obsRaw, stashedIsPawn) = confirmedAbsentObs[i];
                _stashedObservedLivingArchiveKinds.Remove(obsRaw);
                if (stashedIsPawn || Ownership.HasArchivedPawn(fs.Session.GamePtr, fs.Session.StoragePtr, obsRaw))
                    (_stashedRetiredPawns ??= new HashSet<ulong>()).Add(obsRaw);
                else
                    (_stashedRetiredNonControllers ??= new HashSet<ulong>()).Add(obsRaw);
            }
            if (_stashedObservedLivingArchiveKinds.Count == 0)
                _stashedObservedLivingArchiveKinds = null;
        }

        private sealed class FrameProbeCache
        {
            public readonly Dictionary<ulong, bool?> Exists = new();
            public readonly Dictionary<ulong, PawnControllerProbeStatus> PawnCompat = new();
        }

        private static bool? QueryEntityExistsCached(ITestRoomNativeBridge bridge, ulong raw, FrameProbeCache probeCache)
        {
            if (raw == 0UL) return false;
            if (probeCache != null && probeCache.Exists.TryGetValue(raw, out bool? cached))
                return cached;
            bool? result = TryQueryEntityExists(bridge, raw);
            if (probeCache != null)
                probeCache.Exists[raw] = result;
            return result;
        }

        private static PawnControllerProbeStatus QueryPawnCompatibilityCached(ITestRoomNativeBridge bridge, ulong raw, FrameProbeCache probeCache)
        {
            if (raw == 0UL || bridge == null)
                return PawnControllerProbeStatus.Absent;
            if (probeCache != null && probeCache.PawnCompat.TryGetValue(raw, out PawnControllerProbeStatus cachedCompat))
                return cachedCompat;

            bool? ex = QueryEntityExistsCached(bridge, raw, probeCache);
            PawnControllerProbeStatus status;
            if (!ex.HasValue)
            {
                status = PawnControllerProbeStatus.FaultedOrUnavailable;
            }
            else if (!ex.Value)
            {
                status = PawnControllerProbeStatus.Absent;
            }
            else
            {
                try { status = bridge.ProbeExistingPawnCompatibility(raw); }
                catch { status = PawnControllerProbeStatus.FaultedOrUnavailable; }
            }

            if (probeCache != null)
                probeCache.PawnCompat[raw] = status;
            return status;
        }

        // R14-P0-01, R15-P0-01 & R27-P0-01: Read-only existence & compatibility probe sharing frame-local FrameProbeCache across stash & archive
        // so Unknown (null) NEVER retires archives while stash stays retained, and Confirmed Absent / IncompatibleEntity prunes uniformly.
        private void PruneConfirmedAbsentStashedCandidatesLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, FrameProbeCache probeCache)
        {
            if (bridge == null || !fs.Session.IsValid)
                return;

            if (_stashedOwnedEntries != null && _stashedOwnedEntries.Count > 0)
            {
                var remaining = new List<OwnedEntityEntry>(_stashedOwnedEntries.Count);
                var confirmedAbsent = new List<ulong>();
                for (int i = 0; i < _stashedOwnedEntries.Count; i++)
                {
                    OwnedEntityEntry e = _stashedOwnedEntries[i];
                    if (e.Kind == OwnedEntityKind.NpcPawn)
                    {
                        PawnControllerProbeStatus st = QueryPawnCompatibilityCached(bridge, e.EntityRaw, probeCache);
                        if (st == PawnControllerProbeStatus.Absent || st == PawnControllerProbeStatus.IncompatibleEntity)
                        {
                            confirmedAbsent.Add(e.EntityRaw);
                            _stashedRetiredPawns ??= new HashSet<ulong>();
                            _stashedRetiredPawns.Add(e.EntityRaw);
                        }
                        else
                            remaining.Add(e);
                        continue;
                    }
                    bool? ex = QueryEntityExistsCached(bridge, e.EntityRaw, probeCache);
                    if (ex.HasValue && !ex.Value)
                    {
                        confirmedAbsent.Add(e.EntityRaw);
                        if (RoomOwnershipRegistry.IsControllerKind(e.Kind))
                        {
                            _stashedRetiredAbsentControllers ??= new HashSet<ulong>();
                            _stashedRetiredAbsentControllers.Add(e.EntityRaw);
                        }
                        else
                        {
                            _stashedRetiredNonControllers ??= new HashSet<ulong>();
                            _stashedRetiredNonControllers.Add(e.EntityRaw);
                        }
                    }
                    else
                    {
                        remaining.Add(e);
                    }
                }
                if (confirmedAbsent.Count > 0)
                {
                    _stashedOwnedEntries = remaining.Count > 0 ? remaining : null;
                    Ownership.RetireSpecificArchivedEntities(fs.Session.GamePtr, fs.Session.StoragePtr, confirmedAbsent, preserveAsRetainedAncestry: true);
                }
            }

            if (_stashedProtectedDescendants != null && _stashedProtectedDescendants.Count > 0)
            {
                List<ulong> absentDescs = null;
                foreach (ulong descRaw in _stashedProtectedDescendants)
                {
                    bool? ex = QueryEntityExistsCached(bridge, descRaw, probeCache);
                    if (ex.HasValue && !ex.Value)
                    {
                        absentDescs ??= new List<ulong>();
                        absentDescs.Add(descRaw);
                    }
                }
                if (absentDescs != null)
                {
                    _stashedRetiredNonControllers ??= new HashSet<ulong>();
                    for (int i = 0; i < absentDescs.Count; i++)
                    {
                        ulong r = absentDescs[i];
                        _stashedProtectedDescendants.Remove(r);
                        _stashedRetiredNonControllers.Add(r);
                    }
                    Ownership.RetireSpecificArchivedEntities(fs.Session.GamePtr, fs.Session.StoragePtr, absentDescs, preserveAsRetainedAncestry: true);
                    if (_stashedProtectedDescendants.Count == 0)
                        _stashedProtectedDescendants = null;
                }
            }

            if (_stashedAssistRecords != null && _stashedAssistRecords.Count > 0)
            {
                List<ulong> absentAssists = null;
                foreach (ulong raw in _stashedAssistRecords.Keys)
                {
                    bool? ex = QueryEntityExistsCached(bridge, raw, probeCache);
                    if (ex.HasValue && !ex.Value)
                    {
                        absentAssists ??= new List<ulong>();
                        absentAssists.Add(raw);
                    }
                }
                if (absentAssists != null)
                {
                    for (int i = 0; i < absentAssists.Count; i++)
                        _stashedAssistRecords.Remove(absentAssists[i]);
                    if (_stashedAssistRecords.Count == 0)
                        _stashedAssistRecords = null;
                }
            }

            ConvertConfirmedAbsentStashedObservedArchiveLocked(fs, bridge, probeCache);

            Ownership.RetireArchivedEntitiesConfirmedAbsent(
                fs.Session.GamePtr,
                fs.Session.StoragePtr,
                raw => QueryEntityExistsCached(bridge, raw, probeCache),
                out _,
                retainConfirmedAbsentAncestry: true,
                recordObservedBoundSessionRetirements: _boundSession.IsValid &&
                    _boundSession.GamePtr == fs.Session.GamePtr &&
                    _boundSession.StoragePtr == fs.Session.StoragePtr);

            // R16-P1-03 & R17-P1-01: Durably invalidate stashed evacuation origin if its owner hero entity is positively confirmed absent.
            ProbeAndInvalidateAbsentStashedOriginLocked(bridge, probeCache);
        }

        private void InvalidateConfirmedAbsentStashedOriginLocked(ulong confirmedAbsentRaw)
        {
            if (confirmedAbsentRaw != 0UL && _stashedSavedOrigin.Valid && _stashedOriginHeroRaw == confirmedAbsentRaw)
            {
                _sink.LogWarn("[coord] confirmed stashed evacuation owner raw=" + _stashedOriginHeroRaw + " absent; invalidating stale stashed origin.");
                _stashedSavedOrigin = default;
                _stashedOriginHeroRaw = 0UL;
                _stashedReturnIntent = false;
            }
        }

        private void ProbeAndInvalidateAbsentStashedOriginLocked(ITestRoomNativeBridge bridge, FrameProbeCache probeCache)
        {
            if (bridge == null || !_stashedSavedOrigin.Valid || _stashedOriginHeroRaw == 0UL)
                return;
            bool? ownerExists = QueryEntityExistsCached(bridge, _stashedOriginHeroRaw, probeCache);
            if (ownerExists.HasValue && !ownerExists.Value)
                InvalidateConfirmedAbsentStashedOriginLocked(_stashedOriginHeroRaw);
        }

        private void InvalidateConfirmedAbsentActiveOriginLocked(ulong confirmedAbsentRaw)
        {
            bool inAuthorizedDeadRespawnFlow = (_lifecycle == RoomLifecycleState.AwaitingRespawnForReturn || _awaitingRespawnTransactionActive) && _deadRespawnSwapState == DeadRespawnSwapState.Armed;
            if (!inAuthorizedDeadRespawnFlow && confirmedAbsentRaw != 0UL && _savedOrigin.Valid && _savedOriginOwnerHeroRaw == confirmedAbsentRaw)
            {
                _sink.LogWarn("[coord] confirmed active evacuation owner raw=" + _savedOriginOwnerHeroRaw + " absent; invalidating stale saved origin.");
                _awaitingRespawnTransactionActive = false;
                ClearSavedOriginLocked();
                _returnAfterCleanup = false;
                Volatile.Write(ref _emergencyExitLatched, 0);
            }
        }

        private void ProbeAndInvalidateAbsentActiveOriginLocked(ITestRoomNativeBridge bridge, FrameProbeCache probeCache)
        {
            bool inAuthorizedDeadRespawnFlow = (_lifecycle == RoomLifecycleState.AwaitingRespawnForReturn || _awaitingRespawnTransactionActive) && _deadRespawnSwapState == DeadRespawnSwapState.Armed;
            if (bridge == null || inAuthorizedDeadRespawnFlow || !_savedOrigin.Valid || _savedOriginOwnerHeroRaw == 0UL)
                return;
            bool? ownerExists = QueryEntityExistsCached(bridge, _savedOriginOwnerHeroRaw, probeCache);
            if (ownerExists.HasValue && !ownerExists.Value)
                InvalidateConfirmedAbsentActiveOriginLocked(_savedOriginOwnerHeroRaw);
        }

        // R15-P0-01, R15-P0-03, R16-P1-02/03 & R27-P0-02: Strictly read-only confirmed-absent & incompatible-pawn pruning across active Ownership,
        // living NPCs (preserving controller dependencies in deferred orphan set), AssistTracker, evacuation owner, and matching archives.
        private void PruneConfirmedAbsentActiveOwnershipLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, FrameProbeCache probeCache)
        {
            if (bridge == null ||
                !fs.Session.IsValid ||
                !_boundSession.IsValid ||
                fs.Session.GamePtr != _boundSession.GamePtr ||
                fs.Session.StoragePtr != _boundSession.StoragePtr ||
                fs.Session.Epoch != _boundSession.Epoch)
            {
                return;
            }

            if (Ownership.TotalCount > 0)
            {
                List<OwnedEntityEntry> snapshot = new(Ownership.SnapshotEntries());
                List<ulong> confirmedAbsentNonPawns = null;
                List<ulong> confirmedRetiredPawns = null;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    OwnedEntityEntry e = snapshot[i];
                    bool retireEntry = false;
                    bool isIncompatiblePawn = false;
                    if (e.Kind == OwnedEntityKind.NpcPawn)
                    {
                        PawnControllerProbeStatus st = QueryPawnCompatibilityCached(bridge, e.EntityRaw, probeCache);
                        if (st == PawnControllerProbeStatus.Absent || st == PawnControllerProbeStatus.IncompatibleEntity)
                        {
                            retireEntry = true;
                            isIncompatiblePawn = st == PawnControllerProbeStatus.IncompatibleEntity;
                        }
                    }
                    else
                    {
                        bool? ex = QueryEntityExistsCached(bridge, e.EntityRaw, probeCache);
                        if (ex.HasValue && !ex.Value)
                            retireEntry = true;
                    }

                    if (retireEntry)
                    {
                        if (e.Kind == OwnedEntityKind.NpcPawn)
                        {
                            if (isIncompatiblePawn && ++_reconcileErrorLogCount <= 12)
                                _sink.LogWarn("[coord] Read-only pruning observed incompatible non-pawn entity raw=" + e.EntityRaw + "; revoking destructive ownership while retaining ancestry.");
                            for (int j = _livingNpcs.Count - 1; j >= 0; j--)
                            {
                                TrackedNpcState npc = _livingNpcs[j];
                                if (npc.PawnRaw == e.EntityRaw)
                                {
                                    if (npc.ControllerRaw != 0UL && npc.ControllerRaw != npc.PawnRaw)
                                        _deferredOrphanControllerRaws.Add(npc.ControllerRaw);
                                    if (npc.InteractionControllerRaw != 0UL && npc.InteractionControllerRaw != npc.PawnRaw)
                                        _deferredOrphanControllerRaws.Add(npc.InteractionControllerRaw);
                                    _livingNpcs.RemoveAt(j);
                                }
                            }
                            for (int k = 0; k < snapshot.Count; k++)
                            {
                                OwnedEntityEntry dep = snapshot[k];
                                if (dep.ParentPawnRaw == e.EntityRaw &&
                                    (dep.Kind == OwnedEntityKind.AiController || dep.Kind == OwnedEntityKind.InteractionController))
                                {
                                    _deferredOrphanControllerRaws.Add(dep.EntityRaw);
                                }
                            }
                            confirmedRetiredPawns ??= new List<ulong>();
                            confirmedRetiredPawns.Add(e.EntityRaw);
                        }

                        ConfirmEntityDestroyedLocked(e.EntityRaw, retainAncestry: e.Kind == OwnedEntityKind.NpcPawn);
                        _deferredOrphanControllerRaws.Remove(e.EntityRaw);
                        if (e.Kind != OwnedEntityKind.NpcPawn)
                        {
                            confirmedAbsentNonPawns ??= new List<ulong>();
                            confirmedAbsentNonPawns.Add(e.EntityRaw);
                        }
                    }
                }
                if (confirmedRetiredPawns != null)
                {
                    Ownership.RetireSpecificArchivedEntities(fs.Session.GamePtr, fs.Session.StoragePtr, confirmedRetiredPawns, preserveAsRetainedAncestry: true);
                }
                if (confirmedAbsentNonPawns != null)
                {
                    Ownership.RetireSpecificArchivedEntities(fs.Session.GamePtr, fs.Session.StoragePtr, confirmedAbsentNonPawns);
                }
            }

            if (AssistTracker.HasAnyOwnedOverride)
            {
                List<ulong> assistRaws = AssistTracker.GetOwnedEntityRaws();
                for (int i = 0; i < assistRaws.Count; i++)
                {
                    bool? ex = QueryEntityExistsCached(bridge, assistRaws[i], probeCache);
                    if (ex.HasValue && !ex.Value)
                        AssistTracker.RemoveEntity(assistRaws[i]);
                }
            }

            List<ulong> descRaws = Ownership.GetProtectedDescendants();
            for (int i = 0; i < descRaws.Count; i++)
            {
                bool? ex = QueryEntityExistsCached(bridge, descRaws[i], probeCache);
                if (ex.HasValue && !ex.Value)
                    Ownership.RetireConfirmedAbsentDescendant(descRaws[i], retainAncestry: true);
            }

            ProbeAndInvalidateAbsentActiveOriginLocked(bridge, probeCache);

            ConvertConfirmedAbsentStashedObservedArchiveLocked(fs, bridge, probeCache);

            Ownership.RetireArchivedEntitiesConfirmedAbsent(
                fs.Session.GamePtr,
                fs.Session.StoragePtr,
                raw => QueryEntityExistsCached(bridge, raw, probeCache),
                out _,
                retainConfirmedAbsentAncestry: true,
                recordObservedBoundSessionRetirements: true);
        }

        // R13-P0-01/02, R14-P0-01/02, R15-P0-01 & R23-P0-05C: Observe verified continuity evidence on unauthorized matching frames
        // WITHOUT binding session, touching native state, or consuming requests.
        private void ObserveUnauthorizedFrameEvidenceLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, FrameProbeCache probeCache)
        {
            if (!fs.Session.IsValid)
                return;

            bool matchesBound = _boundSession.IsValid &&
                fs.Session.GamePtr == _boundSession.GamePtr &&
                fs.Session.StoragePtr == _boundSession.StoragePtr &&
                fs.Session.Epoch == _boundSession.Epoch;

            // R32-P0-02 & R33-P0-02: Capture verified hero identities for any bindable non-bound incoming session
            // (both post-zero-pointer resets AND valid-idle foreign auto-bind transitions) without contaminating active ownership.
            if (!matchesBound &&
                fs.HeroBoundValid &&
                fs.HeroExists &&
                fs.HeroRaw != 0UL)
            {
                RecordSessionVerifiedHeroLocked(fs.Session, fs.HeroRaw, Volatile.Read(ref _minAcceptedEpoch));
            }

            bool removedActiveHero = ExcludeVerifiedHeroFromMatchingOwnershipLocked(fs);

            if (matchesBound)
            {
                if (removedActiveHero)
                    _boundContinuityDisqualified = true;

                if (_lastVerifiedFrameNumber >= 0 && fs.FrameNumber < _lastVerifiedFrameNumber)
                {
                    if (!_boundContinuityDisqualified)
                    {
                        _boundContinuityDisqualified = true;
                        _sink.LogWarn("[coord] unauthorized bound-session frame observed rewind (" + fs.FrameNumber + " < " + _lastVerifiedFrameNumber + "); marking simulation continuity disqualified.");
                    }
                }
                else if (fs.FrameNumber > _lastVerifiedFrameNumber)
                {
                    _lastVerifiedFrameNumber = fs.FrameNumber;
                }

                PruneConfirmedAbsentActiveOwnershipLocked(fs, bridge, probeCache);
            }
            else if (Ownership.HasArchivedEntitiesForSession(fs.Session.GamePtr, fs.Session.StoragePtr))
            {
                // R17-P0-01 & R35-P0-01: Preserve matching-stash absence classification BEFORE read-only archive pruning runs on unbound/non-bound frames.
                ConvertConfirmedAbsentStashedObservedArchiveLocked(fs, bridge, probeCache);
                Ownership.RetireArchivedEntitiesConfirmedAbsent(
                    fs.Session.GamePtr,
                    fs.Session.StoragePtr,
                    raw => QueryEntityExistsCached(bridge, raw, probeCache),
                    out _);
            }

            bool matchesStash = (_continuityPendingResolution || _awaitingPostCreateSystemsBind) &&
                _stashedSimGamePtr != IntPtr.Zero &&
                fs.Session.GamePtr == _stashedSimGamePtr &&
                fs.Session.StoragePtr == _stashedSimStoragePtr;
            if (!matchesStash)
                return;

            // R31-P0-02: Preserve any verified hero raw observed on matching unresolved continuity frames across subsequent bind().
            if (fs.HeroBoundValid && fs.HeroExists && fs.HeroRaw != 0UL)
            {
                _stashedProtectedHeroes ??= new HashSet<ulong>();
                _stashedProtectedHeroes.Add(fs.HeroRaw);
            }

            if (_stashedLastFrameNumber >= 0 && fs.FrameNumber < _stashedLastFrameNumber)
            {
                if (!_stashedContinuityDisqualified)
                {
                    _stashedContinuityDisqualified = true;
                    _sink.LogWarn("[coord] unauthorized matching frame observed rewind (" + fs.FrameNumber + " < " + _stashedLastFrameNumber + "); disqualifying continuity.");
                }
            }
            else if (fs.FrameNumber > _stashedLastFrameNumber)
            {
                _stashedLastFrameNumber = fs.FrameNumber;
            }

            if (fs.HeroBoundValid && fs.HeroExists && fs.HeroRaw != 0UL)
            {
                if (_stashedOwnedEntries != null && _stashedOwnedEntries.Count > 0)
                {
                    for (int i = _stashedOwnedEntries.Count - 1; i >= 0; i--)
                    {
                        if (_stashedOwnedEntries[i].EntityRaw == fs.HeroRaw)
                        {
                            _stashedContinuityDisqualified = true;
                            _stashedOwnedEntries.RemoveAt(i);
                            _sink.LogWarn("[coord] unauthorized matching frame observed hero collision raw=" + fs.HeroRaw + "; disqualifying continuity.");
                        }
                    }
                    if (_stashedOwnedEntries.Count == 0)
                        _stashedOwnedEntries = null;
                }
                if (_stashedProtectedDescendants != null && _stashedProtectedDescendants.Remove(fs.HeroRaw))
                {
                    _stashedContinuityDisqualified = true;
                    if (_stashedProtectedDescendants.Count == 0)
                        _stashedProtectedDescendants = null;
                    _sink.LogWarn("[coord] unauthorized matching frame observed descendant hero collision raw=" + fs.HeroRaw + "; disqualifying continuity.");
                }
            }

            PruneConfirmedAbsentStashedCandidatesLocked(fs, bridge, probeCache);
        }

        private static bool? TryQueryEntityExists(ITestRoomNativeBridge bridge, ulong raw)
        {
            if (raw == 0UL) return false;
            try { return bridge.EntityExists(raw); }
            catch { return null; }
        }

        // R9-P0-01..02, R10-P0-01..03, R11-P0-01..03/P1-03, R12-P0-01..02/P1-01/P1-04 & R15-P0-01:
        // Sticky-disqualified, high-water-frame-tracked, frame-cached tri-state continuity arbiter.
        private bool ResolvePostCreateSystemsContinuityLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, FrameProbeCache probeCache)
        {
            bool sameAsStashedPtrs = _stashedSimGamePtr != IntPtr.Zero &&
                fs.Session.GamePtr == _stashedSimGamePtr &&
                fs.Session.StoragePtr == _stashedSimStoragePtr;

            if (!sameAsStashedPtrs)
            {
                ExcludeVerifiedHeroFromMatchingOwnershipLocked(fs);
                Ownership.RetireArchivedEntitiesConfirmedAbsent(
                    fs.Session.GamePtr,
                    fs.Session.StoragePtr,
                    raw => QueryEntityExistsCached(bridge, raw, probeCache),
                    out bool probeThrew,
                    retainConfirmedAbsentAncestry: true,
                    recordObservedBoundSessionRetirements: true);
                _archiveProbePending = probeThrew || Ownership.HasArchivedEntitiesForSession(fs.Session.GamePtr, fs.Session.StoragePtr);
                ClearContinuityStashLocked();
                return true;
            }

            // R11-P0-01 & R12-P0-01: Record sticky frame-rewind contradiction BEFORE any deferral, AND advance stash-local high-water frame mark!
            if (_stashedLastFrameNumber >= 0 && fs.FrameNumber < _stashedLastFrameNumber)
            {
                if (!_stashedContinuityDisqualified)
                {
                    _stashedContinuityDisqualified = true;
                    _sink.LogWarn("[coord] post-CreateSystems continuity disqualified due to frame rewind (" + fs.FrameNumber + " < " + _stashedLastFrameNumber + ").");
                }
            }
            else if (fs.FrameNumber > _stashedLastFrameNumber)
            {
                _stashedLastFrameNumber = fs.FrameNumber;
            }

            bool heroBound = fs.HeroBoundValid && fs.HeroExists && fs.HeroRaw != 0UL;
            ulong guardHeroRaw = heroBound ? fs.HeroRaw : 0UL;

            // R10-P0-03, R11-P0-02 & R32-P0-02: Detect stashed entry/descendant collision against both active and imported protected heroes.
            if (_stashedOwnedEntries != null && _stashedOwnedEntries.Count > 0)
            {
                for (int i = _stashedOwnedEntries.Count - 1; i >= 0; i--)
                {
                    ulong candidateRaw = _stashedOwnedEntries[i].EntityRaw;
                    if ((heroBound && candidateRaw == guardHeroRaw) || Ownership.IsProtectedHeroInActiveOrMatchingArchive(candidateRaw))
                    {
                        _stashedContinuityDisqualified = true;
                        _stashedOwnedEntries.RemoveAt(i);
                        _sink.LogWarn("[coord] post-CreateSystems continuity disqualified: stashed entity collides with protected hero raw=" + candidateRaw + ".");
                    }
                }
                if (_stashedOwnedEntries.Count == 0)
                    _stashedOwnedEntries = null;
            }
            if (_stashedProtectedDescendants != null && _stashedProtectedDescendants.Count > 0)
            {
                List<ulong> collidingDescs = null;
                foreach (ulong descRaw in _stashedProtectedDescendants)
                {
                    if ((heroBound && descRaw == guardHeroRaw) || Ownership.IsProtectedHeroInActiveOrMatchingArchive(descRaw))
                        (collidingDescs ??= new List<ulong>()).Add(descRaw);
                }
                if (collidingDescs != null)
                {
                    for (int i = 0; i < collidingDescs.Count; i++)
                    {
                        _stashedProtectedDescendants.Remove(collidingDescs[i]);
                        _sink.LogWarn("[coord] post-CreateSystems continuity disqualified: stashed descendant collides with protected hero raw=" + collidingDescs[i] + ".");
                    }
                    _stashedContinuityDisqualified = true;
                    if (_stashedProtectedDescendants.Count == 0)
                        _stashedProtectedDescendants = null;
                }
            }
            if (heroBound)
                ExcludeVerifiedHeroFromMatchingOwnershipLocked(fs);

            // R10-P0-03, R11-P0-01, R14-P0-01 & R15-P0-01: Prune confirmed-absent candidates read-only using shared probeCache BEFORE deferring for local hero binding.
            if (!_stashedContinuityDisqualified && _stashedInitialHadOwned && !heroBound)
            {
                PruneConfirmedAbsentStashedCandidatesLocked(fs, bridge, probeCache);
                return false;
            }

            if (_stashedContinuityDisqualified)
            {
                Ownership.RetireArchivedEntitiesConfirmedAbsent(
                    fs.Session.GamePtr,
                    fs.Session.StoragePtr,
                    raw => QueryEntityExistsCached(bridge, raw, probeCache),
                    out bool disqProbeThrew);

                if (disqProbeThrew)
                {
                    if (_continuityDeferredLogCount < 6)
                    {
                        _continuityDeferredLogCount++;
                        _sink.LogWarn("[coord] disqualified continuity archive probe threw; keeping sticky disqualification & uncertain archive fail-closed.");
                    }
                    return false;
                }

                _archiveProbePending = Ownership.HasArchivedEntitiesForSession(fs.Session.GamePtr, fs.Session.StoragePtr);
                ClearContinuityStashLocked();
                return true;
            }

            bool hadRemainingOwned = _stashedOwnedEntries != null && _stashedOwnedEntries.Count > 0;
            bool hadStashedAssists = _stashedAssistRecords != null && _stashedAssistRecords.Count > 0;
            bool anyQueryThrew = false;
            var positiveSurviving = new List<OwnedEntityEntry>();
            var remainingEntries = new List<OwnedEntityEntry>();
            var confirmedAbsent = new List<ulong>();

            if (hadRemainingOwned)
            {
                for (int i = 0; i < _stashedOwnedEntries.Count; i++)
                {
                    OwnedEntityEntry e = _stashedOwnedEntries[i];
                    if ((guardHeroRaw != 0UL && e.EntityRaw == guardHeroRaw) || Ownership.IsProtectedHeroInActiveOrMatchingArchive(e.EntityRaw))
                        continue;

                    if (e.Kind == OwnedEntityKind.NpcPawn)
                    {
                        PawnControllerProbeStatus st = QueryPawnCompatibilityCached(bridge, e.EntityRaw, probeCache);
                        if (st == PawnControllerProbeStatus.FaultedOrUnavailable)
                        {
                            anyQueryThrew = true;
                            remainingEntries.Add(e);
                        }
                        else if (st == PawnControllerProbeStatus.CompatiblePawn)
                        {
                            positiveSurviving.Add(e);
                            remainingEntries.Add(e);
                        }
                        else
                        {
                            confirmedAbsent.Add(e.EntityRaw);
                            _stashedRetiredPawns ??= new HashSet<ulong>();
                            _stashedRetiredPawns.Add(e.EntityRaw);
                        }
                        continue;
                    }

                    bool? ex = QueryEntityExistsCached(bridge, e.EntityRaw, probeCache);
                    if (!ex.HasValue)
                    {
                        anyQueryThrew = true;
                        remainingEntries.Add(e);
                    }
                    else if (ex.Value)
                    {
                        positiveSurviving.Add(e);
                        remainingEntries.Add(e);
                    }
                    else
                    {
                        confirmedAbsent.Add(e.EntityRaw);
                        if (RoomOwnershipRegistry.IsControllerKind(e.Kind))
                        {
                            _stashedRetiredAbsentControllers ??= new HashSet<ulong>();
                            _stashedRetiredAbsentControllers.Add(e.EntityRaw);
                        }
                        else
                        {
                            _stashedRetiredNonControllers ??= new HashSet<ulong>();
                            _stashedRetiredNonControllers.Add(e.EntityRaw);
                        }
                    }
                }

                // R11-P0-03 & R24-P0-02/P0-03: Durably prune confirmed-absent candidates, tombstone absent controllers,
                // and retain absent pawn/ancestry records until complete descendant discovery finishes!
                if (confirmedAbsent.Count > 0)
                {
                    _stashedOwnedEntries = remainingEntries.Count > 0 ? remainingEntries : null;
                    Ownership.RetireSpecificArchivedEntities(fs.Session.GamePtr, fs.Session.StoragePtr, confirmedAbsent, preserveAsRetainedAncestry: true);
                }
            }

            if (_stashedProtectedDescendants != null && _stashedProtectedDescendants.Count > 0)
            {
                List<ulong> absentDescs = null;
                foreach (ulong descRaw in _stashedProtectedDescendants)
                {
                    bool? ex = QueryEntityExistsCached(bridge, descRaw, probeCache);
                    if (!ex.HasValue)
                    {
                        anyQueryThrew = true;
                    }
                    else if (!ex.Value)
                    {
                        absentDescs ??= new List<ulong>();
                        absentDescs.Add(descRaw);
                    }
                }
                if (absentDescs != null)
                {
                    _stashedRetiredNonControllers ??= new HashSet<ulong>();
                    for (int i = 0; i < absentDescs.Count; i++)
                    {
                        ulong r = absentDescs[i];
                        _stashedProtectedDescendants.Remove(r);
                        _stashedRetiredNonControllers.Add(r);
                    }
                    Ownership.RetireSpecificArchivedEntities(fs.Session.GamePtr, fs.Session.StoragePtr, absentDescs, preserveAsRetainedAncestry: true);
                    if (_stashedProtectedDescendants.Count == 0)
                        _stashedProtectedDescendants = null;
                }
            }

            bool anyHeroPositiveExists = false;
            if (hadStashedAssists)
            {
                List<ulong> absentAssistRaws = null;
                foreach (ulong raw in _stashedAssistRecords.Keys)
                {
                    bool? ex = QueryEntityExistsCached(bridge, raw, probeCache);
                    if (!ex.HasValue)
                    {
                        anyQueryThrew = true;
                    }
                    else if (ex.Value)
                    {
                        anyHeroPositiveExists = true;
                    }
                    else
                    {
                        absentAssistRaws ??= new List<ulong>();
                        absentAssistRaws.Add(raw);
                    }
                }
                // R12-P1-01 & R17-P1-01: Durably prune confirmed-absent assist records AND stashed evacuation owner BEFORE returning Unknown!
                if (absentAssistRaws != null)
                {
                    for (int i = 0; i < absentAssistRaws.Count; i++)
                    {
                        ulong absentRaw = absentAssistRaws[i];
                        _stashedAssistRecords.Remove(absentRaw);
                        InvalidateConfirmedAbsentStashedOriginLocked(absentRaw);
                    }
                    if (_stashedAssistRecords.Count == 0)
                        _stashedAssistRecords = null;
                    hadStashedAssists = _stashedAssistRecords != null && _stashedAssistRecords.Count > 0;
                }
            }

            ProbeAndInvalidateAbsentStashedOriginLocked(bridge, probeCache);

            if (anyQueryThrew)
            {
                // R15-P0-01, R33-P0-01 & R34-P0-01: Convert confirmed-absent stashed observations AND retain bound survival observations across continuity deferral!
                ConvertConfirmedAbsentStashedObservedArchiveLocked(fs, bridge, probeCache);
                Ownership.RetireArchivedEntitiesConfirmedAbsent(
                    fs.Session.GamePtr,
                    fs.Session.StoragePtr,
                    raw => QueryEntityExistsCached(bridge, raw, probeCache),
                    out _,
                    retainConfirmedAbsentAncestry: true,
                    recordObservedBoundSessionRetirements: _boundSession.IsValid &&
                        _boundSession.GamePtr == fs.Session.GamePtr &&
                        _boundSession.StoragePtr == fs.Session.StoragePtr);
                if (_continuityDeferredLogCount < 6)
                {
                    _continuityDeferredLogCount++;
                    _sink.LogWarn("[coord] continuity EntityExists probe threw; deferring continuity resolution fail-closed.");
                }
                return false;
            }

            // R34-P0-01: Convert any remaining confirmed-absent stashed archive-only observations right before positive import
            // so durable retirements are recorded BEFORE TickFrame archive pruning can remove their archive entries.
            ConvertConfirmedAbsentStashedObservedArchiveLocked(fs, bridge, probeCache);

            bool continuityConfirmed = _stashedInitialHadOwned
                ? positiveSurviving.Count > 0
                : anyHeroPositiveExists;

            if (continuityConfirmed)
            {
                // R29-P0-01 & R30-P0-01/P0-03: Import retired pawn, controller, non-controller, and protected hero exclusions on ANY positively confirmed continuity
                // (including assist-only continuity where positiveSurviving.Count == 0), never on negative/disqualified resets.
                if (_stashedRetiredAbsentControllers != null && _stashedRetiredAbsentControllers.Count > 0)
                    Ownership.ImportRetiredAbsentControllers(_stashedRetiredAbsentControllers);
                if (_stashedRetiredPawns != null && _stashedRetiredPawns.Count > 0)
                    Ownership.ImportRetiredPawns(_stashedRetiredPawns);
                if (_stashedRetiredNonControllers != null && _stashedRetiredNonControllers.Count > 0)
                    Ownership.ImportRetiredNonControllers(_stashedRetiredNonControllers);
                if (_stashedProtectedHeroes != null && _stashedProtectedHeroes.Count > 0)
                {
                    var validStashHeroes = FilterOutInvalidatedStashHeroes(fs.Session.GamePtr, fs.Session.StoragePtr, _stashedProtectedHeroes);
                    if (validStashHeroes != null && validStashHeroes.Count > 0)
                        Ownership.ImportProtectedHeroes(validStashHeroes);
                }
                if (_stashedObservedLivingArchiveKinds != null && _stashedObservedLivingArchiveKinds.Count > 0)
                    Ownership.ImportObservedLivingArchivedKinds(_stashedObservedLivingArchiveKinds);
                if (hadStashedAssists)
                {
                    foreach (ulong assistHeroRaw in _stashedAssistRecords.Keys)
                        Ownership.ProtectHeroIdentity(assistHeroRaw);
                }
                if (_stashedProtectedDescendants != null && _stashedProtectedDescendants.Count > 0)
                {
                    foreach (ulong descRaw in _stashedProtectedDescendants)
                        Ownership.RestoreSurvivingProtectedDescendantFromArchive(fs.Session.GamePtr, fs.Session.StoragePtr, descRaw, guardHeroRaw);
                }

                if (positiveSurviving.Count > 0)
                {
                    Ownership.RestorePendingCleanupEntries(positiveSurviving);
                    // R23-P0-02A: Queue ALL surviving restored NpcPawns for fresh controller discovery, not just previously pending ones!
                    for (int i = 0; i < positiveSurviving.Count; i++)
                    {
                        OwnedEntityEntry e = positiveSurviving[i];
                        if (e.Kind == OwnedEntityKind.NpcPawn)
                            _pendingDiscoveryPawnRaws.Add(e.EntityRaw);
                    }
                    var retiredFromArch = new List<ulong>(positiveSurviving.Count);
                    for (int i = 0; i < positiveSurviving.Count; i++)
                        retiredFromArch.Add(positiveSurviving[i].EntityRaw);
                    Ownership.RetireSpecificArchivedEntities(fs.Session.GamePtr, fs.Session.StoragePtr, retiredFromArch);

                    // R11-P1-03 & R12-P1-04: Restore evacuation anchor ONLY when explicit return intent was still active AND hero owner matches!
                    bool restoreEvac = _stashedReturnIntent &&
                        _stashedSavedOrigin.Valid &&
                        _stashedOriginHeroRaw != 0UL &&
                        heroBound &&
                        guardHeroRaw == _stashedOriginHeroRaw;
                    if (restoreEvac)
                    {
                        SetSavedOriginLocked(_stashedSavedOrigin, _stashedOriginHeroRaw, returnIntent: true);
                        _returnAfterCleanup = true;
                        _lastStatusEvent = "检测到连续会话中的残留测试实体，清理后将自动安全返回原地…";
                    }
                    else
                    {
                        _returnAfterCleanup = false;
                        _lastStatusEvent = "检测到连续会话中的残留测试实体，正在安全清理…";
                    }
                    _lifecycle = RoomLifecycleState.CleanupPending;
                }

                if (hadStashedAssists)
                    AssistTracker.ImportRecords(_stashedAssistRecords);

                _archiveProbePending = true;
                ClearContinuityStashLocked();
                return true;
            }

            Ownership.RetireArchivedEntitiesConfirmedAbsent(
                fs.Session.GamePtr,
                fs.Session.StoragePtr,
                raw => QueryEntityExistsCached(bridge, raw, probeCache),
                out bool repProbeThrew,
                retainConfirmedAbsentAncestry: true,
                recordObservedBoundSessionRetirements: true);
            _archiveProbePending = repProbeThrew || Ownership.HasArchivedEntitiesForSession(fs.Session.GamePtr, fs.Session.StoragePtr);
            ClearContinuityStashLocked();
            return true;
        }

        private void CollectPawnDependenciesLocked(TrackedNpcState npc, HashSet<ulong> target)
        {
            if (npc == null || target == null) return;
            if (npc.InteractionControllerRaw != 0UL) target.Add(npc.InteractionControllerRaw);
            if (npc.ControllerRaw != 0UL) target.Add(npc.ControllerRaw);
            foreach (var owned in Ownership.SnapshotEntries())
            {
                if (owned.ParentPawnRaw == npc.PawnRaw &&
                    (owned.Kind == OwnedEntityKind.AiController || owned.Kind == OwnedEntityKind.InteractionController))
                {
                    target.Add(owned.EntityRaw);
                }
            }
        }

        private void RetirePawnDependenciesLocked(TrackedNpcState npc, HashSet<ulong> activeCtrlKeep, bool discoveryIncomplete)
        {
            var depSet = new HashSet<ulong>();
            CollectPawnDependenciesLocked(npc, depSet);
            foreach (ulong dep in depSet)
            {
                if (!discoveryIncomplete)
                {
                    if (activeCtrlKeep == null || !activeCtrlKeep.Contains(dep))
                        Ownership.MarkPendingCleanup(dep);
                }
                else
                {
                    _deferredOrphanControllerRaws.Add(dep);
                }
            }
        }

        private void ReconcileMissingLivingPawnsLocked(ITestRoomNativeBridge bridge)
        {
            if (_livingNpcs.Count == 0) return;
            TrackedNpcState[] livingSnapshot = _livingNpcs.ToArray();
            List<(TrackedNpcState Npc, bool Incompatible)> retiredPawns = null;

            for (int i = livingSnapshot.Length - 1; i >= 0; i--)
            {
                TrackedNpcState npc = livingSnapshot[i];
                if (!_livingNpcs.Contains(npc))
                    continue;
                if (!Ownership.TryGet(npc.PawnRaw, out var regPawn) || regPawn.Kind != OwnedEntityKind.NpcPawn)
                {
                    if (_livingNpcs.Remove(npc))
                    {
                        var staleDeps = new HashSet<ulong>();
                        CollectPawnDependenciesLocked(npc, staleDeps);
                        foreach (ulong dep in staleDeps)
                            _deferredOrphanControllerRaws.Add(dep);
                    }
                    continue;
                }
                PawnControllerProbeStatus status = bridge.ProbePawnCompatibility(npc.PawnRaw);
                if (status == PawnControllerProbeStatus.CompatiblePawn || status == PawnControllerProbeStatus.FaultedOrUnavailable)
                    continue;

                if (_livingNpcs.Remove(npc))
                {
                    retiredPawns ??= new List<(TrackedNpcState, bool)>();
                    retiredPawns.Add((npc, status == PawnControllerProbeStatus.IncompatibleEntity));
                }
            }

            if (retiredPawns == null || retiredPawns.Count == 0)
                return;

            HashSet<ulong> activeCtrlKeep = CollectActiveControllersOnExistingLivingPawns(bridge, rescuePending: true, out bool discoveryIncomplete);
            for (int i = 0; i < retiredPawns.Count; i++)
            {
                TrackedNpcState npc = retiredPawns[i].Npc;
                bool isIncompat = retiredPawns[i].Incompatible;
                if (isIncompat && ++_reconcileErrorLogCount <= 12)
                    _sink.LogWarn("[coord] Retiring incompatible non-pawn entity raw=" + npc.PawnRaw + " from living NPCs.");
                // R8-P1-01 & R9-P1-01: Retire union of cached controller fields AND all registry controllers parented to npc.PawnRaw.
                RetirePawnDependenciesLocked(npc, activeCtrlKeep, discoveryIncomplete);
                ConfirmEntityDestroyedLocked(npc.PawnRaw, retainAncestry: true);
            }
        }

        // R3-P1-02, R6-P1-04 & R27-P0-02: Periodically reconcile naturally disappeared or incompatible non-pawn corpses and mark orphaned non-shared controllers PendingCleanup.
        private void ReconcileCorpsesLocked(ITestRoomNativeBridge bridge)
        {
            List<OwnedEntityEntry> corpses = Ownership.GetCorpseEntries();
            if (corpses.Count == 0) return;

            HashSet<ulong> activeCtrlKeep = CollectActiveControllersOnExistingLivingPawns(bridge, rescuePending: true, out bool discoveryIncomplete);

            for (int i = 0; i < corpses.Count; i++)
            {
                ulong pawnRaw = corpses[i].EntityRaw;
                PawnControllerProbeStatus status = bridge.ProbePawnCompatibility(pawnRaw);
                if (status == PawnControllerProbeStatus.Absent || status == PawnControllerProbeStatus.IncompatibleEntity)
                {
                    if (status == PawnControllerProbeStatus.IncompatibleEntity && ++_reconcileErrorLogCount <= 12)
                        _sink.LogWarn("[coord] Retiring incompatible non-pawn corpse entity raw=" + pawnRaw + " while preserving ancestry.");
                    foreach (var owned in Ownership.SnapshotEntries())
                    {
                        if (owned.ParentPawnRaw != pawnRaw) continue;
                        if (!discoveryIncomplete)
                        {
                            if (!activeCtrlKeep.Contains(owned.EntityRaw))
                                Ownership.MarkPendingCleanup(owned.EntityRaw);
                        }
                        else if (owned.Kind == OwnedEntityKind.AiController || owned.Kind == OwnedEntityKind.InteractionController)
                        {
                            _deferredOrphanControllerRaws.Add(owned.EntityRaw);
                        }
                    }
                    ConfirmEntityDestroyedLocked(pawnRaw, retainAncestry: true);
                }
            }
        }

        // R17-P0-02, R18-P0-01 & R23-P0-04: Independently monitor ALL registered controllers across Live/PendingCleanup/Provisional stages,
        // Live StaticGeometry, AND PendingCleanup NpcPawns so confirmed-absent entities immediately lose destructive authority.
        private void ReconcileConfirmedAbsentOwnedEntitiesLocked(ITestRoomNativeBridge bridge)
        {
            if (bridge == null)
                return;

            List<ulong> descRaws = Ownership.GetProtectedDescendants();
            for (int i = 0; i < descRaws.Count; i++)
            {
                bool exists;
                try { exists = bridge.EntityExists(descRaws[i]); }
                catch { continue; }
                if (!exists)
                    Ownership.RetireConfirmedAbsentDescendant(descRaws[i], retainAncestry: true);
            }

            if (Ownership.TotalCount == 0)
                return;

            List<ulong> confirmedAbsentNonPawns = null;
            foreach (OwnedEntityEntry e in Ownership.SnapshotEntries())
            {
                bool isCtrl = e.Kind == OwnedEntityKind.AiController ||
                              e.Kind == OwnedEntityKind.InteractionController;
                bool isLiveGeom = e.Stage == OwnedEntityLifecycleStage.Live &&
                                  e.Kind == OwnedEntityKind.StaticGeometry;
                bool isPendingPawn = e.PendingCleanup && e.Kind == OwnedEntityKind.NpcPawn;
                if (!isCtrl && !isLiveGeom && !isPendingPawn)
                    continue;

                bool exists;
                try { exists = bridge.EntityExists(e.EntityRaw); }
                catch { continue; }
                if (exists)
                    continue;

                if (e.Kind == OwnedEntityKind.NpcPawn)
                    RetireTrackedPawnTerminallyLocked(e.EntityRaw, retainAncestry: true);
                else
                    ConfirmEntityDestroyedLocked(e.EntityRaw, retainAncestry: false);
                for (int i = 0; i < _livingNpcs.Count; i++)
                {
                    if (_livingNpcs[i].ControllerRaw == e.EntityRaw)
                        _livingNpcs[i].ControllerRaw = 0UL;
                    if (_livingNpcs[i].InteractionControllerRaw == e.EntityRaw)
                        _livingNpcs[i].InteractionControllerRaw = 0UL;
                }
                if (e.Kind != OwnedEntityKind.NpcPawn)
                {
                    confirmedAbsentNonPawns ??= new List<ulong>();
                    confirmedAbsentNonPawns.Add(e.EntityRaw);
                }
            }

            if (confirmedAbsentNonPawns != null && _boundSession.IsValid)
                Ownership.RetireSpecificArchivedEntities(_boundSession.GamePtr, _boundSession.StoragePtr, confirmedAbsentNonPawns);
        }

        // R7-P1-03 & R11-P1-01: Once ReadLiveControllers succeeds across all living pawns, retire any deferred orphaned controllers NOT live on any surviving pawn.
        private void ReconcileDeferredOrphanControllersLocked(ITestRoomNativeBridge bridge)
        {
            if (_deferredOrphanControllerRaws.Count == 0) return;

            HashSet<ulong> activeCtrlKeep = CollectActiveControllersOnExistingLivingPawns(
                bridge, rescuePending: true, out bool discoveryIncomplete);
            if (discoveryIncomplete) return;

            foreach (ulong ctrlRaw in _deferredOrphanControllerRaws)
            {
                if (activeCtrlKeep.Contains(ctrlRaw))
                    Ownership.PromoteControllerLive(ctrlRaw);
                else
                    Ownership.MarkPendingCleanup(ctrlRaw);
            }
            _deferredOrphanControllerRaws.Clear();
        }

        // R12-P1-02: Reconcile registry-adopted Live controllers parented to living NPCs against complete live discovery
        // so natively detached controllers (even with unchanged cached 0 fields in HeroDead or post-revival) retire promptly!
        private void ReconcileDetachedLiveControllersLocked(ITestRoomNativeBridge bridge)
        {
            if (_livingNpcs.Count == 0) return;

            var livingPawnRaws = new HashSet<ulong>();
            for (int i = 0; i < _livingNpcs.Count; i++)
                livingPawnRaws.Add(_livingNpcs[i].PawnRaw);

            List<ulong> adoptedLiveCtrls = null;
            foreach (var owned in Ownership.SnapshotEntries())
            {
                if (owned.Stage == OwnedEntityLifecycleStage.Live &&
                    owned.ParentPawnRaw != 0UL &&
                    (owned.Kind == OwnedEntityKind.AiController || owned.Kind == OwnedEntityKind.InteractionController) &&
                    livingPawnRaws.Contains(owned.ParentPawnRaw))
                {
                    adoptedLiveCtrls ??= new List<ulong>();
                    adoptedLiveCtrls.Add(owned.EntityRaw);
                }
            }
            HashSet<ulong> activeCtrlKeep = CollectActiveControllersOnExistingLivingPawns(bridge, rescuePending: true, out bool discoveryIncomplete);
            if (discoveryIncomplete || adoptedLiveCtrls == null) return;

            for (int i = 0; i < adoptedLiveCtrls.Count; i++)
            {
                ulong ctrlRaw = adoptedLiveCtrls[i];
                if (!activeCtrlKeep.Contains(ctrlRaw))
                    Ownership.MarkPendingCleanup(ctrlRaw);
            }
        }

        private void TickCleanupPendingLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            RunCleanupExecutorLocked(bridge, fs.HeroRaw);
            ReconcilePendingDiscoveryPawnsLocked(bridge, fs.HeroRaw);
            RestoreOwnedAssistsIfLivingHero(fs, bridge);

            // R20-P1-02: Bind or expire the one-shot respawn swap on the very first living candidate even while entity cleanup is deferred.
            if (!_returnCompletedNoTeleport && _awaitingRespawnTransactionActive && _savedOrigin.Valid)
            {
                if (!TryBindAwaitingRespawnOwnerLocked(fs) && Ownership.TotalCount > 0)
                    return;
            }

            if (Ownership.TotalCount == 0 && _livingNpcs.Count == 0 && _deferredOrphanControllerRaws.Count == 0 && _pendingDiscoveryPawnRaws.Count == 0)
            {
                // R19-P1-02: Preserve explicit dead-respawn wait across temporary authorization interruptions before generic _returnAfterCleanup.
                if (!_returnCompletedNoTeleport && _awaitingRespawnTransactionActive && _savedOrigin.Valid)
                {
                    _returnAfterCleanup = false;
                    _lifecycle = RoomLifecycleState.AwaitingRespawnForReturn;
                    TickAwaitingRespawnForReturnLocked(fs, bridge);
                    return;
                }

                if (!_returnCompletedNoTeleport && _returnAfterCleanup && _savedOrigin.Valid)
                {
                    _returnAfterCleanup = false;
                    if (_savedOriginReturnIntent && IsEvacuationOwnerValidLocked(fs))
                    {
                        BeginLeaveLocked(fs, bridge, isEmergency: true, allowFromCleanupPending: true);
                        return;
                    }
                    _sink.LogWarn("[coord] skipped automatic return after deferred cleanup: hero mismatch or cleared return intent.");
                    ClearSavedOriginLocked();
                }

                if (!_returnCompletedNoTeleport && Volatile.Read(ref _emergencyExitLatched) != 0 && _savedOrigin.Valid)
                {
                    if (IsEvacuationOwnerValidLocked(fs))
                    {
                        BeginLeaveLocked(fs, bridge, isEmergency: true, allowFromCleanupPending: true, userInitiated: true);
                        return;
                    }
                    Volatile.Write(ref _emergencyExitLatched, 0);
                    ClearSavedOriginLocked();
                }

                Volatile.Write(ref _emergencyExitLatched, 0);
                SetReturnCompletedLocked(false);
                _deferredOrphanControllerRaws.Clear();
                _presentationHealthy = false;
                _anchorInitialized = false;
                _anchorX = _anchorY = _anchorZ = 0f;
                _arrivalRefInitialized = false;
                _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
                _arrivalScopeRaw = 0UL;
                _lifecycle = RoomLifecycleState.Idle;
                _activePlan = null;
                _expectedScopeRaw = 0UL;
                ClearSavedOriginLocked();
                _anchorNavValid = false;
                _dockNavValid = false;
                _lastStatusEvent = "测试实体已全部清理完毕";
                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
            }
            else
            {
                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
            }
        }

        private void BeginEnterLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (GameplayBreaker.IsTripped)
            {
                _lastStatusEvent = "仿真熔断保护中，暂不允许进入";
                return;
            }
            if (_lifecycle != RoomLifecycleState.Idle && _lifecycle != RoomLifecycleState.Active)
            {
                _lastStatusEvent = _lifecycle == RoomLifecycleState.HeroDead
                    ? "角色处于阵亡恢复过渡中，已忽略重复进入请求"
                    : "测试房状态切换中，已忽略重复进入请求 (" + _lifecycle + ")";
                return;
            }
            if (_lifecycle == RoomLifecycleState.Idle && fs.DescendantInfraUnavailable)
            {
                _lastStatusEvent = "组件索引未就绪，暂不允许进入测试房";
                _sink.LogWarn("[coord] blocked TestRoom entry because descendant discovery component indices are unavailable.");
                PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }
            if (fs.RuntimeSurvivalEnabled && !_config.AllowSurvivalSession)
            {
                _lastStatusEvent = "已拦截：检测到硬核 Survival 模式生效，测试房存在死亡惩罚风险";
                _sink.LogWarn("[coord] blocked TestRoom entry because RuntimeSurvivalEnabled == true and AllowSurvivalSession == false.");
                PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }
            if (!IsHeroConfirmedAlive(fs) || !fs.HasValidHeroTransform || fs.HeroRaw == 0UL)
            {
                _lastStatusEvent = !fs.HeroLivenessKnown
                    ? "无法确认角色存活状态，暂不允许进入测试房"
                    : (!fs.HeroAlive ? "角色处于阵亡状态，请复活后再进入测试房" : "无法读取角色当前位置坐标，暂不允许进入");
                return;
            }
            if (fs.IsTeleporting || _teleportDispatchedThisTick)
            {
                _lastStatusEvent = "玩家正在传送中，已忽略重复进入请求";
                return;
            }

            if (_lifecycle == RoomLifecycleState.Active && _activePlan != null)
            {
                // R21-P1-04: Process confirmed departure BEFORE dispatching recenter, and block recenter on invalid scope or owner mismatch.
                if (EvaluateConfirmedDepartureLocked(fs, 95f, 45f, useHubOffset: true, out _, out _))
                {
                    _sink.LogInfo("[coord] confirmed departure detected ahead of recenter; cleaning up without recenter teleport.");
                    BeginCleanupPendingLocked(fs, bridge, "external-departure", returnHeroAfterCleanup: false);
                    return;
                }
                if (!fs.ScopeValid || !IsEvacuationOwnerValidLocked(fs))
                {
                    _lastStatusEvent = "当前作用域未就绪或非发起角色，已跳过复位站位";
                    return;
                }

                float hx = _anchorX + _activePlan.HubDx;
                float hy = _anchorY + _activePlan.HubDy;
                float hz = _anchorZ + _activePlan.HubDz;
                _teleportDispatchedThisTick = true;
                bool ok = bridge.TryTeleportHero(hx, hy, hz, 0L, "NRFWTestRoom:recenter", false);
                _lastStatusEvent = ok ? "已发起复位站位至控制台中央" : "复位请求未发出，请直接步行回中央";
                PublishSnapshot("", fs.HeroY - _anchorY, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            if (Ownership.TotalCount > 0 || _savedOrigin.Valid)
            {
                _lastStatusEvent = _savedOrigin.Valid
                    ? "存在未完成的测试房返回锚点，请先完成退出"
                    : "仍有上一场残留实体未清理完成，请稍候";
                Ownership.MarkAllPendingCleanup();
                RunCleanupExecutorLocked(bridge);
                return;
            }

            _suspendAwaitingManualExit = false;
            _returnTransactionActive = false;
            _returnStageElapsedSec = 0f;
            _awaitingRespawnTransactionActive = false;
            SetReturnCompletedLocked(false);
            _deferredOrphanControllerRaws.Clear();
            _presentationHealthy = false;
            _presentationRetiredForCurrentGen = false;
            _hostArrivalConfirmed = false;
            _suspendEnteredScopeRaw = 0UL;
            _suspendEnteredPosValid = false;
            _suspendEnteredX = _suspendEnteredZ = 0f;
            _fallbackBaselineCaptured = false;
            _fallbackStartScopeRaw = 0UL;
            _fallbackStartPosValid = false;
            _fallbackStartX = _fallbackStartZ = 0f;
            _anchorInitialized = false;
            _anchorX = _anchorY = _anchorZ = 0f;
            _arrivalRefInitialized = false;
            _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
            _arrivalScopeRaw = 0UL;
            SetSavedOriginLocked(new OriginAnchor(fs.HeroX, fs.HeroY, fs.HeroZ, fs.HeroRotRaw), fs.HeroRaw, returnIntent: true);
            _activeHost = TestRoomCatalog.ResolveHostChunk(_config.HostChunkId);
            _lifecycle = RoomLifecycleState.TeleportingIn;
            _stateElapsedSec = 0f;
            _groundedArrivalTicks = 0;
            _teleportSeenActive = false;
            _lastStatusEvent = "正在传送至测试场地: " + _activeHost.Id;

            _teleportDispatchedThisTick = true;
            if (!bridge.TryTeleportToHost(_activeHost))
            {
                _presentationRetiredForCurrentGen = true;
                _lifecycle = RoomLifecycleState.Idle;
                _hostArrivalConfirmed = false;
                ClearSavedOriginLocked();
                _lastStatusEvent = "进入失败：无法发起主机传送信令";
            }

            PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
        }

        private void TickTeleportingInLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (!IsEvacuationOwnerValidLocked(fs))
            {
                _groundedArrivalTicks = 0;
                CancelStaleEvacuationOnHeroMismatchLocked(fs, "TeleportingIn");
                return;
            }

            if (!fs.HeroLivenessKnown)
            {
                _groundedArrivalTicks = 0;
                _lastStatusEvent = "暂无法确认角色存活状态，暂停进入测试房等待恢复";
                PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            if (IsHeroConfirmedDead(fs))
            {
                _groundedArrivalTicks = 0;
                if (fs.IsTeleporting)
                {
                    _teleportSeenActive = true;
                    return;
                }
                _sink.LogWarn("[coord] hero confirmed dead during TeleportingIn; aborting entry into dead-respawn return flow without allocating room geometry.");
                BeginLeaveLocked(fs, bridge, isEmergency: false, userInitiated: false);
                return;
            }

            _stateElapsedSec += Math.Clamp(fs.DtSec, 0f, 0.25f);
            if (_stateElapsedSec > 12.0f)
            {
                _sink.LogError("[coord] EnterTestRoom timed out waiting for host chunk/teleport stabilization.");
                BeginLeaveLocked(fs, bridge, isEmergency: true);
                return;
            }

            if (fs.IsTeleporting)
            {
                _teleportSeenActive = true;
                _groundedArrivalTicks = 0;
                return;
            }

            float dx = fs.HeroX - _activeHost.AnchorX;
            float dz = fs.HeroZ - _activeHost.AnchorZ;
            float dy = MathF.Abs(fs.HeroY - _activeHost.AnchorY);
            if (dx * dx + dz * dz > 65f * 65f || dy > 30f || !fs.HasValidHeroTransform)
            {
                _groundedArrivalTicks = 0;
                return;
            }

            if (!fs.ScopeValid || !fs.HostChunkMatches || !fs.IsGrounded)
            {
                _groundedArrivalTicks = 0;
                return;
            }

            if (!_teleportSeenActive && _stateElapsedSec < 0.25f)
                return;

            _groundedArrivalTicks++;
            if (_groundedArrivalTicks < 2)
                return;

            if (!bridge.TryCaptureHostFloor(_activeHost, fs.HeroX, fs.HeroY, fs.HeroZ, out float ax, out float ay, out float az, out bool anchorNav))
                return;

            // R6-P1-03 & R10-P1-03: Record validated arrival reference and scope BEFORE geometry/layout checks!
            _hostArrivalConfirmed = true;
            _arrivalRefX = ax;
            _arrivalRefY = ay;
            _arrivalRefZ = az;
            _arrivalRefInitialized = true;
            _arrivalScopeRaw = fs.ScopeRaw;

            if (!TestRoomLayout.TryBuildForHost(_activeHost, ax, ay, az, out TestRoomLayoutPlan plan, out string layoutErr))
            {
                _sink.LogError("[coord] layout bounds verification failed: " + layoutErr);
                BeginLeaveLocked(fs, bridge, isEmergency: true);
                return;
            }

            bool dockNav = bridge.CheckNavAtPoint(ax + plan.Elevator.DockDx, ay + plan.Elevator.DockDy, az + plan.Elevator.DockDz);

            if (!bridge.TryBuildGeometry(plan, ax, ay, az, Ownership, out string geomErr))
            {
                _sink.LogError("[coord] transactional geometry build failed: " + geomErr);
                Ownership.MarkAllPendingCleanup();
                RunCleanupExecutorLocked(bridge);
                BeginLeaveLocked(fs, bridge, isEmergency: true);
                return;
            }

            _anchorX = ax;
            _anchorY = ay;
            _anchorZ = az;
            _anchorInitialized = true;
            _expectedScopeRaw = fs.ScopeRaw;
            _activePlan = plan;
            _anchorNavValid = anchorNav;
            _dockNavValid = dockNav;

            int gen = Interlocked.Increment(ref _roomGeneration);
            _pendingViewGen = gen;
            PlateMachine.ResetAll();
            ElevatorMachine.Reset();
            WaveScheduler.Reset();
            AssistTracker.EnsureHeroEntity(fs.HeroRaw);
            CliffRecovery.Reset(
                _anchorX + _activePlan.CliffRecovery.SafeFallbackDx,
                _anchorY + _activePlan.CliffRecovery.SafeFallbackDy,
                _anchorZ + _activePlan.CliffRecovery.SafeFallbackDz);

            bool hubRepositionOk = true;
            if (!fs.IsTeleporting && !_teleportDispatchedThisTick &&
                (MathF.Abs(_activePlan.HubDx) > 1.25f || MathF.Abs(_activePlan.HubDz) > 1.25f))
            {
                _teleportDispatchedThisTick = true;
                hubRepositionOk = bridge.TryTeleportHero(
                    _anchorX + _activePlan.HubDx,
                    _anchorY + _activePlan.HubDy,
                    _anchorZ + _activePlan.HubDz,
                    0L,
                    "NRFWTestRoom:shifted-hub",
                    true);
            }

            _lifecycle = RoomLifecycleState.AwaitingViewBuild;
            _stateElapsedSec = 0f;
            _lastStatusEvent = hubRepositionOk
                ? "物理场地构建完成，等待视觉表现层确认…"
                : "物理场地构建完成（偏移控制台重定位失败，请步行前往控制台），等待视觉确认…";

            _sink.EnqueueViewBuild(new RoomRenderBuildCommand
            {
                RoomGeneration = gen,
                Plan = _activePlan,
                AnchorX = _anchorX,
                AnchorY = _anchorY,
                AnchorZ = _anchorZ,
                HostId = _activeHost.Id,
            });

            PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
        }

        private void TickAwaitingViewBuildLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            _stateElapsedSec += Math.Clamp(fs.DtSec, 0f, 0.25f);
            if (_stateElapsedSec > 5.0f)
            {
                _sink.LogError("[coord] timed out awaiting Unity visual build acknowledgement gen=" + _pendingViewGen);
                TriggerPresentationRecoveryLocked(_pendingViewGen, "view-build-failed: view-ack-timeout", "视觉渲染初始化超时，正在回滚场景实体");
                TickCleanupPendingLocked(fs, bridge);
            }
        }

        private void TickActiveRoomLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (_activePlan == null)
            {
                BeginCleanupPendingLocked(fs, bridge, "missing-plan", returnHeroAfterCleanup: _savedOrigin.Valid);
                return;
            }

            // R22-P1-02 & R23-P1-01: Bound-hero identity mismatch aborts BEFORE any active-room state transition or mutation.
            if (!IsEvacuationOwnerValidLocked(fs))
            {
                CancelStaleEvacuationOnHeroMismatchLocked(fs, "TickActiveRoomLocked");
                if (_lifecycle != RoomLifecycleState.Idle)
                    BeginCleanupPendingLocked(fs, bridge, "evacuation-owner-mismatch", returnHeroAfterCleanup: false);
                return;
            }

            if (!fs.HeroLivenessKnown)
            {
                PlateMachine.ReleasePressOnly();
                _lastStatusEvent = "暂时无法确认角色存活状态，已暂停测试房推进";
                PublishSnapshot("", fs.HasValidHeroTransform ? fs.HeroY - _anchorY : 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            if (IsHeroConfirmedDead(fs))
            {
                AssistTracker.DisableRequestsKeepOwnership();
                PlateMachine.ResetAll();
                ElevatorMachine.Reset();
                WaveScheduler.Reset();
                _slowMoPresetIndex = 0;
                _sink.EnqueueAudioCommand(true, Volatile.Read(ref _roomGeneration), 0u);
                _lifecycle = RoomLifecycleState.HeroDead;
                _lastStatusEvent = _runtimeSurvivalDetected
                    ? "角色已阵亡（Survival 模式警告：请复活后脱离）"
                    : "角色已阵亡，交互已冻结 · 复活后可按退出快捷键脱离";
                PublishSnapshot("", fs.HasValidHeroTransform ? fs.HeroY - _anchorY : 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            // P1-08: Suspend ALL gameplay, nav, and assist writes while external/cliff teleport is active!
            if (fs.IsTeleporting)
            {
                PlateMachine.ReleasePressOnly();
                PublishSnapshot("传送过渡中", fs.HasValidHeroTransform ? fs.HeroY - _anchorY : 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            // R4-P1-04, R5-P1-02 & R6-P1-03: Never treat invalid transform OR invalid scope as a confirmed departure!
            if (EvaluateConfirmedDepartureLocked(fs, 95f, 45f, useHubOffset: true, out bool outOfRoom, out bool scopeLost))
            {
                _sink.LogInfo("[coord] external departure detected (outOfRoom=" + outOfRoom + " scopeLost=" + scopeLost + "); cleaning up.");
                BeginCleanupPendingLocked(fs, bridge, "external-departure", returnHeroAfterCleanup: false);
                return;
            }

            if (fs.DescendantInfraUnavailable)
            {
                ElevatorMachine.Reset();
                WaveScheduler.Reset();
                _sink.LogWarn("[coord] descendant discovery component indices became unavailable inside Active room; initiating controlled recovery.");
                BeginCleanupPendingLocked(fs, bridge, "descendant-infra-unavailable", returnHeroAfterCleanup: _savedOrigin.Valid);
                return;
            }

            AuditTrackedNpcsLocked(fs, bridge, out float nearestHoriz, out float nearestVert);

            // R21-P1-05: Uncertain or foreign scope pauses cliff recovery anchors/teleports and spatial plate triggers.
            bool spatialScopeTrusted = fs.ScopeValid && (_expectedScopeRaw == 0UL || fs.ScopeRaw == _expectedScopeRaw);
            if (!spatialScopeTrusted)
            {
                PlateMachine.ReleasePressOnly();
                _lastStatusEvent = "场景作用域同步中，已暂停空间交互与断崖回收";
                PublishSnapshot("作用域同步中", fs.HasValidHeroTransform ? fs.HeroY - _anchorY : 0f, 0f, fs.IsGrounded, nearestHoriz, nearestVert, "");
                return;
            }

            float slopeDeg = fs.IsGrounded
                ? MathF.Acos(Math.Clamp(fs.GroundNormalY, -1f, 1f)) * (180f / MathF.PI)
                : 0f;

            if (fs.HasValidHeroTransform && !fs.IsTeleporting && !_teleportDispatchedThisTick)
            {
                CliffRecovery.ObserveHeroPosition(
                    fs.HeroX, fs.HeroY, fs.HeroZ,
                    _anchorX, _anchorY, _anchorZ,
                    _activePlan.CliffRecovery,
                    fs.IsGrounded, fs.GroundNormalY);

                if (CliffRecovery.ShouldRecover(
                    fs.HeroX, fs.HeroY, fs.HeroZ,
                    _anchorX, _anchorY, _anchorZ,
                    _activePlan.CliffRecovery,
                    fs.SimTimeSec,
                    out float safeX, out float safeY, out float safeZ))
                {
                    bridge.ZeroHeroVelocity(fs.HeroRaw);
                    _teleportDispatchedThisTick = true;
                    bool tpOk = bridge.TryTeleportHero(safeX, safeY, safeZ, fs.HeroRotRaw, "NRFWTestRoom:cliff-recover", true);
                    bool exhaustedNow = CliffRecovery.RecordAttemptResult(tpOk, fs.SimTimeSec);
                    if (exhaustedNow)
                    {
                        _lastStatusEvent = _config.EmergencyExitEnabled
                            ? "断崖软回收多次失败已停止自动重传，请按 Ctrl+Shift+Backspace 紧急退出或使用低语离开"
                            : "断崖软回收多次失败已停止自动重传，请使用游戏内低语传送离开";
                        _sink.LogWarn("[coord] cliff recovery exhausted after bounded attempts; halting automatic teleports while preserving manual/emergency exit.");
                    }
                    else
                    {
                        _lastStatusEvent = tpOk ? "断崖软回收：已发起安全落点传送" : "断崖软回收传送发出失败（冷却重尝试中）";
                    }
                    if (tpOk)
                        _sink.EnqueueAudioCommand(false, Volatile.Read(ref _roomGeneration), TestRoomCatalog.WwiseAssistCueEventId);
                }
            }

            SyncAssistsLocked(fs, bridge);

            bool clearedThisTick = false;
            int depressedMask = 0;
            string nearestPlateLabel = "";
            float bestPlateDistSq = 2.6f * 2.6f;

            for (int i = 0; i < _activePlan.Plates.Length; i++)
            {
                PressurePlateSpec plate = _activePlan.Plates[i];
                if (fs.HasValidHeroTransform)
                {
                    float pdx = fs.HeroX - (_anchorX + plate.Dx);
                    float pdz = fs.HeroZ - (_anchorZ + plate.Dz);
                    float pdSq = pdx * pdx + pdz * pdz;
                    if (pdSq < bestPlateDistSq)
                    {
                        bestPlateDistSq = pdSq;
                        nearestPlateLabel = plate.Label;
                    }
                }

                bool triggered = fs.HasValidHeroTransform && PlateMachine.EvaluatePlate(
                    i, plate,
                    fs.HeroX - _anchorX, fs.HeroY - _anchorY, fs.HeroZ - _anchorZ,
                    fs.IsGrounded, _lifecycle != RoomLifecycleState.Active, fs.SimTimeSec);

                if (PlateMachine.IsVisuallyDepressed(i))
                    depressedMask |= 1 << i;

                if (triggered)
                {
                    if (plate.Action == PressurePlateAction.ClearAndRestore)
                        clearedThisTick = true;
                    HandlePressurePlateActionLocked(fs, bridge, plate);
                }
            }

            if (_lifecycle != RoomLifecycleState.Active)
                return;

            var counts = Ownership.GetCounts();
            if (!clearedThisTick &&
                WaveScheduler.ShouldTriggerAutoSpawn(
                    fs.DtSec,
                    _config.TimedWaveIntervalSeconds,
                    _livingNpcs.Count,
                    _config.MaxActiveSpawns,
                    ElevatorMachine.IsBusy,
                    cleanupPending: counts.PendingCleanup > 0))
            {
                var preset = TestRoomCatalog.GetPresetByIndex(_selectedPresetIndex);
                if (ElevatorMachine.TryStartDelivery(preset.Id, out uint cue))
                {
                    _sink.EnqueueAudioCommand(false, Volatile.Read(ref _roomGeneration), cue);
                    _lastStatusEvent = "波次触发升降梯投放：" + preset.DisplayName;
                }
            }

            ElevatorStepEvent elevStep = ElevatorMachine.Step(fs.DtSec);
            if (elevStep.WwiseCueId != 0u)
                _sink.EnqueueAudioCommand(false, Volatile.Read(ref _roomGeneration), elevStep.WwiseCueId);

            if (elevStep.SpawnDue && _lifecycle == RoomLifecycleState.Active && !clearedThisTick && counts.PendingCleanup == 0)
            {
                ExecuteElevatorDockedSpawnLocked(fs, bridge, ElevatorMachine.PendingPresetId);
            }

            int assistMask = 0;
            if (AssistTracker.GodModeRequested && AssistTracker.OwnsGod) assistMask |= 1;
            if (AssistTracker.InfiniteFocusStaminaRequested && AssistTracker.OwnsFocusOrStamina) assistMask |= 2;
            if (_slowMoPresetIndex != 0 && _config.EnableExperimentalSlowMo) assistMask |= 4;
            if (WaveScheduler.Mode != WaveMode.Manual) assistMask |= 8;

            string zoneName = TestRoomLayout.ClassifyZoneName(_activePlan, fs.HeroX - _anchorX, fs.HeroZ - _anchorZ);
            var renderSnap = new RoomRenderUpdateSnapshot
            {
                RoomGeneration = Volatile.Read(ref _roomGeneration),
                ElevatorHeight01 = elevStep.NormalizedHeight01,
                ElevatorPhase = elevStep.Phase,
                DepressedPlateMask = depressedMask,
                ActiveAssistMask = assistMask,
                AnchorX = _anchorX,
                AnchorY = _anchorY,
                AnchorZ = _anchorZ,
            };

            PublishSnapshot(zoneName, fs.HeroY - _anchorY, slopeDeg, fs.IsGrounded, nearestHoriz, nearestVert, nearestPlateLabel, renderSnap);
        }

        private void TickHeroDeadLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            // R13-P1-03: Defer HeroDead revival/departure classification while a native teleport is active!
            if (fs.IsTeleporting)
                return;

            // R7-P1-02: Route HeroDead external departure through EvaluateConfirmedDepartureLocked (requires HeroAlive && fs.ScopeValid && !fs.IsTeleporting).
            if (IsHeroConfirmedAlive(fs) && EvaluateConfirmedDepartureLocked(fs, 95f, 45f, useHubOffset: true, out _, out _))
            {
                BeginCleanupPendingLocked(fs, bridge, "respawned-outside", returnHeroAfterCleanup: false);
                return;
            }

            if (IsHeroConfirmedAlive(fs))
            {
                RestoreOwnedAssistsIfLivingHero(fs, bridge);
                AssistTracker.EnsureHeroEntity(fs.HeroRaw);

                // R4-P1-03: Never return to Active if Unity visuals were lost while dead!
                if (!_presentationHealthy)
                {
                    BeginCleanupPendingLocked(fs, bridge, "hero-revived-without-presentation", returnHeroAfterCleanup: _savedOrigin.Valid);
                    return;
                }

                if (_activePlan != null)
                {
                    CliffRecovery.Reset(
                        _anchorX + _activePlan.CliffRecovery.SafeFallbackDx,
                        _anchorY + _activePlan.CliffRecovery.SafeFallbackDy,
                        _anchorZ + _activePlan.CliffRecovery.SafeFallbackDz);
                }
                _lifecycle = RoomLifecycleState.Active;
                _lastStatusEvent = "角色已复活，测试房恢复运行（辅助增益已安全复位）";
                PublishSnapshot("", fs.HasValidHeroTransform ? fs.HeroY - _anchorY : 0f, 0f, fs.IsGrounded, -1f, 0f, "");
            }
        }

        private bool TryBindAwaitingRespawnOwnerLocked(in NativeFrameState fs)
        {
            if (!IsHeroConfirmedAlive(fs))
                return true;

            // R13-P1-01, R14-P1-02, R18-P1-03, R20-P1-02 & R21-P1-01: Transition Armed -> Consumed permanently on first valid living replacement
            // (or original owner revival) so a later duplicate emergency cannot re-arm a consumed respawn swap.
            if (!IsEvacuationOwnerValidLocked(fs))
            {
                if (_deadRespawnSwapState == DeadRespawnSwapState.Armed && fs.HeroBoundValid && fs.HeroExists && fs.HeroRaw != 0UL)
                {
                    _sink.LogInfo("[coord] dead emergency respawn switched hero raw=" + _savedOriginOwnerHeroRaw + " -> " + fs.HeroRaw + "; rebinding evacuation owner.");
                    _savedOriginOwnerHeroRaw = fs.HeroRaw;
                    _deadRespawnSwapState = DeadRespawnSwapState.Consumed;
                    return true;
                }

                _awaitingRespawnTransactionActive = false;
                CancelStaleEvacuationOnHeroMismatchLocked(fs, "AwaitingRespawnForReturn");
                return false;
            }

            if (fs.HeroBoundValid && fs.HeroExists && fs.HeroRaw != 0UL && _deadRespawnSwapState == DeadRespawnSwapState.Armed)
                _deadRespawnSwapState = DeadRespawnSwapState.Consumed;
            return true;
        }

        private void TickAwaitingRespawnForReturnLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (!IsHeroConfirmedAlive(fs)) return;
            if (!TryBindAwaitingRespawnOwnerLocked(fs)) return;

            if (fs.IsTeleporting) return;

            _awaitingRespawnTransactionActive = false;
            RestoreOwnedAssistsIfLivingHero(fs, bridge);
            // R18-P2-01: Transition directly into ReturningOut without repeating presentation teardown already completed on dead leave.
            EnterReturningOutLocked(fs, bridge, resetTransaction: !_returnTransactionActive);
        }

        private void HandlePressurePlateActionLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, PressurePlateSpec plate)
        {
            int curGen = Volatile.Read(ref _roomGeneration);
            _sink.EnqueueAudioCommand(false, curGen, TestRoomCatalog.WwisePlatePressEventId);

            switch (plate.Action)
            {
                case PressurePlateAction.SpawnNext:
                {
                    if (_livingNpcs.Count >= _config.MaxActiveSpawns)
                    {
                        _lastStatusEvent = "场上存活敌人已达上限 (" + _livingNpcs.Count + "/" + _config.MaxActiveSpawns + ")，请先清场";
                        return;
                    }
                    var preset = TestRoomCatalog.GetPresetByIndex(_selectedPresetIndex);
                    if (ElevatorMachine.TryStartDelivery(preset.Id, out uint cue))
                    {
                        _sink.EnqueueAudioCommand(false, curGen, cue);
                        _lastStatusEvent = "升降梯启动：准备投放 " + preset.DisplayName;
                    }
                    else
                    {
                        _lastStatusEvent = "升降梯正在运行中，请稍候";
                    }
                    break;
                }

                case PressurePlateAction.CyclePreset:
                {
                    _selectedPresetIndex = (_selectedPresetIndex + 1) % TestRoomCatalog.EnemyPresets.Length;
                    var preset = TestRoomCatalog.GetPresetByIndex(_selectedPresetIndex);
                    _lastStatusEvent = "已切换预设：" + preset.DisplayName;
                    break;
                }

                case PressurePlateAction.ToggleWaveMode:
                {
                    WaveMode nextMode = WaveScheduler.CycleMode();
                    _lastStatusEvent = "波次模式：" + TestRoomPolicy.FormatWaveModeName(nextMode);
                    break;
                }

                case PressurePlateAction.SpawnDummyTrio:
                {
                    SpawnDummyTriangleLocked(fs, bridge);
                    break;
                }

                case PressurePlateAction.ClearAndRestore:
                {
                    int clearedCount = MarkAllNpcsPendingCleanupLocked(bridge, fs.HeroRaw);
                    RunCleanupExecutorLocked(bridge);
                    ElevatorMachine.Reset();
                    WaveScheduler.NotifyClearAndPause(3.0f);
                    _sink.EnqueueAudioCommand(true, curGen, 0u);

                    HeroAssistCapabilities caps = bridge.QueryAssistCaps(fs.HeroRaw);
                    bridge.TryRestoreLivingHeroResources(fs.HeroRaw, caps, out string restoreDetail);
                    _sink.EnqueueAudioCommand(false, curGen, TestRoomCatalog.WwisePlateHeavyEventId);
                    _lastStatusEvent = $"已清场({clearedCount}) · 波次静默3s · {restoreDetail}";
                    break;
                }

                case PressurePlateAction.ToggleGodMode:
                {
                    HeroAssistCapabilities caps = bridge.QueryAssistCaps(fs.HeroRaw);
                    if (!caps.CanToggleGod)
                    {
                        _lastStatusEvent = "无敌切换不可用：英雄实体缺少可用 Health/Damage 组件或偏移未校验";
                        return;
                    }
                    bool on = AssistTracker.ToggleGodMode();
                    SyncAssistsLocked(fs, bridge);
                    _sink.EnqueueAudioCommand(false, curGen, TestRoomCatalog.WwiseAssistCueEventId);
                    _lastStatusEvent = (on && AssistTracker.OwnsGod)
                        ? "无敌模式：已开启"
                        : (!on && !AssistTracker.OwnsGod)
                            ? "无敌模式：已关闭（已恢复原始状态）"
                            : "无敌模式请求已变更，等待组件写入确认";
                    break;
                }

                case PressurePlateAction.ToggleInfiniteFocusStamina:
                {
                    HeroAssistCapabilities caps = bridge.QueryAssistCaps(fs.HeroRaw);
                    if (!caps.CanToggleFocusStamina)
                    {
                        _lastStatusEvent = "无限专注/体力不可用：组件偏移未通过校验";
                        return;
                    }
                    bool on = AssistTracker.ToggleInfiniteFocusStamina();
                    SyncAssistsLocked(fs, bridge);
                    _sink.EnqueueAudioCommand(false, curGen, TestRoomCatalog.WwiseAssistCueEventId);
                    _lastStatusEvent = (on && AssistTracker.OwnsFocusOrStamina)
                        ? "无限专注/体力：已开启"
                        : (!on && !AssistTracker.OwnsFocusOrStamina)
                            ? "无限专注/体力：已关闭（已恢复原始状态）"
                            : "无限专注/体力请求已变更，等待组件写入确认";
                    break;
                }

                case PressurePlateAction.CycleSlowMo:
                {
                    if (!_config.EnableExperimentalSlowMo)
                    {
                        _slowMoPresetIndex = 0;
                        _lastStatusEvent = "慢动作默认关闭（请在 UserData/NRFWTestRoom.json 将 EnableExperimentalSlowMo 设为 true）";
                        return;
                    }
                    _slowMoPresetIndex = (_slowMoPresetIndex + 1) % TestRoomPolicy.SlowMoPresets.Length;
                    float scale = TestRoomPolicy.SlowMoPresets[_slowMoPresetIndex];
                    _sink.EnqueueAudioCommand(false, curGen, TestRoomCatalog.WwiseAssistCueEventId);
                    _lastStatusEvent = string.Create(CultureInfo.InvariantCulture, $"慢动作目标倍率：{scale:0.##}x");
                    break;
                }

                case PressurePlateAction.ReturnToOrigin:
                {
                    BeginLeaveLocked(fs, bridge, isEmergency: false);
                    break;
                }
            }
        }

        private void ScrubRetiredControllerCachesLocked()
        {
            if (_deferredOrphanControllerRaws.Count > 0)
            {
                var toRemove = new List<ulong>();
                foreach (ulong raw in _deferredOrphanControllerRaws)
                {
                    if (!Ownership.TryGet(raw, out _))
                        toRemove.Add(raw);
                }
                for (int i = 0; i < toRemove.Count; i++)
                    _deferredOrphanControllerRaws.Remove(toRemove[i]);
            }

            for (int i = 0; i < _livingNpcs.Count; i++)
            {
                TrackedNpcState npc = _livingNpcs[i];
                if (npc.ControllerRaw != 0UL && !Ownership.TryGet(npc.ControllerRaw, out _))
                    npc.ControllerRaw = 0UL;
                if (npc.InteractionControllerRaw != 0UL && !Ownership.TryGet(npc.InteractionControllerRaw, out _))
                    npc.InteractionControllerRaw = 0UL;
            }
        }

        private void MarkUnresolvedFailedSpawnPawnsLocked()
        {
            foreach (OwnedEntityEntry e in Ownership.SnapshotEntries())
            {
                if (e.Kind != OwnedEntityKind.NpcPawn || !e.PendingCleanup)
                    continue;
                bool trackedLiving = false;
                for (int i = 0; i < _livingNpcs.Count; i++)
                {
                    if (_livingNpcs[i].PawnRaw == e.EntityRaw)
                    {
                        trackedLiving = true;
                        break;
                    }
                }
                if (!trackedLiving)
                {
                    _pendingDiscoveryPawnRaws.Add(e.EntityRaw);
                    _pawnsRequiringPostAllocationDescendantScan.Add(e.EntityRaw);
                }
            }
        }

        private void ExecuteElevatorDockedSpawnLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, string presetId)
        {
            if (fs.DescendantInfraUnavailable)
            {
                _lastStatusEvent = "组件索引未就绪，已拒绝电梯投放";
                return;
            }
            if (_livingNpcs.Count >= _config.MaxActiveSpawns)
            {
                _lastStatusEvent = "投放取消：已达上限 (" + _livingNpcs.Count + "/" + _config.MaxActiveSpawns + ")";
                return;
            }

            var preset = TestRoomCatalog.GetPresetByIndex(TestRoomCatalog.FindPresetIndex(presetId));
            float dx = _anchorX + _activePlan.Elevator.DockDx;
            float dy = _anchorY + _activePlan.Elevator.DockDy;
            float dz = _anchorZ + _activePlan.Elevator.DockDz;

            bool spawned = bridge.TrySpawnNpc(preset, dx, dy, dz, MathF.PI, _expectedScopeRaw, "elevator", Ownership,
                out ulong pawnRaw, out ulong ctrlRaw, out ulong ictrlRaw, out string failReason);
            ScrubRetiredControllerCachesLocked();
            if (spawned)
            {
                if (ctrlRaw == fs.HeroRaw) ctrlRaw = 0UL;
                if (ictrlRaw == fs.HeroRaw) ictrlRaw = 0UL;
                _livingNpcs.Add(new TrackedNpcState(pawnRaw, ctrlRaw, ictrlRaw, preset.Id, preset.NpcGuid));
                _lastStatusEvent = "已投放：" + preset.DisplayName + " (" + _livingNpcs.Count + "/" + _config.MaxActiveSpawns + ")";
            }
            else
            {
                MarkUnresolvedFailedSpawnPawnsLocked();
                RunCleanupExecutorLocked(bridge, fs.HeroRaw);
                _lastStatusEvent = "投放拦截 (" + failReason + ")：" + preset.DisplayName;
            }
        }

        private void SpawnDummyTriangleLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (fs.DescendantInfraUnavailable)
            {
                _lastStatusEvent = "组件索引未就绪，已拒绝木桩三角阵投放";
                return;
            }
            if (_activePlan == null || _activePlan.DummyTrioOffsets == null) return;

            int spawned = 0;
            string lastFail = "";
            for (int i = 0; i < _activePlan.DummyTrioOffsets.Length; i++)
            {
                if (_livingNpcs.Count >= _config.MaxActiveSpawns) break;
                var (dx, dy, dz) = _activePlan.DummyTrioOffsets[i];
                var preset = i == 1 ? TestRoomCatalog.GetPresetByIndex(1) : TestRoomCatalog.GetPresetByIndex(0);
                bool ok = bridge.TrySpawnNpc(preset, _anchorX + dx, _anchorY + dy, _anchorZ + dz, MathF.PI, _expectedScopeRaw, "dummy-trio", Ownership,
                    out ulong pawnRaw, out ulong ctrlRaw, out ulong ictrlRaw, out string fail);
                ScrubRetiredControllerCachesLocked();
                if (ok)
                {
                    if (ctrlRaw == fs.HeroRaw) ctrlRaw = 0UL;
                    if (ictrlRaw == fs.HeroRaw) ictrlRaw = 0UL;
                    _livingNpcs.Add(new TrackedNpcState(pawnRaw, ctrlRaw, ictrlRaw, preset.Id, preset.NpcGuid));
                    spawned++;
                }
                else
                {
                    lastFail = fail;
                    MarkUnresolvedFailedSpawnPawnsLocked();
                    RunCleanupExecutorLocked(bridge, fs.HeroRaw);
                }
            }

            _lastStatusEvent = spawned > 0
                ? $"已召唤训练木桩三角阵 ({spawned} 个)"
                : $"木桩三角阵召唤受限 ({lastFail})";
        }

        private void AuditTrackedNpcsLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, out float nearestHoriz, out float nearestVert)
        {
            nearestHoriz = -1f;
            nearestVert = 0f;
            if (_livingNpcs.Count == 0) return;

            bool changed = false;
            var audits = new (
                TrackedNpcState Npc,
                NpcLivenessStatus Liveness,
                bool NavValid,
                ulong SanitizedCtrl,
                ulong SanitizedInteract,
                float HDist,
                float VDelta,
                string RejectReason,
                bool Unregistered)[_livingNpcs.Count];

            // Pass 1 (R4-P1-02): Gather all active surviving controller references BEFORE marking any displaced controller pending!
            var survivingControllers = new HashSet<ulong>();
            for (int i = 0; i < _livingNpcs.Count; i++)
            {
                TrackedNpcState npc = _livingNpcs[i];
                if (!Ownership.TryGet(npc.PawnRaw, out var auditedPawn) || auditedPawn.Kind != OwnedEntityKind.NpcPawn)
                {
                    audits[i] = (npc, NpcLivenessStatus.Missing, false, 0UL, 0UL, 0f, 0f, "unregistered-pawn", true);
                    continue;
                }
                bridge.RefreshAndAuditNpc(
                    npc, fs.HeroRaw, fs.HeroX, fs.HeroY, fs.HeroZ, Ownership,
                    out NpcLivenessStatus liveness, out bool navValid,
                    out ulong newCtrl, out ulong newInteract,
                    out float hDist, out float vDelta, out string rejectReason);

                ulong sanCtrl = (newCtrl != 0UL && newCtrl != npc.PawnRaw && newCtrl != fs.HeroRaw && !Ownership.IsProtectedHeroInActiveOrMatchingArchive(newCtrl)) ? newCtrl : 0UL;
                ulong sanInteract = (newInteract != 0UL && newInteract != npc.PawnRaw && newInteract != sanCtrl && newInteract != fs.HeroRaw && !Ownership.IsProtectedHeroInActiveOrMatchingArchive(newInteract)) ? newInteract : 0UL;
                audits[i] = (npc, liveness, navValid, sanCtrl, sanInteract, hDist, vDelta, rejectReason, false);

                if (liveness == NpcLivenessStatus.Alive && navValid)
                {
                    if (sanCtrl != 0UL) survivingControllers.Add(sanCtrl);
                    if (sanInteract != 0UL) survivingControllers.Add(sanInteract);
                }
                else if (liveness == NpcLivenessStatus.Unknown && npc.UnknownLivenessCount + 1 < 3)
                {
                    CollectPawnDependenciesLocked(npc, survivingControllers);
                }
            }

            // Pass 2: Apply retirements & controller updates cleanly with global active-controller protection.
            for (int i = _livingNpcs.Count - 1; i >= 0; i--)
            {
                var a = audits[i];
                TrackedNpcState npc = a.Npc;

                if (a.Unregistered)
                {
                    RetirePawnDependenciesLocked(npc, survivingControllers, discoveryIncomplete: false);
                    _livingNpcs.RemoveAt(i);
                    changed = true;
                    continue;
                }

                if (a.Liveness == NpcLivenessStatus.Missing)
                {
                    RetirePawnDependenciesLocked(npc, survivingControllers, discoveryIncomplete: false);
                    ConfirmEntityDestroyedLocked(npc.PawnRaw, retainAncestry: true);
                    _livingNpcs.RemoveAt(i);
                    changed = true;
                    continue;
                }

                // R3-P1-02 & R23-P0-01: Exception/Unknown never falsely marks NPC as Corpse; quarantine after 3 consecutive Unknown ticks
                // WITHOUT skipping controller discovery! Queue pending discovery so barrier protects pawn until discovery resolves.
                if (a.Liveness == NpcLivenessStatus.Unknown)
                {
                    npc.UnknownLivenessCount++;
                    _sink.LogWarn("[coord] liveness unknown (" + npc.UnknownLivenessCount + "/3) for pawn=" + npc.PawnRaw);
                    if (npc.UnknownLivenessCount >= 3)
                    {
                        RetirePawnDependenciesLocked(npc, survivingControllers, discoveryIncomplete: true);
                        _pendingDiscoveryPawnRaws.Add(npc.PawnRaw);
                        Ownership.MarkPendingCleanup(npc.PawnRaw);
                        _livingNpcs.RemoveAt(i);
                        changed = true;
                    }
                    continue;
                }
                npc.UnknownLivenessCount = 0;

                if (a.Liveness == NpcLivenessStatus.Dead)
                {
                    var deadDeps = new HashSet<ulong>();
                    CollectPawnDependenciesLocked(npc, deadDeps);
                    foreach (ulong dep in deadDeps)
                    {
                        if (Ownership.TryGet(dep, out var depEntry) && depEntry.ParentPawnRaw != npc.PawnRaw)
                            _deferredOrphanControllerRaws.Add(dep);
                    }
                    Ownership.MarkCorpse(npc.PawnRaw);
                    _livingNpcs.RemoveAt(i);
                    changed = true;
                    continue;
                }

                if (a.SanitizedCtrl != npc.ControllerRaw || a.SanitizedInteract != npc.InteractionControllerRaw)
                {
                    ulong oldCtrl = npc.ControllerRaw;
                    ulong oldInteract = npc.InteractionControllerRaw;

                    ulong committedCtrl = a.SanitizedCtrl != 0UL &&
                        Ownership.TryRegisterLiveController(a.SanitizedCtrl, OwnedEntityKind.AiController, npc.PawnRaw, fs.HeroRaw)
                        ? a.SanitizedCtrl
                        : 0UL;
                    ulong committedInteract = a.SanitizedInteract != 0UL &&
                        Ownership.TryRegisterLiveController(a.SanitizedInteract, OwnedEntityKind.InteractionController, npc.PawnRaw, fs.HeroRaw)
                        ? a.SanitizedInteract
                        : 0UL;

                    if (oldCtrl != 0UL && oldCtrl != committedCtrl && oldCtrl != committedInteract && !survivingControllers.Contains(oldCtrl))
                        Ownership.MarkPendingCleanup(oldCtrl);
                    if (oldInteract != 0UL && oldInteract != oldCtrl && oldInteract != committedCtrl && oldInteract != committedInteract && !survivingControllers.Contains(oldInteract))
                        Ownership.MarkPendingCleanup(oldInteract);

                    npc.ControllerRaw = committedCtrl;
                    npc.InteractionControllerRaw = committedInteract;
                    changed = true;
                }

                if (!a.NavValid)
                {
                    _sink.LogWarn("[coord] nav audit failed on living NPC (" + a.RejectReason + "): pawn=" + npc.PawnRaw + " -> retiring to CleanupPending.");
                    RetirePawnDependenciesLocked(npc, survivingControllers, discoveryIncomplete: true);
                    _pendingDiscoveryPawnRaws.Add(npc.PawnRaw);
                    Ownership.MarkPendingCleanup(npc.PawnRaw);
                    _livingNpcs.RemoveAt(i);
                    changed = true;
                    continue;
                }

                if (a.HDist >= 0f && (nearestHoriz < 0f || a.HDist < nearestHoriz))
                {
                    nearestHoriz = a.HDist;
                    nearestVert = a.VDelta;
                }
            }

            if (changed)
                RunCleanupExecutorLocked(bridge);
            ScrubRetiredControllerCachesLocked();
        }

        private int MarkAllNpcsPendingCleanupLocked(ITestRoomNativeBridge bridge = null, ulong heroRaw = 0UL)
        {
            int count = _livingNpcs.Count;
            CaptureLivingPawnControllersBeforeTeardownLocked(bridge, heroRaw);
            foreach (var entry in Ownership.SnapshotEntries())
            {
                if (entry.Kind != OwnedEntityKind.StaticGeometry)
                    Ownership.MarkPendingCleanup(entry.EntityRaw);
            }
            _livingNpcs.Clear();
            return count;
        }

        private bool EvaluateConfirmedDepartureLocked(
            in NativeFrameState fs,
            float maxHorizDist,
            float maxVertDist,
            bool useHubOffset,
            out bool departedByDistance,
            out bool departedByScope)
        {
            departedByDistance = false;
            departedByScope = false;

            // R6-P1-03: Invalid scope is an uncertain transition; NEVER establish departure by distance OR scope when !fs.ScopeValid!
            if (!fs.ScopeValid)
                return false;

            bool hasRef = false;
            float refX = 0f, refY = 0f, refZ = 0f;
            if (_anchorInitialized)
            {
                hasRef = true;
                refX = _anchorX + (useHubOffset && _activePlan != null ? _activePlan.HubDx : 0f);
                refY = _anchorY + (useHubOffset && _activePlan != null ? _activePlan.HubDy : 0f);
                refZ = _anchorZ + (useHubOffset && _activePlan != null ? _activePlan.HubDz : 0f);
            }
            else if (_arrivalRefInitialized)
            {
                hasRef = true;
                refX = _arrivalRefX;
                refY = _arrivalRefY;
                refZ = _arrivalRefZ;
            }

            if (hasRef && fs.HasValidHeroTransform)
            {
                float dx = fs.HeroX - refX;
                float dz = fs.HeroZ - refZ;
                float dy = MathF.Abs(fs.HeroY - refY);
                departedByDistance = dx * dx + dz * dz > maxHorizDist * maxHorizDist ||
                    (maxVertDist > 0f && dy > maxVertDist);
            }

            ulong refScope = _expectedScopeRaw != 0UL ? _expectedScopeRaw : _arrivalScopeRaw;
            departedByScope = refScope != 0UL && fs.ScopeRaw != refScope;
            return departedByDistance || departedByScope;
        }

        private void BeginLeaveLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, bool isEmergency, bool allowFromCleanupPending = false, bool userInitiated = false)
        {
            // R7-P1-01: Completed-return flag prohibits duplicate teleports even if deferred cleanup transitioned through Suspended.
            if (_returnCompletedNoTeleport)
            {
                Volatile.Write(ref _emergencyExitLatched, 0);
                return;
            }

            // R6-P1-02: Separate pre-return cleanup (saved origin valid -> emergency evacuation MUST proceed!)
            // from post-return cleanup (origin cleared -> duplicate return prohibited!).
            bool isPostReturnCleanup = _lifecycle == RoomLifecycleState.CleanupPending && !_savedOrigin.Valid && !_returnAfterCleanup;
            bool isNonEmergencyPreReturnCleanup = _lifecycle == RoomLifecycleState.CleanupPending && !allowFromCleanupPending && !(isEmergency && _savedOrigin.Valid);

            if (_lifecycle == RoomLifecycleState.Idle ||
                _lifecycle == RoomLifecycleState.SessionDisabled ||
                _lifecycle == RoomLifecycleState.ReturningOut ||
                isPostReturnCleanup ||
                isNonEmergencyPreReturnCleanup)
            {
                if (isEmergency && !(_lifecycle == RoomLifecycleState.CleanupPending && (_returnAfterCleanup || _savedOrigin.Valid)))
                    Volatile.Write(ref _emergencyExitLatched, 0);
                return;
            }

            // R17-P1-04, R19-P1-03, R20-P1-03 & R21-P1-01: Idempotent inside dead-respawn wait transaction;
            // only transitions NotGranted -> Armed (NEVER Consumed -> Armed).
            if (_lifecycle == RoomLifecycleState.AwaitingRespawnForReturn || _awaitingRespawnTransactionActive)
            {
                if (isEmergency)
                    Volatile.Write(ref _emergencyExitLatched, 0);
                if (IsHeroConfirmedDead(fs) &&
                    _deadRespawnSwapState == DeadRespawnSwapState.NotGranted &&
                    !_returnTransactionActive &&
                    userInitiated &&
                    isEmergency &&
                    IsEvacuationOwnerValidLocked(fs))
                {
                    _deadRespawnSwapState = DeadRespawnSwapState.Armed;
                }
                return;
            }

            // R5-P1-04: Consume incoming emergency intent once leave transition begins.
            if (isEmergency)
                Volatile.Write(ref _emergencyExitLatched, 0);

            PlateMachine.ResetAll();
            ElevatorMachine.Reset();
            WaveScheduler.Reset();
            _slowMoPresetIndex = 0;

            RetirePresentationOnceLocked(isEmergency ? "emergency-exit" : "leave-room");

            CaptureLivingPawnControllersBeforeTeardownLocked(bridge, fs.HeroRaw);
            Ownership.MarkAllPendingCleanup();
            _livingNpcs.Clear();
            RunCleanupExecutorLocked(bridge);

            // R3-P1-06, R14-P1-02, R15-P1-02, R18-P1-02, R19-P1-03 & R21-P1-01: Require positively established evacuation owner AND confirmed HeroLivenessKnown death;
            // arm swap ONLY from NotGranted when no living return transaction is active.
            if (!IsHeroConfirmedAlive(fs))
            {
                AssistTracker.DisableRequestsKeepOwnership();
                if (!IsEvacuationOwnerValidLocked(fs))
                {
                    CancelStaleEvacuationOnHeroMismatchLocked(fs, "BeginLeaveDead");
                    return;
                }
                if (IsHeroConfirmedDead(fs) &&
                    _deadRespawnSwapState == DeadRespawnSwapState.NotGranted &&
                    !_returnTransactionActive &&
                    userInitiated &&
                    isEmergency &&
                    (_lifecycle == RoomLifecycleState.Active ||
                     _lifecycle == RoomLifecycleState.HeroDead ||
                     _lifecycle == RoomLifecycleState.Suspended))
                {
                    _deadRespawnSwapState = DeadRespawnSwapState.Armed;
                }
                _awaitingRespawnTransactionActive = true;
                _lifecycle = RoomLifecycleState.AwaitingRespawnForReturn;
                _lastStatusEvent = fs.HeroLivenessKnown
                    ? "已清理测试实体，等待角色复活后自动返回原地"
                    : "已清理测试实体，暂无法确认角色存活状态，恢复后将自动返回原地";
                PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
                return;
            }
            if (_deadRespawnSwapState == DeadRespawnSwapState.Armed)
                _deadRespawnSwapState = DeadRespawnSwapState.Consumed;
            _awaitingRespawnTransactionActive = false;

            RestoreOwnedAssistsIfLivingHero(fs, bridge);

            // R13-P1-01: Never enter ReturningOut or dispatch return teleport for a replacement hero if exact evacuation ownership is enforced!
            if (!IsEvacuationOwnerValidLocked(fs))
            {
                CancelStaleEvacuationOnHeroMismatchLocked(fs, "BeginLeave");
                return;
            }

            EnterReturningOutLocked(fs, bridge, resetTransaction: !_returnTransactionActive);
        }

        // R2-P1-07, R18-P1-04, R18-P2-01 & R19-P1-01: Shared return entry that starts a bounded transaction OR resumes an interrupted one
        // without resetting attempt budgets, stage settlement timers, or repeating teardown.
        private void EnterReturningOutLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, bool resetTransaction)
        {
            _suspendAwaitingManualExit = false;
            _awaitingRespawnTransactionActive = false;
            _lifecycle = RoomLifecycleState.ReturningOut;
            if (resetTransaction)
            {
                _returnTransactionActive = true;
                _stateElapsedSec = 0f;
                _returnStageElapsedSec = 0f;
                _returnTeleportIssued = false;
                _returnIssueAttempts = 0;
                _returnFallbackIssued = false;
                _fallbackTeleportSeenActive = false;
                _fallbackBaselineCaptured = false;
                _fallbackStartScopeRaw = 0UL;
                _fallbackStartPosValid = false;
                _fallbackStartX = _fallbackStartZ = 0f;
                IssueReturnTeleportLocked(fs, bridge);
                _returningOutTickedThisTick = true;
                PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            TickReturningOutLocked(fs, bridge);
        }

        private void CaptureFallbackStartLocked(in NativeFrameState fs)
        {
            if (_fallbackBaselineCaptured) return;
            _fallbackBaselineCaptured = true;
            _fallbackStartScopeRaw = fs.ScopeValid ? fs.ScopeRaw : 0UL;
            _fallbackStartPosValid = fs.HasValidHeroTransform;
            _fallbackStartX = fs.HeroX;
            _fallbackStartZ = fs.HeroZ;
        }

        private void IssueReturnTeleportLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            // R13-P1-01 & R14-P1-02: Revalidate exact evacuation ownership at every native teleport dispatch, retry, and Sacrament escalation!
            if (!IsEvacuationOwnerValidLocked(fs))
            {
                CancelStaleEvacuationOnHeroMismatchLocked(fs, "IssueReturnTeleport");
                return;
            }

            // R19-P1-04: Never dispatch return/Sacrament teleports or consume retry attempts against a dead or unknown-liveness hero.
            if (!IsHeroConfirmedAlive(fs))
            {
                _lastStatusEvent = fs.HeroLivenessKnown
                    ? "角色已阵亡，暂停返回传送与重试计时，等待复活后继续"
                    : "暂时无法确认角色存活状态，暂停返回传送等待恢复";
                return;
            }

            // R14-P1-01 & R15-P1-03: Shared return-dispatch boundary — NEVER dispatch any return/Sacrament teleport while native teleport is active or a teleport already fired this tick!
            if (fs.IsTeleporting || _teleportDispatchedThisTick)
            {
                _lastStatusEvent = "检测到传送正在进行，等待当前传送结算后再执行返回…";
                return;
            }

            if (_savedOrigin.Valid && !_returnFallbackIssued)
            {
                _returnIssueAttempts++;
                _teleportDispatchedThisTick = true;
                _returnTeleportIssued = bridge.TryTeleportHero(
                    _savedOrigin.X, _savedOrigin.Y, _savedOrigin.Z, _savedOrigin.RotRaw,
                    "NRFWTestRoom:return-origin", true);
                if (_returnTeleportIssued)
                {
                    _stateElapsedSec = 0f;
                    _returnStageElapsedSec = 0f;
                }
                if (!_returnTeleportIssued && _returnIssueAttempts >= 5)
                {
                    _sink.LogWarn("[coord] origin teleport failed 5 attempts; escalating to Sacrament fallback next settled tick.");
                    _returnFallbackIssued = true;
                    _returnIssueAttempts = 0;
                    _stateElapsedSec = 0f;
                    _returnStageElapsedSec = 0f;
                    CaptureFallbackStartLocked(fs);
                    _lastStatusEvent = "返回原位连续失败，下一帧将回退至圣礼城低语…";
                    return;
                }
                _lastStatusEvent = _returnTeleportIssued ? "正在返回进入前位置…" : $"返回传送待重试 ({_returnIssueAttempts}/5)…";
                return;
            }

            // Sacrament fallback route (bounded retries, R3-P1-05)
            _returnFallbackIssued = true;
            CaptureFallbackStartLocked(fs);
            _returnIssueAttempts++;
            _teleportDispatchedThisTick = true;
            _returnTeleportIssued = bridge.TryTeleportToSacrament("NRFWTestRoom:return-sacrament");
            if (_returnTeleportIssued)
            {
                _stateElapsedSec = 0f;
                _returnStageElapsedSec = 0f;
            }
            _lastStatusEvent = _returnTeleportIssued ? "正在返回圣礼城低语…" : $"圣礼城回退传送待重试 ({_returnIssueAttempts}/5)…";
        }

        // R10-P1-03 & R11-P1-02: Affirmative verified safe-exit check when host arrival never occurred.
        private void EnterManualSuspendedLocked(in NativeFrameState fs, string statusEvent)
        {
            Volatile.Write(ref _emergencyExitLatched, 0);
            _returnTransactionActive = false;
            _returnStageElapsedSec = 0f;
            _awaitingRespawnTransactionActive = false;
            _suspendAwaitingManualExit = true;
            _suspendEnteredScopeRaw = fs.ScopeValid ? fs.ScopeRaw : 0UL;
            _suspendEnteredPosValid = fs.HasValidHeroTransform;
            _suspendEnteredX = fs.HeroX;
            _suspendEnteredZ = fs.HeroZ;
            _lifecycle = RoomLifecycleState.Suspended;
            _lastStatusEvent = statusEvent;
        }

        private bool EvaluatePreArrivalSafeExitLocked(in NativeFrameState fs)
        {
            if (_hostArrivalConfirmed || !fs.ScopeValid || !fs.HasValidHeroTransform || fs.IsTeleporting || fs.HostChunkMatches || Ownership.TotalCount > 0)
                return false;

            float hdx = fs.HeroX - _activeHost.AnchorX;
            float hdz = fs.HeroZ - _activeHost.AnchorZ;
            if (hdx * hdx + hdz * hdz > 65f * 65f)
                return true;

            // R12-P1-03A: Use ONLY fallback/suspension baselines for near-host departure scope comparison.
            bool scopeChanged = (_fallbackStartScopeRaw != 0UL && fs.ScopeRaw != _fallbackStartScopeRaw) ||
                                (_suspendEnteredScopeRaw != 0UL && fs.ScopeRaw != _suspendEnteredScopeRaw);
            bool movedFromFallbackStart = _fallbackStartPosValid &&
                ((fs.HeroX - _fallbackStartX) * (fs.HeroX - _fallbackStartX) + (fs.HeroZ - _fallbackStartZ) * (fs.HeroZ - _fallbackStartZ) > 20f * 20f);
            bool movedFromSuspend = _suspendEnteredPosValid &&
                ((fs.HeroX - _suspendEnteredX) * (fs.HeroX - _suspendEnteredX) + (fs.HeroZ - _suspendEnteredZ) * (fs.HeroZ - _suspendEnteredZ) > 20f * 20f);

            if (fs.HostChunkResolved && (scopeChanged || movedFromFallbackStart || movedFromSuspend))
                return true;
            return false;
        }

        private void TickReturningOutLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (_returningOutTickedThisTick)
                return;
            _returningOutTickedThisTick = true;

            _stateElapsedSec += Math.Clamp(fs.DtSec, 0f, 0.25f);
            RunCleanupExecutorLocked(bridge, fs.HeroRaw);

            if (!IsEvacuationOwnerValidLocked(fs))
            {
                CancelStaleEvacuationOnHeroMismatchLocked(fs, "TickReturningOut");
                return;
            }

            // R19-P1-04: Pause return retries, settlement timer, and fallback escalation while hero is dead or liveness unknown without granting a replacement swap.
            if (!IsHeroConfirmedAlive(fs))
            {
                _lastStatusEvent = fs.HeroLivenessKnown
                    ? "角色已阵亡，暂停返回传送与重试计时，等待复活后继续"
                    : "暂时无法确认角色存活状态，暂停返回传送等待恢复";
                PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            _returnStageElapsedSec += Math.Clamp(fs.DtSec, 0f, 0.25f);
            RestoreOwnedAssistsIfLivingHero(fs, bridge);

            if (_teleportDispatchedThisTick)
                return;

            if (_returnTeleportIssued && _returnFallbackIssued && fs.IsTeleporting)
                _fallbackTeleportSeenActive = true;

            // R13-P1-02, R14-P1-01 & R19-P1-01: Check active native teleport BEFORE failed-dispatch retries or fallback escalation —
            // NEVER issue competing teleports or consume retry attempts while fs.IsTeleporting is true, and measure timeout via preserved _returnStageElapsedSec!
            if (fs.IsTeleporting)
            {
                if (_returnStageElapsedSec > 10.0f)
                {
                    _sink.LogWarn("[coord] return teleport remained active beyond 10s; entering recoverable manual Suspended while preserving saved origin (no competing dispatch).");
                    EnterManualSuspendedLocked(fs, "返回传送超时未结算，已挂起并保留返回坐标；传送结束后可重试退出");
                    PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                }
                return;
            }

            if (!_returnTeleportIssued)
            {
                if (_returnFallbackIssued && _returnIssueAttempts >= 5)
                {
                    _sink.LogError("[coord] Sacrament fallback failed 5 attempts; entering recoverable Suspended state while preserving saved origin.");
                    EnterManualSuspendedLocked(fs, "紧急返回连续失败，请手动使用低语传送或重试退出");
                    PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                    return;
                }
                IssueReturnTeleportLocked(fs, bridge);
                PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            if (!_returnFallbackIssued && _savedOrigin.Valid)
            {
                double dx = fs.HeroX - _savedOrigin.X;
                double dy = fs.HeroY - _savedOrigin.Y;
                double dz = fs.HeroZ - _savedOrigin.Z;
                // R12-P1-03B: NEVER confirm arrival at origin while fs.IsTeleporting remains true!
                bool arrivedAtOrigin = !fs.IsTeleporting &&
                    fs.ScopeValid && fs.HasValidHeroTransform &&
                    dx * dx + dz * dz <= 16.0 * 16.0 && Math.Abs(dy) <= 12.0;

                if (!arrivedAtOrigin)
                {
                    if (_returnStageElapsedSec <= 10.0f)
                        return;

                    _sink.LogWarn("[coord] ReturningOut timed out reaching saved origin; escalating to Sacrament fallback.");
                    _returnFallbackIssued = true;
                    _returnIssueAttempts = 0;
                    _stateElapsedSec = 0f;
                    _returnStageElapsedSec = 0f;
                    _returnTeleportIssued = false;
                    CaptureFallbackStartLocked(fs);
                    IssueReturnTeleportLocked(fs, bridge);
                    PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                    return;
                }
            }
            else if (_returnFallbackIssued)
            {
                // R3-P1-05, R4-P1-04, R5-P1-02, R6-P1-03, R10-P1-03, R11-P1-02 & R12-P1-03B: Require SETTLED (!IsTeleporting) + affirmative departure!
                bool settled = !fs.IsTeleporting;
                EvaluateConfirmedDepartureLocked(fs, 65f, 0f, useHubOffset: false, out bool departedRoom, out bool scopeChanged);
                bool completedTp = _fallbackTeleportSeenActive && settled;
                bool completedCrossScopeTp = completedTp && scopeChanged;
                bool preArrivalFallbackOk = !_hostArrivalConfirmed && EvaluatePreArrivalSafeExitLocked(fs);

                if (settled && (departedRoom || completedCrossScopeTp || preArrivalFallbackOk))
                {
                    // Confirmed settled exit from TestRoom.
                }
                else if (completedTp || _returnStageElapsedSec > 10.0f)
                {
                    _sink.LogError("[coord] Sacrament fallback did not confirm settled departure from TestRoom; entering manual Suspended while retaining saved origin.");
                    EnterManualSuspendedLocked(fs, "回退圣礼城未确认离开测试场地，请重试或手动传送");
                    PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                    return;
                }
                else
                {
                    return;
                }
            }

            if (Ownership.TotalCount > 0)
            {
                // Hero already confirmed returned/departed; latch _returnCompletedNoTeleport so even CleanupPending -> Suspended never re-teleports!
                SetReturnCompletedLocked(true);
                Volatile.Write(ref _emergencyExitLatched, 0);
                _returnTransactionActive = false;
                _returnStageElapsedSec = 0f;
                _awaitingRespawnTransactionActive = false;
                _returnAfterCleanup = false;
                _hostArrivalConfirmed = false;
                _suspendEnteredScopeRaw = 0UL;
                _suspendEnteredPosValid = false;
                _suspendEnteredX = _suspendEnteredZ = 0f;
                _fallbackBaselineCaptured = false;
                _fallbackStartScopeRaw = 0UL;
                _fallbackStartPosValid = false;
                _fallbackStartX = _fallbackStartZ = 0f;
                _anchorInitialized = false;
                _anchorX = _anchorY = _anchorZ = 0f;
                _arrivalRefInitialized = false;
                _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
                _arrivalScopeRaw = 0UL;
                ClearSavedOriginLocked();
                _expectedScopeRaw = 0UL;
                _lifecycle = RoomLifecycleState.CleanupPending;
                _lastStatusEvent = "已返回，继续回收剩余实体…";
                PublishSnapshot("", 0f, 0f, fs.IsGrounded, -1f, 0f, "");
                return;
            }

            Volatile.Write(ref _emergencyExitLatched, 0);
            _returnTransactionActive = false;
            _returnStageElapsedSec = 0f;
            _awaitingRespawnTransactionActive = false;
            _presentationRetiredForCurrentGen = true;
            SetReturnCompletedLocked(false);
            _deferredOrphanControllerRaws.Clear();
            _suspendAwaitingManualExit = false;
            _presentationHealthy = false;
            _hostArrivalConfirmed = false;
            _suspendEnteredScopeRaw = 0UL;
            _suspendEnteredPosValid = false;
            _suspendEnteredX = _suspendEnteredZ = 0f;
            _fallbackBaselineCaptured = false;
            _fallbackStartScopeRaw = 0UL;
            _fallbackStartPosValid = false;
            _fallbackStartX = _fallbackStartZ = 0f;
            _anchorInitialized = false;
            _anchorX = _anchorY = _anchorZ = 0f;
            _arrivalRefInitialized = false;
            _arrivalRefX = _arrivalRefY = _arrivalRefZ = 0f;
            _arrivalScopeRaw = 0UL;
            _lifecycle = RoomLifecycleState.Idle;
            _activePlan = null;
            ClearSavedOriginLocked();
            _expectedScopeRaw = 0UL;
            _anchorNavValid = false;
            _dockNavValid = false;
            _pendingViewGen = 0;
            _lastStatusEvent = "已安全退出动作测试房";
            PublishSnapshot("", 0f, 0f, false, -1f, 0f, "");
        }

        private void SyncAssistsLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            if (!fs.HeroExists || !IsHeroConfirmedAlive(fs) || fs.IsTeleporting) return;

            AssistTracker.EnsureHeroEntity(fs.HeroRaw);
            ReconcileOwnedAssistsLocked(fs, bridge, releaseActiveHeroToo: false);

            bool needGod = AssistTracker.GodModeRequested;
            bool relGod = !needGod && AssistTracker.OwnsGodFor(fs.HeroRaw);
            bool needFs = AssistTracker.InfiniteFocusStaminaRequested;
            bool relFs = !needFs && AssistTracker.OwnsFocusOrStaminaFor(fs.HeroRaw);
            if (!needGod && !relGod && !needFs && !relFs)
                return;

            if (!bridge.ReadAssistFlags(fs.HeroRaw, out int curDmg, out int curHp, out int curFocus, out int curStam, out AssistFieldMask present))
                return;

            AssistTracker.TryGetEntityRecord(fs.HeroRaw, out EntityAssistRecord rec);
            int? wDmg = null, wHp = null, wFocus = null, wStam = null;
            AssistFieldMask alreadyRestored = AssistFieldMask.None;

            if (needGod)
            {
                if ((present & AssistFieldMask.IgnoreDamage) != 0 && curDmg == 0) wDmg = 1;
                if ((present & AssistFieldMask.HealthInfinite) != 0 && curHp == 0) wHp = 1;
            }
            else if (relGod && rec != null)
            {
                if (rec.OrigIgnoreDamage.HasValue && (present & AssistFieldMask.IgnoreDamage) != 0)
                {
                    if (curDmg == rec.OrigIgnoreDamage.Value) alreadyRestored |= AssistFieldMask.IgnoreDamage;
                    else wDmg = rec.OrigIgnoreDamage.Value;
                }
                if (rec.OrigHealthInfinite.HasValue && (present & AssistFieldMask.HealthInfinite) != 0)
                {
                    if (curHp == rec.OrigHealthInfinite.Value) alreadyRestored |= AssistFieldMask.HealthInfinite;
                    else wHp = rec.OrigHealthInfinite.Value;
                }
            }

            if (needFs)
            {
                if ((present & AssistFieldMask.FocusInfinite) != 0 && curFocus == 0) wFocus = 1;
                if ((present & AssistFieldMask.StaminaInfinite) != 0 && curStam == 0) wStam = 1;
            }
            else if (relFs && rec != null)
            {
                if (rec.OrigFocusInfinite.HasValue && (present & AssistFieldMask.FocusInfinite) != 0)
                {
                    if (curFocus == rec.OrigFocusInfinite.Value) alreadyRestored |= AssistFieldMask.FocusInfinite;
                    else wFocus = rec.OrigFocusInfinite.Value;
                }
                if (rec.OrigStaminaInfinite.HasValue && (present & AssistFieldMask.StaminaInfinite) != 0)
                {
                    if (curStam == rec.OrigStaminaInfinite.Value) alreadyRestored |= AssistFieldMask.StaminaInfinite;
                    else wStam = rec.OrigStaminaInfinite.Value;
                }
            }

            AssistFieldMask written = AssistFieldMask.None;
            try
            {
                if (wDmg.HasValue || wHp.HasValue || wFocus.HasValue || wStam.HasValue)
                    bridge.WriteAssistFlagsTransactional(fs.HeroRaw, wDmg, wHp, wFocus, wStam, ref written);
            }
            finally
            {
                // R4-P1-06 & R5-P1-05: Record baseline IMMEDIATELY for every partial write even if a subsequent native field throws!
                if (needGod)
                {
                    if (wDmg.HasValue && (written & AssistFieldMask.IgnoreDamage) != 0)
                    {
                        AssistTracker.RecordBaselineAndAcquire(fs.HeroRaw, AssistFieldMask.IgnoreDamage, curDmg);
                        Ownership.ProtectHeroIdentity(fs.HeroRaw);
                    }
                    if (wHp.HasValue && (written & AssistFieldMask.HealthInfinite) != 0)
                    {
                        AssistTracker.RecordBaselineAndAcquire(fs.HeroRaw, AssistFieldMask.HealthInfinite, curHp);
                        Ownership.ProtectHeroIdentity(fs.HeroRaw);
                    }
                }
                if (needFs)
                {
                    if (wFocus.HasValue && (written & AssistFieldMask.FocusInfinite) != 0)
                    {
                        AssistTracker.RecordBaselineAndAcquire(fs.HeroRaw, AssistFieldMask.FocusInfinite, curFocus);
                        Ownership.ProtectHeroIdentity(fs.HeroRaw);
                    }
                    if (wStam.HasValue && (written & AssistFieldMask.StaminaInfinite) != 0)
                    {
                        AssistTracker.RecordBaselineAndAcquire(fs.HeroRaw, AssistFieldMask.StaminaInfinite, curStam);
                        Ownership.ProtectHeroIdentity(fs.HeroRaw);
                    }
                }

                AssistFieldMask releaseMask = AssistFieldMask.None;
                if (relGod) releaseMask |= (alreadyRestored | written) & AssistFieldMask.GodMask;
                if (relFs) releaseMask |= (alreadyRestored | written) & AssistFieldMask.FocusStaminaMask;
                if (releaseMask != AssistFieldMask.None)
                    AssistTracker.ReleaseField(fs.HeroRaw, releaseMask);
            }
        }

        private void RestoreOwnedAssistsIfLivingHero(in NativeFrameState fs, ITestRoomNativeBridge bridge)
        {
            AssistTracker.DisableRequestsKeepOwnership();
            ReconcileOwnedAssistsLocked(fs, bridge, releaseActiveHeroToo: true);
        }

        // R4-P1-06, R5-P1-05 & R10-P1-01: Per-entity, per-field exception-safe restoration reconciler;
        // native faults stay contained so unresolved fields remain retryable WITHOUT starving EmergencyExit / ReturnTeleport!
        private void ReconcileOwnedAssistsLocked(in NativeFrameState fs, ITestRoomNativeBridge bridge, bool releaseActiveHeroToo)
        {
            List<ulong> ownedEntities = AssistTracker.GetOwnedEntityRaws();
            for (int i = 0; i < ownedEntities.Count; i++)
            {
                ulong entRaw = ownedEntities[i];
                if (entRaw == 0UL)
                {
                    AssistTracker.RemoveEntity(entRaw);
                    continue;
                }

                try
                {
                    if (!bridge.EntityExists(entRaw))
                    {
                        AssistTracker.RemoveEntity(entRaw);
                        InvalidateConfirmedAbsentActiveOriginLocked(entRaw);
                        continue;
                    }

                    if (entRaw == fs.HeroRaw && !releaseActiveHeroToo)
                        continue;

                    if (entRaw == fs.HeroRaw && (!fs.HeroExists || !IsHeroConfirmedAlive(fs)))
                        continue;

                    if (!AssistTracker.TryGetEntityRecord(entRaw, out EntityAssistRecord rec) || rec.IsEmpty)
                    {
                        AssistTracker.RemoveEntity(entRaw);
                        continue;
                    }

                    if (!bridge.ReadAssistFlags(entRaw, out int curDmg, out int curHp, out int curFocus, out int curStam, out AssistFieldMask present))
                        continue;

                    AssistFieldMask confirmedClean = AssistFieldMask.None;
                    int? wDmg = null, wHp = null, wFocus = null, wStam = null;

                    if (rec.OrigIgnoreDamage.HasValue && (present & AssistFieldMask.IgnoreDamage) != 0)
                    {
                        if (curDmg == rec.OrigIgnoreDamage.Value) confirmedClean |= AssistFieldMask.IgnoreDamage;
                        else wDmg = rec.OrigIgnoreDamage.Value;
                    }
                    if (rec.OrigHealthInfinite.HasValue && (present & AssistFieldMask.HealthInfinite) != 0)
                    {
                        if (curHp == rec.OrigHealthInfinite.Value) confirmedClean |= AssistFieldMask.HealthInfinite;
                        else wHp = rec.OrigHealthInfinite.Value;
                    }
                    if (rec.OrigFocusInfinite.HasValue && (present & AssistFieldMask.FocusInfinite) != 0)
                    {
                        if (curFocus == rec.OrigFocusInfinite.Value) confirmedClean |= AssistFieldMask.FocusInfinite;
                        else wFocus = rec.OrigFocusInfinite.Value;
                    }
                    if (rec.OrigStaminaInfinite.HasValue && (present & AssistFieldMask.StaminaInfinite) != 0)
                    {
                        if (curStam == rec.OrigStaminaInfinite.Value) confirmedClean |= AssistFieldMask.StaminaInfinite;
                        else wStam = rec.OrigStaminaInfinite.Value;
                    }

                    AssistFieldMask written = AssistFieldMask.None;
                    try
                    {
                        if (wDmg.HasValue || wHp.HasValue || wFocus.HasValue || wStam.HasValue)
                            bridge.WriteAssistFlagsTransactional(entRaw, wDmg, wHp, wFocus, wStam, ref written);
                    }
                    finally
                    {
                        AssistFieldMask cleared = confirmedClean | written;
                        if (cleared != AssistFieldMask.None)
                            AssistTracker.ReleaseField(entRaw, cleared);
                    }
                }
                catch (Exception e)
                {
                    if (++_assistReconcileErrorLogCount <= 12)
                        _sink.LogWarn("[coord] assist restoration fault contained for entity=" + entRaw + ": " + e.GetType().Name + ": " + e.Message);
                }
            }
        }

        private void PublishSnapshot(
            string zoneName,
            float elevMeters,
            float slopeDeg,
            bool isGrounded,
            float nearestHoriz,
            float nearestVert,
            string nearestPlateLabel,
            RoomRenderUpdateSnapshot renderUpdate = null)
        {
            var preset = TestRoomCatalog.GetPresetByIndex(_selectedPresetIndex);
            var counts = Ownership.GetCounts();
            float slowMoTarget = (_config.EnableExperimentalSlowMo && _lifecycle == RoomLifecycleState.Active)
                ? TestRoomPolicy.SlowMoPresets[Math.Clamp(_slowMoPresetIndex, 0, TestRoomPolicy.SlowMoPresets.Length - 1)]
                : 1.0f;

            var hud = new RoomHudSnapshot
            {
                SessionGeneration = Volatile.Read(ref _sessionGeneration),
                RoomGeneration = Volatile.Read(ref _roomGeneration),
                Lifecycle = _lifecycle,
                HostId = _activeHost.Id ?? _config.HostChunkId,
                HostDisplayName = _activeHost.DisplayName ?? "",
                ZoneName = string.IsNullOrEmpty(zoneName) ? "控制台" : zoneName,
                PresetName = preset.DisplayName,
                WaveModeName = TestRoomPolicy.FormatWaveModeName(WaveScheduler.Mode),
                WaveQuietRemainingSec = WaveScheduler.QuietLockoutRemainingSec,
                ElevatorPhase = ElevatorMachine.Phase,
                ElevatorHeight01 = ElevatorMachine.NormalizedHeight01,
                ActiveSpawns = _livingNpcs.Count,
                CorpseSpawns = counts.CorpsePawns,
                PendingCleanupCount = counts.PendingCleanup,
                MaxSpawns = _config.MaxActiveSpawns,
                GodMode = AssistTracker.GodModeRequested && AssistTracker.OwnsGod,
                InfiniteFocusStamina = AssistTracker.InfiniteFocusStaminaRequested && AssistTracker.OwnsFocusOrStamina,
                SlowMoScale = slowMoTarget,
                SlowMoEnabled = _config.EnableExperimentalSlowMo,
                EmergencyExitEnabled = _config.EmergencyExitEnabled,
                AnchorNavValidated = _anchorNavValid,
                DockNavValidated = _dockNavValid,
                HasScope = _expectedScopeRaw != 0UL,
                SurvivalModeDetected = _runtimeSurvivalDetected,
                ElevationMeters = elevMeters,
                SlopeDeg = slopeDeg,
                IsGrounded = isGrounded,
                NearestEnemyHorizMeters = nearestHoriz,
                NearestEnemyVertDelta = nearestVert,
                NearestPlateLabel = nearestPlateLabel ?? "",
                LayoutScale = _activePlan != null ? _activePlan.LayoutScale : 1.0f,
                CorridorWidthMeters = _activePlan != null ? _activePlan.CorridorClearWidthMeters : 2.0f,
                StealthWallWidthMeters = _activePlan != null ? _activePlan.StealthWallWidthMeters : 6.5f,
                LastEvent = _lastStatusEvent,
            };

            _latestHud = hud;
            _sink.PublishRenderAndHud(renderUpdate, hud);
        }
    }
}
