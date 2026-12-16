using System;
using System.Collections.Generic;
using System.Threading;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Unity main-thread presentation and substitute Wwise audio driver for The Winged Mother (T-175).
    /// Posts verified Character-bank wingedBrood* Wwise events on the mod-owned private SoundHost
    /// (leaving bossView.PrimarySoundHost null so native MovementSoundsHandler never fires Cerim's
    /// falling scream) for all 30 silent animations while preserving native falling-rock impact VFX+audio.
    /// </summary>
    internal static class WingedMotherPresentation
    {
        private const int MaxGeneralAudioDiagLogsPerEncounter = 48;
        private const long PincerGrabMissAudioKey = ~WingedMotherCatalog.PrivatePincerGrabActionGuid;
        private const long WalkAudioKey = ~WingedMotherCatalog.GroundMovement;

        private static readonly WingedMotherCircuitBreaker Breaker = new("presentation", 5);
        private static readonly WingedMotherAudioScheduler Scheduler = new();
        private static readonly WingedMotherGroundMotionTracker GroundMotion = new();
        private static readonly List<AudioCue> DueCues = new(8);
        private static readonly HashSet<uint> UnresolvedEvents = new();

        private static int _unityMainThreadId;
        private static ulong _activeBossRaw;
        private static int _activeEncounterId;
        private static long _lastBossSoundGoId;
        private static long _pendingStopGoId;
        private static int _pendingReset;
        private static int _sawDeathReaction;
        private static int _generalAudioDiagCount;

        private static float _idleElapsedSec;
        private static float _walkElapsedSec;

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            _unityMainThreadId = Environment.CurrentManagedThreadId;
            WingedMotherLog.Info("[presentation] substitute Wwise audio scheduler ready (pure Update pump on private SoundHost; native projectile impact audio preserved)");
        }

        internal static void Update()
        {
            if (_unityMainThreadId == 0)
                _unityMainThreadId = Environment.CurrentManagedThreadId;

            if (Interlocked.Exchange(ref _pendingReset, 0) != 0)
                FlushPendingResetOnMainThread();

            long pendingStop = Interlocked.Exchange(ref _pendingStopGoId, 0L);
            if (pendingStop != 0L)
                TryStopBossAudio(unchecked((ulong)pendingStop));

            if (Breaker.IsTripped) return;

            try
            {
                if (!WingedMotherConfig.Current.Enabled || !WingedMotherConfig.Current.EnableSubstituteAudio)
                {
                    if (_activeBossRaw != 0UL || _activeEncounterId != 0)
                        ClearActiveTracking(stopSoundIfNotDead: true);
                    return;
                }

                if (!WingedMotherSimulation.TryGetBossActionSnapshot(
                        out ulong bossRaw,
                        out long actionGuid,
                        out int castId,
                        out float actionTimeSec,
                        out bool bossAlive,
                        out int encounterId,
                        out bool isPairedMiss))
                {
                    if (_activeBossRaw != 0UL || _activeEncounterId != 0)
                        ClearActiveTracking(stopSoundIfNotDead: true);
                    return;
                }

                bool isDeathAction = actionGuid == WingedMotherCatalog.DeathReactionAction;
                if (bossRaw == 0UL || (!bossAlive && !isDeathAction))
                {
                    if (_activeBossRaw != 0UL || _activeEncounterId != 0)
                        ClearActiveTracking(stopSoundIfNotDead: !isDeathAction);
                    return;
                }

                if (encounterId != _activeEncounterId || bossRaw != _activeBossRaw)
                {
                    long prevGoId = Interlocked.Exchange(ref _lastBossSoundGoId, 0L);
                    if (prevGoId != 0L && (_activeEncounterId != 0 || Volatile.Read(ref _sawDeathReaction) == 0))
                        TryStopBossAudio(unchecked((ulong)prevGoId));

                    Scheduler.Reset();
                    GroundMotion.Reset();
                    _activeEncounterId = encounterId;
                    _activeBossRaw = bossRaw;
                    Volatile.Write(ref _sawDeathReaction, 0);
                    _generalAudioDiagCount = 0;
                    _idleElapsedSec = 0f;
                    _walkElapsedSec = 0f;
                }

                if (isDeathAction)
                    Volatile.Write(ref _sawDeathReaction, 1);

                var bossView = WingedMotherViews.TryGetActiveBossView(out ulong viewBossRaw);
                if (!IsAlive(bossView) || viewBossRaw != bossRaw)
                    return;

                var host = ResolveActiveSoundHost(bossView);
                if (!IsAlive(host) || !host.IsActive)
                    return;

                ulong goId = host.Id != 0UL ? host.Id : host.GameObject;
                if (goId == 0UL)
                    return;

                Interlocked.Exchange(ref _lastBossSoundGoId, unchecked((long)goId));

                if (actionGuid == WingedMotherCatalog.GroundMovement)
                {
                    if (Time.timeScale > 0.001f)
                    {
                        float dt = Time.deltaTime;
                        bool isMoving = EstimateBossIsMoving(bossView, dt);
                        var cues = WingedMotherAudioCatalog.GetGroundMovementCues(isMoving);
                        if (isMoving)
                        {
                            _idleElapsedSec = 0f;
                            if (float.IsFinite(dt) && dt > 0f)
                                _walkElapsedSec += dt;
                            float walkTime = _walkElapsedSec % WingedMotherAudioCatalog.WalkLoopPeriodSec;
                            Scheduler.AdvanceWithCues(WalkAudioKey, castId, walkTime, cues, DueCues);
                        }
                        else
                        {
                            _walkElapsedSec = 0f;
                            if (float.IsFinite(dt) && dt > 0f)
                                _idleElapsedSec += dt;
                            float idleTime = _idleElapsedSec % WingedMotherAudioCatalog.IdleLoopPeriodSec;
                            Scheduler.AdvanceWithCues(actionGuid, castId, idleTime, cues, DueCues);
                        }
                    }
                    else
                    {
                        DueCues.Clear();
                    }
                }
                else
                {
                    GroundMotion.Reset();
                    _idleElapsedSec = 0f;
                    _walkElapsedSec = 0f;
                    bool isPincerGrab =
                        actionGuid == WingedMotherCatalog.PincerGrabAction ||
                        actionGuid == WingedMotherCatalog.PrivatePincerGrabActionGuid;

                    if (isPincerGrab && isPairedMiss)
                    {
                        Scheduler.AdvanceWithCues(
                            PincerGrabMissAudioKey,
                            castId,
                            actionTimeSec,
                            WingedMotherAudioCatalog.PincerGrabMissCues,
                            DueCues);
                    }
                    else
                    {
                        Scheduler.Advance(actionGuid, castId, actionTimeSec, DueCues);
                    }
                }

                if (DueCues.Count == 0)
                    return;

                if (!AkSoundEngine.IsInitialized())
                    return;

                for (int i = 0; i < DueCues.Count; ++i)
                {
                    var cue = DueCues[i];
                    if (cue.EventId == 0u) continue;

                    uint playingId = AkSoundEngine.PostEvent(cue.EventId, goId);
                    if (playingId == 0u)
                    {
                        if (UnresolvedEvents.Add(cue.EventId))
                        {
                            WingedMotherLog.Warn(
                                "[AUDIO_UNRESOLVED] eventId=" + cue.EventId +
                                " event=" + cue.EventName +
                                " action=" + actionGuid +
                                " goId=" + goId);
                        }
                        continue;
                    }

                    LogDispatchedCue(actionGuid, castId, cue, playingId, isPairedMiss);
                }
            }
            catch (Exception e)
            {
                Breaker.Record("Update", e);
            }
        }

        internal static void ResetSession()
        {
            long stopId = Interlocked.Exchange(ref _lastBossSoundGoId, 0L);
            if (stopId != 0L)
                Interlocked.Exchange(ref _pendingStopGoId, stopId);

            Interlocked.Exchange(ref _pendingReset, 1);
            Breaker.Reset();

            // When invoked directly on Unity's main thread (e.g., OnDeinitializeMelon where no further
            // Update() runs), flush immediately; off-thread simulation calls defer to the next Update().
            if (_unityMainThreadId != 0 && Environment.CurrentManagedThreadId == _unityMainThreadId)
            {
                if (Interlocked.Exchange(ref _pendingReset, 0) != 0)
                    FlushPendingResetOnMainThread();
                long pendingStop = Interlocked.Exchange(ref _pendingStopGoId, 0L);
                if (pendingStop != 0L)
                    TryStopBossAudio(unchecked((ulong)pendingStop));
            }
        }

        private static void FlushPendingResetOnMainThread()
        {
            Scheduler.Reset();
            GroundMotion.Reset();
            DueCues.Clear();
            UnresolvedEvents.Clear();
            _activeBossRaw = 0UL;
            _activeEncounterId = 0;
            Interlocked.Exchange(ref _lastBossSoundGoId, 0L);
            Volatile.Write(ref _sawDeathReaction, 0);
            _generalAudioDiagCount = 0;
            _idleElapsedSec = 0f;
            _walkElapsedSec = 0f;
        }

        private static void ClearActiveTracking(bool stopSoundIfNotDead)
        {
            long stopId = stopSoundIfNotDead && Volatile.Read(ref _sawDeathReaction) == 0
                ? Interlocked.Exchange(ref _lastBossSoundGoId, 0L)
                : 0L;
            Scheduler.Reset();
            GroundMotion.Reset();
            DueCues.Clear();
            _activeBossRaw = 0UL;
            _activeEncounterId = 0;
            Interlocked.Exchange(ref _lastBossSoundGoId, 0L);
            Volatile.Write(ref _sawDeathReaction, 0);
            _generalAudioDiagCount = 0;
            _idleElapsedSec = 0f;
            _walkElapsedSec = 0f;

            if (stopId != 0L)
                TryStopBossAudio(unchecked((ulong)stopId));
        }

        private static SoundHost ResolveActiveSoundHost(CharacterView bossView)
        {
            // Ruling 2 (Phase 44): Always use the mod-owned private SoundHost on the boss view
            // (O(1), never relying on bossView.PrimarySoundHost, which must stay null).
            return WingedMotherViews.TryGetPrivateBossSoundHost(bossView);
        }

        private static bool EstimateBossIsMoving(CharacterView bossView, float scaledDeltaTimeSec)
        {
            if (!IsAlive(bossView) || !IsAlive(bossView.transform))
                return false;

            Vector3 pos = bossView.transform.position;
            return GroundMotion.ObserveGroundPosition(pos.x, pos.z, scaledDeltaTimeSec);
        }

        private static void LogDispatchedCue(long actionGuid, int castId, AudioCue cue, uint playingId, bool isPairedMiss)
        {
            if (!WingedMotherConfig.Current.VerboseDiagnostics)
                return;

            // Never log ground-movement idle wing flaps or walk footsteps.
            if (actionGuid == WingedMotherCatalog.GroundMovement)
                return;

            bool isKeyMove =
                actionGuid == WingedMotherCatalog.SpawnParasitesAction ||
                actionGuid == WingedMotherCatalog.ScreamAction ||
                actionGuid == WingedMotherCatalog.DeathReactionAction ||
                actionGuid == WingedMotherCatalog.PincerGrabAction ||
                actionGuid == WingedMotherCatalog.PrivatePincerGrabActionGuid ||
                actionGuid == WingedMotherCatalog.FrenzyProjectileAction ||
                actionGuid == WingedMotherCatalog.PrivateFrenzyProjectileActionGuid ||
                actionGuid == WingedMotherCatalog.JumpBackAction;

            if (!isKeyMove)
            {
                if (_generalAudioDiagCount >= MaxGeneralAudioDiagLogsPerEncounter)
                    return;
                ++_generalAudioDiagCount;
            }

            var move = WingedMotherCatalog.GetMoveInfo(actionGuid);
            WingedMotherLog.Diag("MOD_SUBSTITUTION",
                "AUDIO_CUE move=" + move.Key +
                (isPairedMiss ? " pairedMiss=true" : "") +
                " event=" + cue.EventName +
                " eventId=" + cue.EventId +
                " atMs=" + cue.AtMs +
                " playingId=" + playingId +
                " castId=" + castId);
        }

        private static void TryStopBossAudio(ulong goId)
        {
            if (goId == 0UL) return;
            try
            {
                if (AkSoundEngine.IsInitialized())
                    AkSoundEngine.StopAll(goId);
            }
            catch (Exception e)
            {
                WingedMotherLog.Warn("[presentation] StopAll failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool IsAlive(UnityObject obj) => obj != null && obj.Pointer != IntPtr.Zero;
    }
}
