using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Optional, default-off excavation runtime for Dual-Group Challenge Encounters:
    //   - Group A: bandit_axe_a + bandit_spear_a (dual-shield pair)
    //   - Group B: bandit_bow + humanoid_katana_a (ranged + melee pair)
    // When Disabled (default), installs zero detours and keeps the baseline unchanged.
    public static class DualGroupChallengeRuntime
    {
        internal const string OwnerId = "NRFW.CrucibleUnlock.DualGroupChallenge";

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private enum SimRequestKind
        {
            MarkSoloPass = 1,
            StartGroup = 2,
            RetryGroup = 3,
            SafeExit = 4,
            StartOrRetryGroup = 5,
        }

        private readonly struct SimRequest
        {
            public SimRequestKind Kind { get; }
            public DualGroupId Group { get; }
            public string Key { get; }
            public long ExpectedGeneration { get; }

            public SimRequest(SimRequestKind kind, DualGroupId group, string key, long expectedGeneration)
            {
                Kind = kind;
                Group = group;
                Key = key ?? "";
                ExpectedGeneration = expectedGeneration;
            }
        }

        private static PatchOwner _harmony;
        private static DualGroupChallengeConfig _config = new DualGroupChallengeConfig();
        private static DualGroupChallengeStateMachine _machine = new DualGroupChallengeStateMachine(_config);
        private static volatile bool _enabled;
        private static long _heroRaw;
        private static IntPtr _lastGamePtr;
        private static IntPtr _lastStoragePtr;
        private static long _sessionGeneration;
        private static long _startupCommandConsumedGeneration;
        private static int _transformCompIndex = -1;
        private static readonly DualGroupChordEdgeDetector GroupAEdge = new DualGroupChordEdgeDetector();
        private static readonly DualGroupChordEdgeDetector GroupBEdge = new DualGroupChordEdgeDetector();
        private static readonly DualGroupChordEdgeDetector ExitEdge = new DualGroupChordEdgeDetector();
        private static readonly ConcurrentQueue<SimRequest> PendingRequests = new ConcurrentQueue<SimRequest>();
        private static readonly Dictionary<IntPtr, NpcHumanoidEnemyData> OwnedPrivateNpcs =
            new Dictionary<IntPtr, NpcHumanoidEnemyData>();
        private static readonly HashSet<IntPtr> VerifiedStorages = new HashSet<IntPtr>();
        private static readonly HashSet<IntPtr> FailedPreflightStorages = new HashSet<IntPtr>();
        private static readonly List<ulong> LiveMainEntities = new List<ulong>();
        private static readonly List<ulong> LiveDerivativeEntities = new List<ulong>();

        public static bool Enabled => _enabled;
        public static DualGroupChallengeConfig Config => _config;
        public static DualGroupChallengeState CurrentState => _machine.State;

        internal static void Configure(DualGroupChallengeConfig config)
        {
            _config = (config ?? new DualGroupChallengeConfig()).Clone();
            _machine = new DualGroupChallengeStateMachine(_config);
        }

        internal static void Install(DualGroupChallengeConfig config = null)
        {
            if (config != null) Configure(config);

            if (!DualGroupChallengePolicy.ShouldInstallRuntime(_config))
            {
                _enabled = false;
                TrialRepairLog.Write("[dual-challenge] disabled by default; baseline unchanged");
                return;
            }

            if (_harmony != null)
                throw new InvalidOperationException("Dual-group challenge runtime is already installed.");

            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(DualGroupChallengeRuntime), postfix: nameof(AfterInit));
                TrialRepairLog.Patch(owner, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) }, typeof(DualGroupChallengeRuntime), postfix: nameof(AfterEndOfFrame));
                TrialRepairLog.Patch(owner, typeof(ActionData), "SpawnMinion",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(SpawnMinionEvent) },
                    typeof(DualGroupChallengeRuntime), prefix: nameof(BeforeActionSpawnMinion));
                TrialRepairLog.Patch(owner, typeof(SpawningAPI), "SpawnMinion",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AssetRefNpcData), typeof(bool) },
                    typeof(DualGroupChallengeRuntime), postfix: nameof(AfterSpawningApiSpawnMinion),
                    returnType: typeof(EntityRef));

                _harmony = owner;
                _enabled = true;
                TrialRepairLog.Write("[dual-challenge] installed optional dual-group challenge runtime; enabled=true; requireSoloPasses=" +
                    _config.RequireSoloPasses + "; hotkeys=" + (_config.EnableHotkeys ? DualGroupChallengePolicy.HotkeyChordLabel : "off") +
                    "; extraRewards=" + DualGroupChallengePolicy.MaxExtraRewards);
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        internal static void TickMainThread()
        {
            if (!_enabled || !_config.Enabled) return;
            UpdateLocalHero();
            if (_config.EnableHotkeys)
                PollHotkeyChords();
        }

        internal static void UpdateLocalHero()
        {
            if (!_enabled || !_config.Enabled) return;
            try
            {
                ViewFrame view = ViewFrame.Active;
                ulong raw = 0UL;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[dual-challenge] hero-capture error: " + e.GetType().Name + ": " + e.Message);
            }
        }

        public static void RequestSoloPass(string key)
        {
            if (!_enabled || !_config.Enabled || string.IsNullOrWhiteSpace(key)) return;
            PendingRequests.Enqueue(new SimRequest(SimRequestKind.MarkSoloPass, DualGroupId.None, key.Trim(), Interlocked.Read(ref _sessionGeneration)));
        }

        public static void RequestStartGroup(DualGroupId group)
        {
            if (!_enabled || !_config.Enabled) return;
            PendingRequests.Enqueue(new SimRequest(SimRequestKind.StartGroup, group, "", Interlocked.Read(ref _sessionGeneration)));
        }

        public static void RequestRetryGroup(DualGroupId group)
        {
            if (!_enabled || !_config.Enabled) return;
            PendingRequests.Enqueue(new SimRequest(SimRequestKind.RetryGroup, group, "", Interlocked.Read(ref _sessionGeneration)));
        }

        public static void RequestSafeExit()
        {
            if (!_enabled || !_config.Enabled) return;
            PendingRequests.Enqueue(new SimRequest(SimRequestKind.SafeExit, DualGroupId.None, "", Interlocked.Read(ref _sessionGeneration)));
        }

        public static string GetStatusSummary()
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"state={_machine.State}; activeGroup={_machine.ActiveGroup}; preflight={_machine.PreflightReady}; " +
                $"groupACleared={_machine.GroupACleared}; groupBCleared={_machine.GroupBCleared}; " +
                $"trackedMain={_machine.TrackedMainCount}; trackedDerivatives={_machine.TrackedDerivativeCount}");
        }

        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            while (PendingRequests.TryDequeue(out _)) { }
            LiveMainEntities.Clear();
            LiveDerivativeEntities.Clear();
            OwnedPrivateNpcs.Clear();
            VerifiedStorages.Clear();
            FailedPreflightStorages.Clear();
            _lastGamePtr = IntPtr.Zero;
            _lastStoragePtr = IntPtr.Zero;
            _startupCommandConsumedGeneration = 0L;
            _machine.SafeExit("shutdown");
        }

        private static void PollHotkeyChords()
        {
            try
            {
                bool focused = IsCurrentProcessForegroundWindow();
                bool ctrl = (GetAsyncKeyState(DualGroupChallengePolicy.VkControl) & 0x8000) != 0;
                bool shift = (GetAsyncKeyState(DualGroupChallengePolicy.VkShift) & 0x8000) != 0;
                bool alt = (GetAsyncKeyState(DualGroupChallengePolicy.VkAlt) & 0x8000) != 0;
                bool mods = ctrl && shift && !alt;
                long now = Environment.TickCount64;

                bool aDown = mods && (GetAsyncKeyState(DualGroupChallengePolicy.VkGroupAChord) & 0x8000) != 0;
                bool bDown = mods && (GetAsyncKeyState(DualGroupChallengePolicy.VkGroupBChord) & 0x8000) != 0;
                bool exitDown = mods && (GetAsyncKeyState(DualGroupChallengePolicy.VkExitChord) & 0x8000) != 0;

                if (GroupAEdge.Update(aDown, focused, now))
                {
                    PendingRequests.Enqueue(new SimRequest(SimRequestKind.StartOrRetryGroup, DualGroupId.GroupA, "", Interlocked.Read(ref _sessionGeneration)));
                    TrialRepairLog.Write("[dual-challenge] hotkey requested Group A start/retry (" + GetStatusSummary() + ")");
                }
                if (GroupBEdge.Update(bDown, focused, now))
                {
                    PendingRequests.Enqueue(new SimRequest(SimRequestKind.StartOrRetryGroup, DualGroupId.GroupB, "", Interlocked.Read(ref _sessionGeneration)));
                    TrialRepairLog.Write("[dual-challenge] hotkey requested Group B start/retry (" + GetStatusSummary() + ")");
                }
                if (ExitEdge.Update(exitDown, focused, now))
                {
                    RequestSafeExit();
                    TrialRepairLog.Write("[dual-challenge] hotkey requested safe exit");
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[dual-challenge] hotkey poll error: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool IsCurrentProcessForegroundWindow()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            return pid == (uint)Process.GetCurrentProcess().Id;
        }

        // OnInit runs while ExcavationMode is still 'pending' during initial world load.
        // Clear old storage caches here and defer FrameWriteGate-protected preflight &
        // private NPC registration to the first verified confirmed-ready EndOfFrame tick.
        private static void AfterInit(Frame __0)
        {
            if (!_enabled || !_config.Enabled || __0 == null) return;
            try
            {
                VerifiedStorages.Clear();
                FailedPreflightStorages.Clear();
                OwnedPrivateNpcs.Clear();
                LiveMainEntities.Clear();
                LiveDerivativeEntities.Clear();
                TrialRepairLog.Write("[dual-challenge] OnInit reset complete; awaiting confirmed ready offline frame");
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[dual-challenge] OnInit reset error: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || !_config.Enabled || __0 == null) return;
            try
            {
                if (!Nrfw.FrameWriteGate.Allows(__0) || !__0.IsVerified || __0.PlayerConnectedCount > 1)
                    return;

                RotateSessionIfChanged(__0);
                EnsureReadyForCurrentStorage(__0);
                SyncExternalSoloPasses();
                EnqueueStartupCommandOnce();
                MonitorActiveEncounter(__0);

                if (PendingRequests.TryDequeue(out SimRequest req))
                {
                    long curGen = Interlocked.Read(ref _sessionGeneration);
                    if (!DualGroupChallengePolicy.IsRequestGenerationValid(req.ExpectedGeneration, curGen))
                    {
                        TrialRepairLog.Write("[dual-challenge] discarded stale request (" + req.Kind + ") expectedGen=" + req.ExpectedGeneration + " curGen=" + curGen);
                        return;
                    }
                    ConsumeRequest(__0, req, curGen);
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[dual-challenge] FRAME ERROR: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void EnsureReadyForCurrentStorage(Frame frame)
        {
            IntPtr storagePtr = frame.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
            if (storagePtr == IntPtr.Zero || VerifiedStorages.Contains(storagePtr) || FailedPreflightStorages.Contains(storagePtr))
                return;

            if (!RunPreflight(frame, out string failReason))
            {
                FailedPreflightStorages.Add(storagePtr);
                _machine.SetPreflightResult(false, failReason);
                TrialRepairLog.Write("[dual-challenge] PREFLIGHT FAILED: " + failReason);
                return;
            }

            EnsurePrivateNoLootNpcs(frame);
            VerifiedStorages.Add(storagePtr);
            _machine.SetPreflightResult(true);
            TrialRepairLog.Write("[dual-challenge] READY (confirmed offline frame; 4 members preflighted, private no-loot/no-world-spawn NPCs registered)");
        }

        private static void EnqueueStartupCommandOnce()
        {
            if (!_machine.PreflightReady || string.IsNullOrWhiteSpace(_config.StartupCommand)) return;
            long curGen = Interlocked.Read(ref _sessionGeneration);
            if (_startupCommandConsumedGeneration == curGen) return;
            _startupCommandConsumedGeneration = curGen;

            switch (DualGroupChallengePolicy.ParseCommand(_config.StartupCommand))
            {
                case DualGroupChallengeCommandKind.StartOrRetryGroupA:
                    PendingRequests.Enqueue(new SimRequest(SimRequestKind.StartOrRetryGroup, DualGroupId.GroupA, "", curGen));
                    break;
                case DualGroupChallengeCommandKind.StartOrRetryGroupB:
                    PendingRequests.Enqueue(new SimRequest(SimRequestKind.StartOrRetryGroup, DualGroupId.GroupB, "", curGen));
                    break;
                case DualGroupChallengeCommandKind.SafeExit:
                    PendingRequests.Enqueue(new SimRequest(SimRequestKind.SafeExit, DualGroupId.None, "", curGen));
                    break;
            }
        }

        private static bool BeforeActionSpawnMinion(Frame __0, EntityRef __1, SpawnMinionEvent __2)
        {
            if (!_enabled || !_config.Enabled || __0 == null || __2 == null) return true;
            try
            {
                long minionGuid = __2.MinionToSpawn.Id.Value;
                long actionGuid = __2.ActionToPlayOnSpawn.Id.Value;
                if (DualGroupChallengePolicy.IsKnownStrippedGuid(minionGuid) ||
                    (actionGuid != 0L && DualGroupChallengePolicy.IsKnownStrippedGuid(actionGuid)))
                {
                    TrialRepairLog.Write("[dual-challenge-guard] blocked stripped SpawnMinion target minion=" + minionGuid +
                        " action=" + actionGuid);
                    return false;
                }

                if (_machine.IsTrackedEntity(__1.Raw))
                {
                    if (minionGuid == 0L || FindAssetSafe(__0, minionGuid)?.TryCast<NpcData>() == null)
                    {
                        TrialRepairLog.Write("[dual-challenge-guard] blocked unresolvable SpawnMinion for tracked entity=" +
                            __1.Raw + " minion=" + minionGuid);
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[dual-challenge-guard] SpawnMinion guard error: " + e.GetType().Name + ": " + e.Message);
            }
            return true;
        }

        private static void AfterSpawningApiSpawnMinion(Frame __0, EntityRef __1, ref EntityRef __result)
        {
            if (!_enabled || !_config.Enabled || __0 == null || !__result.IsValid) return;
            try
            {
                if (!Nrfw.FrameWriteGate.Allows(__0) || !__0.IsVerified) return;
                if (_machine.IsTrackedEntity(__1.Raw))
                {
                    if (_machine.RegisterDerivativeEntity(__1.Raw, __result.Raw))
                    {
                        if (!LiveDerivativeEntities.Contains(__result.Raw))
                            LiveDerivativeEntities.Add(__result.Raw);
                        TrialRepairLog.Write("[dual-challenge] tracked derivative=" + __result.Raw + " parent=" + __1.Raw);
                    }
                }
            }
            catch (Exception e)
            {
                TrialRepairLog.Write("[dual-challenge] derivative tracking error: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void RotateSessionIfChanged(Frame frame)
        {
            IntPtr gamePtr = frame.Game?.Pointer ?? IntPtr.Zero;
            IntPtr storagePtr = frame.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
            if (gamePtr != _lastGamePtr || storagePtr != _lastStoragePtr)
            {
                _lastGamePtr = gamePtr;
                _lastStoragePtr = storagePtr;
                long nextGen = Interlocked.Increment(ref _sessionGeneration);
                // World/session changed: release all prior pointers & entity refs without touching old frames.
                LiveMainEntities.Clear();
                LiveDerivativeEntities.Clear();
                OwnedPrivateNpcs.Clear();
                VerifiedStorages.Clear();
                FailedPreflightStorages.Clear();
                while (PendingRequests.TryDequeue(out _)) { }
                _machine.OnSessionChanged(nextGen);
                TrialRepairLog.Write("[dual-challenge] session rotated gen=" + nextGen + "; cleared prior tracking & progress");
            }
        }

        private static void SyncExternalSoloPasses()
        {
            if (AppDomain.CurrentDomain.GetData(DualGroupChallengePolicy.SharedCandidateStateKey)
                is IReadOnlyDictionary<string, string> snapshot)
            {
                int added = _machine.SyncExternalCandidateSnapshot(snapshot);
                if (added > 0)
                    TrialRepairLog.Write("[dual-challenge] synced external solo passes count=" + added + "; state=" + _machine.State);
            }
        }

        private static DualGroupSessionGate BuildCurrentGate(Frame frame, long sessionToken)
        {
            bool confirmed = Nrfw.FrameWriteGate.Allows(frame);
            return new DualGroupSessionGate(confirmed, frame.IsVerified, frame.PlayerConnectedCount, sessionToken);
        }

        private static void ConsumeRequest(Frame frame, SimRequest req, long sessionToken)
        {
            DualGroupSessionGate gate = BuildCurrentGate(frame, sessionToken);
            switch (req.Kind)
            {
                case SimRequestKind.MarkSoloPass:
                    if (_machine.MarkSoloPassed(req.Key))
                        TrialRepairLog.Write("[dual-challenge] solo pass recorded key=" + req.Key + "; state=" + _machine.State);
                    break;

                case SimRequestKind.StartGroup:
                    if (!_machine.TryStartGroup(req.Group, gate, out string startReason))
                    {
                        TrialRepairLog.Write("[dual-challenge] start rejected group=" + req.Group + " reason=" + startReason);
                        return;
                    }
                    SpawnGroupEncounter(frame, req.Group);
                    break;

                case SimRequestKind.RetryGroup:
                    if (!_machine.TryRetryGroup(req.Group, gate, out DualGroupCleanupPlan retryPlan, out string retryReason))
                    {
                        TrialRepairLog.Write("[dual-challenge] retry rejected group=" + req.Group + " reason=" + retryReason);
                        return;
                    }
                    ExecuteCleanupPlan(frame, retryPlan);
                    SpawnGroupEncounter(frame, req.Group);
                    break;

                case SimRequestKind.StartOrRetryGroup:
                    bool alreadyCleared = (req.Group == DualGroupId.GroupA && _machine.GroupACleared) ||
                                          (req.Group == DualGroupId.GroupB && _machine.GroupBCleared) ||
                                          _machine.State == DualGroupChallengeState.Active;
                    if (alreadyCleared)
                    {
                        if (!_machine.TryRetryGroup(req.Group, gate, out DualGroupCleanupPlan rPlan, out string rErr))
                        {
                            TrialRepairLog.Write("[dual-challenge] retry rejected group=" + req.Group + " reason=" + rErr);
                            return;
                        }
                        ExecuteCleanupPlan(frame, rPlan);
                    }
                    else
                    {
                        if (!_machine.TryStartGroup(req.Group, gate, out string sErr))
                        {
                            TrialRepairLog.Write("[dual-challenge] start rejected group=" + req.Group + " reason=" + sErr);
                            return;
                        }
                    }
                    SpawnGroupEncounter(frame, req.Group);
                    break;

                case SimRequestKind.SafeExit:
                    DualGroupCleanupPlan exitPlan = _machine.SafeExit("manual-safe-exit");
                    ExecuteCleanupPlan(frame, exitPlan);
                    TrialRepairLog.Write("[dual-challenge] safe exit complete; cleared=" + exitPlan.TotalCount);
                    break;
            }
        }

        private static unsafe void SpawnGroupEncounter(Frame frame, DualGroupId group)
        {
            EntityRef hero = ResolveLocalHero(frame);
            if (!hero.IsValid)
            {
                DualGroupCleanupPlan plan = _machine.SafeExit("hero-unavailable");
                ExecuteCleanupPlan(frame, plan);
                TrialRepairLog.Write("[dual-challenge] spawn aborted: local hero not bound");
                return;
            }

            TransformComponent* heroTransform = GetSimTransform(frame, hero);
            if (heroTransform == null)
            {
                DualGroupCleanupPlan plan = _machine.SafeExit("hero-transform-missing");
                ExecuteCleanupPlan(frame, plan);
                TrialRepairLog.Write("[dual-challenge] spawn aborted: hero TransformComponent missing");
                return;
            }

            EntityRef scopeEntity = StreamingAPI.FindScopeEntityForChunkContainingEntity(frame, hero);
            if (!scopeEntity.IsValid)
            {
                DualGroupCleanupPlan plan = _machine.SafeExit("chunk-scope-missing");
                ExecuteCleanupPlan(frame, plan);
                TrialRepairLog.Write("[dual-challenge] spawn aborted: chunk scope entity missing");
                return;
            }

            DualGroupMemberSpec[] members = DualGroupChallengePolicy.GetGroupMembers(group);
            FPVector3 heroPos = heroTransform->RawPosition;
            FPVector3 heroForward = heroTransform->Forward;
            FP facing = heroTransform->Rotation;

            double fx = heroForward.X.RawValue / 65536.0;
            double fz = heroForward.Z.RawValue / 65536.0;
            double len = Math.Sqrt(fx * fx + fz * fz);
            if (len < 1e-4) { fx = 0.0; fz = 1.0; }
            else { fx /= len; fz /= len; }
            double rx = -fz;
            double rz = fx;
            double forwardDist = Math.Clamp(_config.SpawnForwardDistanceMeters, 2.0f, 12.0f);
            double halfSpacing = Math.Clamp(_config.PairSpacingMeters, 1.0f, 6.0f) * 0.5;

            for (int i = 0; i < members.Length; ++i)
            {
                DualGroupMemberSpec spec = members[i];
                var npcAsset = frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = spec.PrivateNpcGuid })?.TryCast<NpcHumanoidEnemyData>();
                if (npcAsset == null || npcAsset.SpawnRate.RawValue != 0L)
                {
                    DualGroupCleanupPlan plan = _machine.SafeExit("private-npc-invalid:" + spec.Key);
                    ExecuteCleanupPlan(frame, plan);
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", "private-npc-missing-or-invalid"));
                    return;
                }

                double lateral = (i == 0 ? -halfSpacing : halfSpacing);
                double wx = heroPos.X.RawValue / 65536.0 + fx * forwardDist + rx * lateral;
                double wy = heroPos.Y.RawValue / 65536.0;
                double wz = heroPos.Z.RawValue / 65536.0 + fz * forwardDist + rz * lateral;

                FPVector3 desired = MakeFPVector3(wx, wy, wz);
                FPVector3 snapped = SpawningAPI.SnapPositionToGround(frame, desired);
                EntityRef spawned = SpawningAPI.SpawnEntity(
                    frame,
                    new AssetRefNpcData { Id = new AssetGuid { Value = spec.PrivateNpcGuid } },
                    snapped,
                    facing,
                    scopeEntity,
                    EnemyDifficulty.Normal);

                if (!spawned.IsValid || !frame.Exists(spawned))
                {
                    DualGroupCleanupPlan plan = _machine.SafeExit("spawn-failed:" + spec.Key);
                    ExecuteCleanupPlan(frame, plan);
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", "spawning-api-returned-invalid"));
                    return;
                }

                SpawningAPI.AddDespawnOnCulledComponent(frame, spawned);
                _machine.RegisterMainEntity(spawned.Raw);
                LiveMainEntities.Add(spawned.Raw);
                TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "SPAWNED", "entity=" + spawned.Raw + "; group=" + group));
            }
        }

        private static void MonitorActiveEncounter(Frame frame)
        {
            if (_machine.State != DualGroupChallengeState.Active) return;

            EntityRef hero = ResolveLocalHero(frame);
            if (!hero.IsValid || !frame.Exists(hero) || IsEntityDead(frame, hero))
            {
                DualGroupCleanupPlan exitPlan = _machine.SafeExit("hero-dead-or-missing");
                ExecuteCleanupPlan(frame, exitPlan);
                TrialRepairLog.Write("[dual-challenge] hero defeated/missing; cleaned up entities=" + exitPlan.TotalCount);
                return;
            }

            bool allEliminated = false;
            for (int i = 0; i < LiveMainEntities.Count; ++i)
            {
                var e = new EntityRef { Raw = LiveMainEntities[i] };
                if (!frame.Exists(e) || IsEntityDead(frame, e))
                    _machine.MarkEntityEliminated(e.Raw, out allEliminated);
            }
            for (int i = 0; i < LiveDerivativeEntities.Count; ++i)
            {
                var e = new EntityRef { Raw = LiveDerivativeEntities[i] };
                if (!frame.Exists(e) || IsEntityDead(frame, e))
                    _machine.MarkEntityEliminated(e.Raw, out allEliminated);
            }

            if (allEliminated)
            {
                DualGroupId clearedGroup = _machine.ActiveGroup;
                DualGroupSessionGate gate = BuildCurrentGate(frame, _machine.ActiveSessionToken);
                if (_machine.TryCompleteActive(gate, out DualGroupCleanupPlan cleanupPlan, out string reason))
                {
                    // Preserve native death presentation on already-dead entities; only retire tracking
                    // and destroy any lingering alive derivatives (already dead bodies naturally despawn).
                    DestroyAliveOnly(frame, cleanupPlan.DerivativeEntityRaws);
                    LiveMainEntities.Clear();
                    LiveDerivativeEntities.Clear();
                    TrialRepairLog.Write("[dual-challenge] CLEARED group=" + clearedGroup +
                        "; groupBUnlocked=" + _machine.GroupACleared +
                        "; extraRewards=" + DualGroupChallengePolicy.MaxExtraRewards +
                        "; retired=" + cleanupPlan.TotalCount);
                }
                else
                {
                    TrialRepairLog.Write("[dual-challenge] completion deferred: " + reason);
                }
            }
        }

        private static void DestroyAliveOnly(Frame frame, ulong[] entityRaws)
        {
            for (int i = 0; i < entityRaws.Length; ++i)
            {
                var e = new EntityRef { Raw = entityRaws[i] };
                if (e.IsValid && frame.Exists(e) && AiUtils.ExistsAlive(frame, e))
                    frame.Destroy(e);
            }
        }

        private static void ExecuteCleanupPlan(Frame frame, DualGroupCleanupPlan plan)
        {
            for (int i = 0; i < plan.DerivativeEntityRaws.Length; ++i)
            {
                var e = new EntityRef { Raw = plan.DerivativeEntityRaws[i] };
                if (e.IsValid && frame.Exists(e))
                    frame.Destroy(e);
            }
            for (int i = 0; i < plan.MainEntityRaws.Length; ++i)
            {
                var e = new EntityRef { Raw = plan.MainEntityRaws[i] };
                if (e.IsValid && frame.Exists(e))
                    frame.Destroy(e);
            }
            LiveMainEntities.Clear();
            LiveDerivativeEntities.Clear();
        }

        private static bool RunPreflight(Frame frame, out string failReason)
        {
            var visitedActions = new HashSet<long>();
            for (int i = 0; i < DualGroupChallengePolicy.Members.Length; ++i)
            {
                DualGroupMemberSpec spec = DualGroupChallengePolicy.Members[i];
                if (!DualGroupChallengePolicy.ValidateMemberSpec(spec, out string specErr))
                {
                    failReason = spec.Key + ":" + specErr;
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", specErr));
                    return false;
                }

                var npc = FindAssetSafe(frame, spec.NpcTemplateGuid)?.TryCast<NpcHumanoidEnemyData>();
                if (npc == null)
                {
                    failReason = spec.Key + ":missing-npc:" + spec.NpcTemplateGuid;
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", failReason));
                    return false;
                }

                var host = FindAssetSafe(frame, spec.EntityGuid)?.TryCast<HumanoidEnemyData>();
                if (host == null)
                {
                    failReason = spec.Key + ":missing-entity:" + spec.EntityGuid;
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", failReason));
                    return false;
                }

                var controller = FindAssetSafe(frame, spec.ControllerGuid)?.TryCast<HumanoidEnemyAiControllerData>();
                if (controller == null)
                {
                    failReason = spec.Key + ":missing-controller:" + spec.ControllerGuid;
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", failReason));
                    return false;
                }

                long viewGuid = npc.ViewDataOverride.Id.Value != 0L ? npc.ViewDataOverride.Id.Value : host.ViewData.Id.Value;
                if (viewGuid == 0L || FindAssetSafe(frame, viewGuid)?.TryCast<EntityViewData>() == null)
                {
                    failReason = spec.Key + ":missing-view:" + viewGuid;
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", failReason));
                    return false;
                }

                if (!PreflightWeaponAndActions(frame, spec.Key, spec.MainWeaponGuid, visitedActions, out string weaponErr) ||
                    (spec.OffhandWeaponGuid != 0L && !PreflightWeaponAndActions(frame, spec.Key, spec.OffhandWeaponGuid, visitedActions, out weaponErr)) ||
                    !PreflightControllerActions(frame, spec.Key, controller, visitedActions, out weaponErr))
                {
                    failReason = weaponErr;
                    TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "FAIL", weaponErr));
                    return false;
                }

                TrialRepairLog.Write(DualGroupChallengePolicy.FormatStructuredLog(spec, "PASS", "preflight-verified"));
            }

            failReason = "";
            return true;
        }

        private static bool PreflightWeaponAndActions(Frame frame, string key, long weaponGuid, HashSet<long> visited, out string err)
        {
            var weapon = FindAssetSafe(frame, weaponGuid)?.TryCast<EnemyWeaponData>();
            if (weapon == null)
            {
                err = key + ":missing-weapon:" + weaponGuid;
                return false;
            }
            long colliderGuid = weapon.WeaponCollider.Id.Value;
            if (colliderGuid != 0L)
            {
                var wc = FindAssetSafe(frame, colliderGuid)?.TryCast<WeaponColliderData>();
                if (wc == null || wc.Colliders == null)
                {
                    err = key + ":missing-weapon-collider:" + colliderGuid;
                    return false;
                }
            }
            if (!PreflightActionContainer(frame, key, weapon.ActionList, visited, out err) ||
                !PreflightUnlockActions(frame, key, weapon.UnlockActions, visited, out err) ||
                !PreflightActionRef(frame, key, weapon.RecoilReaction.Id.Value, visited, out err) ||
                !PreflightActionRef(frame, key, weapon.ParriedHitReaction.Id.Value, visited, out err))
                return false;

            err = "";
            return true;
        }

        private static bool PreflightControllerActions(Frame frame, string key, AiControllerData controller, HashSet<long> visited, out string err)
        {
            return PreflightActionContainer(frame, key, controller.ActionList, visited, out err) &&
                   PreflightUnlockActions(frame, key, controller.UnlockActions, visited, out err);
        }

        private static bool PreflightActionContainer(Frame frame, string key, ActionListContainer container, HashSet<long> visited, out string err)
        {
            if (container?.ActionGroups == null) { err = ""; return true; }
            foreach (var group in container.ActionGroups)
            {
                if (group?.Actions == null) continue;
                foreach (var sel in group.Actions)
                {
                    if (sel == null) continue;
                    if (!PreflightActionRef(frame, key, sel.Data.Id.Value, visited, out err)) return false;
                    if (sel.ComboParams != null)
                    {
                        foreach (var combo in sel.ComboParams)
                            if (!PreflightActionRef(frame, key, combo.Action.Id.Value, visited, out err)) return false;
                    }
                }
            }
            err = "";
            return true;
        }

        private static bool PreflightUnlockActions(Frame frame, string key, UnlockActionListContainer unlocks, HashSet<long> visited, out string err)
        {
            if (unlocks?.Actions == null) { err = ""; return true; }
            foreach (var u in unlocks.Actions)
            {
                if (u?.Action == null) continue;
                if (!PreflightActionRef(frame, key, u.Action.Data.Id.Value, visited, out err)) return false;
            }
            err = "";
            return true;
        }

        private static bool PreflightActionRef(Frame frame, string key, long actionGuid, HashSet<long> visited, out string err)
        {
            if (actionGuid == 0L) { err = ""; return true; }
            if (DualGroupChallengePolicy.IsKnownStrippedGuid(actionGuid))
            {
                err = key + ":stripped-action:" + actionGuid;
                return false;
            }
            if (!visited.Add(actionGuid)) { err = ""; return true; }

            var action = FindAssetSafe(frame, actionGuid)?.TryCast<ActionData>();
            if (action == null)
            {
                err = key + ":missing-action:" + actionGuid;
                return false;
            }

            var melee = action.TryCast<MeleeAttackDataBase>();
            if (melee != null)
            {
                if (!PreflightActionRef(frame, key, melee.AutoFollowupAction.Id.Value, visited, out err)) return false;
                if (!PreflightActionRef(frame, key, melee.RecoilReaction.Id.Value, visited, out err)) return false;
                if (!PreflightActionRef(frame, key, melee.ParriedHitReaction.Id.Value, visited, out err)) return false;
            }

            var timeline = action.TimelineData;
            if (timeline != null)
            {
                if (timeline.WeaponColliders != null)
                {
                    foreach (var wc in timeline.WeaponColliders)
                    {
                        if (wc == null) continue;
                        long colId = wc.ColliderIdRef.Id.Value;
                        if (colId != 0L && (DualGroupChallengePolicy.IsKnownStrippedGuid(colId) || FindAssetSafe(frame, colId) == null))
                        {
                            err = key + ":missing-timeline-weapon-collider-id:" + colId;
                            return false;
                        }
                    }
                }
                if (timeline.SpawnMinionEvents != null)
                {
                    foreach (var evt in timeline.SpawnMinionEvents)
                    {
                        if (evt == null) continue;
                        long minion = evt.MinionToSpawn.Id.Value;
                        long spawnAct = evt.ActionToPlayOnSpawn.Id.Value;
                        if (minion != 0L && (DualGroupChallengePolicy.IsKnownStrippedGuid(minion) || FindAssetSafe(frame, minion)?.TryCast<NpcData>() == null))
                        {
                            err = key + ":missing-spawn-minion:" + minion;
                            return false;
                        }
                        if (!PreflightActionRef(frame, key, spawnAct, visited, out err)) return false;
                    }
                }
                if (timeline.SpawnEntityEvents != null)
                {
                    foreach (var evt in timeline.SpawnEntityEvents)
                    {
                        if (evt == null) continue;
                        long ent = evt.entityToSpawn.Id.Value;
                        if (ent != 0L && (DualGroupChallengePolicy.IsKnownStrippedGuid(ent) || FindAssetSafe(frame, ent) == null))
                        {
                            err = key + ":missing-spawn-entity:" + ent;
                            return false;
                        }
                    }
                }
                if (timeline.ProjectileEvents != null)
                {
                    foreach (var evt in timeline.ProjectileEvents)
                    {
                        if (evt == null) continue;
                        long proj = evt.OverrideProjectile.Id.Value;
                        if (proj != 0L && (DualGroupChallengePolicy.IsKnownStrippedGuid(proj) || FindAssetSafe(frame, proj) == null))
                        {
                            err = key + ":missing-projectile:" + proj;
                            return false;
                        }
                    }
                }
            }

            err = "";
            return true;
        }

        private static void EnsurePrivateNoLootNpcs(Frame frame)
        {
            var serializer = frame.Context.AssetSerializer;
            var emptyLoot = new Il2CppStructArray<AssetRefLootSourceData>(0);

            for (int i = 0; i < DualGroupChallengePolicy.Members.Length; ++i)
            {
                DualGroupMemberSpec spec = DualGroupChallengePolicy.Members[i];
                var existing = frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = spec.PrivateNpcGuid })?.TryCast<NpcHumanoidEnemyData>();
                if (existing != null)
                {
                    if (!OwnedPrivateNpcs.ContainsKey(existing.Pointer) || existing.SpawnRate.RawValue != 0L)
                        throw new InvalidOperationException("Private challenge NPC GUID collision: " + spec.PrivateNpcGuid);
                    continue;
                }

                var template = FindAssetSafe(frame, spec.NpcTemplateGuid)?.TryCast<NpcHumanoidEnemyData>()
                    ?? throw new InvalidOperationException("Missing challenge template NPC: " + spec.NpcTemplateGuid);

                var bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, template);
                var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
                var clone = clones?.Length == 1 ? clones[0]?.TryCast<NpcHumanoidEnemyData>() : null;
                if (clone == null || clone.Pointer == template.Pointer)
                    throw new InvalidOperationException("Private challenge NPC deep clone failed: " + spec.Key);

                clone.Path = spec.PrivatePath;
                clone.SpawnRate = new FP { RawValue = DualGroupChallengePolicy.FixedSpawnRateRaw };
                clone.NativeRegions = new Il2CppSystem.Collections.Generic.List<GameplayBalanceRegions>();
                ClearLoot(clone, "LootCollection", emptyLoot);
                ClearLoot(clone, "LootCollectionTwoPlayer", emptyLoot);
                ClearLoot(clone, "LootCollectionThreePlayer", emptyLoot);
                ClearLoot(clone, "LootCollectionFourPlayer", emptyLoot);
                clone.Guid = default;

                OwnedPrivateNpcs[clone.Pointer] = clone;
                frame.AddAsset(clone, new AssetGuid { Value = spec.PrivateNpcGuid });

                var readback = frame.DynamicAssetDB?.FindAsset(new AssetGuid { Value = spec.PrivateNpcGuid })?.TryCast<NpcHumanoidEnemyData>();
                if (readback == null || readback.Pointer != clone.Pointer || readback.SpawnRate.RawValue != 0L)
                    throw new InvalidOperationException("Private challenge NPC readback failed: " + spec.Key);
            }
        }

        private static void ClearLoot(NpcData npc, string fieldName, Il2CppStructArray<AssetRefLootSourceData> empty)
        {
            var outer = IL2CPP.il2cpp_class_get_field_from_name(Il2CppClassPointerStore<NpcData>.NativeClassPtr, fieldName);
            var lootClass = Il2CppClassPointerStore<LootSource>.NativeClassPtr;
            var inner = IL2CPP.il2cpp_class_get_field_from_name(lootClass, "Sources");
            uint alignment = 0;
            var size = IL2CPP.il2cpp_class_value_size(lootClass, ref alignment);
            if (outer == IntPtr.Zero || inner == IntPtr.Zero || size <= 0 || !IL2CPP.il2cpp_class_is_valuetype(lootClass))
                throw new InvalidOperationException("NPC loot field ABI is incompatible: " + fieldName);
            var innerOffset = checked((int)IL2CPP.il2cpp_field_get_offset(inner)) - 2 * IntPtr.Size;
            if (innerOffset < 0 || innerOffset + IntPtr.Size > size)
                throw new InvalidOperationException("NPC loot source offset is invalid.");
            var offset = checked((int)IL2CPP.il2cpp_field_get_offset(outer) + innerOffset);
            IL2CPP.il2cpp_gc_wbarrier_set_field(npc.Pointer, IntPtr.Add(npc.Pointer, offset), empty.Pointer);
        }

        private static AssetObject FindAssetSafe(Frame frame, long guid)
        {
            if (frame == null || guid == 0L) return null;
            var ag = new AssetGuid { Value = guid };
            return frame.DynamicAssetDB?.FindAsset(ag) ?? frame.Context?.ResourceManager?.GetAsset(ag);
        }

        private static EntityRef ResolveLocalHero(Frame frame)
        {
            var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
            if (hero.IsValid && frame.Exists(hero) && frame.TryGetPlayerRef(hero, out var pr) && pr.IsValid)
                return hero;

            int maxPlayers = Math.Min(frame.PlayerCount, 8);
            for (int i = 0; i < maxPlayers; ++i)
            {
                EntityRef candidate = frame.GetPlayerHero(new PlayerRef { _index = i });
                if (candidate.IsValid && frame.Exists(candidate))
                    return candidate;
            }
            return default;
        }

        private static bool IsEntityDead(Frame frame, EntityRef entity)
        {
            if (frame == null || !entity.IsValid || !frame.Exists(entity)) return true;
            return !AiUtils.ExistsAlive(frame, entity);
        }

        private static unsafe TransformComponent* GetSimTransform(Frame frame, EntityRef entity)
        {
            if (frame == null || !entity.IsValid) return null;
            if (_transformCompIndex <= 0)
                _transformCompIndex = ComponentTypeId.GetComponentIndex("TransformComponent");
            if (_transformCompIndex <= 0 || !frame.Has(entity, _transformCompIndex))
                return null;
            return (TransformComponent*)frame.GetPointer(entity, _transformCompIndex);
        }

        private static FPVector3 MakeFPVector3(double x, double y, double z) =>
            new FPVector3
            {
                X = new FP { RawValue = (long)Math.Round(x * 65536.0) },
                Y = new FP { RawValue = (long)Math.Round(y * 65536.0) },
                Z = new FP { RawValue = (long)Math.Round(z * 65536.0) },
            };
    }
}
