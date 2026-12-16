#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace NRFWJadeStaff
{
    // T-190 Live Feel Tuner & Studio 254F Hot-Reload runtime controller.
    // - Zero new Harmony hooks: polls files on MelonMod.OnUpdate (~200ms, zero alloc when unchanged)
    //   and applies all Quantum ActionData / MovementData / WeaponColliderData mutations strictly inside
    //   the existing verified EndOfFrameSystem.Update hook when NO hero is executing a JadeStaff action.
    // - Zero banned IL2CPP generics: uses ComponentTypeId.GetComponentIndex("StatsComponent") + f.Has/GetPointer.
    internal static unsafe class JadeLiveRuntime
    {
        internal readonly record struct MovementBaseline(
            long RootMotionScaleRaw,
            bool DisableOptimalDistance,
            long OptimalDistanceToTargetRaw,
            bool UseLinearRootMotionStretch,
            long RotateToTargetAngularVelocityRaw);

        internal readonly record struct ColliderBaseline(
            int SubDamageId,
            int BaseStartFrame,
            int BaseEndFrame,
            bool IsStudioInclusive,
            long BaseColliderIdGuid,
            bool IsFootCollider,
            DamageBalanceData StrikeData);

        private sealed class PendingStudioReload
        {
            internal JadeMotionClip[] Clips { get; init; } = Array.Empty<JadeMotionClip>();
            internal string? UpdatedUtc { get; init; }
            internal int Nonce { get; init; }
            internal int Generation { get; init; }
        }

        private const double SpeedStatReapplyEpsilon = 0.005;
        private static readonly long PollIntervalTicks = Math.Max(1L, Stopwatch.Frequency / 5);        // ~200ms
        private static readonly long StatusIntervalTicks = Math.Max(1L, Stopwatch.Frequency / 2);      // ~500ms
        private static readonly long DirtyStatusMinTicks = Math.Max(1L, Stopwatch.Frequency / 10);     // ~100ms

        private static string? _configPath;
        private static string? _statusPath;

        // Main-thread file watcher state (never touched from sim thread).
        private static long _lastPollTs;
        private static long _lastStatusWriteTs;
        private static bool _lastConfigExists;
        private static long _lastConfigWriteTicks;
        private static long _lastConfigLength;
        private static int _lastHandledStudioReloadNonce;
        private static int _nextStudioGen;

        // Cross-thread staged state (Main thread -> Sim thread).
        private static volatile JadeLiveTuningConfig? _stagedConfig;
        private static int _stagedConfigVersion;
        private static volatile PendingStudioReload? _pendingStudioReload;

        // Cross-thread telemetry state (Sim thread -> Main thread).
        private static volatile bool _worldReady;
        private static volatile bool _pendingApply;
        private static volatile int _appliedRevision;
        private static volatile int _appliedStudioNonce;
        private static volatile int _applyCount;
        private static volatile string? _lastApplyUtc;
        private static volatile string? _configOrStudioError;
        private static volatile string? _simApplyError;
        private static volatile JadeLiveHeroTelemetry _heroTelemetry = new();
        private static volatile JadeLiveLastActionTelemetry? _lastActionTelemetry;
        private static int _statusDirty;

        // Sim-thread-only state (EndOfFrameSystem.Update).
        private static int _statsIdx = -1;
        private static bool _statsIdxResolved;
        private static IntPtr _appliedWorldStorage;
        private static int _appliedConfigVersion = -1;
        private static int _appliedStudioGen;
        private static double _lastAppliedHeroAtkSpeed = double.NaN;
        private static int _lastStatSampleFrame = -999;
        private static long _lastObservedActionGuid;
        private static int _lastObservedActionReqId;

        internal static void Initialize()
        {
            try
            {
                string? localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrWhiteSpace(localAppData))
                {
                    _configPath = JadeLiveTuning.ConfigPathFor(localAppData);
                    _statusPath = JadeLiveTuning.StatusPathFor(localAppData);
                }
                else
                {
                    _configPath = null;
                    _statusPath = null;
                }

                _lastPollTs = 0;
                _lastStatusWriteTs = 0;
                _lastConfigExists = false;
                _lastConfigWriteTicks = 0;
                _lastConfigLength = 0;
                _stagedConfig = null;
                _stagedConfigVersion = 0;
                _pendingStudioReload = null;
                _lastHandledStudioReloadNonce = 0;
                _nextStudioGen = 0;
                _worldReady = false;
                _pendingApply = false;
                _appliedRevision = 0;
                _appliedStudioNonce = 0;
                _applyCount = 0;
                _lastApplyUtc = null;
                _configOrStudioError = null;
                _simApplyError = null;
                _heroTelemetry = new JadeLiveHeroTelemetry();
                _lastActionTelemetry = null;
                Interlocked.Exchange(ref _statusDirty, 1);

                // Initial synchronous config load so pre-existing live-tuning.json applies automatically on world entry.
                PollConfigFile(initialStartup: true);
                WriteStatusSnapshot();
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("live-init", e);
            }
        }

        internal static void ResetForWorldChange()
        {
            _worldReady = false;
            _pendingApply = false;
            _appliedWorldStorage = IntPtr.Zero;
            _appliedConfigVersion = -1;
            _lastAppliedHeroAtkSpeed = double.NaN;
            _lastStatSampleFrame = -999;
            _lastObservedActionGuid = 0;
            _lastObservedActionReqId = 0;
            _heroTelemetry = new JadeLiveHeroTelemetry();
            _lastActionTelemetry = null;
            _statsIdx = -1;
            _statsIdxResolved = false;
            Interlocked.Exchange(ref _statusDirty, 1);
        }

        internal static void Shutdown()
        {
            ResetForWorldChange();
            _stagedConfig = null;
            _pendingStudioReload = null;
            JadeStaffAudio.SetB2ThrustAudio(false);
            WriteStatusSnapshot();
        }

        // ---- Startup Baseline Snapshots (called during JadeStaffRegistry.RegisterAll) ---------

        internal static void CaptureSessionBaselines(JadeStaffRegistry.RegistrySession session)
        {
            if (session == null) return;
            session.BaselineMovements.Clear();
            session.BaselineColliders.Clear();
            session.LastAppliedRootDeltaZ.Clear();

            foreach (var kv in session.Actions)
            {
                long guid = kv.Key;
                var action = kv.Value;
                if (action == null) continue;
                session.Specs.TryGetValue(guid, out var spec);
                CaptureActionBaselines(session, guid, action, spec);
            }
        }

        internal static void CaptureActionBaselines(
            JadeStaffRegistry.RegistrySession session,
            long actionGuid,
            ActionData action,
            JadeActionTimingSpec? spec)
        {
            var melee = action.TryCast<MeleeAttackDataBase>();
            var mv = melee?.Movement;
            if (mv != null)
            {
                session.BaselineMovements[actionGuid] = new MovementBaseline(
                    RootMotionScaleRaw: mv.RootMotionScale.RawValue,
                    DisableOptimalDistance: mv.DisableOptimalDistance,
                    OptimalDistanceToTargetRaw: mv.OptimalDistanceToTarget.RawValue,
                    UseLinearRootMotionStretch: mv.UseLinearRootMotionStretch,
                    RotateToTargetAngularVelocityRaw: mv.RotateToTargetAngularVelocity.RawValue);
            }

            CaptureActionColliderBaselines(session, actionGuid, action, spec);

            double deltaZ = 0.0;
            var rmKeys = action.TimelineData?.RmCurve?.Keys;
            if (rmKeys != null && rmKeys.Length > 0)
                deltaZ = rmKeys[rmKeys.Length - 1].Value.Position.Z.RawValue / (double)JadeStaffPolicy.RawFpOne;
            session.LastAppliedRootDeltaZ[actionGuid] = deltaZ;
        }

        private static void CaptureActionColliderBaselines(
            JadeStaffRegistry.RegistrySession session,
            long actionGuid,
            ActionData action,
            JadeActionTimingSpec? spec)
        {
            var list = action.TimelineData?.WeaponColliders;
            if (list == null || list.Count == 0)
            {
                session.BaselineColliders.Remove(actionGuid);
                return;
            }

            bool isStudio = spec?.Studio != null;
            var arr = new ColliderBaseline[list.Count];
            for (int i = 0; i < list.Count; ++i)
            {
                var col = list[i];
                if (col == null) continue;

                int subId = col.SubDamageId;
                int startF;
                int endF;
                JadeHitWindowSpec? matchedSpec = FindHitSpec(spec, subId);
                if (matchedSpec != null)
                {
                    startF = matchedSpec.StartFrame;
                    endF = matchedSpec.EndFrame;
                }
                else
                {
                    startF = Math.Max(0, (int)Math.Round((col.StartTime.RawValue / (double)JadeStaffPolicy.RawFpOne) * JadeStaffPolicy.TargetFramerate));
                    double endFramesRaw = (col.EndTime.RawValue / (double)JadeStaffPolicy.RawFpOne) * JadeStaffPolicy.TargetFramerate;
                    endF = isStudio ? Math.Max(startF, (int)Math.Floor(endFramesRaw)) : Math.Max(startF + 1, (int)Math.Round(endFramesRaw));
                }

                long cid = col.ColliderIdRef.Id.Value;
                if (cid == 0L) cid = JadeStaffPolicy.RightBladeColliderIdGuid;
                bool isFoot = cid == JadeStaffPolicy.FootColliderIdGuid ||
                              (matchedSpec != null && matchedSpec.Part != JadeHitPart.Staff);

                arr[i] = new ColliderBaseline(
                    SubDamageId: subId,
                    BaseStartFrame: startF,
                    BaseEndFrame: endF,
                    IsStudioInclusive: isStudio,
                    BaseColliderIdGuid: cid,
                    IsFootCollider: isFoot,
                    StrikeData: col.StrikeData);
            }
            session.BaselineColliders[actionGuid] = arr;
        }

        // ---- Main-Thread Poll & Throttled Telemetry Writer (MelonMod.OnUpdate) ----------------

        internal static void PollMainThread()
        {
            long now = Stopwatch.GetTimestamp();
            if (now - _lastPollTs >= PollIntervalTicks)
            {
                _lastPollTs = now;
                PollConfigFile(initialStartup: false);
            }

            bool dirty = Volatile.Read(ref _statusDirty) != 0;
            long elapsedStatus = now - _lastStatusWriteTs;
            bool shouldWrite =
                (dirty && elapsedStatus >= DirtyStatusMinTicks) ||
                (_worldReady && elapsedStatus >= StatusIntervalTicks);

            if (shouldWrite)
            {
                Interlocked.Exchange(ref _statusDirty, 0);
                _lastStatusWriteTs = now;
                WriteStatusSnapshot();
            }
        }

        private static void PollConfigFile(bool initialStartup)
        {
            string? path = _configPath;
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                bool exists = File.Exists(path);
                if (!exists)
                {
                    if (_lastConfigExists)
                    {
                        _lastConfigExists = false;
                        _lastConfigWriteTicks = 0;
                        _lastConfigLength = 0;
                        _lastHandledStudioReloadNonce = 0;
                        _stagedConfig = null;
                        _configOrStudioError = null;
                        Interlocked.Increment(ref _stagedConfigVersion);
                        Interlocked.Exchange(ref _statusDirty, 1);
                        JadeStaffMod.Write("live-tuning.json removed; reverting to built-in defaults");
                    }
                    return;
                }

                // Zero-allocation mtime/length check when unchanged.
                var info = new FileInfo(path);
                long wt = info.LastWriteTimeUtc.Ticks;
                long len = info.Length;
                if (_lastConfigExists && wt == _lastConfigWriteTicks && len == _lastConfigLength)
                    return;

                if (!JadeLiveTuning.TryLoadConfigFile(path, out var parsed, out var err, out bool isTransientIo) || parsed == null)
                {
                    // Fail-closed: preserve previous valid staged config and report error in live-status.json.
                    // On transient Windows sharing/rename lock errors, do NOT advance (wt, len) so the next
                    // 200ms poll retries automatically and recovers cleanly.
                    if (!isTransientIo)
                    {
                        _lastConfigExists = true;
                        _lastConfigWriteTicks = wt;
                        _lastConfigLength = len;
                    }
                    string nextErr = (isTransientIo ? "live-tuning.json transient I/O retry: " : "live-tuning.json rejected: ") +
                                     (err ?? "parse error");
                    bool changed = !string.Equals(_configOrStudioError, nextErr, StringComparison.Ordinal);
                    _configOrStudioError = nextErr;
                    Interlocked.Exchange(ref _statusDirty, 1);
                    if (changed)
                        JadeStaffMod.Write("WARN " + nextErr);
                    return;
                }

                _lastConfigExists = true;
                _lastConfigWriteTicks = wt;
                _lastConfigLength = len;

                _stagedConfig = parsed;
                _configOrStudioError = null;
                Interlocked.Increment(ref _stagedConfigVersion);
                Interlocked.Exchange(ref _statusDirty, 1);

                if (initialStartup)
                {
                    // Assets just loaded Studio 254F on startup; sync baseline nonce so we only hot-reload on new triggers.
                    _lastHandledStudioReloadNonce = parsed.StudioReloadNonce;
                    _appliedStudioNonce = parsed.StudioReloadNonce;
                    JadeStaffMod.Write("live-tuning.json staged on startup: rev=" + parsed.Revision +
                                       " enabled=" + parsed.Enabled + " nonce=" + parsed.StudioReloadNonce);
                    return;
                }

                if (parsed.StudioReloadNonce > 0 && parsed.StudioReloadNonce != _lastHandledStudioReloadNonce)
                {
                    _lastHandledStudioReloadNonce = parsed.StudioReloadNonce;
                    if (JadeStaffAssets.TryLoadStudioComboCandidate(out var clips, out var updatedUtc, out var studioErr) &&
                        clips != null)
                    {
                        int gen = Interlocked.Increment(ref _nextStudioGen);
                        _pendingStudioReload = new PendingStudioReload
                        {
                            Clips = clips,
                            UpdatedUtc = updatedUtc,
                            Nonce = parsed.StudioReloadNonce,
                            Generation = gen,
                        };
                        JadeStaffMod.Write("Studio 254F candidate staged for next idle sim tick: nonce=" + parsed.StudioReloadNonce);
                    }
                    else
                    {
                        _configOrStudioError = studioErr ?? "Studio 254F reload failed";
                        _appliedStudioNonce = parsed.StudioReloadNonce;
                        Interlocked.Exchange(ref _statusDirty, 1);
                    }
                }
            }
            catch (Exception e)
            {
                _configOrStudioError = "live-poll error: " + e.GetType().Name + ": " + e.Message;
                Interlocked.Exchange(ref _statusDirty, 1);
            }
        }

        private static void WriteStatusSnapshot()
        {
            string? path = _statusPath;
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                string? studioUtc = JadeStaffAssets.Studio254fUpdatedUtc;
                if (studioUtc == null)
                {
                    DateTime maxWt = JadeStaffAssets.TryGetStudio254fMaxWriteUtc();
                    if (maxWt > DateTime.MinValue)
                        studioUtc = maxWt.ToString("O");
                }

                var report = new JadeLiveStatusReport
                {
                    Format = JadeLiveTuning.FormatLiveStatus,
                    UpdatedUtc = DateTime.UtcNow.ToString("O"),
                    PluginVersion = JadeStaffPolicy.Version,
                    WorldReady = _worldReady,
                    Studio254fLoaded = JadeStaffAssets.Studio254fLoaded,
                    Studio254fUpdatedUtc = studioUtc,
                    AppliedRevision = _appliedRevision,
                    AppliedStudioNonce = _appliedStudioNonce,
                    ApplyCount = _applyCount,
                    PendingApply = _pendingApply,
                    LastApplyUtc = _lastApplyUtc,
                    LastError = _simApplyError ?? _configOrStudioError,
                    Hero = _heroTelemetry,
                    LastAction = _lastActionTelemetry,
                };

                JadeLiveTuning.TryWriteStatusAtomic(path, report, out _);
            }
            catch
            {
                // Telemetry I/O must never throw or disrupt the game.
            }
        }

        // ---- Verified Quantum Simulation Tick (EndOfFrameSystem.Update) -----------------------

        internal static void TickSim(
            Frame f,
            JadeStaffRegistry.RegistrySession session,
            List<EntityRef> heroes,
            int actionIdx)
        {
            if (f == null || session == null || !f.IsVerified) return;

            try
            {
                if (!_worldReady || _appliedWorldStorage != session.Storage)
                {
                    _worldReady = true;
                    Interlocked.Exchange(ref _statusDirty, 1);
                }

                EnsureStatsIndex();

                ulong boundHeroRaw = JadeStaffMod.BoundHeroRaw;
                EntityRef primaryHero = default;
                bool anyHeroInCustomAction = false;

                for (int i = 0; i < heroes.Count; ++i)
                {
                    var hero = heroes[i];
                    if (!hero.IsValid || !f.Exists(hero) || !f.Has(hero, actionIdx)) continue;

                    if (!primaryHero.IsValid || (boundHeroRaw != 0UL && hero.Raw == boundHeroRaw))
                        primaryHero = hero;

                    var ac = (ActionComponent*)f.GetPointer(hero, actionIdx);
                    if (ac == null) continue;

                    long activeGuid = ac->ActionLayerData.Id.Value;
                    if (JadeStaffPolicy.IsJadeCustomActionGuid(activeGuid)) anyHeroInCustomAction = true;
                    if (JadeLiveTuning.TryGetActionKeyForGuid(activeGuid, out string actionKey))
                    {
                        anyHeroInCustomAction = true;

                        if (hero.Raw == primaryHero.Raw)
                            RecordObservedAction(session, ac, activeGuid, actionKey);
                    }
                }

                JadeLiveTuningConfig? cfg = _stagedConfig;
                bool tuningEnabled = cfg != null && cfg.Enabled;
                bool respectStats = cfg == null || !cfg.Enabled ? true : cfg.RespectCharacterSpeedStats;
                double statWeight = tuningEnabled ? cfg!.CharacterSpeedStatWeight : 1.0;
                double testBonus = tuningEnabled ? cfg!.TestSpeedStatBonus : 0.0;
                double globalScale = tuningEnabled ? cfg!.GlobalSpeedScale : 1.0;
                double baseSpeedMult = JadeStaffMod.ConfiguredAttackSpeedScale;

                // Sample hero speed stats periodically (every 10 verified frames or on first sight / config change).
                double heroAtkSpeed = _heroTelemetry.StatAttackSpeed;
                if (primaryHero.IsValid &&
                    (f.Number - _lastStatSampleFrame >= 10 || double.IsNaN(_lastAppliedHeroAtkSpeed)))
                {
                    _lastStatSampleFrame = f.Number;
                    ReadHeroStats(f, primaryHero, respectStats, statWeight, testBonus, globalScale * baseSpeedMult, out var statsTel);
                    _heroTelemetry = statsTel;
                    heroAtkSpeed = statsTel.StatAttackSpeed;
                }

                int stagedVer = Volatile.Read(ref _stagedConfigVersion);
                PendingStudioReload? studioReload = _pendingStudioReload;
                bool needsStudioReload = studioReload != null && studioReload.Generation != _appliedStudioGen;
                bool isNewWorld = _appliedWorldStorage != session.Storage;
                bool configChanged = isNewWorld
                    ? (cfg != null || Math.Abs(heroAtkSpeed - 1.0) > SpeedStatReapplyEpsilon)
                    : (stagedVer != _appliedConfigVersion);
                bool speedChanged = respectStats &&
                                    !double.IsNaN(heroAtkSpeed) &&
                                    (double.IsNaN(_lastAppliedHeroAtkSpeed)
                                        ? Math.Abs(heroAtkSpeed - 1.0) > SpeedStatReapplyEpsilon
                                        : Math.Abs(heroAtkSpeed - _lastAppliedHeroAtkSpeed) > SpeedStatReapplyEpsilon);

                if (isNewWorld && !configChanged && !needsStudioReload && !speedChanged)
                {
                    // Clean first-boot with no live-tuning.json and neutral 1.0 character speed:
                    // mark world initialized without touching built-in ActionData at all.
                    _appliedWorldStorage = session.Storage;
                    _appliedConfigVersion = stagedVer;
                    _lastAppliedHeroAtkSpeed = heroAtkSpeed;
                    return;
                }

                bool needsApply = configChanged || needsStudioReload || speedChanged;
                if (!needsApply)
                {
                    if (_pendingApply)
                    {
                        _pendingApply = false;
                        Interlocked.Exchange(ref _statusDirty, 1);
                    }
                    return;
                }

                // Safety invariant: NEVER mutate ActionData / TimelineActionData / MovementData / WeaponColliderData
                // while any hero is mid-swing in a JadeStaff custom action.
                if (anyHeroInCustomAction)
                {
                    if (!_pendingApply)
                    {
                        _pendingApply = true;
                        Interlocked.Exchange(ref _statusDirty, 1);
                    }
                    return;
                }

                ApplyAllInIdleSimTick(session, cfg, studioReload, needsStudioReload, stagedVer, heroAtkSpeed);
            }
            catch (Exception e)
            {
                _simApplyError = "live-apply error: " + e.GetType().Name + ": " + e.Message;
                _pendingApply = false;
                Interlocked.Exchange(ref _statusDirty, 1);
                JadeStaffMod.ReportError("live-sim-tick", e);
            }
        }

        private static void ApplyAllInIdleSimTick(
            JadeStaffRegistry.RegistrySession session,
            JadeLiveTuningConfig? cfg,
            PendingStudioReload? studioReload,
            bool needsStudioReload,
            int stagedVer,
            double heroAtkSpeed)
        {
            // 1. Atomic Studio 254F clip commit + full B1/B2/B2124 ActionData rebuild (only while idle!).
            string? studioReloadError = null;
            if (needsStudioReload && studioReload != null)
            {
                if (!JadeLiveTuning.CanApplyStudioReloadClips(session.Actions.ContainsKey, studioReload.Clips, out studioReloadError))
                {
                    JadeStaffMod.Write("WARN " + studioReloadError);
                }
                else
                {
                    JadeStaffAssets.CommitStudioComboClips(studioReload.Clips, studioReload.UpdatedUtc);
                    RebuildStudioComboActions(session, studioReload.Clips);
                }
                _appliedStudioGen = studioReload.Generation;
                _appliedStudioNonce = studioReload.Nonce;
                _pendingStudioReload = null;
            }

            bool tuningEnabled = cfg != null && cfg.Enabled;

            // 2. Update WeaponColliderData slot [0] (full staff) & slot [2] (thrust tip) live in-place.
            var colliderCfg = tuningEnabled && cfg!.Collider != null
                ? cfg.Collider
                : JadeLiveColliderConfig.Default;
            ApplyStaffColliderDimensions(session.StaffColliderData, colliderCfg);

            // 3. Update B2 thrust Wwise audio toggle.
            JadeStaffAudio.SetB2ThrustAudio(JadeLiveTuning.ResolveB2ThrustAudioEnabled(cfg));

            // 4. Resolve overall character speed multiplier (without double-counting StatType.Speed).
            bool respectStats = tuningEnabled ? cfg!.RespectCharacterSpeedStats : true;
            double statWeight = tuningEnabled ? cfg!.CharacterSpeedStatWeight : 1.0;
            double testBonus = tuningEnabled ? cfg!.TestSpeedStatBonus : 0.0;
            double globalSpeed = tuningEnabled ? cfg!.GlobalSpeedScale : 1.0;
            double effectiveGlobal = Math.Clamp(globalSpeed * JadeStaffMod.ConfiguredAttackSpeedScale,
                JadeLiveTuning.MinSpeedScale, JadeLiveTuning.MaxSpeedScale);

            double charSpeedMult = JadeLiveTuning.ComputeCharacterSpeedMultiplier(
                _heroTelemetry.StatSpeed,
                heroAtkSpeed,
                respectStats,
                statWeight,
                testBonus);

            _heroTelemetry = _heroTelemetry with
            {
                EffectiveSpeedScale = Math.Round(effectiveGlobal * charSpeedMult, 4),
            };

            // 5. Rebuild RmCurve, TimeScaleRegions, MovementData, and WeaponColliders/StrikeData across all registered actions.
            foreach (var kv in session.Actions)
            {
                long actionGuid = kv.Key;
                var action = kv.Value;
                if (action == null) continue;
                if (!session.Specs.TryGetValue(actionGuid, out var spec) || spec == null) continue;
                // A legacy single-kick override must not stretch the 5 m cap, move the
                // foot collider or retime just half of the two-part Studio take.
                bool studioRun = spec.Studio != null && JadeRun187.IsRun(actionGuid);
                if (!JadeLiveTuning.TryGetRuntimeActionKey(actionGuid, out string actionKey, out bool speedOnly) && !studioRun) continue;

                JadeLiveActionConfig? actCfg = null;
                if (!studioRun && tuningEnabled && cfg!.TryGetAction(actionKey, out var foundAct))
                    actCfg = foundAct;

                var td = action.TimelineData;
                if (td != null && !speedOnly)
                {
                    string motionClipId = studioRun ? spec.ClipId : JadeLiveTuning.GetMotionClipIdForActionKey(actionKey);
                    JadeStaffAssets.TryGetMotionClip(motionClipId, out var clip);
                    FP totalDuration = JadeStaffRegistry.FrameFP(spec.TotalFrames);

                    // 5a. Root Motion Curve (rmForwardScale + clampBackwardRm + Hermite extraForwardMeters).
                    double rmScale = actCfg != null ? actCfg.RmForwardScale : 1.0;
                    bool clampBack = actCfg != null ? actCfg.ClampBackwardRm : JadeStaffPolicy.DefaultClampBackwardRm(actionGuid);
                    double extraFwd = actCfg != null ? actCfg.ExtraForwardMeters : JadeStaffPolicy.DefaultExtraForwardMeters(actionGuid);
                    double totalDeltaZ = JadeStaffRegistry.RebuildRootMotionCurveWithLive(
                        td, spec, clip, totalDuration, rmScale, clampBack, extraFwd);
                    session.LastAppliedRootDeltaZ[actionGuid] = totalDeltaZ;
                }

                if (td != null)
                {
                    // 5b. TimeScaleRegions (global * action * character speed; preserves ChargeHold/Parry/RazorRang safety).
                    var feel = JadeStaffPolicy.GetMoveFeelSpec(actionGuid);
                    double actSpeed = actCfg != null ? actCfg.SpeedScale : 1.0;
                    bool useLiveRegions = tuningEnabled || Math.Abs(charSpeedMult - 1.0) > SpeedStatReapplyEpsilon;
                    JadeTimeScaleRegionSpec[] regions = useLiveRegions
                        ? JadeLiveTuning.ResolveLiveTimeScaleRegions(spec, feel, effectiveGlobal, actSpeed, charSpeedMult)
                        : JadeStaffPolicy.ResolveTimeScaleRegions(spec, feel, JadeStaffMod.ConfiguredAttackSpeedScale);
                    JadeHeavyAndParryMoves.ApplyResolvedTimeScaleRegions(action, td, spec, regions, logDiagnostic: false);
                }

                if (studioRun || speedOnly) continue;
                // 5c. MeleeAttackDataBase.Movement (reference class — mutate in-place or restore exact template baseline).
                ApplyActionMovement(session, actionGuid, action, actCfg);

                // 5d. WeaponColliders + DamageConfig (window offsets, thrust-tip slot, strike balance overrides).
                ApplyActionHits(session, actionGuid, actionKey, action, spec, actCfg);
            }

            _appliedWorldStorage = session.Storage;
            _appliedConfigVersion = stagedVer;
            _lastAppliedHeroAtkSpeed = heroAtkSpeed;
            _appliedRevision = cfg?.Revision ?? 0;
            if (cfg != null && !needsStudioReload && _appliedStudioNonce == 0 && cfg.StudioReloadNonce > 0)
                _appliedStudioNonce = cfg.StudioReloadNonce;
            _applyCount++;
            _pendingApply = false;
            _lastApplyUtc = DateTime.UtcNow.ToString("O");
            _simApplyError = studioReloadError;
            Interlocked.Exchange(ref _statusDirty, 1);

            JadeStaffMod.Write("live-tuning APPLIED rev=" + _appliedRevision +
                               " enabled=" + tuningEnabled +
                               " studioNonce=" + _appliedStudioNonce +
                               " charAtkSpd=" + heroAtkSpeed.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) +
                               " effScale=" + _heroTelemetry.EffectiveSpeedScale.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) +
                               " count=" + _applyCount);
        }

        private static void RebuildStudioComboActions(JadeStaffRegistry.RegistrySession session, JadeMotionClip[] clips)
        {
            JadeMotionClip? b1Clip = null;
            JadeMotionClip? b2Clip = null;
            JadeMotionClip? b2124Clip = null;
            JadeMotionClip? kicksClip = null;
            for (int i = 0; i < clips.Length; ++i)
            {
                if (clips[i].ClipId == JadeStaffPolicy.ClipJadeB1) b1Clip = clips[i];
                else if (clips[i].ClipId == JadeStaffPolicy.ClipJadeB2) b2Clip = clips[i];
                else if (clips[i].ClipId == JadeStaffPolicy.ClipJadeB2124) b2124Clip = clips[i];
                else if (clips[i].ClipId == JadeStaffPolicy.ClipJadeB2124Kicks) kicksClip = clips[i];
            }

            if (b1Clip != null && b2Clip != null &&
                session.Actions.TryGetValue(JadeStaffPolicy.ActionJadeB1Guid, out var b1Act) &&
                JadeStaffPolicy.TryResolveB1(b1Clip, b2Clip, out var b1Spec))
            {
                JadeStaffRegistry.RebuildComboActionForStudioReload(b1Act, b1Spec, b1Clip);
                session.Specs[JadeStaffPolicy.ActionJadeB1Guid] = b1Spec;
                CaptureActionColliderBaselines(session, JadeStaffPolicy.ActionJadeB1Guid, b1Act, b1Spec);
            }

            if (b2Clip != null && session.Actions.TryGetValue(JadeStaffPolicy.ActionJadeB2Guid, out var b2Act))
            {
                var b2Spec = JadeStaffPolicy.ResolveTimingFromClip(b2Clip, JadeStaffPolicy.DefaultB2Spec);
                JadeStaffRegistry.RebuildComboActionForStudioReload(b2Act, b2Spec, b2Clip);
                session.Specs[JadeStaffPolicy.ActionJadeB2Guid] = b2Spec;
                session.B2Spec = b2Spec;
                CaptureActionColliderBaselines(session, JadeStaffPolicy.ActionJadeB2Guid, b2Act, b2Spec);
            }

            if (b2124Clip != null && session.Actions.TryGetValue(JadeStaffPolicy.ActionJadeB2124Guid, out var b2124Act))
            {
                var b2124Spec = JadeStaffPolicy.ResolveTimingFromClip(b2124Clip, JadeStaffPolicy.DefaultB2124Spec);
                JadeStaffRegistry.RebuildComboActionForStudioReload(b2124Act, b2124Spec, b2124Clip);
                session.Specs[JadeStaffPolicy.ActionJadeB2124Guid] = b2124Spec;
                session.B2124Spec = b2124Spec;
                CaptureActionColliderBaselines(session, JadeStaffPolicy.ActionJadeB2124Guid, b2124Act, b2124Spec);
            }

            if (kicksClip != null && session.Actions.TryGetValue(JadeStaffPolicy.ActionJadeB2124KicksGuid, out var kicksAct))
            {
                var kicksSpec = JadeStaffPolicy.ResolveTimingFromClip(kicksClip, JadeStaffPolicy.DefaultB2124KicksSpec);
                JadeStaffRegistry.RebuildComboActionForStudioReload(kicksAct, kicksSpec, kicksClip);
                session.Specs[JadeStaffPolicy.ActionJadeB2124KicksGuid] = kicksSpec;
                session.B2124KicksSpec = kicksSpec;
                CaptureActionColliderBaselines(session, JadeStaffPolicy.ActionJadeB2124KicksGuid, kicksAct, kicksSpec);
            }
        }

        private static void ApplyStaffColliderDimensions(WeaponColliderData? colliderData, JadeLiveColliderConfig cfg)
        {
            var cols = colliderData?.Colliders;
            if (cols == null) return;

            for (int i = 0; i < cols.Length; ++i)
            {
                var c = cols[i];
                if (c == null) continue;
                long id = c.ColliderID.Id.Value;
                if (id == JadeStaffPolicy.RightBladeColliderIdGuid)
                {
                    c.Extents = new FPVector3
                    {
                        X = JadeStaffRegistry.MakeFp(cfg.DefaultExtentX),
                        Y = JadeStaffRegistry.MakeFp(cfg.DefaultExtentY),
                        Z = JadeStaffRegistry.MakeFp(cfg.DefaultExtentZ),
                    };
                    c.Offset = new FPVector3
                    {
                        X = FP._0,
                        Y = JadeStaffRegistry.MakeFp(cfg.DefaultOffsetY),
                        Z = FP._0,
                    };
                }
                else if (id == JadeStaffPolicy.ThrustTipColliderIdGuid)
                {
                    c.Extents = new FPVector3
                    {
                        X = JadeStaffRegistry.MakeFp(cfg.ThrustTipExtentX),
                        Y = JadeStaffRegistry.MakeFp(cfg.ThrustTipExtentY),
                        Z = JadeStaffRegistry.MakeFp(cfg.ThrustTipExtentZ),
                    };
                    c.Offset = new FPVector3
                    {
                        X = FP._0,
                        Y = JadeStaffRegistry.MakeFp(cfg.ThrustTipOffsetY),
                        Z = FP._0,
                    };
                }
            }
        }

        private static void ApplyActionMovement(
            JadeStaffRegistry.RegistrySession session,
            long actionGuid,
            ActionData action,
            JadeLiveActionConfig? actCfg)
        {
            var melee = action.TryCast<MeleeAttackDataBase>();
            var mv = melee?.Movement;
            if (mv == null) return;
            if (!session.BaselineMovements.TryGetValue(actionGuid, out var baseline)) return;

            var overrideMv = actCfg?.Movement;
            if (overrideMv != null && overrideMv.OverrideMovement)
            {
                mv.RootMotionScale = JadeStaffRegistry.MakeFp(overrideMv.RootMotionScale);
                mv.DisableOptimalDistance = overrideMv.DisableOptimalDistance;
                mv.OptimalDistanceToTarget = JadeStaffRegistry.MakeFp(overrideMv.OptimalDistanceToTarget);
                mv.UseLinearRootMotionStretch = overrideMv.UseLinearRootMotionStretch;
                mv.RotateToTargetAngularVelocity = overrideMv.RotateToTargetAngularVelocity > 0.001
                    ? JadeStaffRegistry.MakeFp(overrideMv.RotateToTargetAngularVelocity)
                    : FP.FromRaw(baseline.RotateToTargetAngularVelocityRaw);
            }
            else
            {
                mv.RootMotionScale = FP.FromRaw(baseline.RootMotionScaleRaw);
                mv.DisableOptimalDistance = baseline.DisableOptimalDistance;
                mv.OptimalDistanceToTarget = FP.FromRaw(baseline.OptimalDistanceToTargetRaw);
                mv.UseLinearRootMotionStretch = baseline.UseLinearRootMotionStretch;
                mv.RotateToTargetAngularVelocity = FP.FromRaw(baseline.RotateToTargetAngularVelocityRaw);
            }
        }

        private static void ApplyActionHits(
            JadeStaffRegistry.RegistrySession session,
            long actionGuid,
            string actionKey,
            ActionData action,
            JadeActionTimingSpec spec,
            JadeLiveActionConfig? actCfg)
        {
            var colliders = action.TimelineData?.WeaponColliders;
            if (colliders == null || colliders.Count == 0) return;
            if (!session.BaselineColliders.TryGetValue(actionGuid, out var baselines) || baselines.Length == 0) return;

            var liveHits = actCfg?.Hits;
            DamageBalanceData? strongestStrike = null;
            JadeChargeContact contact = default;

            int count = Math.Min(colliders.Count, baselines.Length);
            for (int i = 0; i < count; ++i)
            {
                var col = colliders[i];
                if (col == null) continue;
                var b = baselines[i];

                int startF = b.BaseStartFrame;
                int endF = b.BaseEndFrame;
                long colliderIdGuid = b.BaseColliderIdGuid;
                var strike = b.StrikeData;

                JadeLiveHitConfig? liveHit = FindLiveHit(liveHits, b.SubDamageId);
                if (liveHit != null && JadeLiveTuning.ShouldApplyLiveHitOverrides(actionKey, actCfg, liveHit, b.IsStudioInclusive))
                {
                    (startF, endF) = JadeLiveTuning.ResolveHitWindowFrames(
                        b.BaseStartFrame,
                        b.BaseEndFrame,
                        liveHit.StartFrameOffset,
                        liveHit.EndFrameOffset,
                        spec.TotalFrames,
                        b.IsStudioInclusive);

                    if (!b.IsFootCollider && liveHit.UseThrustTipCollider)
                        colliderIdGuid = JadeStaffPolicy.ThrustTipColliderIdGuid;

                    if (!JadeLiveTuning.PreserveChargeStrike(actionKey, liveHit))
                    {
                        strike.KickbackMulti = JadeStaffRegistry.MakeFp(liveHit.KickbackMulti);
                        strike.BasePoiseOffset = JadeStaffRegistry.MakeFp(liveHit.BasePoiseOffset);
                        strike.BaseStaggerOffset = JadeStaffRegistry.MakeFp(liveHit.BaseStaggerOffset);
                        if (!JadeLiveTuning.ShouldPreserveCascadeDamageCap(actionKey, liveHit))
                            strike.DamageCompoundingPercentageModifier = JadeStaffRegistry.MakeFp(liveHit.DamageCompoundingMod);
                        strike.KnockDown = liveHit.KnockDown;
                        if (liveHit.KnockDown) strike.DestroyDestructible = true;
                        strike.AttackDirection = MapAttackDirection(liveHit.AttackDirection);
                        strike.VisualType = (DamageVisualType)JadeLiveTuning.MapVisualTypeToInt(liveHit.VisualType);
                    }
                }

                if (JadeChargeGrip.IsRelease(actionGuid) && !b.IsFootCollider)
                    contact.Include(startF, endF);
                FP startFp = JadeStaffRegistry.FrameFP(startF);
                FP endFp = b.IsStudioInclusive
                    ? FP.FromRaw(JadeStaffPolicy.FrameToRawFP(endF + 1) - 1)
                    : JadeStaffRegistry.FrameFP(endF);

                col.StartTime = startFp;
                col.EndTime = endFp;
                col.WindowsStartTime = startFp;
                col.WindowEndTime = endFp;
                col.ColliderIdRef = new AssetRefWeaponColliderID { Id = JadeStaffMod.MakeGuid(colliderIdGuid) };
                col.UseAlternateStrikeData = true;
                col.StrikeData = strike;

                if (!strongestStrike.HasValue || strike.BasePoiseOffset.RawValue >= strongestStrike.Value.BasePoiseOffset.RawValue)
                    strongestStrike = strike;
            }

            if (contact.Valid)
                JadeHeavyAndParryMoves.SyncChargeSections(action, contact);

            var dmgCfg = action.DamageConfig;
            if (dmgCfg != null && strongestStrike.HasValue)
            {
                var s = strongestStrike.Value;
                var d = dmgCfg.Damage;
                d.DamageSchool = s.DamageSchool;
                d.VisualType = s.VisualType;
                d.Parryable = s.Parryable;
                d.BasePoiseOffset = s.BasePoiseOffset;
                d.BaseStaggerOffset = s.BaseStaggerOffset;
                d.KickbackMulti = s.KickbackMulti;
                d.KnockDown = s.KnockDown;
                d.DestroyDestructible = s.DestroyDestructible;
                d.AttackDirection = s.AttackDirection;
                dmgCfg.Damage = d;
            }
        }

        // ---- Safe Hero Stat & Action Telemetry Readers (0 hooks, 0 banned generics) -----------

        private static void EnsureStatsIndex()
        {
            if (_statsIdxResolved) return;
            _statsIdx = ComponentTypeId.GetComponentIndex("StatsComponent");
            _statsIdxResolved = true;
        }

        private static void ReadHeroStats(
            Frame f,
            EntityRef hero,
            bool respectStats,
            double statWeight,
            double testBonus,
            double effectiveGlobalScale,
            out JadeLiveHeroTelemetry telemetry)
        {
            const double invFp = 1.0 / JadeStaffPolicy.RawFpOne;
            double statSpeed = 1.0;
            double statAttackSpeed = 1.0;
            double statStartupSpeed = 1.0;
            double statRecoverySpeed = 1.0;
            double statMovementSpeed = 1.0;

            if (_statsIdx > 0 && f.Has(hero, _statsIdx))
            {
                var stats = (StatsComponent*)f.GetPointer(hero, _statsIdx);
                if (stats != null)
                {
                    // StatType.Speed (71) has BaseValue=0.0 in StatTypeExtension..cctor; pass Base=1.0 to read its true multiplier.
                    var oneBase = new StatModification { Base = FP._1 };
                    statSpeed = stats->GetStat(f, hero, StatType.Speed, oneBase).RawValue * invFp;
                    statAttackSpeed = stats->GetStat(f, hero, StatType.AttackSpeed, default).RawValue * invFp;
                    statStartupSpeed = stats->GetStat(f, hero, StatType.StartupSpeed, default).RawValue * invFp;
                    statRecoverySpeed = stats->GetStat(f, hero, StatType.RecoverySpeed, default).RawValue * invFp;
                    statMovementSpeed = stats->GetStat(f, hero, StatType.MovementSpeed, default).RawValue * invFp;
                }
            }

            double charMult = JadeLiveTuning.ComputeCharacterSpeedMultiplier(
                statSpeed, statAttackSpeed, respectStats, statWeight, testBonus);

            telemetry = new JadeLiveHeroTelemetry
            {
                StatSpeed = Math.Round(statSpeed, 4),
                StatAttackSpeed = Math.Round(statAttackSpeed, 4),
                StatStartupSpeed = Math.Round(statStartupSpeed, 4),
                StatRecoverySpeed = Math.Round(statRecoverySpeed, 4),
                StatMovementSpeed = Math.Round(statMovementSpeed, 4),
                EffectiveSpeedScale = Math.Round(effectiveGlobalScale * charMult, 4),
            };
        }

        private static void RecordObservedAction(
            JadeStaffRegistry.RegistrySession session,
            ActionComponent* ac,
            long actionGuid,
            string actionKey)
        {
            int reqId = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
            double speedScalar = ac->ActionCtx.SpeedScalar.RawValue / (double)JadeStaffPolicy.RawFpOne;

            bool newExec = actionGuid != _lastObservedActionGuid || reqId != _lastObservedActionReqId;
            if (!newExec)
            {
                var prev = _lastActionTelemetry;
                if (prev != null && Math.Abs(speedScalar - prev.SpeedScalar) > 0.05)
                {
                    _lastActionTelemetry = prev with { SpeedScalar = Math.Round(speedScalar, 4) };
                    Interlocked.Exchange(ref _statusDirty, 1);
                }
                return;
            }

            _lastObservedActionGuid = actionGuid;
            _lastObservedActionReqId = reqId;

            session.Actions.TryGetValue(actionGuid, out var action);
            session.Specs.TryGetValue(actionGuid, out var spec);
            session.LastAppliedRootDeltaZ.TryGetValue(actionGuid, out double rootDeltaZ);

            double durationSec = action?.TimelineData != null
                ? action.TimelineData.Duration.RawValue / (double)JadeStaffPolicy.RawFpOne
                : (spec != null ? spec.TotalFrames / (double)JadeStaffPolicy.TargetFramerate : 0.0);
            int hitCount = spec?.HitWindows?.Length ?? 0;

            _lastActionTelemetry = new JadeLiveLastActionTelemetry
            {
                ClipId = actionKey,
                ActionGuidHex = "0x" + unchecked((ulong)actionGuid).ToString("X16"),
                SpeedScalar = Math.Round(speedScalar, 4),
                DurationSec = Math.Round(durationSec, 4),
                RootDeltaZ = Math.Round(rootDeltaZ, 4),
                HitWindowCount = hitCount,
                AppliedAtUtc = DateTime.UtcNow.ToString("O"),
            };
            Interlocked.Exchange(ref _statusDirty, 1);
        }

        // ---- Mapping Helpers ------------------------------------------------------------------

        // Verified against Il2Cppmoon.quantum.forsaken.dll:
        // AttackDirection = { Omnidirectional=0, Thrust=1, Left=2, Right=3, Overhead=4, Beam=5 } (no Upwards).
        internal static AttackDirection MapAttackDirection(string? dir) =>
            (AttackDirection)JadeLiveTuning.MapAttackDirectionToInt(dir);

        private static JadeHitWindowSpec? FindHitSpec(JadeActionTimingSpec? spec, int subDamageId)
        {
            var hits = spec?.HitWindows;
            if (hits == null || hits.Length == 0) return null;
            for (int i = 0; i < hits.Length; ++i)
            {
                if (hits[i].SubDamageId == subDamageId)
                    return hits[i];
            }
            return null;
        }

        private static JadeLiveHitConfig? FindLiveHit(JadeLiveHitConfig[]? hits, int subDamageId)
        {
            if (hits == null || hits.Length == 0) return null;
            for (int i = 0; i < hits.Length; ++i)
            {
                if (hits[i] != null && hits[i].SubDamageId == subDamageId)
                    return hits[i];
            }
            return null;
        }
    }
}
